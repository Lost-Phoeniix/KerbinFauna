// Pure C#: the levels of detail of a swarm's animal (SwarmModel for one's own, work/kk/unity's KFFaunaBuild for the shipped ones).
using System;
using System.Collections.Generic;
using System.Linq;

namespace KerbinFauna.Logic
{
	public static class SwarmLevels
	{
		/// <summary>Under this many triangles a level keeps only the shape: the size it is drawn at shows no texture seam and no feather's shading, and a
		/// sheet with triangles of its own on both sides (a wing) needs one of them, as the swarm shaders draw both sides.</summary>
		public const int Small = 100;
		/// <summary>A level is drawn while it is at most this many pixels off the model.</summary>
		public const float Pixel = 0.75f;

		public sealed class Level
		{
			public int[] Tris;      // corners: numbers in From
			public int[] From;      // the model's vertex each one is
			public float[] Uv;      // its place on the texture; null: the vertex's own
			public double Off;      // how far it lies off the model, in the model's units, both ways, in the worst pose (all but the worst 2 %: a lost toe doesn't count)
		}

		/// <param name="poses">the same vertices in moments of its clips, the last one spread out (gliding); none: only as it stands</param>
		/// <param name="want">triangles per level, falling</param>
		public static List<Level> Make(float[] pos, float[] nrm, float[] uv, int[][] subs, float[][] poses, int[] want)
		{
			int[] all = subs.SelectMany(s => s).ToArray(); var r = new List<Level>();
			float[][] seen = poses.Length > 0 ? poses : new[] { pos };
			void Cut(int[][] of, int[] count, bool looks)
			{
				int n = of.Sum(s => s.Length) / 3; count = count.Where(c => c < 0.8 * n).ToArray(); if (count.Length == 0) return;
				foreach (Simplify.Level l in Simplify.Levels(pos, looks ? nrm : null, looks ? uv : null, of, Array.ConvertAll(count, c => (double)c / n), poses, false))
				{
					int[] t = l.Subs.SelectMany(s => s).ToArray(), own = Array.ConvertAll(t, k => l.From[k]);
					if (t.Length < 3 * 12 || t.Length > 0.8 * (r.Count > 0 ? r[r.Count - 1].Tris.Length : all.Length)) continue;   // nothing left of it, or nothing gained
					r.Add(new Level { Tris = t, From = l.From, Uv = looks ? l.Uv : null, Off = seen.AsParallel().Max(p => Math.Max(Stray(p, all, own), Stray(p, own, all))) });
				}
			}
			Cut(subs, want.Where(c => c >= Small).ToArray(), true);
			// the small ones from a good level, if there is one: as good, and in a tenth of the time for a detailed model
			Level good = r.Find(l => l.Tris.Length >= 3 * 500); int[] basis = good == null ? all : Array.ConvertAll(good.Tris, k => good.From[k]);
			Cut(new[] { OneSided(seen[seen.Length - 1], basis) }, want.Where(c => c < Small).ToArray(), false);
			return r;
		}

		/// <summary>The triangles without those that lie on another one looking the other way: of two sides of a sheet, the one looking up (of an upright one, left) stays.</summary>
		public static int[] OneSided(float[] p, int[] tris)
		{
			int n = tris.Length / 3; var nr = new double[n][]; var all = new List<float>(p); double size = 0;
			for (int a = 0; a < 3; a++) { double lo = double.MaxValue, hi = double.MinValue; for (int v = a; v < p.Length; v += 3) { lo = Math.Min(lo, p[v]); hi = Math.Max(hi, p[v]); } size = Math.Max(size, hi - lo); }
			for (int t = 0; t < n; t++)
			{
				double[] e = new double[3], f = new double[3]; int i = 3 * tris[3 * t], j = 3 * tris[3 * t + 1], k = 3 * tris[3 * t + 2];
				for (int a = 0; a < 3; a++) { e[a] = p[j + a] - p[i + a]; f[a] = p[k + a] - p[i + a]; all.Add((p[i + a] + p[j + a] + p[k + a]) / 3); }
				double x = e[1] * f[2] - e[2] * f[1], y = e[2] * f[0] - e[0] * f[2], z = e[0] * f[1] - e[1] * f[0], l = Math.Max(Math.Sqrt(x * x + y * y + z * z), 1e-12);
				nr[t] = new[] { x / l, y / l, z / l };
			}
			double Up(double[] q) => 0.1 * q[0] + 0.3 * q[1] + q[2];
			float[] at = all.ToArray(); var gone = new bool[n]; double near = 0.007 * size;
			for (int t = 0; t < n; t++)
			{
				if (Up(nr[t]) >= 0) continue;
				for (int o = 0; o < n && !gone[t]; o++)
					gone[t] = Up(nr[o]) > 0 && nr[o][0] * nr[t][0] + nr[o][1] * nr[t][1] + nr[o][2] * nr[t][2] < -0.8 && Simplify.Off(at, p.Length / 3 + t, tris[3 * o], tris[3 * o + 1], tris[3 * o + 2]) < near * near;
			}
			return Enumerable.Range(0, 3 * n).Where(c => !gone[c / 3]).Select(c => tris[c]).ToArray();
		}

		// how far one surface strays from another at most (its corners and the middles of its triangles; of a big model a sample)
		static double Stray(float[] p, int[] of, int[] to)
		{
			var at = new List<float>(p); var look = new List<int>(of.Distinct());
			for (int t = 0; t < of.Length; t += 3) { look.Add(at.Count / 3); for (int a = 0; a < 3; a++) at.Add((p[3 * of[t] + a] + p[3 * of[t + 1] + a] + p[3 * of[t + 2] + a]) / 3); }
			float[] all = at.ToArray(); var d = new List<double>(); int step = Math.Max(1, look.Count / 250);
			for (int k = 0; k < look.Count; k += step)
			{
				double best = double.MaxValue;
				for (int t = 0; t < to.Length; t += 3) best = Math.Min(best, Simplify.Off(all, look[k], to[t], to[t + 1], to[t + 2]));
				d.Add(best);
			}
			d.Sort(); return Math.Sqrt(d[(int)(0.98 * (d.Count - 1))]);
		}
	}
}
