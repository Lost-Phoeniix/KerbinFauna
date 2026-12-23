using System;
using System.Collections.Generic;

namespace KerbinFauna.Logic
{
	/// <summary>Where thousands of a kind come together: at most one place in every block of `Every` km, in ground they like. It is many
	/// ordinary herds side by side, each with its own seed, so nothing else has to know of it.</summary>
	public sealed class Gathering
	{
		public int Min, Max; public double Every;   // animals; km

		/// <summary>"least, most, km" or null.</summary>
		public static Gathering Parse(string s)
		{
			double[] v = s == null ? null : Catalogue.Vec(s);
			return v != null && v.Length == 3 && v[0] >= 1 && v[1] >= v[0] && v[1] <= 5000 && v[2] >= 5 ? new Gathering { Min = (int)v[0], Max = (int)v[1], Every = v[2] } : null;
		}

		public double BlockDeg(double bodyRadius) => Every * 1000 / bodyRadius * (180 / Math.PI);

		/// <summary>The place in a block (its south-west corner is la, lo times BlockDeg), tried at a few spots; null: none there.</summary>
		public double[] Site(int seed, int la, int lo, double bodyRadius, Func<double, double, bool> good)
		{
			var rng = new Random(seed); double deg = BlockDeg(bodyRadius);
			if (rng.NextDouble() > Math.Cos((la + 0.5) * deg * Math.PI / 180)) return null;   // blocks get narrower towards the poles
			for (int i = 0; i < 24; i++)
			{
				double a = (la + rng.NextDouble()) * deg, o = (lo + rng.NextDouble()) * deg;
				if (good(a, o)) return new[] { a, o };
			}
			return null;
		}

		/// <summary>Its herds: east, north (m from the middle) and how many. Laid out like the seeds of a sunflower, as far apart as each needs.</summary>
		public List<KeyValuePair<double[], int>> Herds(int seed, double spread)
		{
			var rng = new Random(seed ^ 0x3ad1); var r = new List<KeyValuePair<double[], int>>();
			int left = rng.Next(Min, Max + 1); double turn = 2 * Math.PI * rng.NextDouble();
			for (int k = 0; left > 0; k++)
			{
				int n = Math.Min(left, rng.Next(150, 251)); left -= n;
				double far = 1.1 * spread * Math.Sqrt(k), t = turn + k * 2.39996;
				r.Add(new KeyValuePair<double[], int>(new[] { far * Math.Cos(t), far * Math.Sin(t) }, n));
			}
			return r;
		}
	}
}
