// Public cross-mod API. Other mods (Unkerbal Things) bind to it by reflection, so neither mod needs the other installed.
// Keep every signature to KSP/Unity/System types only, and never change one: add new methods and bump Version instead.
using System;

namespace KerbinFauna
{
	public static class FaunaApi
	{
		public const int Version = 2;   // 2: Push, Hit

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

		/// <summary>A push on a craft part: impulse (N s, world) at a world point, applied in the next physics step.</summary>
		public static void Push(Part part, Vector3d impulse, Vector3d at)
		{
			if (part == null || part.Rigidbody == null || TimeWarp.fixedDeltaTime <= 0) return;
			part.AddForceAtPosition(impulse / TimeWarp.fixedDeltaTime, at);
		}

		/// <summary>Something of `kg` hits a part, meeting it at `meet` (m/s, its velocity against the part's): the part takes its momentum,
		/// and breaks when the hit carries more energy than the part survives hitting the ground at its crash tolerance. True: it broke.</summary>
		public static bool Hit(Part part, double kg, Vector3d meet, Vector3d at)
		{
			if (part == null) return false;
			double s = meet.magnitude;
			if (s <= 0) return false;
			Push(part, meet / s * Logic.Impact.Impulse(kg, s), at);
			if (!Logic.Impact.Breaks(kg, s, part.mass + part.GetResourceMass(), part.crashTolerance)) return false;
			UnityEngine.Debug.Log("[KerbinFauna] " + part.partInfo?.title + " broke: hit by " + kg.ToString("F1") + " kg at " + s.ToString("F1") + " m/s (" + (Logic.Impact.Energy(kg, s) / 1000).ToString("F1") + " kJ, it survives " + (Logic.Impact.Survives(part.mass + part.GetResourceMass(), part.crashTolerance) / 1000).ToString("F1") + " kJ)");
			part.explode();
			return true;
		}

		internal static void RaiseEaten(string species, string predator, Vector3d at)
		{
			try { Eaten?.Invoke(species, predator, at); }
			catch (Exception e) { UnityEngine.Debug.LogError("[KerbinFauna] Eaten handler failed: " + e.Message); }
		}
	}
}
