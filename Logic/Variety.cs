// Pure C#: how the animals of a herd differ in colour. Every one a little (shade and warmth, fixed per animal), and now and then
// one in a herd in its species' rare colouring: pale, dark, warm or cool. A tint multiplies the model's colour; its fourth number
// washes it out toward a light grey (the pale one). GPU swarms (fish schools, bird flocks) get their size and shade on the GPU
// (Shaders/Variety.cginc, the same ranges), and no rare one.
using System;

namespace KerbinFauna.Logic
{
	public static class Variety
	{
		public const double Shade = 0.07, Warmth = 0.04;   // the small shifts every animal has: brightness, red against blue

		/// <summary>One animal's small shift (seed: its herd and number; amount: its species' colour variation, 1 the usual): r, g, b factors and no wash.</summary>
		public static float[] Tint(int seed, double amount = 1)
		{
			var r = new Random(seed);
			double shade = 1 + amount * Shade * (2 * r.NextDouble() - 1), warm = amount * Warmth * (2 * r.NextDouble() - 1);
			return new[] { (float)(shade * (1 + warm)), (float)shade, (float)(shade * (1 - warm)), 0f };
		}

		public const double Sizes = 0.1;   // the most an animal is bigger or smaller than its kind's size (share)

		/// <summary>One animal's size against its kind's (seed: its herd and number), 0.9 to 1.1, most near 1.</summary>
		public static float Size(int seed)
		{
			var r = new Random(seed ^ 0x51e7);
			return (float)(1 + Sizes * (r.NextDouble() + r.NextDouble() - 1));
		}

		/// <summary>One plant's size against its kind's, 0.55 to 1.25; the first of a stand is a grown one.</summary>
		public static float PlantSize(int seed, bool first) => first ? 1f : (float)(0.55 + 0.7 * new Random(seed ^ 0x51e7).NextDouble());

		/// <summary>A young one's size against its kind's, 0.55 to 0.75.</summary>
		public static float YoungSize(int seed) => (float)(0.55 + 0.2 * new Random(seed ^ 0x4c1f).NextDouble());

		/// <summary>A swarm animal's size against its kind's, as the GPU works it out from its number (Shaders/Variety.cginc, KFSize).</summary>
		public static float SwarmSize(uint i) => (float)(1 + Sizes * (SwarmHash(i, 1) + SwarmHash(i, 2) - 1));

		static double SwarmHash(uint i, uint salt)
		{
			uint h = unchecked(i * 747796405u + salt * 2891336453u + 1u);
			h = unchecked(((h >> (int)((h >> 28) + 4u)) ^ h) * 277803737u);
			h = (h >> 22) ^ h;
			return h * (1.0 / 4294967296.0);
		}

		/// <summary>Which animal of a herd of `count` is the rare one, or -1: a herd has one with this chance.</summary>
		public static int Rare(int herdSeed, int count, double chance)
		{
			var r = new Random(herdSeed ^ 0x2a5f);
			return count > 0 && r.NextDouble() < chance ? r.Next(count) : -1;
		}

		public static readonly string[] RareNames = { "pale", "dark", "warm", "cool" };

		/// <summary>The species' rare colouring (the same for all of its kind): 0 pale, 1 dark, 2 warm, 3 cool.</summary>
		public static int RareKind(string species) => (Catalogue.Seed(species) & 0x7fffffff) % 4;

		public static float[] RareTint(string species)
		{
			switch (RareKind(species))
			{
				case 0: return new[] { 1f, 1f, 1f, 0.75f };
				case 1: return new[] { 0.32f, 0.3f, 0.3f, 0f };
				case 2: return new[] { 1.3f, 0.85f, 0.6f, 0f };
				default: return new[] { 0.65f, 0.85f, 1.3f, 0f };
			}
		}

		/// <summary>How much larger than life a far land animal is drawn, by its true size in pixels: the eye sees three times finer than the
		/// screen shows, so a herd that would be plain to a pilot is lost in the grass (the "smart scaling" of flight simulators). At most
		/// 2.5 times, nothing at 8 pixels or nearer than 150 m; its size on screen still only falls with distance.</summary>
		public static double Loom(double pixels, double metres) =>
			Math.Max(1, Math.Min(Math.Min(2.5, 0.5 + metres / 300), Math.Pow(8 / Math.Max(pixels, 1e-3), 0.6)));
	}
}
