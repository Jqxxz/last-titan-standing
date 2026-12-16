# Last Titan Standing

A 3D kaiju destruction game for Windows. You are a 60–90 m titan in a huge city by the sea: tear it apart, fight the army, defeat rival titans and evolve.

## Install
Download `LastTitanStanding-win-x64.zip` from **Releases**, unzip it and start `LastTitanStanding.exe`.
Single standalone exe, nothing else to install.

## Controls
| Key | Action |
|---|---|
| **W A S D** / **Mouse** | Move / camera |
| **Shift** / **Space** | Sprint / jump (heavy landing shockwave) |
| **Left click** | Claw combo: swipe, swipe, smash |
| **Right click (hold)** | Charge and fire atomic breath, aim with the camera |
| **Q** / **F** | Tail whip / ground stomp |
| **E** / **Tab, wheel** | Special ability / switch special |
| **R** | Roar: restores energy, the military falters |
| **Esc** · **F11** · **F12** | Pause · fullscreen · screenshot to Pictures |

## Features
| Area | What it does |
|---|---|
| **Destruction** | ~420 buildings that break apart chunk by chunk. Floors above a hole fall as tumbling debris, wrecked buildings collapse in dust. Cars, trees, street lights, harbour cranes, ships, containers. |
| **Titans** | KAIZER (balanced, blue breath), THORNBACK (armoured, green), VOLTREX (fast, violet). Fully procedural animation: walk cycle, dragging tail, attack poses, dorsal plates that glow tail-to-head while the breath charges. |
| **Abilities** | Health, stamina and energy. Breath with charge-up and cooldown, claw combo, tail whip, stomp, jump, roar. Specials: Dorsal Flare, Nuclear Pulse, Titan Rage. |
| **Enemies** | SKARRGOTH rises from the ocean (swipe, charge, magma spit, slam). KRONAXIS adds a beam. AI with telegraphed attacks, stagger and enrage. Tanks, helicopters and jets over 5 threat levels. |
| **Scoring** | Combo multiplier up to x8, score feed and popups, boss health bars. |
| **Progression** | Evolution Points from each run (1 per 2,500 points, +8 per titan). 4 forms per titan (Juvenile → Apex → Burning → Thermonuclear) and 9 mutations. Victory, then endless mode. |
| **Look & sound** | Sunset city with lit windows, animated ocean, fire, smoke, explosions, dynamic lights, bloom, FXAA, cinematic boss intros, camera shake. All sounds and music are synthesised in code. |

## Develop
Needs the .NET 8 SDK.
```
dotnet run -c Release          # play from source
.\build.ps1                    # standalone exe + release zip in dist\
.\build.ps1 -Test              # also run the automated play-through
```
`LastTitanStanding.exe --autotest <folder> [--bosses] [--titan voltrex] [--form 3] [--abilities]` plays the game by itself, saves screenshots and logs FPS and game state to `<folder>\log.txt`.

## Structure
```
src/App.cs            window, main loop, all menu screens
src/Game/             GameSession (combat, scoring, waves, military spawns), camera, progression data
src/Actors/           PlayerTitan, EnemyTitan, Military (tanks, helicopters, jets, projectiles)
src/World/            city generation, destructible buildings, damage/raycast queries, debris
src/Render/           instanced renderer, GLSL shaders, post-processing, particles
src/Audio/            procedural sound effects and music
src/UI/               UI kit and HUD
src/AutoTest.cs       scripted play-through used to verify builds
```
Built with C# and [raylib-cs](https://github.com/raylib-cs/raylib-cs). Saves and the log are in `%LOCALAPPDATA%\LastTitanStanding`.

## Limits
- Titans are built from primitive shapes (stylised, not realistic models).
- No real sun shadows, only blob shadows under the titans.
- Windows only.
