// Pure C# (no UnityEngine): one herd, flock or school in a flat local frame (x east, y north, metres), tested offline.
// Motion follows physical limits: velocity along the heading; speed changes at most `Accel`; the turn rate itself changes at most
// `YawAccel` (an animal can't flip from turning left to right), never exceeds `PivotRate`, and speed x turn rate stays within
// `LateralAccel` (a fast animal turns in a wide arc). Height changes at most `ClimbRate`, vertical speed at most `Accel`.
// Fliers can't stay airborne below `MinFlySpeed` (except right at the ground: take-off, landing flare). Sprinting burns stamina.
// Z is height above the ground for land and air animals, and height relative to the water surface (negative) for swimmers.
using System;
using System.Collections.Generic;

namespace KerbinFauna.Logic
{
	public enum Medium { Land, Air, Water }
	public enum Flight { Sometimes, Always }

	public sealed class SpeciesStats
	{
		public Diet Diet = Diet.Grazer;
		public Activity Activity = Activity.Day;
		public Medium Medium = Medium.Land;
		public Flight Flight = Flight.Sometimes;         // air: walks and feeds on the ground, flies to move or flee; Always: airborne while awake
		public double WalkSpeed = 1.4, TrotSpeed = 4.5, RunSpeed = 10, StalkSpeed = 1, Accel = 5, LateralAccel = 6, PivotRate = 1.2, YawAccel = 3;
		public double BodyLength = 2, BodyWidth = 0.5, Mass = 100, FleeRadius = 120, AlertRadius = 240, Spread = 40, CalmAfter = 20;
		public SpeciesStats Within(double range) { var s = (SpeciesStats)MemberwiseClone(); s.Range = range; s.RangeSpeed = 0; return s; }   // the same kind, kept near its spot
		/// <summary>The same kind under another pull (Kerbin's = 1) and in other air (sea-level Kerbin's = 1; 0: none). On its feet: grip grows with the
		/// weight, so it speeds up and corners with g, and walks and runs with its root (the same Froude number: the legs swing like pendulums). In
		/// the air: every speed with the root of g over the air's density (lift carries the weight), climbing the other way round.</summary>
		public SpeciesStats On(double g, double air)
		{
			var s = (SpeciesStats)MemberwiseClone();
			if (Medium == Medium.Water) return s;   // it floats
			double feet = Bound(Math.Sqrt(g)), wings = air > 0 ? Bound(Math.Sqrt(g / air)) : 1, fast = Medium == Medium.Air ? wings : feet;
			g = Math.Max(0.1, Math.Min(4, g));
			s.WalkSpeed *= feet; s.StalkSpeed *= feet; s.TrotSpeed *= fast; s.RunSpeed *= fast; s.Accel *= g; s.LateralAccel *= g; s.YawAccel *= g; s.PivotRate *= feet;
			s.FlySpeed *= wings; s.MinFlySpeed *= wings; s.ClimbRate /= wings;
			return s;
		}
		static double Bound(double x) => Math.Max(0.4, Math.Min(2.5, x));
		public double Range = 300, RangeSpeed = 0.05;    // m the grazing area wanders, and how fast (m/s)
		public double Endurance = 40, Recovery = 120;    // s of full sprint, s to recover from empty
		public double Vigilance = 0.3;                   // share of grazing time a lone animal spends head-up; shared out in a herd
		public double Cohesion = 0.5;                    // 0..1: how much a fleeing animal runs with the others rather than its own way
		public double EscapeUphill = 0;                  // 0..1: flight bends uphill (mountain animals escape to steep ground)
		public double AlertNoise = 60, FleeNoise = 80;   // dB where a sound makes them look up, and run
		public double FlySpeed = 12, MinFlySpeed = 6, ClimbRate = 3, FlyHeight = 40, FlightInterval = 600;   // air
		public double Young;                             // share of a herd that is young (Young.cs)
		public bool Duels, Lookout;                      // two of the herd measure each other now and then; one stands guard on high ground (Company.cs)
		public double WaterDepth, SwimSpeed = 1, Draft = 0.5; public bool Sinks;   // land animals that go into the sea (Shore.cs): how deep, how fast, how much of the body is under water afloat; too heavy to float, it walks on the bottom
		public double SwimDepth = 6, DepthRange = 4;     // water: cruising depth, and how much deeper a scared one dives
		public double Breathes, Breach = 0.5;            // water: comes up for air every so many s (0: a fish); how deep its feet are then: its back is out
		public double HuntRadius = 250, ChaseRadius = 40, HungerTime = 1800, EatTime = 600;   // predators
		public double Meal;   // kg a hunting group takes before it eats and rests (0: any kill); prey lighter than that are hunted on
	}

	public enum AnimalState { Graze, Walk, Rest, Alert, Flee, Stalk, Chase, Eat, Fly, Land }

	public struct Animal
	{
		public double X, Y, Z, Speed, Heading, YawRate, VZ;   // heading in radians, 0 = east, counter-clockwise; yaw rate in rad/s
		public double TargetX, TargetY, Timer, Stamina;
		public double Scan;                            // s left of a head-up look while grazing
		public double UpX, UpY;                        // uphill direction (unit, or 0 on flat ground), refreshed once a second in flight
		public double Notice;                          // s until it notices what alarms the others (0: nothing)
		public double Detour;                          // flee heading along an edge; 9 = way is open, 10 = trapped
		public double Lane;                            // -1..1: this one's place in the flock's height band / the school's depth band
		public double Lunge;                           // swimmer's strike: s left of it (> 0), or s left to recover from a miss (< 0)
		public AnimalState State;
		public bool Settle, ToFood;                            // walking to the herd's centre to lie down
		public bool Alive;
		public bool Onto;                              // stalking: it has prey in sight
		public bool Weak;                              // old or lame: runs at half the others' speed, and falls behind
		public bool Watched;                           // game side: a body on the screen, near
		public bool Carcass;                           // dead, its body still lies there; Timer: s since it was killed
		public double Bed;                             // of an animal of land and water: the ground under it over the sea (m)
		public double Left, Goal, Bite;                // of a body: the share of it left, what the ones eating now leave, and how fast they eat (1/s)
	}

	public sealed partial class Herd
	{
		const double AlarmSpeed = 25;   // m/s: how fast a bolt spreads through a herd (each sees its neighbour go)

		public readonly SpeciesStats S;
		public readonly Animal[] A;
		/// <summary>Game side: false where an animal must not go (sea, cliffs, wrong biome) or, for fliers, land. Called rarely.</summary>
		public Func<double, double, bool> Habitable = (x, y) => true;
		/// <summary>Game side: ground height at (x, y), for escaping uphill. Null = flat. Called once a second per fleeing animal.</summary>
		public Func<double, double, double> Height;
		public double Gravity = 9.81;   // m/s²: the world's
		/// <summary>How far its head turns to the side (rad), where the game turns it: only then does the body follow. 0: the body faces what it watches.</summary>
		public double Neck;
		/// <summary>Land animals: the trees and big rocks round them (game side, FaunaWorld.Obstruct), or null.</summary>
		public Obstacles Posts;
		public readonly Herd Lead;               // the herd it goes with: its grazing area wanders as that one's
		public double Time, Daylight = 1, Hunger;
		public bool High = true;   // the sun stands high: the animals of the night sleep
		public const double HighSun = 0.42;   // sine of 25 degrees
		public bool Busy;   // someone runs, hunts, flies or dies: stepped every frame however far off (Ecosystem.Step)
		public double Eaten;   // predators: kg caught this hunt (Ecosystem adds each kill's mass)
		public double ThreatX, ThreatY, ThreatTimer;
		public double FoodX, FoodY;     // predators: the carcass they eat at
		public double GroupX, GroupY;   // fliers: where the flock is heading
		bool groupLands;                // the flight ends with a landing there
		public bool Aloft;              // it lives in a layer of air: up all day (with Lands) or always (without: a world with no ground)
		public bool Lands;              // aloft over ground: comes down to rest while asleep, climbs back when it wakes
		public double Lift;             // m: how far its layer lies above the ground where it lives (its cruise height is FlyHeight over that)
		double watchTill = double.NegativeInfinity, watchNear, stareTill;   // the threat they know of: till when, how near it has been (m), till when a look at it is a long one
		double relocate;                // s until a "sometimes" flock flies to a new feeding spot

		public delegate bool PreyFinder(double x, double y, double radius, out double px, out double py, out double pz, out double vx, out double vy, out long id, out bool charge);   // pz: its height (water, air); charge: near enough to run it down from here
		/// <summary>Predators: nearest reachable prey in this herd's frame, with its velocity. Set by Ecosystem.</summary>
		public PreyFinder FindPrey;
		/// <summary>Predators: try to kill prey `id`; true = caught.</summary>
		public Func<long, int, bool> Catch;   // prey id, the catching animal: true if it got it

		readonly Random rng;
		readonly double p1, p2, p3, p4;
		public double CentreX => centreX; public double CentreY => centreY;
		double centreX, centreY, flightX, flightY, checkTimer;
		int alive;
		// neighbour grid, rebuilt every step: spacing and herding only look at the 3x3 cells round an animal, so their cost grows with
		// the herd's size, not its square (a school of thousands stays affordable). Cells are four body lengths, at least the spacing.
		// Found by hash in plain arrays, not a Dictionary: nine look-ups an animal were a good part of the cost of a herd of ten thousand.
		readonly int[] cellHead, cellNext; readonly long[] cellOf;
		readonly double cell;
		double spread;            // the area it grazes over: the species' spread, or more for a big herd (about 50 m² a strider)

		public Herd(SpeciesStats s, int count, int seed, double time, Herd lead = null)
		{
			S = s; Lead = lead; rng = new Random(seed); A = new Animal[count];
			cellNext = new int[count]; cellOf = new long[count];
			int slots = 16; while (slots < 2 * count) slots *= 2;
			cellHead = new int[slots]; for (int i = 0; i < slots; i++) cellHead[i] = -1;   // another herd may look before the first step
			cell = Math.Max(s.BodyLength * 4, 0.5);
			spread = Math.Max(s.Spread, s.BodyLength * 1.4 * Math.Sqrt(count));
			p1 = rng.NextDouble() * 6.28; p2 = rng.NextDouble() * 6.28; p3 = rng.NextDouble() * 6.28; p4 = rng.NextDouble() * 6.28;
			Time = time;
			Hunger = s.HungerTime * rng.NextDouble();
			relocate = s.FlightInterval * (0.5 + rng.NextDouble());
			Families();
			Patches(seed);
			AnchorAt(time, out double ax, out double ay);
			GroupX = ax; GroupY = ay;
			for (int i = 0; i < count; i++)
			{
				double r = spread * Math.Sqrt(rng.NextDouble()), t = rng.NextDouble() * 2 * Math.PI;
				A[i] = new Animal { X = ax + r * Math.Cos(t), Y = ay + r * Math.Sin(t), Heading = rng.NextDouble() * 2 * Math.PI, Timer = rng.NextDouble() * 10, Stamina = 1, Detour = 9, Lane = rng.NextDouble() * 2 - 1, Alive = true };
				if (s.Medium == Medium.Water) A[i].Z = CruiseZ(A[i]);
				if (families != null) { Family f = families[familyOf[i]]; PlaceOf(f, p1, out double fx, out double fy); r *= RadiusOf(f) / spread; A[i].X = ax + fx + r * Math.Cos(t); A[i].Y = ay + fy + r * Math.Sin(t); }
			}
			if (s.Medium == Medium.Land && s.Diet == Diet.Grazer && count >= 10) { var own = new Random(seed ^ 0x3eac); for (int i = 0; i < count; i++) A[i].Weak = own.Next(12) == 0; }
			Litter(seed);
			checkTimer = rng.NextDouble();   // herds do their once-a-second checks (terrain queries in game) on different frames
		}

		/// <summary>Members placed on ground they can't live on (a clearing, the shore) move in toward the herd's own spot, the one spawning checked.</summary>
		public void Settle()
		{
			if (Amphibious) { PlaceAshore(); return; }
			for (int i = 0; i < A.Length; i++)
			{
				for (int k = 0; k < 8 && !Habitable(A[i].X, A[i].Y); k++)
				{
					double r = spread * Math.Sqrt(rng.NextDouble()) * (1 - k / 8.0), t = rng.NextDouble() * 2 * Math.PI;
					A[i].X = r * Math.Cos(t); A[i].Y = r * Math.Sin(t);
				}
				if (!Habitable(A[i].X, A[i].Y)) { A[i].X = A[i].Y = 0; }
			}
		}

		/// <summary>Trees and rocks have just come in round it: those inside one stand beside it, at the nearest free spot.</summary>
		public void StandClear()
		{
			for (int i = 0; i < A.Length; i++)
				for (int k = 0; k < 480 && !Room(A[i].X, A[i].Y); k++)   // rings half a body apart, 12 spots each
				{
					double r = S.BodyLength * 0.5 * (k / 12 + 1), t = k * Math.PI / 6, x = A[i].X + r * Math.Cos(t), y = A[i].Y + r * Math.Sin(t);
					if (Room(x, y) && Habitable(x, y)) { A[i].X = x; A[i].Y = y; }
				}
		}

		public int AliveCount { get { int n = 0; foreach (var a in A) if (a.Alive) n++; return n; } }

		public bool Awake => AwakeIn(S.Activity, Daylight, High);
		/// <summary>Those of the day until the sun is 2 degrees under, those of the night from when it is 25 degrees up: morning and evening both are about, and
		/// that is when most hunts are. (With the sun at 4 degrees the ground was black, at 12 still dim: KSP 2026-12-24.)</summary>
		public static bool AwakeIn(Activity a, double light, bool high) => a == Activity.Always || (a == Activity.Day ? light > 0.3 : light < 0.9 || !high);

		public static bool Airborne(in Animal a) => a.Z > 0.3;

		// wingbeat (Hz) of a flapping flier of this mass (kg) and span (m): Pennycuick (2001), f = m^3/8 g^1/2 b^-23/24 S^-1/3 rho^-3/8,
		// with the wing area from an aspect ratio of 7 (S = b²/7) in sea-level air. A gull comes out at 3.3 Hz, a pigeon at 7.5.
		public static double Wingbeat(double mass, double span)
		{
			double area = span * span / 7;
			return Math.Pow(mass, 0.375) * Math.Sqrt(9.81) * Math.Pow(span, -23.0 / 24) * Math.Pow(area, -1.0 / 3) * Math.Pow(1.225, -0.375);
		}

		double CruiseZ(in Animal a) => S.Medium != Medium.Water ? 0 : Breathing(a) ? -S.Breach : -(S.SwimDepth + a.Lane * S.DepthRange * 0.4);
		// on its way up, or 8 s at the surface; each at its own time, a few seconds apart in a herd
		bool Breathing(in Animal a) => S.Breathes > 0 && (Time + 9 * a.Lane + 1e4 * S.Breathes) % S.Breathes < Math.Min(S.SwimDepth / Math.Max(S.ClimbRate, 0.1) + 10, 0.6 * S.Breathes);

		/// <summary>Centre of the grazing area at universal time t: a smooth wander within `Range`, never faster than `RangeSpeed`.</summary>
		public void AnchorAt(double t, out double x, out double y)
		{
			if (Lead != null) { Lead.AnchorAt(t, out x, out y); return; }
			x = y = 0;
			if (S.Range <= 0 || S.RangeSpeed <= 0) return;
			if (patchX != null) { PatchAt(t, out x, out y); return; }
			double amp = S.Range * 0.7071, w = S.RangeSpeed / (1.65 * amp);   // 0.7071: both axes at once stay within Range; 1.65: the sum's top speed factor
			x = amp * (0.6 * Math.Sin(w * t + p1) + 0.4 * Math.Sin(1.7 * w * t + p2));
			y = amp * (0.6 * Math.Sin(0.83 * w * t + p3) + 0.4 * Math.Sin(1.37 * w * t + p4));
		}

		/// <summary>Someone has its head up: walking, watching, running, flying, or a grazer's look-up.</summary>
		bool Watchful()
		{
			foreach (var a in A)
				if (a.Alive && (a.Scan > 0 || (a.State != AnimalState.Graze && a.State != AnimalState.Rest && a.State != AnimalState.Eat)))
					return true;
			return false;
		}

		/// <summary>A sound of `level` dB (at 1 m) from (x, y): loud enough where the nearest animal is, they look up, or bolt.</summary>
		public void Hear(double x, double y, double level, double absorb, double up = 0)
		{
			double near = double.MaxValue;
			foreach (var a in A) if (a.Alive) near = Math.Min(near, Away(a, x, y, up));
			if (near == double.MaxValue) return;
			double heard = Noise.At(level, near, absorb);
			if (heard >= S.FleeNoise) Threaten(x, y, 8, near + 1, 1, false, up);
			else if (heard >= S.AlertNoise) Threaten(x, y, 5, near + 1, 1, true, up);
		}

		// m from an animal to a threat `up` m over the ground (0: on it, the animals' own height left out)
		static double Away(in Animal a, double x, double y, double up) => up > 0 ? Dist(Dist(a.X - x, a.Y - y), up - a.Z) : Dist(a.X - x, a.Y - y);

		/// <summary>A threat at (x, y). Within the flee distance the herd bolts (fliers take off); within the alert distance they stop
		/// and watch it. A lying herd notices late, a grazing herd with every head down a little late. `scale` shrinks both distances
		/// (a stalking predator is noticed late); `alertOnly` never makes them run; `up`: m over the ground; `hold`: it hunts them, nobody looks
		/// away. Anything else is stared at once, and again when it has come a fifth nearer; till then they feed on and glance at it in turns.</summary>
		public void Threaten(double x, double y, double seconds, double radius = 0, double scale = 1, bool alertOnly = false, double up = 0, bool hold = false)
		{
			if (S.Diet == Diet.Plant) return;
			bool asleep = true;
			foreach (var a in A) if (a.Alive && a.State != AnimalState.Rest) asleep = false;
			scale *= asleep ? 0.6 : Watchful() || Time < watchTill ? 1 : 0.75;
			double near = double.MaxValue; int first = -1;
			for (int i = 0; i < A.Length; i++) if (A[i].Alive && Away(A[i], x, y, up) < near) { near = Away(A[i], x, y, up); first = i; }
			if (first < 0) return;
			bool fleeing = false;
			foreach (var a in A) if (a.Alive && a.State == AnimalState.Flee) fleeing = true;
			double flee = Math.Max(S.FleeRadius * scale, radius);
			if (!alertOnly && near < flee)
			{
				ThreatX = x; ThreatY = y; ThreatTimer = Math.Max(ThreatTimer, seconds); Busy = true;
				for (int i = 0; i < A.Length; i++)
				{
					if (!A[i].Alive || A[i].State == AnimalState.Flee) continue;
					// startle reaction: a lying animal needs a second or two to get up, a standing one a fraction of a second;
					// one that hasn't seen the threat itself reacts when the bolt reaches it from the first to see it
					double react = A[i].State == AnimalState.Rest ? 1 + rng.NextDouble() : 0.2 + rng.NextDouble() * 0.5;
					if (Airborne(A[i])) react = 0;   // already flying: just veers off
					if (Away(A[i], x, y, up) >= flee) react += Dist(A[i].X - A[first].X, A[i].Y - A[first].Y) / AlarmSpeed;
					A[i].Timer = react; A[i].State = AnimalState.Flee; A[i].Detour = 9; A[i].Settle = false;
				}
			}
			else if (!fleeing && near < Math.Max(S.AlertRadius * scale, radius))
			{
				ThreatX = x; ThreatY = y;
				bool news = hold || Time > watchTill || near < 0.8 * watchNear;
				if (news) { watchNear = near; stareTill = Time + 1 + 2 * spread / AlarmSpeed; }
				watchTill = Time + 10;
				for (int i = 0; i < A.Length; i++)
				{
					AnimalState st = A[i].State;
					if (!A[i].Alive || Airborne(A[i]) || (st != AnimalState.Graze && st != AnimalState.Walk && st != AnimalState.Rest && st != AnimalState.Alert)) continue;
					if (st == AnimalState.Alert) { if (news) A[i].Timer = Math.Max(A[i].Timer, hold ? 2 : 4); }
					else if (news)   // it runs through the herd like a bolt
					{
						double told = 0.2 + rng.NextDouble() * 0.5 + Dist(A[i].X - A[first].X, A[i].Y - A[first].Y) / AlarmSpeed;
						if (A[i].Notice <= 0 || A[i].Notice > told) A[i].Notice = told;
					}
					else if (A[i].Notice <= 0 && st != AnimalState.Rest) A[i].Notice = (6 + rng.NextDouble() * 8) * (Away(A[i], x, y, up) < 1.25 * near ? 0.5 : 1);   // the nearest glance twice as often
				}
			}
		}

		/// <summary>All that goes on by itself in a herd something else moves (OwnsMotion): its fright passes, its dead lie down and go.</summary>
		public void Rest(double dt)
		{
			ThreatTimer -= dt;
			for (int i = 0; i < A.Length; i++) if (A[i].Carcass) Slide(ref A[i], dt);
		}

		/// <summary>Advance by dt to universal time `time`. A jump (warp, long gap) moves the herd with its grazing area, unseen.</summary>
		public void Step(double dt, double time)
		{
			if (time - Time > 30) Jump(time);
			Time = time;
			if (dt <= 0) return;
			ThreatTimer -= dt;
			for (int i = 0; i < A.Length; i++) if (A[i].Carcass) { Slide(ref A[i], dt); Posts?.KeepOut(ref A[i], dt); }
			double cx = 0, cy = 0, fx = 0, fy = 0; int n = 0; Busy = false;
			foreach (var a in A)
			{
				if (a.Carcass && (a.Speed > 0 || a.Z > 0) || a.Alive && a.State != AnimalState.Graze && a.State != AnimalState.Walk && a.State != AnimalState.Rest && a.State != AnimalState.Alert && a.State != AnimalState.Eat) Busy = true;
				if (!a.Alive) continue;
				cx += a.X; cy += a.Y; n++;
				if (a.State == AnimalState.Flee || a.State == AnimalState.Fly) { fx += Math.Cos(a.Heading) * a.Speed; fy += Math.Sin(a.Heading) * a.Speed; }
			}
			if (n == 0) return;
			alive = n; centreX = cx / n; centreY = cy / n;
			if (Awake != wasAwake) { wasAwake = Awake; if (!Awake) dusk = Time; else Hunger = Math.Min(Hunger, 240 * rng.NextDouble()); }   // a hunter wakes hungry
			double fl = Dist(fx, fy);
			flightX = fl > 1e-6 ? fx / fl : 0; flightY = fl > 1e-6 ? fy / fl : 0;
			checkTimer -= dt;
			bool check = checkTimer <= 0;
			if (check) checkTimer = 1;
			if (S.Diet == Diet.Predator)
			{
				Hunger -= dt;
				if (Hunger <= 0 && Awake && FindPrey != null)
					for (int i = 0; i < A.Length; i++)
						if (S.Medium == Medium.Air) { if (A[i].Alive && A[i].State == AnimalState.Fly && !A[i].Settle) { A[i].State = AnimalState.Stalk; A[i].Timer = 900; A[i].TargetX = GroupX; A[i].TargetY = GroupY; } }   // it hunts from the air
						else if (A[i].Alive && (A[i].State == AnimalState.Graze || (A[i].State == AnimalState.Walk && !A[i].Settle))) { A[i].State = AnimalState.Stalk; A[i].Timer = 900; }
			}
			if (S.Medium == Medium.Air) { MobStep(dt); FlockPlan(dt); }
			if (check && S.Medium == Medium.Land) Company();
			for (int i = 0; i < cellHead.Length; i++) cellHead[i] = -1;
			for (int i = 0; i < A.Length; i++)
			{
				if (!A[i].Alive) continue;
				long k = CellKey(A[i].X, A[i].Y);
				int slot = Slot(k);
				cellOf[i] = k; cellNext[i] = cellHead[slot]; cellHead[slot] = i;
			}
			for (int i = 0; i < A.Length; i++) if (A[i].Alive) Think(i, dt, check);
		}

		// ---- flocks: when to take off, where to go, when to come down ----

		void FlockPlan(double dt)
		{
			bool ground = true, flying = false, leaving = false, hungry = S.Diet == Diet.Predator && FindPrey != null && Hunger <= 0;
			foreach (var a in A)
			{
				if (!a.Alive) continue;
				if (a.State == AnimalState.Stalk || a.State == AnimalState.Chase) { ground = false; flying = true; }
				if (a.State == AnimalState.Eat) ground = false;
				if (a.State == AnimalState.Fly || a.State == AnimalState.Land || a.State == AnimalState.Flee) ground = false;
				if (a.State == AnimalState.Fly) { flying = true; leaving |= a.Z <= 0 && a.Timer > 0; }
			}
			relocate -= dt;
			if (Mobbing) return;
			bool always = S.Flight == Flight.Always || Aloft;
			if (ground && (Awake || Aloft && !Lands) && (always || hungry || relocate <= 0))
			{
				// take off together: to a new feeding spot (sometimes), or to roam the sky (always)
				relocate = S.FlightInterval * (0.5 + rng.NextDouble());
				NewWaypoint(S.Flight == Flight.Sometimes && !Aloft && !hungry, centreX, centreY);
				if (Time < bodyTill) { GroupX = bodyX; GroupY = bodyY; groupLands = true; }
				int first = rng.Next(A.Length);   // one goes, the ones round it follow, then those further off
				for (int i = 0; i < A.Length; i++)
					if (A[i].Alive && A[i].State != AnimalState.Alert) { A[i].State = AnimalState.Fly; A[i].Settle = false; A[i].Timer = i == first ? 0 : Math.Min(8, rng.NextDouble() + Dist(A[i].X - A[first].X, A[i].Y - A[first].Y) / 6); }
				return;
			}
			if (!flying || leaving) return;
			if (!Awake && always && !groupLands && (!Aloft || Lands)) NewWaypoint(true, centreX, centreY);   // dusk (or dawn): to the roost
			if (Dist(centreX - GroupX, centreY - GroupY) > spread + 20) return;
			if (groupLands && !(hungry && Awake))
			{
				for (int i = 0; i < A.Length; i++)
				{
					if (!A[i].Alive || A[i].State != AnimalState.Fly || A[i].Z < 1.5 && Dist(A[i].X - GroupX, A[i].Y - GroupY) > spread) continue;   // the last ones are only just off the ground
					double r = (AtBody ? 3 * S.BodyLength : spread * 0.6) * Math.Sqrt(rng.NextDouble()), t = rng.NextDouble() * 2 * Math.PI;
					A[i].TargetX = GroupX + r * Math.Cos(t); A[i].TargetY = GroupY + r * Math.Sin(t); A[i].State = AnimalState.Land;
				}
			}
			else NewWaypoint(false, centreX, centreY);
		}

		// a waypoint near the grazing area (a landing spot must be habitable)
		void NewWaypoint(bool land, double fromX, double fromY)
		{
			land &= !Aloft || Lands;
			AnchorAt(Time, out double ax, out double ay);
			double radius = land ? spread * 4 : S.Range;
			for (int k = 0; k < 8; k++)
			{
				double r = radius * Math.Sqrt(rng.NextDouble()), t = rng.NextDouble() * 2 * Math.PI;
				double x = ax + r * Math.Cos(t), y = ay + r * Math.Sin(t);
				if (Dist(x - fromX, y - fromY) < spread * 2 && k < 7) continue;   // a real move, not a hop
				if (land && !Habitable(x, y)) continue;
				GroupX = x; GroupY = y; groupLands = land;
				return;
			}
			GroupX = ax; GroupY = ay; groupLands = land && Habitable(ax, ay);
		}

		void Jump(double time)
		{
			AnchorAt(Time, out double x0, out double y0);
			AnchorAt(time, out double x1, out double y1);
			if (S.Medium == Medium.Air) { GroupX += x1 - x0; GroupY += y1 - y0; }   // where they settle goes with them
			for (int i = 0; i < A.Length; i++)
			{
				if (A[i].Carcass) { A[i].Timer += time - Time; A[i].Left = A[i].Goal; A[i].Speed = A[i].Z = A[i].VZ = 0; Rot(ref A[i]); if (A[i].Carcass) continue; }
				A[i].X += x1 - x0; A[i].Y += y1 - y0; A[i].Speed = 0; A[i].YawRate = 0; A[i].VZ = 0; A[i].Stamina = 1; A[i].Settle = false; A[i].Scan = 0;
				if (Amphibious) continue;
				A[i].Z = CruiseZ(A[i]);
				A[i].State = Awake ? AnimalState.Graze : AnimalState.Rest; A[i].Timer = rng.NextDouble() * 10;
			}
			if (Amphibious) { Time = time; PlaceAshore(); }
			ThreatTimer = 0;
			if (S.Diet == Diet.Predator) Hunger = Math.Max(Hunger - (time - Time), 0);
		}

		double sink;   // m/s: how fast the stooping one (Think's) wants to go up or down now
		double Pull => 3 * S.LateralAccel;   // m/s²: a stooping bird's hardest pull (raptors: several g)
		void Miss(ref Animal a) { a.State = AnimalState.Fly; a.Settle = false; Hunger = 30 + 30 * rng.NextDouble(); }   // up again, then another try

		public const double Lame = 0.5;   // a weak one's share of the kind's top speed (0.65: a hunter with breath for 15 s never made up its lead, offline)
		double RunCap(in Animal a) => (S.TrotSpeed + (S.RunSpeed - S.TrotSpeed) * Math.Min(1, a.Stamina * 5)) * (a.Weak ? Lame : 1);   // tapers over the last fifth

		void Think(int i, double dt, bool check)
		{
			ref Animal a = ref A[i];
			double dx = 0, dy = 0, want = 0, z = CruiseZ(a);
			a.Timer -= dt;
			if (a.Notice > 0 && (a.Notice -= dt) <= 0 && (a.State == AnimalState.Graze || a.State == AnimalState.Walk || a.State == AnimalState.Rest)) { a.State = AnimalState.Alert; a.Timer = Time < stareTill ? 4 + rng.NextDouble() * 6 : 2 + rng.NextDouble() * 2; a.Settle = false; }
			if (a.State != AnimalState.Chase) a.Lunge = 0;   // a strike ends with the chase
			if (S.Medium == Medium.Air && (a.State == AnimalState.Fly || a.State == AnimalState.Land || a.State == AnimalState.Flee || a.State == AnimalState.Stalk || a.State == AnimalState.Chase))
			{
				ThinkAir(ref a, i, dt, check, ref dx, ref dy, ref want, ref z);
				Separate(i, ref dx, ref dy, ref want);
				Move(ref a, dx, dy, want, dt);
				Climb(ref a, z, dt);
				return;
			}
			if (a.State == AnimalState.Walk && one >= 0 && (i == one || i == two)) Duel(i, ref a, ref dx, ref dy, ref want);
			else if (a.State == AnimalState.Walk && i == guard) StandGuard(ref a, dt, ref dx, ref dy, ref want);
			else if (a.State == AnimalState.Walk && i == curious) Visit(i, ref a, ref dx, ref dy, ref want);
			else if (Young(i) && a.State != AnimalState.Flee && Follow(i, ref a, ref dx, ref dy, ref want)) { }
			else switch (a.State)
			{
				case AnimalState.Graze:
				{
					// head down feeding, now and then a look round; in a herd each looks less ("many eyes"), yet someone usually is
					if (a.Scan > 0) a.Scan -= dt;
					else
					{
						double share = Math.Min(0.9, S.Vigilance / Math.Sqrt(alive) * (Guarded ? 0.5 : 1)), meanLook = 3;
						if (rng.NextDouble() < share / (meanLook * (1 - share)) * dt) a.Scan = meanLook * (0.6 + rng.NextDouble() * 0.8);
					}
					if (a.Timer <= 0 || S.Medium == Medium.Water && Awake)
					{
						Family f = families?[familyOf[i]];
						if (Amphibious) ToShoreSpot(ref a, i);
						else if (Awake || f != null && Time < dusk + f.Bedtime) PickTarget(ref a, AnimalState.Walk, i);
						else
						{
							// bed down close together for the night (or day)
							for (int k = 0; k < 12 && (k == 0 || !Room(a.TargetX, a.TargetY) || f != null && !Elbow(f, i, a.TargetX, a.TargetY, S.BodyLength * (1.7 - 0.04 * k))); k++)
							{
								double r = spread * 0.3 * Math.Sqrt(rng.NextDouble()), t = rng.NextDouble() * 2 * Math.PI;
								a.TargetX = centreX + r * Math.Cos(t); a.TargetY = centreY + r * Math.Sin(t);
								if (f == null) continue;
								// by families: together, a gap to the next
								PlaceOf(f, p1, out double fx, out double fy); r = RadiusOf(f) * 0.75 * Math.Sqrt(rng.NextDouble());
								a.TargetX = centreX + 0.75 * fx + r * Math.Cos(t); a.TargetY = centreY + 0.75 * fy + r * Math.Sin(t);
							}
							a.State = AnimalState.Walk; a.Settle = true; a.Timer = 60;
						}
					}
					break;
				}
				case AnimalState.Rest:
					if (a.Timer <= 0) { if (Awake && (!Amphibious || Wet(i))) { a.State = AnimalState.Graze; a.Timer = rng.NextDouble() * 8; } else a.Timer = 60 + rng.NextDouble() * 180; }
					break;
				case AnimalState.Alert:
					dx = ThreatX - a.X; dy = ThreatY - a.Y;   // stands and faces it, the head first
					if (S.Medium == Medium.Water)   // a swimmer glides on round it, the way it was going
					{
						double side = dy * Math.Cos(a.Heading) - dx * Math.Sin(a.Heading) > 0 ? 1 : -1, away = dx; dx = dy * side; dy = -away * side;
						want = 0.6 * S.WalkSpeed; if (check && !Open(a, Math.Atan2(dy, dx), 2 * S.BodyLength)) a.Timer = 0;   // too shallow there: off to a spot it can live at
					}
					else if (Neck > 0)
					{
						double off = Wrap(Math.Atan2(dy, dx) - a.Heading), t = a.Heading + off - Math.Sign(off) * 0.4 * Neck;   // turning, it comes round till it watches at ease
						if (Math.Abs(off) < (Math.Abs(a.YawRate) > 0.02 ? 0.4 : 1) * Neck) dx = dy = 0; else { dx = Math.Cos(t); dy = Math.Sin(t); }
					}
					if (a.Timer <= 0) { a.State = AnimalState.Graze; a.Timer = 2 + rng.NextDouble() * 6; }
					break;
				case AnimalState.Walk:
				{
					dx = a.TargetX - a.X; dy = a.TargetY - a.Y;
					double d = Dist(dx, dy);
					want = Math.Min(S.WalkSpeed, d * 0.5);   // slow down on arrival
					if (S.Medium == Medium.Water && !a.Settle && Awake && d < 2 * S.BodyLength + 1) { PickTarget(ref a, AnimalState.Walk, i); want = S.WalkSpeed; break; }   // a swimmer never stands: on to the next spot
					if (a.Speed > S.WalkSpeed * 1.05) { want = Math.Max(want, a.Speed - S.RunSpeed / 5 * dt); dx = Math.Cos(a.Heading); dy = Math.Sin(a.Heading); }   // winding down straight on, from a run: gently
					else if (check && !Room(a.TargetX, a.TargetY)) a.Timer = 0;   // a tree stands there: far enough
					if (check && d > 1 && !Open(a, Math.Atan2(dy, dx), Math.Min(d, 5)))   // stepping onto ground it can't live on (a clearing, the shore):
						if (Habitable(a.X, a.Y)) a.Timer = 0;   // stops at the edge
						else if (Open(a, Math.Atan2(-dy, -dx), 5)) { a.TargetX = a.X - dx / d * 8; a.TargetY = a.Y - dy / d * 8; }   // just over it: back out the way it came (deep on it: walks on out)
					if (d < (a.ToFood ? 0.3 : 1) || a.Timer <= 0)
					{
						want = 0;
						if (a.Settle && !(Amphibious && a.Bed < 0)) { a.Settle = false; a.State = AnimalState.Rest; a.Timer = 60 + rng.NextDouble() * 180; }
						else { a.State = AnimalState.Graze; a.Timer = S.Medium == Medium.Water ? 4 + rng.NextDouble() * 12 : 12 + rng.NextDouble() * 28; }
					}
					break;
				}
				case AnimalState.Flee:
				{
					dx = a.X - ThreatX; dy = a.Y - ThreatY;
					double d = Dist(dx, dy);
					want = a.Timer > 0 ? 0 : RunCap(a);   // still reacting: turns, does not run yet
					dx /= Math.Max(d, 1e-6); dy /= Math.Max(d, 1e-6);
					if (check && Height != null && S.EscapeUphill > 0)
					{
						double gx = (Height(a.X + 5, a.Y) - Height(a.X - 5, a.Y)) / 10, gy = (Height(a.X, a.Y + 5) - Height(a.X, a.Y - 5)) / 10, g = Dist(gx, gy);
						a.UpX = g > 0.05 ? gx / g : 0; a.UpY = g > 0.05 ? gy / g : 0;
					}
					double refuge = S.EscapeUphill;
					if (Amphibious) { if (check) ToSea(ref a, dx, dy); refuge = 1.5; }   // into the sea
					// uphill unless that leads back towards the threat
					if (a.UpX * dx + a.UpY * dy > -0.3) { dx += refuge * a.UpX; dy += refuge * a.UpY; }
					// run with the ones round it (their heading: in a big herd the far side may be fleeing another way), a little towards the
					// herd's centre, and into the middle of its neighbours: the selfish herd, nobody wants to be at the edge
					Local(i, out double hx, out double hy, out double lx, out double ly, out int near);
					double hl = Dist(hx, hy), ax = hl > 1e-6 ? hx / hl : flightX, ay = hl > 1e-6 ? hy / hl : flightY;
					double off = Dist(centreX - a.X, centreY - a.Y), home = off > 1e-6 ? Homeward(off) / off : 0;
					dx += S.Cohesion * ax + (centreX - a.X) * home;
					dy += S.Cohesion * ay + (centreY - a.Y) * home;
					if (near > 0) { dx += S.Cohesion * (lx - a.X) / cell; dy += S.Cohesion * (ly - a.Y) / cell; }
					// once clear of the threat, the ones ahead of the herd ease off and the herd closes up behind them instead of stringing
					// out (close to the threat everyone runs flat out)
					if (d > S.FleeRadius)
					{
						double ahead = ((a.X - centreX) * ax + (a.Y - centreY) * ay) / tight;
						want *= Math.Max(0.7, Math.Min(1, 1 - 0.5 * S.Cohesion * ahead));
					}
					if (S.Medium == Medium.Water) z = -(S.SwimDepth + S.DepthRange);   // dive
					if (Young(i)) AtFlank(i, a, ref dx, ref dy);
					if (check)
					{
						// blocked in the flight direction (sea, cliff, shallows): run along the edge, whichever side is open, until the next check.
						// Look as far as a second of running so the edge is seen before it is reached.
						double f = Math.Atan2(dy, dx), look = Math.Max(10, a.Speed * 1.5);
						a.Detour = 9;
						if (!Open(a, f, look))
							a.Detour = Open(a, f + Math.PI / 2, look) ? f + Math.PI / 2 : Open(a, f - Math.PI / 2, look) ? f - Math.PI / 2 : 10;
					}
					if (a.Detour == 10) want = 0;
					else if (a.Detour != 9) { dx = Math.Cos(a.Detour); dy = Math.Sin(a.Detour); }
					if (ThreatTimer <= 0 && d > S.FleeRadius * 1.5) { a.State = AnimalState.Graze; a.Timer = S.CalmAfter * (0.5 + rng.NextDouble()); }
					break;
				}
				case AnimalState.Stalk:
				{
					if (check && FindPrey != null && FindPrey(a.X, a.Y, S.HuntRadius, out double px, out double py, out _, out _, out _, out _, out bool charge))
					{
						a.TargetX = px; a.TargetY = py; a.Onto = true;
						if (charge) a.State = AnimalState.Chase;
					}
					else if (check) { a.Onto = false; if (Dist(a.TargetX - a.X, a.TargetY - a.Y) < 2) PickTarget(ref a, AnimalState.Stalk); }   // nothing in sight: roam
					dx = a.TargetX - a.X; dy = a.TargetY - a.Y;
					want = Dist(dx, dy) > S.ChaseRadius * 4 ? S.WalkSpeed : S.StalkSpeed;   // walks in, creeps the last stretch
					if (a.Timer <= 0) GiveUp(ref a, 300);
					break;
				}
				case AnimalState.Chase:
				{
					if (FindPrey == null || !FindPrey(a.X, a.Y, S.ChaseRadius * 4, out double px, out double py, out double pz, out double vx, out double vy, out long id, out _)) { GiveUp(ref a, 120); break; }
					double d = Dist(px - a.X, py - a.Y);
					bool reach = d < S.BodyLength;
					if (S.Medium == Medium.Water)   // a swimmer chases its prey's depth too, and bites only with its snout on the prey (as the game checks a school fish)
					{
						z = pz; d = Math.Sqrt(d * d + (pz - a.Z) * (pz - a.Z));
						double nx = px - a.X - Math.Cos(a.Heading) * 0.5 * S.BodyLength, ny = py - a.Y - Math.Sin(a.Heading) * 0.5 * S.BodyLength;
						reach = Math.Sqrt(nx * nx + ny * ny + (pz - a.Z) * (pz - a.Z)) < 0.3 * S.BodyLength;
					}
					if (reach && Catch != null && Catch(id, i))
					{
						if (Eaten >= S.Meal)
						{
							Eaten = 0;
							double skid = S.Medium == Medium.Land ? Dist(vx, vy) / (2 * SlideBrake) : 0;   // where the body comes to rest
							Fed(px + vx * skid, py + vy * skid); return;
						}
						break;   // a small catch: on to the next one (the hunt goes on until the group has its meal)
					}
					// aim where the prey will be (cuts the corner instead of trailing behind it)
					double lead = Math.Min(d / Math.Max(a.Speed, 1), 1.5);
					dx = px + vx * lead - a.X; dy = py + vy * lead - a.Y;
					want = RunCap(a);
					if (S.Medium == Medium.Water)
					{
						// at full speed it turns too wide to follow a fish that jinks aside: within 5 lengths it closes in a little faster than
						// the prey (tight turns), then, the prey within 1.5 lengths and ahead, strikes: a 0.35 s burst with three times its acceleration,
						// grip and turn (Move: some 5 m/s gained); a miss costs a second to gather itself
						double bearing = Wrap(Math.Atan2(py - a.Y, px - a.X) - a.Heading);
						if (a.Lunge > 0) { a.Lunge -= dt; if (a.Lunge <= 0) a.Lunge = -1; }
						else if (a.Lunge < 0) a.Lunge = Math.Min(0, a.Lunge + dt);
						else if (d < 1.5 * S.BodyLength && Math.Abs(bearing) < 0.8) a.Lunge = 0.35;
						if (a.Lunge > 0) { dx = px - a.X; dy = py - a.Y; want = 3 * RunCap(a); }
						else if (d < 5 * S.BodyLength) want = Math.Min(want, Dist(vx, vy) + 1.5);
					}
					if (a.Stamina <= 0.02) GiveUp(ref a, 600);   // spent: rest, then try again later
					break;
				}
				case AnimalState.Eat:
				{
					dx = a.TargetX - a.X; dy = a.TargetY - a.Y;
					double d = Dist(dx, dy);
					double at = Math.Min(1, 0.2 * S.BodyLength);
					want = d > at ? Math.Max(0.1 * S.WalkSpeed, Math.Min(S.WalkSpeed, d * 0.5)) : 0;
					if (a.Speed > S.WalkSpeed || d <= at) a.Detour = d <= at ? 10 : 9;   // in its place: stays there
					if (a.Detour == 10) { want = 0; dx = FoodX - a.X; dy = FoodY - a.Y; }   // head to the carcass
					if (a.Timer <= 0 && S.Medium == Medium.Air && Awake) { a.State = AnimalState.Fly; a.Detour = 9; }
					else if (a.Timer <= 0) { a.State = AnimalState.Rest; a.Timer = 120 + rng.NextDouble() * 240; }
					break;
				}
			}
			if (Amphibious) Wade(ref a, i, ref want, dt);
			double far = a.State == AnimalState.Walk || a.State == AnimalState.Stalk || a.State == AnimalState.Eat ? Dist(a.TargetX - a.X, a.TargetY - a.Y) : double.MaxValue;
			if (Posts != null && want > 0) WayRound(i, ref a, ref dx, ref dy, ref far, ref want);
			if (a.State != AnimalState.Eat) Separate(i, ref dx, ref dy, ref want);
			if (Posts != null && want > 0)
			{
				if (a.State != AnimalState.Eat || far > 2 * S.BodyLength) Posts.Steer(a, ref dx, ref dy, far, ways?[i] != null);
			}
			Move(ref a, dx, dy, want, dt);
			Posts?.KeepOut(ref a, dt);
			if (S.Medium != Medium.Land) Climb(ref a, z, dt);
		}

		// Fly: cruise to the flock's waypoint with the others. Flee: burst away and up. Land: glide down a 1:3 slope to a spot and flare.
		void ThinkAir(ref Animal a, int i, double dt, bool check, ref double dx, ref double dy, ref double want, ref double z)
		{
			double up = S.FlyHeight * (1 + 0.2 * a.Lane) + Lift;
			switch (a.State)
			{
				case AnimalState.Fly:
				{
					if (a.Z <= 0 && a.Timer > 0) { dx = dy = want = z = 0; break; }   // not its turn yet
					if (AtHunter(i)) { FlyAt(ref a, mob[i], ref dx, ref dy, ref want, ref z); break; }
					dx = GroupX - a.X; dy = GroupY - a.Y;
					double d = Math.Max(Dist(dx, dy), 1e-6);
					dx = dx / d + S.Cohesion * flightX + (centreX - a.X) / (spread * 2);
					dy = dy / d + S.Cohesion * flightY + (centreY - a.Y) / (spread * 2);
					want = S.FlySpeed; z = up;
					if (a.Settle && a.Speed < 1.2 * S.FlySpeed) { a.State = AnimalState.Land; a.TargetX = FoodX; a.TargetY = FoodY; }   // round again, down to its kill
					break;
				}
				// a hunter in the air: over its prey at its flying height, then down on it. The fall gives the speed (stoop), the wings the turn and the pull-out
				case AnimalState.Stalk:
				{
					want = S.FlySpeed; z = up;
					if (Hunger > 0 || !Awake || a.Timer <= 0) { a.State = AnimalState.Fly; if (a.Timer <= 0) Hunger = 300; break; }
					if (check)
					{
						a.TargetX = GroupX; a.TargetY = GroupY; a.Onto = false;
						if (FindPrey(a.X, a.Y, S.HuntRadius, out double px, out double py, out double pz, out _, out _, out _, out _))
						{
							a.Onto = true;
							double d = Dist(px - a.X, py - a.Y);
							a.TargetX = px; a.TargetY = py;
							if (d < Math.Max(2 * (a.Z - pz), S.ChaseRadius) && Math.Abs(Wrap(Math.Atan2(py - a.Y, px - a.X) - a.Heading)) < 0.6) { a.State = AnimalState.Chase; a.Timer = 20; }
						}
					}
					dx = a.TargetX - a.X; dy = a.TargetY - a.Y;
					break;
				}
				case AnimalState.Chase:
				{
					if (!FindPrey(a.X, a.Y, S.HuntRadius, out double px, out double py, out double pz, out double vx, out double vy, out long id, out _)) { Miss(ref a); want = S.FlySpeed; z = up; break; }
					double d = Dist(px - a.X, py - a.Y), drop = a.Z - pz;
					if (Math.Sqrt(d * d + drop * drop) < S.BodyLength && Catch != null && Catch(id, i))
					{
						a.State = AnimalState.Fly;
						if (Eaten >= S.Meal) { Eaten = 0; Hunger = S.HungerTime; FoodX = px; FoodY = py; a.Settle = Habitable(px, py); }
						want = S.FlySpeed; z = up; break;
					}
					bool past = Math.Abs(Wrap(Math.Atan2(py - a.Y, px - a.X) - a.Heading)) > 1.3;
					if (a.Timer <= 0 || a.Stamina <= 0.02 || past && d < 10 * S.BodyLength || drop < -3 * S.BodyLength) { Miss(ref a); want = S.FlySpeed; z = up; break; }
					double go = d / Math.Max(a.Speed, 1), lead = Math.Min(go, 2);
					// down in the time left, never faster than it can still pull out of over the ground (sink²  = k x height): how long that takes
					double k = 1.4 * Pull, limit = Math.Sqrt(k * Math.Max(a.Z - 0.3, 0)), down = 2 * Math.Max(0, Math.Sqrt(Math.Max(a.Z, 0)) - Math.Sqrt(Math.Max(pz, 0))) / Math.Sqrt(k) + Math.Max(0, limit + a.VZ) / 20;
					dx = px + vx * lead - a.X; dy = py + vy * lead - a.Y; z = pz;
					a.Lunge = 1;
					double top = 2.2 * S.RunSpeed;   // a big raptor's stoop, about 40 m/s
					want = drop > S.BodyLength ? Math.Sqrt(Math.Max(top * top - a.VZ * a.VZ, 0)) : RunCap(a);
					want = Math.Min(want, Math.Min(d / Math.Max(down, 0.1), Dist(vx, vy) + 4 + Math.Sqrt(10 * d)));   // not over it before it is down; slowing for the strike: tight enough turns
					want = Math.Max(want, S.MinFlySpeed);
					sink = Clamp(-drop * (1 + Clamp(drop / Math.Max(a.Z, 1), 0, 1)) / Math.Max(go, 0.2), -Math.Min(limit, 0.8 * top), S.ClimbRate);   // steep first, levelling out over prey on the ground
					break;
				}
				case AnimalState.Flee:
				{
					dx = a.X - ThreatX; dy = a.Y - ThreatY;
					double d = Math.Max(Dist(dx, dy), 1e-6);
					dx = dx / d + S.Cohesion * flightX; dy = dy / d + S.Cohesion * flightY;
					want = a.Timer > 0 ? 0 : RunCap(a); z = a.Timer > 0 ? 0 : up * 1.3;
					if (ThreatTimer <= 0 && d > S.FleeRadius * 1.5)
					{
						// safe: settle somewhere further on (sometimes), or carry on roaming (always)
						a.State = AnimalState.Fly;
						NewWaypoint(S.Flight == Flight.Sometimes || !Awake, a.X + dx / Dist(dx, dy) * spread * 4, a.Y + dy / Dist(dx, dy) * spread * 4);
					}
					break;
				}
				case AnimalState.Land:
				{
					dx = a.TargetX - a.X; dy = a.TargetY - a.Y;
					double d = Dist(dx, dy), turn = S.MinFlySpeed * S.MinFlySpeed / S.LateralAccel;   // tightest circle it can fly
					if (a.Z > 1.5 && d < 2 * turn)
					{
						// too close to turn onto the spot: put down straight ahead, on its 1:3 glide line (so it keeps descending)
						double ahead = 3 * a.Z, x = a.X + Math.Cos(a.Heading) * ahead, y = a.Y + Math.Sin(a.Heading) * ahead;
						if (Habitable(x, y)) { a.TargetX = x; a.TargetY = y; dx = x - a.X; dy = y - a.Y; d = ahead; }
					}
					z = Math.Min(up, Math.Max(0, (d - 5) / 3));   // 1:3 glide slope that meets the ground 5 m short: commits to the descent
					want = a.Z > 1.5 || (Airborne(a) && a.VZ > 0) ? Math.Max(S.MinFlySpeed, Math.Min(S.FlySpeed, d * 0.5)) : Math.Min(S.WalkSpeed * 2, d * 0.5);   // flare only low and coming down
					if (d < 1) dx = dy = 0;
					if (a.Z <= 0.05 && a.Speed <= S.WalkSpeed * 2.1)
					{
						a.Z = 0; a.VZ = 0;
						a.State = Awake ? AnimalState.Graze : AnimalState.Rest; a.Timer = 3 + rng.NextDouble() * 10;
						if (a.Settle)   // at its kill (or, put down further off, where it stands: it brought it along)
						{
							if (Dist(FoodX - a.X, FoodY - a.Y) > 6 * S.BodyLength) { FoodX = a.X + Math.Cos(a.Heading) * S.BodyLength; FoodY = a.Y + Math.Sin(a.Heading) * S.BodyLength; }
							double off = Math.Max(Dist(FoodX - a.X, FoodY - a.Y), 1e-6);
							a.TargetX = FoodX + (a.X - FoodX) / off * 0.6 * S.BodyLength; a.TargetY = FoodY + (a.Y - FoodY) / off * 0.6 * S.BodyLength;
							a.State = AnimalState.Eat; a.Timer = S.EatTime; a.Settle = false; a.Detour = 9;
						}
					}
					break;
				}
			}
			if (a.Z > 1.5) want = Math.Max(want, S.MinFlySpeed);   // airborne: can't go slower without falling
		}

		// height: eases to the wanted height at no more than ClimbRate, vertical speed changing at no more than Accel
		void Climb(ref Animal a, double z, double dt)
		{
			if (S.Medium == Medium.Air && a.Speed < S.MinFlySpeed) z = Math.Min(z, 1);   // too slow to fly: only a hop, it has to run or flap up to speed first
			bool stoop = S.Medium == Medium.Air && a.Lunge > 0, fast = S.Medium == Medium.Air && (stoop || a.VZ < -1.5 * S.ClimbRate || a.Speed > 1.05 * S.RunSpeed);
			double rise = fast ? S.ClimbRate + 0.5 * Math.Max(0, a.Speed - S.RunSpeed) : S.ClimbRate;   // out of a stoop its speed carries it up
			double vz = stoop ? sink : Clamp((z - a.Z) * 0.5, -S.ClimbRate, rise);
			a.VZ += Clamp(vz - a.VZ, -(stoop ? 9.81 : S.Accel) * dt, (fast ? Pull : S.Accel) * dt);
			a.Z += a.VZ * dt;
			if (S.Medium == Medium.Air && a.Z < 0) { a.Z = 0; a.VZ = 0; }
			if (S.Medium == Medium.Water && a.Z > -S.Breach) { a.Z = -S.Breach; a.VZ = Math.Min(a.VZ, 0); }   // stays under the surface
		}

		void GiveUp(ref Animal a, double retry)
		{
			// veers off, slows to a walk (Walk) and lies down some 15 s further on
			double t = a.Heading + (rng.Next(2) * 2 - 1) * (0.4 + 0.6 * rng.NextDouble()), r = a.Speed * 3 + S.WalkSpeed * 15;
			a.TargetX = a.X + r * Math.Cos(t); a.TargetY = a.Y + r * Math.Sin(t);
			a.State = AnimalState.Walk; a.Settle = true; a.Timer = 60;
			Hunger = retry;
		}

		const double SlideBrake = 6;   // m/s²: a body dragging over the ground (friction 0.6)

		public const double Lies = 21600, Fades = 60;   // s a body lies there (a Kerbin day), and how long it takes at least from the last meal till it is gone
		public const double Bones = 0.1;   // so little of it left: nobody eats there any more, it goes

		/// <summary>Animal i is killed: a land animal's body slides to a stop and lies there; a fish is gone, a bird too unless it `falls` (a craft hit it).</summary>
		public void Kill(int i, bool falls = false)
		{
			A[i].Alive = false; A[i].Carcass = S.Medium == Medium.Land || falls; A[i].Timer = 0; A[i].YawRate = 0; A[i].Left = A[i].Goal = 1;
		}

		// scavengers from the air: the body they know of, till when it counts (told again twice a second while it lies there)
		double bodyX, bodyY, bodyTill = double.NegativeInfinity;
		bool AtBody => Time < bodyTill && GroupX == bodyX && GroupY == bodyY;

		/// <summary>A body lies at (x, y): this flock flies there and comes down round it. True: it is there and on the ground.</summary>
		public bool Carrion(double x, double y)
		{
			if (S.Medium != Medium.Air || S.Flight != Flight.Sometimes || Aloft || !Awake || ThreatTimer > 0 || !Habitable(x, y)) return false;
			bool news = Time >= bodyTill || Dist(x - bodyX, y - bodyY) > 5;
			if (news) { bodyX = x; bodyY = y; relocate = Math.Min(relocate, 5 + 20 * rng.NextDouble()); }
			bodyTill = Time + 5;
			foreach (Animal a in A) if (a.Alive && a.State == AnimalState.Graze && Dist(a.X - bodyX, a.Y - bodyY) < 6 * S.BodyLength) return true;
			return false;
		}

		static void Rot(ref Animal a)
		{
			if (a.Left < Bones && a.Timer < Lies) a.Timer = Lies;
			if (a.Timer > Lies + Fades) a.Carcass = false;
		}

		void Slide(ref Animal a, double dt)
		{
			a.Timer += dt; if (a.Watched) a.Timer = Math.Min(a.Timer, Lies + Fades);   // it goes while nobody looks
			if (a.Left > a.Goal) a.Left = Math.Max(a.Goal, a.Left - a.Bite * dt);
			Rot(ref a);
			if (a.Z > 0) { a.VZ -= Gravity * dt; a.Z = Math.Max(0, a.Z + a.VZ * dt); }   // shortcut: no air drag on it, a few seconds' fall; add it if birds are hit from high up
			else { a.Speed = Math.Max(0, a.Speed - SlideBrake * dt); if (Amphibious) a.Z = Math.Max(Math.Min(0, a.Bed + S.Draft), a.Z - 0.3 * dt); }   // in the water it sinks
			a.X += Math.Cos(a.Heading) * a.Speed * dt; a.Y += Math.Sin(a.Heading) * a.Speed * dt;
		}

		/// <summary>A kill at (x, y): the whole group comes to eat, then rests; hunger resets. Each stands on the side it comes from,
		/// its head at the carcass, the next free side if another stands there.</summary>
		void Fed(double x, double y)
		{
			Hunger = S.HungerTime; FoodX = x; FoodY = y;
			var taken = new bool[Math.Max(3, alive)];
			double step = 2 * Math.PI / taken.Length, r = S.BodyLength / 2 + Math.Max(S.BodyLength / 10, S.BodyWidth / (2 * Math.Sin(step / 2)));   // their heads have room side by side
			for (int i = 0; i < A.Length; i++)
			{
				if (!A[i].Alive) continue;
				int side = (int)Math.Round((Math.Atan2(A[i].Y - y, A[i].X - x) + 2 * Math.PI) / step), k = side;
				for (int n = 1; taken[k % taken.Length]; n++) k = side + taken.Length + (n % 2 == 0 ? n / 2 : -(n + 1) / 2);   // nearest free one, either way round
				taken[k % taken.Length] = true; A[i].Detour = 9;
				double t = k * step;
				A[i].State = AnimalState.Eat; A[i].TargetX = x + r * Math.Cos(t); A[i].TargetY = y + r * Math.Sin(t); A[i].Timer = S.EatTime * (0.8 + 0.4 * rng.NextDouble());
			}
		}

		// the way each has found round the rocks (corners, x and y by turns), and till when it keeps to it; where it was stopped, which way it wanted to go and what for
		List<double>[] ways; double[] wayTill, wayX, wayY, wayTo; AnimalState[] wayAs; double waySought;

		void WayRound(int i, ref Animal a, ref double dx, ref double dy, ref double far, ref double want)
		{
			if (ways == null) { ways = new List<double>[A.Length]; wayTill = new double[A.Length]; wayX = new double[A.Length]; wayY = new double[A.Length]; wayTo = new double[A.Length]; wayAs = new AnimalState[A.Length]; }
			List<double> w = ways[i];
			// a new wish (scared on its walk, the threat elsewhere): the old way may lead straight to the threat
			if (w != null && (a.State != wayAs[i] || Math.Abs(Wrap(Math.Atan2(dy, dx) - wayTo[i])) > 1)) { w = ways[i] = null; wayTill[i] = Time - 1; }
			if (w != null && (Time > wayTill[i] || a.State == AnimalState.Eat && far < 2 * S.BodyLength)) w = ways[i] = null;
			double len = Dist(dx, dy); bool sought = false;
			// one search a step for the whole herd: each takes a fraction of a millisecond
			if (w == null && Time > wayTill[i] && waySought != Time && len > 1e-6 && Posts.Shut(a, dx, dy, far, want))
			{
				sought = true; waySought = Time; wayX[i] = a.X; wayY[i] = a.Y; wayTo[i] = Math.Atan2(dy, dx); wayAs[i] = a.State;
				double on = Math.Min(far, 200) / len;
				w = ways[i] = Posts.Way(a.X, a.Y, a.X + dx * on, a.Y + dy * on);
				for (int k = 0; k < w.Count; k += 2) if (!Habitable(w[k], w[k + 1])) { w.RemoveRange(k, w.Count - k); break; }
				double length = 0;
				for (int k = 0; k < w.Count; k += 2) length += k == 0 ? Dist(w[0] - a.X, w[1] - a.Y) : Dist(w[k] - w[k - 2], w[k + 1] - w[k - 1]);
				wayTill[i] = Time + 5 + 2 * length / want;
			}
			if (w == null) return;
			double see = Math.Min(far, 4 * S.BodyLength) / len;
			if (!sought && ((a.X - wayX[i]) * dx + (a.Y - wayY[i]) * dy) / len > -S.BodyLength && Posts.Open(a, a.X + dx * see, a.Y + dy * see)) { ways[i] = null; wayTill[i] = Time; return; }   // no longer in the dead end, and straight on is free
			while (w.Count > 0 && (Dist(w[0] - a.X, w[1] - a.Y) < S.BodyLength || w.Count > 2 && Posts.Open(a, w[2], w[3]))) w.RemoveRange(0, 2);
			if (w.Count == 0) { ways[i] = null; wayTill[i] = Time + (sought ? 1 : 0); return; }   // none: again in a second
			dx = w[0] - a.X; dy = w[1] - a.Y; far = Dist(dx, dy); dx /= far; dy /= far;
			// no faster than it can turn in to the corner, and round it to the next
			want = Math.Min(want, Math.Sqrt(S.LateralAccel * far / (2 * Math.Max(1e-3, Math.Abs(Math.Sin(Math.Atan2(dy, dx) - a.Heading))))));
			if (w.Count > 2)
			{
				double nx = w[2] - w[0], ny = w[3] - w[1], sharp = 1 - (nx * dx + ny * dy) / Math.Max(Dist(nx, ny), 1e-6);
				if (sharp > 0.1) want = Math.Min(want, Math.Sqrt(S.LateralAccel * S.BodyLength / sharp + 2 * S.Accel * Math.Max(0, far - S.BodyLength)));
			}
		}

		bool Room(double x, double y) => Posts == null || Posts.Free(x, y);

		bool Open(in Animal a, double heading, double look) => Habitable(a.X + Math.Cos(heading) * look, a.Y + Math.Sin(heading) * look);

		void PickTarget(ref Animal a, AnimalState state = AnimalState.Walk, int me = -1)
		{
			AnchorAt(Time, out double ax, out double ay);
			double radius = state == AnimalState.Stalk ? S.Range : AtBody ? 3 * S.BodyLength : spread;
			if (S.Medium == Medium.Air) { ax = GroupX; ay = GroupY; }   // fliers feed round where they landed
			// grazers spread along the way their grazing area drifts and in loose clumps: an even disc made standing herds look
			// round (2026-12-10)
			bool shaped = state == AnimalState.Walk && S.Medium == Medium.Land;
			AnchorAt(Time + 30, out double bx, out double by);
			double ang = patchX != null ? Onward(Time) : Math.Abs(bx - ax) + Math.Abs(by - ay) > 1e-6 ? Math.Atan2(by - ay, bx - ax) : p1;
			Family f = shaped && me >= 0 && families != null ? families[familyOf[me]] : null; double fx = 0, fy = 0;
			if (f != null)
			{
				MoveOn(f); PlaceOf(f, ang, out fx, out fy);
				if (f.Lies && Dist(a.X - ax - fx, a.Y - ay - fy) < 1.5 * RadiusOf(f)) { a.State = AnimalState.Rest; a.Timer = Math.Max(5, f.Until - Time + 20 * rng.NextDouble()); return; }
			}
			a.ToFood = shaped && ToPlant(ref a); if (a.ToFood) return;
			for (int k = 0; k < 8; k++)
			{
				if (k == 4) ax = ay = 0;   // its grazing area has drifted onto ground it can't live on: back round its own spot, which spawning checked
				double r = radius * Math.Sqrt(rng.NextDouble()), t = rng.NextDouble() * 2 * Math.PI;
				double x = ax + r * Math.Cos(t), y = ay + r * Math.Sin(t);
				int mate = shaped ? rng.Next(A.Length) : 0;   // no extra draw for others: their random runs stay as tested
				double c = Math.Cos(ang), sn = Math.Sin(ang);
				if (shaped && k == 0 && rng.NextDouble() < 0.85 && (f != null ? Dist(a.X - ax - fx, a.Y - ay - fy) < 1.3 * RadiusOf(f) : Dist(((a.X - ax) * c + (a.Y - ay) * sn) / 1.6, ((a.Y - ay) * c - (a.X - ax) * sn) / 0.6) < radius))
				{
					// inside the herd it feeds on ahead, a few lengths at a time (each walked right across the herd: 77 % of the time)
					double on = a.Heading + (rng.NextDouble() + rng.NextDouble() - 1) * 1.4, far = S.BodyLength * (1 + 3 * rng.NextDouble());
					x = a.X + far * Math.Cos(on); y = a.Y + far * Math.Sin(on);
				}
				else if (f != null) { r *= RadiusOf(f) / radius; x = ax + fx + r * Math.Cos(t); y = ay + fy + r * Math.Sin(t); }   // round its family's place
				else if (shaped && k < 4 && rng.NextDouble() < 0.5 && A[mate].Alive)
				{
					double d = S.BodyLength * (1.5 + 2.5 * rng.NextDouble());   // beside a herd-mate
					x = A[mate].X + d * Math.Cos(t); y = A[mate].Y + d * Math.Sin(t);
				}
				else if (shaped)
				{
					double u = 1.6 * r * Math.Cos(t), v = 0.6 * r * Math.Sin(t);   // an ellipse, about the disc's area
					x = ax + u * c - v * sn; y = ay + u * sn + v * c;
				}
				if (!Habitable(x, y) || !Room(x, y) || f != null && !Elbow(f, me, x, y, S.BodyLength * Apart * (1 - 0.12 * k))) continue;
				a.TargetX = x; a.TargetY = y; a.State = state;
				if (state == AnimalState.Walk) a.Timer = 60;
				return;
			}
			if (state == AnimalState.Walk) a.Timer = 5;   // nowhere to go: keep grazing
		}

		/// <summary>Other herds on the ground close by, whose animals keep out of each other's bodies too (set by Ecosystem).</summary>
		internal readonly List<Guest> Guests = new List<Guest>();
		internal struct Guest { public Herd Herd; public double X, Y; }   // X, Y: added to a place in this herd's frame gives the other's

		// 0.6 of both lengths together keeps two bodies apart. The much bigger one does not step aside; a sleeper stays lying.
		void AsideFor(int i, ref double px, ref double py)
		{
			if (A[i].Z > 0.3 || A[i].State == AnimalState.Rest || A[i].State == AnimalState.Chase || A[i].State == AnimalState.Stalk) return;
			foreach (Guest g in Guests)
			{
				Herd h = g.Herd; if (S.BodyLength > 3 * h.S.BodyLength) continue;
				double x = A[i].X + g.X, y = A[i].Y + g.Y, min = 0.6 * (S.BodyLength + h.S.BodyLength);   // at most 2.4 of its lengths: within the 3 x 3 cells
				long cx = (long)Math.Floor(x / h.cell), cy = (long)Math.Floor(y / h.cell);
				for (long gx = cx - 1; gx <= cx + 1; gx++)
					for (long gy = cy - 1; gy <= cy + 1; gy++)
					{
						long k = Key(gx, gy);
						for (int j = h.cellHead[h.Slot(k)]; j >= 0; j = h.cellNext[j])
						{
							if (h.cellOf[j] != k || !h.A[j].Alive || h.A[j].Z > 0.3 || h.A[j].State == AnimalState.Chase || h.A[j].State == AnimalState.Stalk) continue;   // a hunter at work is not politely made room for
							double ox = x - h.A[j].X, oy = y - h.A[j].Y, d = Dist(ox, oy);
							if (d < min && d > 1e-6) { px += ox / d * (min - d) / min; py += oy / d * (min - d) / min; }
						}
					}
			}
		}

		// neighbours closer than 1.2 body lengths push the animal away (and get it moving if it stood); fliers keep more room
		void Separate(int i, ref double dx, ref double dy, ref double want)
		{
			if (Duelling(i)) return;   // the others make room for the two: pushed by a third, one stepped into the other
			double px = 0, py = 0, min = S.BodyLength * (Airborne(A[i]) ? 3 : 1.2);
			long cx = (long)Math.Floor(A[i].X / cell), cy = (long)Math.Floor(A[i].Y / cell);
			for (long gx = cx - 1; gx <= cx + 1; gx++)
				for (long gy = cy - 1; gy <= cy + 1; gy++)
				{
					long k = Key(gx, gy);
					for (int j = cellHead[Slot(k)]; j >= 0; j = cellNext[j])
					{
						if (cellOf[j] != k || j == i || !A[j].Alive) continue;
						double ox = A[i].X - A[j].X, oy = A[i].Y - A[j].Y, oz = A[i].Z - A[j].Z, d = Math.Sqrt(ox * ox + oy * oy + oz * oz);
						if (d < (Kin(i, j) ? 0.6 * min : min) && d > 1e-6) { px += ox / d * (min - d) / min; py += oy / d * (min - d) / min; }
					}
				}
			if (Guests.Count > 0) AsideFor(i, ref px, ref py);
			if (px == 0 && py == 0) return;
			double len = Dist(dx, dy);
			if (len > 1e-6) { dx /= len; dy /= len; }
			if (A[i].State == AnimalState.Alert) dx = dy = 0;   // straight apart, then it faces the threat again (two side by side walked at it together)
			dx += px * 2; dy += py * 2;
			want = Math.Max(want, S.WalkSpeed * 0.6);
		}

		// within one cell of animal i: the summed heading of those fleeing (hx, hy) and the centre of all of them (lx, ly)
		void Local(int i, out double hx, out double hy, out double lx, out double ly, out int n)
		{
			hx = hy = lx = ly = 0; n = 0;
			long cx = (long)Math.Floor(A[i].X / cell), cy = (long)Math.Floor(A[i].Y / cell);
			for (long gx = cx - 1; gx <= cx + 1; gx++)
				for (long gy = cy - 1; gy <= cy + 1; gy++)
				{
					long k = Key(gx, gy);
					for (int j = cellHead[Slot(k)]; j >= 0; j = cellNext[j])
					{
						if (cellOf[j] != k || j == i || !A[j].Alive || Dist(A[i].X - A[j].X, A[i].Y - A[j].Y) > cell) continue;
						lx += A[j].X; ly += A[j].Y; n++;
						if (A[j].State == AnimalState.Flee) { hx += Math.Cos(A[j].Heading); hy += Math.Sin(A[j].Heading); }
					}
				}
			if (n > 0) { lx /= n; ly /= n; }
		}

		long CellKey(double x, double y) => Key((long)Math.Floor(x / cell), (long)Math.Floor(y / cell));
		int Slot(long key) => (int)(((ulong)key * 0x9E3779B97F4A7C15UL) >> 40) & (cellHead.Length - 1);
		static long Key(long gx, long gy) => (gx << 32) ^ (gy & 0xffffffffL);

		/// <summary>Physical step. The turn rate eases towards the rate that reaches the wanted heading without overshoot,
		/// changing by at most YawAccel; a turning animal can't go faster than LateralAccel / turn rate; velocity stays along the heading.</summary>
		void Move(ref Animal a, double dx, double dy, double want, double dt)
		{
			double wantRate = 0;
			bool aloft = S.Medium == Medium.Air && a.Z > 1.5;
			double strike = a.Lunge > 0 ? 3 : 1;   // a swimmer's lunge: three times its acceleration, grip and turn
			if (Dist(dx, dy) > 1e-6)
			{
				double diff = Wrap(Math.Atan2(dy, dx) - a.Heading);
				if (!aloft) want *= Math.Max(S.Medium == Medium.Water && (a.State == AnimalState.Walk || a.State == AnimalState.Alert) ? 0.5 : 0, Math.Cos(diff));   // brake into a hard turn (a flier banks round instead, a swimmer at ease glides through it)
				bool calm = S.Medium == Medium.Land && (a.State == AnimalState.Graze || a.State == AnimalState.Walk || a.State == AnimalState.Rest);   // no pirouettes
				double maxRate = Math.Min(calm ? Math.Min(0.4 * S.PivotRate, Math.PI / 3) : S.PivotRate * strike, S.LateralAccel * strike / Math.Max(a.Speed, 1e-3));
				// can still stop turning in time; the last small error closed over two steps: the braking curve alone overshot it every
				// step and the turn flipped side each frame (birds rolled side to side in game)
				wantRate = Math.Sign(diff) * Math.Min(Math.Min(maxRate, Math.Sqrt(2 * S.YawAccel * strike * Math.Abs(diff))), Math.Abs(diff) / (2 * dt));
			}
			else if (!aloft) want = 0;
			a.YawRate += Clamp(wantRate - a.YawRate, -S.YawAccel * strike * dt, S.YawAccel * strike * dt);
			if (Math.Abs(a.YawRate) > 1e-6) want = Math.Min(want, Math.Max(S.LateralAccel * strike / Math.Abs(a.YawRate), aloft ? S.MinFlySpeed : 0));
			double push = aloft && strike > 1 ? S.Accel + 5 : S.Accel * strike;   // a stoop: its wings and half its weight
			a.Speed += Clamp(want - a.Speed, -push * dt, push * dt);
			if (aloft && Math.Abs(a.YawRate) > 1e-6) a.YawRate = Clamp(a.YawRate, -S.LateralAccel * strike / a.Speed, S.LateralAccel * strike / a.Speed);   // can't slow below stall: the turn widens instead
			a.Heading = Wrap(a.Heading + a.YawRate * dt);
			a.Stamina = Clamp(a.Stamina + (a.Speed > S.TrotSpeed * 1.05 ? -dt / S.Endurance : dt / S.Recovery), 0, 1);
			a.X += Math.Cos(a.Heading) * a.Speed * dt;
			a.Y += Math.Sin(a.Heading) * a.Speed * dt;
		}

		public static double Dist(double x, double y) => Math.Sqrt(x * x + y * y);
		static double Clamp(double v, double lo, double hi) => v < lo ? lo : v > hi ? hi : v;
		internal static double Wrap(double a) { while (a > Math.PI) a -= 2 * Math.PI; while (a < -Math.PI) a += 2 * Math.PI; return a; }
	}
}
