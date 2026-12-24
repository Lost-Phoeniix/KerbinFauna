// Pure C#: all live herds near the craft in one shared flat frame. Predators find and catch prey of other herds,
// prey notice predators (late when stalked), and outside threats reach every herd.
using System;
using System.Collections.Generic;

namespace KerbinFauna.Logic
{
	public sealed class Ecosystem
	{
		public sealed class Member
		{
			public Herd Herd;
			public SpeciesDef Species;
			public object Tag;                // game side data
			public double OffsetX, OffsetY;   // herd frame -> shared frame
			public Member With;               // the herd it goes with (`follows`): what scares one of the two makes the other look
			public bool OwnsMotion;           // its own behaviour (a pack's code) moves it: the herd's step is left out
			public double Every;              // s between its steps while nothing much happens (0: every frame), for herds far from the eye
			internal double Owed;             // s it hasn't been stepped
			internal double X, Y, Reach = double.PositiveInfinity;   // its animals lie within Reach of here (its own frame), at most half a second ago
			internal int Serial;
		}

		public readonly List<Member> Members = new List<Member>();
		/// <summary>An animal was killed by a fauna predator: prey member, animal index, predator species.</summary>
		public Action<Member, int, SpeciesDef> Killed;
		int serials;
		readonly Random rng = new Random(7);
		// a creeping predator is seen at this fraction of the prey's usual distances; how late varies with cover and luck
		const double StalkSeenMin = 0.095, StalkSeenMax = 0.23;
		double coupleTimer;

		public Member Add(Herd h, SpeciesDef s, object tag, double offX, double offY)
		{
			var m = new Member { Herd = h, Species = s, Tag = tag, OffsetX = offX, OffsetY = offY, Serial = ++serials }; m.Owed = m.Serial % 5 * 0.02;   // far herds take turns
			if (s.Stats.Diet == Diet.Predator)
			{
				h.FindPrey = (double x, double y, double r, out double px, out double py, out double pz, out double vx, out double vy, out long id, out bool charge) => FindPrey(m, x, y, r, out px, out py, out pz, out vx, out vy, out id, out charge);
				h.Catch = (id, ci) => CatchPrey(m, id, ci);
			}
			Members.Add(m);
			return m;
		}

		public void Remove(Member m) { Members.Remove(m); foreach (Member q in Members) q.Herd.Guests.RemoveAll(g => g.Herd == m.Herd); }

		const double Heard = 150;   // m between two herds: a call of 95 dB at 1 m is over 50 dB there
		static void Tell(Member from, Member to)
		{
			if (from.Herd.ThreatTimer > 0) to.Herd.Threaten(from.Herd.ThreatX + from.OffsetX - to.OffsetX, from.Herd.ThreatY + from.OffsetY - to.OffsetY, 8, 1e5, alertOnly: true);
		}

		public void Step(double dt, double time)
		{
			foreach (Member m in Members)
			{
				if (m.OwnsMotion) { m.Herd.Rest(dt); continue; }
				if (m.Every <= 0) m.Owed = 0;   // just come near: what it was owed is a tenth of a second at most
				m.Owed += dt;
				if (m.Every > 0 && !m.Herd.Busy && m.Owed < m.Every) continue;
				for (; m.Owed > 1e-9; m.Owed -= Math.Min(m.Owed, 0.1)) m.Herd.Step(Math.Min(m.Owed, 0.1), time - Math.Max(0, m.Owed - 0.1));
				m.Owed = 0;
			}
			coupleTimer -= dt;
			if (coupleTimer > 0) return;
			coupleTimer = 0.5;
			foreach (Member m in Members) { Circle(m); m.Herd.Guests.Clear(); }
			foreach (Member m in Members) if (Walks(m)) foreach (Member q in Members) if (q != m && Walks(q) && Gap(m, q) < 20) m.Herd.Guests.Add(new Herd.Guest { Herd = q.Herd, X = m.OffsetX - q.OffsetX, Y = m.OffsetY - q.OffsetY });
			foreach (Member m in Members) if (m.Species.Scavenger) Scavenge(m);
			foreach (Member m in Members) if (m.With != null) { Tell(m, m.With); Tell(m.With, m); }
			// a herd that bolts is heard: others near by, of whatever kind, look up too (hearsay raises nobody further)
			foreach (Member m in Members)
				if (m.Herd.ThreatTimer > 0 && m.Herd.Busy && m.Species.Stats.Medium != Medium.Water)
					foreach (Member q in Members) if (q != m && q.Species.Stats.Medium != Medium.Water && q.Herd.ThreatTimer <= 0 && Gap(m, q) < Heard) Tell(m, q);
			// prey watch predators: a chase is seen at the full distances, a stalker late, an idle one only watched
			foreach (Member p in Members)
			{
				if (p.Species.Stats.Diet != Diet.Predator) continue;
				foreach (Member q in Members)
				{
					if (Gap(p, q) > Math.Max(q.Herd.Mobbing ? 2000 : 0, Math.Max(q.Species.Stats.AlertRadius, q.Species.Stats.FleeRadius)) || !Hunts(p.Species, q.Species) && !Feared(p.Species, q.Species)) continue;
					foreach (Animal a in p.Herd.A)
					{
						if (!a.Alive || a.State == AnimalState.Rest) continue;   // one asleep alarms nobody (a herd stared at it all day)
						double x = a.X + p.OffsetX - q.OffsetX, y = a.Y + p.OffsetY - q.OffsetY;
						if (p.Species.Stats.Medium == Medium.Air && Herd.Airborne(a) && a.State != AnimalState.Chase && q.Species.Stats.Medium == Medium.Air && q.Herd.Mob(x, y, a.Z, a.Heading, a.Speed)) p.Herd.DrivenOff(q.X + q.OffsetX - p.OffsetX, q.Y + q.OffsetY - p.OffsetY);
						else if (p.Species.Stats.Medium == Medium.Air && Herd.Airborne(a)) { if (a.State == AnimalState.Chase) q.Herd.Threaten(x, y, 8, 0, 0.75, hold: true); }   // soaring it scares nothing; a stoop from above is seen a little late (offline: a quarter of the dives on dunewings end in a kill, as raptors')
						else if (a.State == AnimalState.Chase) q.Herd.Threaten(x, y, 8, hold: true);
						else if (a.State == AnimalState.Stalk) q.Herd.Threaten(x, y, 8, 0, StalkSeenMin + rng.NextDouble() * (StalkSeenMax - StalkSeenMin), hold: true);
						else q.Herd.Threaten(x, y, 5, 0, 0.5, true);
					}
				}
			}
		}

		const double SeesBody = 2500, Peck = 1e-4;   // m: a soaring bird sees one from so far; what it takes in half a second, of its own weight

		// the nearest body on land no hunter is eating at: the flock goes there and eats
		void Scavenge(Member m)
		{
			Member at = null; int which = -1; double best = SeesBody;
			foreach (Member q in Members)
			{
				if (q.Species.Stats.Medium != Medium.Land || q.Species.SeaFloor) continue;
				for (int i = 0; i < q.Herd.A.Length; i++)
				{
					Animal a = q.Herd.A[i];
					if (!a.Carcass || a.Goal < 2 * Herd.Bones || a.Timer > Herd.Lies || a.Speed > 0 || a.Z != 0) continue;
					double d = Herd.Dist(a.X + q.OffsetX - m.X - m.OffsetX, a.Y + q.OffsetY - m.Y - m.OffsetY);
					if (d < best) { best = d; at = q; which = i; }
				}
			}
			if (at == null) return;
			ref Animal b = ref at.Herd.A[which]; double x = b.X + at.OffsetX, y = b.Y + at.OffsetY;
			foreach (Member p in Members)   // the killers eat first
				if (p.Species.Stats.Diet == Diet.Predator && p.Species.Stats.Medium == Medium.Land)
					foreach (Animal a in p.Herd.A) if (a.Alive && a.State != AnimalState.Rest && Herd.Dist(a.X + p.OffsetX - x, a.Y + p.OffsetY - y) < 1.5 * m.Species.Stats.FleeRadius) return;
			if (!m.Herd.Carrion(x - m.OffsetX, y - m.OffsetY)) return;
			b.Goal -= m.Herd.AliveCount * m.Species.Mass * Peck / at.Species.Mass; b.Left = Math.Min(b.Left, Math.Max(b.Goal, b.Left - 0.001));
		}

		// its animals stand and walk on the ground among others (ants keep to their trails, under everybody's feet)
		static bool Walks(Member m) => m.Species.Stats.Medium != Medium.Water && !m.Species.SeaFloor && !m.Species.Plant && m.Species.Trails == 0 && !m.OwnsMotion;

		static void Circle(Member m)
		{
			double x = 0, y = 0, r = 0; int n = 0;
			foreach (Animal a in m.Herd.A) if (a.Alive) { x += a.X; y += a.Y; n++; }
			if (n == 0) { m.Reach = double.NegativeInfinity; return; }
			m.X = x / n; m.Y = y / n;
			foreach (Animal a in m.Herd.A) if (a.Alive) r = Math.Max(r, (a.X - m.X) * (a.X - m.X) + (a.Y - m.Y) * (a.Y - m.Y));
			m.Reach = Math.Sqrt(r);
		}

		// m between the two herds' nearest animals, at least
		static double Gap(Member p, Member q) => Herd.Dist(p.X + p.OffsetX - q.X - q.OffsetX, p.Y + p.OffsetY - q.Y - q.OffsetY) - p.Reach - q.Reach;

		/// <summary>A sound of `level` dB at 1 m from (x, y) in the shared frame, heard in air or under water.</summary>
		public void Hear(double x, double y, double level, bool underwater, double up = 0)
		{
			foreach (Member m in Members)
				if ((m.Species.Stats.Medium == Medium.Water || m.Species.SeaFloor) == underwater) m.Herd.Hear(x - m.OffsetX, y - m.OffsetY, level, underwater ? Noise.WaterAbsorb : Noise.AirAbsorb, up);
		}

		/// <summary>Prey on its list that a land predator can run down: its top speed (measured from the clips in game) at least 1.1 times
		/// the prey's. Slower, it never caught one in KSP (2026-12-10); offline with the game's speeds a lurcher on h04 (0.92 of its speed)
		/// and a zerx on h02 (0.98) killed in none of 10 hunts, a gloamer on prey at 0.9 in 72 %. Swimmers lunge, so they keep their list;
		/// a flying one stoops faster than anything runs, on prey no heavier than itself.</summary>
		public static bool Hunts(SpeciesDef predator, SpeciesDef prey) =>
			!prey.Unique && Catalogue.Eats(predator, prey) && (predator.Stats.Medium == Medium.Air ? prey.Stats.Medium != Medium.Water && !prey.SeaFloor && prey.Mass <= predator.Mass : predator.Stats.Medium == Medium.Water || prey.SeaFloor == predator.SeaFloor && prey.Stats.RunSpeed <= 0.9 * predator.Stats.RunSpeed);   // a walker on the sea bed and one on land never meet

		/// <summary>A land predator that eats this prey but can't run it down: it never hunts it, yet the prey watches it.</summary>
		public static bool Feared(SpeciesDef predator, SpeciesDef prey) =>
			predator.Stats.Medium == Medium.Land && prey.Stats.Medium != Medium.Water && prey.SeaFloor == predator.SeaFloor && !prey.Unique && Catalogue.Eats(predator, prey);

		/// <summary>Too fast for it, all but the old and lame ones of a herd (Animal.Weak): those it hunts.</summary>
		public static bool HuntsWeak(SpeciesDef predator, SpeciesDef prey) => Feared(predator, prey) && Herd.Lame * prey.Stats.RunSpeed <= 0.9 * predator.Stats.RunSpeed;

		/// <summary>A land predator takes only prey on the ground; a water predator only swimmers; a flying one both birds and land animals.</summary>
		public static bool Reachable(SpeciesStats pred, SpeciesStats prey, in Animal a) =>
			pred.Medium == Medium.Water ? prey.Medium == Medium.Water : prey.Medium != Medium.Water && !Herd.Afloat(prey, a) && (pred.Medium == Medium.Air || !Herd.Airborne(a));

		/// <summary>A threat in the shared frame (a craft, another mod's creature); `scale` shrinks the distances (a craft they are used to).</summary>
		public void Threaten(double x, double y, double seconds, double radius = 0, double scale = 1, bool alertOnly = false, double up = 0)
		{
			foreach (Member m in Members) m.Herd.Threaten(x - m.OffsetX, y - m.OffsetY, seconds, radius, scale, alertOnly, up);
		}

		/// <summary>The lead (m) a land predator starting from a creep can make up on this prey before it is spent: its extra speed over the
		/// four fifths of its breath it holds it, and what the prey loses noticing it (about 0.7 s) and getting up to speed, less what it
		/// loses itself. From further it ran itself out short of the prey every time (KSP 2026-12-12). Swimmers lunge: no limit.</summary>
		public static double Closes(SpeciesStats p, SpeciesStats q, in Animal a)
		{
			if (p.Medium == Medium.Water) return double.MaxValue;
			double top = q.RunSpeed * (a.Weak ? Herd.Lame : 1), slower = Math.Max(0, top - a.Speed);
			return 0.8 * p.Endurance * (p.RunSpeed - top) + (a.State == AnimalState.Flee ? 0 : 0.7 * top)
				+ slower * slower / (2 * q.Accel) - p.RunSpeed * p.RunSpeed / (2 * p.Accel) + p.BodyLength;
		}

		bool FindPrey(Member p, double x, double y, double radius, out double px, out double py, out double pz, out double vx, out double vy, out long id, out bool charge)
		{
			px = py = pz = vx = vy = 0; id = -1; charge = false;
			double sx = x + p.OffsetX, sy = y + p.OffsetY, best = radius;
			// a body lying there before anything it has to run down
			if (p.Species.Stats.Medium == Medium.Land)
				foreach (Member q in Members)
				{
					if (q.Species.Stats.Medium == Medium.Water || q.Species.SeaFloor != p.Species.SeaFloor || !Catalogue.Eats(p.Species, q.Species)) continue;
					for (int i = 0; i < q.Herd.A.Length; i++)
					{
						Animal a = q.Herd.A[i];
						double ax = a.X + q.OffsetX, ay = a.Y + q.OffsetY, d = Herd.Dist(ax - sx, ay - sy);
						if (!a.Carcass || a.Goal < 2 * Herd.Bones || a.Timer > Herd.Lies || a.Speed > 0 || a.Z > 0 || d >= best || !p.Herd.Habitable(ax - p.OffsetX, ay - p.OffsetY)) continue;
						best = d; px = ax - p.OffsetX; py = ay - p.OffsetY; id = ((long)q.Serial << 32) | (uint)i; charge = d < 3 * p.Species.Stats.BodyLength;
					}
				}
			if (id >= 0) return true;
			foreach (Member q in Members)
			{
				bool any = Hunts(p.Species, q.Species);
				if (Herd.Dist(q.X + q.OffsetX - sx, q.Y + q.OffsetY - sy) - q.Reach - 20 > best || !any && !HuntsWeak(p.Species, q.Species)) continue;   // 20 m: what anything moves in half a second
				for (int i = 0; i < q.Herd.A.Length; i++)
				{
					Animal a = q.Herd.A[i];
					if (!a.Alive || !any && !a.Weak || q.Herd.Young(i) || !Reachable(p.Species.Stats, q.Species.Stats, a)) continue;
					double ax = a.X + q.OffsetX, ay = a.Y + q.OffsetY, d = Herd.Dist(ax - sx, ay - sy);
					if (d >= best) continue;
					best = d; px = ax - p.OffsetX; py = ay - p.OffsetY; pz = a.Z; id = ((long)q.Serial << 32) | (uint)i;
					// from its chase radius, or twice that once spotted (now or never), but never from further than it can win from
					SpeciesStats s = p.Herd.S;
					charge = d < Math.Min(Closes(s, q.Herd.S, a), a.State == AnimalState.Alert || a.State == AnimalState.Flee ? 2 * s.ChaseRadius : s.ChaseRadius);
					vx = Math.Cos(a.Heading) * a.Speed; vy = Math.Sin(a.Heading) * a.Speed;
				}
			}
			return id >= 0;
		}

		/// <summary>Game side: does predator p's animal ci really have prey q's animal qi in its jaws right now (prey drawn where the
		/// logic doesn't put them, such as a GPU school)? Null: the logic's word goes.</summary>
		public Func<Member, int, Member, int, bool> ConfirmCatch;

		bool CatchPrey(Member p, long id, int ci)
		{
			int serial = (int)(id >> 32), i = (int)(id & 0xFFFFFFFF);
			foreach (Member q in Members)
			{
				if (q.Serial != serial || i >= q.Herd.A.Length || !q.Herd.A[i].Alive && !q.Herd.A[i].Carcass) continue;
				if (q.Herd.A[i].Carcass) { p.Herd.Eaten += Feed(p, q, i); return true; }
				if (ConfirmCatch != null && !ConfirmCatch(p, ci, q, i)) return false;
				q.Herd.Kill(i);
				q.Herd.Threaten(q.Herd.A[i].X, q.Herd.A[i].Y, 30);   // the rest bolt
				Killed?.Invoke(q, i, p.Species);
				p.Herd.Eaten += q.Species.Mass;
				if (q.Herd.A[i].Carcass) Feed(p, q, i);
				return true;
			}
			return false;
		}

		// what the group will eat of the body (kg), a sixth of their own weight, or their `meal`: it goes down over their eating time
		// shortcut: also if they are chased off it before; upgrade if anyone sees a body shrink alone
		static double Feed(Member p, Member q, int i)
		{
			SpeciesStats s = p.Species.Stats; int mouths = 0;
			foreach (Animal a in p.Herd.A) if (a.Alive) mouths++;
			ref Animal b = ref q.Herd.A[i];
			double kg = q.Species.Mass, take = Math.Min(b.Goal * kg, s.Meal > 0 ? s.Meal : mouths * p.Species.Mass / 6);
			b.Goal -= take / kg; b.Bite = (b.Left - b.Goal) / Math.Max(s.EatTime, 1);
			return take;
		}
	}
}
