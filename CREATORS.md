# Kerbin Fauna: making animals, packs and planets

Everything is config, and every file can live in your own mod's folder. Code is only needed for an animal's own way of moving and
attacking (see "Own behaviour (code)").

### The creature editor

The easy way in: the paw button in KSP's own bar at the edge of the main menu. No Unity, no config files. Five numbered steps lead from
a model to an animal in your game. A step turns green once you have been there and nothing is missing, orange when something is; "Take me there"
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
   needs none, and here you choose which herds eat it. "More settings" has character, looks, science and special
   ways (sea floor, land and water, great gatherings, small groups round a herd, one of a kind, pushing craft), and in there "Every other setting" lists the rest of what a `FAUNA_SPECIES` takes.
   How fast a land animal walks and runs comes from its animations.
   "Huge swarm" turns an animal of the air or the water into a GPU swarm of up to 65,000 birds or 20,000 fish. A bird needs a flying
   animation, the others are optional (without a standing or walking one it never lands); a fish's tail beat is made by the game, not by
   its animation. Swarms need DirectX 11 (in KSP Retooled also DirectX 12, Vulkan or OpenGL), like the mod's own.
4. **Home:** landscapes (on any world whose maker noted them, see `FAUNA_BIOMES`), and any planet or moon by name, with its air, ocean,
   gravity and biomes as the game has them. A flier on a world without air is allowed, with a warning. A world without ground (Jool)
   is for fliers, in its air. Every world has its own numbers: how common, and under "Limits" height, slope, distance to the sea and
   latitude. The map shows where it can live (slope and coast don't show); a click on it sets a spot, where one herd always is. The land
   round the Space Center (1.5 km) and the launch sites (800 m) is kept clear unless you allow it. A flier can live high up in the air,
   in a layer set by height or by air pressure: the same air on every world, at its own height there.
   Planet makers can say here, or on the start page, what the landscapes of a world are, and save that as a `FAUNA_BIOMES` file for
   their pack. "Suggest" fills a biome from its name (Grasslands, Peaks, Shores...) or, when the name says nothing, from its land; a
   word of your own can be added, which animals can then live in.
5. **Save:** checks it in a few sentences and saves `GameData/<folder>/<animal>/` with the model and its `.cfg`. It is in the next
   flight. "Change one of my animals" on the start page opens and deletes them.

**The preview** shows it on moving ground, at the speed it will have in game. A disc under each foot is green while the foot stays put
and red while it slides; less than 30 % is normal even for good animations. "Slope" tilts the ground up to 35 degrees up or down.
"Watch the herd" (flock, school) lets a group of them live by their settings; "Scare them" makes them run.

**Optional: Performance.** Low, Medium or High, and "Test the speed": the editor says whether your computer manages a whole herd or swarm
of them, and how many would fit if not. Under "Exact numbers" the triangle slider simplifies the model itself (your file stays as it is).
Say how many milliseconds of a frame the animals may take, test, and the editor suggests how many triangles fit. Three coarser
versions for further away (50, 20 and 5 % of the triangles, fewer animation frames) are made on import. A small model keeps more than that where the loss would show; "Always draw the full model"
removes them, "Make the simpler versions" brings them back. Show them side by side,
or zoom out and watch them change as in flight.

**Optional: Config text.** The animal's `.cfg` as text, for every key the pages don't set. What you type is checked before it is kept (it
must read, pass the game's own checks and keep the model file); refused, nothing changes.

**"Find animals"** (in flight): the paw button in the toolbar says where the nearest animals of a kind are, or why there are none,
and shows the way. With "Test button: put some here" ticked on the settings page it can put some in front of you to look at (no science from those), give your own creature a home where you stand,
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
tick CKAN there: that is enough. The `.netkan` file is only for those who send CKAN a request themselves: first replace `0000` in it with
your mod's number on SpaceDock. The licence and the maker of a model are read from Sketchfab's files. Missing ones are pointed out but never stop
you; whether you may share a model is up to its licence.

### Add a creature

Put one `FAUNA_SPECIES` node in a `.cfg` in a folder of your own in `GameData`. Start from a copy of `KerbinFauna/Species/strider.cfg` and
change its `name` (with the same name it replaces the Strider). All keys, with example values:

```
FAUNA_SPECIES
{
    name = lurker                // unique; used in prey lists, saves and disabledSpecies
    title = Lurker
    description = Hunts alone at night.   // optional: the line on its card in the Bestiary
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
    // breathes = 90             // optional: comes up for air every so many seconds (20 or more), its back out of the water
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
    // meal = 40                 // optional: kg a group eats before it rests; left out: any kill is enough
    regrowTime = 129600          // s until an eaten animal's place in the herd is filled again
    groups = 0                   // optional: small groups (2 to 8 animals) 200 to 700 m round each herd
    provinces = false            // true: missing from about two fifths of its biomes (a hunter from a quarter) and denser in the rest; edges some 8 km wide
    // gathering = 1500, 2500, 40   // optional, land animals: a few places with thousands of them, as many herds side by side: least and most animals, about one place in every 40 x 40 km
    duels = false                // true, grazers on land: two of a herd measure each other now and then, the bigger one mostly wins
    lookout = false              // true, grazers on land, herds from 5: one stands guard on high ground near the herd, the others look up half as often
    young = 0                    // 0 to 0.4, grazers on land: share of young ones, 0.55 to 0.75 of the size with a bigger head, each with its mother
    scavenger = false            // true: a flier that comes down to bodies and eats at them, once the hunters have gone
    // eats = foldcap            // optional, grazers in herds of 20 or more: plants (their species names) that grow on its feeding grounds and are eaten down there
    // eatenBy = strider         // optional, plants: who feeds on it (the same as `eats`, said from the other side)
    // follows = strider         // optional: half of that kind's herds have a herd of this one at their edge; what scares one makes the other look up
    // livesAt = hollowhorn      // optional, for very small land animals: a plant (its species name). A colony lives at each stand; it needs no HABITAT
    // trails = 3                // with livesAt: it walks this many trails, `range` m long, from there and back
    // waterDepth = 5            // optional: an animal of land and water. It rests on the beach, feeds in the sea down to this depth (m) and flees into it
    // swimSpeed = 1.5           // with waterDepth: m/s in the water
    // draft = 1.2               // with waterDepth: how deep it floats (m from the surface to its feet; left out: 0.8 of its height)
    // sinks = false             // with waterDepth: true: it never floats, it walks on the bottom
    colourVariation = 1          // how much its animals differ in shade: 0 all alike, 1 the usual (7 % brighter or darker, 4 % warmer or cooler), up to 4
    rareChance = 0.1             // optional: share of its herds with one in the rare colouring; left out: the game setting's
    pushesCraft = false          // true: a land animal shoves a craft it walks into, a charging one can break a part (none of ours do)
    ramsBoats = false            // true: a swimmer may ram a boat in its flee radius (none of ours do)
    seaFloor = false             // true: a walker (medium = land) on the sea bed, at least 2 m under water; hears under water, hunted only by sea-bed hunters
    unique = false               // true: one of a kind, a single animal at its spot (one spot per world, other homes ignored), never hunted; its photo is the moment "the only one" (onlyOneScience); KerbNet shows its spot as a "?" by the part's anomaly chance, like KSP's easter eggs
    science = 12                 // optional: photo science of both halves (camera, in person); left out: from rarity and size, 1-15 a half
    // author, licence, source = ...   // optional: who made the model, under which licence, where it is from; a pack's CREDITS.md is written from them
    colour = 0.3, 0.3, 0.3, 1    // placeholder colour while there is no model

    SOUND                        // optional, each of them too: file under GameData without its ending (.ogg or .wav), dB at 1 m, lowest and highest pitch
    {
        call = MyAnimals/Lurker/call, 85, 0.9, 1.1   // now and then while calm, three times as often at dawn and dusk
        alarm = MyAnimals/Lurker/alarm               // when the herd starts to flee; without numbers: 95 dB (call 85, footstep 65, wings 65, splash 70)
        footstep = MyAnimals/Lurker/step             // each step of the near ones: a single step
        // several to choose from by chance, each with a pitch of its own if need be: step1; step2:0.9; step3:1.1, 65, 0.95, 1.05
        wings = MyAnimals/Lurker/beat                // fliers: each wingbeat of the near ones
        splash = MyAnimals/Lurker/splash             // swimmers within about half a metre of the surface (swimDepth)
    }

    // 444 ready-made sounds come with the mod, in GameData/KerbinFauna/Sounds/PluginData: birds, big animals, hunters, small animals, frogs,
    // insects, creatures, alarm calls, water animals, steps, wings, splashes, slime. All CC0 or public domain: use, change and pass them on
    // (sources in CREDITS.txt there). Use one as `call = KerbinFauna/Sounds/PluginData/Birds/crane-1, 85, 0.5, 0.6`, or copy it into your
    // pack. A low pitch makes a known animal strange: the Mossback is a bison at 0.6. The folder Voices holds the finished calls of the mod's own animals. KSP doesn't load them at its start; each is read when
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
        launchSites = true       // also at the Space Center and launch sites, which are kept clear otherwise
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
below. That works on any world, Jool and the other worlds without ground too (`body = Jool`, no biomes), where they never come down. Where the land reaches above `maxHeight`, none live; over the Space
Center they do. The editor's Home step sets it with "In a layer of air" and draws the heights: the air, the highest ground, the layer.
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
    Water = ocean
}
```

Biome names ignore case and spaces. Tags used by the mod's species: `grassland, upland, mountain, desert, badland, tundra,
forest, swamp, shore, ice`, and `ocean` for water (without it nothing swims there). Any new word works too. A body without a map gets only species that name it in an
explicit `HABITAT { body = ... }`. `disabledBodies` in `settings.cfg` switches a body off.

### Models

- A `.mu` model is loaded by KSP's own database, like a part model. A bundle is loaded once per file and may hold many species.
- `glb = MyMod/Beast/Beast.glb` (a path in `GameData`) is read by the mod itself, with the materials' colours, textures
  and glow. With it, or any other model: `offset = x, y, z` (m, moves the model under its place), `triangles = 600` (a `.glb` drawn with at most that many), `lods = 0.5, 0.2, 0.05` (levels of
  detail with these shares of the triangles, shown below 25, 8 and 2.5 % of the picture's height). For a `.glb` only: `tint = r, g, b`,
  `hide = part, part`, `feet = part, part` (the parts it stands on, if they are not found by themselves), `headBone = bone` (the one that turns when it looks, likewise), and `CLIP { name = walk  from = Take 001  start = 1.2  end = 2.4 }` (a piece of a clip, in seconds).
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
- **Fish schools:** `MODEL { school = 20000 }` on a swimmer draws each of its herds as a GPU school of that many fish,
  the species' length per fish; `flock = 4000` does the same for a flier. The
  herd stays in the ecology (hunting, scaring); craft and Kerbals in the water scare the school. Per frame a GPU pass culls the
  fish out of view, past the underwater fog or under a pixel; near fish are 26 triangles, far ones 4. 20,000 fish
  take about 1 ms of a frame on a desktop graphics card. Without compute shaders: a plain herd.
- **Swarms of any model:** a species with `school` or `flock` but no `schoolPixels` or `flockPixels` gets its swarm meshes, levels and
  clip texture made from its own model at load; several materials are put on one texture.
- **Migrations:** a flier whose `MODEL` has `migrationFlock = birds, flocks` (`4000, 3`) crosses the sky in swarms on its way to the
  equator, in the part of the year given by `migrationSeason = from, to` (0 to 1, `0, 0.1` is spring); `migrationHeight` (50 m over the
  ground or the treetops), `migrationEvery` (300 s between swarms) and `migrationSpacing` (m between birds, four wingspans if left
  out) are optional. Any bird can, one from the editor too ("Migrates" under "Huge swarm").
- Under water the fog limits what is drawn: past `1 / oceanAlbedoDistanceScalar` (stock 100 m) nothing is drawn, and up to
  there the creatures fade into the fog colour.
- Every material should support GPU instancing; one that doesn't is drawn one by one (logged once).
- Colliders and rigidbodies in the model are removed: animals never collide with craft.
- Every asset shipped needs a credit in your `CREDITS.md`.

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

## How the animals behave

| Behaviour | Rule |
|---|---|
| Movement | Velocity along the heading only. Speed changes at most `accel`. The turn rate is a physical quantity: it builds up and dies down at most `yawAccel` (no flipping from a left to a right turn), never exceeds `pivotRate`, and speed × turn rate stays within `lateralAccel`, so a fast animal must slow down or turn in a wide arc. It eases onto a new heading without swinging past it. |
| Grazing | Walks to spots within `spread` of its grazing area; the area wanders smoothly with universal time (at most `rangeSpeed`, within `range`), the same whether anyone watches. |
| Feeding grounds | A herd of 20 or more grazers has ten patches in its range and feeds on them in a round, half a day to four days each, until the grass is down to 0.3; it grows back in weeks. All of it follows from the time. With Parallax Continued its grass is bitten off there: the tops of the plants are gone, a blade here and there is left (a switch in the Difficulty Options; Parallax's files stay untouched). |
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
| Glow algae | `bloom` in a `MODEL` (m, the radius of the bloom; no model file needed): by day a rusty patch in the sea, at night the water lights up blue where it is stirred: in the breakers, if a shore is within 1 km, and round every craft, Kerbal and swimmer. About one in every 50 x 50 km of its habitat, half of the time: it stays for 5 days, is gone for 5, and comes back elsewhere. Its `density` only has to be more than 0. Seen from more than 10 km off. |
| Breathing | `breathes` for a swimmer: it comes up for air that often, with its back out of the water. |
| Company | `follows` another kind: half of its herds have some of this one at their edge, and each looks up when the other takes fright. |
| Day and night | From the real sun angle at the herd: day animals gather close together and lie down at night, night animals by day. In the morning and the evening both are up, and hunters wake hungry: that is when most hunts are. |
| Vigilance | Grazers feed head-down and look up now and then (`vigilance`); in a herd each looks up less but someone usually is ("many eyes"). A herd with every head down notices threats at 3/4 of the distance, a lying herd at 0.6. A threat within `alertRadius` makes the herd stop and face it, the nearest first and the rest one after the other, and they keep watching while it stays; within `fleeRadius` they bolt after a startle delay (longer lying down). |
| Alarm | Animals that didn't see the threat themselves bolt when the alarm reaches them from the first to see it (25 m/s through the herd). |
| Flight | `cohesion` lines the herd up into one running body; `escapeUphill` bends the flight up the slope (mountain animals), unless uphill leads back to the threat. Edges (sea, wrong biome) are run along, not into. |
| Stamina | Running above trot speed drains `endurance`; then they slow to a trot. |
| Craft | Seen: a moving craft (faster than `vesselFleeSpeed`, or flying) is a threat; a still craft is not. How high it flies counts. A Kerbal on foot: walking (over 0.3 m/s) they look up from 0.25 of `alertRadius` and flee from 0.12 of `fleeRadius`, running (over 1.5 m/s) from twice that; standing still it is no threat, with its jetpack out it counts as a craft. Heard (`hearing`): running engines (rocket, jet, propeller by thrust), spinning rotors and rolling wheels make noise that fades with distance (spreading and air absorption) and doesn't carry in vacuum; above `alertNoise` where the nearest animal is they look up, above `fleeNoise` they bolt. Fish hear only a splashed craft, under water. Offline: a 100 kN jet alerts striders at 2 km and scares them off at 500 m; a 200 kN rocket scares them out to 2.2 km; a rover at 10 m/s is heard only right next to them. Used to a base: a craft that stays down, still and quiet scares them from less and less far (sight, noise, flocks, schools), down to a quarter of the distance after 10 Kerbin days, also while it is unloaded; when it is calm again after a scare, half of that is gone; settled more than 500 m away it is new to them. Saved per craft. |
| Fliers | `flight = sometimes`: the flock walks and feeds, flies off together every `flightInterval` or when scared, and lands again on a new spot. `flight = always`: airborne while awake, roaming its range at `flyHeight`, down to a roost to sleep. In the air: never slower than `minFlySpeed` (it banks round instead of stopping), climbs at most `climbRate`, takes off with a run up to flying speed, lands down a 1:3 glide slope and flares (or puts down straight ahead if it is too close to turn onto its spot). Drawn pitched with its climb and banked into its turns. A land predator never takes a bird in the air. |
| Swimmers | `medium = water`: a school cruises at `swimDepth` (each fish in its own layer), never at the surface or on the sea floor; scared, it bolts and dives `depthRange` deeper. Only water deep enough is habitat; shallows are run along like a shore. A GPU school (`school = N`): each fish keeps about a body length from its neighbours and aligns with them, keeps sight of the whole school (a split school closes up again), flees threats at burst speed, keeps its depth band and turns and accelerates within physical limits. |
| Hunting | A hungry predator walks in, creeps the last stretch and is seen late (how late varies); it charges within `chaseRadius` (twice that once spotted), but only from where it can still close the gap before it tires, aiming where the prey is going rather than where it is. Prey bolt; the chase ends in a kill or when the predator is spent: it then slows over a few seconds, walks on and lies down. A land predator hunts prey it outruns by at least 1.1x (top speeds as measured from the models), and the weak ones of faster herds. Offline, at that smallest edge 27 of 60 hunts succeed. A flying predator soars unnoticed, stoops at up to 2.2 times its flapping speed on what is ahead below it (birds in the air or on the ground, small land animals, a bird of a huge flock), pulls out where it can, and tries again after a miss; with its catch it comes round, lands and eats (offline: a dunewing in 28 % of its dives). A killed animal's body slides to a stop and stays lying (its `die` clip, or tipped onto its side) as long as the herd is loaded; the group eats round it, rests, and is not hungry for `hungerTime`. |
| Spawning | Seeded 1 km cells round the craft: the same herd in the same cell every visit, if the biome, altitude and latitude fit its habitat. Never in the sea. None on the Space Center grounds (KSP's own 1.5 km) or within 800 m of a launch site's spawn point, and none walk in. A herd made at the spawn radius grows in over 4 s. |
| Consistency | Eaten animals are saved per herd and come back after `regrowTime`. Time warp moves each herd to where its grazing area has wandered, unseen. |
| Settings | `settings.cfg` is the install's; each save has its own page under Settings, Difficulty Options, "Kerbin Fauna" (also from the pause menu in flight). Each setting is explained by its tooltip. Off on either side is off; the densities multiply. |
| Sounds | A species' `SOUND` node, or the editor's Sounds page. Half the volume at twice the distance, less in thin air, none in a vacuum, nothing through the water's surface but a splash. A bigger animal sounds lower. A step sounds as a foot comes down in the clip. The 16 loudest are played; volume follows KSP's Ambience setting, and "Animal sounds" in the Difficulty Options turns them off. A swarm sounds as one, from its middle, and calls ten times as often. |
| Wildlife cameras | Field camera (Space Exploration) and the smaller HD Wildlife Camera (Advanced Exploration), radial; Digital Camera (Basic Science), an inventory item for Kerbals on EVA, or for one seated in a craft with a window: in the inside view "Camera view" photographs what shows through the glass, and the picture goes into the craft. "Camera view" looks through the lens (or the Kerbal's eyes): right drag aims, the wheel zooms, a click shoots, the settings key (default Tab) or the button leaves. A shot counts when at least half the animal is in the central frame (zoomed in close: when it fills half the frame), at least 15 % of its height, in range and not behind terrain. It becomes science data (stored, transmitted, recovered like stock data; a Kerbal's photos go into the craft on boarding), shown in a results dialog with the picture and a field note. Each species has two halves: by craft camera and in person (digital camera), each worth 1-15 science by rarity and size; species key `science` sets a species' own figure, settings.cfg `photoScience` scales them all. Field camera 60 % of its half, HD and digital all; half for an animal that had seen you. The HD camera's lens cracks in the open airstream over 1 kPa or over 8 g (part keys `crackPressure`, `crackG`; settings page "HD camera can crack"); a cracked camera stays broken until recovered. Moments: a photo that also catches a hunt (a predator stalking or chasing), a kill (a predator eating), a roost lifting (a flock rising with part of it still perched), a stampede (a land herd with 5 or more fleeing), a duel, birds driving off a hunter, a migration swarm, an animal in the rare colour or the only one of its kind pays a one-off subject per world on top, its own results dialog left of the frame; values in settings.cfg (`huntScience` 15, `killScience` 20, `roostScience` 10, `stampedeScience` 10, `duelScience` 15, `mobbingScience` 20, `migrationScience` 15, `rareScience` 20, `onlyOneScience` 25; 0 switches one off). |
| Craft contact | One physical rule for every hit: the part takes the animal's momentum against it, and breaks when the hit carries more energy than the part survives hitting the ground at its crash tolerance. Bird strikes: a craft over 20 m/s against a bird kills it (big birds and every bird of a flock). Pack creatures made to (`pushesCraft = true`, a land animal) lean on a craft they walk into with what their feet hold (0.6 of their weight), a charge also gives its momentum once, and they can't walk through it; swimmers made to (`ramsBoats = true`) ram a boat in their flee radius at one alarm in three (then 60 s of rest). None of Kerbin Fauna's own creatures push or ram. Each kind has its switch on the settings page. Only animals near a loaded craft count. |
| Bestiary | A third tab in the R&D building (Science and Career games; KSP closes R&D in Sandbox). One page for each world: the species photographed, with picture, a line about them, where they were met, which photos are in and the science earned; the ones met but not photographed yet, as outlines; how many are left; and the moments. A species counts as met when one of your craft or a Kerbal comes within 500 m of one. Pictures are rendered from each species' own model, creators' too, until your own photo takes their place. Saved per game. |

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

