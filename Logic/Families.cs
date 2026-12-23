// Families in a big land herd: each animal belongs to one of 2 to 9 for life (one in eight animals has none), each family has its own
// place in the herd with open ground between, feeds round it, moves on as one every few minutes, at times lies down for a while by day,
// and sleeps together. Real herds are clumps with gaps (horses: 3 m within a family, 39 m to the next; sleeping cattle likewise).
// Smaller herds are one family already.
using System;
using System.Collections.Generic;

namespace KerbinFauna.Logic
{
	public sealed partial class Herd
	{
		sealed class Family { public int From, To; public double X, Y, Until, Bedtime; public bool Lies, Outside; }   // animals From..To-1; place in the herd (1: its edge) till when; s after dusk it goes to bed

		const double Apart = 2;   // body lengths between two of a family while grazing, about
		Family[] families; int[] familyOf;   // null: too small a herd
		double tight;                        // the radius of the herd when it runs: closed up
		double dusk = double.NegativeInfinity; bool wasAwake = true;

		void Families()
		{
			tight = spread;
			if (S.Medium != Medium.Land || A.Length < 13) return;
			spread = Math.Max(S.Spread, S.BodyLength * 1.06 * Apart * Math.Sqrt(A.Length));
			var list = new List<Family>(); familyOf = new int[A.Length];
			for (int i = 0; i < A.Length; )
			{
				int n = Math.Min(A.Length - i, rng.NextDouble() < 0.4 ? 1 : rng.Next(2, 10));   // two families in five are one alone: one animal in eight
				for (int k = i; k < i + n; k++) familyOf[k] = list.Count;
				list.Add(new Family { From = i, To = i += n, Outside = list.Count % 12 == 7, Until = Time + 480 * rng.NextDouble(), Bedtime = 300 * rng.NextDouble(), Lies = rng.NextDouble() < 0.2 });
			}
			families = list.ToArray();
			for (int f = 0; f < families.Length; f++) Place(families[f], f);
		}

		// the emptiest of six places among the first `known` families: anywhere (a new herd), or a little way on
		void Place(Family f, int known)
		{
			double best = -1, fromX = f.X, fromY = f.Y;
			for (int k = 0; k < 6; k++)
			{
				double r = f.Outside ? 1.2 + 0.4 * rng.NextDouble() : Math.Sqrt(rng.NextDouble()), t = 2 * Math.PI * rng.NextDouble(), x = r * Math.Cos(t), y = r * Math.Sin(t), room = 9;
				if (known == families.Length) { double on = (0.25 + 0.35 * rng.NextDouble()) / Math.Max(Dist(x - fromX, y - fromY), 0.01); if (on < 1) { x = fromX + on * (x - fromX); y = fromY + on * (y - fromY); } }
				for (int j = 0; j < known; j++) if (families[j] != f) room = Math.Min(room, Dist(x - families[j].X, y - families[j].Y));
				if (room > best) { best = room; f.X = x; f.Y = y; }
			}
		}

		// where the family's place lies from the herd's middle; the herd is longer along `ang` than wide
		void PlaceOf(Family f, double ang, out double x, out double y)
		{
			double u = 1.45 * spread * f.X, v = 0.7 * spread * f.Y;
			x = u * Math.Cos(ang) - v * Math.Sin(ang); y = u * Math.Sin(ang) + v * Math.Cos(ang);
		}

		double RadiusOf(Family f) => S.BodyLength * Apart * 0.75 * Math.Sqrt(f.To - f.From);

		// no spot of its family's others within `room` m
		bool Elbow(Family f, int i, double x, double y, double room)
		{
			for (int j = f.From; j < f.To; j++)
				if (j != i && A[j].Alive && (Dist(x - A[j].X, y - A[j].Y) < room || A[j].State == AnimalState.Walk && Dist(x - A[j].TargetX, y - A[j].TargetY) < room)) return false;
			return true;
		}

		// the time for the family to move on (or to lie down where it is): all of it, within some seconds
		void MoveOn(Family f)
		{
			if (Time < f.Until) return;
			f.Until = Time + 180 + 300 * rng.NextDouble();
			f.Lies = !f.Lies && rng.NextDouble() < 0.25;
			if (!f.Lies) Place(f, families.Length);
			for (int j = f.From; j < f.To; j++) if (A[j].State == AnimalState.Graze) A[j].Timer = Math.Min(A[j].Timer, 10 * rng.NextDouble());
		}

		// how hard a fleeing one makes for the herd's middle: from beyond the running herd's radius harder and harder, or the far families never close up
		double Homeward(double d) => families == null || d <= tight ? d / (4 * tight) : Math.Min(1, 0.25 * d / tight + 0.5 * (d / tight - 1));
	}
}
