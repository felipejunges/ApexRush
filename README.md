# APEX RUSH

A top-down racing game made for quick, casual fun, with a few of the rules of Formula 1 to keep things interesting.

> **This game was created by Claude** (Anthropic's AI) in Claude Code: the code, the physics, the AI drivers, the synthesised engine sound and the track-building tools. It is a hobby project. It is not affiliated with or endorsed by Formula 1, the FIA or any circuit.

## The idea

Type your driver name, pick a track, pick a difficulty, and race. A session should take minutes, not hours. It is not a simulator: you get a taste of race weekend strategy without the hassle.

## F1-style rules in the game

- **Sessions:** free practice, qualifying (a timed session that sets the grid; ESC, then E skips to the end and keeps your best lap), and the race.
- **Start lights:** five red lights come on, then go out.
- **Tyres:** Soft (more grip, wears fast), Hard (less grip, lasts longer), Intermediate (for light rain and a damp track) and Wet (for the rain). Worn tyres lose grip.
- **Track conditions:** % of rain (0% is always dry, 100% rains all the time, anything in between is drawn by lot so that it rains about that much of the time), custom (you choose the weather at the start and a list of changes, each with its minute) or "God mode" (9 / 0 make the weather better / worse while you drive).
- **Weather:** five stages: sunny, cloudy, light rain, rain and thunderstorm. The track follows little by little. Light rain makes it about 60% wet, rain 90% and a thunderstorm soaks it completely, in two minutes. The sun dries a soaked track in about eight minutes; under clouds it takes twelve. A wet track takes grip from every tyre (22% when soaked) and changes the tyre temperature: slicks go cold in the wet, rain tyres overheat in the dry. Your pit crew has the forecast: the next three changes and the time left until each (when no more changes are coming, the last weather is repeated 5 minutes later each time). It is shown as small icons under the minimap (bottom right), next to the weather now and a drop that fills up as the track gets wetter, the engineer warns you about changes, and the suggested tyres take it into account (not in "God mode", where you make the weather). Slicks are fastest up to about 40% wet, intermediates up to about 75%, wet tyres above that.
- **Tyre and fuel consumption:** 1x, 2x or 4x in the menu, for all cars: lower means fewer pit stops.
- **Tyre rule (optional):** tick it in the menu and everyone must use both dry tyres, soft and hard, for at least a lap each, or get 60 seconds added at the flag. It is dropped as soon as it rains during the race.
- **Tyre temperature:** tyres grip best between 80 and 105 °C. They are perfect at the start of the race, but cold when they come out of the pits: take it easy for most of the first lap (softs warm up faster than hards). They cool down on the straights. Sliding, holding full lock and brake pressure above 80% overheat them. The dash shows the temperature. The computer drivers have the same tyres.
- **Pit stops:** your crew comes out when you request the stop and needs 10 seconds to get ready. If you forget, it only starts when you drive into the pit lane. Change tyres, add fuel and repair damage. Set the tyres and fuel while driving; once they are done, accelerate to skip the rest of the repairs. The pit lane has a speed limiter. Coming out, you cannot cross the white pit exit line until it ends, and other cars can hit you.
- **DRS:** in the DRS zone you can open the rear wing for extra top speed, if you were close enough to the car ahead at the detection line. Braking closes it.
- **KERS / energy:** harvest energy under braking and deploy it for a power boost, in several modes.
- **Slipstream:** every fast car leaves a cone of disturbed air behind it. The faster it goes, the closer you are and the better you line up behind it, the bigger the tow. F3 shows the cones, and a window with everything that affects your speed.
- **Blue flags:** backmarkers let the leaders through (not under the VSC or safety car).
- **Pit wall:** a solid wall separates the track from the pit lane on every circuit.
- **Damage:** contact with cars and walls costs top speed and acceleration until it is repaired in the pits.
- **Ghost car:** race a see-through copy of your fastest lap, with the live gap to it: the best of all times or of this session only. The menu sets it for practice and qualifying.
- **Rivalries:** drivers remember who hit them, and attack and defend harder against that car.
- **Team radio:** your engineer talks to you about the best moment to refuel, gaps, cars nearby, fuel use, tyres and angry rivals. Choose how much: only necessary, normal or everything. The voice is made offline with Flite or eSpeak NG when one of them is installed (on Debian / Ubuntu: `libflite1` or `libespeak-ng1`); otherwise the radio is text only.
- **Yellow sectors:** every track is divided into sectors of about 400 m. A stopped, spinning or crippled car turns its sector yellow (on the minimap and by the lights beside the track), and everyone in it is limited to 130 km/h. Cars with a yellow ring are in danger: you may pass them, also under the VSC or safety car.
- **Virtual Safety Car (VSC):** a sector that stays yellow for 3 seconds brings out the VSC: 130 km/h for everyone, no overtaking. Five seconds after the danger has gone it is ending, and the green flag follows. The menu sets how easily it comes out: normal, less (7 seconds) or none.
- **Safety Car (SC):** when a car loses a wheel, the real safety car waits in the pits until the leader is about to come past, and goes out in front of it at 130 km/h. Cars still in between may pass it, but nobody may pass another car, not even a lapped one. Once the whole field runs together in one line, lapped cars are waved by to get a lap back, and 30 seconds later the safety car goes in: green flag when the leader crosses the line.
- **Corner cutting:** the grass hardly slows the car, but the tail steps out on it: lift and steer gently, or you spin. Time gained off the track must be given back: slow down until the banner is gone (it turns green while it counts), within 15 seconds, or you get a drive-through penalty. Big shortcuts get one at once, and leaving out a piece of the lap always counts, also under a yellow flag. Time not given back by the flag is added to your time, plus 5 seconds. In practice and qualifying the lap is deleted instead. Running wide and losing time costs nothing extra. Every sector starts with a checkpoint: leave out 100 m or more of the lap with a checkpoint in it, and you are disqualified, in practice, qualifying and the race alike (after qualifying you start the race from the back). It counts once you have been back on the track for 1.5 seconds: turn round before that and return to where you left it, and nothing happens. The computer drivers follow the same rule.
- **Penalties:** if you gain a place under the VSC or SC (or pass the safety car as the leader), give it back within 15 seconds or you get a drive-through penalty: once the green flag is out, drive through the pit lane without requesting a stop (a pit stop does not count). A penalty not served by the finish adds 20 seconds to your time. The computer drivers follow the same rule.
- **Reverse gear:** nobody puts a stuck car back on the track. Press the brake once the car stands still to reverse out. The computer drivers do the same.
- **Tow:** stuck, too damaged or out of fuel? Stop and press G. After 6 seconds your car is moved to your pit box, where it waits 1.5 times as long as the drive there would have taken. Then your crew takes over. With a wheel missing this is usually quicker than limping back. Each further tow of the same car in a session takes longer: 1.75 times the drive, then 2 times, and so on.

## Tracks

There are 17 tracks. Sixteen are based on real circuits, traced from OpenStreetMap data and scaled down for the game: Brazil, Florida, California, Wisconsin, Georgia, Monaco, Italy, Belgium, Britain, Indiana, Japan (with the figure-of-eight bridge), Spain, Canada, Austria, Mexico and Abu Dhabi. **Derby** is an original, hand-made track.

Map data © OpenStreetMap contributors, under the ODbL.

## Controls

| Key | Action |
|---|---|
| Arrows / WASD | Steer, throttle, brake; press the brake again once the car stands still to reverse |
| 1 / 2 | Less / more brake pressure (50–100%, starts at 75%; above 80% the tyres lock at speed) |
| Space | Open DRS |
| Shift / Ctrl | KERS mode up / down |
| C | Toggle automatic KERS charging |
| A / Z | Shift up / down (manual gearbox) |
| P | Request a pit stop (the crew is ready 10 seconds later) |
| T | Tyres for the next stop: hard, soft, intermediate, wet or none |
| < / > | Less / more fuel to add at the next stop, 0 to 100 L in steps of 5 (automatic until you change it); what does not fit in the tank is left out |
| / | Fuel for the next stop back to automatic: just enough to finish |
| 9 / 0 | Better / worse weather ("God mode" track conditions only) |
| H | Corner hints on / off |
| Y | Tyre heat and wear at this moment: none, window (by cause) and bar below the car (total heat), only the window, only the bar |
| L | Standings: time gaps to you or to the leader |
| V | Ghost: best lap of all times, best of this session, or none |
| B | Team radio: only necessary, normal, everything, off |
| + / - | The engineer talks more / less |
| Page Up / Page Down | Zoom |
| M | Car sounds on / off |
| F1 | Keyboard guide |
| Esc | Pause (Q quits, R restarts) |

## Installation

There are two ways to play: build an installer, or run the game from the source code (see below). You need the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) for either one. The computer where you install the game does not need .NET.

### Linux (Debian, Ubuntu, Mint and similar, x64)

```bash
packaging/build-installers.sh linux
sudo apt install ./artifacts/ApexRush-0.0.2-linux-amd64.deb
```

Then open **Apex Rush** from the applications menu, or run `apexrush` in a terminal. To uninstall: `sudo apt remove apexrush`.

### Windows (10/11, x64)

The installer is built by a Bash script that runs Inno Setup in [Docker](https://docs.docker.com/get-docker/). You can build it on Linux and copy the result to the Windows computer:

```bash
packaging/build-installers.sh windows
```

Run `artifacts/ApexRush-0.0.2-win-x64-setup.exe` on Windows and follow the steps. The installer is not code-signed, so Windows may show a SmartScreen warning. To uninstall, use **Settings > Apps**.

To build both at once, run the script with no arguments. The version comes from `<Version>` in `ApexRush.csproj`.

Uninstalling does not delete your lap records, ghosts and settings: they are in `~/.config/ApexRush/` on Linux and `%APPDATA%\ApexRush\` on Windows.

## Building and running

You need the [.NET 10 SDK](https://dotnet.microsoft.com/).

```bash
dotnet build
dotnet run
```

The game is built with [Avalonia 11](https://avaloniaui.net/) and CommunityToolkit.Mvvm. Sound uses OpenAL through Silk.NET.

To run a headless test that races every track at every difficulty:

```bash
dotnet run --no-build -- --sim
```

## Have fun

It is meant to be picked up and played. Have fun!
