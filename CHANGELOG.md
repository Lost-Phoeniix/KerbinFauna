# Changelog

## 1.3.0 (not released)

- Grazing animals stay in one spot longer and move on a few steps at a time. They used to walk about three quarters of the time.
- Animals far off graze too, each at its own pace. They used to stand like statues.
- Something that stays near is stared at once. After that the animals feed again and look up at it in turns, until it comes nearer.
- Hunters stand next to each other at a kill, no longer inside one another, and don't all stop eating at the same moment.
- Calm animals turn slowly.
- Less work each frame: herds far off are worked out less often, the ground under a herd is looked up once, and a full scene no longer
  stutters every second.
- Big land herds live in families: four or five clumps with open ground between them, that wander apart and meet again, and lie down for the night one family after the other.
- Some kinds have small groups a few hundred metres round the big herd (`groups` in a species file).
- Kinds no longer live everywhere in their biome: each is missing from some parts and denser in others (`provinces`). Within 60 km of the Space Center everything is still there. "Why don't I see it?" says so.
- New homes and numbers for 38 kinds: slopes, heights and latitudes that fit each one.
- Kerbin's animals have relatives on Duna, Eve and Laythe: 19 new kinds with homes, sizes and gravity of their own.
- Animals of land and water: the mudknuckle rests on the beach, feeds in the sea and bolts into it, the wallowback wades in the shallows.
- The Bandpaddle, a new swimmer.
- Glow algae: on some nights the sea flashes blue wherever a craft, a Kerbal or a fish stirs it.
- A rover or a landing craft pushes land animals aside, over 10 m/s it kills them. A parked craft is walked round.
- Hunters and some birds find bodies and feed on them, also those a craft left behind.
- Herds eat their feeding grounds down in turns. With Parallax Continued its grass is bitten off there, torn tops and all, and grows back in weeks.
- Plants: six kinds of their own on Kerbin and Eve. Striders, quillsnouts, bulb beetles, rustrunners and lampbeetles feed on them. A stand is bitten off lower and lower while the herd is there and grows back when it has moved on.
- Hornlings, ant-like and as long as a hand, live in hollowhorns in the desert and walk their trails from there by day.
- Animals further off move smoothly. They used to jump between a few still poses. With Scatterer's temporal anti-aliasing they, flocks and fish schools no longer smear when they move.
- Two of a herd measure each other now and then: head to head, side by side, until the smaller one gives in and trots off. Mostly at dawn and dusk.
- Striders, mossbacks, quillsnouts, bloatbacks, knuckletoads and rustrunners have young. They keep to their mothers, lie beside them at night and chase each other at dawn and dusk.
- One of a herd stands guard on high ground, and the others feed with fewer glances. The guard changes every few minutes.
- A few birds of a flock fly up at a hunter that has come down low and dive at its back until it leaves.
- Two new photo moments: a duel, and a hunter driven off.
- The creature editor makes plants too (any `.glb` without animations), and has controls for what a grazer feeds on, living at a plant,
  living on land and in water, great gatherings, small groups round a herd, missing in some regions and coming down to the dead.
- Runners raise dust on dry ground, and swimmers and waders splash.
- A few plains hold a gathering: more than a thousand striders, many herds side by side.
- From an aircraft: land animals are there up to 5 km over the ground and further out, the giants from 10 km. Far ones are drawn a little larger than life, those too
  small for a model as a soft dot with a shadow. A herd of small animals can still not be made out from more than about 2 km.
- Bird models repaired: gyrewing (another model), dunewing, sailcrest, duskvane, emberkite and plumebeak. New clips for standing, landing and feeding.

## 1.2.0 "Living herds"

- A variant's colour shows on fish schools and bird flocks too.
- Bird strikes go by each bird's own size and weight.
- A flock put down with "Put animals here" strikes craft like any other.
- Animals get used to a base. A craft that stays down, still and quiet scares them from less and less far: after 10 Kerbin days
  from a quarter of the distance, for its noise too, and birds and fish settle nearer. After each scare (it moves or runs an engine)
  half of that is gone. Moved more than 500 m, it is new to the animals there. Saved with the game.
- With Parallax Continued, land animals no longer walk through trees, cacti and big rocks: they go round them, also while fleeing and
  hunting, and find their way out from between several rocks. Nothing is grazed at, slept on or eaten inside a trunk. Where rocks lie
  too close together to pass between, animals step up onto the low ones. Stones below about a seventh of an animal's height are still
  ignored. Birds and fish are as before. The largest animals push through small trees where a wood leaves them no way round.
- Birds of prey: the gyrewing now hunts. It soars, stoops on dunewings, flitters and small ground animals, the flock splits round it, and it
  lands to eat its catch. Any flier with `diet = predator` does, also one made in the editor.
- Any bird can migrate, not only the flitter: "Migrates" in the editor, or `migrationFlock` in its `MODEL`. With the debug setting for
  "Put some here" on, "Send a migration past" shows one at any time of the year.
- Photos through a craft's window: a seated Kerbal with the digital camera in the inventory gets "Camera view" in the inside view. Only
  what shows through the glass counts, and the picture goes into the craft.
- Life round the Space Center: in its view a flock and big soaring birds fly over the buildings, by day or by night as they are awake. In
  flight the area stays clear, as before.
- Animals have sounds: they call now and then (more at dawn and dusk), give alarm when they flee, and up close you hear steps and
  wingbeats. They get quieter with distance and in thin air, and nothing is heard in a vacuum. "Animal sounds" in the difficulty
  settings turns them off; their volume follows KSP's Ambience setting.
- Animals notice a Kerbal on foot: walking, they look up from a quarter of the distance at which they notice a craft, and run from an
  eighth of the distance at which they flee from one; running, from twice that. They let one who stands still be.
- Animals watch hunters that are too slow to catch them, too (striders ignored a gloamer walking through the herd). A sleeping hunter
  alarms nobody.
- A plane's height counts: high above, it no longer scares the animals below as if it were on the ground.
- A herd no longer moves in step: heads go up one after the other, and each animal grazes at its own pace and shows when it looks round.
- Birds stay at the same height when they change between flapping and gliding (they jumped by up to 1.1 m), and lifting off a
  hillside they level out as they climb instead of snapping upright. The flitter's beak is shut.
- Fixed: the first start after an install measured every animal again (1.1.0 shipped old measurements).
- With Parallax, "The Cold Ocean" and "Cold Shores" have animals.
- Fixed: two alert animals side by side pushed each other along; migrating flocks far below the camera were made and dropped all the time.
- For creators: give your animal sounds on the editor's new Sounds page or with a `SOUND` node, from your own `.ogg` or `.wav` or from
  435 ready-made ones that come with the mod, free to use and pass on. They go into animal packs too.
- For creators: `maxCoast` keeps a creature near the sea; `seaFloor = true` makes a walker live on the sea bed; `unique = true`
  makes one of a kind, a single animal at its spot with its own photo moment, "the only one", and a Bestiary badge. KerbNet shows
  it as an unknown "?", like KSP's easter eggs. All three are in the editor too.
- Editor: a new "Config text" page shows the animal's `.cfg`. Typed changes are checked before they are kept.
- Editor, made clear for a first visit: five numbered steps that show what is done and what is missing, one wide button for the next
  thing to do, the few settings that matter first and all others one fold further, plain names, an explanation behind every `?`, and a
  mark and a "Reset" on the sliders.
- The editor and "Why don't I see it?" look like KSP's own dialogs, and themes for HUDReplacer (ZTheme and others) recolour them too.
- Editor, fixed: the ground under the preview had the wrong size and speed (since 1.1.0), so good animations looked as if the feet slid.
- Editor, fixed: it said that nothing was missing when an animal's home didn't suit it (a swimmer in grassland). Its landscapes now
  follow when you move it from land to water, and saving says so when something is still missing.
- Editor, fixed: "Use" beside an animation could set another action than the one in the preview.
- Editor, fixed: "It lives on" counts height, latitude and biome limits too, and says when no place on a world fits them. Limits for land
  no longer stay behind when an animal moves into the water.
- Editor: "Remove" for an installed pack asks first.

## 1.1.0

- Creature editor: a paw button in KSP's own bar in the main menu. Open a `.glb` model (Sketchfab, Blender), pick its animations, size and
  behaviour, watch it walk on moving ground at its real speed, and save it. It lives in the next flight, no restart needed.
- The editor makes swarms: a bird as a flock of up to 65,000, a fish as a school of up to 20,000, drawn by the graphics card.
- A triangle slider with a speed test: say what the animals may cost, and the editor says how many triangles fit.
- A planet picker: every planet and moon with its air, ocean, gravity and biomes, each with its own numbers, and a map of where the
  creature can live. Click on the map for a spot where a herd always lives.
- For beginners: a sample creature, "Behave like one of these animals", Low, Medium and High detail, and a line that says what is missing.
- For experts: every setting, typed numbers, a newer model file under the same settings, and what the biomes of a world are like
  (a `FAUNA_BIOMES` file for planet packs).
- In flight, a paw button in the toolbar: where the nearest animals of a kind are, or why there are none. It shows the way and can put
  some in front of you.
- Animal packs: the editor builds any number of your creatures into one zip for SpaceDock and CKAN, with credits.
- Levels of detail, made automatically from any model: fewer triangles and animation frames the further away an animal is.
- For creators: `HABITAT` takes `minSlope`, `maxSlope`, `launchSites` and `spot`.
- Layers of air: a flier can live high up in a band of heights, on any world, Jool and the worlds without ground too. Its flocks fly
  up there while awake and come down to rest on the ground below; over Jool they never come down. `HABITAT` takes `minHeight` and `maxHeight`; the editor shows the heights as a graph.
- Editor: "Add to all biomes", and a list of everything the creature will be saved with, to check before saving.
- KSP Retooled: its own builds of the models for Windows, Linux and Mac. The close-up animals move there now, and fish schools and
  bird flocks run on DirectX 11 and 12, Vulkan and OpenGL (a Mac draws them as herds for now).
- How each model stands and walks is measured once and kept (`measured.txt`, and `PluginData/measured.cfg` for your own creatures).
- The animals load in the background now: the flight starts at once and herds appear as their kind is ready, those of the world you
  are on first. The next world on your path loads as soon as the encounter shows on the map, long before you arrive; the animals
  of a world you left are let go after five minutes. "Read my creatures' files again" no longer freezes the game.
- Every animal's colouring differs a little from its herd's. Now and then a herd has one in its species' rare colouring (pale, dark,
  warm or cool): photograph it for the moment "a rare colouring", worth its own science, and its card in the Bestiary notes it. The
  chance (one herd in ten) and an off switch are on the settings page; fish schools and bird flocks have no rare one.
- The Bestiary shows your own best photo of each species once you have photographed it.
- Wildlife cameras: an animal counts when half of it is in the central frame. Zoomed in close, one taller than the picture said
  "nothing in the frame" while its head and neck filled it.
- Checks for planet makers and creators: a hunter with nothing to eat on one of its worlds, and biomes no animal lives in (in KSP.log,
  and in the editor's "Check it before you save" and "the biomes of a world").
- Swarms step faster again: fish schools about a quarter, bird swarms of 16,000 and more about 10 % (each GPU thread takes an animal in
  cell order).
- Fish schools hold together better: a fish turns less at each kick (at most 46 degrees, 92 when it flees) and with less of its own
  mind, so the school keeps a common heading.
- Air layers by how thick the air is: `minPressure` and `maxPressure` (kPa), or "By how thick the air is" in the editor. The same
  creature lives at its own height on every world with air that thick.
- Every animal of a herd is a little bigger or smaller than its kind (up to a tenth); bigger ones take longer strides. Fish schools
  and bird flocks too, and they get the shade differences (no rare colouring). Each creature can set its own colour variation
  (`colourVariation`) and chance of a rare one (`rareChance`), with sliders in the editor.
- Animals act on craft, by one physical rule (the hit's momentum pushes, its energy against what the part survives breaks): bird
  strikes; and for planet packs' creatures, shoving a craft they walk into (`pushesCraft`) and ramming boats (`ramsBoats`). None of
  ours push or ram. A switch for each on the settings page. A flock sees a craft faster than 30 m/s no sooner than one at 30 m/s, so a
  fast plane is in it before it is up.
- Own behaviour for pack makers: a class in a pack's DLL (`FaunaBehaviour`, named by `behaviour` in the species) moves its animals
  and acts on craft its own way. A guide in the README and a worked example (the clapclap circling a boat and ramming it).
- Planet makers: suggested kinds of place for every biome (from its name, else its land), and words of your own for places.
- Editor: variants of the mod's own animals (colour, size, home, behaviour; the model stays ours), and installing and removing animal
  packs from their zip, every file checked, code only with your say-so.
- For creators: `MODEL` takes `glb`, `triangles`, `offset`, `tint`, `hide`, `lods` and `CLIP` nodes; `ANIMATION` takes `measure = false`;
  species take `author`, `licence` and `source`.
- Hunters only charge from where they can still catch their prey. A spent one slows down, walks on and lies down.
- A killed animal leaves a body, and the hunters eat round it.
- c04, ditch_dog, needletail and zerx are fast enough to catch their prey.
- arma, c05, c07, dag and h03 are back, with working walks.
- cragbuck is gone for good.
- One broken model no longer keeps all other animals from loading.
- Animals stand on their feet in every animation; some floated up to 14 cm (Bloatback, lurcher, ditch_dog), and clips that lean
  are tilted until front and hind feet are down (the Bloatback's and gloamer's hind feet hung up to 20 cm). In the editor you can choose
  the feet by clicking them on the model.
- The Bloatback walks at its real pace: its speed was measured on its tail, so its feet slid.
- Herds may be as big as 20,000. The nearest 30 animals move in full detail.
- Photos give 30 % more science (`photoScience = 1.3`). The five big birds (gyrewing, plumebeak, sailcrest, emberkite, duskvane)
  are twice as common.
- In Science and Career, the paw window calls an animal you haven't met yet "Unknown animal", "Unknown flier" or "Unknown swimmer".
- Settings page: Detail Low, Medium (the default) or High. Low has half as many animals and fewer in full detail, for slower
  computers; High has one and a half times as many.
- Fish schools: crowded spots of a big school no longer fill up the search grid's cells into squares; schools of 8,000 fish
  and more step about 40 % faster on the GPU.
- Bird swarms of 4,000 and more step about 15 % faster on the GPU (each bird reads its neighbours in a row from memory).
- "Put some here" in the "Why don't I see it?" window only with the new setting "Debug: put animals here".
- Creature editor: a sample bird and a sample fish beside the sample creature. Swimmers are shown under the sea with the
  game's underwater fog and the surface overhead; with Parallax, "Trees" puts a flock over a wood of oaks to roost in.
- Creature editor: a deleted creature is kept in `KerbinFauna/PluginData/Deleted`; a model exported again (Blender) comes in by itself.
- Fixed: no animals lived on land above about 2.8 km, and fewer than meant on highlands and mountains.
- Fixed: bird flocks met in the air over land above about 1.4 km never moved and were never drawn.
- Fixed: the Bestiary never counted a bird flock as met where the land is above 500 m.
- Fixed: animals no longer change colour when they switch between the near and the far model.
- Fixed: jaws (c07, dag), side arms (c05) and claws (the crabs) that hung still while the body moved.
- For creators: `runPlay` (run clip played faster) and `die` (death clip) in `ANIMATION`.
- Fixed: a run clip measured wrongly (slower than the walk) was dropped; the config's `runSpeed` is used instead.

## 1.0.0

First release, for KSP 1.12.

- 39 species on Kerbin: grazing herds, land predators, birds that flock, roost in trees and migrate, and fish schools.
- They graze, sleep by day or night, watch and flee from craft, and land predators hunt prey they can outrun.
- Wildlife cameras: two parts and a Kerbal's digital camera, with photo science and a Bestiary in the R&D building (Science and Career games).
- Species, biomes and planets are config files; other mods can add their own.

Known limits: craft pass through the animals and they make no sounds. Many chases end without a kill, the hunter stopping
abruptly, and a killed animal vanishes at once. c04, ditch_dog, needletail and zerx are too slow to catch their prey and only
prowl. Six more species (arma, c05, c07, cragbuck, dag, h03) are switched off until their models are fixed.
