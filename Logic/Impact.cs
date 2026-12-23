// Pure C#: what an animal hitting a craft part does to it. One physical rule for bird strikes, pack creatures that
// push or ram (pushesCraft, ramsBoats), and pack makers' own animals: the part takes the animal's momentum against it, and breaks when the hit carries more energy than the part survives
// hitting the ground at its own crash tolerance.
using System;

namespace KerbinFauna.Logic
{
	public static class Impact
	{
		public const double StrikeSpeed = 20;    // m/s: slower than this a bird and a craft only brush (it gets out of the way)
		public const double Grip = 0.6;          // how much of its weight an animal can push with (its feet's friction)

		/// <summary>Momentum it gives the part (N s): its mass times the speed they meet at.</summary>
		public static double Impulse(double animalKg, double meetSpeed) => animalKg * meetSpeed;

		/// <summary>The hit's energy (J).</summary>
		public static double Energy(double animalKg, double meetSpeed) => 0.5 * animalKg * meetSpeed * meetSpeed;

		// a land animal hit by a craft: both go on at one speed (they don't bounce). It dies when that changes its own speed by more than
		// this: a rover at 40 km/h kills a strider, and only nudges what outweighs it many times
		public const double Deadly = 10;   // m/s
		/// <summary>How much the animal's own speed changes when a craft (kg) runs into it, closing at this speed (m/s).</summary>
		public static double Kick(double animalKg, double craftKg, double closing) => closing * craftKg / (craftKg + animalKg);

		/// <summary>What a part survives (J): itself hitting the ground at its crash tolerance. KSP part masses are in tonnes.</summary>
		public static double Survives(double partTonnes, double crashTolerance) => 0.5 * partTonnes * 1000 * crashTolerance * crashTolerance;

		public static bool Breaks(double animalKg, double meetSpeed, double partTonnes, double crashTolerance) =>
			Energy(animalKg, meetSpeed) > Survives(partTonnes, crashTolerance);

		/// <summary>The steady push of an animal leaning into a craft (N): what its feet can hold on the ground.</summary>
		public static double Push(double animalKg, double gravity) => Grip * animalKg * gravity;
	}
}
