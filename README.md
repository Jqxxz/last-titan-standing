# Last Titan Standing

A 3D kaiju destruction game for Windows. You are a 60–90 m titan in a 3 km megacity by the sea: tear it apart, fight the army, defeat rival titans and evolve.

## Install
Download `LastTitanStanding-win-x64.zip` from **Releases**, unzip the **whole folder** and start `LastTitanStanding.exe`
(keep `raylib.dll` and the `software` folder next to it). Nothing else to install. Needs Windows 10 or 11 (64-bit).

- On first start the game tests your graphics in the background and picks a quality preset that suits your PC.
- No compatible graphics driver (old onboard graphics, missing driver, virtual machine)? It switches to the bundled
  Mesa software renderer by itself, so it still runs, just at lower quality.
- If Windows shows "Windows protected your PC", click **More info → Run anyway** (the exe is not code-signed).
- Start options: `--safe` (no MSAA/high-DPI), `--software` (force software graphics), `--reprobe` (re-test graphics).

## Controls
| Key | Action |
|---|---|
| **W A S D** / **Mouse** | Move / camera |
| **Shift** / **Space** | Sprint / jump (heavy landing shockwave) |
| **Left click** | Claw combo: swipe, swipe, smash |
| **Right click (hold)** | Charge and fire atomic breath, aim with the camera |
| **Q** / **F** | Tail whip / ground stomp (in the air: ground pound) |
| **Ctrl** / **C** / **Mouse 4** | Dash; dash through an attack for a perfect dodge with slow motion |
| **E** / **Tab, wheel** | Special ability / switch special |
| **R** | Roar: restores energy, the military falters |
| **Esc** · **F11** · **F12** | Pause · fullscreen · screenshot to Pictures |

## Features
| Area | What it does |
|---|---|
| **City** | A 3 km × 3 km Tokyo-dense grid with ~5,000 buildings: three skyscraper districts with supertalls up to ~470 m (podium, tower and setback crown), a lattice broadcast tower, a winding river with bridges, a harbour with cranes and ships, tree-lined avenues, ~8,000 props, and a snow-capped volcano on the skyline. |
| **Destruction** | Every building breaks apart chunk by chunk. Floors above a hole fall as tumbling debris, towers fall when their podium goes, collapses throw out billowing dust surges, glass shards and irregular rubble. |
| **Titans** | KAIZER (balanced, blue breath), THORNBACK (armoured, spiked, club tail), VOLTREX (fast, horned, crackling arcs). Each is one seamless sculpted, skinned model with scales, teeth, claws and a jointed jaw. |
| **Animation** | Skeletal rig with planted feet (two-bone IK), weight shift and hip sway, spine twist into claw swipes, head and neck aiming, a physically dragged tail, and dorsal plates that glow tail-to-head while the breath charges. Rival titans walk on four IK-planted legs and rear up to attack. |
| **Abilities** | Health, stamina and energy. Breath with charge-up and cooldown, claw combo, tail whip, stomp, jump, roar. Specials: Dorsal Flare, Nuclear Pulse, Titan Rage. |
| **Enemies** | Campaign: SKARRGOTH (crystal beast from the ocean), ZHARAK (magma behemoth), KRONAXIS (void monarch with a beam). Endless mode adds SERRAKH (storm stalker). Telegraphed AI, stagger and enrage. Tanks, helicopters and jets over 5 threat levels. |
| **Final battle** | Unlock everything (all titans, every form, every mutation) to open FINAL BATTLE in the main menu: a duel against MAGORR, the Primal Colossus: a giant ape as tall as the skyscrapers that fights only with its fists, knuckle-walks, stands up and pounds its chest. A fully grown titan is just a little smaller. |
| **Boss fights** | Every titan enters phase 2 at half health with an enrage roar and shockwave, then adds a leap slam (red ring on the ground marks the landing) and punch flurries. Hit a titan during its wind-up to counter and stagger it. Slow-motion finishers. |
| **Run goals** | Timed contracts (topple skyscrapers, wreck the military, hit a combo, swat helicopters) pay bonus points and EP. Combo milestones at 25, 50, 100, 200 and 400. Glowing orbs from toppled towers refill energy and health. Explosive fuel depots at the harbor go up in chain reactions. |
| **Scoring** | Combo multiplier up to x8, score feed and popups, boss health bars. |
| **Progression** | GIGANTISM (10 levels, +12% size each, stacking to about 3x) makes your titan bigger and stronger. Evolution Points from each run (1 per 2,500 points, +8 per titan). 4 forms per titan (Juvenile → Apex → Burning → Thermonuclear) and 9 mutations. Victory, then endless mode. |
| **Graphics** | HDR rendering with filmic tonemapping, physically based materials (GGX specular, Fresnel, roughness/metalness), wet glossy skin with subsurface tint, soft Poisson-filtered sun shadows, screen-space ambient occlusion and volumetric sun shafts. Adaptive performance scales resolution and draw distance on the fly to hold your monitor's refresh rate; frustum culling and cheaper shadow updates keep every preset fast. Quality presets from **Potato** (50% resolution, no shadows, for old laptops) to **Ultra** (125% supersampling), plus individual options for resolution, shadows, AO, sun shafts, bloom, effects, draw distance and an FPS limit. |
| **Look & sound** | Blue-hour sky and haze, sun shadow maps, reflective glass facades with whole lit office floors, animated ocean and river, layered explosions (flash, fireball, lit smoke, streaking sparks, chunks), flames and embers, molten breath scars, splashes, dynamic lights, bloom, ACES tonemapping, FXAA, cinematic boss intros. All sounds and music are synthesised in code. |

## Develop
Needs the .NET 8 SDK.
```
dotnet run -c Release          # play from source
.\build.ps1                    # standalone exe + release zip in dist\
.\build.ps1 -Test              # also run the automated play-through
```
`LastTitanStanding.exe --autotest <folder> [--bosses] [--preview] [--titan voltrex] [--form 3] [--abilities] [--noshadow]` plays the game by itself (or with `--preview` shows every titan from three angles), saves screenshots and logs FPS and game state to `<folder>\log.txt`.

Models are sculpted in code from signed-distance shapes (`src/Render/MeshBaker.cs`) and baked once on first start into `%LOCALAPPDATA%\LastTitanStanding\cache`.

## Structure
```
src/App.cs            window, main loop, all menu screens
src/Game/             GameSession (combat, scoring, waves, military spawns), camera, progression data
src/Actors/           PlayerTitan (+PlayerRig), EnemyTitan (+EnemyRig), TitanShapes (sculpts), Military
src/World/            city generation, destructible buildings, damage/raycast queries, debris
src/Render/           instanced renderer, shadow maps, GLSL shaders, post-processing, particles,
                      MeshBaker (SDF sculpting + surface nets), SkinnedModel (CPU skinning), Meshes (props/vehicles)
src/Audio/            procedural sound effects and music
src/UI/               UI kit and HUD
src/AutoTest.cs       scripted play-through used to verify builds
```
Built with C# and [raylib-cs](https://github.com/raylib-cs/raylib-cs). Saves and the log are in `%LOCALAPPDATA%\LastTitanStanding`.

## Limits
- Titans are sculpted procedurally, so they are stylised rather than hand-modelled.
- Distant rival titans and the far skyline are not shadowed (shadows cover ~1.3 km around you).
- Windows 10/11 only. Software graphics mode runs at reduced quality (about 30 FPS on a 6-core CPU).

Third-party: Mesa 3D (MIT) in `software/`, see `software/NOTICE.txt`. `build.ps1` downloads and checksum-verifies it.
