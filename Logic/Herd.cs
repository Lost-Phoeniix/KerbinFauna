// Pure C# (no UnityEngine): one herd of ground animals in a flat local frame (x east, y north, metres), tested offline.
// Motion follows physical limits: speed changes at most `Accel`, turns at most `LateralAccel / speed` (no sliding, no snaps).
using System;

namespace KerbinFauna.Logic
{
	public sealed class SpeciesStats
	{
		public double WalkSpeed = 1.4, RunSpeed = 10, Accel = 5, LateralAccel = 6, PivotRate = 1.2;
		public double BodyLength = 2, FleeRadius = 120, Spread = 40, CalmAfter = 20;
	}

	public enum AnimalState { Graze, Walk, Flee }

	public struct Animal
	{
		public double X, Y, Speed, Heading;   // heading in radians, 0 = east, counter-clockwise
		public double TargetX, TargetY, Timer;
		public AnimalState State;
		public double Detour;   // flee heading along an edge; 9 = way is open, 10 = trapped
		public bool Alive;
	}

	public sealed class Herd
	{
		public readonly SpeciesStats S;
		public readonly Animal[] A;
		/// <summary>Game side: false where an animal must not go (sea, cliffs). Called rarely (new targets, once a second while fleeing).</summary>
		public Func<double, double, bool> Habitable = (x, y) => true;
		public double ThreatX, ThreatY, ThreatTimer;
		readonly Random rng;
		double centreX, centreY, checkTimer;

		public Herd(SpeciesStats s, int count, int seed)
		{
			S = s; rng = new Random(seed); A = new Animal[count];
			for (int i = 0; i < count; i++)
			{
				double r = s.Spread * Math.Sqrt(rng.NextDouble()), t = rng.NextDouble() * 2 * Math.PI;
				A[i] = new Animal { X = r * Math.Cos(t), Y = r * Math.Sin(t), Heading = rng.NextDouble() * 2 * Math.PI, Timer = rng.NextDouble() * 10, Detour = 9, Alive = true };
			}
		}

		public int AliveCount { get { int n = 0; foreach (var a in A) if (a.Alive) n++; return n; } }

		/// <summary>A threat at (x, y): an animal within max(FleeRadius, radius) alarms the whole herd, which runs until calm again.</summary>
		public void Threaten(double x, double y, double seconds, double radius = 0)
		{
			bool felt = false;
			double r = Math.Max(S.FleeRadius, radius);
			foreach (var a in A) if (a.Alive && Dist(a.X - x, a.Y - y) < r) felt = true;
			if (!felt) return;
			ThreatX = x; ThreatY = y; ThreatTimer = Math.Max(ThreatTimer, seconds);
			for (int i = 0; i < A.Length; i++) if (A[i].Alive && A[i].State != AnimalState.Flee) { A[i].State = AnimalState.Flee; A[i].Detour = 9; }
		}

		public void Step(double dt)
		{
			if (dt <= 0) return;
			ThreatTimer -= dt;
			double cx = 0, cy = 0; int n = 0;
			foreach (var a in A) if (a.Alive) { cx += a.X; cy += a.Y; n++; }
			if (n == 0) return;
			centreX = cx / n; centreY = cy / n;
			checkTimer -= dt;
			bool check = checkTimer <= 0;
			if (check) checkTimer = 1;
			for (int i = 0; i < A.Length; i++) if (A[i].Alive) Think(i, dt, check);
		}

		void Think(int i, double dt, bool check)
		{
			ref Animal a = ref A[i];
			double dx = 0, dy = 0, want = 0;
			a.Timer -= dt;
			switch (a.State)
			{
				case AnimalState.Graze:
					if (a.Timer <= 0) PickTarget(ref a);
					break;
				case AnimalState.Walk:
				{
					dx = a.TargetX - a.X; dy = a.TargetY - a.Y;
					double d = Dist(dx, dy);
					want = Math.Min(S.WalkSpeed, d * 0.5);   // slow down on arrival
					if (d < 1 || a.Timer <= 0) { a.State = AnimalState.Graze; a.Timer = 4 + rng.NextDouble() * 12; want = 0; }
					break;
				}
				case AnimalState.Flee:
				{
					dx = a.X - ThreatX; dy = a.Y - ThreatY;
					double d = Dist(dx, dy);
					want = S.RunSpeed;
					// keep together: run away from the threat, pulled a little towards the herd's centre
					dx = dx / Math.Max(d, 1e-6) + (centreX - a.X) / (S.Spread * 4);
					dy = dy / Math.Max(d, 1e-6) + (centreY - a.Y) / (S.Spread * 4);
					if (check)
					{
						// blocked in the flight direction (sea, cliff): run along the edge, whichever side is open, until the next check.
						// Look as far as a second of running so the edge is seen before it is reached.
						double f = Math.Atan2(dy, dx), look = Math.Max(10, a.Speed * 1.5);
						a.Detour = 9;   // 9 = open
						if (!Open(a, f, look))
							a.Detour = Open(a, f + Math.PI / 2, look) ? f + Math.PI / 2 : Open(a, f - Math.PI / 2, look) ? f - Math.PI / 2 : 10;   // 10 = trapped
					}
					if (a.Detour == 10) want = 0;
					else if (a.Detour != 9) { dx = Math.Cos(a.Detour); dy = Math.Sin(a.Detour); }
					if (ThreatTimer <= 0 && d > S.FleeRadius * 1.5) { a.State = AnimalState.Graze; a.Timer = S.CalmAfter * (0.5 + rng.NextDouble()); }
					break;
				}
			}
			Separate(i, ref dx, ref dy, ref want);
			Move(ref a, dx, dy, want, dt);
		}

		bool Open(in Animal a, double heading, double look) => Habitable(a.X + Math.Cos(heading) * look, a.Y + Math.Sin(heading) * look);

		void PickTarget(ref Animal a)
		{
			for (int k = 0; k < 4; k++)
			{
				double r = S.Spread * Math.Sqrt(rng.NextDouble()), t = rng.NextDouble() * 2 * Math.PI;
				double x = centreX + r * Math.Cos(t), y = centreY + r * Math.Sin(t);
				if (!Habitable(x, y)) continue;
				a.TargetX = x; a.TargetY = y; a.State = AnimalState.Walk; a.Timer = 60;
				return;
			}
			a.Timer = 5;   // nowhere to go: keep grazing
		}

		// neighbours closer than 1.2 body lengths push the animal away (and get it moving if it stood)
		void Separate(int i, ref double dx, ref double dy, ref double want)
		{
			double px = 0, py = 0, min = S.BodyLength * 1.2;
			for (int j = 0; j < A.Length; j++)
			{
				if (j == i || !A[j].Alive) continue;
				double ox = A[i].X - A[j].X, oy = A[i].Y - A[j].Y, d = Dist(ox, oy);
				if (d < min && d > 1e-6) { px += ox / d * (min - d) / min; py += oy / d * (min - d) / min; }
			}
			if (px == 0 && py == 0) return;
			double len = Dist(dx, dy);
			if (len > 1e-6) { dx /= len; dy /= len; }
			dx += px * 2; dy += py * 2;
			want = Math.Max(want, S.WalkSpeed * 0.6);
		}

		/// <summary>Physical step: velocity always along the heading; speed and heading change within the species' limits.</summary>
		void Move(ref Animal a, double dx, double dy, double want, double dt)
		{
			if (Dist(dx, dy) > 1e-6)
			{
				double diff = Wrap(Math.Atan2(dy, dx) - a.Heading);
				want *= Math.Max(0, Math.Cos(diff));   // brake into a hard turn
				double rate = Math.Min(S.PivotRate, S.LateralAccel / Math.Max(a.Speed, 1e-3));
				a.Heading = Wrap(a.Heading + Clamp(diff, -rate * dt, rate * dt));
			}
			else want = 0;
			a.Speed += Clamp(want - a.Speed, -S.Accel * dt, S.Accel * dt);
			a.X += Math.Cos(a.Heading) * a.Speed * dt;
			a.Y += Math.Sin(a.Heading) * a.Speed * dt;
		}

		public static double Dist(double x, double y) => Math.Sqrt(x * x + y * y);
		static double Clamp(double v, double lo, double hi) => v < lo ? lo : v > hi ? hi : v;
		static double Wrap(double a) { while (a > Math.PI) a -= 2 * Math.PI; while (a < -Math.PI) a += 2 * Math.PI; return a; }
	}
}
