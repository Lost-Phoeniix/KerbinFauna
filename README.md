# Kerbin Fauna

Herds of alien animals on Kerbin's ground. A separate mod from Unkerbal Things: its own DLL, its own `GameData/KerbinFauna/`
folder, no reference to Unkerbal Things in either direction. Each runs without the other; with both installed, Unkerbal
Things' creatures can eat and scare the fauna.

Background, budgets and model sources: `work/kk/fauna-study.md` (outside this repo).

## Install layout

```
GameData/KerbinFauna/
  Plugins/KerbinFauna.dll
  settings.cfg            (from GameData/settings.cfg here)
  Species-Kerbin.cfg      (from GameData/Species-Kerbin.cfg here)
  fauna.bundle            (optional; without it every species is a grey placeholder capsule)
```

Build: `dotnet build KerbinFauna.csproj -c Release` (reads KSP's DLLs from the Steam folder or `KSP_ROOT`, like Unkerbal Things).
Offline tests: `cd tests; dotnet run -c Release`.

## How it works

| File | What |
|---|---|
| `Logic/Herd.cs` | Pure C#, no UnityEngine, tested offline. One herd in a flat frame (x east, y north, metres): graze, walk, flee as a herd, keep spacing, stay out of water or off cliffs (`Habitable`). Motion is physical: velocity is always along the heading, speed changes at most `accel`, turns at most `lateralAccel / speed`. |
| `FaunaWorld.cs` | Game side (`KSPAddon` Flight). Deterministic 1 km cells round the active craft: each cell holds at most one herd per species, the same one each visit (seed from the cell). Spawn at 2.5 km, despawn at 3.5 km, cap 400 animals. Ground from the PQS height, or the terrain collider within 300 m of the camera, 24 samples per frame. Draws each species in instanced batches on layer 15. Animals are never Parts or Vessels and have no colliders. Frozen and hidden in on-rails warp. Moving craft (> 3 m/s, or anything flying) scare herds. |
| `FaunaApi.cs` | The public cross-mod API (below). |
| `GameData/*.cfg` | Settings (`KERBIN_FAUNA_SETTINGS`) and species (`KERBIN_FAUNA_SPECIES`, config only, any mod can add one). |
| `tests/` | Offline checks of `Logic/Herd.cs` (12 checks). |

## Cross-mod API (`KerbinFauna.FaunaApi`, `Version = 1`)

Bind by reflection so neither mod needs the other; signatures use only KSP/Unity/System types and never change (new
methods bump `Version`).

| Member | What |
|---|---|
| `double EatWithin(CelestialBody body, Vector3d worldPos, double radius, string predator)` | Removes every animal within `radius`; returns the eaten mass (kg). The rest of each herd bolts. |
| `void Threaten(CelestialBody body, Vector3d worldPos, double radius, double seconds)` | Herds that feel it flee for `seconds`. |
| `bool FindNearest(CelestialBody body, Vector3d worldPos, double radius, out Vector3d at, out double massKg)` | Nearest living animal, for a predator that hunts. |
| `event Action<string, string, Vector3d> Eaten` | species, predator, where; for sounds or effects in other mods. |

Unkerbal Things binds it in `FaunaBridge.cs`; the Moho worm's eruption eats animals within 14 m and scares herds within
400 m (`faunaPrey` in its `settings.cfg`). A species placed on Moho or Eve by config is therefore prey for the worm.

## State and shortcuts

- Built and offline-tested only; **never run in KSP**, so the cost against the 1 ms main-thread budget is not measured.
- Placeholder capsules, no animation: the models (`work/kk/fauna-preview/*-alien`) are not exported to a bundle yet.
  A bundle prefab needs a `MeshFilter` + `MeshRenderer`, real size, feet at the pivot, facing +Z, and an instancing-capable material.
- Eaten animals are remembered for the flight scene only, not saved.
- Herds appear at 2.5 km in plain sight of a fast, low craft (small, but a pop).
- No birds, fish or swarm tier yet; no sounds.
