# APEX RUSH

Top-down racing game in Avalonia 11 / .NET 10 (CommunityToolkit.Mvvm). Not a git repo: back up a file before a big change.

- `Models/` is the simulation: `Race`, `Car` (the `Physics` constants live at the top of Car.cs), `AiDriver`, `Track`, `TrackDefinition`.
- `Controls/RaceCanvas.cs` draws everything with a DrawingContext and handles the keys. `Audio/CarAudio.cs` makes the synthesised OpenAL sound.
- Street circuits get barriers with `TrackDefinition.WallMargin` (Monaco: 2.5 m past the edge, both sides). `TrackDefinition.OuterWall` puts a wall on the outside of the loop only (the side away from the centre, found in `Track.BuildWalls`); Florida (Daytona) has it with `WallMargin = 0`, right at the edge of the asphalt. Derby has walls on both sides (2.5 m) with gaps at the level crossing. `Race.HitWalls` handles impacts and damage. **VSC = Virtual Safety Car** (`Race.UpdateVsc`, speed cap via `Car.SpeedCap`). It is deployed when a car on track (not in the pit lane, not finished) has been stopped or almost stopped (< `VscStopSpeed`) for more than `VscStopTime` (3.5 s, `Car.StoppedTimer`), or when `VscSpinningCars` (3) or more cars have spun round on track at the same time: facing more than 90° off the track direction. Do not use `Car.Spinning` for this: any spin-level hit gives both cars a brief yaw kick, and it fired 3–12 VSCs per race. An earlier trigger, 4 car-to-car hits in a row, fired about once per race, mostly in ordinary lap-1 bumping. The user found both too much VSC; the current rules give about 4 VSCs in the 51 `--sim` races (`VscSpinningCars` was 2 until real spins, `Car.LostControl`, were added: an ordinary two-car crash now turns both cars round, which gave 9). It ends once nobody is stopped on track, and never less than `VscMinTime` (12 s, "VSC ending" included) after the last incident. When it comes out the running order is marked (`Race.UpdateVscOrder`; cars stopped then are left out, cars that pit, get stranded or finish drop out). Under the VSC the AI runs single file on the racing line `VscFollowRoom` apart (`AiDriver.VscSingleFileSpeed`: a car alongside one that is ahead in the race drops back behind it, otherwise cars side by side at the deployment stayed that way, both held to the same limit) and never overtakes, except to take back a place given back (`Race.VscMayPass`). A car ahead of one it was behind at the mark must give the place back (`Race.VscGiveBackTo`): AI moves aside and slows to `VscGiveBackSpeed`, the player is warned. The VSC does not end (and "VSC ending" goes back to deployed) until the order is restored, at most `VscGiveBackMaxTime` after it could otherwise have ended. Calling the tow truck does not deploy it by itself. While it is out (until the green flag) KERS charges to full by itself and is not deployed (`Car.KersVscCharge`, `KersVscChargeRate`). A car crawling against a wall for 2 s is `Stranded` and the marshals put the car back after 6 s. A stranded car stays solid (only the recovered car is briefly a ghost); drivers get a double-yellow warning within 250 m (`Race.StrandedAhead`, AI moves over and slows). If 3+ cars are stopped within 25 m of a stranded car for 1 s, the red flag comes out (`Race.CheckPileUp`): everyone stops, then `RestartAfterRedFlag` lines the field up on the grid in last-lap order and restarts from the lights. Cars wedged against each other for 2 s are stranded too and recovered by the marshals the same way, and so is an AI car stopped for `GridlockTime` (10 s) without touching anything (cars waiting for each other under the VSC). Out of fuel, the engine stops (`Car.EngineStopped`, no throttle; mechanics still push it down the pit lane, the cool-down lap still limps): the car coasts to a stop and is stranded. **TOW is a driver command** (G key, `Race.RequestTow`), only with the car stopped or stranded: stuck, too damaged, or out of fuel. The truck arrives after `TowDelay` and takes the car to its pit box (`Race.TowToPit`): held there for 1.5x (`TowPenaltyFactor`) the time it would have needed to drive to it (the player plans the stop in the pit window meanwhile), then a normal pit stop (`StartService`). The lap only counts once that time has passed, is not timed, and the car is classified where it got stuck meanwhile. AI calls the tow when stranded out of fuel, with a wheel missing or with `AiTowDamage`+; a dry player who does not press G gets it from the marshals after `TowAutoCallTime`. The dash's cyan "TOW +x%" is the slipstream, unrelated. Car contacts closing faster than `BounceMinClosing` bounce the cars apart (at least `CarMinBounce`); hits above `SpinMinImpact` also spin them. Wall hits above `ReboundMinImpact` bounce and spin (`Car.Knock`, `Car.SpinRate`). Small slides fade slowly (visible bounce); big slides after a spin are scrubbed off hard (`MaxSlideFriction`), otherwise cars slid 100+ m off. `Car.UpdateTrackPosition` refuses progress jumps larger than the car moved (a far-off car used to snap onto another part of the circuit: 0:50 laps at Brazil), unless the car is on the asphalt at the nearby match (a cut chicane or a wide line; before this the tracked position stayed behind and the car counted as off-track, and was slowed, at the next corner), and the AI turns around at full lock when the target is more than 60° off its nose. This adds position changes and 0.1–0.5% off-track in `--sim`. The constants are in `Physics`.
- **Pit entry**: on the main straight by default. `TrackDefinition.PitEntryBefore` (metres before the line) moves it earlier, with the pit lane and pit wall running around the last corner; the boxes stay on the straight (`Track.PitBoxesStartS`). Derby uses 310: after the junction, before the last corner.
- **Spins** (`Car.LostControl`, `Car.UpdateSpin`): an impact that leaves the car turning at `LoseControlRate`+ while moving at `LoseControlMinSpeed`+ breaks all four tyres loose. The car keeps its momentum, swaps ends and may slide backwards; only counter-steering helps, and it ends when the car is slow or pointing where it is going. Softer hits only give the brief yaw kick. `Car.Speed` is 0 when sliding backwards: use `Velocity.Length` to test whether a car is stopped. A lower `LoseControlRate` (2.2) gave 3x the spins and far too many VSCs.
- **Lost wheel** (`Car.LostWheel`, `Race.CheckWheelLoss`): a single hit of `WheelLossHit`+ damage that leaves the car at `WheelLossDamage`+ tears off the nearest wheel (it rolls away: `Race.LooseWheels`, only for show). The car is slow, has half the grip, pulls to that side and shakes. The AI decides once (`AiDriver.DecideOnLostWheel`, `Race.TowPaysOff`): pull over and call the tow, or limp to the pits (to the flag on the final lap), whichever is quicker. Pit repairs refit the wheel and cannot be skipped; a red-flag restart refits it too. Under the VSC a three-wheeled car may be passed. It practically never happens in the normal `--sim` races (no hit is big enough): force it to test.
- **Ghost** (`Models/GhostLap.cs`): `GhostRecorder` samples the player's lap at 30 Hz; the fastest recorded timed lap (any session) is saved per track in `~/.config/ApexRush/ghosts/` (dropped if the track length changes; off in `--sim`). It is separate from the lap record: records set before ghosts existed have no path. V toggles it, on by default in practice / qualifying.
- **Rivalries** (`Race.HoldGrudge`, `Car.GrudgeAgainst`): the car that drove into the other one is to blame, and the victim holds a grudge (cools down in `GrudgeCoolTime`, not kept between races). From `GrudgeRival` on, the AI follows closer, brakes a little later behind that car, gives it less room and moves across to block it on straights (never within 9 m, never under the VSC).
- **Team radio** (`Models/TeamRadio.cs`): messages for a human player only (silent while `Player.Ai` drives, so nothing in `--sim`). `Say(topic, text, every, urgent)` limits repeats per topic. B toggles it.
- `Race.State` becomes `Finished` as soon as the player takes the flag, while the others still race: anything that must keep working for them (tow, marshals) tests for `Countdown`, not `Running`.
- **Fuel estimate** (dash "~x laps", fuel needed to finish, pit plan): the average fuel use of the car's last 10 clean laps (`Car.FuelLapHistory`, `Race.FuelPerLap`), +`FuelMeasuredMargin` for the fuel needed to finish. The player's laps are saved per track in `~/.config/ApexRush/fuel-usage.json` (`FuelLog`, dropped if the track length changes; off in `--sim`) and loaded at the start of each session. A lap does not count (`Race.FuelLapSpoiled`, `Car.LapFuelDirty`) with the VSC or red flag out, any car or wall contact, a spin, off-track (grass), in the pit lane (in-lap and out-lap), out of fuel, or the lap from the grid. Until a lap has been measured: the old formulas (dash: burn factor 0.8, shown in grey; needed to finish: `FuelBurnEstimate` 0.85). The real burn factor is about 0.7, or 0.82 at Daytona. AI pit strategy still uses the formula.
- The fixed timestep is 1/120 s (`Race.FixedStep`). Track units are metres. Screen y points down. Lateral + is to the right of the direction of travel.

## Build and test

- Build: `dotnet build -v q 2>&1 | grep -E " error |Error\(s\)"`
- Headless regression: `dotnet run --no-build -- --sim` (`Models/Simulation.cs`). It races every track at every difficulty. Check that off-track stays at 0.0%, every car finishes, and lap times and passes look sane.
- For a one-off experiment, copy `Simulation.cs` first. Insert an env-gated block at the top of `Run()`, then restore the file afterwards. Never leave test blocks in.
- Rendering a frame offscreen works through a temporary hook in `Program.cs`: `BuildAvaloniaApp().SetupWithoutStarting()`, then `RenderTargetBitmap.Render(new RaceCanvas{Race=race})`. Restore `Program.cs` afterwards.

## Tracks: how the real circuits were built

All tracks except Derby are traced from OpenStreetMap, then scaled down and smoothed for the game. The tools and the OSM inputs live in `tools/tracks/`. The OSM data (© OpenStreetMap contributors, ODbL) is saved there, so a rebuild needs no network. Run the Python tools with `python3 -I` from `tools/tracks/osm/`, except `inject.py` and `add_allt.py`, which run from the project root.

### Pipeline

1. **Fetch.** Run `../fetch.sh <name> <south> <west> <north> <east>`. It queries the Overpass API for `highway=raceway` ways plus `route=raceway|racetrack|motor` and `sport=motor` relations in that box.
   - It sends only the box and the generic User-Agent `track-shape-tool/1.0`; never put personal data in the request.
   - Overpass often returns 502 or rate-limits: retry with waits of 10, 20, 40 and 60 s, and check that the file contains `"elements"`.
   - Make the box generous; Suzuka's first box was too small.
2. **List the ways.** Print each way's name, tags and `oneway`. Circuit areas include karting tracks, short layouts, run-offs, ovals and chicane bypasses, which must be excluded.
   - If the pit lane only has `name:en` (Montreal), copy it into `name`.
   - Where the circuit is mapped as a relation (Long Beach, Monaco, Silverstone), turn the members into a ways file first (`*_g.json`). Members with role `pit_lane` get the name `Pit lane (rel)`.
3. **Trace the lap.** Run `../trace.py graph <ways.json> <out.tr.json> <real_lap_m> '<exclude_regex>' ['<include_regex>'] [reverse] snap=N`. It works on way names:
   - It splits ways at shared nodes and builds a directed graph that respects `oneway`.
   - It searches for the cycle whose length is closest to the official lap length. Always pass the real lap length from Wikipedia or the circuit site.
   - `snap=N` joins loose way ends within N metres, for gaps in the mapping. 8 is the default; Suzuka needed 20.
   - It prints the ways it chose, the lap length and the direction (clockwise or anticlockwise on screen).
   - Check the direction against the real racing direction and add `reverse` if it is wrong. Output is `{loop, pit}` in metres: x east, y south.
4. **Find the pit side.** Run `../pitways.py <out.tr.json> <ways.json>`. For each pit-named way it shows which side of the lap it runs on, where, and how far from the track.
   - Use the main pit lane along the start/finish straight. Several tracks have extra "Pit Lane" ways; Yas Marina's longest one was renamed `MAIN PIT`.
   - `PitSide` is +1 when the pit lane is on the RIGHT of the direction of travel and -1 when it is on the LEFT. This was wrong on several of the old hand-made tracks, so always check it here.
5. **Build control points.** Run `../build.py <out.tr.json> <ways.json> '<pit_regex>' <scale> <min_game_radius> <out_prefix> [spread_deg]`:
   - It resamples the lap every 2 m.
   - It smooths only corners tighter than `min_game_radius` (in game metres, usually 14). Points are re-spaced every 20 iterations; otherwise hairpins collapse and never converge.
   - It finds the longest straight, with heading spread up to `spread_deg` (default 3), that runs beside the pit lane. That straight becomes CP0→CP1: the main straight. The start line is at 42% of it and the pit lane is sized from it, at 9 m per box.
   - It places control points 10, 22 or 60 m apart depending on the bend, and writes `<out_prefix>.cps.json` plus a PNG preview. Always look at the PNG and compare it with a real map of the circuit.
   - It prints the pit side relative to the straight; check that it agrees with step 4.
6. **Inject.** Back up `Models/TrackDefinition.cs`, then run `python3 -I tools/tracks/inject.py <TrackName> <file.cps.json>`. Set `PitSide`, `Width`, `HasBridge` (figure-of-eight crossing on a bridge), the description and the scenery by hand.
7. **Check.**
   - Run `python3 tools/tracks/add_allt.py`, build, then `ALLT=1 ONLY=<Name> dotnet run --no-build -- --sim`.
   - Then restore `Simulation.cs`.
   - Healthy output:
     - The tightest racing-line radius is not tiny.
     - The gap between different parts of the track is more than 0 m. Otherwise two parts overlap, unless they cross on a bridge.
     - There are at least about 6 pit boxes. The pit lane is well clear of the track (Monaco first came within 4 m).
     - Both 22-car races finish 22/22, off-track is about 0%, there are no position jumps and nothing gets stuck.
   - Add `FORCEPIT=1` to exercise pit stops. Queues at the pit entry are known behaviour.
   - Finally run the full `--sim` regression.

### Settings that produced the current tracks

| Game name | OSM box (S W N E) | Trace: lap m, exclude regex | Build: pit regex, scale, notes |
|---|---|---|---|
| Brazil | -23.712 -46.705 -23.695 -46.690 | 4309, `pit\|kart\|quartermile` | `^Pit Lane$`, 0.75 |
| Florida | 29.175 -81.082 29.196 -81.060 | 4023, `pit\|chicane\|horseshoe\|dogleg\|flat track` | `^Pit Lane$`, 0.85, spread 22 |
| California | 33.756 -118.205 33.772 -118.183 (relation) | 3167, nothing excluded (`longbeach_g.json`) | no pit regex (`''`), 0.9 |
| Wisconsin | 43.785 -88.005 43.810 -87.980 | 6515, `pit\|bend` | `^Pit Lane$`, 0.7 |
| Georgia | 34.133 -83.827 34.155 -83.805 | 4088, `pit\|club\|short\|motorcycle` | `^Pit Lane$`, 0.75, **min radius 24** (14 caused position jumps in the Esses) |
| Monaco | relation (`monaco_g.json`) | 3337, `stands\|pit`, snap=20 | `Pit lane \(rel\)`, **0.85, spread 30** (7 boxes, pit lane 20 m clear) |
| Italy | 45.605 9.270 45.635 9.300 | 5793, `pit\|sopraelevata\|pirelli\|junior\|anello\|tondo` | `^Pit Lane$`, 0.75 |
| Belgium | 50.415 5.945 50.450 5.990 (raceway ways only) | early prototype tools (`chain.py`/`smooth2.py`); the loop is in `osm/belgium.loop.json` | scale 0.7. To redo it, use the standard pipeline at 0.7 and compare with the current Spa, which the user approved as "perfect" |
| Britain | relation (`silverstone_g.json`) | 5891, `^Pit lane \(rel\)` | `Pit lane \(rel\)`, 0.75 |
| Indiana | (`indy.json`) | 4023, `IMS\|dirt` | `IMS Pit Lane\|Warmup Lane/Pit Entry`, 0.8 |
| Japan | 34.833 136.512 34.852 136.548 (`suzuka2`) | 5807, `pit\|南コース\|カート\|kart\|ツーリング\|チララ\|ene-1\|アドバンス\|プッチ\|DREAM\|アクロ`, snap=20 | `^Pit Lane$`, 0.78, `HasBridge = true` |
| Spain | 41.560 2.248 41.580 2.272 | 4657, `pit\|kart\|flat\|cross\|junior\|long lap\|nissan\|offroad\|cutting` | `^Pit Lane$`, 0.75 |
| Canada | 45.493 -73.537 45.517 -73.513 (`montreal2`: name:en copied to name) | 4361, `pit` | `Pit Lane`, 0.75, width 15 |
| Austria | 47.210 14.752 47.230 14.775 | 4318, `Südschleife\|Boxen\|long lap\|chicane` | `Boxenstra`, 0.8 |
| Mexico | 19.393 -99.102 19.414 -99.078 | 4304, `pit` | `^Pit Lane$`, 0.75 |
| Abu Dhabi | 24.458 54.592 24.480 54.615 (`yasmarina2`: longest Pit Lane renamed MAIN PIT) | 5281, `kart\|pit` | `^MAIN PIT$`, 0.75, spread 10 |
| Derby | hand-made, not traced | | |

- Unless noted otherwise, the trace uses snap=8 and the build uses a minimum radius of 14.
- Pit sides in the game: Brazil, Florida, Indiana, Canada and Derby use -1 (left); all the others use +1 (right).
- A rebuild from these files reproduces the shipped control points: Spain exactly, Italy within 1–2 m. Italy was built before the re-spacing change to the smoothing.

### Lessons

- Never draw a real circuit from memory. Trace it from OSM; the user notices when it is wrong ("Belgium does not look like Spa").
- The trace must match the official lap length. If the best cycle is far off, a way is missing (use snap), excluded by mistake, or a bypass got in.
- Scale is usually 0.7–0.9. Smaller scales make hairpins too tight and leave too little room for the pit lane. Tight street circuits need a larger scale and a wider straight tolerance (Monaco: 0.85 and 30°).
- After changing a track, delete or ask about its old lap record in `~/.config/ApexRush/lap-records.json`, because the layout is no longer comparable.
