using System;
using UnityEngine;

namespace KerbinFauna
{
	// The ground exactly as KSP draws it: the PQS quad leaf that is shown at a point, intersected with the vertical there.
	// PQS.TerrainAltitude is the full-detail height, but further from the camera the drawn terrain is coarser (metres off on
	// slopes), and colliders exist only near the craft (and with Parallax may be rocks or trees). Quad meshes are a regular
	// grid of PQS.cacheSideVertCount² vertices in the quad's local space, triangulated as in PQS.cacheIndices:
	// (v, v+S, v+1) and (v+1, v+S, v+S+1).
	static class DrawnGround
	{
		// samples by outcome (read by the in-game test): hit, hit only by searching the whole quad, no PQS, no built quad, no hit
		public static int Hits, Reused, Rescued, NoPqs, NoQuad, Missed;
		static PQ last; static Vector3[] lastVerts; static int lastCell; static bool lastUpper;
		public static string LastMiss = "", LastHit = "";

		// altitude above sea level and the ground normal (world) at lat/lon; false when no built quad covers it (use TerrainAltitude)
		public static bool Sample(CelestialBody b, double lat, double lon, out double alt, out Vector3d normal)
		{
			alt = 0; normal = Vector3d.zero;
			PQS pqs = b.pqsController;
			if (pqs == null || pqs.quads == null) { NoPqs++; return false; }
			Vector3d surf = b.GetWorldSurfacePosition(lat, lon, 0);
			Transform frame = Frame(pqs);
			if (frame == null) { NoPqs++; return false; }
			Vector3d dir = ((Vector3d)frame.InverseTransformDirection((Vector3)(surf - b.position).normalized)).normalized;
			// the last triangle hit, while it is still what is drawn: they are tens of metres wide, a herd's animals share one
			if (last != null && last.sphereRoot == pqs && last.isBuilt && last.isActive && !last.isSubdivided && last.verts == lastVerts)
			{
				Vector3[] w = last.verts; int S = PQS.cacheSideVertCount, i = lastCell;
				if (Ray(-last.positionPlanet, dir, lastUpper ? w[i + 1] : w[i], w[i + S], lastUpper ? w[i + S + 1] : w[i + 1], out double h, out Vector3d n) && h > 0)
				{
					Hits++; Reused++;
					alt = h - pqs.radius; normal = ((Vector3d)frame.TransformDirection((Vector3)n)).normalized;
					return true;
				}
			}
			PQ q = Nearest(pqs.quads, dir);   // the cube face
			if (q == null) { NoQuad++; return false; }
			Vector3d onFace = dir / Vector3d.Dot(dir, q.positionPlanePosition);   // the point on that face of the unit cube
			q = Leaf(q, onFace);
			if (q == null) { NoQuad++; return false; }
			if (Hit(b, q, dir, frame, out alt, out normal)) return true;
			// a point just across the quad's edge: its neighbours (descended to their leaves the same way)
			foreach (PQ nb in new[] { q.north, q.south, q.east, q.west })
			{
				PQ c = nb != null ? Leaf(nb, onFace) : null;
				if (c != null && c != q && Hit(b, c, dir, frame, out alt, out normal)) { Missed--; return true; }
			}
			return false;
		}

		// diagnostics for the in-game test: the quad tree round a point
		public static string Tree(CelestialBody b, double lat, double lon)
		{
			PQS pqs = b.pqsController;
			Vector3d dir = ((Vector3d)Frame(pqs).InverseTransformDirection((Vector3)(b.GetWorldSurfacePosition(lat, lon, 0) - b.position).normalized)).normalized;
			int maxSub = 0, visible = 0, total = 0; PQ bestVis = null; double bd = -2;
			var stack = new System.Collections.Generic.Stack<PQ>();
			foreach (PQ r in pqs.quads) if (r != null) stack.Push(r);
			while (stack.Count > 0)
			{
				PQ q = stack.Pop(); total++;
				maxSub = Math.Max(maxSub, q.subdivision);
				if (q.isVisible) { visible++; double d = Vector3d.Dot(q.positionPlanetRelative, dir); if (d > bd) { bd = d; bestVis = q; } }
				if (q.subNodes != null) foreach (PQ c in q.subNodes) if (c != null) stack.Push(c);
			}
			PQ found = Nearest(pqs.quads, dir);
			string path = "";
			while (found != null) { path += found.subdivision + (found.isSubdivided ? "S" : "") + (found.isVisible ? "V" : "") + (found.subNodes == null ? "n" : "") + " "; if (!found.isSubdivided || found.subNodes == null) break; found = Nearest(found.subNodes, dir); }
			return "tree: " + total + " quads, " + visible + " visible, deepest subdiv " + maxSub + ", maxLevel " + pqs.maxLevel + "; nearest visible quad subdiv " + (bestVis != null ? bestVis.subdivision + " dot " + bd.ToString("F7") : "-") + "; descent path " + path;
		}

		// children tile their parent's square on the cube face: the one whose square holds the point (smallest largest-component distance)
		static PQ Leaf(PQ q, Vector3d onFace)
		{
			while (q.isSubdivided && q.subNodes != null)
			{
				PQ best = null; double bd = double.MaxValue;
				foreach (PQ c in q.subNodes)
				{
					if (c == null) continue;
					Vector3d d = onFace - c.positionPlanePosition;
					double m = Math.Max(Math.Abs(d.x), Math.Max(Math.Abs(d.y), Math.Abs(d.z)));
					if (m < bd) { bd = m; best = c; }
				}
				if (best == null) break;
				q = best;
			}
			return q;
		}

		static PQ Nearest(PQ[] qs, Vector3d dir)
		{
			PQ best = null; double bd = double.MinValue;
			foreach (PQ c in qs)
			{
				if (c == null) continue;
				double d = Vector3d.Dot(c.positionPlanetRelative, dir);
				if (d > bd) { bd = d; best = c; }
			}
			return best;
		}

		// In the PQS frame (the quads' parent) a vertex sits at quad.positionPlanet + vert: the quad mesh is built that way
		// (PQS: verts = InverseTransformPoint(planet-relative)), whichever parent the quad hangs on. The ray runs from the planet's
		// centre along the point's direction; doubles, because at planet radius floats are only good to centimetres.
		// the frame quads are placed in: their parent (the body, or PQS's local-space storage). PQS.GetRelativePosition uses a cached
		// rotation that can be far off it (20 degrees seen in game).
		static Transform Frame(PQS pqs)
		{
			foreach (PQ r in pqs.quads) if (r != null && r.transform.parent != null) return r.transform.parent;
			return null;
		}

		static bool Hit(CelestialBody b, PQ q, Vector3d u, Transform frame, out double alt, out Vector3d normal)
		{
			alt = 0; normal = Vector3d.zero;
			Vector3[] v = q.verts;
			int S = PQS.cacheSideVertCount;
			if (!q.isBuilt || v == null || v.Length < S * S) { NoQuad++; return false; }
			PQS pqs = q.sphereRoot;
			Vector3d o = -q.positionPlanet;   // the planet's centre, quad-relative (the mesh is built round positionPlanet; transform.localPosition is not that for quads in local-space storage)
			// the grid cell from the quad's edge vectors, then rings of cells round it until a triangle is hit
			Vector3d c0 = v[0], ex = (Vector3d)v[S - 1] - c0, ey = (Vector3d)v[(S - 1) * S] - c0;
			Vector3d d = o + u * Vector3d.Dot(c0 - o, u) - c0;   // where the ray passes the corner's height, relative to the corner
			ex -= u * Vector3d.Dot(ex, u); ey -= u * Vector3d.Dot(ey, u);
			double exx = Vector3d.Dot(ex, ex), exy = Vector3d.Dot(ex, ey), eyy = Vector3d.Dot(ey, ey), det = exx * eyy - exy * exy;
			if (det <= 0) { Missed++; return false; }
			double dx = Vector3d.Dot(d, ex), dy = Vector3d.Dot(d, ey);
			int cx = Mathf.Clamp((int)((dx * eyy - dy * exy) / det * (S - 1)), 0, S - 2), cy = Mathf.Clamp((int)((dy * exx - dx * exy) / det * (S - 1)), 0, S - 2);
			for (int r = 0; r <= 2; r++)   // the estimate is good to a cell; further out the point is in another quad
				for (int y = cy - r; y <= cy + r; y++)
					for (int x = cx - r; x <= cx + r; x++)
					{
						if (x < 0 || y < 0 || x > S - 2 || y > S - 2 || Mathf.Max(Mathf.Abs(x - cx), Mathf.Abs(y - cy)) != r) continue;   // ring r round the estimate
						int i = x + y * S;
						bool lower = Ray(o, u, v[i], v[i + S], v[i + 1], out double h, out Vector3d n);
						if (lower || Ray(o, u, v[i + 1], v[i + S], v[i + S + 1], out h, out n))
						{
							last = q; lastVerts = v; lastCell = i; lastUpper = !lower;
							if (r <= 1) Hits++; else Rescued++;
							if (Hits % 400 == 1)
							{
								Vector3d lp = (Vector3d)q.transform.localPosition;
								LastHit = "h " + h.ToString("F1") + ", alt " + (h - pqs.radius).ToString("F2") + ", pqs.radius " + pqs.radius.ToString("F1") + ", body.Radius " + b.Radius.ToString("F1") + ", |localPosition| " + lp.magnitude.ToString("F1") + ", |positionPlanet| " + q.positionPlanet.magnitude.ToString("F1")
									+ ", |lp+v[mid]| " + (lp + (Vector3d)v[S * S / 2]).magnitude.ToString("F1") + ", |positionPlanet+v[mid]| " + (q.positionPlanet + (Vector3d)v[S * S / 2]).magnitude.ToString("F1")
									 + ", lp dir dot " + Vector3d.Dot(lp.normalized, q.positionPlanetRelative).ToString("F6") + ", parent " + (q.transform.parent != null ? q.transform.parent.name : "-") + ", subdiv " + q.subdivision;
							}
							alt = h - pqs.radius;
							normal = ((Vector3d)frame.TransformDirection((Vector3)n)).normalized;
							return true;
						}
					}
			Missed++;
			if (Missed % 500 == 1)
				LastMiss = "subdiv " + q.subdivision + ", leaf " + !q.isSubdivided + ", dir.dot " + Vector3d.Dot(q.positionPlanetRelative, u).ToString("F6") + ", quad localPosition " + q.transform.localPosition.ToString("F0")
					+ ", positionPlanet " + ((Vector3)q.positionPlanet).ToString("F0") + ", v0 " + v[0].ToString("F1") + ", cell " + cx + "," + cy;
			return false;
		}

		// the line o + u*h through triangle abc (any h), with the triangle's normal turned to u
		static bool Ray(Vector3d o, Vector3d u, Vector3d a, Vector3d b, Vector3d c, out double h, out Vector3d n)
		{
			h = 0; n = Vector3d.zero;
			Vector3d e1 = b - a, e2 = c - a, p = Vector3d.Cross(u, e2);
			double det = Vector3d.Dot(e1, p);
			if (Math.Abs(det) < 1e-12) return false;
			double inv = 1 / det;
			Vector3d s = o - a;
			double bu = Vector3d.Dot(s, p) * inv;
			if (bu < -1e-6 || bu > 1 + 1e-6) return false;
			Vector3d qv = Vector3d.Cross(s, e1);
			double bv = Vector3d.Dot(u, qv) * inv;
			if (bv < -1e-6 || bu + bv > 1 + 1e-6) return false;
			h = Vector3d.Dot(e2, qv) * inv;
			n = Vector3d.Cross(e1, e2).normalized;
			if (Vector3d.Dot(n, u) < 0) n = -n;
			return true;
		}
	}
}
