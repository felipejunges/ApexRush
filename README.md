# APEX RUSH

A top-down racing game made for quick, casual fun, with a few of the rules of Formula 1 to keep things interesting.

> **This game was created by Claude** (Anthropic's AI) in Claude Code: the code, the physics, the AI drivers, the synthesised engine sound and the track-building tools. It is a hobby project. It is not affiliated with or endorsed by Formula 1, the FIA or any circuit.

## The idea

Pick a track, pick a difficulty, and race. A session should take minutes, not hours. It is not a simulator: you get a taste of race weekend strategy without the hassle.

## F1-style rules in the game

- **Sessions:** free practice, qualifying (a timed session that sets the grid), and the race.
- **Start lights:** five red lights come on, then go out.
- **Tyres:** Soft (more grip, wears fast) and Hard (less grip, lasts longer). Worn tyres lose grip.
- **Pit stops:** change tyres, add fuel and repair damage. The pit lane has a speed limiter.
- **DRS:** in the DRS zone you can open the rear wing for extra top speed, if you were close enough to the car ahead at the detection line. Braking closes it.
- **KERS / energy:** harvest energy under braking and deploy it for a power boost, in several modes.
- **Slipstream:** following closely gives you a tow on the straights.
- **Blue flags:** backmarkers let the leaders through.
- **Damage:** contact with cars and walls costs top speed and acceleration until it is repaired in the pits.
- **Ghost car:** race a see-through copy of your fastest recorded lap, with the live gap to it.
- **Rivalries:** drivers remember who hit them, and attack and defend harder against that car.
- **Team radio:** your engineer calls out gaps, tyres, fuel, the pit window and angry rivals.
- **Virtual Safety Car:** when a car is stranded against a wall, the VSC slows the whole field until the marshals clear it.

## Tracks

There are 17 tracks. Sixteen are based on real circuits, traced from OpenStreetMap data and scaled down for the game: Brazil, Florida, California, Wisconsin, Georgia, Monaco, Italy, Belgium, Britain, Indiana, Japan (with the figure-of-eight bridge), Spain, Canada, Austria, Mexico and Abu Dhabi. **Derby** is an original, hand-made track.

Map data © OpenStreetMap contributors, under the ODbL.

## Controls

| Key | Action |
|---|---|
| Arrows / WASD | Steer, throttle, brake |
| X | Hard brake |
| Space | Open DRS |
| Shift / Ctrl | KERS mode up / down |
| C | Toggle automatic KERS charging |
| A / Z | Shift up / down (manual gearbox) |
| P | Request a pit stop |
| T | Choose the next tyre compound |
| H | Corner hints on / off |
| V | Ghost of your fastest recorded lap on / off |
| B | Team radio on / off |
| + / - | Zoom |
| M | Sound on / off |
| F1 | Keyboard guide |
| Esc | Pause (Q quits, R restarts) |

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
