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
			var m = new Member { Herd = h, Species = s, Tag = tag, OffsetX = offX, OffsetY = offY, Serial = ++serials };
			if (s.Stats.Diet == Diet.Predator)
			{
				h.FindPrey = (double x, double y, double r, out double px, out double py, out double vx, out double vy, out long id, out bool aware) => FindPrey(m, x, y, r, out px, out py, out vx, out vy, out id, out aware);
				h.Catch = id => CatchPrey(m, id);
			}
			Members.Add(m);
			return m;
		}

		public void Remove(Member m) => Members.Remove(m);

		public void Step(double dt, double time)
		{
			foreach (Member m in Members) m.Herd.Step(dt, time);
			coupleTimer -= dt;
			if (coupleTimer > 0) return;
			coupleTimer = 0.5;
			// prey watch predators: a chase is seen at the full distances, a stalker late, an idle one only watched
			foreach (Member p in Members)
			{
				if (p.Species.Stats.Diet != Diet.Predator) continue;
				foreach (Member q in Members)
				{
					if (!Catalogue.Eats(p.Species, q.Species)) continue;
					foreach (Animal a in p.Herd.A)
					{
						if (!a.Alive) continue;
						double x = a.X + p.OffsetX - q.OffsetX, y = a.Y + p.OffsetY - q.OffsetY;
						if (a.State == AnimalState.Chase) q.Herd.Threaten(x, y, 8);
						else if (a.State == AnimalState.Stalk) q.Herd.Threaten(x, y, 8, 0, StalkSeenMin + rng.NextDouble() * (StalkSeenMax - StalkSeenMin));
						else q.Herd.Threaten(x, y, 5, 0, 0.5, true);
					}
				}
			}
		}
		/// <summary>A sound of `level` dB at 1 m from (x, y) in the shared frame, heard in air or under water.</summary>
		public void Hear(double x, double y, double level, bool underwater)
		{
			foreach (Member m in Members)
				if ((m.Species.Stats.Medium == Medium.Water) == underwater) m.Herd.Hear(x - m.OffsetX, y - m.OffsetY, level, underwater ? Noise.WaterAbsorb : Noise.AirAbsorb);
		}

		/// <summary>A land predator takes only prey on the ground; a water predator only swimmers.</summary>
		public static bool Reachable(SpeciesStats pred, SpeciesStats prey, in Animal a) =>
			pred.Medium == Medium.Water ? prey.Medium == Medium.Water : prey.Medium != Medium.Water && !Herd.Airborne(a);

		/// <summary>A threat in the shared frame (a craft, another mod's creature).</summary>
		public void Threaten(double x, double y, double seconds, double radius = 0)
		{
			foreach (Member m in Members) m.Herd.Threaten(x - m.OffsetX, y - m.OffsetY, seconds, radius);
		}

		bool FindPrey(Member p, double x, double y, double radius, out double px, out double py, out double vx, out double vy, out long id, out bool aware)
		{
			px = py = vx = vy = 0; id = -1; aware = false;
			double sx = x + p.OffsetX, sy = y + p.OffsetY, best = radius;
			foreach (Member q in Members)
			{
				if (!Catalogue.Eats(p.Species, q.Species)) continue;
				for (int i = 0; i < q.Herd.A.Length; i++)
				{
					Animal a = q.Herd.A[i];
					if (!a.Alive || !Reachable(p.Species.Stats, q.Species.Stats, a)) continue;
					double ax = a.X + q.OffsetX, ay = a.Y + q.OffsetY, d = Herd.Dist(ax - sx, ay - sy);
					if (d >= best) continue;
					best = d; px = ax - p.OffsetX; py = ay - p.OffsetY; id = ((long)q.Serial << 32) | (uint)i;
					aware = a.State == AnimalState.Alert || a.State == AnimalState.Flee;
					vx = Math.Cos(a.Heading) * a.Speed; vy = Math.Sin(a.Heading) * a.Speed;
				}
			}
			return id >= 0;
		}

		bool CatchPrey(Member p, long id)
		{
			int serial = (int)(id >> 32), i = (int)(id & 0xFFFFFFFF);
			foreach (Member q in Members)
			{
				if (q.Serial != serial || i >= q.Herd.A.Length || !q.Herd.A[i].Alive) continue;
				q.Herd.A[i].Alive = false;
				q.Herd.Threaten(q.Herd.A[i].X, q.Herd.A[i].Y, 30);   // the rest bolt
				Killed?.Invoke(q, i, p.Species);
				return true;
			}
			return false;
		}
	}
}
