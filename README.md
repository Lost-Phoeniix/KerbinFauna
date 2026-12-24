# Kerbin Fauna

Herds of alien animals on the ground of Kerbin (and any planet a planet pack maps). They graze, wander, sleep at night or by
day, watch and flee from craft, tire when they sprint, and predators stalk and hunt them. A separate mod from Unkerbal
Things: its own DLL and `GameData/KerbinFauna/` folder, no reference to Unkerbal Things in either direction. With both
installed, Unkerbal Things' creatures can eat and scare the fauna.

Model sources and licences: `CREDITS.md`.

## Install

1. You need KSP 1.12 (made and tested on 1.12.5), or KSP Retooled. Fish schools and bird flocks need DirectX 11 in KSP 1.12, which
   is its default on Windows; on Linux, Mac or with `-force-glcore` they are drawn as ordinary herds. In KSP Retooled they also run
   on DirectX 12, Vulkan and OpenGL (tested on Windows); on a Mac (Metal) they are drawn as herds for now.
2. Unzip the release and copy its `GameData/KerbinFauna` folder into your KSP `GameData` folder. When updating, delete the old
   `GameData/KerbinFauna` first. Creatures you made are safe: they are in folders of their own (`GameData/MyAnimals`).
3. Optional: Module Manager gives Kerbals on EVA the digital camera.

To remove the mod, delete `GameData/KerbinFauna`. Craft that carry its wildlife cameras need them taken off first.
Free to use and share, not for sale: some models are non-commercial (`CREDITS.md`).

## Build from source

`package.ps1 -Zip` builds the DLL against your KSP install (set `KSP_ROOT` if it isn't in Steam's default folder) and makes
`out/KerbinFauna-<version>.zip`. The models (`fauna.bundle`, 61 MB) are not in git: put the one from a release zip next to
`package.ps1`. Paths below starting with `work/kk/` are the development folder's model and test tools, which are not in this repository.

## Install layout

`package.ps1` builds and lays this out in `out/GameData/KerbinFauna/` (it never writes to a KSP install):

```
GameData/KerbinFauna/
  Plugins/KerbinFauna.dll
  settings.cfg
  Biomes/Kerbin.cfg          biome -> habitat tags for Kerbin
  Species/*.cfg              one file per creature
  fauna.bundle               optional models; without it every species is a coloured placeholder capsule
  KerbinFauna.version        KSP-AVC version file
  FieldScience/              optional: the wildlife cameras and their science (delete it and the animals work as before);
                             the Kerbal's digital camera needs Module Manager (kfKerbalCamera.cfg patches the EVA Kerbals)
```

## For creators

Everything is config, and every file can live in your own mod's folder. Code is only needed for an animal's own way of moving and
attacking (see "Own behaviour (code)").

### The creature editor

The easy way in: the paw button in KSP's own bar at the edge of the main menu. No Unity, no config files. Five numbered steps lead from
a model to an animal in your game. A step turns green when it needs nothing more and orange when something is missing; "Take me there"
goes to it. The wide button at the bottom is always the next thing to do. A grey `?` behind a name means: point at it for an
explanation. A click on any number lets you type it, the mark on a slider is where it started, and "Reset" goes back there. Unsaved
work is asked about before it goes, and a copy of it is kept. The window is drawn with KSP's own pictures, so a theme for HUDReplacer,
such as ZTheme, recolours it as well.

**Start page.** "Open a model file" takes a `.glb` (glTF Binary), as Sketchfab and Blender export it. It should be animated. Not read:
files whose meshes are compressed (Draco, meshopt) and shape keys; the editor says so. See-through parts (fins, feathers, fur) are cut
out: what is less than half solid is a hole, the rest is solid. There is no half-clear glass. No model at hand? Practise with a land
animal, a bird swarm or a fish swarm. A swarm shows where it lives: fish in the sea as the game draws it there, birds over flat ground
or (with Parallax installed: "Trees" under the preview) a wood of Parallax's oaks to roost in.

1. **Model:** its name, its length next to a Kerbal, its weight. "It faces the wrong way, floats or sinks" turns it and sets its feet:
   they are found by themselves; if not, "Choose the feet" lights them up green, a click on the model adds a foot or takes one away, and
   every animation on the ground is set down on them. "Colour" and "Hide parts of the model" do what they say; a slab or sphere the
   model was shown on is hidden by itself. A model of more than 8,000 triangles is simplified to that. "Replace the model" swaps the
   file and keeps every setting.
2. **Animations:** which one is standing, walking, running and so on. They are guessed from the names; press an action to check it. One
   long animation that holds several can be cut into pieces.
3. **Behaviour:** where it lives (on land, in the air, in water), what it eats, when it is awake, how big its herds are and when it runs
   from you. "Copy the behaviour of another animal" is a good start.
   A grazer can be given plants to feed on, a very small animal a plant to live at. A model without animations is taken for a plant: it
   needs none, and here you choose which herds eat it. "More settings" has speeds, character, looks, science and special
   ways (sea floor, land and water, great gatherings, small groups round a herd, one of a kind, pushing craft), and in there "Every other setting" lists the rest of what a `FAUNA_SPECIES` takes.
   "Huge swarm" turns an animal of the air or the water into a GPU swarm of up to 65,000 birds or 20,000 fish. A bird needs a flying
   animation, the others are optional (without a standing or walking one it never lands); a fish's tail beat is made by the game, not by
   its animation. Swarms need DirectX 11 (in KSP Retooled also DirectX 12, Vulkan or OpenGL), like the mod's own.
4. **Home:** landscapes (on any world whose maker noted them, see `FAUNA_BIOMES`), and any planet or moon by name, with its air, ocean,
   gravity and biomes as the game has them. A flier on a world without air is allowed, with a warning. A world without ground (Jool)
   is for fliers, in its air. Every world has its own numbers: how common, and under "Limits" height, slope, distance to the sea and
   latitude. The map shows where it can live (slope and coast don't show); a click on it sets a spot, where one herd always is. The land
   round the space centre (1.5 km) and the launch sites (800 m) is kept clear unless you allow it. A flier can live high up in the air,
   in a layer set by height or by air pressure: the same air on every world, at its own height there.
   Planet makers can say here, or on the start page, what the landscapes of a world are, and save that as a `FAUNA_BIOMES` file for
   their pack. "Suggest" fills a biome from its name (Grasslands, Peaks, Shores...) or, when the name says nothing, from its land; a
   word of your own can be added, which animals can then live in.
5. **Save:** checks it in a few sentences and saves `GameData/<folder>/<animal>/` with the model and its `.cfg`. It is in the next
   flight. "Change one of my animals" on the start page opens and deletes them.

**The preview** shows it on moving ground, at the speed it will have in game. A disc under each foot is green while the foot stays put
and red while it slides; less than 30 % is normal even for good animations. "Slope" tilts the ground up to 35 degrees up or down.
"Watch the herd" lets a group of them live by their settings; "Scare them" makes them run.

**Optional: Performance.** Low, Medium or High, and "Test the speed": the editor says whether your computer manages a whole herd or swarm
of them, and how many would fit if not. Under "Exact numbers" the triangle slider simplifies the model itself (your file stays as it is).
Say how many milliseconds of a frame the animals may take, test, and the editor suggests how many triangles fit. "Make the simpler
versions" builds three coarser ones for further away (50, 20 and 5 % of the triangles, fewer animation frames). Show them side by side,
or zoom out and watch them change as in flight.

**Optional: Config text.** The animal's `.cfg` as text, for every key the pages don't set. What you type is checked before it is kept (it
must read, pass the game's own checks and keep the model file); refused, nothing changes.

**"Why don't I see it?"** In flight, the paw button in the toolbar says where the nearest animals of a kind are, or why there are none,
and shows the way. With "Debug: put animals here" ticked on the settings page it can put some in front of you to look at (no science from those), give your own creature a home where you stand,
and read your creatures' files again after you changed them.

**A variant of ours:** "Recolour or resize a Kerbin Fauna animal" on the start page opens one of the mod's animals as a new one of your own:
change its name, colour, size, home and behaviour, and save it. Only its `.cfg` is saved; the model stays the mod's own.

**Install a pack:** "Install an animal pack" lists the packs in `AnimalPacks/` and among the newest zips in your Downloads (or type a path), shows what
one would add, and unpacks it into GameData. Only a pack's own folder and a pack's kinds of file are installed; a zip with anything
else (a path out of GameData, another mod's folder, a program) is refused. A pack with code (a `.dll`) is installed only once you tick
that you trust its maker, and needs a restart; the rest live in the next flight. A pack already there is replaced only when you say
so, and "Remove" takes one out again. Both keep the old files in `KerbinFauna/PluginData/Deleted`.

**Animal pack:** tick any of your creatures and press "Build the pack" ("Share my animals"). `AnimalPacks/` in the KSP folder then holds a zip that
installs like any mod (with `CREDITS.md` and a `.version` file) and a `.netkan` file for CKAN. Upload the zip to SpaceDock and
tick CKAN there. The licence and the maker of a model are read from Sketchfab's files. Missing ones are pointed out but never stop
you; whether you may share a model is up to its licence.

### Add a creature

Put one `FAUNA_SPECIES` node anywhere in `GameData` (copy `Species/strider.cfg`):

```
FAUNA_SPECIES
{
    name = lurker                // unique; used in prey lists, saves and disabledSpecies
    title = Lurker
    diet = predator              // grazer | predator
    prey = strider               // predators: species names; empty = every grazer. On land it hunts only those it outruns by 1.1x, in the air only what is no heavier than itself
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
    spread = 20                  // m, herd radius; a land herd of 13 or more lives in families inside it
    range = 600                  // m its grazing area wanders
    rangeSpeed = 0.05            // m/s, how fast
    // predators
    huntRadius = 250
    chaseRadius = 25
    hungerTime = 7200
    eatTime = 900
    regrowTime = 129600          // s until an eaten animal's place in the herd is filled again
    groups = 0                   // optional: small groups (2 to 8 animals) 200 to 700 m round each herd
    provinces = false            // true: missing from about two fifths of its biomes (a hunter from a quarter) and denser in the rest; edges some 8 km wide
    gathering = 1500, 2500, 40   // optional, land animals: a few places with thousands of them, as many herds side by side: least and most animals, about one place in every 40 x 40 km
    duels = false                // true, grazers on land: two of a herd measure each other now and then, the bigger one mostly wins
    lookout = false              // true, grazers on land, herds from 5: one stands guard on high ground near the herd, the others look up half as often
    young = 0                    // 0 to 0.4, grazers on land: share of young ones, 0.55 to 0.75 of the size with a bigger head, each with its mother
    scavenger = false            // true: a flier that comes down to bodies and eats at them, once the hunters have gone
    // eats = foldcap            // optional, grazers in herds of 20 or more: plants (their species names) that grow on its feeding grounds and are eaten down there
    // livesAt = hollowhorn      // optional, for very small land animals: a plant (its species name). A colony lives at each stand; it needs no HABITAT
    // trails = 3                // with livesAt: it walks this many trails, `range` m long, from there and back
    waterDepth = 0               // over 0: an animal of land and water. It rests on the beach, feeds in the sea down to this depth (m) and flees into it
    swimSpeed = 1.5              // with waterDepth: m/s in the water
    draft = 1.2                  // with waterDepth: how deep it floats (m from the surface to its feet; left out: 0.8 of its height)
    sinks = false                // with waterDepth: true: it never floats, it walks on the bottom
    colourVariation = 1          // how much its animals differ in shade: 0 all alike, 1 the usual (7 % brighter or darker, 4 % warmer or cooler), up to 4
    rareChance = 0.1             // optional: share of its herds with one in the rare colouring; left out: the game setting's
    pushesCraft = false          // true: a land animal shoves a craft it walks into, a charging one can break a part (none of ours do)
    ramsBoats = false            // true: a swimmer may ram a boat in its flee radius (none of ours do)
    seaFloor = false             // true: a walker (medium = land) on the sea bed, at least 2 m under water; hears under water, hunted only by sea-bed hunters
    unique = false               // true: one of a kind, a single animal at its spot (one spot per world, other homes ignored), never hunted; its photo is the moment "the only one" (onlyOneScience); KerbNet shows its spot as a "?" by the part's anomaly chance, like KSP's easter eggs
    science = 12                 // optional: photo science of both halves (camera, in person); left out: from rarity and size, 1-15 a half
    colour = 0.3, 0.3, 0.3, 1    // placeholder colour while there is no model

    SOUND                        // optional, each of them too: file under GameData without its ending (.ogg or .wav), dB at 1 m, lowest and highest pitch
    {
        call = MyAnimals/Lurker/call, 85, 0.9, 1.1   // now and then while calm, three times as often at dawn and dusk
        alarm = MyAnimals/Lurker/alarm               // when the herd starts to flee; without numbers: 95 dB (call 85, footstep 65, wings 65, splash 70)
        footstep = MyAnimals/Lurker/step             // each step of the near ones: a single step
        wings = MyAnimals/Lurker/beat                // fliers: each wingbeat of the near ones
        splash = MyAnimals/Lurker/splash             // swimmers within about half a metre of the surface (swimDepth)
    }

    // 435 ready-made sounds come with the mod, in GameData/KerbinFauna/Sounds/PluginData: birds, big animals, hunters, small animals, frogs,
    // insects, creatures, alarm calls, water animals, steps, wings, splashes, slime. All CC0 or public domain: use, change and pass them on
    // (sources in CREDITS.txt there). Use one as `call = KerbinFauna/Sounds/PluginData/Birds/crane-1, 85, 0.5, 0.6`, or copy it into your
    // pack. A low pitch makes a known animal strange: the Mossback is a bison at 0.6. KSP doesn't load them at its start; each is read when
    // an animal that uses it appears.

    HABITAT                      // any number; the best match at a spot wins
    {
        tags = desert, badland   // matches every body whose FAUNA_BIOMES map gives a biome one of these tags
        density = 0.05           // herds per km²
        minAltitude = 0
        maxAltitude = 3000
        minLatitude = 0          // absolute latitude, degrees
        maxLatitude = 60
        minSlope = 0             // degrees, over 30 m
        maxSlope = 30
        launchSites = true       // also at the space centre and launch sites, which are kept clear otherwise
        maxCoast = 2000          // only this near the sea (m; leave it out for anywhere)
    }
    HABITAT                      // one herd, always there, whatever the place is like
    {
        body = Kerbin
        spot = -0.09, -75.5, 500 // latitude, longitude, how far round it they roam (m)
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
        scale = 1                // leave it out and the model is sized to `size` (within 5x it is left as made: that is for unit mix-ups, cm or inches)
        rotation = 0, 0, 0       // euler degrees, so the model faces +Z with its feet at the origin (KSP.log says the line to use if it walks sideways)
        ANIMATION                // legacy Animation clip names, any name; looping roles loop; any missing one falls back to idle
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
            runPlay = 2          // optional: the run clip plays up to this much faster than made (default 1), for a hunter too slow to catch anything
            die = Die            // optional: played once when a hunter kills it, then held; without it the body tips onto its side
        }
    }
}
```

A flier (`medium = air`) can live in a layer of air instead: `minHeight = 2000` and `maxHeight = 3000` (metres above sea level) in a
`HABITAT` put its flocks up there, over that habitat's places, while they are awake; asleep they come down to rest on the ground
below. That works on any world, Jool and the other worlds without ground too (`body = Jool`, no biomes), where they never come down. Where the land reaches above `maxHeight`, none live; over the space
centre they do. The editor's Home tab sets it with "In a layer of air" and draws the heights: the air, the highest ground, the layer.
Or by how thick the air is: `minPressure = 20` and `maxPressure = 50` (kPa) is where the air is that thick on each world (on Kerbin
about 4.5 to 9.5 km), the same creature at its own height on Eve, Laythe and Jool, and none on Duna, whose air is never that thick.

Every animal of a herd, school or flock is a little bigger or smaller than its kind (up to a tenth), and moves its legs, wings or tail
to match.

Every animal gets a slightly different shade (`colourVariation`, or "Colour variation" in the editor; fish schools and bird flocks
too), and now and then a herd has one in its species' rare colouring (pale, dark, warm or cool, the same for all of a kind; not in
swarms). How often: the game setting, or the creature's own `rareChance`. The rare colouring needs nothing in the `.cfg`: it works on every creature drawn with the mod's
`KerbinFauna/Creature` shader (all `.glb` models and the mod's own); `rareScience` in `FAUNA_SETTINGS` sets its photo's science.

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
- `glb = MyMod/Beast/Beast.glb` (a path in `GameData`) is read by the mod itself (`GlbModel.cs`), with the materials' colours, textures
  and glow. With it, or any other model: `offset = x, y, z` (m, moves the model under its place), `triangles = 600` (a `.glb` drawn with at most that many), `lods = 0.5, 0.2, 0.05` (levels of
  detail with these shares of the triangles, shown below 25, 8 and 2.5 % of the picture's height). For a `.glb` only: `tint = r, g, b`,
  `hide = part, part`, and `CLIP { name = walk  from = Take 001  start = 1.2  end = 2.4 }` (a piece of a clip, in seconds).
  `ANIMATION { measure = false }` takes `walkSpeed` and `runSpeed` from the config instead of measuring them.
- Near the camera (`nearRange`, at most `nearMax` at once) each animal is the full model with its animations. Further away all
  animals of a species are drawn instanced: standing ones in the idle pose, moving ones as a flipbook of their walk, run, stalk
  or swim clip baked at load (8 frames per cycle, 4 for heavy models; none past 400k vertices a species), each at its own step
  phase and speed. So no animal glides along frozen.
- The bundle prefab needs a legacy `Animation` with the clips the `ANIMATION` node names. A clip the model lacks falls back to
  `idle`, else to `walk` held still while standing (for models that only have a walk): held at the moment of the walk cycle
  where its worst foot is nearest the ground (measured at load from the hoof or toe tips), not mid-stride. `stalk` is played
  while stalking. An animal turning on the spot steps round with its walk clip, at the pace its feet swing round.
- **The legs decide the speeds.** At load each gait clip's ground speed is measured from the model itself: the vertices
  touching the ground move backwards at it, or, if the clip carries root motion (the body walks forward and snaps back at the
  loop), its travel per cycle is the speed and the travel is stripped in game. The species then walks at its walk clip's speed
  and trots and runs within 0.8-1.25x of its run clip's, so the feet never have to slide. A species without a run clip can't
  sprint, unless `runPlay` is set: it then runs on its walk clip, played that much faster (a run clip too). `walkSpeed`/`runSpeed`
  in `ANIMATION` are only used for clips that can't be measured (`runSpeed` also where the run comes out slower than the walk).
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
  herds. **KSP Retooled** (Unity 6) gets its own builds of the bundle, `fauna-unity6-<windows|linux|macosx>.bundle`, which the
  mod picks next to any `MODEL { bundle }` (`FaunaWorld.ForThisUnity`): Windows for DirectX 11 and 12, Vulkan and OpenGL Core,
  Linux for Vulkan and OpenGL Core, Mac for Metal. Built by `work/kk/fauna-tools/build-fauna-bundle6.ps1` (Unity 6000.7.0b11,
  `work/kk/unity6/Assets/Editor/KF6Pack.cs`), which drops the swarm shaders' `only_renderers d3d11`. Flocks and schools run there
  on all but Metal (`FaunaWorld.SwarmsRun`; no Mac to test on).
- **Fish schools:** `MODEL { school = 20000 }` on a swimmer draws each of its herds as a GPU school of that many fish
  (`FishSchool.cs`, `Shaders/FishSchool.compute`/`.shader`, shipped in `fauna.bundle`), the species' length per fish. The
  herd stays in the ecology (hunting, scaring); craft and Kerbals in the water scare the school. Per frame a GPU pass culls the
  fish out of view, past the underwater fog or under a pixel; near fish are 26 triangles, far ones 4. Offline (35 cm fish,
  1080p, no shadows): 20000 fish about 0.2 ms simulation and 0.3-1 ms drawing a frame. Without compute shaders: a plain herd.
- **Swarms of any model:** a species with `school` or `flock` but no `schoolPixels` or `flockPixels` gets its swarm meshes, levels and
  clip texture made from its own model at load (`SwarmModel.cs`); several materials are put on one texture.
- **Bird flocks:** `MODEL { flock = 150 }` on a flier draws each of its herds as a GPU flock of that many birds (`BirdFlock.cs`,
  `Shaders/BirdFlock.compute`/`.shader`, in `fauna.bundle`). The flock roams round its home, lands on a patch of dry, even ground,
  feeds there (pecks, looks round, walks a few steps), and takes off again on a timer or at once when a craft, a Kerbal or a
  predator comes near; the alarm runs through the birds on the ground as a wave. In the air each bird keeps its spacing, flies with
  its neighbours, holds its height band over the ground, never turns tighter than a 60 degree bank allows, flaps to climb and glides
  between bouts; it lands down a 1:3 slope to its own spot and flares. Near birds are the species' model, animated from a vertex
  animation texture (`<asset>_flock` and `<asset>_flock_vat`, baked by `work/kk/fauna-tools/bird_to_json.py` from the clips
  fly, glide, idle, eat, walk); far ones are 4 triangles with beating wing tips. The ground is the drawn terrain, sampled on two
  grids (home area and landing patch). 150 birds: 0.14 ms a step offline. Without compute shaders: a plain herd.
- **Migrations:** a flier whose `MODEL` has `migrationFlock = birds, flocks` (`4000, 3`) crosses the sky in swarms on its way to the
  equator, in the part of the year given by `migrationSeason = from, to` (0 to 1, `0, 0.1` is spring); `migrationHeight` (50 m over the
  ground or the treetops), `migrationEvery` (300 s between swarms) and `migrationSpacing` (m between birds, four wingspans if left
  out) are optional. Any bird can, one from the editor too ("Migrates" under "Huge swarm").
- Under water the fog limits what is drawn: past `1 / oceanAlbedoDistanceScalar` (stock 100 m) nothing is drawn, and up to
  there the creatures fade into the fog colour.
- Every material should support GPU instancing; one that doesn't is drawn one by one (logged once).
- Colliders and rigidbodies in the model are removed: animals never collide with craft.
- Every asset shipped needs a credit in your `CREDITS.md`.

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

### Own behaviour (code)

For an animal that moves or attacks in a way of its own (a sea serpent that coils round a boat and strikes), a pack can bring a small
DLL. Its class derives from `KerbinFauna.FaunaBehaviour`, and the species names it: `behaviour = MyPack.SeaSerpent` in its
`FAUNA_SPECIES`. Each herd of it gets one:

| Member | When |
|---|---|
| `bool OwnsMotion` | True: the mod's own step leaves the herd to you (also `herd.OwnsMotion`, switched as you need). |
| `Start(FaunaHerd herd)` | The herd was just made near the craft. |
| `Step(FaunaHerd herd, double dt)` | Every frame, after the mod's own step (or instead of it). |
| `Touch(FaunaHerd herd, int i, Part part, Vector3d meet)` | Animal `i` touches a craft part; `meet` is its velocity against the part's. |
| `End(FaunaHerd herd)` | The herd goes. |

`FaunaHerd` gives the species and its stats, `Herd.A` (each animal's `X`, `Y`: m east and north of the herd's centre; `Z`: m above
the ground, for swimmers the altitude; `Heading`: radians from east, anticlockwise; `Speed`, `State`, `Alive`), `World(i)` and
`Local(world, out x, out y)`, `Ground(i)`, `Velocity(i)`, `Size(i)`, the nearest craft `Craft(i, range)`, and what it can do:
`Hit(i, part, meet, at)` (the part takes the animal's momentum, and breaks when the hit carries more energy than the part survives
hitting the ground at its crash tolerance), `Kill(i)`. An error in a behaviour switches it off for that species and is logged once.

The worked example ships in `KerbinFauna/Examples/Behaviour`: our clapclap circles under a boat that comes near, and after ten
seconds one of the pack rams it, then they back off. Build it with `dotnet build -c Release` (`KSP_ROOT` set to your KSP folder) and
put `KerbinFaunaExample.dll` and `ClapclapCircle.cfg` (rename it from `.cfg.txt`; it needs ModuleManager) into
`GameData/KerbinFaunaExample`. Your own species need no patch: they say `behaviour = ...` themselves.

## How it behaves

| Behaviour | Rule |
|---|---|
| Movement | Velocity along the heading only. Speed changes at most `accel`. The turn rate is a physical quantity: it builds up and dies down at most `yawAccel` (no flipping from a left to a right turn), never exceeds `pivotRate`, and speed × turn rate stays within `lateralAccel`, so a fast animal must slow down or turn in a wide arc. It eases onto a new heading without swinging past it. |
| Grazing | Walks to spots within `spread` of its grazing area; the area wanders smoothly with universal time (at most `rangeSpeed`, within `range`), the same whether anyone watches. |
| Feeding grounds | A herd of 20 or more grazers has ten patches in its range and feeds on them in a round, half a day to four days each, until the grass is down to 0.3; it grows back in weeks. All of it follows from the time. With Parallax Continued its grass is bitten off there: the tops of the plants are gone, a blade here and there is left (a switch in the difficulty settings; Parallax's files stay untouched). |
| Gatherings | `gathering`: a few places where thousands stand together, many herds side by side, seen from 8 km off. They come on top of `maxAnimals`. |
| Plants | `diet = plant`: stands of `herdMin` to `herdMax` within `spread`, in the species' own `HABITAT`. They need no animation, stand still and can be photographed. Where a herd of 20 or more `eats` them they also grow on its patches, are eaten down one after the other while it is there, bitten off lower and lower with the pale flesh showing, and grow back when it has moved on. |
| Colonies | `livesAt` a plant: they walk trails from its foot and back, stay in at night, and run home when something comes near. |
| Weak ones | One in twelve in a grazing herd of 10 or more runs at half its speed. Hunters too slow for the herd take those. |
| Duels | `duels`: two of a herd stand head to head, walk side by side the longer the more alike they are in size, stand again, and one trots off. In a herd of 50 about one every five minutes, three times as many at dawn and dusk. Anything that scares them ends it. |
| Young | `young`: they feed and lie beside their mothers, run at their side, and at dawn and dusk two of them chase each other round a mother. Hunters do not take them. One that has lost its mother goes to the nearest adult. |
| Guards | `lookout`: one goes to the highest ground near the herd and looks round for 3 to 6 minutes, then another. |
| Mobbing | Birds that move as a herd (not GPU flocks): three to eight fly up behind a hunter of the air below 80 m, one after the other dives at its back, and it leaves and does not hunt for ten minutes. |
| Bodies | About one bigger herd in ten has a recent dead one. Fliers with `scavenger = true` find a body within 2.5 km and eat at it when no land hunter is near. |
| Land and water | `waterDepth`: by turns on the beach and in the sea, wading until the water carries it. A land hunter does not get one that floats. |
| Craft and animals | A rover or a landing craft pushes the land animals it touches aside; over 10 m/s it kills them. The bodies are eaten like any other. A parked craft is walked round. |
| From the air | Land animals are there up to `spawnHeight` over the ground and out to `highRadius` when flying high, the largest kinds from 10 km. Far ones are drawn up to 2.5 times life size, as the eye sees finer than a screen shows. One too small on screen for its model is a soft dot with its shadow. |
| Glow algae | `bloom` in a `MODEL` (m, the radius of the bloom; no model file needed): at night the water flashes blue where a craft, a Kerbal or a swimmer stirs it. |
| Day and night | From the real sun angle at the herd: day animals gather close together and lie down at night, night animals by day. |
| Vigilance | Grazers feed head-down and look up now and then (`vigilance`); in a herd each looks up less but someone usually is ("many eyes"). A herd with every head down notices threats at 3/4 of the distance, a lying herd at 0.6. A threat within `alertRadius` makes the herd stop and face it, the nearest first and the rest one after the other, and they keep watching while it stays; within `fleeRadius` they bolt after a startle delay (longer lying down). |
| Alarm | Animals that didn't see the threat themselves bolt when the alarm reaches them from the first to see it (25 m/s through the herd). |
| Flight | `cohesion` lines the herd up into one running body; `escapeUphill` bends the flight up the slope (mountain animals), unless uphill leads back to the threat. Edges (sea, wrong biome) are run along, not into. |
| Stamina | Running above trot speed drains `endurance`; then they slow to a trot. |
| Craft | Seen: a moving craft (faster than `vesselFleeSpeed`, or flying) is a threat; a still craft is not. How high it flies counts. A kerbal on foot: walking (over 0.3 m/s) they look up from 0.25 of `alertRadius` and flee from 0.12 of `fleeRadius`, running (over 1.5 m/s) from twice that; standing still it is no threat, with its jetpack out it counts as a craft. Heard (`hearing`): running engines (rocket, jet, propeller by thrust), spinning rotors and rolling wheels make noise that fades with distance (spreading and air absorption) and doesn't carry in vacuum; above `alertNoise` where the nearest animal is they look up, above `fleeNoise` they bolt. Fish hear only a splashed craft, under water. Offline: a 100 kN jet alerts striders at 2 km and scares them off at 500 m; a 200 kN rocket scares them out to 2.2 km; a rover at 10 m/s is heard only right next to them. Used to a base: a craft that stays down, still and quiet scares them from less and less far (sight, noise, flocks, schools), down to a quarter of the distance after 10 Kerbin days, also while it is unloaded; when it is calm again after a scare, half of that is gone; settled more than 500 m away it is new to them. Saved per craft. |
| Fliers | `flight = sometimes`: the flock walks and feeds, flies off together every `flightInterval` or when scared, and lands again on a new spot. `flight = always`: airborne while awake, roaming its range at `flyHeight`, down to a roost to sleep. In the air: never slower than `minFlySpeed` (it banks round instead of stopping), climbs at most `climbRate`, takes off with a run up to flying speed, lands down a 1:3 glide slope and flares (or puts down straight ahead if it is too close to turn onto its spot). Drawn pitched with its climb and banked into its turns. A land predator never takes a bird in the air. |
| Swimmers | `medium = water`: a school cruises at `swimDepth` (each fish in its own layer), never at the surface or on the sea floor; scared, it bolts and dives `depthRange` deeper. Only water deep enough is habitat; shallows are run along like a shore. A GPU school (`school = N`): each fish keeps about a body length from its neighbours and aligns with them, keeps sight of the whole school (a split school closes up again), flees threats at burst speed, keeps its depth band and turns and accelerates within physical limits. |
| Hunting | A hungry predator walks in, creeps the last stretch and is seen late (how late varies); it charges within `chaseRadius` (twice that once spotted), but only from where it can still close the gap before it tires, aiming where the prey is going rather than where it is. Prey bolt; the chase ends in a kill or when the predator is spent: it then slows over a few seconds, walks on and lies down. A land predator only hunts prey it outruns by at least 1.1x (top speeds as measured from the models). Offline, at that smallest edge 27 of 60 hunts succeed. A flying predator soars unnoticed, stoops at up to 2.2 times its flapping speed on what is ahead below it (birds in the air or on the ground, small land animals, a bird of a huge flock), pulls out where it can, and tries again after a miss; with its catch it comes round, lands and eats (offline: a dunewing in 28 % of its dives). A killed animal's body slides to a stop and stays lying (its `die` clip, or tipped onto its side) as long as the herd is loaded; the group eats round it, rests, and is not hungry for `hungerTime`. |
| Spawning | Seeded 1 km cells round the craft: the same herd in the same cell every visit, if the biome, altitude and latitude fit its habitat. Never in the sea. None on the space centre grounds (KSP's own 1.5 km) or within 800 m of a launch site's spawn point, and none walk in. A herd made at the spawn radius grows in over 4 s. |
| Consistency | Eaten animals are saved per herd and come back after `regrowTime`. Time warp moves each herd to where its grazing area has wandered, unseen. |
| Settings | `settings.cfg` is the install's; each save has its own page in KSP's Difficulty Settings (tab "Kerbin Fauna", also from the pause menu in flight): animals on/off, density (0.2-2, new areas), detail (Low: half as many animals and fewer close up in full detail; High: half as many again), hearing, animal, bird and swarm shadows, wildlife photography (off: ambient wildlife only, no camera parts in the editor, no camera views, no Bestiary), the key that leaves the camera view, the fragile HD camera. Off on either side is off; the densities multiply. |
| Sounds | A species' `SOUND` node, or the editor's Sounds page. Half the volume at twice the distance, less in thin air, none in a vacuum, nothing through the water's surface but a splash. A bigger animal sounds lower. The 16 loudest are played; volume follows KSP's Ambience setting, and "Animal sounds" in the difficulty settings turns them off. A swarm sounds as one, from its middle, and calls ten times as often. |
| Wildlife cameras | Field camera (Science Tech) and smaller HD camera (Advanced Exploration), radial; Digital Camera (Basic Science), an inventory item for Kerbals on EVA, or for one seated in a craft with a window: in the inside view "Camera view" photographs what shows through the glass, and the picture goes into the craft. "Camera view" looks through the lens (or the Kerbal's eyes): right drag aims, the wheel zooms, a click shoots, the settings key (default Tab) or the button leaves. A shot counts when at least half the animal is in the central frame (zoomed in close: when it fills half the frame), at least 15 % of its height, in range and not behind terrain. It becomes science data (stored, transmitted, recovered like stock data; a Kerbal's photos go into the craft on boarding), shown in a results dialog with the picture and a field note. Each species has two halves: by craft camera and in person (digital camera), each worth 1-15 science by rarity and size; species key `science` sets a species' own figure, settings.cfg `photoScience` scales them all. Field camera 60 % of its half, HD and digital all; half for an animal that had seen you. The HD camera's lens cracks in the open airstream over 1 kPa or over 8 g (part keys `crackPressure`, `crackG`; settings page "Fragile HD camera"); a cracked camera stays broken until recovered. Moments: a photo that also catches a hunt (a predator stalking or chasing), a kill (a predator eating), a roost lifting (a flock rising with part of it still perched), a stampede (a land herd with 5 or more fleeing) a duel, birds driving off a hunter or a migration swarm pays a one-off subject per world on top, its own results dialog left of the frame; values in settings.cfg (`huntScience` 15, `killScience` 20, `roostScience` 10, `stampedeScience` 10, `duelScience` 15, `mobbingScience` 20, `migrationScience` 15; 0 switches one off). |
| Craft contact | One physical rule for every hit: the part takes the animal's momentum against it, and breaks when the hit carries more energy than the part survives hitting the ground at its crash tolerance. Bird strikes: a craft over 20 m/s against a bird kills it (big birds and every bird of a flock). Pack creatures made to (`pushesCraft = true`, a land animal) lean on a craft they walk into with what their feet hold (0.6 of their weight), a charge also gives its momentum once, and they can't walk through it; swimmers made to (`ramsBoats = true`) ram a boat in their flee radius at one alarm in three (then 60 s of rest). None of Kerbin Fauna's own creatures push or ram. Each kind has its switch on the settings page. Only animals near a loaded craft count. |
| Bestiary | A "Bestiary" button while the R&D building is open (Science and Career games; KSP closes R&D in Sandbox). Every species of every world with fauna, as a card: "?" until one of your craft (or a Kerbal) comes within 500 m of one, then its black silhouette and the biomes where it was met, then, once photographed, its picture, name, which halves are in (camera, in person), the science earned and the field note. Under each world's cards, its moments as badges, lit once photographed. Pictures are rendered from each species' own model in its idle pose when the Bestiary opens (modders' species get one too). Saved per game; works in sandbox as a collection (photos give no science there). |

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
| `FaunaFinder.cs` | The "Why don't I see it?" window in flight; herds put by hand; reading changed creature files again. |
| `Lods.cs`, `Logic/Simplify.cs` | Levels of detail from any mesh. |
| `Logic/Noise.cs` | Pure C#. Noise of engines, rotors and wheels; level at a distance; how far it carries. |
| `Logic/Photo.cs` | Pure C#. When a picture counts (half of it in the central frame, big enough, in range, not blocked; the biggest wins), the camera head's axes and zoom steps. |
| `Bestiary.cs` | The Bestiary: met and photographed state (saved by `FaunaScenario`), the met check (in the once-a-second cell pass), the card pictures (`FaunaWorld.CardPicture`) and the dialog. |
| `FieldCamera.cs`, `FaunaWorld.Photo.cs` | Wildlife cameras (`GameData/FieldScience/kfCameras.cfg`, `kfScience.cfg`): the pan-tilt head, lens and stored photos (`ModuleFaunaCamera`, a stock science container), looking through it with the flight camera (`FieldCameraView`), the results dialog (`PhotoResults`), the animals a picture can show. |

## Performance (logic only, measured offline)

Three simulated minutes at 50 fps per scene, a rover and a low jet passing (seen and heard), medians of 5 runs,
one core of a laptop that was also running a game at the time. Built for net40 like the mod and run on .NET Framework 4.8.

| Scene | Animals | Mean per frame | 99th percentile | Per animal |
|---|---:|---:|---:|---:|
| Typical (all six species, near the 400 cap) | 379 | 0.15 ms | 0.64 ms | 0.40 µs |
| Stress (2.5× the cap) | 970 | 0.47 ms | 1.56 ms | 0.48 µs |
| One school of 200 fish (spacing is n²) | 200 | 0.22 ms | 0.81 ms | 1.1 µs |

The twice-a-second craft sight and noise step costs about 0.05 ms in the typical scene. On .NET 8 the typical scene is 0.10 ms.
KSP runs Unity's Mono, usually somewhat slower than .NET Framework; expect roughly 0.2-0.3 ms for the logic in game
(estimate, not measured). Not measured at all: terrain queries (`groundSamplesPerFrame`), drawing, near-model animation.
Keep schools and flocks under about 100 (GPU schools excepted: thousands of fish, on the graphics card).

## Cross-mod API (`KerbinFauna.FaunaApi`, `Version = 2`)

Bind by reflection so neither mod needs the other; signatures use only KSP/Unity/System types and never change (new
methods bump `Version`).

| Member | What |
|---|---|
| `double EatWithin(CelestialBody body, Vector3d worldPos, double radius, string predator)` | Removes every animal within `radius`; returns the eaten mass (kg). The rest of each herd bolts. Saved like any death. |
| `void Threaten(CelestialBody body, Vector3d worldPos, double radius, double seconds)` | Herds that feel it flee for `seconds`. |
| `bool FindNearest(CelestialBody body, Vector3d worldPos, double radius, out Vector3d at, out double massKg)` | Nearest living animal, for a predator that hunts. |
| `event Action<string, string, Vector3d> Eaten` | species, predator, where; also raised for kills by fauna predators. |
| `void Push(Part part, Vector3d impulse, Vector3d at)` | A push on a part (N s, world), in the next physics step. (2) |
| `bool Hit(Part part, double kg, Vector3d meet, Vector3d at)` | Something of `kg` hits a part at `meet` m/s: momentum, and broken (true) above the energy it survives. (2) |

Unkerbal Things binds it in `FaunaBridge.cs`; the Moho worm's eruption eats animals within 14 m and scares herds within
400 m (`faunaPrey` in its `settings.cfg`).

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
