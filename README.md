# Kerbin Fauna

Herds of alien animals on the ground of Kerbin (and any planet a planet pack maps). They graze, wander, sleep at night or by
day, watch and flee from craft, tire when they sprint, and predators stalk and hunt them. A separate mod from Unkerbal
Things: its own DLL and `GameData/KerbinFauna/` folder, no reference to Unkerbal Things in either direction. With both
installed, Unkerbal Things' creatures can eat and scare the fauna.

Background, budgets and model sources: `work/kk/fauna-study.md` (outside this repo).

## Install layout

`package.ps1` builds and lays this out in `out/GameData/KerbinFauna/` (it never writes to a KSP install):

```
GameData/KerbinFauna/
  Plugins/KerbinFauna.dll
  settings.cfg
  Biomes/Kerbin.cfg          biome -> habitat tags for Kerbin
  Species/*.cfg              one file per creature
  fauna.bundle               optional models; without it every species is a coloured placeholder capsule
```

Offline tests (84 checks, no KSP needed): `cd tests; dotnet run -c Release`. They also load the shipped `.cfg` files and fail
on any warning.

## For creators

Everything is config. Nothing needs code, and every file can live in your own mod's folder.

### Add a creature

Put one `FAUNA_SPECIES` node anywhere in `GameData` (copy `Species/strider.cfg`):

```
FAUNA_SPECIES
{
    name = lurker                // unique; used in prey lists, saves and disabledSpecies
    title = Lurker
    diet = predator              // grazer | predator
    prey = strider               // predators: species names; empty = every grazer
    activity = night             // day | night | always (when it is up; the rest of the time it lies down)
    medium = land                // land | air | water
    flight = sometimes           // air only: sometimes (walks and feeds, flies to move or flee) | always (airborne while awake, roosts to sleep)
    size = 0.5, 0.6, 1.2         // width, height, length (m)
    mass = 40                    // kg; what a predator gets from it
    herdMin = 1
    herdMax = 3
    // motion (all optional; the defaults suit a deer-sized grazer)
    walkSpeed = 1.2
    trotSpeed = 4
    runSpeed = 12
    stalkSpeed = 0.8
    accel = 6                    // m/s² forward
    lateralAccel = 7             // m/s² in a turn
    pivotRate = 1.2              // rad/s, top turn rate standing still
    yawAccel = 3                 // rad/s², how fast the turn rate itself can change (no snap turns)
    vigilance = 0.3              // share of grazing time a lone animal looks up; shared out in a herd
    cohesion = 0.5               // 0..1, how much it flees with the others rather than its own way
    escapeUphill = 0             // 0..1, flight bends uphill (mountain animals)
    alertNoise = 60              // dB where a craft's noise makes it look up (engines, rotors, wheels; none in vacuum)
    fleeNoise = 80               // dB where it bolts
    // air (medium = air)
    flySpeed = 12                // cruise
    minFlySpeed = 6              // slower than this it can't stay up (it must run or flap up to speed to take off)
    climbRate = 3                // m/s up or down
    flyHeight = 40               // m above the ground
    flightInterval = 600         // s between flights to a new feeding spot (flight = sometimes)
    // water (medium = water; needs a FAUNA_BIOMES tag like ocean and water deeper than swimDepth + depthRange + 2)
    swimDepth = 6                // m below the surface
    depthRange = 4               // how much deeper a scared one dives
    endurance = 20               // s of full sprint
    recovery = 180               // s to recover from empty
    // senses and herd
    fleeRadius = 80
    alertRadius = 160
    calmAfter = 20
    spread = 20                  // m, herd radius
    range = 600                  // m its grazing area wanders
    rangeSpeed = 0.05            // m/s, how fast
    // predators
    huntRadius = 250
    chaseRadius = 25
    hungerTime = 7200
    eatTime = 900
    regrowTime = 129600          // s until an eaten animal's place in the herd is filled again
    colour = 0.3, 0.3, 0.3, 1    // placeholder colour while there is no model

    HABITAT                      // any number; the best match at a spot wins
    {
        tags = desert, badland   // matches every body whose FAUNA_BIOMES map gives a biome one of these tags
        density = 0.05           // herds per km²
        minAltitude = 0
        maxAltitude = 3000
        minLatitude = 0          // absolute latitude, degrees
        maxLatitude = 60
    }
    HABITAT
    {
        body = Mun               // explicit: this body only, these biomes (empty = all), no tag map needed
        biomes = Midlands, Canyons
        density = 0.2
    }
    MODEL
    {
        mu = MyMod/Models/lurker // a .mu like a part model (path without extension), or instead:
        // bundle = MyMod/lurker.bundle   (a Unity asset bundle, path under GameData)
        // asset = lurker                 (the prefab's name in it)
        scale = 1
        rotation = 0, 0, 0       // euler degrees, so the model faces +Z with its feet at the origin
        ANIMATION                // legacy Animation clip names; any missing one falls back to idle
        {
            idle = Idle
            walk = Walk
            run = Run
            graze = Eat
            rest = Lie
            alert = Look
            eat = Eat
            fly = Flap           // air: flapping flight
            glide = Glide        // air: descending
            takeoff = TakeOff
            land = Land
            swim = Swim          // water; playback scaled by walkSpeed below
            walkSpeed = 1.2      // ground speed at which the walk clip's feet don't slide (playback is scaled to match)
            runSpeed = 11
        }
    }
}
```

Every typo, unknown key, bad value, missing habitat or missing prey is written to `KSP.log` as `[KerbinFauna] ...`, with the
file it came from. The log also lists which species live on which body.

### Remove or change a creature

- Delete its file, or add it to `disabledSpecies` in `settings.cfg`.
- With ModuleManager: `!FAUNA_SPECIES[strider] {}` removes it, `@FAUNA_SPECIES[strider] { @runSpeed = 15 }` changes it.
- A second node with the same name replaces the first (with a log note).

### Add a planet (planet packs)

One `FAUNA_BIOMES` node per body maps its biomes to habitat tags; every species with those tags then lives there:

```
FAUNA_BIOMES
{
    body = Gael
    Grasslands = grassland
    Peaks = mountain, upland
}
```

Biome names ignore case and spaces. Tags used by the stock species: `grassland, upland, mountain, desert, badland, tundra,
shore, ice` (also free: `forest, swamp`, or any new word). A body without a map gets only species that name it in an
explicit `HABITAT { body = ... }`. `disabledBodies` in `settings.cfg` switches a body off.

### Models

- A `.mu` model is loaded by KSP's own database, like a part model. A bundle is loaded once per file and may hold many species.
- Near the camera (`nearRange`, at most `nearMax` at once) each animal is the full model with its animations; further away all
  animals of a species are drawn as instanced copies of the model's meshes in their rest pose.
- Every material should support GPU instancing; one that doesn't is drawn one by one (logged once).
- Colliders and rigidbodies in the model are removed: animals never collide with craft.
- Every asset shipped needs a credit in your `CREDITS.md`.

## How it behaves

| Behaviour | Rule |
|---|---|
| Movement | Velocity along the heading only. Speed changes at most `accel`. The turn rate is a physical quantity: it builds up and dies down at most `yawAccel` (no flipping from a left to a right turn), never exceeds `pivotRate`, and speed × turn rate stays within `lateralAccel`, so a fast animal must slow down or turn in a wide arc. It eases onto a new heading without swinging past it. |
| Grazing | Walks to spots within `spread` of its grazing area; the area wanders smoothly with universal time (at most `rangeSpeed`, within `range`), the same whether anyone watches. |
| Day and night | From the real sun angle at the herd: day animals gather close together and lie down at night, night animals by day. |
| Vigilance | Grazers feed head-down and look up now and then (`vigilance`); in a herd each looks up less but someone usually is ("many eyes"). A herd with every head down notices threats at 3/4 of the distance, a lying herd at 0.6. A threat within `alertRadius` makes the herd stop and face it, and they keep watching while it stays; within `fleeRadius` they bolt after a startle delay (longer lying down). |
| Alarm | Animals that didn't see the threat themselves bolt when the alarm reaches them from the first to see it (25 m/s through the herd). |
| Flight | `cohesion` lines the herd up into one running body; `escapeUphill` bends the flight up the slope (mountain animals), unless uphill leads back to the threat. Edges (sea, wrong biome) are run along, not into. |
| Stamina | Running above trot speed drains `endurance`; then they slow to a trot. |
| Craft | Seen: a moving craft (faster than `vesselFleeSpeed`, or flying) is a threat; a still craft or a slow kerbal is not. Heard (`hearing`): running engines (rocket, jet, propeller by thrust), spinning rotors and rolling wheels make noise that fades with distance (spreading and air absorption) and doesn't carry in vacuum; above `alertNoise` where the nearest animal is they look up, above `fleeNoise` they bolt. Fish hear only a splashed craft, under water. Offline: a 100 kN jet alerts striders at 2 km and scares them off at 500 m; a 200 kN rocket scares them out to 2.2 km; a rover at 10 m/s is heard only right next to them. |
| Fliers | `flight = sometimes`: the flock walks and feeds, flies off together every `flightInterval` or when scared, and lands again on a new spot. `flight = always`: airborne while awake, roaming its range at `flyHeight`, down to a roost to sleep. In the air: never slower than `minFlySpeed` (it banks round instead of stopping), climbs at most `climbRate`, takes off with a run up to flying speed, lands down a 1:3 glide slope and flares (or puts down straight ahead if it is too close to turn onto its spot). Drawn pitched with its climb and banked into its turns. A land predator never takes a bird in the air. |
| Swimmers | `medium = water`: a school cruises at `swimDepth` (each fish in its own layer), never at the surface or on the sea floor; scared, it bolts and dives `depthRange` deeper. Only water deep enough is habitat; shallows are run along like a shore. |
| Hunting | A hungry predator walks in, creeps the last stretch and is seen late (how late varies); it charges once spotted or within `chaseRadius`, aiming where the prey is going rather than where it is. Prey bolt; the chase ends in a kill or when the predator is spent. Offline: 20 of 60 hunts succeed. After a kill the group eats, rests, and is not hungry for `hungerTime`. |
| Spawning | Seeded 1 km cells round the craft: the same herd in the same cell every visit, if the biome, altitude and latitude fit its habitat. Never in the sea. |
| Consistency | Eaten animals are saved per herd and come back after `regrowTime`. Time warp moves each herd to where its grazing area has wandered, unseen. |

## Files

| File | What |
|---|---|
| `Logic/Catalogue.cs` | Pure C#. Reads species and biome maps, validates them, answers "who lives here, how densely". |
| `Logic/Herd.cs` | Pure C#. One herd's brains and bodies (states Graze, Walk, Rest, Alert, Flee, Stalk, Chase, Eat). |
| `Logic/Ecosystem.cs` | Pure C#. All herds near the craft in one frame: predators find, chase and catch prey; prey watch predators. |
| `FaunaWorld.cs` | Game side: cells, biomes, ground, sun, threats from craft, near/far drawing, animation, `FaunaScenario` (saved deaths). |
| `FaunaApi.cs` | The public cross-mod API. |
| `Logic/Noise.cs` | Pure C#. Noise of engines, rotors and wheels; level at a distance; how far it carries. |
| `tests/` | Offline checks of `Logic/` and the shipped configs. `tests/bench` times the logic. |

## Performance (logic only, measured offline)

`tests/bench`: three simulated minutes at 50 fps per scene, a rover and a low jet passing (seen and heard), medians of 5 runs,
one core of a laptop that was also running a game at the time. Built for net40 like the mod and run on .NET Framework 4.8.

| Scene | Animals | Mean per frame | 99th percentile | Per animal |
|---|---:|---:|---:|---:|
| Typical (all six species, near the 400 cap) | 379 | 0.15 ms | 0.64 ms | 0.40 µs |
| Stress (2.5× the cap) | 970 | 0.47 ms | 1.56 ms | 0.48 µs |
| One school of 200 fish (spacing is n²) | 200 | 0.22 ms | 0.81 ms | 1.1 µs |

The twice-a-second craft sight and noise step costs about 0.05 ms in the typical scene. On .NET 8 the typical scene is 0.10 ms.
KSP runs Unity's Mono, usually somewhat slower than .NET Framework; expect roughly 0.2-0.3 ms for the logic in game
(estimate, not measured). Not measured at all: terrain queries (`groundSamplesPerFrame`), drawing, near-model animation.
Keep schools and flocks under about 100.

## Cross-mod API (`KerbinFauna.FaunaApi`, `Version = 1`)

Bind by reflection so neither mod needs the other; signatures use only KSP/Unity/System types and never change (new
methods bump `Version`).

| Member | What |
|---|---|
| `double EatWithin(CelestialBody body, Vector3d worldPos, double radius, string predator)` | Removes every animal within `radius`; returns the eaten mass (kg). The rest of each herd bolts. Saved like any death. |
| `void Threaten(CelestialBody body, Vector3d worldPos, double radius, double seconds)` | Herds that feel it flee for `seconds`. |
| `bool FindNearest(CelestialBody body, Vector3d worldPos, double radius, out Vector3d at, out double massKg)` | Nearest living animal, for a predator that hunts. |
| `event Action<string, string, Vector3d> Eaten` | species, predator, where; also raised for kills by fauna predators. |

Unkerbal Things binds it in `FaunaBridge.cs`; the Moho worm's eruption eats animals within 14 m and scares herds within
400 m (`faunaPrey` in its `settings.cfg`).

## State and shortcuts

- **Never run in KSP.** The game side compiles; the logic and configs are tested offline. Cost against the 1 ms main-thread
  budget, the instanced drawing, the near-model animation and the save node are unchecked.
- No models are exported yet: all six stock species are placeholder capsules. The configs expect prefabs named `strider`, `cragbuck`, `gloamer`, `dunewing`, `gyrewing`, `lumenfin` in `GameData/KerbinFauna/fauna.bundle` (or change `MODEL` to the exported names), with the clip names in each `ANIMATION` node.
- No flying predators (a predator with `medium = air` hunts like a land predator) and no sounds of their own.
- Fliers keep their height above the ground, so over a cliff they rise or drop with it.
- Herds appear at 2.5 km in plain sight of a fast, low craft (small, but a pop).
- The far tier shows the model's rest pose, not its animation.
