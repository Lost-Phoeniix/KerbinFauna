# Changelog

## 1.2.0 "Living herds" (not released)

Settings: the page now has three columns. In existing saves the switches that moved (sounds, shadows, photography, rare
colours, bird strikes and the other craft settings) are back at their defaults once; set them again if you had changed them.

### New
- Animals on other worlds: 21 relatives of Kerbin's species on Duna, Eve and Laythe, each with a home and a size of its own.
- Animals have sounds: calls (more at dawn and dusk), alarms, and up close steps and wingbeats. Each kind has several calls of its
  own, made from recordings of real animals. They fade with distance and in thin air, and far ones sound duller. "Animal sounds" in the settings turns them off; their volume follows KSP's Ambience setting.
- Plants: five on Kerbin, one on Eve. Big herds feed on them and bite them off. They grow back when the herd has moved on.
- Beach animals: the Mudknuckle and the Saltclaw rest on land and feed in the sea, the Wallowback wades in the shallows.
- Hornlings, as long as a hand, live in hollowhorns in the desert and walk their trails by day. The trails show as worn tracks.
- The Bandpaddle, a new swimmer, and out at sea the Great Bandpaddle, 12 m long. Both come up to breathe.
- Glow algae: on some coasts the water is rusty red by day. At night the breakers there light up blue, and so does the water round
  boats and swimmers. What a craft stirs up really flows: the light winds up into eddies behind it, never the same twice.
  The light can be seen from high up and from more than 10 km off. A bloom stays for about five days, then another one
  comes up somewhere else. "Find animals" knows where one is and how long it stays. The Great Bandpaddle likes to be in it.
- The Gathering: on a few plains more than a thousand Striders stand together.
- Any bird can migrate, not only the Flitter.
- In the Space Center's view a flock and big soaring birds fly over the buildings.

### What animals do
- Land animals go round Parallax Continued's trees, cacti and big rocks, also while they flee and hunt. Rocks too close
  together to pass between are climbed if they are low.
- Big herds live in families that wander apart and meet again. Some have small groups round them.
- Six species have young that keep to their mothers. Some keep a lookout on high ground. Two of a herd now and then fight a duel.
- The Gyrewing hunts: it soars, stoops on birds and small ground animals, and lands to eat its catch.
- What makes one herd run makes the other kinds near it look up. Plumebeaks go about with Strider herds and warn each other.
- Every hunter finds prey in each landscape it lives in.
- Hunters of the night wake late in the afternoon, hungry, while there is good light and the grazers are still up. A hunt can be seen
  now, not only heard.
- Birds drive off a hunter of the air that comes down low.
- Hunters and some birds find dead animals and feed on them. What is left goes while nobody looks.
- Animals get used to a base. A craft that stays down, still and quiet scares them from less and less far. A scare undoes half of that.
- They grow curious about it, too: one of a herd walks up to a craft they know, stops, looks, loses its nerve, comes back, and at
  last feeds beside it. The better they know it, the more often one comes.
- Animals notice a Kerbal on foot, sooner one that runs, and let one who stands still be.
- Animals watch hunters that are too slow to catch them. They stare at something that comes near and stays, then feed again and look
  up at it in turns.
- Swimmers never stand still in the water. They glide round what they watch.
- A herd no longer moves in step: heads go up one after the other.
- Herds of different kinds on one meadow walk round each other, no longer through.
- Grazing animals stay in one spot longer, and those far off graze too.
- Herds eat their feeding grounds down in turns. With Parallax Continued its grass is bitten short there and grows back in weeks.
- Many species are missing from some regions of their biome. Within 60 km of the Space Center all of them live.
- With Parallax, "The Cold Ocean" and "Cold Shores" have animals.

### Craft and photos
- A rover or a landing craft pushes animals aside, and kills them over 10 m/s. Bird strikes go by each bird's own size and weight.
- Animals can be seen from the air: up to 5 km above the ground, the giants from 10 km. A plane high above no longer scares them.
- A parked craft and a Kerbal standing still no longer scare birds and fish.
- New photo moments: a duel, a hunter driven off, and "the only one". A hunt counts only while the hunter has prey in sight.
- A seated Kerbal with the digital camera can take photos through the craft's window.
- The Bestiary is a page of the Research and Development building, beside Technology and Archives. It has a page for each world with what you found on top, and a line about each species you photographed.
- The paw button in flight ("Find animals") starts with the nearest animals and shows the way to them. If a kind is not near, it finds the
  nearest herd within 40 km, or beyond that the nearest place it can live, and leads you there.
- "Find animals" says how used the animals are to your parked craft, and how many quiet days are left.
- The Bestiary has a hint under each photo moment you have not caught yet.
- The glowing surf counts in photos, not only the light round a craft or a swimmer.
- Photos by night are exposed longer, so there is something in them. Fish schools and glow algae, hard to photograph, bring more science.
- Photos on other worlds bring less science than in 1.1 (Duna 5 times Kerbin's, no longer 27): one landing could pay for a quarter of the tech tree.
- The Field Camera comes earlier in the tech tree (Space Exploration). A Kerbal's photo is sent or brought home by craft.

### Looks
- Six birds repaired, the Gyrewing with a new model. New animations for standing, landing and feeding.
- Thin fins, crests and wings are drawn from both sides (Veilfin and others).
- Animals far off move smoothly, and no longer smear with Scatterer's temporal anti-aliasing.
- Runners raise dust, swimmers and waders splash.
- Animals are lit like the ground they stand on, also with the Deferred mod, and glowing skin glows only in the dark.
- A variant's colour shows on fish schools and bird flocks too.
- Large scenes run faster and no longer stutter every second.
- Huge bird swarms cost the graphics card about a tenth of what they did, fish schools about a third.
- The mod's windows look like KSP's own dialogs, and themes for HUDReplacer (ZTheme and others) recolour them too.

### For creators
- The editor was made clear for a first visit: five numbered steps that show what is missing, one wide button for the next thing to
  do, the few settings that matter first, and an explanation behind every `?`.
- A variant of any of our fish can be a huge swarm. The sample bird has the repaired poses.
- The editor makes plants, gives animals sounds, and has controls for everything new above. "Config text" shows the animal's `.cfg`.
- Sounds come from your own `.ogg` or `.wav` files, or from 444 that come with the mod and are free to use and pass on. In the
  `.cfg` a call or a step can take several files, each with its own pitch, and picks one by chance, never the same twice running.
- The simpler versions of a model for further away look much closer to the full one: legs, claws and wings stay on and the texture stays
  in place. Small models keep more triangles where the loss would show. No dark lines along texture seams any more.
- `description` in a species file: a line for its card in the Bestiary.
- Species files: `groups`, `provinces`, `young`, `duels`, `lookout`, `gathering`, `eats`, `eatenBy`, `livesAt`, `trails`, `waterDepth`,
  `swimSpeed`, `draft`, `sinks`, `scavenger`, `maxCoast`, `seaFloor`, `unique`, `SOUND`, `migrationFlock`, `follows`, `breathes`. A flier with
  `diet = predator` hunts from the air.

### Fixed
- Migrating birds without a flock model of their own no longer write a warning to the log.
- The first start after an install measured every animal again.
- Birds jumped up or down by a metre between flapping and gliding, and snapped upright when lifting off a hillside.
- Two alert animals side by side pushed each other along.
- Lumenfin schools were lit from below, their backs dark.
- KSP Retooled: far animals and bitten plants were not drawn, and the download is a third as big as that of 1.1.0.
- Editor: the ground under the preview had the wrong size and speed, so good animations looked as if the feet slid.
- Editor: it said that nothing was missing when an animal's home didn't suit it, and "It lives on" ignored height, latitude and biome.
- Editor: "Use" beside an animation could set another action than the one in the preview. "Remove" for a pack asks first.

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
