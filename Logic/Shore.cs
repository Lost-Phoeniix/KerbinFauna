// Animals of land and water (waterDepth > 0): they lie on the beach and feed in the sea, by turns, and flee into it. One rule for the height
// of the feet, no modes to snap between: feet = max(ground, Z - Draft), with Z 0 at the surface and below it in a dive, so an animal wades
// until the water carries it, paddles, dives to the bottom to feed and comes up on its way to the next spot.
using System;

namespace KerbinFauna.Logic
{
	public sealed partial class Herd
	{
		/// <summary>Game side: the ground's height over the sea (m, negative under it) at (x, y), and under animal i as it is drawn (null: the first).</summary>
		public Func<double, double, double> Bed; public Func<int, double> BedOf;
		const double Bout = 1500;   // s on the beach, then as long in the water (marine iguanas: a feed of some ten minutes, then the sun)
		double seaX, seaY, lineX, lineY, lineAlong = double.NaN;   // the way out to sea; the spot on the waterline they keep to now

		bool Amphibious => S.WaterDepth > 0 && Bed != null;

		/// <summary>Animal i feeds in the water now; else it lies on the beach. They follow each other over ten minutes, not as one.</summary>
		public bool Wet(int i) => Awake && Math.Sin((Time + A[i].Lane * 300) * Math.PI / Bout + p1) > 0;

		// the waterline where the herd has wandered to along the coast; round its own spot where the coast bends away
		void Shoreline()
		{
			if (seaX == 0 && seaY == 0)
			{
				for (int k = 0; k < 16; k++) { double t = k * Math.PI / 8, b = Clamp(Bed(60 * Math.Cos(t), 60 * Math.Sin(t)), -5, 5); seaX -= b * Math.Cos(t); seaY -= b * Math.Sin(t); }
				double l = Math.Max(Dist(seaX, seaY), 1e-9); seaX /= l; seaY /= l;
			}
			AnchorAt(Time, out double along, out _);
			if (Math.Abs(along - lineAlong) < 10) return;
			lineAlong = along;
			for (int half = 0; half < 6; half++, along = half == 5 ? 0 : along / 2)
			{
				double x = -seaY * along, y = seaX * along, first = Bed(x, y), way = first > 0 ? 1 : -1;   // from land out to sea, from the sea in
				for (double d = 10; d <= 200; d += 10)
				{
					if (Bed(x + way * d * seaX, y + way * d * seaY) > 0 == first > 0) continue;
					double a = d - 10, b = d; for (int k = 0; k < 6; k++) { double m = (a + b) / 2; if (Bed(x + way * m * seaX, y + way * m * seaY) > 0 == first > 0) a = m; else b = m; }
					lineX = x + way * b * seaX; lineY = y + way * b * seaY; return;
				}
			}
			lineX = lineY = 0;
		}

		// the way to the nearest water from where it stands, not back past the threat (awayX, awayY: straight away from it); none when it is deep enough.
		// One way for the whole herd ran them along the sand at a winding coast (KSP 2026-12-23)
		void ToSea(ref Animal a, double awayX, double awayY)
		{
			if (a.Bed < -0.6 * S.WaterDepth) { a.UpX = a.UpY = 0; return; }
			if ((a.UpX != 0 || a.UpY != 0) && rng.Next(8) > 0) return;   // the heights are dear: now and then is enough
			a.UpX = a.UpY = 0;
			for (double r = 5; r <= 80; r *= 2)
			{
				double least = Math.Min(a.Bed, 0) - 0.5 * S.Draft;
				for (int k = 0; k < 16; k++)
				{
					double c = Math.Cos(k * Math.PI / 8), s = Math.Sin(k * Math.PI / 8); if (c * awayX + s * awayY < (r > 20 ? 0.4 : 0.2)) continue;   // a far one only if it leads away
					double bed = Bed(a.X + r * c, a.Y + r * s); if (bed < least && bed > -S.WaterDepth) { least = bed; a.UpX = c; a.UpY = s; }
				}
				if (a.UpX != 0 || a.UpY != 0) return;
			}
		}

		// a spot in the water or on the beach for animal i
		bool ShoreSpot(int i, bool wet, out double x, out double y)
		{
			Shoreline(); x = lineX; y = lineY;
			for (int k = 0; k < 16; k++)
			{
				if (wet && k < 6 && A[i].Bed < -0.3 * S.Draft) { double t = rng.NextDouble() * 2 * Math.PI, r = S.BodyLength * (2 + 8 * rng.NextDouble()); x = A[i].X + r * Math.Cos(t); y = A[i].Y + r * Math.Sin(t); }   // feeds on near by
				else
				{
					double along = spread * (2 * rng.NextDouble() - 1), out_ = wet ? 2 + 60 * rng.NextDouble() / (1 + k / 4) : -(1 + (2 + 6 * S.BodyLength) * rng.NextDouble());
					x = lineX - seaY * along + seaX * out_; y = lineY + seaX * along + seaY * out_;
				}
				double bed = Bed(x, y);
				if ((wet ? bed < -0.5 * S.Draft : bed > 0.1 && bed < 8) && Habitable(x, y) && Room(x, y)) return true;
			}
			return false;
		}

		void ToShoreSpot(ref Animal a, int i)
		{
			bool wet = Wet(i);
			if (!ShoreSpot(i, wet, out double x, out double y)) { a.Timer = 5; if (a.Bed > 0 && !wet) { a.State = AnimalState.Rest; a.Timer = 60; } return; }
			a.TargetX = x; a.TargetY = y; a.State = AnimalState.Walk; a.Settle = !wet; a.Timer = 20 + 3 * Dist(x - a.X, y - a.Y) / Math.Min(S.WalkSpeed, S.SwimSpeed);
		}

		// where they are at this time of day, unseen: at the start and after a time warp
		void PlaceAshore()
		{
			lineAlong = double.NaN;
			for (int i = 0; i < A.Length; i++)
			{
				if (!A[i].Alive) continue;
				A[i].Bed = 0; bool wet = Wet(i), found = ShoreSpot(i, wet, out double x, out double y);
				A[i].X = x; A[i].Y = y; A[i].Bed = Bed(x, y); A[i].Z = 0; A[i].State = wet && found ? AnimalState.Graze : AnimalState.Rest; A[i].Timer = 60 * rng.NextDouble();
			}
		}

		// its share under water slows it to a swim; feeding and fleeing it goes down, else it comes up
		void Wade(ref Animal a, int i, ref double want, double dt)
		{
			a.Bed = BedOf != null ? BedOf(i) : Bed(a.X, a.Y);
			double wet = Clamp(-a.Bed / S.Draft, 0, 1), floor = S.Sinks ? 0 : Math.Min(0, a.Bed + S.Draft), down = a.State == AnimalState.Graze || a.State == AnimalState.Flee ? floor : 0;
			a.Z = Math.Max(floor, a.Z + Clamp(down - a.Z, -S.ClimbRate * dt, S.ClimbRate * dt));
			double swim = S.SwimSpeed * (a.State == AnimalState.Flee ? 2.5 : 1), most = S.RunSpeed + (swim - S.RunSpeed) * wet;
			want = Math.Min(want, most);
			if (a.Speed > most) a.Speed = Math.Max(most, a.Speed - 1.5 * wet * a.Speed * dt);   // the water brakes what comes in running
		}

		/// <summary>It floats or dives: no land hunter gets at it.</summary>
		public static bool Afloat(SpeciesStats s, in Animal a) => s.WaterDepth > 0 && a.Bed < -0.8 * s.Draft;
	}
}
