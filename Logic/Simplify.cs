// Pure C#: fewer triangles from the same vertices, for the levels of detail.
using System;
using System.Collections.Generic;

namespace KerbinFauna.Logic
{
	// Edge collapse by quadric error (Garland and Heckbert 1997), each edge onto one of its own ends: no vertex is made or moved, so
	// texture coordinates and bone weights stay as the artist made them, and a level is only a shorter triangle list.
	public static class Simplify
	{
		struct Edge { public double Cost; public int From, To, Stamp; }

		/// <param name="pos">x, y, z per vertex</param>
		/// <param name="subs">triangles per material</param>
		/// <param name="shares">how much of the triangles each level keeps, falling (0.5, 0.2, 0.05)</param>
		/// <returns>per level, per material: triangles (indices into pos)</returns>
		public static int[][][] Levels(float[] pos, int[][] subs, double[] shares)
		{
			// vertices at one place (split for a texture seam or a hard edge) are one point
			int nv = pos.Length / 3, np = 0;
			var point = new int[nv]; var rep = new List<int>();
			var at = new Dictionary<PointKey, int>();
			for (int v = 0; v < nv; v++)
			{
				var k = new PointKey(pos[3 * v], pos[3 * v + 1], pos[3 * v + 2]);
				if (!at.TryGetValue(k, out int p)) { at[k] = p = np++; rep.Add(v); }
				point[v] = p;
			}
			double X(int p, int a) => pos[3 * rep[p] + a];

			int nt = 0; foreach (int[] s in subs) nt += s.Length / 3;
			var tri = new int[3 * nt]; var sub = new int[nt]; var alive = new bool[nt];   // corners are vertices
			var around = new List<int>[np]; for (int p = 0; p < np; p++) around[p] = new List<int>(6);
			int t = 0, live = 0;
			for (int s = 0; s < subs.Length; s++)
				for (int i = 0; i + 2 < subs[s].Length; i += 3, t++)
				{
					int a = subs[s][i], b = subs[s][i + 1], c = subs[s][i + 2];
					tri[3 * t] = a; tri[3 * t + 1] = b; tri[3 * t + 2] = c; sub[t] = s;
					if (point[a] == point[b] || point[b] == point[c] || point[c] == point[a]) continue;
					alive[t] = true; live++;
					around[point[a]].Add(t); around[point[b]].Add(t); around[point[c]].Add(t);
				}
			int full = live;

			// each point's error: squared distance to the planes of its triangles, weighted by area; an open edge also holds its line
			var q = new double[np][]; for (int p = 0; p < np; p++) q[p] = new double[10];
			void Plane(int p, double a, double b, double c, double d, double w)
			{
				double[] m = q[p];
				m[0] += w * a * a; m[1] += w * a * b; m[2] += w * a * c; m[3] += w * a * d; m[4] += w * b * b; m[5] += w * b * c; m[6] += w * b * d; m[7] += w * c * c; m[8] += w * c * d; m[9] += w * d * d;
			}
			void Normal(int p0, int p1, int p2, out double x, out double y, out double z)
			{
				double ax = X(p1, 0) - X(p0, 0), ay = X(p1, 1) - X(p0, 1), az = X(p1, 2) - X(p0, 2), bx = X(p2, 0) - X(p0, 0), by = X(p2, 1) - X(p0, 1), bz = X(p2, 2) - X(p0, 2);
				x = ay * bz - az * by; y = az * bx - ax * bz; z = ax * by - ay * bx;
			}
			for (t = 0; t < nt; t++)
			{
				if (!alive[t]) continue;
				int p0 = point[tri[3 * t]], p1 = point[tri[3 * t + 1]], p2 = point[tri[3 * t + 2]];
				Normal(p0, p1, p2, out double x, out double y, out double z);
				double l = Math.Sqrt(x * x + y * y + z * z);
				if (l < 1e-20) continue;
				x /= l; y /= l; z /= l;
				double d = -(x * X(p0, 0) + y * X(p0, 1) + z * X(p0, 2));
				foreach (int p in new[] { p0, p1, p2 }) Plane(p, x, y, z, d, l);
				for (int k = 0; k < 3; k++)
				{
					int a = point[tri[3 * t + k]], b = point[tri[3 * t + (k + 1) % 3]], users = 0;
					foreach (int o in around[a]) if (Holds(o, b)) users++;
					if (users > 1) continue;
					double ex = X(b, 0) - X(a, 0), ey = X(b, 1) - X(a, 1), ez = X(b, 2) - X(a, 2);
					double nx = ey * z - ez * y, ny = ez * x - ex * z, nz = ex * y - ey * x, n = Math.Sqrt(nx * nx + ny * ny + nz * nz);
					if (n < 1e-20) continue;
					nx /= n; ny /= n; nz /= n;
					double e = -(nx * X(a, 0) + ny * X(a, 1) + nz * X(a, 2));
					Plane(a, nx, ny, nz, e, 3 * l); Plane(b, nx, ny, nz, e, 3 * l);
				}
			}
			bool Holds(int tr, int p) => point[tri[3 * tr]] == p || point[tri[3 * tr + 1]] == p || point[tri[3 * tr + 2]] == p;

			var stamp = new int[np];   // a point that changed: its edges in the heap are out of date
			var heap = new List<Edge>();
			void Push(int a, int b)
			{
				if (a == b) return;
				double best = double.MaxValue; int from = a, to = b;
				for (int k = 0; k < 2; k++)
				{
					int f = k == 0 ? a : b, g = k == 0 ? b : a;
					double x = X(g, 0), y = X(g, 1), z = X(g, 2), c = 0;
					foreach (double[] m in new[] { q[a], q[b] })
						c += m[0] * x * x + 2 * m[1] * x * y + 2 * m[2] * x * z + 2 * m[3] * x + m[4] * y * y + 2 * m[5] * y * z + 2 * m[6] * y + m[7] * z * z + 2 * m[8] * z + m[9];
					c = Math.Max(c, 0);
					// leaving a texture seam tears the picture: only when nothing cheaper is left
					if (!SameSides(f, g)) c = c * 20 + 1e-12;
					if (c < best) { best = c; from = f; to = g; }
				}
				double dx = X(a, 0) - X(b, 0), dy = X(a, 1) - X(b, 1), dz = X(a, 2) - X(b, 2), len = dx * dx + dy * dy + dz * dz;
				heap.Add(new Edge { Cost = best + 1e-6 * len * len, From = from, To = to, Stamp = stamp[a] + stamp[b] });   // flat ground: the short edges first
				for (int i = heap.Count - 1; i > 0;)
				{
					int up = (i - 1) / 2;
					if (heap[up].Cost <= heap[i].Cost) break;
					Edge s = heap[up]; heap[up] = heap[i]; heap[i] = s; i = up;
				}
			}
			Edge Pop()
			{
				Edge top = heap[0], end = heap[heap.Count - 1];
				heap.RemoveAt(heap.Count - 1);
				if (heap.Count == 0) return top;
				int i = 0;
				for (; ; )
				{
					int c = 2 * i + 1;
					if (c >= heap.Count) break;
					if (c + 1 < heap.Count && heap[c + 1].Cost < heap[c].Cost) c++;
					if (heap[c].Cost >= end.Cost) break;
					heap[i] = heap[c]; i = c;
				}
				heap[i] = end;
				return top;
			}
			// the vertex at point `to` on the same side of the seams as `v` (they share a triangle), or -1
			int Partner(int v, int to)
			{
				foreach (int o in around[point[v]])
				{
					if (tri[3 * o] != v && tri[3 * o + 1] != v && tri[3 * o + 2] != v) continue;
					for (int k = 0; k < 3; k++) if (point[tri[3 * o + k]] == to) return tri[3 * o + k];
				}
				return -1;
			}
			bool SameSides(int from, int to)
			{
				foreach (int o in around[from]) for (int k = 0; k < 3; k++) if (point[tri[3 * o + k]] == from && Partner(tri[3 * o + k], to) < 0) return false;
				return true;
			}
			var near = new List<int>(); var mark = new int[np]; int pass = 0;
			void Neighbours(int p)
			{
				near.Clear(); pass++; mark[p] = pass;
				foreach (int o in around[p]) for (int k = 0; k < 3; k++) { int b = point[tri[3 * o + k]]; if (mark[b] != pass) { mark[b] = pass; near.Add(b); } }
			}
			void Fill()
			{
				heap.Clear();
				for (int p = 0; p < np; p++) { Neighbours(p); foreach (int b in near.ToArray()) if (b > p) Push(p, b); }
			}
			bool Allowed(int from, int to)
			{
				// a triangle that would turn over
				foreach (int o in around[from])
				{
					if (Holds(o, to)) continue;
					int a = point[tri[3 * o]], b = point[tri[3 * o + 1]], c = point[tri[3 * o + 2]];
					Normal(a, b, c, out double x, out double y, out double z);
					Normal(a == from ? to : a, b == from ? to : b, c == from ? to : c, out double u, out double v, out double w);
					if (x * u + y * v + z * w < 0.2 * Math.Sqrt((x * x + y * y + z * z) * (u * u + v * v + w * w))) return false;
				}
				// more than two common neighbours: the surface would fold onto itself
				Neighbours(from); int shared = 0;
				var mine = near.ToArray(); Neighbours(to);
				foreach (int b in mine) if (b != to && mark[b] == pass) shared++;
				return shared <= 2;
			}

			Fill();
			var result = new int[shares.Length][][];
			bool strict = true;
			for (int level = 0; level < shares.Length; level++)
			{
				int want = Math.Max(4, (int)(full * shares[level]));
				while (live > want)
				{
					if (heap.Count == 0)
					{
						if (!strict) break;
						strict = false; Fill();   // nothing clean is left (many small closed pieces): rough ones too
						if (heap.Count == 0) break;
					}
					Edge e = Pop();
					if (around[e.From].Count == 0 || around[e.To].Count == 0 || e.Stamp != stamp[e.From] + stamp[e.To] || strict && !Allowed(e.From, e.To)) continue;
					var map = new Dictionary<int, int>();
					foreach (int o in around[e.From]) for (int k = 0; k < 3; k++) { int v = tri[3 * o + k]; if (point[v] == e.From && !map.ContainsKey(v)) map[v] = Partner(v, e.To); }
					int any = -1; foreach (int v in map.Values) if (v >= 0) any = v;
					foreach (int o in around[e.From].ToArray())
					{
						if (Holds(o, e.To))
						{
							alive[o] = false; live--;
							for (int k = 0; k < 3; k++) if (point[tri[3 * o + k]] != e.From) around[point[tri[3 * o + k]]].Remove(o);
							continue;
						}
						for (int k = 0; k < 3; k++) if (map.TryGetValue(tri[3 * o + k], out int to)) tri[3 * o + k] = to >= 0 ? to : any >= 0 ? any : rep[e.To];
						around[e.To].Add(o);
					}
					around[e.From].Clear();
					for (int k = 0; k < 10; k++) q[e.To][k] += q[e.From][k];
					stamp[e.From]++; stamp[e.To]++;
					Neighbours(e.To);
					foreach (int b in near.ToArray()) Push(e.To, b);
				}
				var lists = new List<int>[subs.Length]; for (int s = 0; s < subs.Length; s++) lists[s] = new List<int>();
				for (t = 0; t < nt; t++) if (alive[t]) { lists[sub[t]].Add(tri[3 * t]); lists[sub[t]].Add(tri[3 * t + 1]); lists[sub[t]].Add(tri[3 * t + 2]); }
				result[level] = Array.ConvertAll(lists, l => l.ToArray());
			}
			return result;
		}

		/// <summary>Squared distance of point p to the triangle a, b, c (indices into pos).</summary>
		public static double Off(float[] pos, int p, int a, int b, int c)
		{
			double px = pos[3 * p] - pos[3 * a], py = pos[3 * p + 1] - pos[3 * a + 1], pz = pos[3 * p + 2] - pos[3 * a + 2];
			double ux = pos[3 * b] - pos[3 * a], uy = pos[3 * b + 1] - pos[3 * a + 1], uz = pos[3 * b + 2] - pos[3 * a + 2];
			double vx = pos[3 * c] - pos[3 * a], vy = pos[3 * c + 1] - pos[3 * a + 1], vz = pos[3 * c + 2] - pos[3 * a + 2];
			double uu = ux * ux + uy * uy + uz * uz, vv = vx * vx + vy * vy + vz * vz, uv = ux * vx + uy * vy + uz * vz, pu = px * ux + py * uy + pz * uz, pv = px * vx + py * vy + pz * vz;
			double At(double s, double t) { double x = px - s * ux - t * vx, y = py - s * uy - t * vy, z = pz - s * uz - t * vz; return x * x + y * y + z * z; }
			double In(double x) => x < 0 ? 0 : x > 1 ? 1 : x;
			double det = uu * vv - uv * uv;
			if (det > 1e-30) { double s = (vv * pu - uv * pv) / det, t = (uu * pv - uv * pu) / det; if (s >= 0 && t >= 0 && s + t <= 1) return At(s, t); }
			// not over its face: the nearest of its three edges
			double ww = uu + vv - 2 * uv, k = ww > 0 ? In((pv - pu - uv + uu) / ww) : 0;
			return Math.Min(At(uu > 0 ? In(pu / uu) : 0, 0), Math.Min(At(0, vv > 0 ? In(pv / vv) : 0), At(1 - k, k)));
		}

		struct PointKey : IEquatable<PointKey>
		{
			readonly float x, y, z;
			public PointKey(float x, float y, float z) { this.x = x; this.y = y; this.z = z; }
			public bool Equals(PointKey o) => x == o.x && y == o.y && z == o.z;
			public override bool Equals(object o) => o is PointKey k && Equals(k);
			public override int GetHashCode() { unchecked { return (x.GetHashCode() * 397 ^ y.GetHashCode()) * 397 ^ z.GetHashCode(); } }
		}
	}
}
