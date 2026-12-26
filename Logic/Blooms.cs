using System;

namespace KerbinFauna.Logic
{
	/// <summary>When glow algae bloom. As real red tides: at one place in a block of the sea for some days, then nowhere in it for as long, then at
	/// another place there. Every block has its own beat, so some coast is always lit, and none always.</summary>
	public static class Blooms
	{
		public const double Every = 50, Days = 5;   // km from one block to the next (Gathering.Site finds the place); days a bloom lasts

		/// <summary>Which of its blooms a block has now (its place is drawn from this number), or -1; over: when that ends. lasts: s.</summary>
		public static int Now(int block, double ut, double lasts, out double over)
		{
			double t = ut / (2 * lasts) + new Random(block).NextDouble(); int n = (int)Math.Floor(t);
			over = ut + (n + 0.5 - t) * 2 * lasts;
			return over > ut ? n : -1;
		}
	}
}
