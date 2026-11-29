// Public cross-mod API. Other mods (Unkerbal Things) bind to it by reflection, so neither mod needs the other installed.
// Keep every signature to KSP/Unity/System types only, and never change one: add new methods and bump Version instead.
using System;

namespace KerbinFauna
{
	public static class FaunaApi
	{
		public const int Version = 1;

		/// <summary>Raised when a predator from any mod eats an animal: species name, predator name, world position.</summary>
		public static event Action<string, string, Vector3d> Eaten;

		/// <summary>A predator takes every animal within `radius` m of `worldPos`. Returns the eaten mass in kg (0 if none).</summary>
		public static double EatWithin(CelestialBody body, Vector3d worldPos, double radius, string predator)
		{
			return FaunaWorld.Instance != null ? FaunaWorld.Instance.EatWithin(body, worldPos, radius, predator) : 0;
		}

		/// <summary>Something frightening at `worldPos`: herds that feel it within their flee radius run for `seconds`.</summary>
		public static void Threaten(CelestialBody body, Vector3d worldPos, double radius, double seconds)
		{
			if (FaunaWorld.Instance != null) FaunaWorld.Instance.Threaten(body, worldPos, radius, seconds);
		}

		/// <summary>The nearest living animal within `radius` m, for a predator that hunts.</summary>
		public static bool FindNearest(CelestialBody body, Vector3d worldPos, double radius, out Vector3d at, out double massKg)
		{
			at = Vector3d.zero; massKg = 0;
			return FaunaWorld.Instance != null && FaunaWorld.Instance.FindNearest(body, worldPos, radius, out at, out massKg);
		}

		internal static void RaiseEaten(string species, string predator, Vector3d at)
		{
			try { Eaten?.Invoke(species, predator, at); }
			catch (Exception e) { UnityEngine.Debug.LogError("[KerbinFauna] Eaten handler failed: " + e.Message); }
		}
	}
}
