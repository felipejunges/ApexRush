using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace ApexRush.Models;

/// <summary>
/// The player's race engineer: when to box, fuel, tyres, damage, gaps, rivals and the cars nearby. How much is said
/// depends on <see cref="RadioSettings.Level"/>. One message at a time, with a pause between them; urgent ones cut in, and
/// old news is dropped.
/// </summary>
public sealed class TeamRadio
{
    private enum Kind
    {
        /// <summary>Waits for a quiet moment.</summary>
        Chat,

        /// <summary>Cuts in on the others.</summary>
        Urgent
    }

    private sealed record Item(string Text, Kind Kind, double At);

    private readonly Race _race;
    private readonly List<Item> _queue = new();
    private readonly Dictionary<string, double> _lastSaid = new();
    private double _shownAt = double.NegativeInfinity;
    private double _length;
    private Kind _saying;

    private int _lap;
    private bool _halfLapDone, _pitCallDone, _planSaid;
    private bool _vscOn, _scOn, _scComingIn, _wavedBy, _vscEnding, _finished, _pitRequested;
    private int _penalties;
    private bool _owesTime;
    private Car? _gapTo;
    private double _gapBefore = double.NaN;

    private int _place, _newPlace;
    private double _newPlaceAt;
    private Car? _nearAhead, _nearBehind;

    private WeatherStage _weather, _weatherSaid;
    private double _weatherAt;
    private WeatherStage _forecast; // for Weather.ForecastStep minutes from now
    private bool _forecastSaid;
    private double _lapFuel = double.NaN; // tank at the start of the lap; NaN: this lap does not count (pits)

    public TeamRadio(Race race)
    {
        _race = race;
        _weather = _weatherSaid = race.Weather.Stage;
        _forecast = race.Weather.Forecast(Weather.ForecastStep * 60);
    }

    /// <summary>The last message sent (it stays readable after <see cref="IsTalking"/> ends).</summary>
    public string Text { get; private set; } = "";

    public bool IsTalking => Text.Length > 0 && _race.Time - _shownAt < _length && RadioSettings.Level != RadioLevel.Off;

    /// <summary>Raised when a message goes out.</summary>
    public event Action<string>? Said;

    /// <summary>Numbers always with a decimal point, whatever the system language.</summary>
    private static string F(FormattableString s) => s.ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// Queues a message for the drivers who want this much radio (<paramref name="level"/>), unless the same
    /// <paramref name="topic"/> came up less than <paramref name="every"/> seconds ago.
    /// </summary>
    private void Say(RadioLevel level, string topic, FormattableString text, double every = 45, Kind kind = Kind.Chat)
    {
        if (RadioSettings.Level < level) return;
        if (_lastSaid.TryGetValue(topic, out var last) && _race.Time - last < every) return;
        _lastSaid[topic] = _race.Time;
        _queue.Insert(_queue.Count(m => m.Kind >= kind), new Item(F(text), kind, _race.Time)); // most urgent first, in order
    }

    /// <summary>A computer driver now holds a grudge against the player.</summary>
    public void RivalAngry(Car rival)
    {
        Say(RadioLevel.Normal, "angry" + rival.Name, $"{rival.Name} is furious about that contact. Expect a fight.", 60);
        _lastSaid["lunge"] = _lastSaid["block"] = _race.Time; // that says it all for now
    }

    public void Update()
    {
        var p = _race.Player;
        if (p.Finished)
        {
            if (!_finished && p.Disqualified)
            {
                _queue.Clear();
                Say(RadioLevel.Necessary, "end", $"We are disqualified for cutting the track. Bring it back to the garage.", 0, Kind.Urgent);
            }
            else if (!_finished && !_race.IsOpenSession)
            {
                var place = _race.PositionOf(p);
                _queue.Clear();
                if (place == 1) Say(RadioLevel.Necessary, "end", $"P1! You won it! Brilliant drive!", 0, Kind.Urgent);
                else if (place <= 3) Say(RadioLevel.Necessary, "end", $"P{place}! That's a podium. Great job!", 0, Kind.Urgent);
                else Say(RadioLevel.Necessary, "end", $"P{place}. Good effort, bring it home.", 0, Kind.Urgent);
            }
            _finished = true;
        }
        else if (p.Ai == null)
        {
            Watch(p);
            if (_race.IsOpenSession) SessionLap(p);
            else WatchRace(p);
        }

        Send();
    }

    private void Send()
    {
        if (RadioSettings.Level == RadioLevel.Off) _queue.Clear();
        _queue.RemoveAll(m => _race.Time - m.At > (m.Kind == Kind.Urgent ? 15 : 10));
        if (_queue.Count == 0) return;
        var next = _queue[0];
        var quiet = _race.Time - _shownAt - _length; // seconds since the last message ended
        var ready = next.Kind switch
        {
            Kind.Urgent => quiet > 0.3 || _saying != Kind.Urgent,
            _ => quiet > (RadioSettings.Level == RadioLevel.Everything ? 2.5 : 5)
        };
        if (!ready) return;
        _queue.RemoveAt(0);
        Text = next.Text;
        _saying = next.Kind;
        _shownAt = _race.Time;
        // Long enough to say it, and to read it.
        _length = Math.Max(3.5, 1.2 + 0.4 * Text.Split(' ').Length + 0.3 * Text.Count(char.IsDigit));
        Said?.Invoke(Text);
    }

    /// <summary>The voice starts now and takes this long: the next message waits for it.</summary>
    public void Speaking(double seconds) => _length = Math.Max(_length, _race.Time - _shownAt + seconds);

    /// <summary>State of the car: any session.</summary>
    private void Watch(Car p)
    {
        if (p.InPitLane || p.Stranded) return;
        if (p.HasLostWheel) Say(RadioLevel.Necessary, "wheel", _race.TowPaysOff(p)
            ? (FormattableString)$"We've lost a wheel. Stop and call for a tow, it's quicker."
            : $"We've lost a wheel. Bring it in slowly.", 40, Kind.Urgent);
        else if (p.Damage >= 0.25 && !p.PitRequested)
            Say(p.Damage >= 0.5 ? RadioLevel.Necessary : RadioLevel.Normal, "damage",
                $"The car is damaged, about {p.Damage * Physics.DamageTopSpeedLoss * Physics.TopSpeed * 3.6:0} km/h down. Repairs take {p.Damage * Physics.FullRepairTime:0} s.", 90);
        WeatherNews();
        ForecastNews();
        if (_race.WrongTyres(p) && !p.PitRequested && !p.Finished && (_race.IsOpenSession || LapsLeft(p) > 3))
            Say(RadioLevel.Necessary, "wrongTyres", _race.RainTyres switch
            {
                TyreCompound.Wet => (FormattableString)$"It's too wet for these tyres. Box for wets.",
                TyreCompound.Intermediate when p.Compound == TyreCompound.Wet => $"The track is drying. Box for intermediates.",
                TyreCompound.Intermediate => $"It's too wet for slicks. Box for intermediates.",
                _ => $"The track is dry enough for slicks. Box for new tyres."
            }, 60);
        else if (p.TyreTemp > Physics.TyreIdealMax + 5)
            Say(RadioLevel.Normal, "tyresHot", $"Your tyres are overheating. Ease off in the corners, and don't lock the brakes.", 60);
        else if (p.TyreTemp < Physics.TyreIdealMin - 15 && !p.Finished && (_race.SuitsWeather(p.Compound) || _race.Weather.Wetness < 0.2))
            Say(RadioLevel.Normal, "tyresCold", $"Your tyres are cold. Brake early until they warm up.", 90);
        if (p.PitRequested) return; // already coming in
        if (p.TyreWear > 0.8) Say(RadioLevel.Necessary, "tyresGone", $"Your tyres are finished. Box as soon as you can.", 90);
        else if (p.TyreWear > 0.6) Say(RadioLevel.Normal, "tyres", $"Your tyres are going off. Brake earlier, and think about a stop.", 100);
    }

    /// <summary>The weather changed. Said once it has stayed the same for a moment: God mode may skip through several stages.</summary>
    private void WeatherNews()
    {
        var weather = _race.Weather;
        if (weather.Stage != _weather) (_weather, _weatherAt) = (weather.Stage, _race.Time);
        if (_weather == _weatherSaid || _race.Time - _weatherAt < 1.5) return;
        var wasRaining = _weatherSaid >= WeatherStage.LightRain;
        var wasStorm = _weatherSaid == WeatherStage.Thunderstorm;
        _weatherSaid = _weather;
        var minutes = Math.Max(1, Math.Round(weather.TimeToSettle / 60));
        var drying = weather.Wetness < 0.05 || weather.NextChangeIn < weather.TimeToSettle ? "" : minutes <= 1 ? " The track will be dry in about a minute." : $" The track will be dry in about {minutes:0} minutes.";
        var soakTime = minutes <= 1 ? "about a minute" : $"about {minutes:0} minutes";
        var holds = weather.NextChangeIn >= weather.TimeToSettle; // the weather stays long enough to get there
        var level = weather.Raining || wasRaining ? RadioLevel.Necessary : RadioLevel.Normal;
        Say(level, "weather", _weather switch
        {
            WeatherStage.Sunny when wasRaining => $"The rain has stopped and the sun is out.{drying}",
            WeatherStage.Sunny => $"The sun is coming out.{drying}",
            WeatherStage.Cloudy when wasRaining => $"The rain has stopped, but it stays cloudy.{drying}",
            WeatherStage.Cloudy => $"Clouds are moving in. No rain yet.{drying}",
            WeatherStage.LightRain when wasRaining => $"The rain is easing off. If it stays like this, it will be a track for intermediates.",
            WeatherStage.LightRain => $"Light rain. The track is getting damp, and it will suit intermediates.",
            WeatherStage.Rain when wasStorm => $"The storm is over, but it's still raining. That's still for wet tyres.",
            WeatherStage.Rain => holds ? $"It's raining. The track will be very wet in {soakTime}. That will be for wet tyres."
                : (FormattableString)$"It's raining. The track is getting wetter.",
            _ => holds ? $"Thunderstorm! The track will be soaked in {soakTime}. You will need wet tyres."
                : (FormattableString)$"Thunderstorm! The track is getting wetter fast."
        }, 0, Kind.Urgent);
    }

    /// <summary>The forecast: an overview soon after the start, then every change as soon as it is five minutes away.</summary>
    private void ForecastNews()
    {
        var weather = _race.Weather;
        if (!weather.HasForecast) return;
        if (!_forecastSaid && _race.Time > 8)
        {
            _forecastSaid = true;
            var parts = new List<string>();
            foreach (var (stage, seconds, isChange) in weather.NextStages())
            {
                var m = (int)Math.Ceiling(seconds / 60); // as on the HUD
                if (isChange && m <= Weather.ForecastCount * Weather.ForecastStep) parts.Add($"{InWords(stage)} in {m} minute{(m == 1 ? "" : "s")}");
            }

            if (parts.Count > 0) Say(RadioLevel.Normal, "forecast", $"The forecast: {string.Join(", ", parts)}.", 0);
        }

        const int ahead = Weather.ForecastStep;
        var next = weather.Forecast(ahead * 60);
        if (next == _forecast) return;
        var before = _forecast;
        _forecast = next;
        // Between sun and clouds nothing much changes for the driver.
        var level = Math.Max((int)before, (int)next) >= (int)WeatherStage.LightRain ? RadioLevel.Necessary : RadioLevel.Everything;
        Say(level, "forecast", before >= WeatherStage.LightRain && next < WeatherStage.LightRain
            ? $"The rain should stop in about {ahead} minutes."
            : (FormattableString)$"We expect {InWords(next)} in about {ahead} minutes.", 0);
    }

    private static string InWords(WeatherStage stage) => stage switch
    {
        WeatherStage.Sunny => "sunshine",
        WeatherStage.Cloudy => "clouds",
        WeatherStage.LightRain => "light rain",
        WeatherStage.Rain => "rain",
        _ => "a thunderstorm"
    };

    private void SessionLap(Car p)
    {
        if (p.LapsCompleted == _lap) return;
        _lap = p.LapsCompleted;
        if (!p.LapValid || double.IsNaN(p.LastLap) || _race.Standings.Count < 2) return;
        var place = _race.PositionOf(p);
        var best = _race.Standings[0].BestLap;
        if (place == 1) Say(RadioLevel.Normal, "time", $"P1! {_race.Standings[1].Name} is next.", 0);
        else if (!double.IsNaN(p.BestLap)) Say(RadioLevel.Normal, "time", $"P{place}, {p.BestLap - best:0.0} s off {_race.Standings[0].Name}.", 0);
    }

    private void WatchRace(Car p)
    {
        var window = Window();
        if (_race.Neutralised != _vscOn)
        {
            _vscOn = _race.Neutralised;
            if (_vscOn && !p.InPitLane && !_race.ScActive)
            {
                if (window is { } w && _race.CurrentLap(p) >= w.Earliest)
                    Say(RadioLevel.Necessary, "vsc", $"Virtual safety car. This is a good moment to refuel, a stop costs less now.", 0, Kind.Urgent);
                else if (NeedsWork(p)) Say(RadioLevel.Necessary, "vsc", $"Virtual safety car. A stop is cheaper now, box if you can.", 0, Kind.Urgent);
                else Say(RadioLevel.Necessary, "vsc", $"Virtual safety car. Hold your place.", 0, Kind.Urgent);
            }
            else if (!_vscOn) Say(RadioLevel.Necessary, "green", $"GREEN FLAG! GREEN GREEN GREEN!!!", 0, Kind.Urgent);
        }
        if (_race.ScActive != _scOn)
        {
            _scOn = _race.ScActive;
            if (_scOn && !p.InPitLane)
                Say(RadioLevel.Necessary, "vsc", window is { } w && _race.CurrentLap(p) >= w.Earliest
                    ? (FormattableString)$"Safety car, safety car. This is a good moment to refuel. No overtaking."
                    : $"Safety car, safety car. No overtaking, close up behind the leader.", 0, Kind.Urgent);
        }
        var wavedBy = _race.VscWavedBy(p);
        if (wavedBy && !_wavedBy) Say(RadioLevel.Necessary, "waveby", $"You are waved by. Pass the queue, the leader and the safety car to get your lap back.", 0, Kind.Urgent);
        _wavedBy = wavedBy;
        if (_race.VscEnding && !_vscEnding) Say(RadioLevel.Necessary, "green", $"VSC ending. Get ready, green flag coming.", 0, Kind.Urgent);
        _vscEnding = _race.VscEnding;
        if (_race.ScComingIn && !_scComingIn && !_race.FlagOut)
            Say(RadioLevel.Necessary, "green", _race.VscLeader == p
                ? (FormattableString)$"Safety car in this lap. You lead: green flag when you cross the line."
                : $"Safety car in this lap. No overtaking before the green flag.", 0, Kind.Urgent);
        _scComingIn = _race.ScComingIn;
        if (!_race.Neutralised && _race.YellowAhead(p) is { } yellow)
        {
            if (_race.InYellowSector(p)) Say(RadioLevel.Necessary, "yellowHere", $"You're in a yellow sector. Limit {Physics.VscSpeed * 3.6:0} km/h.", 15, Kind.Urgent);
            else Say(RadioLevel.Normal, "yellow", $"Yellow flag ahead, sector {yellow + 1}. Careful.", 20, Kind.Urgent);
        }

        if (_race.TyreRuleNeeds(p) is { } needs && !p.PitRequested && !p.InPitLane && !p.Finished && p.LapsCompleted >= 0 && _race.Time > 25)
        {
            var name = needs == TyreCompound.Soft ? "softs" : "hards";
            if (_race.TyreRuleLastChance(p)) Say(RadioLevel.Necessary, "tyreRule", $"Box this lap for {name}. It's the last chance to use both dry tyres.", 60, Kind.Urgent);
            else Say(RadioLevel.Normal, "tyreRulePlan", $"Remember, we have to use both dry tyres. We still need a lap on {name}.", 300);
        }

        var owes = _race.Limits.Owed(p) > 0;
        if (owes && !_owesTime) Say(RadioLevel.Necessary, "cut", $"You cut the corner. Slow down and give the time back, or we get a penalty.", 0, Kind.Urgent);
        _owesTime = owes;

        if (p.DriveThroughs != _penalties)
        {
            if (p.DriveThroughs > _penalties)
                Say(RadioLevel.Necessary, "penalty", $"We have a drive-through penalty, {p.DriveThroughReason}. Wait for the green flag, then drive through the pit lane.", 0, Kind.Urgent);
            else if (!p.Finished) Say(RadioLevel.Necessary, "penalty", $"Penalty served. Push now.", 0, Kind.Urgent);
            _penalties = p.DriveThroughs;
        }

        var place = _race.PositionOf(p);
        var ahead = place > 1 ? _race.Standings[place - 2] : null;
        var behind = place < _race.Standings.Count ? _race.Standings[place] : null;
        NeighboursPitting(p, ahead, behind);
        if (ahead is { InPitLane: true } or { Finished: true }) ahead = null;
        if (behind is { InPitLane: true } or { Finished: true }) behind = null;

        if (_lap == 0 && p.LapsCompleted == 0 && _race.Time > 12)
        {
            if (place == 1) Say(RadioLevel.Normal, "start", $"Good start, you lead.", 1e9);
            else Say(RadioLevel.Normal, "start", $"You're P{place}. {_race.Standings[0].Name} leads.", 1e9);
        }
        if (p.LapsCompleted != _lap)
        {
            _lap = p.LapsCompleted;
            _halfLapDone = _pitCallDone = false;
            NewLap(p, ahead);
        }
        if (p.InPitLane) _lapFuel = double.NaN;

        PitRequest(p);
        if (p.InPitLane || p.Stranded) return;

        var into = p.Progress / _race.Track.Length - p.LapsCompleted;
        if (into > 0.45 && !_halfLapDone && p.LapsCompleted >= 0)
        {
            _halfLapDone = true;
            FuelPlan(p, window);
            if (!_race.Neutralised) Gaps(p, ahead, behind);
        }

        // The pit call comes early enough to hear it, press P and move over.
        var toEntry = _race.Track.DistanceToPitEntry(p.TrackS);
        var pace = Pace(p);
        if (!_pitCallDone && toEntry > 5 * pace && toEntry < Math.Max(700, 16 * pace))
        {
            _pitCallDone = true;
            PitCall(p, window);
        }

        if (p.BlueFlag) Say(RadioLevel.Necessary, "blue", $"Blue flag. Let {p.BlueFlagFor!.Name} through.", 25, Kind.Urgent);
        if (_race.PlayerStuckCarAhead is { } stuck)
            Say(RadioLevel.Necessary, "stuck", $"Careful, {stuck.Name} is stopped on track ahead.", 20, Kind.Urgent);

        if (_race.Neutralised) return;
        Places(p, place, ahead);
        if (behind != null && Gap(behind, p) is < 1.2 and var gb)
        {
            if (behind.GrudgeAgainst(p) >= Physics.GrudgeRival)
                Say(RadioLevel.Normal, "lunge", $"{behind.Name} is right behind and still angry. Watch for a lunge.", 50);
            else if (gb < 0.8 && _race.Time > 25) Say(RadioLevel.Everything, "close", $"{behind.Name} is right behind you, {gb:0.0} s{Tyres(behind)}.", 30);
        }
        if (ahead != null && Gap(p, ahead) is < 1.2 and var ga)
        {
            if (ahead.GrudgeAgainst(p) >= Physics.GrudgeRival)
                Say(RadioLevel.Normal, "block", $"{ahead.Name} has a grudge. Expect them to block you.", 50);
            else if (ga < 0.8 && _race.Time > 25) Say(RadioLevel.Everything, "attack", $"You're all over {ahead.Name}, {ga:0.0} s{Tyres(ahead)}. Go for it.", 30);
        }
    }

    private void NewLap(Car p, Car? ahead)
    {
        if (_race.Settings.Mode == RaceMode.Laps && _lap == _race.Settings.Laps - 1)
        {
            if (ahead != null && Gap(p, ahead) is < 2 and var g)
                Say(RadioLevel.Necessary, "last", $"Last lap! {ahead.Name} is only {g:0.0} s ahead. Go!", 0, Kind.Urgent);
            else Say(RadioLevel.Necessary, "last", $"Last lap. Keep it clean.", 0, Kind.Urgent);
        }

        var used = _lapFuel - p.Fuel; // NaN after a stop
        _lapFuel = p.InPitLane ? double.NaN : p.Fuel;
        if (_lap < 1 || double.IsNaN(used) || used <= 0) return;

        // Fuel use: every lap (with the lap time), or now and then with less radio; a thirsty lap is always worth a word.
        var usual = _race.ExpectedFuelPerLap(p);
        var laps = p.Fuel / usual;
        if (_lap > 1 && used > usual * 1.06 && !_race.Neutralised)
            Say(RadioLevel.Normal, "fueluse", $"You used {used * Physics.TankLiters:0.0} liters on that lap, more than usual. Lift a little before the corners.", 150);
        var time = MathUtil.FormatTime(p.LastLap).Replace(',', '.');
        var off = p.LastLap - p.BestLap;
        var best = _lap < 2 || off >= 10 ? "" : off <= 0.0005 ? F($"{time}, your best lap. ") : F($"{time}, {off:0.0} s off your best. ");
        Say(RadioLevel.Everything, "lapreport", $"{best}You used {used * Physics.TankLiters:0.0} liters of fuel. {p.Fuel * Physics.TankLiters:0} liters left, good for {laps:0.0} laps.", 0);
        if (_lap % 3 == 0) Say(RadioLevel.Normal, "fuelleft", $"Fuel {p.Fuel * Physics.TankLiters:0} liters, good for {laps:0.0} laps.", 100);
        if (RadioSettings.Level == RadioLevel.Everything) _lastSaid["fuelleft"] = _race.Time; // already part of the lap report
    }

    // ------------------------------------------------------------------ cars nearby

    /// <summary>Seconds <paramref name="car"/> is behind <paramref name="ahead"/> in the race.</summary>
    private double Gap(Car car, Car ahead)
    {
        var t = _race.Time - ahead.TimeAtProgress(car.Progress);
        return double.IsNaN(t) ? double.PositiveInfinity : t;
    }

    /// <summary>Worth a mention only when the other car's tyres are clearly older or fresher than ours.</summary>
    private string Tyres(Car c) => (c.TyreWear - _race.Player.TyreWear) switch
    {
        > 0.25 => ", on older tyres",
        < -0.25 => ", on fresher tyres",
        _ => ""
    };

    private void Gaps(Car p, Car? ahead, Car? behind)
    {
        var gapAhead = ahead != null ? Gap(p, ahead) : double.PositiveInfinity;
        var gapBehind = behind != null ? Gap(behind, p) : double.PositiveInfinity;
        var gained = ahead == _gapTo ? _gapBefore - gapAhead : double.NaN;
        _gapTo = ahead;
        _gapBefore = gapAhead;
        var trend = Math.Abs(gained) > 5 ? "" : gained > 0.15 ? F($" You took {gained:0.0} s last lap.") : gained < -0.15 ? F($" You lost {-gained:0.0} s last lap.") : "";
        if (gapBehind < 1 && gapBehind < gapAhead)
        {
            Say(RadioLevel.Normal, "gaps", $"{behind!.Name} is {gapBehind:0.0} s behind{Tyres(behind)}. Defend.", 20);
            _lastSaid["close"] = _race.Time;
        }
        else if (gapAhead < 30) Say(RadioLevel.Normal, "gaps", $"{ahead!.Name} is {gapAhead:0.0} s ahead{Tyres(ahead)}.{trend}", 20);
        else if (gapBehind < 30) Say(RadioLevel.Normal, "gaps", $"{behind!.Name} is {gapBehind:0.0} s behind{Tyres(behind)}.", 20);
        // With more radio, also the other side.
        if (gapAhead < 30 && gapBehind is >= 1 and < 30)
            Say(RadioLevel.Everything, "gapBehind", $"Behind you, {behind!.Name} at {gapBehind:0.0} s{Tyres(behind)}.", 20);
    }

    /// <summary>A place won or lost, once it has held for a few seconds.</summary>
    private void Places(Car p, int place, Car? ahead)
    {
        if (place != _newPlace) (_newPlace, _newPlaceAt) = (place, _race.Time);
        if (_place == 0 || _race.Time < 15) _place = place;
        if (place == _place || _race.Time - _newPlaceAt < 3 || _lastSaid.TryGetValue("place", out var said) && _race.Time - said < 12) return;
        var better = place < _place;
        _place = place;
        if (better && place == 1) Say(RadioLevel.Normal, "place", $"You're in the lead!", 12);
        else if (better && ahead != null && Gap(p, ahead) is < 20 and var g) Say(RadioLevel.Normal, "place", $"You're up to P{place}. {ahead.Name} is next, {g:0.0} s ahead.", 12);
        else if (better) Say(RadioLevel.Normal, "place", $"You're up to P{place}.", 12);
        else Say(RadioLevel.Normal, "place", $"You're down to P{place}.", 12);
    }

    private void NeighboursPitting(Car p, Car? ahead, Car? behind)
    {
        // Compare with the neighbours of a moment ago: a car in the pit lane soon drops down the order.
        foreach (var (car, where) in new[] { (_nearAhead, "ahead of you"), (_nearBehind, "behind you") })
            if (car is { InPitLane: true, Finished: false } && !p.InPitLane)
                Say(RadioLevel.Everything, "pits" + car.Name, $"{car.Name}, the car {where}, is in the pits.", 60);
        _nearAhead = ahead is { InPitLane: false } ? ahead : null;
        _nearBehind = behind is { InPitLane: false } ? behind : null;
    }

    // ------------------------------------------------------------------ fuel and pit stops

    /// <summary>
    /// The laps at the end of which the player can stop for fuel: not so early that a full tank won't reach the finish, not
    /// so late that the tank runs dry. Best: a lap before the last chance. Later is better (a lighter car until then, and a
    /// safety car may come), but one lap stays in hand for traffic. When one stop is not enough, all three are the last chance.
    /// </summary>
    public readonly record struct FuelWindow(int Earliest, int Latest, int Best);

    /// <summary>The window for the next fuel stop; null when the tank reaches the finish (or in practice / qualifying).</summary>
    public FuelWindow? Window()
    {
        var p = _race.Player;
        if (_race.IsOpenSession || p.Finished || p.Fuel >= _race.FuelNeededToFinish(p)) return null;
        var length = _race.Track.Length;
        var perLap = _race.FuelNeededToFinish(p) / Math.Max(1e-6, _race.EstimateRemainingDistance(p) / length); // margin included
        var toEntry = _race.Track.DistanceToPitEntry(p.TrackS) / length;
        var left = LapsLeft(p);
        var lap = _race.CurrentLap(p);
        if (toEntry >= left) return null; // no pit entry left before the flag
        int? earliest = null;
        var latest = 0;
        for (var k = 0; toEntry + k < left; k++)
        {
            if (k > 0 && p.Fuel - (toEntry + k) * perLap < 0.015) break;
            latest = k;
            if ((left - toEntry - k) * perLap <= 1) earliest ??= k;
        }

        var first = earliest ?? latest;
        return new FuelWindow(lap + first, lap + latest, lap + Math.Max(first, latest - 1));
    }

    private double Pace(Car p) => !double.IsNaN(p.BestLap) ? _race.Track.Length / p.BestLap : _race.Track.Definition.RaceSpeed;

    private double LapsLeft(Car p) => _race.EstimateRemainingDistance(p) / _race.Track.Length;

    /// <summary>A stop is worth it for something other than fuel.</summary>
    private bool NeedsWork(Car p) => _race.TyreRuleLastChance(p) || LapsLeft(p) > 1 && (p.TyreWear > 0.55 && LapsLeft(p) > 2 || _race.WrongTyres(p) && LapsLeft(p) > 3 || p.Damage >= 0.3 || p.HasLostWheel);

    /// <summary>Only just short of fuel: a little lifting may save the stop.</summary>
    private bool NearlyEnoughFuel(Car p) => p.Fuel < _race.FuelNeededToFinish(p) && p.Fuel > 0.96 * _race.FuelNeededToFinish(p);

    /// <summary>Short only of the safety margin: by the car's own average the fuel lasts to the flag, so a stop is not worth it.</summary>
    private bool OnlyMarginMissing(Car p) => Race.FuelPerLap(p) != null && p.Fuel * (1 + Physics.FuelMeasuredMargin) >= _race.FuelNeededToFinish(p);

    /// <summary>Half way round the lap: the fuel plan, once it is known, and later reminders.</summary>
    private void FuelPlan(Car p, FuelWindow? window)
    {
        if (window is not { } w || p.PitRequested || p.LapsCompleted < 1) return;
        var lap = _race.CurrentLap(p);
        if (NearlyEnoughFuel(p) && LapsLeft(p) > 1.5)
        {
            Say(RadioLevel.Normal, "save", $"We're just short on fuel. Lift early before the corners and you can skip the stop.", 150);
            return;
        }

        if (!_planSaid || w.Best == lap + 1)
        {
            _planSaid = true;
            if (w.Best == lap) Say(RadioLevel.Normal, "plan", $"We need fuel. The best moment to stop is this lap.", 30);
            else if (w.Best == lap + 1) Say(RadioLevel.Normal, "plan", $"The best moment to refuel is next lap.", 30);
            else if (w.Earliest < w.Best && w.Earliest > lap)
                Say(RadioLevel.Normal, "plan", $"We need to stop for fuel, between lap {w.Earliest} and lap {w.Latest}. Best is lap {w.Best}.", 30);
            else Say(RadioLevel.Normal, "plan", $"We need to stop for fuel by lap {w.Latest}. Best is lap {w.Best}.", 30);
        }
        else if (w.Best > lap) Say(RadioLevel.Everything, "plan", $"Fuel stop on lap {w.Best}, {w.Best - lap} laps to go.", 60);
    }

    /// <summary>The driver pressed P: confirm the plan, and speak up when the fuel chosen will not do.</summary>
    private void PitRequest(Car p)
    {
        if (p.PitRequested == _pitRequested) return;
        _pitRequested = p.PitRequested;
        if (!p.PitRequested || p.InPitLane || p.Finished) return;
        var plan = _race.PlayerFuelPlan();
        if (!plan.Enough && !plan.Auto && plan.Need <= 1)
            Say(RadioLevel.Necessary, "fuelset", $"Careful, that fuel won't reach the finish. We need {plan.Need * Physics.TankLiters:0} liters.", 10, Kind.Urgent);
        else
        {
            var tyres = p.KeepTyres ? "No tyres"
                : p.NextCompound switch { TyreCompound.Soft => "Soft tyres", TyreCompound.Hard => "Hard tyres", TyreCompound.Intermediate => "Intermediates", _ => "Wet tyres" };
            var fuel = plan.AddsFuel ? F($"fuel to {plan.Target * Physics.TankLiters:0} liters") : "no fuel";
            Say(RadioLevel.Normal, "copy", $"Copy. {tyres}, {fuel}.", 5, Kind.Urgent);
        }
    }

    /// <summary>Shortly before the pit entry: box this lap or not?</summary>
    private void PitCall(Car p, FuelWindow? window)
    {
        if (p.PitRequested || LapsLeft(p) <= 1 && window == null) return;
        var lap = _race.CurrentLap(p);
        var (place, traffic) = Rejoin(p);
        var work = p.HasLostWheel ? "a new wheel" : p.Damage >= 0.3 ? "repairs" : "tyres";
        var where = traffic == null ? F($"You'd come out P{place} in clear air.") : F($"You'd come out P{place}, near {traffic.Name}.");
        if (window != null && OnlyMarginMissing(p) && !NeedsWork(p))
        {
            Say(RadioLevel.Necessary, "tight", $"Fuel is very tight, but don't stop. Lift before the corners and you'll make it.", 60, Kind.Urgent);
            return;
        }
        if (window is { } w && !(NearlyEnoughFuel(p) && lap < w.Latest))
        {
            var fill = _race.PlayerFuelPlan() is { AddsFuel: true, Auto: true } plan ? F($" We'll fill to {plan.Target * Physics.TankLiters:0} liters.") : "";
            if (lap >= w.Latest)
                Say(RadioLevel.Necessary, "box", $"Box this lap! There is no fuel for another one.{fill}", 0, Kind.Urgent);
            else if (lap >= w.Earliest && _race.Neutralised)
                Say(RadioLevel.Necessary, "box", $"Box now! Best moment for fuel, the stop is cheap under the safety car.{fill}", 0, Kind.Urgent);
            else if (lap >= w.Earliest && NeedsWork(p))
                Say(RadioLevel.Necessary, "box", $"Box this lap. We need fuel and {work}.{fill}", 0, Kind.Urgent);
            else if (lap >= w.Best && traffic == null)
                Say(RadioLevel.Necessary, "box", $"Box this lap, this is the best moment for fuel. {where}", 0, Kind.Urgent);
            else if (lap >= w.Best)
                Say(RadioLevel.Necessary, "box", $"Stay out, you'd come out near {traffic!.Name}. Box for fuel next lap.", 0, Kind.Urgent);
            if (lap >= w.Best || lap >= w.Earliest && (_race.Neutralised || NeedsWork(p))) return;
        }

        if (_race.DriveThroughDue(p))
        {
            Say(RadioLevel.Necessary, "box", $"Come in this lap for the drive-through penalty. Don't request a stop.", 0, Kind.Urgent);
            return;
        }

        if (!NeedsWork(p)) return;
        Say(RadioLevel.Necessary, "box", $"Box this lap for {work}. {where}", 0, Kind.Urgent);
    }

    /// <summary>Where in the traffic the car would rejoin if it stopped now.</summary>
    private (int Place, Car? Near) Rejoin(Car p)
    {
        var t = _race.Track;
        var pace = Pace(p);
        var lane = (t.PitLimitEndS < t.PitReleaseS ? t.PitLimitEndS : t.PitExitS) - t.PitEntryS; // with the limiter on
        var plan = _race.PlayerFuelPlan();
        var work = Math.Max((plan.Target - plan.Arrive) / Physics.RefuelRate, p.Damage * Physics.FullRepairTime);
        if (!p.KeepTyres || p.HasLostWheel) work = Math.Max(work, Physics.TyreChangeTime);
        var lost = lane / Physics.PitSpeedLimit - lane / pace + work + 3; // slowing down and pulling away
        var rejoin = t.WrapS(p.TrackS - lost * pace); // where it will be among the cars that stay out
        var near = _race.Cars.Where(c => c != p && !c.InPitLane && !c.Finished && Math.Abs(t.SignedDelta(c.TrackS, rejoin)) < 1.5 * pace)
            .OrderBy(c => Math.Abs(t.SignedDelta(c.TrackS, rejoin))).FirstOrDefault();
        return (1 + _race.Cars.Count(c => c != p && _race.ClassifiedDistance(c) > p.Progress - lost * pace), near);
    }
}
