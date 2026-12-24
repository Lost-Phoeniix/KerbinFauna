// Ants and the like: each walks one of a few winding trails from the nest to where it feeds and back, keeps right, and is gone into the nest
// for a while in between. At night no new ones come out; when something comes near they all run home.
using System;

namespace KerbinFauna.Logic
{
	public sealed class Trails
	{
		public const int Points = 48;
		readonly double[][] px, py; readonly double step;   // m between two points
		readonly double[] way, wait, lane, side, fx, fy; readonly int[] on, dir;   // m from the nest; s it still stays; its lane, and how far to that side it is now; its own feeding spot; its trail; 1 out, -1 home
		readonly Random rng; readonly SpeciesStats S;

		public double Length => step * (Points - 1);
		public int Count => px.Length;
		/// <summary>Point j of trail k (herd's frame, m), and how clearly the ground is worn there: least where they part to feed.</summary>
		public double Track(int k, int j, out double x, out double y) { x = px[k][j]; y = py[k][j]; return Math.Max(0, Math.Min(1, (Length - j * step) / Part)); }

		/// <param name="open">ground they can cross (herd's frame, m); a trail ends before the first that isn't</param>
		public Trails(SpeciesStats s, Animal[] a, int trails, int seed, Func<double, double, bool> open)
		{
			S = s; rng = new Random(seed); step = Math.Max(s.Range, 4 * s.BodyLength) / (Points - 1); int n = a.Length;
			px = new double[Math.Max(1, trails)][]; py = new double[px.Length][];
			double first = rng.NextDouble() * 2 * Math.PI;
			for (int k = 0; k < px.Length; k++)
			{
				px[k] = new double[Points]; py[k] = new double[Points];
				double h = first + 2 * Math.PI * (k + 0.6 * rng.NextDouble()) / px.Length, bend = 0, x = 0, y = 0;
				for (int j = 1; j < Points; j++)
				{
					bend = 0.85 * bend + 0.35 * (rng.NextDouble() - 0.5); h += bend;
					double nx = x + step * Math.Cos(h), ny = y + step * Math.Sin(h);
					if (open(nx, ny)) { x = nx; y = ny; }   // else the rest of it lies on this last spot
					px[k][j] = x; py[k][j] = y;
				}
			}
			way = new double[n]; wait = new double[n]; lane = new double[n]; side = new double[n]; fx = new double[n]; fy = new double[n]; on = new int[n]; dir = new int[n];
			int lanes = 2 * px.Length, row = (n + lanes - 1) / lanes;   // each trail out and home: as many in each, spread along it
			for (int i = 0; i < n; i++)
			{
				on[i] = i % px.Length; lane[i] = s.BodyWidth * (0.6 + 0.8 * rng.NextDouble());
				double r = 5 * s.BodyLength * Math.Sqrt(rng.NextDouble()), t = 2 * Math.PI * rng.NextDouble(); fx[i] = r * Math.Cos(t); fy[i] = r * Math.Sin(t);
				dir[i] = i % lanes < px.Length ? 1 : -1; way[i] = (i / lanes + 0.5 * rng.NextDouble()) / row * Length;   // met on their way
				side[i] = lane[i] * dir[i]; Put(ref a[i], i, 0);
			}
		}

		// how far the trail runs together: over its last stretch each goes to a spot of its own
		double Part => Math.Min(8 * S.BodyLength, 0.3 * Length);

		void Spot(int i, double s, out double x, out double y)
		{
			double[] qx = px[on[i]], qy = py[on[i]]; double u = Math.Max(0, Math.Min(s / step, Points - 1.0001)); int j = (int)u; u -= j;
			double dx = qx[j + 1] - qx[j], dy = qy[j + 1] - qy[j];
			// which way it leads there, eased from one point to the next: a lane at a corner has no step
			void Lead(int k, out double lx, out double ly) { int p = Math.Max(k - 1, 0), q = Math.Min(k + 1, Points - 1); lx = qx[q] - qx[p]; ly = qy[q] - qy[p]; double l = Math.Sqrt(lx * lx + ly * ly); if (l > 1e-9) { lx /= l; ly /= l; } }
			Lead(j, out double ax, out double ay); Lead(j + 1, out double bx, out double by); ax += (bx - ax) * u; ay += (by - ay) * u;
			double e = Math.Max(0, Math.Min(1, (s - (Length - Part)) / Part)); e = e * e * (3 - 2 * e);
			double off = side[i] * (1 - e) * Math.Min(1, s / (4 * S.BodyLength));
			x = qx[j] + dx * u + ay * off + e * fx[i]; y = qy[j] + dy * u - ax * off + e * fy[i];
		}

		void Put(ref Animal a, int i, double dt)
		{
			Spot(i, way[i], out double x, out double y); double dx = x - a.X, dy = y - a.Y, d = Math.Sqrt(dx * dx + dy * dy);
			a.X = x; a.Y = y; a.YawRate = 0;
			if (dt <= 0) { Spot(i, way[i] + 0.05 * dir[i], out double nx, out double ny); a.Heading = Math.Atan2(ny - y, nx - x); return; }
			a.Speed = Math.Min(d / dt, 1.3 * S.RunSpeed);
			if (d < 1e-6) return;
			double turn = Math.Atan2(dy, dx) - a.Heading; turn -= 2 * Math.PI * Math.Round(turn / (2 * Math.PI));
			a.Heading += Math.Max(-S.PivotRate * dt, Math.Min(S.PivotRate * dt, turn));
		}

		/// <summary>Moves them on. alarmed: home, at a run; awake: new ones come out.</summary>
		public void Step(Animal[] a, double dt, bool awake, bool alarmed)
		{
			if (dt <= 0) return;
			for (int i = 0; i < a.Length; i++)
			{
				if (!a[i].Alive) continue;
				if (alarmed && dir[i] > 0 && way[i] > 0) { Turn(i); wait[i] = 0; }
				if (wait[i] > 0) { wait[i] -= dt; a[i].Speed = 0; a[i].State = way[i] > 0 ? AnimalState.Graze : AnimalState.Rest; continue; }
				if (way[i] <= 0 && dir[i] < 0) { dir[i] = 1; on[i] = rng.Next(px.Length); }
				if (way[i] <= 0 && (!awake || alarmed)) { wait[i] = 5 + 40 * rng.NextDouble(); continue; }
				side[i] += Math.Max(-0.5 * S.WalkSpeed * dt, Math.Min(0.5 * S.WalkSpeed * dt, lane[i] * dir[i] - side[i]));
				double on1 = dt * (alarmed ? S.RunSpeed : S.WalkSpeed * (0.8 + 0.4 * (lane[i] * 97 % 1)));
				// behind a slower one of its lane it waits (frightened they climb over each other)
				if (!alarmed) for (int j = 0; j < a.Length; j++)
					if (j != i && on[j] == on[i] && dir[j] == dir[i] && wait[j] <= 0 && a[j].Alive) { double ahead = (way[j] - way[i]) * dir[i]; if (ahead > 0 || ahead == 0 && j < i) on1 = Math.Min(on1, Math.Max(0, ahead - 1.3 * S.BodyLength)); }
				if (on1 <= 0) { a[i].Speed = 0; a[i].State = way[i] > 0 ? AnimalState.Walk : AnimalState.Rest; continue; }
				way[i] += dir[i] * on1;
				if (way[i] >= Length) { way[i] = Length; Turn(i); wait[i] = 4 + 12 * rng.NextDouble(); }
				else if (way[i] <= 0) { way[i] = 0; wait[i] = 3 + 20 * rng.NextDouble(); }
				a[i].State = alarmed ? AnimalState.Flee : AnimalState.Walk;
				Put(ref a[i], i, dt);
			}
		}
		void Turn(int i) => dir[i] = -dir[i];
	}
}
