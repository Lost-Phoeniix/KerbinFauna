// Pure C#: what a few of a herd do while the others go on: two measure each other (a duel), one stands guard on the highest ground near,
// one goes to look at a craft they have got used to,
// and the birds of a flock drive off a hunter that has come down low.
using System;

namespace KerbinFauna.Logic
{
	public sealed partial class Herd
	{
		/// <summary>Game side: how big animal i is among its kind (Variety.Size). The bigger one wins a duel, mostly.</summary>
		public Func<int, double> Size = i => 1;
		/// <summary>Moved by the graphics card (a GPU flock): these birds do not mob.</summary>
		public bool Swarm;
		internal bool TestEager;   // the game test does not wait for chance

		// ---- a duel: they stand head to head, walk side by side the longer the more alike they are, stand again; one gives in and trots off ----

		const double Apart2 = 1.3;   // lengths between them: over what makes neighbours step apart (Separate), so horns never go through a head
		int one = -1, two = -1, loser, act;                  // the two; what they are at: 0 coming together, 1 head to head, 2 side by side, 3 head to head again, 4 it is decided
		double actTill, midX, midY, way, side, duelNext = double.NaN;   // way: from one to two; side: where they walk together

		public int Rival(int i) => i == one ? two : one;
		public bool Duelling(int i) => one >= 0 && act < 4 && (i == one || i == two);

		void Duels()
		{
			if (one >= 0)
			{
				if (!A[one].Alive || !A[two].Alive || A[one].State != AnimalState.Walk || A[two].State != AnimalState.Walk) End();   // scared, or shot: over at once
				else if (Time > actTill) Next();
				return;
			}
			if (double.IsNaN(duelNext)) duelNext = Time + 300 * rng.NextDouble();
			if (Time < duelNext && !TestEager || !Awake || ThreatTimer > 0 || Time < watchTill) return;
			// in a herd of 50 one every five minutes (in a small one every quarter of an hour), three times as many at dawn and dusk
			if (!TestEager && rng.NextDouble() > Math.Max(alive, 15) / 50.0 / 300 * (Daylight < 0.6 ? 3 : 1)) return;
			int i = -1, j = -1; double near = 4 * S.BodyLength;
			for (int k = 0; k < 10 && i < 0; k++) { int c = rng.Next(A.Length); if (Free(c)) i = c; }
			if (i < 0) return;
			for (int k = 0; k < A.Length; k++) { double d = Dist(A[k].X - A[i].X, A[k].Y - A[i].Y); if (k != i && d < near && d > Apart2 * S.BodyLength && Free(k)) { near = d; j = k; } }
			if (j < 0) return;
			midX = (A[i].X + A[j].X) / 2; midY = (A[i].Y + A[j].Y) / 2; way = Math.Atan2(A[j].Y - A[i].Y, A[j].X - A[i].X);
			for (int k = -1; k <= 1; k++) if (!Fits(midX + k * S.BodyLength * Math.Cos(way), midY + k * S.BodyLength * Math.Sin(way))) return;
			one = i; two = j; act = 0; actTill = Time + 10 + 2 * S.BodyLength / S.WalkSpeed;
			A[i].State = A[j].State = AnimalState.Walk; A[i].Scan = A[j].Scan = 0;
			double more = Size(i) - Size(j); loser = rng.NextDouble() < 1 / (1 + Math.Exp(-more / 0.02)) ? j : i;
		}

		bool Free(int i) => A[i].Alive && !A[i].Weak && !Young(i) && A[i].State == AnimalState.Graze && i != guard && i != curious && Room(A[i].X, A[i].Y);
		bool Fits(double x, double y) => Habitable(x, y) && Room(x, y);

		void Next()
		{
			double alike = Math.Abs(Size(one) - Size(two));
			switch (act)
			{
				case 0: End(); return;   // they never got there
				case 1:
					// the smaller often gives in at once
					if (rng.NextDouble() < 1 / (1 + Math.Exp((0.03 - alike) / 0.02))) { loser = Size(one) < Size(two) ? one : two; act = 4; break; }
					act = 2; side = way + Math.PI / 2;
					double on = 5 * S.BodyLength; if (!Fits(midX + on * Math.Cos(side), midY + on * Math.Sin(side))) side += Math.PI;
					actTill = Time + 6 + 14 * Math.Max(0, 1 - alike / 0.1);
					return;
				case 2: act = 3; actTill = Time + 6; midX = (A[one].X + A[two].X) / 2; midY = (A[one].Y + A[two].Y) / 2; return;
				case 3: act = 4; break;
				default: End(); return;
			}
			actTill = Time + 5;
			int winner = loser == one ? two : one; double off = Math.Atan2(A[loser].Y - A[winner].Y, A[loser].X - A[winner].X);
			// off it goes, where there is room for it
			for (int k = 0; k < 6; k++, off += (k % 2 == 0 ? -1 : 1) * 0.4 * k)
			{
				A[loser].TargetX = A[loser].X + 10 * S.BodyLength * Math.Cos(off); A[loser].TargetY = A[loser].Y + 10 * S.BodyLength * Math.Sin(off);
				if (Fits(A[loser].TargetX, A[loser].TargetY)) break;
			}
		}

		void End()
		{
			foreach (int i in new[] { one, two })
				if (act == 4 && i == loser && A[i].Alive && A[i].State == AnimalState.Walk) A[i].Timer = 10;   // walks out of its trot
				else if (A[i].Alive && A[i].State == AnimalState.Walk) { A[i].State = AnimalState.Graze; A[i].Timer = 2 + 4 * rng.NextDouble(); }
			one = two = -1; duelNext = Time + 60;
		}

		void Duel(int i, ref Animal a, ref double dx, ref double dy, ref double want)
		{
			int o = i == one ? two : one; double sign = i == one ? -1 : 1, fx = A[o].X - a.X, fy = A[o].Y - a.Y;
			if (act == 0)
			{
				a.TargetX = midX + sign * Apart2 / 2 * S.BodyLength * Math.Cos(way); a.TargetY = midY + sign * Apart2 / 2 * S.BodyLength * Math.Sin(way);
				dx = a.TargetX - a.X; dy = a.TargetY - a.Y;
				double d = Dist(dx, dy);
				if (d > 0.15 * S.BodyLength && Dist(fx, fy) > Apart2 * S.BodyLength) { want = Math.Min(S.WalkSpeed, Math.Max(0.3 * S.WalkSpeed, d * 0.8)); return; }
				dx = fx; dy = fy;
				if (i == one && A[o].Speed < 0.1 && a.Speed < 0.1 && Facing(a, fx, fy) && Facing(A[o], -fx, -fy)) { act = 1; actTill = Time + 6; way = Math.Atan2(fy, fx); midX = (a.X + A[o].X) / 2; midY = (a.Y + A[o].Y) / 2; }
			}
			else if (act == 2)
			{
				// stiffly side by side: the one ahead waits, each keeps to its own line
				double cx = Math.Cos(side), cy = Math.Sin(side), ahead = -(fx * cx + fy * cy) / S.BodyLength, off = (a.X - midX) * Math.Cos(way) + (a.Y - midY) * Math.Sin(way) - sign * Apart2 / 2 * S.BodyLength;
				dx = cx - 0.5 * off / S.BodyLength * Math.Cos(way); dy = cy - 0.5 * off / S.BodyLength * Math.Sin(way);
				a.TargetX = a.X + 3 * S.BodyLength * cx; a.TargetY = a.Y + 3 * S.BodyLength * cy;
				want = Fits(a.X + 2 * S.BodyLength * cx, a.Y + 2 * S.BodyLength * cy) ? 0.8 * S.WalkSpeed * Clamp(1 - ahead, 0.5, 1.25) : 0;
				if (want == 0) actTill = Math.Min(actTill, Time);
				if (Math.Abs(Wrap(side - a.Heading)) > 0.4) want = 0;   // turns first: walking the turn brought them together
			}
			else if (act == 4 && i == loser)
			{
				dx = a.TargetX - a.X; dy = a.TargetY - a.Y; want = S.TrotSpeed;
			}
			else { dx = fx; dy = fy; a.TargetX = a.X; a.TargetY = a.Y; }   // stands and looks at the other
		}

		static bool Facing(in Animal a, double dx, double dy) => Math.Abs(Wrap(Math.Atan2(dy, dx) - a.Heading)) < 0.2;

		// ---- a guard: one of the herd stands on the highest ground near for some minutes, then another goes ----

		int guard = -1, lastGuard = -1; double guardTill, guardNext = double.NaN, postX, postY, look;

		/// <summary>One stands guard: the others look up half as often.</summary>
		public bool Guarded => guard >= 0 && Dist(A[guard].X - postX, A[guard].Y - postY) < S.BodyLength;
		public int Guard => guard;

		void Guards()
		{
			if (guard >= 0)
			{
				bool there = A[guard].Alive && A[guard].State == AnimalState.Walk;
				if (there && Awake && Time < guardTill && Dist(postX - centreX, postY - centreY) < 2.5 * spread) return;
				if (there) { A[guard].State = AnimalState.Graze; A[guard].Timer = 0; }
				guard = -1; guardNext = Time + 5 + 15 * rng.NextDouble(); return;
			}
			if (double.IsNaN(guardNext)) guardNext = Time + 60 * rng.NextDouble();
			if (Time < guardNext && !TestEager || Height == null || !Awake || alive < 5 || ThreatTimer > 0 || Time < watchTill) return;
			double best = Height(centreX, centreY) + 0.5, r0 = Math.Min(1.5 * spread, 60); bool found = false;   // at least half a metre up
			for (int k = 0; k < 12; k++)
			{
				double r = r0 * Math.Sqrt(rng.NextDouble()), t = rng.NextDouble() * 2 * Math.PI, x = centreX + r * Math.Cos(t), y = centreY + r * Math.Sin(t), h = Height(x, y);
				if (h > best && Fits(x, y)) { best = h; postX = x; postY = y; found = true; }
			}
			double near = double.MaxValue; int who = -1;
			if (found) for (int i = 0; i < A.Length; i++) { double d = Dist(A[i].X - postX, A[i].Y - postY); if (i != lastGuard && d < near && Free(i) && !Duelling(i)) { near = d; who = i; } }
			if (who < 0) { guardNext = Time + 120; return; }
			guard = lastGuard = who; A[who].State = AnimalState.Walk; A[who].Scan = 0; A[who].Settle = A[who].ToFood = false; look = rng.NextDouble() * 6.28;
			guardTill = Time + near / S.WalkSpeed + 180 + 180 * rng.NextDouble();
		}

		void StandGuard(ref Animal a, double dt, ref double dx, ref double dy, ref double want)
		{
			a.TargetX = postX; a.TargetY = postY; dx = postX - a.X; dy = postY - a.Y;
			double d = Dist(dx, dy);
			if (d > 0.5 * S.BodyLength) { want = Math.Max(0.3 * S.WalkSpeed, Math.Min(S.WalkSpeed, d * 0.5)); return; }
			if (rng.NextDouble() < dt / 20) look += (rng.NextDouble() - 0.5) * 3;   // now and then another way
			dx = Math.Cos(look); dy = Math.Sin(look);
		}

		/// <summary>Duels and guards, young ones too, once a second (land herds that have them).</summary>
		void Company() { if (mother != null) Nursery(); if (S.Duels) Duels(); if (S.Lookout) Guards(); if (curious >= 0 || ThingKnown > 0) Visits(); }

		// ---- a curious one: a quiet craft they know (Habituation) is looked at from ever nearer, at last from beside it; the boldest go, always the same ones ----

		/// <summary>Game side: a craft down and quiet, or a kerbal standing still, in the herd's frame; how far its hull reaches; how well they know it, 0 to 1 (0: there is none).</summary>
		public double ThingX, ThingY, ThingWide, ThingKnown;
		public const double ThingReach = 200;   // m from the hull
		static readonly double[] stops = { 45, 25, 12 };   // m from the hull it stands and looks
		int curious = -1, stage; double visitNext = double.NaN, lookTill, backTo, visitEnd;
		public int Curious => curious;
		/// <summary>0 to 1, fixed for each of a herd.</summary>
		public static double Bold(int i) { double v = Math.Sin(i * 12.9898 + 4.1) * 43758.5453; return v - Math.Floor(v); }
		double FromThing(in Animal a) => Dist(ThingX - a.X, ThingY - a.Y) - ThingWide;

		void Visits()
		{
			if (curious >= 0)
			{
				bool there = A[curious].Alive && A[curious].State == AnimalState.Walk;
				if (there && Awake && ThingKnown > 0 && Time < visitEnd) return;
				if (there) { A[curious].State = AnimalState.Graze; A[curious].Timer = 2; }
				EndVisit(); return;
			}
			if (double.IsNaN(visitNext)) visitNext = Time + 120 * rng.NextDouble();
			if (Time < visitNext && !TestEager || ThingKnown < 0.1 || Amphibious || !Awake || ThreatTimer > 0 || Time < watchTill) return;
			int who = -1; double bold = 1 - 0.9 * ThingKnown;   // on the first day only the boldest of ten, at last anyone
			for (int i = 0; i < A.Length; i++) if (Bold(i) > bold && Free(i) && !Duelling(i) && FromThing(A[i]) < ThingReach) { who = i; bold = Bold(i); }
			visitNext = Time + 60; if (who < 0) return;
			curious = who; stage = 0; while (stage < stops.Length && FromThing(A[who]) < stops[stage]) stage++;
			lookTill = backTo = 0; visitEnd = Time + 300; A[who].State = AnimalState.Walk; A[who].Scan = 0; A[who].Settle = A[who].ToFood = false;
		}
		void EndVisit() { curious = -1; visitNext = Time + 300 + 600 * rng.NextDouble(); }

		void Visit(int i, ref Animal a, ref double dx, ref double dy, ref double want)
		{
			double d = FromThing(a); dx = ThingX - a.X; dy = ThingY - a.Y; a.TargetX = ThingX; a.TargetY = ThingY;
			if (backTo > 0)   // lost its nerve: some lengths back, then it looks again
			{
				if (d < backTo && Habitable(a.X - dx * 0.1, a.Y - dy * 0.1)) { a.TargetX = a.X - dx; a.TargetY = a.Y - dy; dx = -dx; dy = -dy; want = S.TrotSpeed; return; }
				backTo = 0; lookTill = Time + 3 + 5 * rng.NextDouble();
			}
			if (Time < lookTill) return;
			if (!Open(a, Math.Atan2(dy, dx), S.BodyLength + 2)) { visitEnd = 0; return; }   // water or a cliff between: no way there
			if (stage < stops.Length)
			{
				if (d > stops[stage]) { want = S.WalkSpeed; return; }
				stage++; lookTill = Time + 4 + 10 * rng.NextDouble();
				if (rng.NextDouble() < 0.5 * (1 - Bold(i)) + 0.3 * (1 - ThingKnown)) { backTo = d + 4 * S.BodyLength + 5; stage = Math.Max(0, stage - 2); }
				return;
			}
			// beside it: as near as its body gets, where it puts its head down; then its own ways again
			double hull = Posts != null && ThingWide > 0.5 ? Posts.ToHull(a.X, a.Y) : double.MaxValue;   // a kerbal has no posts
			if (hull == double.MaxValue) hull = d;
			if (hull > 0.7 * S.BodyLength + 0.3) { want = Math.Max(0.4 * S.WalkSpeed, Math.Min(S.WalkSpeed, 0.4 * hull)); return; }
			a.State = AnimalState.Graze; a.Timer = 6 + 12 * rng.NextDouble(); a.Scan = 0; EndVisit(); Visited++;
		}
		public int Visited;

		// ---- mobbing: birds fly up behind a hunter that is low, one after the other dives at its back, till it leaves ----

		double mobTill = double.NegativeInfinity, mobSeen, mobX, mobY, mobZ, mobHeading, mobSpeed, mobRest = double.NegativeInfinity; int mobbers; int[] mob;

		public bool Mobbing => Time < mobTill;

		/// <summary>A hunter of the air flies at (x, y, z), told twice a second. True: this flock is at it, or goes for it now.</summary>
		public bool Mob(double x, double y, double z, double heading, double speed)
		{
			if (!Mobbing)
			{
				if (Swarm || Time < mobRest && !TestEager || !Awake || alive < 5 || ThreatTimer > 0 || z > 45 || Dist(x - centreX, y - centreY) > 200) return false;
				mobRest = Time + 600;   // one chance in two each time they meet
				if (rng.NextDouble() < 0.5 && !TestEager) return false;
				mobbers = Math.Min(3 + rng.Next(6), alive); mobTill = Time + 60 + 60 * rng.NextDouble();
				if (mob == null) mob = new int[A.Length];
				for (int i = 0; i < mob.Length; i++) mob[i] = -1;
				for (int k = 0; k < mobbers; k++)   // the nearest
				{
					int who = -1; double near = double.MaxValue;
					for (int i = 0; i < A.Length; i++) { double d = Dist(A[i].X - x, A[i].Y - y); if (A[i].Alive && mob[i] < 0 && d < near) { near = d; who = i; } }
					if (who < 0) break;   // one died since they were counted
					mob[who] = k; if (A[who].State != AnimalState.Fly) A[who].Timer = k * 0.4; A[who].State = AnimalState.Fly; A[who].Settle = false;
				}
			}
			mobX = x; mobY = y; mobZ = z; mobHeading = heading; mobSpeed = speed; mobSeen = Time;
			return true;
		}

		/// <summary>Birds have driven this hunter off: it leaves, 800 m on, and hunts again later.</summary>
		public void DrivenOff(double fromX, double fromY)
		{
			if (Hunger < 600) Hunger = 600;
			double t = Math.Atan2(centreY - fromY, centreX - fromX);
			GroupX = centreX + 800 * Math.Cos(t); GroupY = centreY + 800 * Math.Sin(t); groupLands = false;
		}

		void MobStep(double dt)
		{
			if (!Mobbing) return;
			mobX += Math.Cos(mobHeading) * mobSpeed * dt; mobY += Math.Sin(mobHeading) * mobSpeed * dt;
			AnchorAt(Time, out double ax, out double ay);
			if (Time - mobSeen < 2 && Dist(mobX - ax, mobY - ay) < 800 + S.Range) return;   // it stooped (they scatter), or is out of their valley
			mobTill = Time; groupLands = true;   // back to the others, or down where they left
		}

		public bool AtHunter(int i) => Mobbing && mob[i] >= 0 && A[i].State == AnimalState.Fly;

		void FlyAt(ref Animal a, int k, ref double dx, ref double dy, ref double want, ref double z)
		{
			// above and behind it, spread out; every 3 s the next one dives to 2 m over its back and pulls up again
			double turn = Time / 3, dive = (int)turn % mobbers == k ? Math.Sin(Math.PI * (turn - Math.Floor(turn))) : 0;
			double behind = (5 + 3 * (k / 3)) * (1 - 0.7 * dive), aside = 4 * (k % 3 - 1) * (1 - dive), c = Math.Cos(mobHeading), s = Math.Sin(mobHeading);
			double ex = mobX - behind * c - aside * s - a.X, ey = mobY - behind * s + aside * c - a.Y;
			z = mobZ + 2 + (4 + k % 3) * (1 - dive);
			dx = ex + 6 * c; dy = ey + 6 * s;   // on its course, easing onto the place
			want = Clamp(mobSpeed + 0.5 * (ex * c + ey * s), S.MinFlySpeed, S.RunSpeed);
			if (Dist(ex, ey) > 30) want = S.RunSpeed;
		}
	}
}
