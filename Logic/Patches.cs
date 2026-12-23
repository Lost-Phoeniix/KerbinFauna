// Where a big land herd feeds: ten patches in its range, one after the other in a round, half a day to four days on each until it is eaten
// down, then on at a walk. Grass grows back while they are away (logistic). All of it follows from the time alone: nothing is saved, a year of
// warp costs what a frame does, and the herd is where it would have been. Smaller herds drift about as before: too few to leave a mark.
using System;

namespace KerbinFauna.Logic
{
	public sealed partial class Herd
	{
		const int Round = 10;
		const double KerbinDay = 21600, Regrowth = 0.08 / KerbinDay, EatenDown = 0.3;   // what is left of a patch when they leave it, 1: all the soil carries
		// each patch: where, and from when to when in the round the herd is there
		double[] patchX, patchY, patchFrom, patchTill; double round, roundAt;

		/// <summary>How many patches it feeds on by turns (0: it only drifts), and how wide each is (m).</summary>
		public int Lawns => patchX?.Length ?? 0;
		public double LawnRadius => spread;

		void Patches(int seed)
		{
			if (S.Medium != Medium.Land || S.Diet == Diet.Predator || Amphibious || A.Length < 20 || S.Range <= 0 || S.RangeSpeed <= 0 || S.WalkSpeed <= 0) return;
			var own = new Random(seed ^ 0x6a55);   // its own numbers: the herd's other random runs stay as tested
			patchX = new double[Round]; patchY = new double[Round]; patchFrom = new double[Round]; patchTill = new double[Round];
			for (int k = 0; k < Round; k++)
			{
				double r = S.Range * (0.35 + 0.55 * own.NextDouble()), t = 2 * Math.PI * (k + 0.6 * own.NextDouble()) / Round;   // round its range, so the ways between them repeat
				patchX[k] = r * Math.Cos(t); patchY[k] = r * Math.Sin(t);
			}
			// till it is eaten down: 0.4 kg/m² of grass, 2 % of its weight a day for an animal of 90 kg, bigger ones less
			double food = Math.PI * spread * spread * 0.4 * 0.6, eats = A.Length * 0.02 * S.Mass * Math.Pow(90 / Math.Max(S.Mass, 0.1), 0.25);
			double stay = Clamp(food / Math.Max(eats, 1e-3), 0.5, 4) * KerbinDay;
			for (int k = 0; k < Round; k++)
			{
				int next = (k + 1) % Round;
				patchFrom[k] = round; patchTill[k] = round += stay;
				round += 1.5 * Dist(patchX[next] - patchX[k], patchY[next] - patchY[k]) / (0.6 * S.WalkSpeed);   // 1.5: the middle of an eased move is that much faster
			}
			roundAt = own.NextDouble() * round;
		}

		// how far into the round, and which patch it is on or has just left
		double InRound(double t, out int k)
		{
			double u = (t + roundAt) % round; if (u < 0) u += round;
			for (k = Round - 1; k > 0 && patchFrom[k] > u; k--) { }
			return u;
		}

		void PatchAt(double t, out double x, out double y)
		{
			double u = InRound(t, out int k); int next = (k + 1) % Round;
			double on = u <= patchTill[k] ? 0 : (u - patchTill[k]) / ((k + 1 < Round ? patchFrom[next] : round) - patchTill[k]);
			on = on * on * (3 - 2 * on);
			x = patchX[k] + (patchX[next] - patchX[k]) * on; y = patchY[k] + (patchY[next] - patchY[k]) * on;
		}

		// the way from its patch to the next: the herd is stretched along it
		double Onward(double t) { InRound(t, out int k); int next = (k + 1) % Round; return Math.Atan2(patchY[next] - patchY[k], patchX[next] - patchX[k]); }

		static double Grown(double since) => 1 / (1 + (1 - EatenDown) / EatenDown * Math.Exp(-Regrowth * since));

		/// <summary>Patch k at time t: its middle, and what stands there (EatenDown to 1: untouched).</summary>
		public void Lawn(int k, double t, out double x, out double y, out double cover)
		{
			double u = InRound(t, out _), since = (u - patchTill[k] + round) % round, stay = patchTill[k] - patchFrom[k];
			x = patchX[k]; y = patchY[k];
			cover = u >= patchFrom[k] && u < patchTill[k] ? Grown(round - stay) + (EatenDown - Grown(round - stay)) * (u - patchFrom[k]) / stay : Grown(since);
		}
	}
}
