"""add_allt.py: inserts the temporary ALLT engine check into Models/Simulation.cs (run from the project root; restore the file afterwards).
Run: ALLT=1 [ONLY=Italy,Spain] [FORCEPIT=1] dotnet run --no-build -- --sim
Prints per track: length, corners, tightest racing-line radius, closest approach of two track parts (gap), pit boxes,
pit lane clearance to other parts of the track, DRS length; then two 22-car races (off-track %, position jumps, stuck cars)."""
p='Models/Simulation.cs'
s=open(p).read()
s=s.replace("""    public static void Run()
    {""","""    public static void Run()
    {
        if (Environment.GetEnvironmentVariable("ALLT") != null)
        {
            var only = Environment.GetEnvironmentVariable("ONLY");
            var forcePit = Environment.GetEnvironmentVariable("FORCEPIT") != null;
            foreach (var d in TrackLibrary.All.Where(x => x.Name != "Derby" && (only == null || only.Split(',').Contains(x.Name))))
            {
                var t = d.Build();
                var minR = double.MaxValue; var minRs = 0.0;
                for (var i = 0; i < t.Count; i++) { var r = t.LineRadiusAtIndex(i); if (r < minR) { minR = r; minRs = i * 2.0; } }
                var min = double.MaxValue; var minAt = "";
                for (var i = 0; i < t.Count; i += 2)
                for (var j = i + 60; j < t.Count; j += 2)
                {
                    if (t.Count - (j - i) < 60) continue;
                    if (t.HasBridge && (Math.Abs(t.SignedDelta(i * 2.0, t.CrossingS1)) < 60 || Math.Abs(t.SignedDelta(i * 2.0, t.CrossingS2)) < 60)) continue;
                    var dd = (t.Points[i] - t.Points[j]).Length;
                    if (dd < min) { min = dd; minAt = $"s={i * 2}/{j * 2}"; }
                }
                var pmin = double.MaxValue;
                for (var s = t.PitEntryS; ; s += 2)
                {
                    var ss = t.WrapS(s);
                    var p = t.PointAt(ss, t.PitRoadLateral(ss, t.PitBoxLateral));
                    for (var i = 0; i < t.Count; i++)
                    {
                        if (Math.Abs(t.SignedDelta(i * 2.0, ss)) < 250) continue;
                        pmin = Math.Min(pmin, (t.Points[i] - p).Length - t.HalfWidth);
                    }
                    if (Math.Abs(t.SignedDelta(ss, t.PitExitS)) < 2) break;
                }
                Console.WriteLine($"== {d.Name,-10} {t.Length:0} m  corners {t.CornerCount}  tightest line {minR:0.0} m (s={minRs:0})  gap {min - t.Width:0.0} m ({minAt})  boxes {t.PitBoxCount}  pit->track {pmin:0} m  DRS {t.DrsZoneLength:0} m");
                foreach (var diff in new[] { Difficulty.Medium, Difficulty.Hard })
                {
                    var race = new Race(new RaceSettings { Track = d, Difficulty = diff, Opponents = 21, Laps = 5 });
                    race.Player.Ai = new AiDriver(diff, 3);
                    if (forcePit) foreach (var c in race.Cars) c.Fuel = Math.Min(c.Fuel, 0.45);
                    var stuck = 0; var slow = race.Cars.ToDictionary(c => c, _ => 0.0); long off = 0, n = 0; double jump = 0;
                    var where = new System.Collections.Generic.List<double>();
                    var prev = race.Cars.ToDictionary(c => c, c => c.Progress);
                    while (!race.Cars.All(c => c.Finished) && race.Time < 1500)
                    {
                        race.Update(Race.FixedStep);
                        if (race.State != RaceState.Running) continue;
                        foreach (var c in race.Cars)
                        {
                            var jj = Math.Abs(c.Progress - prev[c]); jump = Math.Max(jump, jj); prev[c] = c.Progress;
                            n++; if (c.OffTrack) off++;
                            slow[c] = c.Pit is not (PitPhase.Service or PitPhase.Garage) && c.Speed < 3 && race.Time > 8 ? slow[c] + Race.FixedStep : 0;
                            if (Math.Abs(slow[c] - 4) < Race.FixedStep / 2) { stuck++; where.Add(race.Track.WrapS(c.Progress)); }
                        }
                    }
                    var w = where.Count == 0 ? "" : " at s~" + string.Join(",", where.Select(x => Math.Round(x / 50) * 50).Distinct().OrderBy(x => x).Take(6));
                    Console.WriteLine($"   {diff,-6}: best {MathUtil.FormatTime(race.Cars.Min(c => c.BestLap))}  offtrack {100.0 * off / n:0.00}%  jump {jump:0.0} m  stuck {stuck}{w}  stops {race.Cars.Sum(c => c.PitStops)}  finished {race.Cars.Count(c => c.Finished)}/22");
                }
            }
            return;
        }
""",1)
open(p,'w').write(s)
