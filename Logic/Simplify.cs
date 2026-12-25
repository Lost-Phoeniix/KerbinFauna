// Pure C#: a model with fewer triangles, for the levels of detail.
using System;
using System.Collections.Generic;

namespace KerbinFauna.Logic
{
	// Edge collapse by quadric error (Garland and Heckbert 1997) with the look in it (Hoppe 1999): a collapse costs what it moves the
	// surface, its shading and its texture, in the model's own pose and in poses of its clips, so joints keep the rings they bend with.
	// Small loose pieces go whole once they are smaller than the error elsewhere. Afterwards each point left moves to where it fits best.
	public static class Simplify
	{
		/// <summary>One level: triangles per material over its own vertices; From: the vertex of the model each one is (its bones, colours).</summary>
		public sealed class Level { public int[][] Subs; public int[] From; public float[] Pos, Normal, Uv; }

		// weights, tuned on pictures of 30 animals at the size each level is drawn (work/kk/lodlab): normals, texture place, a texture piece's edge, an open edge, a torn seam, a dropped piece
		const double Wn = 0.01, Wu = 0.5, Seam = 1, Open = 3, Torn = 0.3, Piece = 0.5, Hold = 0.01;   // Hold: how firmly a point left stays where it was
		const int A = 5, G = 4 * A, Q = 11;   // normal and texture coordinates; their gradients; a vertex's quadric with its weight last

		/// <param name="pos">x, y, z per vertex</param>
		/// <param name="nrm">normals; null: none</param>
		/// <param name="uv">texture coordinates; null: none</param>
		/// <param name="subs">triangles per material</param>
		/// <param name="shares">how much of the triangles each level keeps, falling (0.5, 0.2, 0.05)</param>
		/// <param name="poses">the same vertices in other poses</param>
		/// <param name="off">per level: how far the surface may stray, in sizes of the model; it keeps more triangles than its share rather than more</param>
		/// <param name="move">points may leave the model's own (no: for vertices with an animation of their own)</param>
		public static Level[] Levels(float[] pos, float[] nrm, float[] uv, int[][] subs, double[] shares, float[][] poses = null, bool move = true, double[] off = null)
		{
			int nv = pos.Length / 3, ns = 1 + (poses == null ? 0 : poses.Length);
			float[] Pose(int k) => k == 0 ? pos : poses[k - 1];
			double size = 0;
			for (int a = 0; a < 3; a++) { double lo = double.MaxValue, hi = double.MinValue; for (int v = a; v < pos.Length; v += 3) { lo = Math.Min(lo, pos[v]); hi = Math.Max(hi, pos[v]); } size = Math.Max(size, hi - lo); }
			if (!(size > 0)) size = 1;

			// vertices at one place in every pose (split for a texture seam or a hard edge) are one point
			int[] point = Weld(nv, ns, Pose, size, out int np);
			var rep = new int[np]; for (int v = nv - 1; v >= 0; v--) rep[point[v]] = v;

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

			// the points in units of the model's size; a pose in units that give it the same skin area
			var x = new double[ns][]; double skin = 0;
			for (int k = 0; k < ns; k++)
			{
				float[] from = Pose(k); double[] to = x[k] = new double[3 * np]; double area = 0, unit = 1 / size;
				for (int p = 0; p < np; p++) for (int a = 0; a < 3; a++) to[3 * p + a] = from[3 * rep[p] + a] * unit;
				for (t = 0; t < nt; t++) if (alive[t]) area += Normal(to, point[tri[3 * t]], point[tri[3 * t + 1]], point[tri[3 * t + 2]], out _, out _, out _);
				if (k == 0) skin = area; else if (area > 0) { double f = Math.Sqrt(skin / area); for (int i = 0; i < to.Length; i++) to[i] *= f; }
			}

			// what a vertex looks like: its normal and texture place, weighted so that an error of either counts like one of the surface
			double inUv = 0;
			if (uv != null) for (t = 0; t < nt; t++) if (alive[t]) { int a = tri[3 * t], b = tri[3 * t + 1], c = tri[3 * t + 2]; inUv += Math.Abs((uv[2 * b] - uv[2 * a]) * (double)(uv[2 * c + 1] - uv[2 * a + 1]) - (uv[2 * c] - uv[2 * a]) * (double)(uv[2 * b + 1] - uv[2 * a + 1])); }
			double perUv = inUv > 0 ? Wu * Math.Sqrt(skin / inUv) : 0;
			var look = new double[nv * A];
			for (int v = 0; v < nv; v++)
			{
				if (nrm != null) for (int a = 0; a < 3; a++) look[v * A + a] = Wn * nrm[3 * v + a];
				if (uv != null) for (int a = 0; a < 2; a++) look[v * A + 3 + a] = perUv * uv[2 * v + a];
			}

			var q = new double[ns][]; for (int k = 0; k < ns; k++) q[k] = new double[10 * np];   // a point's squared distance to its planes, weighted by area
			var weight = new double[np];
			var vq = new double[Q * nv]; var vg = new double[G * nv];   // a vertex's look: Hoppe's quadric
			void Plane(double[] m, int p, double a, double b, double c, double d, double w)
			{
				int i = 10 * p;
				m[i] += w * a * a; m[i + 1] += w * a * b; m[i + 2] += w * a * c; m[i + 3] += w * a * d; m[i + 4] += w * b * b; m[i + 5] += w * b * c; m[i + 6] += w * b * d; m[i + 7] += w * c * c; m[i + 8] += w * c * d; m[i + 9] += w * d * d;
			}
			bool Holds(int tr, int p) => point[tri[3 * tr]] == p || point[tri[3 * tr + 1]] == p || point[tri[3 * tr + 2]] == p;
			int CornerAt(int tr, int p) { for (int k = 0; k < 3; k++) if (point[tri[3 * tr + k]] == p) return tri[3 * tr + k]; return -1; }
			for (t = 0; t < nt; t++)
			{
				if (!alive[t]) continue;
				double w = 0;
				for (int s = 0; s < ns; s++)
				{
					double[] y = x[s]; int p0 = point[tri[3 * t]], p1 = point[tri[3 * t + 1]], p2 = point[tri[3 * t + 2]];
					double l = Normal(y, p0, p1, p2, out double a, out double b, out double c);
					if (s == 0) { w = l; weight[p0] += w; weight[p1] += w; weight[p2] += w; }
					if (l < 1e-14) continue;
					a /= l; b /= l; c /= l;
					double d = -(a * y[3 * p0] + b * y[3 * p0 + 1] + c * y[3 * p0 + 2]);
					Plane(q[s], p0, a, b, c, d, w); Plane(q[s], p1, a, b, c, d, w); Plane(q[s], p2, a, b, c, d, w);
					// an open edge holds its line, and so does the edge of a piece of texture
					for (int k = 0; k < 3; k++)
					{
						int va = tri[3 * t + k], vb = tri[3 * t + (k + 1) % 3], pa = point[va], pb = point[vb], pc = point[tri[3 * t + (k + 2) % 3]], users = 1; bool seam = false;
						double ex = y[3 * pb] - y[3 * pa], ey = y[3 * pb + 1] - y[3 * pa + 1], ez = y[3 * pb + 2] - y[3 * pa + 2];
						double nx = ey * c - ez * b, ny = ez * a - ex * c, nz = ex * b - ey * a, n = Math.Sqrt(nx * nx + ny * ny + nz * nz);
						double In(int q0) => (y[3 * q0] - y[3 * pa]) * nx + (y[3 * q0 + 1] - y[3 * pa + 1]) * ny + (y[3 * q0 + 2] - y[3 * pa + 2]) * nz;   // into the triangle: as its own third corner's sign
						foreach (int o in around[pa])
							if (o != t && Holds(o, pb))
							{
								// the back of the same sheet, folded flat onto this one, closes no edge (a wing modelled on both sides was lost whole)
								int po = -1; for (int m = 0; m < 3; m++) { int u = point[tri[3 * o + m]]; if (u != pa && u != pb) po = u; }
								double lift = Math.Abs((y[3 * po] - y[3 * pa]) * a + (y[3 * po + 1] - y[3 * pa + 1]) * b + (y[3 * po + 2] - y[3 * pa + 2]) * c);
								if (In(po) * In(pc) > 0 && lift * n < 0.2 * Math.Abs(In(po))) continue;
								users++; seam |= sub[o] != sub[t] || uv != null && (Apart(uv, CornerAt(o, pa), va) || Apart(uv, CornerAt(o, pb), vb));
							}
						double hold = users == 1 ? Open : seam ? Seam : 0;
						if (hold == 0 || n < 1e-14) continue;
						nx /= n; ny /= n; nz /= n;
						double e = -(nx * y[3 * pa] + ny * y[3 * pa + 1] + nz * y[3 * pa + 2]);
						Plane(q[s], pa, nx, ny, nz, e, hold * n * n); Plane(q[s], pb, nx, ny, nz, e, hold * n * n);
					}
					if (s == 0) Look(t, a, b, c, w);
				}
			}
			// over a triangle the look is linear: s = g . p + d, with g in its plane
			void Look(int tr, double nx, double ny, double nz, double w)
			{
				int va = tri[3 * tr], vb = tri[3 * tr + 1], vc = tri[3 * tr + 2], a = 3 * point[va], b = 3 * point[vb], c = 3 * point[vc]; double[] y = x[0];
				double ux = y[b] - y[a], uy = y[b + 1] - y[a + 1], uz = y[b + 2] - y[a + 2], wx = y[c] - y[a], wy = y[c + 1] - y[a + 1], wz = y[c + 2] - y[a + 2];
				double uu = ux * ux + uy * uy + uz * uz, ww = wx * wx + wy * wy + wz * wz, uw = ux * wx + uy * wy + uz * wz, det = uu * ww - uw * uw;
				if (det < 1e-9 * uu * ww) return;   // a sliver has no gradient to speak of
				var m = new double[Q]; var g = new double[G];
				for (int k = 0; k < A; k++)
				{
					double s0 = look[va * A + k], s1 = look[vb * A + k] - s0, s2 = look[vc * A + k] - s0, i = (s1 * ww - s2 * uw) / det, j = (s2 * uu - s1 * uw) / det;
					double gx = i * ux + j * wx, gy = i * uy + j * wy, gz = i * uz + j * wz, d = s0 - gx * y[a] - gy * y[a + 1] - gz * y[a + 2];
					m[0] += w * gx * gx; m[1] += w * gx * gy; m[2] += w * gx * gz; m[3] += w * gx * d; m[4] += w * gy * gy; m[5] += w * gy * gz; m[6] += w * gy * d; m[7] += w * gz * gz; m[8] += w * gz * d; m[9] += w * d * d;
					g[4 * k] = w * gx; g[4 * k + 1] = w * gy; g[4 * k + 2] = w * gz; g[4 * k + 3] = w * d;
				}
				m[10] = w;
				foreach (int v in new[] { va, vb, vc }) { for (int k = 0; k < Q; k++) vq[Q * v + k] += m[k]; for (int k = 0; k < G; k++) vg[G * v + k] += g[k]; }
			}
			double Off(double[] m, int i, double px, double py, double pz) => m[i] * px * px + 2 * m[i + 1] * px * py + 2 * m[i + 2] * px * pz + 2 * m[i + 3] * px + m[i + 4] * py * py + 2 * m[i + 5] * py * pz + 2 * m[i + 6] * py + m[i + 7] * pz * pz + 2 * m[i + 8] * pz + m[i + 9];
			// what vertex v's surroundings would look wrong if they looked like `like` at point p
			double Wrong(int v, int like, int p)
			{
				double px = x[0][3 * p], py = x[0][3 * p + 1], pz = x[0][3 * p + 2], r = Off(vq, Q * v, px, py, pz), w = vq[Q * v + 10];
				for (int k = 0; k < A; k++) { double s = look[like * A + k]; int i = G * v + 4 * k; r += s * (s * w - 2 * (vg[i] * px + vg[i + 1] * py + vg[i + 2] * pz + vg[i + 3])); }
				return Math.Max(r, 0);
			}

			// loose pieces: a piece goes whole when that shows less than thinning out the rest
			var piece = new int[np]; for (int p = 0; p < np; p++) piece[p] = p;
			int Root(int p) { while (piece[p] != p) p = piece[p] = piece[piece[p]]; return p; }
			for (t = 0; t < nt; t++) if (alive[t]) { int r = Root(point[tri[3 * t]]); piece[Root(point[tri[3 * t + 1]])] = r; piece[Root(point[tri[3 * t + 2]])] = r; }
			var members = new Dictionary<int, List<int>>();
			for (int p = 0; p < np; p++) if (around[p].Count > 0) { int r = Root(p); if (!members.TryGetValue(r, out List<int> l)) members[r] = l = new List<int>(); l.Add(p); }

			var stamp = new int[np];   // a point that changed: its edges in the heap are out of date
			var heap = new Heap();
			var mine = new int[64];   // the vertices at a point, each once
			int Corners(int p)
			{
				int n = 0;
				foreach (int o in around[p]) for (int k = 0; k < 3; k++) { int v = tri[3 * o + k]; if (point[v] == p && Array.IndexOf(mine, v, 0, n) < 0) { if (n == mine.Length) Array.Resize(ref mine, 2 * n); mine[n++] = v; } }
				return n;
			}
			// the vertex at point `to` on the same side of the seams as `v` (they share a triangle), or -1
			int Partner(int v, int to)
			{
				foreach (int o in around[point[v]]) if (tri[3 * o] == v || tri[3 * o + 1] == v || tri[3 * o + 2] == v) { int c = CornerAt(o, to); if (c >= 0) return c; }
				return -1;
			}
			double Cost(int from, int to, out double strays)
			{
				double c = 0; for (int s = 0; s < ns; s++) c += Math.Max(0, Off(q[s], 10 * from, x[s][3 * to], x[s][3 * to + 1], x[s][3 * to + 2]));
				c /= ns; strays = c / Math.Max(weight[from], 1e-12);
				double dx = x[0][3 * from] - x[0][3 * to], dy = x[0][3 * from + 1] - x[0][3 * to + 1], dz = x[0][3 * from + 2] - x[0][3 * to + 2], l = dx * dx + dy * dy + dz * dz;
				for (int k = Corners(from) - 1; k >= 0; k--) { int v = mine[k], o = Partner(v, to); c += o >= 0 ? Wrong(v, o, to) : Torn * vq[Q * v + 10] * l; }
				return c + 1e-6 * l * l;   // flat ground: the short edges first
			}
			void Push(int a, int b)
			{
				if (a == b) return;
				double ab = Cost(a, b, out double sa), ba = Cost(b, a, out double sb); int st = stamp[a] + stamp[b];
				heap.Add(new Edge { Cost = ab, Strays = sa, From = a, To = b, Stamp = st }); heap.Add(new Edge { Cost = ba, Strays = sb, From = b, To = a, Stamp = st });   // both ways, should one be barred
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
				if (members.Count > 1)
					foreach (KeyValuePair<int, List<int>> m in members)
					{
						double[] lo = { 9e9, 9e9, 9e9 }, hi = { -9e9, -9e9, -9e9 }; double w = 0;
						foreach (int p in m.Value) { w += weight[p] / 3; for (int a = 0; a < 3; a++) { lo[a] = Math.Min(lo[a], x[0][3 * p + a]); hi[a] = Math.Max(hi[a], x[0][3 * p + a]); } }
						double d = (hi[0] - lo[0]) * (hi[0] - lo[0]) + (hi[1] - lo[1]) * (hi[1] - lo[1]) + (hi[2] - lo[2]) * (hi[2] - lo[2]);
						heap.Add(new Edge { Cost = Piece * w * d / 4, Strays = d / 4, From = m.Key, To = -1 });
					}
			}
			bool Allowed(int from, int to, bool strict)
			{
				// a triangle that would turn over, in any pose
				for (int s = 0; s < (strict ? ns : 1); s++)
					foreach (int o in around[from])
					{
						if (Holds(o, to)) continue;
						int a = point[tri[3 * o]], b = point[tri[3 * o + 1]], c = point[tri[3 * o + 2]];
						double was = Normal(x[s], a, b, c, out double x0, out double y0, out double z0), now = Normal(x[s], a == from ? to : a, b == from ? to : b, c == from ? to : c, out double x1, out double y1, out double z1);
						if (was > 1e-12 && x0 * x1 + y0 * y1 + z0 * z1 < (strict && s == 0 ? 0.2 : 0) * was * now || was > 1e-12 && now <= 1e-14) return false;
					}
				if (!strict) return true;
				// more than two common neighbours: the surface would fold onto itself
				Neighbours(from); int shared = 0;
				int[] his = near.ToArray(); Neighbours(to);
				foreach (int b in his) if (b != to && mark[b] == pass) shared++;
				return shared <= 2;
			}
			void Kill(int o) { alive[o] = false; live--; for (int k = 0; k < 3; k++) around[point[tri[3 * o + k]]].Remove(o); }

			Fill();
			var result = new Level[shares.Length];
			var late = new List<Edge>(); bool clean = true; int[] home = (int[])point.Clone();
			for (int level = 0; level < shares.Length; level++)
			{
				int want = Math.Max(4, (int)(full * shares[level]));
				foreach (Edge e in late) heap.Add(e); late.Clear();   // too much for the level before
				while (live > want)
				{
					if (heap.Count == 0)
					{
						if (!clean || late.Count > 0) break;
						clean = false; Fill();   // nothing clean is left: collapses that pinch the surface too
						if (heap.Count == 0) break;
					}
					Edge e = heap.Pop();
					if (off != null && e.Strays > off[level] * off[level]) { late.Add(e); continue; }
					if (e.To < 0)
					{
						if (members.Count <= 1 || !members.TryGetValue(e.From, out List<int> all)) continue;
						members.Remove(e.From);
						foreach (int p in all) { foreach (int o in around[p].ToArray()) Kill(o); stamp[p]++; }
						continue;
					}
					if (around[e.From].Count == 0 || around[e.To].Count == 0 || e.Stamp != stamp[e.From] + stamp[e.To] || !Allowed(e.From, e.To, clean)) continue;
					int n = Corners(e.From); var from = new int[n]; Array.Copy(mine, from, n);
					int[] into = Array.ConvertAll(from, v => Partner(v, e.To));
					foreach (int o in around[e.From].ToArray())
					{
						if (Holds(o, e.To)) { Kill(o); continue; }
						for (int k = 0; k < 3; k++) { int i = Array.IndexOf(from, tri[3 * o + k]); if (i >= 0 && into[i] >= 0) tri[3 * o + k] = into[i]; }
						around[e.To].Add(o);
					}
					around[e.From].Clear();
					for (int i = 0; i < n; i++)
						if (into[i] < 0) point[from[i]] = e.To;   // no such side at the other end: it goes there with its own piece of the texture
						else { for (int k = 0; k < Q; k++) vq[Q * into[i] + k] += vq[Q * from[i] + k]; for (int k = 0; k < G; k++) vg[G * into[i] + k] += vg[G * from[i] + k]; }
					for (int s = 0; s < ns; s++) for (int k = 0; k < 10; k++) q[s][10 * e.To + k] += q[s][10 * e.From + k];
					weight[e.To] += weight[e.From];
					stamp[e.From]++; stamp[e.To]++;
					Neighbours(e.To);
					foreach (int b in near.ToArray()) Push(e.To, b);
				}
				result[level] = Snap();
			}
			return result;

			Level Snap()
			{
				double[] y = (double[])x[0].Clone();
				if (move)
				{
					// each point where its planes meet, held a little to where it is; back if a triangle would turn over
					for (int p = 0; p < np; p++)
					{
						if (around[p].Count == 0) continue;
						int i = 10 * p; double[] m = q[0]; double h = Hold * weight[p] + 1e-15, X = x[0][3 * p], Y = x[0][3 * p + 1], Z = x[0][3 * p + 2], reach = double.MaxValue;
						double a = m[i] + h, b = m[i + 1], c = m[i + 2], d = m[i + 4] + h, e = m[i + 5], f = m[i + 7] + h;
						double rx = -(Off1(m, i, 0, X, Y, Z)), ry = -(Off1(m, i, 1, X, Y, Z)), rz = -(Off1(m, i, 2, X, Y, Z));
						double A0 = d * f - e * e, A1 = c * e - b * f, A2 = b * e - c * d, det = a * A0 + b * A1 + c * A2;
						if (!(Math.Abs(det) > 1e-40)) continue;
						double dx = (rx * A0 + ry * A1 + rz * A2) / det, dy = (rx * A1 + ry * (a * f - c * c) + rz * (b * c - a * e)) / det, dz = (rx * A2 + ry * (b * c - a * e) + rz * (a * d - b * b)) / det;
						Neighbours(p); foreach (int o in near) { double ux = x[0][3 * o] - X, uy = x[0][3 * o + 1] - Y, uz = x[0][3 * o + 2] - Z; reach = Math.Min(reach, ux * ux + uy * uy + uz * uz); }
						double far = dx * dx + dy * dy + dz * dz; if (!(far <= reach / 4)) { double s = Math.Sqrt(reach / 4 / far); if (double.IsNaN(s)) continue; dx *= s; dy *= s; dz *= s; }
						y[3 * p] = X + dx; y[3 * p + 1] = Y + dy; y[3 * p + 2] = Z + dz;
					}
					for (bool again = true; again;)
					{
						again = false;
						for (int o = 0; o < nt; o++)
						{
							if (!alive[o]) continue;
							int a = point[tri[3 * o]], b = point[tri[3 * o + 1]], c = point[tri[3 * o + 2]];
							double was = Normal(x[0], a, b, c, out double x0, out double y0, out double z0), now = Normal(y, a, b, c, out double x1, out double y1, out double z1);
							if (x0 * x1 + y0 * y1 + z0 * z1 >= 0.5 * was * now) continue;
							foreach (int p in new[] { a, b, c }) for (int k = 3 * p; k < 3 * p + 3; k++) if (y[k] != x[0][k]) { y[k] = x[0][k]; again = true; }
						}
					}
				}
				var id = new Dictionary<int, int>(); var from = new List<int>(); var lists = new List<int>[subs.Length]; for (int s = 0; s < subs.Length; s++) lists[s] = new List<int>();
				for (int o = 0; o < nt; o++) if (alive[o]) for (int k = 0; k < 3; k++) { int v = tri[3 * o + k]; if (!id.TryGetValue(v, out int i)) { id[v] = i = from.Count; from.Add(v); } lists[sub[o]].Add(i); }
				var r = new Level { Subs = Array.ConvertAll(lists, l => l.ToArray()), From = new int[from.Count], Pos = new float[3 * from.Count], Normal = nrm == null ? null : new float[3 * from.Count], Uv = uv == null ? null : new float[2 * from.Count] };
				for (int i = 0; i < from.Count; i++)
				{
					int v = from[i], p = point[v]; bool torn = home[v] != p; r.From[i] = torn ? rep[p] : v;
					double dx = y[3 * p] - x[0][3 * home[v]], dy = y[3 * p + 1] - x[0][3 * home[v] + 1], dz = y[3 * p + 2] - x[0][3 * home[v] + 2];
					for (int a = 0; a < 3; a++) r.Pos[3 * i + a] = y[3 * p + a] == x[0][3 * p + a] ? pos[3 * r.From[i] + a] : (float)(y[3 * p + a] * size);
					double w = vq[Q * v + 10];
					if (nrm != null) for (int a = 0; a < 3; a++) r.Normal[3 * i + a] = nrm[3 * v + a];
					if (uv != null) for (int a = 0; a < 2; a++) { int g = G * v + 4 * (3 + a); r.Uv[2 * i + a] = uv[2 * v + a] + (w > 0 && perUv > 0 ? (float)((vg[g] * dx + vg[g + 1] * dy + vg[g + 2] * dz) / w / perUv) : 0); }
				}
				return r;
			}
		}

		// half the slope of a point's squared distances along one axis
		static double Off1(double[] m, int i, int axis, double x, double y, double z) => axis == 0 ? m[i] * x + m[i + 1] * y + m[i + 2] * z + m[i + 3] : axis == 1 ? m[i + 1] * x + m[i + 4] * y + m[i + 5] * z + m[i + 6] : m[i + 2] * x + m[i + 5] * y + m[i + 7] * z + m[i + 8];
		static bool Apart(float[] uv, int a, int b) => a != b && Math.Abs(uv[2 * a] - uv[2 * b]) + Math.Abs(uv[2 * a + 1] - uv[2 * b + 1]) > 1e-4f;
		static double Normal(double[] x, int p0, int p1, int p2, out double a, out double b, out double c)
		{
			p0 *= 3; p1 *= 3; p2 *= 3;
			double ax = x[p1] - x[p0], ay = x[p1 + 1] - x[p0 + 1], az = x[p1 + 2] - x[p0 + 2], bx = x[p2] - x[p0], by = x[p2 + 1] - x[p0 + 1], bz = x[p2 + 2] - x[p0 + 2];
			a = ay * bz - az * by; b = az * bx - ax * bz; c = ax * by - ay * bx;
			return Math.Sqrt(a * a + b * b + c * c);
		}

		// one number per place: vertices within a hundred-thousandth of the model's size of each other, in every pose
		static int[] Weld(int nv, int ns, Func<int, float[]> pose, double size, out int np)
		{
			double cell = 1e-5 * size; var point = new int[nv]; var head = new Dictionary<long, int>(nv); var next = new int[nv]; np = 0;
			float[] p0 = pose(0); var first = new List<int>();
			long Key(long a, long b, long c) => unchecked((a * 73856093L) ^ (b * 19349663L << 20) ^ (c * 83492791L << 40));
			bool Same(int a, int b) { for (int s = 0; s < ns; s++) { float[] p = pose(s); double m = s == 0 ? cell : 1e-3 * size; for (int k = 0; k < 3; k++) if (Math.Abs(p[3 * a + k] - p[3 * b + k]) > m) return false; } return true; }
			for (int v = 0; v < nv; v++)
			{
				double a = p0[3 * v] / cell, b = p0[3 * v + 1] / cell, c = p0[3 * v + 2] / cell; long fa = (long)Math.Floor(a - 0.5), fb = (long)Math.Floor(b - 0.5), fc = (long)Math.Floor(c - 0.5); int found = -1;
				for (int k = 0; k < 8 && found < 0; k++) if (head.TryGetValue(Key(fa + (k & 1), fb + (k >> 1 & 1), fc + (k >> 2)), out int h)) for (; h >= 0; h = next[h]) if (Same(first[h], v)) { found = h; break; }
				if (found < 0) { found = np++; first.Add(v); long key = Key((long)Math.Floor(a), (long)Math.Floor(b), (long)Math.Floor(c)); next[found] = head.TryGetValue(key, out int h) ? h : -1; head[key] = found; }
				point[v] = found;
			}
			return point;
		}

		struct Edge { public double Cost, Strays; public int From, To, Stamp; }

		sealed class Heap
		{
			readonly List<Edge> h = new List<Edge>();
			public int Count => h.Count;
			public void Clear() => h.Clear();
			public void Add(Edge e)
			{
				h.Add(e); int i = h.Count - 1;
				while (i > 0) { int up = (i - 1) / 2; if (h[up].Cost <= e.Cost) break; h[i] = h[up]; i = up; }
				h[i] = e;
			}
			public Edge Pop()
			{
				Edge top = h[0], end = h[h.Count - 1]; h.RemoveAt(h.Count - 1);
				if (h.Count == 0) return top;
				int i = 0;
				for (; ; )
				{
					int c = 2 * i + 1;
					if (c >= h.Count) break;
					if (c + 1 < h.Count && h[c + 1].Cost < h[c].Cost) c++;
					if (h[c].Cost >= end.Cost) break;
					h[i] = h[c]; i = c;
				}
				h[i] = end;
				return top;
			}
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
	}
}
