# Changelog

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
  there day and night and never land. `HABITAT` takes `minHeight` and `maxHeight`; the editor shows the heights as a graph.
- Editor: "Add to all biomes", and a list of everything the creature will be saved with, to check before saving.
- KSP Retooled: its own builds of the models for Windows, Linux and Mac. The close-up animals move there now, and fish schools and
  bird flocks run on DirectX 11 and 12, Vulkan and OpenGL (a Mac draws them as herds for now).
- How each model stands on its feet is measured once and kept (`measured.txt`, and `PluginData/measured.cfg` for your own creatures):
  the animals load in about 4 s at the first flight instead of 40.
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
- Settings page: Detail Low, Medium or High (half as many animals and fewer in full detail, or half as many again).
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
