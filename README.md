# Kerbin Fauna

Wild animals for Kerbal Space Program: herds that graze, hunters that stalk them, flocks of birds and schools of fish. 55 species of
animals and plants live on Kerbin, 22 more on Duna, Eve and Laythe. They sleep, watch your craft, run from it and get used to a quiet
base. On some coasts algae bloom for a few days: at night the breakers there glow, and so does the wake of a boat.
Photograph it all for science and fill the Bestiary. In the main menu a creature editor turns your own models into animals, and
planet packs can bring theirs.

Models, sounds and their licences: `CREDITS.md`. Making animals, packs and planets: `CREATORS.md`. Source and
fault reports: [github.com/Lost-Phoeniix/KerbinFauna](https://github.com/Lost-Phoeniix/KerbinFauna).

## Install

1. You need KSP 1.12 (made and tested on 1.12.5), or KSP Retooled. Fish schools and bird flocks need DirectX 11 in KSP 1.12, which
   is its default on Windows; on Linux, Mac or with `-force-glcore` they are drawn as ordinary herds. In KSP Retooled they also run
   on DirectX 12, Vulkan and OpenGL (tested on Windows); on a Mac (Metal) they are drawn as herds for now.
2. Unzip the release (about 70 MB) and copy its `GameData/KerbinFauna` folder into your KSP `GameData` folder.
3. Install Module Manager as well. Without it a Kerbal on foot can't use the digital camera; everything else works.
4. Good to have: Parallax Continued. Animals walk round its trees and rocks, birds roost in the trees, and herds eat its grass.

**Updating:** delete everything in the old `GameData/KerbinFauna` except the folder `PluginData` directly inside it, then copy the new one
over it. If you changed `settings.cfg`, note your changes first: the new file replaces it. Creatures you made are safe: they are in
folders of their own (`GameData/MyAnimals`).
**Removing:** delete `GameData/KerbinFauna`. Before that, take its wildlife cameras off your craft and the
Digital Cameras out of your Kerbals' inventories.
**Sharing:** free to use and share. The code is MIT; some models are non-commercial, so the mod as a whole is not for sale (`CREDITS.md`).

## Your first hour

1. No animals live within 1.5 km of the Space Center. In flight, the **paw button** in the toolbar opens "Find animals": it says where the
   nearest are and shows the way.
2. Go slowly and stop early: engines and moving craft scare them. Dawn and dusk are the best hours: the animals of the day and of the
   night are both up, and hunters go hunting.
3. **Photograph them for science** (Science and Career games). The cheapest way is the Digital Camera (Basic Science), carried in a Kerbal's inventory. On EVA,
   right-click the Kerbal and choose "Camera view". Two cameras for craft come later in the tech tree. Every species pays twice: once
   by a craft's camera, once by a Kerbal. Schools of fish count only from under water: a Kerbal photographs them through a submarine's window.
4. In Science and Career games the **Bestiary** tab in the Research and Development building shows what you have met and photographed.
5. **Settings:** Settings, Difficulty Options, "Kerbin Fauna": fewer animals, no sounds, no shadows, and which worlds have life.
6. Your own animal from a 3D model: the paw button at the edge of the **main menu**.

## What is in the folder

```
GameData/KerbinFauna/
  Plugins/KerbinFauna.dll
  settings.cfg
  Biomes/*.cfg               biome -> habitat tags for each world
  Sounds/                    each animal's calls, and 444 ready-made sounds
  Examples/                  code of an animal with a behaviour of its own
  Species/*.cfg              one file per creature
  fauna.bundle               the animals' models
  fauna-shaders-*.bundle     what KSP Retooled needs besides
  Models/                    the plants and the hornling
  Sample/                    models to practise with in the creature editor
  measured.txt               measured walking speeds, so that the first flight loads fast
  KerbinFauna.version        KSP-AVC version file
  FieldScience/              optional: the wildlife cameras and their science (delete it and the animals work as before);
                             the Kerbal's digital camera needs Module Manager (kfKerbalCamera.cfg patches the EVA Kerbals)
```
