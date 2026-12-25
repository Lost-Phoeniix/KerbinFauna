# Kerbin Fauna: for working on the mod itself

Texts here name tools and tests of the development folder (`work/kk/`, `tests/`), which are not in this repository.

## Build from source

`package.ps1 -Zip` builds the DLL against your KSP install (set `KSP_ROOT` if it isn't in Steam's default folder) and makes
`out/KerbinFauna-<version>.zip`. The models (`fauna.bundle`, 61 MB) are not in git: put the one from a release zip next to
`package.ps1`. Paths below starting with `work/kk/` are the development folder's model and test tools, which are not in this repository.

## Models of the bundle

- **On the ground.** Animals stand on the terrain as KSP draws it (the visible PQS quad mesh, at any distance). Near the camera
  the body lies in the ground's plane: one plane through the ground half a body length (at least 1 m) ahead, behind and to each
  side, worked out every frame, so it follows the lie of the land but not every bump of the mesh. The feet play as animated, with
  no foot IK (removed 2026-12-10: it lifted feet wrongly and jerked on Parallax's bumps). `work/kk/fauna-tools/leg-check.ps1`
  walks every creature over flat ground offline and reports per foot how far it moves backwards over the ground (0 for a good
  model). Legs are found automatically to pick the standing pose (the bones that come down to the ground in the walk clip; per
  chain the top one is the ankle); `MODEL { feet = boneA, boneB, ... }` names them instead. Each standing,
  walking and running clip is raised, lowered and tilted (15 degrees at most) until these feet
  are on the ground (lying and dying: the body).
- **Check a new creature in game:** `work/kk/fauna-ksptest/run.ps1 -Scenes inspect:<name>` finds its habitat, frames one animal from
  four sides and reports how far its lowest point sits from the ground. KSP.log lists, per species,
  the measured speeds and the feet found (`[KerbinFauna] <name> legs: ...`).
- The shipped `fauna.bundle` is built from `work/kk/fauna-export` by `work/kk/fauna-tools/build-fauna-bundle.ps1` (Unity
  2019.4.18, `work/kk/unity/Assets/Editor/KFFaunaBuild.cs`): one prefab per creature id, materials on the creature shader
  (`Shaders/Creature.shader`: Unity's Standard look plus KSP's underwater fog, which Standard lacks; other models' Standard
  materials are switched to it at load), bone props placed by fitting the Blender-to-Unity mapping on the skeleton's bone
  positions (`fauna-tools/prop_to_json.py`), and a check render per creature (`work/kk/fauna-bundle/sheet.png`).
- **Platforms:** on stock KSP the GPU flocks and schools need DirectX 11 (the default on Windows); elsewhere they are drawn as
  herds. **KSP Retooled** (Unity 6) reads the models of `fauna.bundle` and takes only its shaders from `fauna-shaders-<windows|linux|macosx>.bundle`
  (`FaunaWorld.Shaders`; a pack may still bring a whole `<name>-unity6-<os>.bundle`): Windows for DirectX 11 and 12, Vulkan and OpenGL Core,
  Linux for Vulkan and OpenGL Core, Mac for Metal. Built by `work/kk/fauna-tools/build-fauna-bundle6.ps1` (Unity 6000.7.0b11,
  `work/kk/unity6/Assets/Editor/KF6Pack.cs`), which drops the swarm shaders' `only_renderers d3d11`. Flocks and schools run there
  on all but Metal (`FaunaWorld.SwarmsRun`; no Mac to test on).
- **Bird flocks:** `MODEL { flock = 150 }` on a flier draws each of its herds as a GPU flock of that many birds (`BirdFlock.cs`,
  `Shaders/BirdFlock.compute`/`.shader`, in `fauna.bundle`). The flock roams round its home, lands on a patch of dry, even ground,
  feeds there (pecks, looks round, walks a few steps), and takes off again on a timer or at once when a craft, a Kerbal or a
  predator comes near; the alarm runs through the birds on the ground as a wave. In the air each bird keeps its spacing, flies with
  its neighbours, holds its height band over the ground, never turns tighter than a 60 degree bank allows, flaps to climb and glides
  between bouts; it lands down a 1:3 slope to its own spot and flares. Near birds are the species' model, animated from a vertex
  animation texture (`<asset>_flock` and `<asset>_flock_vat`, baked by `work/kk/fauna-tools/bird_to_json.py` from the clips
  fly, glide, idle, eat, walk); far ones are 4 triangles with beating wing tips. The ground is the drawn terrain, sampled on two
  grids (home area and landing patch). 150 birds: 0.14 ms a step offline. Without compute shaders: a plain herd.

### A creature from a download into a bundle, step by step

For the mod's own bundle; everyone else uses the creature editor.

Tried on two raw Sketchfab downloads on 2026-12-08 (an arachnid with garbled take names, a hound in centimetres facing
sideways):

1. **Blender:** open the model. Delete everything that isn't the animal: backdrop spheres, ground planes, cameras, lights.
   Take names can stay as they are.
2. **Export:** File > Export > FBX. Blender's defaults leave the textures out. Set Path Mode = Copy with the embed button on,
   or keep the source `.glb` next to the fbx as `<id>.glb` (its colour textures are then used).
3. **Build:** put it in `work/kk/fauna-export/<id>/<id>.fbx` and run `work/kk/fauna-tools/build-fauna-bundle.ps1 -Ids <id>`.
   - Read the `[KF]` lines: they warn about missing textures and a part far bigger than the rest, and give each gait's
     measured speed.
   - Look at `work/kk/fauna-bundle/_check/<id>.png`: the outer two pictures should show the animal side-on.
4. **Config:** copy `Species/strider.cfg`.
   - Set `name`, `title` and `size` (the size you want it to be: without `scale` the model is sized to it).
   - In `ANIMATION`, name your clips for the roles (`idle = IddleBreathing`, `walk = Walk`). The looping roles loop, whatever
     the clip is called.
5. **Check in game:** `work/kk/fauna-ksptest/run.ps1 -With <folder with your cfg> -Scenes inspect:<id>`. KSP.log says:
   - the scale it used;
   - the measured speeds and the feet found;
   - for a model that walks sideways, the exact `rotation = ...` line to paste.

Not tested: the `.mu` route.

### New or better animations: import, nothing else

Everything that depends on a clip is measured from it when the game loads (ground speed and root motion, feet, the far-tier
flipbook), so a new clip needs no numbers in any config:

1. Export the creature as FBX with takes named after the mod's clips: `idle`, `walk`, `run`, `eat` (also used for grazing),
   `rest`, `alert`, `stalk` (Blender names them `rig|walk`; the part after the last `|` counts). Loops should loop.
   Root motion (the body walking forward through the clip) is fine: it is detected and taken out.
2. Put it in `work/kk/fauna-export/<id>/<id>.fbx` (with its textures) and run `work/kk/fauna-tools/build-fauna-bundle.ps1 -Ids <id>`
   (about two minutes; the check render lands in `work/kk/fauna-bundle/_check/<id>.png`), then `package.ps1`.
3. A different clip name than the defaults: say it in the species' `ANIMATION` node (`walk = Trot01`).
4. Check it in game: `work/kk/fauna-ksptest/run.ps1 -Scenes inspect:<id>` (speeds and feet in KSP.log, a motion burst and the
   ground gap in the results).

## Files

| File | What |
|---|---|
| `Logic/Catalogue.cs` | Pure C#. Reads species and biome maps, validates them, answers "who lives here, how densely". |
| `Logic/Obstacles.cs` | Pure C#. Trees and big rocks as round posts: the way past them and out of dead ends, no body inside one, and stepping up onto low rocks where they lie too close. `FaunaWorld.Obstruct` looks them up in Parallax's data (`ParallaxTrees.cs`). |
| `Logic/Herd.cs` | Pure C#. One herd's brains and bodies (states Graze, Walk, Rest, Alert, Flee, Stalk, Chase, Eat). |
| `Logic/Ecosystem.cs` | Pure C#. All herds near the craft in one frame: predators find, chase and catch prey; prey watch predators. |
| `FaunaWorld.cs` | Game side: cells, biomes, ground, sun, threats from craft, near/far drawing, animation, GPU schools and flocks, `FaunaScenario` (saved deaths). |
| `FishSchool.cs` | Unity only (tested offline in `work/kk/unity`, `fauna-tools/fish-rig.ps1`). A GPU fish school: simulation, culling, drawing. |
| `SwarmModel.cs` | Unity only. Any model made into what the two above draw. |
| `BirdFlock.cs` | Unity only (tested offline in `work/kk/unity`, `fauna-tools/bird-rig.ps1`). A GPU bird flock: when to fly and land, the ground grids, simulation, culling, drawing. |
| `FootIK.cs`, `GaitProbe.cs` | Unity only. Leg detection and standing pose; gait speeds from the clips (checked offline by `leg-check.ps1`). |
| `FaunaApi.cs` | The public cross-mod API. |
| `FaunaBehaviour.cs`, `Examples/Behaviour` | Own behaviour for pack makers (`FaunaBehaviour`, `FaunaHerd`), and the worked example. |
| `FaunaWorld.Craft.cs`, `Logic/Impact.cs` | Animals acting on craft: bird strikes, pack creatures pushing and ramming, pack makers' behaviours; the physical rule for a hit. |
| `CreatureEditor.Install.cs` | Installing and removing animal packs in the editor (every zip entry checked by `Logic/Creator.PackEntry`). |
| `FaunaParams.cs` | The per-save settings page (KSP Difficulty Settings). |
| `CreatureEditor.cs`, `CreatureEditor.Home.cs`, `Logic/Creator.cs` | The creature editor at the main menu (`Home`: where it lives, map, biome table); guessing clips from names, and the files of an animal pack. |
| `GlbModel.cs` | Unity only (checked offline on 95 models, `work/kk/fauna-tools/glb-check.ps1`). Reads a `.glb` into a prefab. |
| `Logic/Sounds.cs`, `FaunaWorld.Sound.cs` | Which sounds, how loud at the ear, who gets a voice; playing them. |
| `FaunaFinder.cs` | The "Find animals" window in flight; herds put by hand; reading changed creature files again. |
| `Lods.cs`, `Logic/Simplify.cs` | Levels of detail from any mesh. |
| `Logic/SwarmLevels.cs` | The levels of a swarm's animal, down to 20 triangles. |
| `Logic/Noise.cs` | Pure C#. Noise of engines, rotors and wheels; level at a distance; how far it carries. |
| `Logic/Photo.cs` | Pure C#. When a picture counts (half of it in the central frame, big enough, in range, not blocked; the biggest wins), the camera head's axes and zoom steps. |
| `Bestiary.cs` | The Bestiary: met and photographed state (saved by `FaunaScenario`), the met check (in the once-a-second cell pass), the card pictures (`FaunaWorld.CardPicture`) and the dialog. |
| `FieldCamera.cs`, `FaunaWorld.Photo.cs` | Wildlife cameras (`GameData/FieldScience/kfCameras.cfg`, `kfScience.cfg`): the pan-tilt head, lens and stored photos (`ModuleFaunaCamera`, a stock science container), looking through it with the flight camera (`FieldCameraView`), the results dialog (`PhotoResults`), the animals a picture can show. |

## Performance (logic only, measured offline)

Three simulated minutes at 50 fps per scene, a rover and a low jet passing (seen and heard), medians of 5 runs,
one core of a laptop that was also running a game at the time. Built for net40 like the mod and run on .NET Framework 4.8.

| Scene | Animals | Mean per frame | 99th percentile | Per animal |
|---|---:|---:|---:|---:|
| Typical (measured 2026-11 with six species, near 400 animals) | 379 | 0.15 ms | 0.64 ms | 0.40 µs |
| Stress (2.5× the cap) | 970 | 0.47 ms | 1.56 ms | 0.48 µs |
| One school of 200 fish (spacing is n²) | 200 | 0.22 ms | 0.81 ms | 1.1 µs |

The twice-a-second craft sight and noise step costs about 0.05 ms in the typical scene. On .NET 8 the typical scene is 0.10 ms.
KSP runs Unity's Mono, usually somewhat slower than .NET Framework; expect roughly 0.2-0.3 ms for the logic in game
(estimate, not measured). Not measured at all: terrain queries (`groundSamplesPerFrame`), drawing, near-model animation.
Keep schools and flocks under about 100 (GPU schools excepted: thousands of fish, on the graphics card).

## State and shortcuts

- **In-game test** (`FaunaWorld.Test.cs`, only with `GameData/KerbinFauna/kftest.flag`; runner `work/kk/fauna-ksptest/run.ps1`,
  stock copy `C:\KSP_kftest`, `-Look` adds a full graphics set: Scatterer, EVE volumetric clouds, Parallax). Scenes: grass_day,
  mountain_day, grass_night, ocean, desert_day, show_grass/show_mountain/show_shore (pictures), scare, hunt, inspect:<species>,
  school (the nearest GPU school's numbers, pictures under water, a Kerbal swimming over it), film_<name> (video frames).
  Results of 2026-12-01 (all 37 modelled species inspected with full graphics):
  - No moving animal is frozen any more, near or far (the far tier animates by flipbook; near models always animate).
  - Ground gap of the animals' lowest point, close up: most species within about 3 cm (median 0-3 cm); worst cases 5-12 cm in
    single frames, mostly grazing or crabs and insects with long legs.
  - Hunt at night: hungry predators stalk (131 of 150 s) and chase, and kill (a gloamer took a dag); reported by FaunaApi.Eaten.
  - Frame cost with nothing else running (full graphics, 270-400 animals): +0.1 to +1.2 ms per frame, FaunaWorld.Update
    0.7-1.0 ms (drawing and the since-removed foot IK 0.4-0.6, logic 0.16-0.22, ground 0.08-0.15). Not re-measured after the far-tier flipbooks.
- 44 species: the five stock ones, the birds and the rest generated from the model export (`work/kk/fauna-tools/make_species.py`; behaviour numbers
  scale with body size and are untuned). cragbuck was removed in 1.1 (its horns never sat right); capryni was dropped (2026-12-01, it never moved right) and cloudwool too (2026-12-01: its only clip barely moves the mesh, at most 7 cm; the source walk was an IK control rig lost in the export); all via `build-fauna-bundle.ps1 -Skip`.
  The wrecker model has no rig and no species.
- Ground: KSP's own height functions don't give the drawn terrain; `DrawnGround.cs` finds the PQS quad leaf being drawn (in the
  frame of the quads' parent, round `positionPlanet`, descending by square containment on the cube face; `PQS.GetRelativePosition`
  was 20 degrees off in game) and intersects its triangles. It agrees with PQS's full-detail height to a median of 0.1 m. A miss
  falls back to `TerrainAltitude` (within about 1-3 m of the drawn mesh far away).
- Leg detection is automatic but not perfect. Named feet in the config: gloamer, colossus, needletail, h08, ditch_dog,
  diranak, estrasson, hachtaha.
  Check a model with `inspect:<name>`.
- Parallax's tessellation displacement near the camera (about +-10-20 cm) is not included; feet can sink into or float over
  its bumps by that much.
- Forest and swamp tags have no Kerbin biome, so species living only there need a planet pack.
- Fish schools and the smallest fish make no call.
- A huge swarm (`flock`) does not hunt; a flying predator is a plain herd.
- Fliers keep their height above the ground, so over a cliff they rise or drop with it.
- Herds made at the spawn radius (2.5 km) grow in over 4 s instead of popping up (bird flocks and fish schools still appear at once).
- The far tier's flipbook has 8 frames per cycle (4 for heavy models), so far away the step is a little coarse.
