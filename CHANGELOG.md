# Changelog

## 1.2.0

- Creature editor: a button at the side of the main menu. Open a `.glb` model (Sketchfab, Blender), pick its animations, size and
  behaviour, watch it walk on moving ground at its real speed, and save it. It lives in the next flight, no restart needed.
- Animal packs: the editor builds any number of your creatures into one zip for SpaceDock and CKAN, with credits.
- Levels of detail, made automatically from any model: fewer triangles and animation frames the further away an animal is.
- For creators: `MODEL` takes `glb`, `offset`, `tint`, `hide`, `lods` and `CLIP` nodes; `ANIMATION` takes `measure = false`;
  species take `author`, `licence` and `source`.

## 1.1.0

- Hunters only charge from where they can still catch their prey. A spent one slows down, walks on and lies down.
- A killed animal leaves a body, and the hunters eat round it.
- c04, ditch_dog, needletail and zerx are fast enough to catch their prey.
- arma, c05, c07, dag and h03 are back, with working walks.
- cragbuck is gone for good.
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
