using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using ApexRush.Models;

namespace ApexRush.Controls;

/// <summary>
/// Renders the race (top-down, camera follows the player), drives the game loop and handles keyboard input.
/// </summary>
public sealed class RaceCanvas : Control
{
    private Race? _race;
    private TrackVisual? _visual;
    private TimeSpan? _lastFrame;
    private bool _loopRunning;
    private Vec2 _camera;
    private double _zoom = 7.0;
    private double _userZoom = 1.0;
    private readonly HashSet<Key> _keys = new();
    private bool _showCornerHints = true;
    private TyreWorkView _tyreWorkView;
    private bool _gapsToLeader; // L key: the standings show the gaps to the leader, not to the player

    /// <summary>What the Y key shows of the player's tyre heat and wear, in the order it steps through.</summary>
    private enum TyreWorkView { None, Both, Window, Bar }

    private bool _debug;
    private Audio.CarAudio? _audio;
    private bool _showGuide;
    private bool _pausedBeforeGuide;

    private void CloseGuide()
    {
        _showGuide = false;
        if (_race != null && _race.State != RaceState.Finished) _race.Paused = _pausedBeforeGuide;
    }

    public event Action? ExitRequested;
    public event Action? RestartRequested;

    /// <summary>Qualifying results confirmed: go on to the race.</summary>
    public event Action? ContinueRequested;

    public RaceCanvas()
    {
        Focusable = true;
        ClipToBounds = true;
        _slowHud = new SlowHud(this) { IsHitTestVisible = false };
        LogicalChildren.Add(_slowHud);
        VisualChildren.Add(_slowHud);
    }

    public Race? Race
    {
        get => _race;
        set
        {
            _race = value;
            _visual = value != null ? new TrackVisual(value.Track) : null;
            _hudAge = SlowHudInterval; // draw it at once
            if (value != null) _showCornerHints = value.Settings.BrakingGuide;
            if (value != null) _camera = value.Player.Position;
            InvalidateVisual();
        }
    }

    // ------------------------------------------------------------------ loop

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _loopRunning = true;
        _lastFrame = null;
        _audio ??= Audio.CarAudio.TryCreate();
        if (_audio != null) _audio.Race = _race;
        RequestFrame();
        Focus();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _loopRunning = false;
        _audio?.Dispose();
        _audio = null;
        base.OnDetachedFromVisualTree(e);
    }

    private void RequestFrame()
    {
        if (!_loopRunning) return;
        TopLevel.GetTopLevel(this)?.RequestAnimationFrame(OnFrame);
    }

    private void OnFrame(TimeSpan time)
    {
        if (!_loopRunning) return;
        var dt = _lastFrame is { } last ? (time - last).TotalSeconds : 0;
        _lastFrame = time;
        _hudAge += dt;
        if (_race != null)
        {
            // With the manual gearbox A shifts up, so A/D no longer steer (arrows only).
            var wasdSteer = !_race.Settings.ManualGearbox;
            _race.InputLeft = _keys.Contains(Key.Left) || wasdSteer && _keys.Contains(Key.A);
            _race.InputRight = _keys.Contains(Key.Right) || wasdSteer && _keys.Contains(Key.D);
            _race.InputThrottle = _keys.Contains(Key.Up) || _keys.Contains(Key.W);
            _race.InputBrake = _keys.Contains(Key.Down) || _keys.Contains(Key.S);
            _race.InputDrs = _keys.Contains(Key.Space);
            _race.Update(dt);
            UpdateCamera(Math.Min(dt, 0.1));
            if (_audio != null)
            {
                _audio.Race = _race;
                _audio.Update(_camera, dt);
            }
        }

        _slowHud.IsVisible = !OverlayShown;
        if (_hudAge >= SlowHudInterval)
        {
            _hudAge = 0;
            _slowHud.InvalidateVisual();
        }

        InvalidateVisual();
        RequestFrame();
    }

    private void UpdateCamera(double dt)
    {
        if (_race == null) return;
        var p = _race.Player;
        var target = p.Position + p.Velocity * 0.45;
        var k = 1 - Math.Exp(-dt * 6);
        _camera = Vec2.Lerp(_camera, target, k);
        var zoomTarget = (7.5 - Math.Min(p.Speed, 85) / 85 * 3.2) * _userZoom;
        _zoom += (zoomTarget - _zoom) * (1 - Math.Exp(-dt * 2));
    }

    // ------------------------------------------------------------------ input

    protected override void OnKeyDown(KeyEventArgs e)
    {
        var repeat = !_keys.Add(e.Key);
        e.Handled = true;
        if (_race == null) return;

        // Keyboard guide open: only F1 / ESC (close it) do anything.
        if (_showGuide)
        {
            if (e.Key is Key.F1 or Key.Escape && !repeat) CloseGuide();
            return;
        }

        // Skipping the rest of qualifying: only a few seconds, nothing to control.
        if (_race.Skipping)
        {
            if (e.Key == Key.Q && !repeat) ExitRequested?.Invoke();
            return;
        }

        switch (e.Key)
        {
            case Key.C when !repeat:
                _race.ToggleAutoCharge();
                break;
            case Key.LeftShift or Key.RightShift when !repeat:
                _race.KersModeUp();
                break;
            case Key.LeftCtrl or Key.RightCtrl when !repeat:
                _race.KersModeDown();
                break;
            case Key.D1: // held down, they keep stepping
                _race.ChangeBrakePressure(-1);
                break;
            case Key.D2:
                _race.ChangeBrakePressure(1);
                break;
            case Key.A when _race.Settings.ManualGearbox && !repeat:
                _race.ShiftUp();
                break;
            case Key.Z when _race.Settings.ManualGearbox && !repeat:
                _race.ShiftDown();
                break;
            case Key.Escape:
                if (_race.State == RaceState.Finished) ExitRequested?.Invoke();
                else _race.Paused = !_race.Paused;
                break;
            case Key.Q when _race.Paused:
                ExitRequested?.Invoke();
                break;
            case Key.E when _race.Paused && _race.CanSkip:
                _race.SkipToEnd();
                break;
            case Key.R when _race.Paused || _race.State == RaceState.Finished:
                RestartRequested?.Invoke();
                break;
            case Key.Enter when _race.State == RaceState.Finished:
                if (_race.Settings.Session == SessionType.Qualifying) ContinueRequested?.Invoke();
                else ExitRequested?.Invoke();
                break;
            case Key.P:
                _race.TogglePitRequest();
                break;
            case Key.T:
                _race.ToggleNextTyres();
                break;
            case Key.OemComma: // the < and > keys, with or without Shift
                _race.ChangeNextFuel(-1);
                break;
            case Key.OemPeriod:
                _race.ChangeNextFuel(1);
                break;
            case var _ when e.KeySymbol == "/" || e.Key is Key.OemQuestion or Key.AbntC1 or Key.Divide: // where / is depends on the keyboard (ABNT2: AbntC1)
                _race.AutoNextFuel();
                break;
            case Key.G when !repeat:
                _race.RequestPlayerTow();
                break;
            case Key.D9 or Key.D0 when !repeat:
                if (_race.Weather.CanChange) _race.ChangeWeather(e.Key == Key.D9 ? -1 : 1);
                else _race.Message("Only \"God mode\" track conditions let you change the weather (menu)", Color.FromRgb(200, 200, 200), 2);
                break;
            case Key.H:
                _showCornerHints = !_showCornerHints;
                break;
            case Key.Y when !repeat:
                _tyreWorkView = (TyreWorkView)(((int)_tyreWorkView + 1) % 4); // no message: the user wants a silent toggle
                break;
            case Key.L when !repeat:
                _gapsToLeader = !_gapsToLeader; // no message: the column heading shows it
                break;
            case Key.V when !repeat:
                var rec = _race.Ghost;
                rec.Source = (GhostSource)(((int)rec.Source + 1) % 3);
                var ghostName = rec.Source == GhostSource.AllTimes ? "all times" : "this session";
                _race.Message(rec.Source == GhostSource.None ? "Ghost: none (V)"
                    : rec.Ghost is { } g ? $"Ghost: best of {ghostName}, {MathUtil.FormatTime(g.Time)} (V)"
                    : $"Ghost: best of {ghostName}, no lap yet (V)", Color.FromRgb(160, 220, 255), 2);
                break;
            case Key.B when !repeat:
                SetRadio(((int)RadioSettings.Level + 1) % 4);
                break;
            case Key.F3:
                _debug = !_debug;
                break;
            case Key.M when !repeat:
                Audio.CarAudio.Muted = !Audio.CarAudio.Muted;
                _race.Message(Audio.CarAudio.Muted ? "Car sounds off (M)" : "Car sounds on (M)", Avalonia.Media.Color.FromRgb(200, 200, 200), 1.5);
                break;
            case Key.F1 when !repeat:
                // Keyboard guide; pauses the session while it is open.
                _showGuide = true;
                _pausedBeforeGuide = _race.Paused;
                if (_race.State != RaceState.Finished) _race.Paused = true;
                break;
            case Key.OemPlus or Key.Add when !repeat:
                SetRadio((int)RadioSettings.Level + 1);
                break;
            case Key.OemMinus or Key.Subtract when !repeat:
                SetRadio((int)RadioSettings.Level - 1);
                break;
            case Key.PageUp:
                _userZoom = Math.Min(2.0, _userZoom * 1.15);
                break;
            case Key.PageDown:
                _userZoom = Math.Max(0.3, _userZoom / 1.15);
                break;
        }
    }

    /// <summary>How much the engineer talks: off, only necessary, normal, everything.</summary>
    private void SetRadio(int level)
    {
        RadioSettings.Level = (RadioLevel)Math.Clamp(level, (int)RadioLevel.Off, (int)RadioLevel.Everything);
        _race?.Message($"Team radio: {RadioSettings.Name(RadioSettings.Level)} (+ / -)", Color.FromRgb(200, 200, 200), 1.5);
    }

    protected override void OnKeyUp(KeyEventArgs e)
    {
        _keys.Remove(e.Key);
        e.Handled = true;
    }

    protected override void OnLostFocus(Avalonia.Interactivity.RoutedEventArgs e)
    {
        _keys.Clear();
        base.OnLostFocus(e);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        Focus();
        base.OnPointerPressed(e);
    }

    // ------------------------------------------------------------------ rendering

    public override void Render(DrawingContext ctx)
    {
        var w = Bounds.Width;
        var h = Bounds.Height;
        if (_race == null || _visual == null)
        {
            ctx.FillRectangle(Brushes.Black, new Rect(0, 0, w, h));
            return;
        }

        var track = _race.Track;
        ctx.FillRectangle(_visual.GrassBrush, new Rect(0, 0, w, h));

        var world = Matrix.CreateTranslation(-_camera.X, -_camera.Y) * Matrix.CreateScale(_zoom, _zoom) *
                    Matrix.CreateTranslation(w / 2, h / 2);
        _visual.Wetness = _race.Weather.Wetness;
        _visual.Zoom = _zoom;
        var halfViewW = w / 2 / _zoom + 20;
        var halfViewH = h / 2 / _zoom + 20;
        var view = new Rect(_camera.X - halfViewW, _camera.Y - halfViewH, halfViewW * 2, halfViewH * 2);

        using (ctx.PushTransform(world))
        {
            DrawGrassGrid(ctx, view);
            _visual.DrawTrack(ctx, view, _race.PlayerPitBox);
            if ((_race.Player.PitRequested || _race.DriveThroughDue(_race.Player)) && !_race.Player.InPitLane && _race.Track.DistanceToPitEntry(_race.Player.TrackS) < 450)
                _visual.DrawPitEntryHint(ctx, _race.Time);
            DrawBrakeBoards(ctx, view);
            if (_showCornerHints) DrawCornerHintWorld(ctx);
            DrawSkidMarks(ctx, view);
            DrawLooseWheels(ctx);
            DrawSectorLights(ctx, view);
            // Cars under the bridge, then the bridge deck, then cars on it (figure-of-eight tracks).
            foreach (var upper in new[] { false, true })
            {
                DrawGhost(ctx, upper);
                if (_debug) DrawWakeCones(ctx, view, upper);
                DrawSpray(ctx, view, upper);
                foreach (var car in _race.Cars.OrderBy(c => c.IsPlayer ? 1 : 0))
                {
                    if ((!car.InPitLane && track.OnBridge(car.TrackS)) != upper) continue;
                    var p = new Point(car.Position.X, car.Position.Y);
                    if (!view.Contains(p)) continue;
                    DrawCar(ctx, car);
                }

                var sc = _race.SafetyCar.Car;
                if ((!sc.InPitLane && track.OnBridge(sc.TrackS)) == upper && view.Contains(new Point(sc.Position.X, sc.Position.Y))) DrawSafetyCar(ctx, sc);

                if (upper) continue;
                PitCrewVisual.Draw(ctx, _race, view);
                _visual.DrawBridge(ctx);
            }

            _visual.DrawScenery(ctx, view);
        }

        DrawRain(ctx, w, h);
        if (_tyreWorkView is TyreWorkView.Both or TyreWorkView.Bar) DrawTyreHeatBar(ctx, world);
        DrawNameTags(ctx, world, w, h);
        if (_showCornerHints) DrawCornerHintHud(ctx, world);
        DrawHud(ctx, w, h);
    }

    private static readonly IBrush SprayBrush = new ImmutableSolidColorBrush(Color.FromRgb(215, 225, 240));
    private static readonly IBrush GloomShade = new ImmutableSolidColorBrush(Color.FromArgb(90, 10, 18, 35)); // at its darkest
    private static readonly IPen RainPen = new ImmutablePen(new ImmutableSolidColorBrush(Color.FromArgb(110, 200, 220, 250)), 1.2);
    private double _rain; // how heavy the rain on the screen is: 1 = rain, 2 = thunderstorm
    private double _gloom; // how dark the sky makes it, 0..2
    private double _rainTime;

    /// <summary>Spray thrown up behind the cars on a wet track.</summary>
    private void DrawSpray(DrawingContext ctx, Rect view, bool upper)
    {
        var race = _race!;
        var wet = race.Weather.Wetness;
        if (wet < 0.15) return;
        foreach (var car in race.Cars)
        {
            var speed = car.Velocity.Length;
            if (speed < 15 || car.InPitLane || race.Track.OnBridge(car.TrackS) != upper) continue;
            var tail = car.WakeOrigin;
            if (!view.Contains(new Point(tail.X, tail.Y))) continue;
            var strength = wet * Math.Min(1, (speed - 15) / 45);
            for (var i = 0; i < 5; i++)
            {
                var back = 0.5 + i * 2.4 * (0.5 + 0.5 * strength) + 0.5 * Math.Sin(race.Time * 23 + i * 2.1 + car.Number);
                var side = 0.35 * Math.Sin(race.Time * 17 + i * 3.7 + car.Number * 1.3);
                var at = tail + car.WakeDirection * back + car.WakeDirection.Perp * side;
                using (ctx.PushOpacity(0.32 * strength * (1 - i / 5.5)))
                    ctx.DrawEllipse(SprayBrush, null, new Point(at.X, at.Y), 0.9 + 0.45 * i, 0.9 + 0.45 * i);
            }
        }
    }

    /// <summary>Clouds, rain and lightning over the picture, under the HUD: it comes and goes within a few seconds.</summary>
    private void DrawRain(DrawingContext ctx, double w, double h)
    {
        var race = _race!;
        var dt = Math.Clamp(race.Time - _rainTime, 0, 0.1); // stands still while paused
        var (rain, gloom) = race.Weather.Stage switch
        {
            WeatherStage.Sunny => (0.0, 0.0),
            WeatherStage.Cloudy => (0, 0.6),
            WeatherStage.LightRain => (0.3, 0.8),
            WeatherStage.Rain => (1, 1.2),
            _ => (2, 2)
        };
        if (race.Time - _rainTime is > 1 or < 0) (_rain, _gloom) = (rain, gloom); // a new session
        _rainTime = race.Time;
        _rain = MathUtil.MoveTowards(_rain, rain, dt / 5);
        _gloom = MathUtil.MoveTowards(_gloom, gloom, dt / 5);
        if (_gloom > 0)
            using (ctx.PushOpacity(_gloom / 2)) ctx.FillRectangle(GloomShade, new Rect(0, 0, w, h));
        if (race.Weather.Stage == WeatherStage.Thunderstorm) DrawLightning(ctx, w, h);
        if (_rain <= 0) return;
        var drops = (int)(170 * _rain);
        for (var i = 0; i < drops; i++)
        {
            // Every drop has its own speed, and falls again and again, each time somewhere else.
            var fallen = Scatter(i) + race.Time * (900 + 500 * Scatter(i + 0.5)) / (h + 60);
            var round = Math.Floor(fallen);
            var y = (fallen - round) * (h + 60) - 30;
            var x = Scatter(i * 7.1 + round % 1000 * 3.3) * (w + 40);
            ctx.DrawLine(RainPen, new Point(x, y), new Point(x - 4, y + 20));
        }
    }

    /// <summary>A soft flash over the whole picture, once in a while: in most of the 9 s slots, at any moment.</summary>
    private void DrawLightning(DrawingContext ctx, double w, double h)
    {
        const double every = 9, length = 0.6;
        var slot = Math.Floor(_rainTime / every);
        if (Scatter(slot + 0.3) < 0.3) return;
        var since = _rainTime - slot * every - Scatter(slot + 0.7) * (every - length);
        if (since is < 0 or > length) return;
        var strength = since < 0.05 ? since / 0.05 : 1 - (since - 0.05) / (length - 0.05);
        using (ctx.PushOpacity(0.28 * strength)) ctx.FillRectangle(SprayBrush, new Rect(0, 0, w, h));
    }

    /// <summary>A number 0..1 that looks random but is always the same for the same <paramref name="n"/>.</summary>
    private static double Scatter(double n)
    {
        var v = Math.Sin(n * 12.9898 + 4.1) * 43758.5453;
        return v - Math.Floor(v);
    }

    private const int WakeSlices = 10, WakeLayers = 4;
    private static readonly IBrush WakeBrush = new ImmutableSolidColorBrush(Color.FromRgb(70, 220, 255));
    private static readonly IPen WakePen = new ImmutablePen(new ImmutableSolidColorBrush(Color.FromArgb(150, 70, 220, 255)), 0.15);

    /// <summary>
    /// The wake cone in slices, from the tail (x = 0) to the end (x = 1): each slice fades with the distance, and
    /// the narrower layers on top of each other make the middle the brightest, as in <see cref="Car.WakeAt"/>.
    /// </summary>
    private static readonly (Geometry Shape, double Opacity)[] WakeParts =
        (from slice in Enumerable.Range(0, WakeSlices)
            from layer in Enumerable.Range(1, WakeLayers)
            select (WakePart((double)slice / WakeSlices, (slice + 1.0) / WakeSlices, (double)layer / WakeLayers),
                0.22 * (1 - (slice + 0.5) / WakeSlices))).ToArray();

    private static Geometry WakePart(double from, double to, double share)
    {
        double Half(double x) => share * (Physics.SlipstreamNearWidth + (Physics.SlipstreamFarWidth - Physics.SlipstreamNearWidth) * x);
        var geo = new StreamGeometry();
        using var g = geo.Open();
        g.BeginFigure(new Point(from, -Half(from)), true);
        g.LineTo(new Point(to, -Half(to)));
        g.LineTo(new Point(to, Half(to)));
        g.LineTo(new Point(from, Half(from)));
        g.EndFigure(true);
        return geo;
    }

    /// <summary>F3: the slipstream cone behind every car, brighter where it gives more tow.</summary>
    private void DrawWakeCones(DrawingContext ctx, Rect view, bool upper)
    {
        var race = _race!;
        var reach = view.Inflate(Physics.SlipstreamRange);
        foreach (var car in race.Cars)
        {
            var strength = car.WakeStrength;
            if (strength <= 0 || race.Track.OnBridge(car.TrackS) != upper) continue;
            var tail = car.WakeOrigin;
            if (!reach.Contains(new Point(tail.X, tail.Y))) continue;

            var place = Matrix.CreateRotation(car.WakeDirection.Angle) * Matrix.CreateTranslation(tail.X, tail.Y);
            using (ctx.PushTransform(Matrix.CreateScale(car.WakeLength, 1) * place))
                foreach (var (shape, opacity) in WakeParts)
                    using (ctx.PushOpacity(opacity * strength))
                        ctx.DrawGeometry(WakeBrush, null, shape);

            // The outline apart, so that the stretched cone does not stretch the pen.
            var length = car.WakeLength;
            const double near = Physics.SlipstreamNearWidth, far = Physics.SlipstreamFarWidth;
            using (ctx.PushTransform(place))
            {
                ctx.DrawLine(WakePen, new Point(0, -near), new Point(length, -far));
                ctx.DrawLine(WakePen, new Point(length, -far), new Point(length, far));
                ctx.DrawLine(WakePen, new Point(length, far), new Point(0, near));
            }
        }
    }

    /// <summary>
    /// F3, above the tyre window: everything that shapes the player's speed this instant. First what changes the top speed
    /// and the pull of the engine, then the forces, then the corner. The lines never move, so they can be read while driving.
    /// </summary>
    private void DrawSpeedWindow(DrawingContext ctx, double w, double h)
    {
        var race = _race!;
        var p = race.Player;
        var d = p.Dbg;
        const double kmh = 3.6, width = 236, rowH = 15, height = 352;
        var x = w - MinimapSize - 12 - 8 - width;
        var y = h - height - 12;
        if (_tyreWorkView is TyreWorkView.Both or TyreWorkView.Window) y -= TyreWindowHeight + 8;
        if (y < StandingsBottom(h) + 8) // no room above it (small window, many cars): to the left of it
        {
            x -= width + 8;
            y = h - height - 12;
        }

        ctx.FillRectangle(Hud.Panel, new Rect(x, y, width, height), 8);
        const double column = 160;
        void Left(double ry, string name, IBrush? brush = null) => Text(ctx, name, x + 12, ry, 12, brush ?? Hud.Grey, brush != null);
        void Right(double ry, string value, IBrush brush, double at = width - 12) => Text(ctx, value, x + at, ry, 12, brush, true, TextAlign.Right);
        void Line(double ry) => ctx.FillRectangle(Hud.BarBg, new Rect(x + 12, ry, width - 24, 1));

        Text(ctx, "SPEED NOW", x + 12, y + 8, 12, Hud.White, true);
        Text(ctx, "TOP", x + column, y + 9, 10, Hud.Grey, true, TextAlign.Right);
        Text(ctx, "ENGINE", x + width - 12, y + 9, 10, Hud.Grey, true, TextAlign.Right);

        // Factors, as a change in %; null: does not act there.
        var pulling = d.Engine > 0;
        var row = y + 28;
        void Factor(string name, double? top, double? engine)
        {
            void Cell(double? factor, double at)
            {
                if (factor is not { } f) return;
                var percent = (f - 1) * 100;
                var acts = Math.Abs(percent) >= 0.05;
                Right(row, acts ? percent.ToString("+0.0;-0.0") + "%" : "-", !acts ? Hud.Grey : percent < 0 ? Hud.Red : Hud.Green, at);
            }

            Left(row, name);
            Cell(top, column);
            Cell(engine, width - 12);
            row += rowH;
        }

        Factor("DRS", d.DrsTop, pulling ? d.Drs : 1);
        Factor("KERS", null, pulling ? d.Kers : 1);
        Factor("Slipstream", d.TowTop, null);
        Factor("Damage", d.DamageTop, pulling ? d.DamageAccel : 1);
        Factor("Off track", d.OffTrackTop, null);
        Factor("Gear", null, pulling ? d.Gear : 1);
        Factor("Fuel weight", null, pulling ? d.Mass : 1);
        Factor("Near top speed", null, pulling ? d.TopFade : 1);

        Line(row + 3);
        row += 9;
        Text(ctx, "FORCES", x + 12, row, 10, Hud.Grey, true);
        Text(ctx, "m/s²", x + width - 12, row, 10, Hud.Grey, true, TextAlign.Right);
        row += rowH;
        void Force(string name, double value, bool alarm = false)
        {
            var acts = Math.Abs(value) >= 0.05;
            Left(row, name, alarm ? Hud.Red : null);
            Right(row, acts ? value.ToString("+0.0;-0.0") : "-", !acts ? Hud.Grey : value < 0 ? Hud.Red : Hud.Green);
            row += rowH;
        }

        var limiter = d.Throttle > 0 && d.Gear == 0;
        Force(d.FuelEmpty ? "Engine: no fuel" : limiter ? "Engine: rev limiter" : $"Engine (throttle {d.Throttle * 100:0}%)", d.Engine, d.FuelEmpty || limiter);
        var locked = d.Brake > 0 && p.Brake > Physics.LockUpBrake;
        Force(locked ? $"Brakes locked ({p.Brake * 100:0}%)" : $"Brakes (pedal {p.Brake * 100:0}%)", -d.Brake, locked);
        Force("KERS charging", -d.KersHarvest);
        Force("Above top speed", -d.OverTop);
        Force("Sliding", -d.SlideScrub, d.SlideScrub >= 0.05);
        Force("Grass / gravel", -d.OffTrackDrag, d.OffTrackDrag >= 0.05);
        Force("Rolling and drag", -d.Rolling);
        Left(row, "Total", Hud.White);
        Right(row, d.Net.ToString("+0.0;-0.0;0.0"), d.Net < 0 ? Hud.Red : Hud.White);
        row += rowH;

        Line(row + 3);
        row += 7;
        Left(row, d.PitLimiter ? "Speed / pit limiter" : "Speed / top km/h");
        Right(row, $"{p.Speed * kmh:0} / {d.Top * kmh:0}", Hud.White);
        row += rowH;
        var full = d.Lat >= d.MaxLat - 0.05;
        Left(row, "Corner load / limit", full ? Hud.Red : null);
        Right(row, $"{d.Lat:0.0} / {d.MaxLat:0.0}", full ? Hud.Red : Hud.White);
        row += rowH;
        Left(row, "Grip");
        Right(row, $"{p.Grip * 100:0}%", Hud.White);
    }

    private void DrawGrassGrid(DrawingContext ctx, Rect view)
    {
        const double step = 40;
        var x0 = Math.Floor(view.Left / step) * step;
        var y0 = Math.Floor(view.Top / step) * step;
        for (var x = x0; x < view.Right; x += step)
            ctx.DrawLine(_visual!.GridPen, new Point(x, view.Top), new Point(x, view.Bottom));
        for (var y = y0; y < view.Bottom; y += step)
            ctx.DrawLine(_visual!.GridPen, new Point(view.Left, y), new Point(view.Right, y));
    }

    // ------------------------------------------------------------------ corner speed hint

    private static readonly IBrush HintYellowZone = new ImmutableSolidColorBrush(Color.FromArgb(70, 255, 210, 40));
    private static readonly IBrush HintRedZone = new ImmutableSolidColorBrush(Color.FromArgb(95, 255, 40, 40));
    private static readonly IPen HintYellowLine = new ImmutablePen(new ImmutableSolidColorBrush(Color.FromRgb(255, 210, 40)), 1.2);
    private static readonly IPen HintRedLine = new ImmutablePen(new ImmutableSolidColorBrush(Color.FromRgb(255, 50, 50)), 1.2);
    private static readonly IPen HintApexPen = new ImmutablePen(new ImmutableSolidColorBrush(Color.FromArgb(200, 255, 255, 255)), 0.6,
        new ImmutableDashStyle([2, 2], 0));

    /// <summary>
    /// Paints the braking zone on the asphalt: from the braking point (or the car, if it is already late)
    /// to the corner. Yellow = brake soon, red = too fast, brake now.
    /// </summary>
    private static readonly IBrush BoardFace = new SolidColorBrush(Color.FromRgb(245, 245, 240));
    private static readonly IPen BoardEdge = new Pen(new SolidColorBrush(Color.FromRgb(30, 30, 30)), 0.28);
    private static readonly IBrush BoardShadow = new SolidColorBrush(Color.FromArgb(70, 0, 0, 0));
    private static readonly Dictionary<int, FormattedText> BoardLabels = new();

    /// <summary>The 150 / 100 / 50 m distance boards before the braking corners.</summary>
    private void DrawBrakeBoards(DrawingContext ctx, Rect view)
    {
        var t = _race!.Track;
        foreach (var b in t.BrakeBoards)
        {
            var c = b.Position(t);
            if (!view.Contains(new Point(c.X, c.Y))) continue;
            const double w = 5.2, h = 3.0;
            ctx.DrawRectangle(BoardShadow, null, new Rect(c.X - w / 2 + 0.4, c.Y - h / 2 + 0.4, w, h));
            ctx.DrawRectangle(BoardFace, BoardEdge, new Rect(c.X - w / 2, c.Y - h / 2, w, h));
            if (!BoardLabels.TryGetValue(b.Distance, out var ft))
                BoardLabels[b.Distance] = ft = new FormattedText(b.Distance.ToString(), CultureInfo.InvariantCulture,
                    FlowDirection.LeftToRight, Hud.Bold, 2.2, Brushes.Black);
            ctx.DrawText(ft, new Point(c.X - ft.Width / 2, c.Y - ft.Height / 2));
        }
    }

    private void DrawCornerHintWorld(DrawingContext ctx)
    {
        var race = _race!;
        var a = race.PlayerAdvice;
        if (a.Level == CornerWarning.None) return;
        var t = race.Track;
        var p = race.Player;
        var late = a.Level == CornerWarning.Brake;
        var from = late ? p.TrackS + 3 : a.BrakeS;
        var to = a.CornerS;
        if (to - from < 2) return;

        var hw = t.HalfWidth - 0.6;
        var geo = new StreamGeometry();
        using (var g = geo.Open())
        {
            var n = Math.Max(2, (int)((to - from) / Track.Spacing));
            g.BeginFigure(P(t.PointAt(from, -hw)), true);
            for (var i = 1; i <= n; i++) g.LineTo(P(t.PointAt(from + (to - from) * i / n, -hw)));
            for (var i = n; i >= 0; i--) g.LineTo(P(t.PointAt(from + (to - from) * i / n, hw)));
            g.EndFigure(true);
        }

        ctx.DrawGeometry(late ? HintRedZone : HintYellowZone, null, geo);
        if (!late) ctx.DrawLine(HintYellowLine, P(t.PointAt(a.BrakeS, -hw)), P(t.PointAt(a.BrakeS, hw)));
        else ctx.DrawLine(HintRedLine, P(t.PointAt(from, -hw)), P(t.PointAt(from, hw)));
        ctx.DrawLine(HintApexPen, P(t.PointAt(a.CornerS, -hw)), P(t.PointAt(a.CornerS, hw)));
    }

    /// <summary>Badge above the player's car with the target corner speed.</summary>
    private void DrawCornerHintHud(DrawingContext ctx, Matrix world)
    {
        var race = _race!;
        var a = race.PlayerAdvice;
        if (a.Level == CornerWarning.None || race.State != RaceState.Running) return;
        var sp = new Point(race.Player.Position.X, race.Player.Position.Y).Transform(world);
        var target = a.TargetSpeed * 3.6;
        var gear = Physics.IdealGear(a.TargetSpeed);
        if (a.Level == CornerWarning.Brake)
        {
            var blink = (int)(race.Time * 6) % 2 == 0;
            Text(ctx, $"BRAKE!  {target:0} km/h · gear {gear}", sp.X, sp.Y - 62, 20, blink ? Hud.Red : Hud.White, true, TextAlign.Center,
                Hud.Panel);
        }
        else
        {
            var toBrake = Math.Max(0, a.BrakeS - race.Player.TrackS);
            Text(ctx, $"Corner {target:0} km/h · gear {gear} · brake in {toBrake:0} m", sp.X, sp.Y - 58, 14, Hud.Yellow, true,
                TextAlign.Center, Hud.Panel);
        }
    }

    private static readonly IPen SkidPen = new ImmutablePen(new ImmutableSolidColorBrush(Color.FromArgb(90, 20, 20, 20)), 0.45);

    private void DrawSkidMarks(DrawingContext ctx, Rect view)
    {
        view = view.Deflate(14); // there can be thousands: only what is really on the screen (the view has a 20 m margin)
        foreach (var car in _race!.Cars)
        {
            foreach (var m in car.SkidMarks)
            {
                if (!view.Contains(P(m.A))) continue;
                var dir = (m.B - m.A).Normalized().Perp * 0.8;
                ctx.DrawLine(SkidPen, P(m.A + dir), P(m.B + dir));
                ctx.DrawLine(SkidPen, P(m.A - dir), P(m.B - dir));
            }
        }
    }

    /// <summary>Wheels torn off in a crash, rolling away or lying around.</summary>
    private void DrawLooseWheels(DrawingContext ctx)
    {
        foreach (var w in _race!.LooseWheels)
            using (ctx.PushTransform(Matrix.CreateRotation(w.Angle) * Matrix.CreateTranslation(w.Position.X, w.Position.Y)))
            {
                ctx.FillRectangle(TyreBrush, new Rect(-0.5, -0.25, 1.0, 0.5), 0.1f);
                ctx.FillRectangle(RimBrush, new Rect(-0.2, -0.12, 0.4, 0.24));
            }
    }

    private static Point P(Vec2 v) => new(v.X, v.Y);

    private static readonly IBrush ShadowBrush = new ImmutableSolidColorBrush(Color.FromArgb(70, 0, 0, 0));
    private static readonly IBrush TyreBrush = new ImmutableSolidColorBrush(Color.FromRgb(20, 20, 20));
    private static readonly IBrush RimBrush = new ImmutableSolidColorBrush(Color.FromRgb(170, 170, 175));
    private static readonly IBrush SparkBrush = new ImmutableSolidColorBrush(Color.FromRgb(255, 190, 60));
    private static readonly IBrush CockpitBrush = new ImmutableSolidColorBrush(Color.FromRgb(25, 25, 35));
    private static readonly IBrush HelmetBrush = new ImmutableSolidColorBrush(Color.FromRgb(250, 220, 40));
    private static readonly IBrush DrsFlapBrush = new ImmutableSolidColorBrush(Color.FromRgb(80, 210, 255));
    private static readonly IBrush RearLightCore = new ImmutableSolidColorBrush(Color.FromRgb(255, 40, 40));
    private static readonly IBrush RearLightHalo = new ImmutableSolidColorBrush(Color.FromArgb(110, 255, 0, 0));
    private static readonly IBrush RearLightGlow = new ImmutableSolidColorBrush(Color.FromArgb(45, 255, 0, 0));

    /// <summary>
    /// Red rear light (in car space, behind the wing): slow blink = accelerating without KERS (battery empty or
    /// mode 0), fast blink = auto charging (off the throttle). Off otherwise.
    /// </summary>
    private void DrawRearLight(DrawingContext ctx, Car car)
    {
        var noKers = (car.KersBattery <= 0 || car.KersMode == 0) && car.Throttle > 0.5 && car.Speed > 1 && !car.InPitLane;
        var hz = car.KersCoastHarvesting ? 7.0 : noKers ? 1.6 : 0;
        if (hz == 0 || (int)(_race!.Time * hz * 2) % 2 == 1) return;
        var c = new Point(-2.75, 0);
        ctx.DrawEllipse(RearLightGlow, null, c, 1.4, 1.4);
        ctx.DrawEllipse(RearLightHalo, null, c, 0.75, 0.75);
        ctx.DrawEllipse(RearLightCore, null, c, 0.32, 0.32);
    }
    private static readonly IPen BodyOutline = new ImmutablePen(new ImmutableSolidColorBrush(Color.FromArgb(160, 0, 0, 0)), 0.15);

    private static readonly IBrush BlueFlagBrush = new ImmutableSolidColorBrush(Color.FromRgb(60, 140, 255));
    private static readonly IPen DangerPen = new ImmutablePen(new ImmutableSolidColorBrush(Color.FromRgb(255, 210, 40)), 0.6);
    private static readonly IBrush VscBrush = new ImmutableSolidColorBrush(Color.FromArgb(235, 235, 180, 20));

    private static readonly IImmutableBrush LightAmber = new ImmutableSolidColorBrush(Color.FromRgb(255, 170, 0));
    private static readonly IImmutableBrush LightDark = new ImmutableSolidColorBrush(Color.FromRgb(60, 62, 70));
    private static readonly IImmutableBrush LightYellow = new ImmutableSolidColorBrush(Color.FromRgb(255, 225, 40));
    private static readonly IImmutableBrush GlassBrush = new ImmutableSolidColorBrush(Color.FromRgb(40, 48, 62));

    /// <summary>The safety car: a road car with a light bar, flashing while it is out.</summary>
    private void DrawSafetyCar(DrawingContext ctx, Car car)
    {
        using var turn = ctx.PushTransform(Matrix.CreateRotation(car.Heading) * Matrix.CreateTranslation(car.Position.X, car.Position.Y));
        ctx.FillRectangle(ShadowBrush, new Rect(-2.3, -0.85, 4.9, 2.1), 0.6f);
        ctx.DrawRectangle(new ImmutableSolidColorBrush(car.Color), BodyOutline, new Rect(-2.35, -1, 4.7, 2), 0.6, 0.6);
        ctx.FillRectangle(GlassBrush, new Rect(-1.5, -0.8, 2.4, 1.6), 0.4f);
        ctx.FillRectangle(new ImmutableSolidColorBrush(car.Color), new Rect(-1.0, -0.75, 1.3, 1.5), 0.2f);
        var on = !_race!.SafetyCar.Parked || _race.ScActive;
        var first = (int)(_race.Time * 5) % 2 == 0;
        ctx.FillRectangle(on && first ? LightAmber : LightDark, new Rect(-0.5, -0.7, 0.4, 0.65), 0.1f);
        ctx.FillRectangle(on && !first ? LightAmber : LightDark, new Rect(-0.5, 0.05, 0.4, 0.65), 0.1f);
    }

    /// <summary>A light on both sides of the track where a sector starts: flashing yellow while there is danger in it.</summary>
    private void DrawSectorLights(DrawingContext ctx, Rect view)
    {
        var track = _race!.Track;
        for (var i = 0; i < track.SectorCount; i++)
        {
            var yellow = _race.IsYellow(i) && (int)(_race.Time * 5) % 2 == 0;
            foreach (var side in new[] { -1, 1 })
            {
                var at = track.PointAt(i * track.SectorLength, side * (track.HalfWidth + 1.6));
                if (!view.Contains(new Point(at.X, at.Y))) continue;
                if (yellow) using (ctx.PushOpacity(0.35)) ctx.DrawEllipse(LightYellow, null, new Point(at.X, at.Y), 2.2, 2.2);
                ctx.DrawEllipse(yellow ? LightYellow : LightDark, BodyOutline, new Point(at.X, at.Y), 0.9, 0.9);
            }
        }
    }

    private void DrawCar(DrawingContext ctx, Car car)
    {
        // Blue flag: pulsing blue ring around the car that has to let a faster one through.
        if (car.BlueFlag)
        {
            var pulse = 0.5 + 0.5 * Math.Sin(_race!.Time * 10);
            var ring = new Pen(BlueFlagBrush, 0.35 + 0.25 * pulse);
            using (ctx.PushOpacity(0.55 + 0.45 * pulse))
                ctx.DrawEllipse(null, ring, new Point(car.Position.X, car.Position.Y), 4.2 + 0.6 * pulse, 4.2 + 0.6 * pulse);
        }

        // Yellow ring: in danger, may be passed under the VSC, the SC and in a yellow sector. The player's own car only gets one, flashing, when it is stuck.
        if (car.IsPlayer ? car.Stranded && (int)(_race!.Time * 4) % 2 == 0 : car.MayBePassed)
            ctx.DrawEllipse(null, DangerPen, new Point(car.Position.X, car.Position.Y), 4.6, 4.6);

        var m = Matrix.CreateRotation(car.Heading) * Matrix.CreateTranslation(car.Position.X, car.Position.Y);
        using var opacity = ctx.PushOpacity(car.GhostTimer > 0 ? car.Finished ? 0.8 : 0.5 : 1.0);
        using (ctx.PushTransform(m))
        {
            var body = new ImmutableSolidColorBrush(car.Color);
            var dark = new ImmutableSolidColorBrush(Darken(car.Color, 0.6));
            ctx.FillRectangle(ShadowBrush, new Rect(-2.2, -0.8, 4.8, 2.0), 0.6f);


            // Wheels (front ones steer); one may have been torn off
            var lost = car.LostWheel;
            if (lost != WheelPosition.RearLeft) ctx.FillRectangle(TyreBrush, new Rect(-2.0, -1.15, 1.0, 0.45));
            if (lost != WheelPosition.RearRight) ctx.FillRectangle(TyreBrush, new Rect(-2.0, 0.7, 1.0, 0.45));
            var steer = car.SteerAngle * 0.4;
            foreach (var side in new[] { -0.925, 0.925 })
            {
                if (lost == (side < 0 ? WheelPosition.FrontLeft : WheelPosition.FrontRight)) continue;
                using (ctx.PushTransform(Matrix.CreateRotation(steer) * Matrix.CreateTranslation(1.35, side)))
                    ctx.FillRectangle(TyreBrush, new Rect(-0.45, -0.2, 0.9, 0.4));
            }

            // Three wheels: sparks fly where the floor scrapes along the ground
            if (car.HasLostWheel && car.Speed > 3)
            {
                var x = lost is WheelPosition.FrontLeft or WheelPosition.FrontRight ? 1.3 : -1.5;
                for (var i = 0; i < 5; i++)
                {
                    var f = (_race!.Time * 3 + i * 0.2) % 1;
                    var r = 0.16 * (1 - f);
                    ctx.DrawEllipse(SparkBrush, null, new Point(x - f * 4, car.LostWheelSide * (0.8 + f * Math.Sin(i * 2.4))), r, r);
                }
            }

            // Body
            if (car.DrsOpen)
            {
                // Rear wing with the flap open: two thin elements with a gap.
                ctx.FillRectangle(dark, new Rect(-2.45, -0.95, 0.18, 1.9));
                ctx.FillRectangle(DrsFlapBrush, new Rect(-2.12, -0.95, 0.14, 1.9));
            }
            else
            {
                ctx.FillRectangle(dark, new Rect(-2.45, -0.95, 0.5, 1.9)); // rear wing
            }
            ctx.DrawRectangle(body, BodyOutline, new Rect(-2.0, -0.6, 3.6, 1.2), 0.5, 0.5);
            ctx.FillRectangle(body, new Rect(1.4, -0.25, 0.9, 0.5), 0.2f); // nose
            ctx.FillRectangle(dark, new Rect(2.05, -1.0, 0.3, 2.0)); // front wing
            ctx.FillRectangle(body, new Rect(-1.3, -0.85, 1.4, 1.7), 0.3f); // sidepods
            ctx.DrawEllipse(CockpitBrush, null, new Point(-0.1, 0), 0.75, 0.35);
            ctx.DrawEllipse(car.IsPlayer ? HelmetBrush : body, null, new Point(-0.2, 0), 0.28, 0.28);
            DrawRearLight(ctx, car); // on top, so the wing doesn't hide it
        }
    }

    private static readonly IBrush GhostBrush = new ImmutableSolidColorBrush(Color.FromRgb(170, 225, 255));

    /// <summary>The player's fastest lap (all times or this session), as a see-through car (on the level it was on at a bridge).</summary>
    private void DrawGhost(DrawingContext ctx, bool upper)
    {
        var rec = _race!.Ghost;
        if (!rec.Running || rec.Ghost is not { } ghost || rec.LapTime > ghost.Time) return;
        var (pos, heading, distance) = ghost.At(rec.LapTime);
        if (_race.Track.OnBridge(distance) != upper) return;
        using var opacity = ctx.PushOpacity(0.45);
        using (ctx.PushTransform(Matrix.CreateRotation(heading) * Matrix.CreateTranslation(pos.X, pos.Y)))
        {
            foreach (var side in new[] { -1.15, 0.7 })
            {
                ctx.FillRectangle(GhostBrush, new Rect(-2.0, side, 1.0, 0.45));
                ctx.FillRectangle(GhostBrush, new Rect(0.9, side, 0.9, 0.45));
            }
            ctx.FillRectangle(GhostBrush, new Rect(-2.45, -0.95, 0.4, 1.9)); // rear wing
            ctx.FillRectangle(GhostBrush, new Rect(-2.0, -0.6, 3.9, 1.2), 0.5f);
            ctx.FillRectangle(GhostBrush, new Rect(2.0, -1.0, 0.35, 2.0)); // front wing
            ctx.DrawEllipse(CockpitBrush, null, new Point(-0.1, 0), 0.75, 0.35);
        }
    }

    /// <summary>Under the position panel: time gained or lost to the ghost at this point of the lap.</summary>
    private void DrawGhostDelta(DrawingContext ctx)
    {
        var rec = _race!.Ghost;
        if (rec.Ghost is not { } ghost) return;
        ctx.FillRectangle(Hud.Panel, new Rect(12, 180, 250, 30), 8);
        Text(ctx, $"{(rec.Source == GhostSource.Session ? "SESSION GHOST" : "GHOST")} {MathUtil.FormatTime(ghost.Time)}", 24, 187, 12, GhostBrush, true);
        if (!rec.Running || double.IsNaN(rec.Delta)) return;
        Text(ctx, rec.Delta.ToString("+0.00;-0.00;0.00"), 250, 184, 16, rec.Delta <= 0 ? Hud.Green : Hud.Red, true, TextAlign.Right);
    }

    /// <summary>Team radio: the engineer's message, wrapped, on the left between the two panels.</summary>
    private void DrawRadio(DrawingContext ctx)
    {
        var radio = _race!.Radio;
        if (!radio.IsTalking) return;
        var lines = new List<string> { "" };
        foreach (var word in radio.Text.Split(' '))
        {
            if (lines[^1].Length + word.Length > 34) lines.Add("");
            lines[^1] += (lines[^1].Length > 0 ? " " : "") + word;
        }

        var y = _race.Ghost.Ghost != null ? 214.0 : 180.0; // under the position panel, and the ghost panel when there is one
        ctx.FillRectangle(Hud.Panel, new Rect(12, y, 290, 34 + lines.Count * 18), 8);
        ctx.FillRectangle(Hud.Cyan, new Rect(12, y + 6, 4, 22 + lines.Count * 18), 2);
        Text(ctx, "TEAM RADIO", 26, y + 7, 11, Hud.Cyan, true);
        for (var i = 0; i < lines.Count; i++) Text(ctx, lines[i], 26, y + 25 + i * 18, 14, Hud.White, true);
    }

    private static Color Darken(Color c, double f) => Color.FromRgb((byte)(c.R * f), (byte)(c.G * f), (byte)(c.B * f));

    private void DrawNameTags(DrawingContext ctx, Matrix world, double w, double h)
    {
        foreach (var car in _race!.Cars)
        {
            if (car.IsPlayer) continue;
            var sp = new Point(car.Position.X, car.Position.Y).Transform(world);
            if (sp.X < -50 || sp.Y < -50 || sp.X > w + 50 || sp.Y > h + 50) continue;
            var pos = _race.PositionOf(car);
            var angry = _race.Player.Ai == null && car.GrudgeAgainst(_race.Player) >= Physics.GrudgeRival; // holds a grudge against the player
            Text(ctx, angry ? $"P{pos} {car.Name} - ANGRY" : $"P{pos} {car.Name}", sp.X, sp.Y - 26, 11, angry ? Hud.Red : Hud.White, true, TextAlign.Center, Hud.TagBg);
        }
    }

    private static readonly IBrush RpmGreen = new ImmutableSolidColorBrush(Color.FromRgb(70, 220, 90));
    private static readonly IBrush RpmYellow = new ImmutableSolidColorBrush(Color.FromRgb(255, 215, 60));
    private static readonly IBrush RpmRed = new ImmutableSolidColorBrush(Color.FromRgb(255, 45, 45));
    private static readonly IBrush RpmOff = new ImmutableSolidColorBrush(Color.FromArgb(90, 255, 255, 255));
    private static readonly IPen RpmRedPen = new ImmutablePen(new ImmutableSolidColorBrush(Color.FromRgb(255, 45, 45)), 2);

    /// <summary>Segmented rev counter across the status panel; red segments and a flashing outline near the limiter.</summary>
    private void DrawRpmBar(DrawingContext ctx, Car p, double x, double y, double width)
    {
        const int segments = 30;
        const double segGap = 1.5, barH = 10;
        var segW = (width - (segments - 1) * segGap) / segments;
        var rpm = p.Rpm;
        var redline = rpm >= Physics.RedlineRpm;
        if (redline && (int)(_race!.Time * 10) % 2 == 0)
            ctx.DrawRectangle(null, RpmRedPen, new Rect(x - 3, y - 3, width + 6, barH + 6), 3, 3);

        var frac = (rpm - Physics.IdleRpm * 0.5) / (Physics.MaxRpm - Physics.IdleRpm * 0.5);
        var lit = (int)Math.Round(Math.Clamp(frac, 0, 1) * segments);
        var redFrom = (Physics.RedlineRpm - Physics.IdleRpm * 0.5) / (Physics.MaxRpm - Physics.IdleRpm * 0.5);
        for (var i = 0; i < segments; i++)
        {
            var f = (i + 0.5) / segments;
            IBrush brush = i >= lit ? RpmOff : f >= redFrom ? RpmRed : f >= redFrom - 0.2 ? RpmYellow : RpmGreen;
            ctx.FillRectangle(brush, new Rect(x + i * (segW + segGap), y, segW, barH), 1);
        }

        Text(ctx, $"{rpm:0} rpm", x + width, y + barH + 2, 9, redline ? Hud.Red : Hud.Grey, false, TextAlign.Right);
        if (redline) Text(ctx, "LIMIT", x, y + barH + 2, 9, Hud.Red, true);
    }

    // ------------------------------------------------------------------ HUD

    private enum TextAlign
    {
        Left,
        Center,
        Right
    }

    private static class Hud
    {
        public static readonly ImmutableSolidColorBrush Panel = new ImmutableSolidColorBrush(Color.FromArgb(205, 12, 14, 20));
        public static readonly ImmutableSolidColorBrush TagBg = new ImmutableSolidColorBrush(Color.FromArgb(140, 0, 0, 0));
        public static readonly ImmutableSolidColorBrush White = new(Colors.White);
        public static readonly ImmutableSolidColorBrush Black = new(Color.FromRgb(20, 20, 24));
        public static readonly ImmutableSolidColorBrush Grey = new ImmutableSolidColorBrush(Color.FromRgb(170, 175, 185));
        public static readonly ImmutableSolidColorBrush Yellow = new ImmutableSolidColorBrush(Color.FromRgb(255, 215, 60));
        public static readonly ImmutableSolidColorBrush Red = new ImmutableSolidColorBrush(Color.FromRgb(235, 50, 50));
        public static readonly ImmutableSolidColorBrush Green = new ImmutableSolidColorBrush(Color.FromRgb(70, 220, 90));
        public static readonly ImmutableSolidColorBrush Orange = new ImmutableSolidColorBrush(Color.FromRgb(255, 150, 30));
        public static readonly ImmutableSolidColorBrush Cyan = new ImmutableSolidColorBrush(Color.FromRgb(80, 210, 255));
        public static readonly ImmutableSolidColorBrush Blue = new ImmutableSolidColorBrush(Color.FromRgb(90, 155, 255));
        public static readonly ImmutableSolidColorBrush Purple = new ImmutableSolidColorBrush(Color.FromRgb(190, 110, 255));
        public static readonly ImmutableSolidColorBrush BarBg = new ImmutableSolidColorBrush(Color.FromArgb(120, 255, 255, 255));
        public static readonly ImmutableSolidColorBrush Highlight = new ImmutableSolidColorBrush(Color.FromArgb(110, 230, 30, 30));
        public static readonly ImmutableSolidColorBrush Dim = new ImmutableSolidColorBrush(Color.FromArgb(150, 0, 0, 0));
        public static readonly ImmutableSolidColorBrush LightOff = new ImmutableSolidColorBrush(Color.FromRgb(40, 40, 40));
        public static readonly Typeface Normal = new(FontFamily.Default);
        public static readonly Typeface Bold = new(FontFamily.Default, FontStyle.Normal, FontWeight.Bold);
    }

    private static Size Text(DrawingContext ctx, string text, double x, double y, double size, IBrush brush, bool bold = false,
        TextAlign align = TextAlign.Left, IBrush? background = null)
    {
        var ft = TextCache.Get(text, size, brush, bold);
        var tx = align switch
        {
            TextAlign.Center => x - ft.Width / 2,
            TextAlign.Right => x - ft.Width,
            _ => x
        };
        if (background != null) ctx.FillRectangle(background, new Rect(tx - 4, y - 1, ft.Width + 8, ft.Height + 2), 3);
        ft.Draw(ctx, new Point(tx, y));
        return new Size(ft.Width, ft.Height);
    }

    /// <summary>Text in a smaller size when it would be wider than <paramref name="maxWidth"/> (long driver names).</summary>
    private static void FitText(DrawingContext ctx, string text, double x, double y, double size, double maxWidth, IBrush brush, bool bold = false,
        TextAlign align = TextAlign.Left)
    {
        var width = TextCache.Get(text, size, brush, bold).Width;
        var fitted = width > maxWidth ? Math.Max(6, Math.Floor(size * maxWidth / width * 2) / 2) : size;
        Text(ctx, text, x, y + (size - fitted) * 0.6, fitted, brush, bold, align);
    }

    private static IBrush CompoundBrush(TyreCompound c) => c switch { TyreCompound.Soft => Hud.Red, TyreCompound.Hard => Hud.White, TyreCompound.Intermediate => Hud.Green, _ => Hud.Blue };

    private static string CompoundLetter(TyreCompound c) => Physics.CompoundName(c)[..1];

    private void DrawHud(DrawingContext ctx, double w, double h)
    {
        var race = _race!;
        var p = race.Player;

        // ---- Top-left: position / laps / times
        ctx.FillRectangle(Hud.Panel, new Rect(12, 12, 250, 164), 8);
        var pos = race.PositionOf(p);
        Text(ctx, "POS", 24, 20, 12, Hud.Grey, true);
        Text(ctx, $"{pos}/{race.Cars.Count}", 24, 34, 34, Hud.White, true);
        if (race.Settings.Session == SessionType.Practice)
        {
            Text(ctx, "PRACTICE", 140, 20, 12, Hud.Grey, true);
            Text(ctx, $"{(int)race.Time / 60}:{(int)race.Time % 60:00}", 140, 34, 34, Hud.White, true);
        }
        else if (race.Settings.Session == SessionType.Qualifying)
        {
            Text(ctx, "QUALIFYING", 140, 20, 12, Hud.Grey, true);
            var tr = race.TimeRemaining;
            Text(ctx, tr > 0 ? $"{(int)tr / 60}:{(int)tr % 60:00}" : "FLAG", 140, 34, 34, tr > 0 ? tr < 60 ? Hud.Yellow : Hud.White : Hud.Yellow, true);
        }
        else if (race.Settings.Mode == RaceMode.Laps)
        {
            Text(ctx, "LAP", 140, 20, 12, Hud.Grey, true);
            Text(ctx, $"{Math.Clamp(p.LapsCompleted + 1, 1, race.Settings.Laps)}/{race.Settings.Laps}", 140, 34, 34, Hud.White, true);
        }
        else
        {
            Text(ctx, $"TIME LEFT   LAP {p.LapsCompleted + 1}", 140, 20, 12, Hud.Grey, true);
            var tr = race.TimeRemaining;
            Text(ctx, tr > 0 ? $"{(int)tr / 60}:{(int)tr % 60:00}" : "FINAL", 140, 34, 34, tr > 0 ? Hud.White : Hud.Yellow, true);
        }

        var current = race.State == RaceState.Countdown ? 0 : race.Time - p.LapStartTime;
        Text(ctx, "Lap", 24, 84, 13, Hud.Grey);
        if (race.IsOpenSession && (p.InPitLane || !p.LapValid))
            Text(ctx, p.Finished ? "--" : p.InPitLane ? "IN THE PITS" : "OUT LAP", 90, 84, 13, Hud.Grey, true);
        else
            Text(ctx, p.Finished ? "--" : MathUtil.FormatTime(current), 90, 84, 13, Hud.White, true);
        Text(ctx, "Last", 24, 106, 13, Hud.Grey);
        Text(ctx, MathUtil.FormatTime(p.LastLap), 90, 106, 13, Hud.White, true);
        Text(ctx, "Best", 24, 128, 13, Hud.Grey);
        var overallBest = race.Cars.Where(c => !double.IsNaN(c.BestLap)).Select(c => c.BestLap).DefaultIfEmpty(double.NaN).Min();
        Text(ctx, MathUtil.FormatTime(p.BestLap), 90, 128, 13, !double.IsNaN(p.BestLap) && p.BestLap <= overallBest ? Hud.Purple : Hud.White, true);
        Text(ctx, "Record", 24, 150, 13, Hud.Grey);
        var record = race.TrackRecord;
        Text(ctx, double.IsNaN(record) ? "--" : MathUtil.FormatTime(record), 90, 150, 13, Hud.Purple, true);
        Text(ctx, race.Track.Definition.Name, 250, 150, 11, Hud.Grey, false, TextAlign.Right);

        if (!_slowHud.IsVisible) DrawSlowHud(ctx, w, h);
        DrawCarStatus(ctx, h);
        if (_tyreWorkView is TyreWorkView.Both or TyreWorkView.Window) DrawTyreWork(ctx, w, h);
        if (_debug) DrawSpeedWindow(ctx, w, h);
        DrawGhostDelta(ctx);
        DrawRadio(ctx);
        DrawLightsAndMessages(ctx, w, h);

        if (_showGuide)
        {
            ctx.FillRectangle(Hud.Dim, new Rect(0, 0, w, h));
            var panel = new Rect(20, 20, w - 40, h - 40);
            ctx.FillRectangle(Hud.Panel, panel, 12);
            Text(ctx, "CONTROLS", 44, 34, 26, Hud.White, true);
            Text(ctx, "F1 or ESC - back to the game (paused while this is open)", w - 44, 42, 13, Hud.Grey, false, TextAlign.Right);
            KeyboardGuide.Draw(ctx, new Rect(44, 84, w - 88, h - 128), race.Settings.ManualGearbox);
        }
        else if (race.Skipping) DrawSkipping(ctx, w, h);
        else if (race.Paused) DrawPause(ctx, w, h);
        else if (ResultsShown(race))
        {
            if (race.IsOpenSession) DrawQualifyingResults(ctx, w, h);
            else DrawResults(ctx, w, h);
        }
    }

    private const double SlowHudInterval = 1.0 / 15;
    private readonly SlowHud _slowHud;
    private double _hudAge; // seconds since the slow part was drawn

    /// <summary>
    /// Standings and minimap: a layer of its own, drawn again only 15 times a second. (Recording them in a DrawingGroup made so
    /// many objects that the garbage collector stopped the game for a few ms, several times a second.)
    /// </summary>
    private sealed class SlowHud(RaceCanvas owner) : Control
    {
        public override void Render(DrawingContext ctx) => owner.DrawSlowHud(ctx, Bounds.Width, Bounds.Height);
    }

    /// <summary>A panel over the whole screen: the slow part is then drawn below it by the canvas, its own layer would be on top.</summary>
    private bool OverlayShown => _race is { } race && (_showGuide || race.Skipping || race.Paused || ResultsShown(race));

    private static bool ResultsShown(Race race) => race.State == RaceState.Finished && race.Time - race.PlayerFinishedAt >= Race.ResultsDelay;

    private void DrawSlowHud(DrawingContext ctx, double w, double h)
    {
        if (_race == null) return;
        DrawStandings(ctx, w, h);
        DrawMinimap(ctx, w, h);
    }

    /// <summary>Big fields: tighter rows, so the list ends above the minimap and the weather at the bottom right.</summary>
    private double StandingsRowHeight(double h) =>
        Math.Clamp((h - MinimapSize - WeatherStripHeight - 24 - 12 - 30 - 12) / Math.Max(1, _race!.Standings.Count), 15, 22);

    private double StandingsBottom(double h) => 12 + 30 + _race!.Standings.Count * StandingsRowHeight(h);

    private void DrawStandings(DrawingContext ctx, double w, double h)
    {
        var race = _race!;
        var width = 286.0;
        var x = w - width - 12;
        var rowH = StandingsRowHeight(h);
        ctx.FillRectangle(Hud.Panel, new Rect(x, 12, width, StandingsBottom(h) - 12), 8);
        if (race.IsOpenSession)
        {
            DrawSessionTimes(ctx, x, width, rowH);
            return;
        }

        Text(ctx, race.FlagOut ? "CHEQUERED FLAG" : "STANDINGS", x + 12, 18, 12, race.FlagOut ? Hud.Yellow : Hud.Grey, true);
        Text(ctx, "LAP", x + 130, 19, 10, Hud.Grey, true, TextAlign.Center);
        Text(ctx, "STINT", x + 146, 19, 10, Hud.Grey, true); // tyre and laps since the last pit stop
        FitText(ctx, _gapsToLeader ? "TO LEADER" : $"TO {race.Player.Name.ToUpperInvariant()}", x + width - 12, 19, 10, 88, Hud.Grey, true, TextAlign.Right);
        var leaderLap = race.Standings.Count > 0 ? race.CurrentLap(race.Standings[0]) : 1;
        for (var i = 0; i < race.Standings.Count; i++)
        {
            var c = race.Standings[i];
            var y = 40 + i * rowH;
            if (c.IsPlayer) ctx.FillRectangle(Hud.Highlight, new Rect(x + 4, y - 2, width - 8, rowH), 4);
            Text(ctx, $"{i + 1}", x + 24, y, 13, Hud.White, true, TextAlign.Right);
            ctx.FillRectangle(new ImmutableSolidColorBrush(c.Color), new Rect(x + 30, y + 2, 4, 14));
            FitText(ctx, c.Name, x + 40, y, 13, 74, Hud.White, c.IsPlayer);
            var lap = race.CurrentLap(c);
            Text(ctx, $"{lap}", x + 130, y + 1, 11, lap < leaderLap ? Hud.Grey : Hud.White, false, TextAlign.Center); // grey: lapped
            Text(ctx, CompoundLetter(c.Compound), x + 148, y, 12, CompoundBrush(c.Compound), true);
            Text(ctx, $"{c.LapsSincePit}", x + 160, y + 1, 11, Hud.Grey); // laps since the last pit stop
            if (c.Disqualified) Text(ctx, "DSQ", x + 184, y, 11, Hud.Red, true);
            else if (c.Pit == PitPhase.TowPenalty) Text(ctx, "TOW", x + 184, y, 11, Hud.Orange, true);
            else if (c.Stranded) Text(ctx, "STUCK", x + 184, y, 11, Hud.Yellow, true);
            else if (c.InPitLane) Text(ctx, "PIT", x + 184, y, 11, Hud.Yellow, true);
            else if (c.Finished) Text(ctx, "FIN", x + 184, y, 11, Hud.White, true);
            else if (race.Limits.Owed(c) > 0) Text(ctx, "CUT", x + 184, y, 11, Hud.Orange, true); // has to give time back
            else if (c.DriveThroughs > 0) Text(ctx, "PEN", x + 184, y, 11, Hud.Red, true); // drive-through to serve
            else if (c.DrsOpen) Text(ctx, "DRS", x + 184, y, 11, Hud.Cyan, true);
            var close = Math.Abs(race.TimeGap(c, race.Player)) <= Race.DrsGapSeconds; // within DRS range of the player: highlight (also with the gaps to the leader)
            var gap = _gapsToLeader && i == 0 ? "Leader" : race.TimeGapText(c, _gapsToLeader ? race.Standings[0] : race.Player);
            Text(ctx, gap, x + width - 12, y, 12, close ? Hud.White : Hud.Grey, close, TextAlign.Right);
        }
    }

    /// <summary>Practice / qualifying: position by best lap, with the time, the tyres and where each car is.</summary>
    private void DrawSessionTimes(DrawingContext ctx, double x, double width, double rowH)
    {
        var race = _race!;
        var title = race.Settings.Session == SessionType.Practice ? "PRACTICE - BEST LAPS" : race.FlagOut ? "CHEQUERED FLAG" : "QUALIFYING";
        Text(ctx, title, x + 12, 18, 12, race.FlagOut ? Hud.Yellow : Hud.Grey, true);
        var fastest = race.Standings.Select(c => c.BestLap).Where(t => !double.IsNaN(t)).DefaultIfEmpty(double.NaN).Min();
        for (var i = 0; i < race.Standings.Count; i++)
        {
            var c = race.Standings[i];
            var y = 40 + i * rowH;
            if (c.IsPlayer) ctx.FillRectangle(Hud.Highlight, new Rect(x + 4, y - 2, width - 8, rowH), 4);
            Text(ctx, $"{i + 1}", x + 24, y, 13, Hud.White, true, TextAlign.Right);
            ctx.FillRectangle(new ImmutableSolidColorBrush(c.Color), new Rect(x + 30, y + 2, 4, 14));
            FitText(ctx, c.Name, x + 40, y, 13, 74, Hud.White, c.IsPlayer);
            var (tag, tagBrush) = c.Disqualified ? ("DSQ", Hud.Red)
                : c.Pit == PitPhase.Garage ? ("PIT", Hud.Grey)
                : c.Pit == PitPhase.TowPenalty ? ("TOW", Hud.Orange)
                : c.InPitLane ? ("PIT", Hud.Yellow)
                : c.Finished ? ("FIN", Hud.White)
                : !c.LapValid ? ("OUT", Hud.Grey)
                : ("", Hud.Grey);
            Text(ctx, tag, x + 116, y + 1, 11, tagBrush, true);
            Text(ctx, CompoundLetter(c.Compound), x + 148, y, 12, CompoundBrush(c.Compound), true); // same column as in the race
            var best = c.BestLap;
            Text(ctx, double.IsNaN(best) ? "no time" : MathUtil.FormatTime(best), x + width - 12, y, 12,
                double.IsNaN(best) ? Hud.Grey : best <= fastest ? Hud.Purple : Hud.White, !double.IsNaN(best) && best <= fastest, TextAlign.Right);
        }
    }

    private void DrawBar(DrawingContext ctx, double x, double y, double width, double value, IBrush fill)
    {
        ctx.FillRectangle(Hud.BarBg, new Rect(x, y, width, 10), 3);
        ctx.FillRectangle(fill, new Rect(x, y, Math.Max(0, width * Math.Clamp(value, 0, 1)), 10), 3);
    }

    private void DrawCarStatus(DrawingContext ctx, double h)
    {
        var race = _race!;
        var p = race.Player;
        var top = h - 352;
        ctx.FillRectangle(Hud.Panel, new Rect(12, top, 290, 340), 8);

        var speedBrush = !_showCornerHints ? Hud.White : race.PlayerAdvice.Level switch
        {
            CornerWarning.Brake => Hud.Red,
            CornerWarning.Approaching => Hud.Yellow,
            _ => Hud.White
        };
        Text(ctx, $"{(p.LostControl ? p.Velocity.Length : p.Speed + p.ReverseSpeed) * 3.6:0}", 24, top + 6, 44, speedBrush, true);
        Text(ctx, "km/h", 130, top + 30, 14, Hud.Grey);
        if (p.Slipstream > 0.05)
            Text(ctx, $"TOW +{Physics.SlipstreamTop * p.Slipstream * 100:0.0}%", 130, top + 12, 11, Hud.Cyan, true);
        Text(ctx, $"BRAKE {p.BrakePressure * 100:0}%", 130, top + 48, 11, p.BrakePressure > Physics.LockUpBrake ? Hud.Red : Hud.Grey, true); // red: locks the tyres

        // Speed limit sign: yellow sector, VSC, or leading behind the safety car
        if (race.SpeedLimited(p))
        {
            ctx.DrawEllipse(Hud.White, LimitSignPen, new Point(214, top + 32), 15, 15);
            Text(ctx, $"{Physics.VscSpeed * 3.6:0}", 214, top + 24, 13, Hud.Black, true, TextAlign.Center);
        }

        // Gear (right) and rev counter (full width)
        var redline = p.Rpm >= Physics.RedlineRpm;
        Text(ctx, p.InReverse ? "R" : p.AutoShifting && p.Speed < 0.5 && p.Throttle <= 0 ? "N" : $"{p.Gear}", 262, top + 2, 40, redline ? Hud.Red : Hud.White, true,
            TextAlign.Center);
        Text(ctx, p.ManualGearbox ? "MANUAL" : "AUTO", 262, top + 50, 9, Hud.Grey, true, TextAlign.Center);
        DrawRpmBar(ctx, p, 24, top + 66, 266);

        // KERS: battery, mode pips (Ctrl - / Shift +) and what it is doing
        var y = top + 96;
        Text(ctx, "KERS", 24, y, 12, Hud.Grey, true);
        if (p.AutoCharge) Text(ctx, "A", 66, y + 1, 10, Hud.Green, true); // auto charge on [C]
        DrawBar(ctx, 80, y + 3, 90, p.KersBattery, p.KersBattery < 0.15 ? Hud.Red : Hud.Orange);
        for (var i = 0; i < Physics.KersMaxMode; i++)
            ctx.FillRectangle(i < p.KersMode ? Hud.Orange : Hud.BarBg, new Rect(178 + i * 12, y + 3, 9, 10), 2);
        var (kersText, kersBrush) = p.KersDeploying ? ("DEPLOY", Hud.Orange)
            : p.KersCoastHarvesting ? ("AUTO CHG", Hud.Green)
            : p.KersCharging ? ("CHARGE", Hud.Green)
            : p.KersBlocked ? ("130 LIMIT", Hud.Grey)
            : p.KersMode == 0 ? ("SAVING", Hud.Grey)
            : p.KersBattery <= 0 ? ("EMPTY", Hud.Red)
            : ("READY", Hud.Grey);
        Text(ctx, $"M{p.KersMode} {kersText}", 290, y, 11, kersBrush, true, TextAlign.Right);

        // DRS
        y += 22;
        Text(ctx, "DRS", 24, y, 12, Hud.Grey, true);
        var inZone = race.Track.InDrsZone(p.TrackS);
        var gapAhead = race.TimeGapToCarAhead(p);
        string drsText;
        IBrush drsBrush;
        if (p.DrsOpen) (drsText, drsBrush) = ("OPEN", Hud.Cyan);
        else if (p.DrsAllowed && inZone) (drsText, drsBrush) = ("AVAILABLE - press SPACE", (int)(race.Time * 4) % 2 == 0 ? Hud.Cyan : Hud.White);
        else if (p.DrsAllowed) (drsText, drsBrush) = ("ENABLED - wait for the zone", Hud.Cyan);
        else if (race.IsOpenSession && !race.FlagOut) (drsText, drsBrush) = (inZone ? "press SPACE to open" : "free use in the DRS zone", Hud.Grey);
        else if (race.FlagOut) (drsText, drsBrush) = ("disabled", Hud.Grey);
        else if (gapAhead < 10)
            (drsText, drsBrush) = ($"gap ahead {gapAhead:0.0}s (need {Race.DrsGapSeconds:0.0}s)", gapAhead <= Race.DrsGapSeconds ? Hud.Green : Hud.Grey);
        else (drsText, drsBrush) = ($"need {Race.DrsGapSeconds:0.0}s to car ahead", Hud.Grey);
        Text(ctx, drsText, 80, y, 12, drsBrush, true);

        // Fuel
        y += 26;
        Text(ctx, "FUEL", 24, y, 12, Hud.Grey, true);
        DrawBar(ctx, 80, y + 3, 100, p.Fuel, p.Fuel < 0.15 * p.ConsumptionRate ? Hud.Red : Hud.Yellow);
        Text(ctx, $"{p.Fuel * Physics.TankLiters:0} L", 290, y, 11, p.Fuel <= 0 ? Hud.Red : Hud.White, true, TextAlign.Right);

        // Tyres
        y += 24;
        Text(ctx, "TYRES", 24, y, 12, Hud.Grey, true);
        var life = 1 - p.TyreWear;
        DrawBar(ctx, 80, y + 3, 100, life, life < 0.3 ? Hud.Red : life < 0.55 ? Hud.Yellow : Hud.Green);
        Text(ctx, $"{Physics.CompoundName(p.Compound)} {life * 100:0}%", 290, y, 11, CompoundBrush(p.Compound), true, TextAlign.Right);

        // Tyre temperature: the two marks are the window with full grip
        y += 20;
        var (tempText, tempBrush) = p.TyresCold ? ("COLD", Hud.Cyan) : p.TyresHot ? ("HOT", Hud.Red) : ("OK", Hud.Green);
        static double TempShare(double temp) => (temp - Physics.TyreAmbientTemp) / (Physics.TyreMaxTemp - Physics.TyreAmbientTemp);
        Text(ctx, "TEMP", 24, y, 12, Hud.Grey, true);
        DrawBar(ctx, 80, y + 3, 100, TempShare(p.TyreTemp), tempBrush);
        foreach (var mark in new[] { Physics.TyreIdealMin, Physics.TyreIdealMax })
            ctx.FillRectangle(Hud.White, new Rect(79.5 + 100 * TempShare(mark), y + 1, 1.5, 14));
        Text(ctx, $"{p.TyreTemp:0}°C {tempText}", 290, y, 11, tempBrush, true, TextAlign.Right);
        y += 18;
        Text(ctx, $"Grip {p.Grip * 100:0}%{(p.Sliding ? "  SLIDING!" : "")}{(p.OffTrack ? "  OFF TRACK" : "")}", 80, y, 11,
            p.Sliding || p.OffTrack ? Hud.Red : Hud.Grey);

        // Damage from contact: costs top speed until repaired in the pits
        y += 22;
        Text(ctx, "DAMAGE", 24, y, 12, Hud.Grey, true);
        var dmgBrush = p.Damage >= 0.5 ? Hud.Red : p.Damage >= 0.2 ? Hud.Orange : p.Damage > 0 ? Hud.Yellow : Hud.Green;
        DrawBar(ctx, 80, y + 3, 100, p.Damage, dmgBrush);
        Text(ctx, p.HasLostWheel ? $"{p.Damage * 100:0}% - WHEEL LOST" : p.Damage < 0.005 ? "NONE" : $"{p.Damage * 100:0}% (-{p.Damage * Physics.DamageTopSpeedLoss * 100:0.0}% top)", 290, y, 11,
            p.Damage < 0.005 ? Hud.Grey : dmgBrush, true, TextAlign.Right);

        // Pit
        y += 24;
        var pitText = p.Pit switch
        {
            PitPhase.ToBox => p.CrewReady < 1 ? $"PIT LANE - crew ready in {p.CrewReadyIn:0}s" : "PIT LANE - crew ready",
            PitPhase.Service when p.PitTimer < p.CrewDelay => $"CREW GETTING READY  {p.CrewDelay - p.PitTimer:0.0}s",
            PitPhase.Service when p.PitCanLeave && p.PitTimer < p.RepairDoneAt => $"REPAIRS {p.RepairDoneAt - p.PitTimer:0.0}s - accelerate to skip",
            PitPhase.Service when p.PitTimer < p.RepairDoneAt && p.PitTimer >= p.TyresDoneAt => $"REPAIRS {p.RepairDoneAt - p.PitTimer:0.0}s · FUEL {p.Fuel * Physics.TankLiters:0} L",
            PitPhase.Service when p.PitTimer < p.TyresDoneAt => $"TYRES {p.TyresDoneAt - p.PitTimer:0.0}s · FUEL {p.Fuel * Physics.TankLiters:0} L",
            PitPhase.Service when p.PitReleaseRequested => "RELEASED - go!",
            PitPhase.Service when p.PitServiceDone => "READY - [P] to leave the box",
            PitPhase.Service => $"FUELLING {p.Fuel * Physics.TankLiters:0} L - [P] release",
            PitPhase.DriveThrough => "DRIVE-THROUGH PENALTY - limiter on",
            PitPhase.ToExit => "PIT EXIT - limiter on",
            PitPhase.TowPenalty => $"TOW PENALTY {Math.Max(0, p.TowPenaltyTime - p.PitTimer):0.0}s",
            PitPhase.Garage when p.Finished => "IN THE GARAGE - session over",
            PitPhase.Garage => "IN THE GARAGE - press UP to go out",
            _ when p.PitRequested => p.CrewReady < 1 ? $"PIT - crew ready in {p.CrewReadyIn:0}s [P to cancel]" : "PIT - crew ready [P to cancel]",
            _ => "[P] request pit stop"
        };
        var pitBrush = p.Pit == PitPhase.Service && p.PitTimer < p.CrewDelay ? Hud.Red
            : p.InPitLane || p.PitRequested ? Hud.Yellow : Hud.Grey;
        Text(ctx, pitText, 24, y, 12, pitBrush, true);
        y += 20;
        Text(ctx, "Next tyres [T]:", 24, y, 12, Hud.Grey);
        Text(ctx, p.KeepTyres ? "NONE" : Physics.CompoundName(p.NextCompound), 130, y, 12,
            p.KeepTyres ? Hud.Orange : CompoundBrush(p.NextCompound), true);
        // The tyre rule takes the place of the stops, which move down a line.
        var rule = race.TyreRuleActive;
        if (rule)
        {
            var needs = race.TyreRuleNeeds(p);
            var met = race.TyreRuleMet(p);
            Text(ctx, needs != null ? $"must use {(needs == TyreCompound.Soft ? "S" : "H")}" : met ? "S+H done" : "S+H 1 lap", 290, y, 11,
                needs != null ? Hud.Orange : met ? Hud.Green : Hud.Yellow, true, TextAlign.Right);
        }

        Text(ctx, $"stops {p.PitStops}", 290, rule ? y + 20 : y, 11, Hud.Grey, false, TextAlign.Right);

        // Fuel the crew will add at the next stop: the amount asked for, even if it will not all fit.
        // Laps left with the fuel on board come from the average of the last clean laps (white), or the track's typical
        // burn until one is measured (grey).
        y += 20;
        var plan = race.PlayerFuelPlan();
        var perLap = race.ExpectedFuelPerLap(p);
        var lapsBrush = Race.FuelPerLap(p) != null ? Hud.White : Hud.Grey;
        Text(ctx, "Fuel [< > /]:", 24, y, 12, Hud.Grey);
        Text(ctx, plan.Add > 0.001 ? $"add {Math.Ceiling(plan.Add * Physics.TankLiters - 1e-6):0} L{(plan.Auto ? " auto" : "")}" : plan.Auto ? "NONE auto" : "NONE", 130, y, 12,
            plan.Enough ? Hud.Green : Hud.Yellow, true);
        y += 20;
        var need = race.FuelNeededToFinish(p); // NaN in practice / qualifying; shown: only what is missing in the tank, rounded up
        Text(ctx, "To finish:", 24, y, 12, Hud.Grey);
        Text(ctx, double.IsNaN(need) ? "-" : $"add {Math.Ceiling(Math.Max(0, need - p.Fuel) * Physics.TankLiters):0} L", 130, y, 12, double.IsNaN(need) ? Hud.Grey : p.Fuel >= need ? Hud.Green : Hud.Yellow, true);
        Text(ctx, $"now ~{p.Fuel / perLap:0.0} laps", 290, y, 11, p.Fuel <= 0 ? Hud.Red : lapsBrush, false, TextAlign.Right);
    }

    /// <summary>
    /// Y key, left of the minimap: what heats, cools and wears the player's tyres right now, by cause. The wear is what a
    /// whole lap driven like this would cost.
    /// </summary>
    private void DrawTyreWork(DrawingContext ctx, double w, double h)
    {
        var p = _race!.Player;
        var work = p.TyreWork;
        var lap = _race.Track.Length * 100; // share per metre -> % per lap
        const double width = 236, height = TyreWindowHeight;
        var x = w - MinimapSize - 12 - 8 - width;
        var y = h - height - 12;
        ctx.FillRectangle(Hud.Panel, new Rect(x, y, width, height), 8);
        Text(ctx, "TYRES NOW", x + 12, y + 8, 12, Hud.White, true);
        Text(ctx, "HEAT °C/s", x + 150, y + 9, 10, Hud.Grey, true, TextAlign.Right);
        Text(ctx, "WEAR %/lap", x + width - 12, y + 9, 10, Hud.Grey, true, TextAlign.Right);

        void Row(int i, string name, double heat, double? wear, bool avoidable)
        {
            var ry = y + 28 + i * 18;
            var heats = Math.Abs(heat) >= 0.05;
            var wears = wear * lap >= 0.5;
            var alarm = avoidable && (heats || wears);
            Text(ctx, name, x + 12, ry, 12, alarm ? Hud.Red : Hud.Grey, alarm);
            Text(ctx, heats ? heat.ToString("+0.0;-0.0") : "-", x + 150, ry, 12, !heats ? Hud.Grey : heat < 0 ? Hud.Cyan : alarm ? Hud.Red : Hud.Orange, true, TextAlign.Right);
            if (wear is { } share)
                Text(ctx, wears ? $"{share * lap:0}" : "-", x + width - 12, ry, 12, !wears ? Hud.Grey : alarm ? Hud.Red : Hud.White, true, TextAlign.Right);
        }

        Row(0, "Rolling", work.RollingHeat, work.RollingWear, false);
        Row(1, "Cornering", work.CornerHeat, work.CornerWear, false);
        Row(2, "Braking", work.BrakeHeat, null, false);
        Row(3, "Too much steer", work.SlideHeat, work.SlideWear, true);
        Row(4, "Locked brakes", work.LockHeat, work.LockWear, true);
        Row(5, "Cooling", work.Cooling, null, false);

        ctx.FillRectangle(Hud.BarBg, new Rect(x + 12, y + 138, width - 24, 1));
        var heatBrush = work.Heat > 0 && p.TyresHot ? Hud.Red : work.Heat < 0 && p.TyresCold ? Hud.Cyan : Hud.White;
        Text(ctx, "Total", x + 12, y + 142, 12, Hud.White, true);
        Text(ctx, work.Heat.ToString("+0.0;-0.0;0.0"), x + 150, y + 142, 12, heatBrush, true, TextAlign.Right);
        Text(ctx, $"{work.Wear * lap:0}", x + width - 12, y + 142, 12, Hud.White, true, TextAlign.Right);
    }

    private const double TyreBarFullHeat = 3; // °C/s at either end of the bar; more just shows full (user's choice: easier to control the heat)

    /// <summary>
    /// Y key, always below the player's car on the screen: the total heat of the tyre window, from the middle. Right heats
    /// (red when the tyres are too hot already), left cools.
    /// </summary>
    private void DrawTyreHeatBar(DrawingContext ctx, Matrix world)
    {
        var p = _race!.Player;
        const double width = 44, height = 4;
        var car = new Point(p.Position.X, p.Position.Y).Transform(world);
        var y = car.Y + 2.8 * _zoom + 4; // clear of the car whichever way it points
        ctx.FillRectangle(Hud.BarBg, new Rect(car.X - width / 2, y, width, height));
        var heat = Math.Clamp(p.TyreWork.Heat / TyreBarFullHeat, -1, 1) * width / 2;
        var brush = heat < 0 ? Hud.Cyan : p.TyresHot ? Hud.Red : Hud.Orange;
        ctx.FillRectangle(brush, new Rect(car.X + Math.Min(0, heat), y, Math.Abs(heat), height));
        ctx.FillRectangle(Hud.White, new Rect(car.X - 0.5, y - 1, 1, height + 2));
    }

    private const double TyreWindowHeight = 164;
    private const double MinimapSize = 200;
    private const double WeatherStripHeight = 46;

    /// <summary>
    /// The strip under the minimap: the weather now, the next three changes with the time left until each, and the water on the track with where it is going.
    /// </summary>
    private void DrawWeather(DrawingContext ctx, double x, double y)
    {
        var weather = _race!.Weather;
        const double cell = MinimapSize / 5;
        ctx.FillRectangle(Hud.BarBg, new Rect(x + 10, y, MinimapSize - 20, 1));

        void Label(int i, string label, IBrush brush) => Text(ctx, label, x + (i + 0.5) * cell, y + 29, 10, brush, true, TextAlign.Center);
        Point IconAt(int i) => new(x + (i + 0.5) * cell - WeatherIcon.Size / 2, y + 5);

        WeatherIcon.Draw(ctx, weather.Stage, IconAt(0));
        Label(0, "NOW", Hud.White);
        var forecast = weather.NextStages();
        for (var i = 0; i < forecast.Count; i++)
        {
            if (!weather.HasForecast)
            {
                Text(ctx, "--", x + (i + 1.5) * cell, y + 9, 12, Hud.Grey, true, TextAlign.Center);
                continue;
            }

            var (stage, seconds, _) = forecast[i];
            var minutes = Math.Ceiling(seconds / 60);
            WeatherIcon.Draw(ctx, stage, IconAt(i + 1));
            Label(i + 1, seconds < 60 ? "<1m" : minutes < 100 ? $"{minutes:0} min" : $"{minutes:0}m", Hud.Grey);
        }

        var wet = weather.Wetness;
        WeatherIcon.DrawWetness(ctx, wet, IconAt(4));
        var trend = wet < weather.TargetWetness ? "▲" : wet > weather.TargetWetness ? "▼" : "";
        Label(4, (wet <= 0 ? "DRY" : wet >= 1 ? "WET" : $"{wet * 100:0}%") + trend, wet > 0 || weather.Raining ? Hud.Blue : Hud.White);
    }

    private static readonly IPen SectorTick = new ImmutablePen(new ImmutableSolidColorBrush(Color.FromRgb(200, 204, 214)), 1);

    private void DrawMinimap(DrawingContext ctx, double w, double h)
    {
        var race = _race!;
        var v = _visual!;
        const double size = MinimapSize;
        var x = w - size - 12;
        var y = h - size - WeatherStripHeight - 12;
        ctx.FillRectangle(Hud.Panel, new Rect(x, y, size, size + WeatherStripHeight), 8);
        DrawWeather(ctx, x, y + size);
        var t = race.Track;
        var spanX = t.MaxX - t.MinX;
        var spanY = t.MaxY - t.MinY;
        var scale = (size - 30) / Math.Max(spanX, spanY);
        var ox = x + (size - spanX * scale) / 2 - t.MinX * scale;
        var oy = y + (size - spanY * scale) / 2 - t.MinY * scale;
        var m = Matrix.CreateScale(scale, scale) * Matrix.CreateTranslation(ox, oy);
        using (ctx.PushTransform(m))
        {
            ctx.DrawGeometry(null, new ImmutablePen(Hud.Grey, 4 / scale, lineJoin: PenLineJoin.Round), v.CentreLine);
            ctx.DrawGeometry(null, new ImmutablePen(Hud.Cyan, 4 / scale, lineJoin: PenLineJoin.Round), v.DrsLine);
            for (var i = 0; i < t.SectorCount; i++)
                if (race.IsYellow(i)) ctx.DrawGeometry(null, new ImmutablePen(LightYellow, 6 / scale, lineJoin: PenLineJoin.Round), v.SectorLines[i]);
        }

        var det = new Point(t.PointAt(t.DrsDetectionS).X, t.PointAt(t.DrsDetectionS).Y).Transform(m);
        ctx.FillRectangle(Hud.White, new Rect(det.X - 1.5, det.Y - 1.5, 3, 3));
        for (var i = 0; i < t.SectorCount; i++) // where the sectors start
        {
            var s = i * t.SectorLength;
            var across = t.HalfWidth + 3 / scale;
            var a = t.PointAt(s, -across);
            var b = t.PointAt(s, across);
            ctx.DrawLine(SectorTick, new Point(a.X, a.Y).Transform(m), new Point(b.X, b.Y).Transform(m));
        }
        if (!race.SafetyCar.Parked)
        {
            var sc = new Point(race.SafetyCar.Car.Position.X, race.SafetyCar.Car.Position.Y).Transform(m);
            ctx.DrawRectangle(LightAmber, new ImmutablePen(new ImmutableSolidColorBrush(Colors.White), 1.5), new Rect(sc.X - 4, sc.Y - 4, 8, 8));
        }
        var start = t.PointAt(0);
        var sp = new Point(start.X, start.Y).Transform(m);
        ctx.FillRectangle(Hud.White, new Rect(sp.X - 2, sp.Y - 5, 4, 10));
        foreach (var c in race.Cars.OrderBy(c => c.IsPlayer))
        {
            var cp = new Point(c.Position.X, c.Position.Y).Transform(m);
            var r = c.IsPlayer ? 5.0 : 3.5;
            ctx.DrawEllipse(new ImmutableSolidColorBrush(c.Color), c.IsPlayer ? new ImmutablePen(Hud.Yellow, 2) : null, cp, r, r);
        }
    }

    private void DrawLightsAndMessages(DrawingContext ctx, double w, double h)
    {
        var race = _race!;
        if (!race.IsOpenSession && (race.State == RaceState.Countdown || race.Time - race.GreenAt < 1.0))
        {
            var lit = race.Lights;
            var go = race.State != RaceState.Countdown;
            const double r = 18;
            var total = 5 * (2 * r + 12);
            var x0 = w / 2 - total / 2;
            ctx.FillRectangle(Hud.Panel, new Rect(x0 - 10, 70, total + 14, 2 * r + 20), 10);
            for (var i = 0; i < 5; i++)
            {
                var brush = go ? Hud.Green : i < lit ? Hud.Red : Hud.LightOff;
                ctx.DrawEllipse(brush, null, new Point(x0 + r + i * (2 * r + 12), 80 + r), r, r);
            }
        }

        var y = h * 0.28;
        if (race.Player.Pit == PitPhase.Service) y = Math.Max(y, 140 + (race.Player.PitRepairTime > 0.05 ? 136 : 112) + 12); // below the pit service panel
        foreach (var m in race.Messages.Reverse().Take(4))
        {
            Text(ctx, m.Text, w / 2, y, 20, new ImmutableSolidColorBrush(m.Color), true, TextAlign.Center, Hud.TagBg);
            y += 34;
        }

        var p = race.Player;

        // In the box: tyre / fuel progress and how to leave.
        if (p.Pit == PitPhase.Service && p.PitTimer >= p.CrewDelay)
            DrawPitService(ctx, w);

        // Level crossing: another car is arriving at the junction at the same time
        if (race.PlayerCrossingWarning)
        {
            var blink = (int)(race.Time * 8) % 2 == 0;
            Text(ctx, $"!! CROSSING TRAFFIC - {race.PlayerCrossingEta:0.0}s !!", w / 2, 160, 24, blink ? Hud.Red : Hud.White, true, TextAlign.Center, Hud.Panel);
        }

        // Blue flag for the player: someone faster has to be let through
        if (p.BlueFlag && !p.InPitLane)
        {
            var blink = (int)(race.Time * 4) % 2 == 0;
            Text(ctx, $"BLUE FLAG - let {p.BlueFlagFor!.Name} through", w / 2, 200, 20, Hud.White, true, TextAlign.Center,
                blink ? BlueFlagBrush : Hud.Panel);
        }

        // Virtual safety car (DRS is off meanwhile, so it takes the DRS banner's place)
        if (race.State == RaceState.Running && (race.Neutralised || race.YellowAhead(p) != null)) DrawCautionBanner(ctx, w, h);
        else if (race.State == RaceState.Running && race.Limits.Owed(p) > 0 && !p.InPitLane) DrawGiveTimeBack(ctx, w);

        // Double yellow: a stranded car ahead
        if (race.PlayerStuckCarAhead is { } stuck && race.State == RaceState.Running)
        {
            var blink = (int)(race.Time * 4) % 2 == 0;
            var side = Math.Abs(stuck.Lateral) < 1.5 ? "in the MIDDLE" : stuck.Lateral < 0 ? "on the LEFT" : "on the RIGHT";
            Text(ctx, $"!! STUCK CAR AHEAD - {race.PlayerStuckCarGap:0} m, {side} - slow down !!", w / 2, 236, 20,
                blink ? Hud.Black : Hud.Yellow, true, TextAlign.Center, blink ? VscBrush : Hud.Panel);
        }
        if (p.Stranded)
            Text(ctx, p.TowRequested
                    ? $"TOW in {Math.Max(0, Physics.TowDelay - (race.Time - p.TowCalledAt)):0.0}s"
                    : p.EngineStopped
                        ? "ENGINE STOPPED - press G for the tow"
                        : "STUCK - hold DOWN to reverse out  ·  G = tow to the pits",
                w / 2, h - 96, 20, Hud.Yellow, true, TextAlign.Center, Hud.Panel);
        else if (p.Pit == PitPhase.TowPenalty)
            Text(ctx, $"TOW PENALTY - {Math.Max(0, p.TowPenaltyTime - p.PitTimer):0.0}s until the crew may start",
                w / 2, h - 96, 20, Hud.Red, true, TextAlign.Center, Hud.Panel);
        else if (race.State == RaceState.Running && !p.InPitLane && !p.Finished && p.Velocity.Length < Physics.TowRequestSpeed && p.Damage >= 0.5)
            Text(ctx, "Car too damaged? G = call the tow", w / 2, h - 96, 16, Hud.Yellow, true, TextAlign.Center, Hud.Panel);

        // DRS available: flashy banner while the player may open it
        if (race.State == RaceState.Running && race.YellowAhead(p) == null && race.Limits.Owed(p) <= 0 && p.DrsAllowed && !p.DrsOpen && !p.InPitLane && race.Track.InDrsZone(p.TrackS))
            DrawDrsBanner(ctx, w);

        // Pit entry reminder
        if (race.State == RaceState.Running && (p.PitRequested || race.DriveThroughDue(p)) && !p.InPitLane && !p.Finished)
        {
            var t = race.Track;
            var d = t.DistanceToPitEntry(p.TrackS);
            var arrow = t.PitSign > 0 ? "→" : "←";
            if (t.InPitEntryGate(p.TrackS))
                Text(ctx, $"{arrow}  TURN INTO THE PIT LANE NOW  {arrow}", w / 2, 150, 24,
                    (int)(race.Time * 6) % 2 == 0 ? Hud.Green : Hud.White, true, TextAlign.Center, Hud.Panel);
            else if (d < 450)
                Text(ctx, $"{arrow}  PIT ENTRY in {d:0} m - keep {t.PitSideText}  {arrow}", w / 2, 150, 22, Hud.Green, true,
                    TextAlign.Center, Hud.Panel);
        }

        if (race.State == RaceState.Running && !p.Finished)
        {
            string? warn = null;
            if (p.InPitLane) { } // in the crew's hands, or serving the tow penalty
            else if (p.EngineStopped) warn = "OUT OF FUEL - engine stopped! G = tow";
            else if (p.HasLostWheel) warn = race.TowPaysOff(p) ? "WHEEL LOST - stop and press G: the tow is quicker!" : "WHEEL LOST - limp to the pits!";
            else if (p.Fuel < 0.06 * p.ConsumptionRate) warn = "LOW FUEL - box this lap!";
            else if (p.DriveThroughs > 0)
                warn = race.DriveThroughDue(p) ? p.PitRequested ? "DRIVE-THROUGH PENALTY - a pit stop does not count [P to cancel it]" : "DRIVE-THROUGH PENALTY - drive through the pits"
                    : race.Neutralised ? "DRIVE-THROUGH PENALTY - wait for the green flag"
                    : $"PENALTY NOT SERVED - +{p.DriveThroughs * Physics.UnservedPenaltyTime:0}s at the finish";
            else if (!p.PitRequested && race.TyreRuleLastChance(p)) warn = $"TYRE RULE - box this lap for {Physics.CompoundName(race.TyreRuleNeeds(p)!.Value)}, or +{Physics.TyreRulePenaltyTime:0}s";
            else if (p.TyreWear > 0.8) warn = "TYRES DESTROYED - box box!";
            else if (p.Damage >= 0.5) warn = $"HEAVY DAMAGE ({p.Damage * 100:0}%) - box for repairs!";
            if (warn != null && (int)(race.Time * 2) % 2 == 0)
                Text(ctx, warn, w / 2, h - 60, 18, Hud.Red, true, TextAlign.Center, Hud.TagBg);
        }
    }

    private static readonly IBrush DrsBannerCyan = new ImmutableSolidColorBrush(Color.FromArgb(230, 20, 150, 200));
    private static readonly IPen DrsBannerPen = new ImmutablePen(new ImmutableSolidColorBrush(Color.FromRgb(120, 230, 255)), 3);

    /// <summary>Big blinking "DRS AVAILABLE" banner at the top of the screen.</summary>
    private void DrawDrsBanner(DrawingContext ctx, double w)
    {
        var t = _race!.Time;
        var on = (int)(t * 6) % 2 == 0;
        const double width = 420, height = 58, y = 86; // ends above the pit-entry reminder (y = 150)
        var pulse = 1 + 0.04 * Math.Sin(t * 18); // slight throb
        var bw = width * pulse;
        var rect = new Rect(w / 2 - bw / 2, y, bw, height);
        ctx.FillRectangle(on ? DrsBannerCyan : Hud.Panel, rect, 10);
        ctx.DrawRectangle(null, DrsBannerPen, rect, 10, 10);
        Text(ctx, "DRS AVAILABLE", w / 2, y + 4, 28, on ? Hud.White : Hud.Cyan, true, TextAlign.Center);
        Text(ctx, "press SPACE to open", w / 2, y + 38, 13, on ? Hud.White : Hud.Cyan, true, TextAlign.Center);
    }

    private static readonly IPen LimitSignPen = new ImmutablePen(new ImmutableSolidColorBrush(Color.FromRgb(220, 30, 30)), 4);
    private static readonly IPen YellowFramePen = new ImmutablePen(LightYellow, 8);

    /// <summary>The player cut a corner: how much time is still to be given back, and how long there is to do it. Green while it counts.</summary>
    private void DrawGiveTimeBack(DrawingContext ctx, double w)
    {
        var limits = _race!.Limits;
        var p = _race.Player;
        var counting = limits.GivingBack(p);
        const double width = 520, height = 58, y = 86;
        ctx.FillRectangle(counting || (int)(_race.Time * 4) % 2 == 0 ? Hud.Panel : Hud.TagBg, new Rect(w / 2 - width / 2, y, width, height), 10);
        var brush = counting ? Hud.Green : Hud.Orange;
        Text(ctx, $"SLOW DOWN - {Math.Max(0.1, limits.Owed(p)):0.0}s to give back", w / 2, y + 4, 28, brush, true, TextAlign.Center);
        Text(ctx, counting ? "that's it, keep going slowly" : $"corner cut - lift off or brake within {Math.Ceiling(limits.TimeLeft(p)):0}s or get a drive-through penalty",
            w / 2, y + 38, 13, brush, true, TextAlign.Center);
    }

    /// <summary>Virtual safety car, safety car or a yellow sector: what it is and what the player has to do.</summary>
    private void DrawCautionBanner(DrawingContext ctx, double w, double h)
    {
        var race = _race!;
        var p = race.Player;
        var limit = $"{Physics.VscSpeed * 3.6:0} km/h";
        var yellow = race.YellowAhead(p);
        var here = race.InYellowSector(p);
        var ending = race.VscEnding || race.ScComingIn;
        var blink = (int)(race.Time * 4) % 2 == 0;
        // Only ahead: a dark banner. Filled yellow as soon as the car is limited.
        var on = race.Neutralised ? !ending || blink : here;
        if (here && blink) ctx.DrawRectangle(null, YellowFramePen, new Rect(4, 4, w - 8, h - 8)); // flashing frame round the screen: inside the yellow sector
        const double width = 520, height = 58, y = 86;
        var rect = new Rect(w / 2 - width / 2, y, width, height);
        ctx.FillRectangle(on ? VscBrush : Hud.Panel, rect, 10);

        var title = race.ScActive ? race.ScComingIn ? "SAFETY CAR IN THIS LAP" : "SAFETY CAR"
            : race.VscActive ? race.VscEnding ? "VSC ENDING" : "VIRTUAL SAFETY CAR"
            : here ? $"YELLOW SECTOR - {limit}" : "YELLOW SECTOR AHEAD";
        string rule;
        if (!race.Neutralised) rule = here ? $"you are in sector {yellow + 1}: danger on track, speed limited" : $"danger in sector {yellow + 1}, the next one: limit {limit}";
        else if (race.VscGiveBackTo(p) is { } owed)
            rule = $"let {(owed == race.SafetyCar.Car ? "the safety car" : owed.Name)} past in {Math.Ceiling(race.VscGiveBackTimeLeft(p)):0}s or get a penalty";
        else if (race.VscActive) rule = $"{(here ? "you are in the yellow sector - " : "")}limit {limit} - no overtaking";
        else if (here) rule = $"you are in the yellow sector - limit {limit}, no overtaking";
        else if (race.VscWavedBy(p)) rule = "waved by - you may pass the queue, the leader and the safety car";
        else if (race.VscLeader == p)
            rule = race.ScWaitsForLeader ? race.SafetyCar.Parked ? "you lead - the safety car waits for you at the pit exit" : "you lead - stay behind the safety car"
                : race.SafetyCar.OnTrack ? "you lead - stay behind the safety car" : $"you lead - limit {limit}, green flag at the line";
        else if (race.MustStayBehind(p) is { } next)
            rule = $"stay behind {next.Name} - no overtaking";
        else if (race.VscCarToFollow(p) is { } follow)
            rule = $"your place is behind {follow.Name}{(race.ScWaitsForLeader && race.SafetyCar.OnTrack ? " - you may pass only the safety car" : " - no overtaking")}";
        else rule = "close up in order, no overtaking";
        Text(ctx, title, w / 2, y + 4, 28, on ? Hud.Black : Hud.Yellow, true, TextAlign.Center);
        Text(ctx, rule, w / 2, y + 38, 13, on ? Hud.Black : Hud.Yellow, true, TextAlign.Center);
    }

    private void DrawPitService(DrawingContext ctx, double w)
    {
        var race = _race!;
        var p = race.Player;
        const double width = 440;
        var repair = p.PitRepairTime > 0.05;
        var height = repair ? 136.0 : 112.0;
        var x = w / 2 - width / 2;
        var y = 140.0;
        ctx.FillRectangle(Hud.Panel, new Rect(x, y, width, height), 10);

        // Tyres
        var tyreT = p.PitChangeTyres ? Math.Clamp((p.PitTimer - p.CrewDelay) / Physics.TyreChangeTime, 0, 1) : 1;
        Text(ctx, "TYRES", x + 16, y + 12, 12, Hud.Grey, true);
        DrawBar(ctx, x + 80, y + 15, 220, tyreT, tyreT >= 1 ? Hud.Green : Hud.White);
        Text(ctx, !p.PitChangeTyres ? "NO CHANGE" : tyreT >= 1 ? $"{Physics.CompoundName(p.NextCompound)} ON" : $"{(1 - tyreT) * Physics.TyreChangeTime:0.0}s",
            x + width - 16, y + 12, 12, tyreT >= 1 ? Hud.Green : Hud.White, true, TextAlign.Right);

        // Fuel, with a marker at the fuel needed to finish
        var need = race.FuelNeededToFinish(p); // NaN in practice / qualifying: there is no race to finish
        var enough = p.Fuel >= need;
        Text(ctx, "FUEL", x + 16, y + 36, 12, Hud.Grey, true);
        DrawBar(ctx, x + 80, y + 39, 220, p.Fuel, enough ? Hud.Green : Hud.Yellow);
        if (need <= 1)
            ctx.FillRectangle(Hud.White, new Rect(x + 80 + 220 * Math.Clamp(need, 0, 1) - 1, y + 35, 2, 18));
        Text(ctx, double.IsNaN(need) ? $"{p.Fuel * Physics.TankLiters:0} L" : $"{p.Fuel * Physics.TankLiters:0} L / need ~{Math.Min(need, 9.99) * Physics.TankLiters:0} L", x + width - 16, y + 36, 12,
            enough ? Hud.Green : Hud.White, true, TextAlign.Right);

        // Repairs (only when the car came in damaged); the driver can skip the rest once the tyres and fuel are done
        var repairDone = p.PitTimer >= p.RepairDoneAt;
        if (repair)
        {
            var rt = Math.Clamp((p.PitTimer - p.CrewDelay) / p.PitRepairTime, 0, 1);
            Text(ctx, "REPAIR", x + 16, y + 60, 12, Hud.Grey, true);
            DrawBar(ctx, x + 80, y + 63, 220, rt, rt >= 1 ? Hud.Green : Hud.Orange);
            Text(ctx, rt >= 1 ? "FIXED" : $"{(1 - rt) * p.PitRepairTime:0.0}s", x + width - 16, y + 60, 12, rt >= 1 ? Hud.Green : Hud.Orange, true,
                TextAlign.Right);
            y += 24;
        }

        string status;
        IBrush brush;
        if (p.PitCanLeave && !repairDone)
            (status, brush) = ("ACCELERATE to go now and skip the rest of the repairs", (int)(race.Time * 4) % 2 == 0 ? Hud.Orange : Hud.White);
        else if (p.PitReleaseRequested)
            (status, brush) = ("RELEASE REQUESTED - waiting for the tyres", Hud.Yellow);
        else if (p.PitServiceDone)
            (status, brush) = ("READY - press P or accelerate to leave the box", (int)(race.Time * 4) % 2 == 0 ? Hud.Green : Hud.White);
        else if (enough)
            (status, brush) = ("ENOUGH FUEL TO FINISH - [P] stop fuelling & go", (int)(race.Time * 4) % 2 == 0 ? Hud.Green : Hud.White);
        else if (need > 1)
            (status, brush) = ("Another stop will be needed - [P] stop fuelling & go", Hud.Yellow);
        else
            (status, brush) = ("[P] stop fuelling & go", Hud.White);
        Text(ctx, status, w / 2, y + 62, 15, brush, true, TextAlign.Center);
        Text(ctx, $"< > change the fuel, / what you need · full tank {Physics.FullRefuelTime:0}s · tyres {Physics.TyreChangeTime:0}s · repairs up to {Physics.FullRepairTime:0}s (at the same time)", w / 2, y + 86, 11, Hud.Grey,
            false, TextAlign.Center);
    }

    private void DrawPause(DrawingContext ctx, double w, double h)
    {
        ctx.FillRectangle(Hud.Dim, new Rect(0, 0, w, h));
        Text(ctx, "PAUSED", w / 2, h / 2 - 90, 44, Hud.White, true, TextAlign.Center);
        Text(ctx, "ESC - resume     R - restart     Q - quit to menu     F1 - controls", w / 2, h / 2 - 20, 18, Hud.Grey, false, TextAlign.Center);
        if (_race!.CanSkip)
            Text(ctx, "E - skip to the end of qualifying (your best lap stands)", w / 2, h / 2 + 56, 18, Hud.Yellow, true, TextAlign.Center);
        Text(ctx, (_race!.Settings.ManualGearbox ? "Arrows drive · A/Z gear up/down" : "Arrows/WASD drive") + " · 1/2 brake pressure · SPACE DRS · SHIFT/CTRL KERS mode · C auto charge · P pit / release from box · T next tyre · H corner hints · +/- zoom", w / 2, h / 2 + 20, 14, Hud.Grey, false,
            TextAlign.Center);
    }

    private void DrawSkipping(DrawingContext ctx, double w, double h)
    {
        var race = _race!;
        ctx.FillRectangle(Hud.Dim, new Rect(0, 0, w, h));
        var disqualified = race.Player.Disqualified;
        Text(ctx, disqualified ? "DISQUALIFIED" : "SKIPPING TO THE END", w / 2, h / 2 - 90, 44, disqualified ? Hud.Red : Hud.White, true, TextAlign.Center);
        var left = race.TimeRemaining;
        Text(ctx, left > 0 ? $"The others finish qualifying: {(int)left / 60}:{(int)left % 60:00} left" : "Chequered flag: last laps",
            w / 2, h / 2 - 20, 18, Hud.Grey, false, TextAlign.Center);
        var bar = new Rect(w / 2 - 200, h / 2 + 20, 400, 10);
        ctx.FillRectangle(Hud.Panel, bar, 5);
        ctx.FillRectangle(Hud.Yellow, bar.WithWidth(400 * Math.Clamp(race.Time / race.SessionLength, 0.02, 1)), 5);
        Text(ctx, "Q - quit to menu", w / 2, h / 2 + 50, 14, Hud.Grey, false, TextAlign.Center);
    }

    private void DrawQualifyingResults(DrawingContext ctx, double w, double h)
    {
        var race = _race!;
        ctx.FillRectangle(Hud.Dim, new Rect(0, 0, w, h));
        var rows = race.Standings.Count;
        var width = Math.Min(640, w - 40);
        var rowPitch = Math.Clamp((h - 20 - 150) / Math.Max(1, rows), 18, 26);
        var height = 150 + rows * rowPitch;
        var x = w / 2 - width / 2;
        var y = Math.Max(10, h / 2 - height / 2);
        ctx.FillRectangle(Hud.Panel, new Rect(x, y, width, height), 12);
        var pos = race.PositionOf(race.Player);
        var practice = race.Settings.Session == SessionType.Practice;
        Text(ctx, race.Player.Disqualified ? practice ? "DISQUALIFIED" : "DISQUALIFIED - you start from the back"
            : double.IsNaN(race.Player.BestLap) ? "NO TIME SET - you start from the back" : pos == 1 ? "POLE POSITION!" : $"{race.Player.Name.ToUpperInvariant()} QUALIFIED P{pos}",
            w / 2, y + 14, 30, race.Player.Disqualified ? Hud.Red : pos <= 3 ? Hud.Yellow : Hud.White, true, TextAlign.Center);

        var f = width / 640;
        var cols = new[] { 20.0, 70, 260, 400, 540 };
        var hy = y + 62;
        string[] headers = [practice ? "POS" : "GRID", "DRIVER", "BEST LAP", "GAP", "LAPS"];
        for (var i = 0; i < headers.Length; i++) Text(ctx, headers[i], x + cols[i] * f, hy, 12, Hud.Grey, true);
        var pole = race.Standings[0].BestLap;
        for (var r = 0; r < rows; r++)
        {
            var c = race.Standings[r];
            var ry = hy + 24 + r * rowPitch;
            if (c.IsPlayer) ctx.FillRectangle(Hud.Highlight, new Rect(x + 8, ry - 3, width - 16, rowPitch - 2), 4);
            var hasTime = !double.IsNaN(c.BestLap);
            Text(ctx, $"{r + 1}", x + cols[0] * f, ry, 15, Hud.White, true);
            ctx.FillRectangle(new ImmutableSolidColorBrush(c.Color), new Rect(x + (cols[1] - 12) * f, ry + 3, 4, 14));
            Text(ctx, c.Name, x + cols[1] * f, ry, 15, Hud.White, c.IsPlayer);
            Text(ctx, hasTime ? MathUtil.FormatTime(c.BestLap) : c.Disqualified ? "disqualified" : "no time", x + cols[2] * f, ry, 15, r == 0 && hasTime ? Hud.Purple : hasTime ? Hud.White : Hud.Grey);
            Text(ctx, r == 0 || !hasTime ? "" : $"+{c.BestLap - pole:0.000}", x + cols[3] * f, ry, 15, Hud.Grey);
            Text(ctx, $"{Math.Max(0, c.LapsCompleted)}", x + cols[4] * f, ry, 15, Hud.White);
        }

        Text(ctx, practice ? "ENTER - back to menu      R - practise again" : "ENTER - start the race      R - qualify again      ESC - menu", w / 2, y + height - 34, 16, Hud.Yellow, true, TextAlign.Center);
    }

    private void DrawResults(DrawingContext ctx, double w, double h)
    {
        var race = _race!;
        ctx.FillRectangle(Hud.Dim, new Rect(0, 0, w, h));
        var rows = race.Standings.Count;
        var width = Math.Min(760, w - 40);
        var rowPitch = Math.Clamp((h - 20 - 150) / Math.Max(1, rows), 18, 26);
        var height = 150 + rows * rowPitch;
        var x = w / 2 - width / 2;
        var y = Math.Max(10, h / 2 - height / 2);
        ctx.FillRectangle(Hud.Panel, new Rect(x, y, width, height), 12);
        var pos = race.PositionOf(race.Player);
        var dsq = race.Player.Disqualified;
        Text(ctx, dsq ? "DISQUALIFIED - you skipped a checkpoint" : pos == 1 ? "VICTORY!" : $"{race.Player.Name.ToUpperInvariant()} FINISHED P{pos}", w / 2, y + 14, 30, dsq ? Hud.Red : pos <= 3 ? Hud.Yellow : Hud.White, true, TextAlign.Center);

        var cols = new[] { 20.0, 60, 210, 300, 440, 580, 660 };
        var hy = y + 62;
        string[] headers = ["POS", "DRIVER", "LAPS", "TIME / GAP", "BEST LAP", "STOPS", "TYRE"];
        for (var i = 0; i < headers.Length; i++) Text(ctx, headers[i], x + cols[i] * width / 760, hy, 12, Hud.Grey, true);
        var best = race.Cars.Where(c => !double.IsNaN(c.BestLap)).Select(c => c.BestLap).DefaultIfEmpty(double.NaN).Min();
        for (var r = 0; r < rows; r++)
        {
            var c = race.Standings[r];
            var ry = hy + 24 + r * rowPitch;
            if (c.IsPlayer) ctx.FillRectangle(Hud.Highlight, new Rect(x + 8, ry - 3, width - 16, rowPitch - 2), 4);
            var f = width / 760;
            Text(ctx, $"{r + 1}", x + cols[0] * f, ry, 15, Hud.White, true);
            Text(ctx, c.Name, x + cols[1] * f, ry, 15, Hud.White, c.IsPlayer);
            Text(ctx, $"{race.ClassifiedLaps(c)}", x + cols[2] * f, ry, 15, Hud.White);
            Text(ctx, c.Finished ? race.GapText(c) + (c.TimePenalty > 0 ? $" (P+{c.TimePenalty:0})" : "") : "running...", x + cols[3] * f, ry, 15, c.Finished ? Hud.White : Hud.Grey);
            Text(ctx, MathUtil.FormatTime(c.BestLap), x + cols[4] * f, ry, 15, c.BestLap == best ? Hud.Purple : Hud.White);
            Text(ctx, $"{c.PitStops}", x + cols[5] * f, ry, 15, Hud.White);
            Text(ctx, CompoundLetter(c.Compound), x + cols[6] * f, ry, 15, CompoundBrush(c.Compound), true);
        }

        Text(ctx, "ENTER - back to menu      R - race again", w / 2, y + height - 34, 16, Hud.Yellow, true, TextAlign.Center);
    }
}
