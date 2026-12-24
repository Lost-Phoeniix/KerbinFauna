// Pure C#: mothers and young. In a herd of a kind that has them (`young`) some are small and follow the animal before them in the list: they
// feed and lie beside it, run at its flank as fast as she does (as calves of the plains do), and at dawn and dusk two of them chase each other. No hunter picks one, and none is without a
// mother for long: one that lost its own goes to the nearest adult.
using System;

namespace KerbinFauna.Logic
{
	public sealed partial class Herd
	{
		int[] mother; double[] sideOf;   // -1: grown up; where beside her it means to be (against her heading)
		int chaser = -1, chased = -1; double playTill, playTurn, playSide, swapped, playNext = double.NaN;

		public bool Young(int i) => mother != null && mother[i] >= 0;
		/// <summary>Whose young it is.</summary>
		public int Mother(int i) => mother[i];

		void Litter(int seed)
		{
			if (S.Young <= 0 || S.Medium != Medium.Land || S.Diet != Diet.Grazer || Amphibious || A.Length < 4) return;
			var own = new Random(seed ^ 0x7061);   // its own numbers: the herd's other random runs stay as tested
			mother = new int[A.Length]; sideOf = new double[A.Length];
			for (int i = 0; i < A.Length; i++)
			{
				mother[i] = -1; sideOf[i] = (own.Next(2) * 2 - 1) * (1 + 0.8 * own.NextDouble());
				// S.Young of all animals: of those that may be one (the one before it is grown up) so many more
				if (i == 0 || Young(i - 1) || A[i].Weak || A[i - 1].Weak || families != null && familyOf[i] != familyOf[i - 1] || own.NextDouble() > S.Young / Math.Max(1 - S.Young, 0.5)) continue;
				mother[i] = i - 1;
				A[i].X = A[i - 1].X + 1.2 * S.BodyLength * Math.Cos(sideOf[i]); A[i].Y = A[i - 1].Y + 1.2 * S.BodyLength * Math.Sin(sideOf[i]);
			}
		}

		bool Kin(int i, int j) => mother != null && (mother[i] == j || mother[j] == i);

		// once a second: the lost ones find another, and two may start to play
		void Nursery()
		{
			for (int i = 0; i < A.Length; i++)
			{
				if (!Young(i) || !A[i].Alive || A[mother[i]].Alive) continue;
				int to = -1; double near = double.MaxValue;
				for (int j = 0; j < A.Length; j++) { double d = Dist(A[j].X - A[i].X, A[j].Y - A[i].Y); if (A[j].Alive && !Young(j) && d < near) { near = d; to = j; } }
				if (to >= 0) mother[i] = to;
			}
			if (chaser >= 0)
			{
				if (Time > playTill || !AtPlay(chaser) || !AtPlay(chased)) { foreach (int i in new[] { chaser, chased }) if (A[i].Alive && A[i].State == AnimalState.Walk) A[i].Timer = 0; chaser = chased = -1; playNext = Time + 300; }
				else if (Time > playTurn) { int c = chaser; chaser = chased; chased = c; playTurn = Time + 5 + 5 * rng.NextDouble(); swapped = Time; Away(); }
				return;
			}
			if (double.IsNaN(playNext)) playNext = Time + 200 * rng.NextDouble();
			if (Time < playNext && !TestEager || !Awake || Daylight > 0.6 && !TestEager || ThreatTimer > 0 || Time < watchTill) return;
			for (int i = 0; i < A.Length; i++)
				for (int j = i + 1; j < A.Length; j++)
					if (Young(i) && Young(j) && AtPlay(i) && AtPlay(j) && A[mother[i]].State == AnimalState.Graze && A[mother[j]].State == AnimalState.Graze && Dist(A[i].X - A[j].X, A[i].Y - A[j].Y) < Math.Max(15, 8 * S.BodyLength))
					{
						chaser = i; chased = j; playTill = Time + 20 + 20 * rng.NextDouble(); playTurn = Time + 5 + 5 * rng.NextDouble();
						A[i].State = A[j].State = AnimalState.Walk; A[i].Scan = A[j].Scan = 0; Away(); return;
					}
			playNext = Time + 20;
		}
		// round its mother, the way that leads off from the other
		void Away()
		{
			ref Animal her = ref A[mother[chased]]; double x = A[chased].X - her.X, y = A[chased].Y - her.Y;
			playSide = x * (A[chaser].Y - her.Y) - y * (A[chaser].X - her.X) > 0 ? -1 : 1;
		}
		bool AtPlay(int i) => A[i].Alive && (A[i].State == AnimalState.Graze || A[i].State == AnimalState.Walk && !A[i].Settle);
		public bool Playing(int i) => chaser >= 0 && (i == chaser || i == chased);

		// a small one on its feet: true when it is under way to her (or at play), then the usual walk is left out
		bool Follow(int i, ref Animal a, ref double dx, ref double dy, ref double want)
		{
			ref Animal her = ref A[mother[i]];
			double L = S.BodyLength, away = Dist(her.X - a.X, her.Y - a.Y);
			if (a.State == AnimalState.Walk && Playing(i))
			{
				if (i == chaser && Time < swapped + 1.5) { dx = Math.Cos(a.Heading); dy = Math.Sin(a.Heading); want = a.Speed; return true; }   // it notices: the other is no longer behind it
				if (i == chased)
				{
					// in a ring round her, away from the other
					double t = Math.Atan2(a.Y - her.Y, a.X - her.X) + 0.6 * playSide;
					a.TargetX = her.X + 4 * L * Math.Cos(t); a.TargetY = her.Y + 4 * L * Math.Sin(t);
				}
				else { a.TargetX = A[chased].X - 1.3 * L * Math.Cos(A[chased].Heading); a.TargetY = A[chased].Y - 1.3 * L * Math.Sin(A[chased].Heading); }
				dx = a.TargetX - a.X; dy = a.TargetY - a.Y;
				if (!Fits(a.TargetX, a.TargetY)) { playTill = Time; return true; }
				want = Math.Min(0.5 * S.RunSpeed, Dist(dx, dy) * (i == chaser ? 1.5 : 1));
				if (i == chaser) want = Math.Min(want, Math.Max(0, Dist(A[chased].X - a.X, A[chased].Y - a.Y) - 1.5 * L) * 1.5);   // only as fast as it can still brake
				// in each other's way: they pass, both by the same hand
				ref Animal it = ref A[i == chaser ? chased : chaser]; double ox = it.X - a.X, oy = it.Y - a.Y, o = Dist(ox, oy), go = Dist(dx, dy);
				if (o < 3 * L && o > 1e-6 && go > 1e-6 && ox * dx + oy * dy > 0.3 * o * go) { double by = (3 - o / L) * go / o; dx += by * oy; dy -= by * ox; }
				return true;
			}
			bool lies = her.State == AnimalState.Rest || her.State == AnimalState.Walk && her.Settle;
			if (a.State == AnimalState.Rest) { if (lies && her.State == AnimalState.Rest && away > 2 * L) { a.State = AnimalState.Graze; a.Timer = 0; } if (!lies && Awake) a.Timer = Math.Min(a.Timer, 1 + 4 * (sideOf[i] - Math.Floor(sideOf[i]))); return false; }   // up soon after her
			if (a.State == AnimalState.Graze)
			{
				if (a.Timer > 0 && away < (lies ? 1.6 : 4) * L) return false;
				if (her.State != AnimalState.Graze && her.State != AnimalState.Walk && her.State != AnimalState.Rest) { a.Timer = Math.Max(a.Timer, 1); return false; }   // she stands alert
				a.State = AnimalState.Walk; a.Timer = 60; a.Settle = lies; a.ToFood = false;
			}
			else if (a.State != AnimalState.Walk) return false;
			a.Settle = lies;
			// beside where she goes, one after the other: straight to her side it would walk through her
			double at = her.Heading + sideOf[i], r = (lies ? 1 : 1.5) * L, x = her.X + r * Math.Cos(at), y = her.Y + r * Math.Sin(at);
			if (!Fits(x, y)) { x = her.X - r * Math.Cos(her.Heading); y = her.Y - r * Math.Sin(her.Heading); }
			a.TargetX = x; a.TargetY = y; dx = x - a.X; dy = y - a.Y; double d = Dist(dx, dy);
			want = Math.Min(away > 5 * L ? S.TrotSpeed : 1.15 * S.WalkSpeed, 0.6 * d + (d > 0.4 * L ? Math.Min(her.Speed, S.WalkSpeed) : 0));
			if (a.Timer <= 0 || d < (lies ? 0.25 : 0.4) * L && her.Speed < 0.1 * S.WalkSpeed)
			{
				want = 0;
				if (her.State == AnimalState.Rest) { a.State = AnimalState.Rest; a.Timer = 60 + 180 * rng.NextDouble(); a.Settle = false; }
				else if (!lies) { a.State = AnimalState.Graze; a.Timer = 8 + 20 * rng.NextDouble(); }
			}
			return true;
		}

		// in flight: at her side
		void AtFlank(int i, in Animal a, ref double dx, ref double dy)
		{
			ref Animal her = ref A[mother[i]]; double ox = her.X - a.X, oy = her.Y - a.Y, d = Dist(ox, oy);
			if (!her.Alive || Posts != null && Posts.Any(a.X, a.Y)) return;   // between rocks each finds its own way, like the others
			if (her.State == AnimalState.Flee) { dx += 1.5 * Math.Cos(her.Heading); dy += 1.5 * Math.Sin(her.Heading); }   // the way she runs
			if (d < 1.3 * S.BodyLength) return;
			double pull = Math.Min(2, (d / S.BodyLength - 1.3) * 0.7); dx += pull * ox / d; dy += pull * oy / d;
		}
	}
}
