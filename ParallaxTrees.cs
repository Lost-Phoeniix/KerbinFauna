using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Unity.Collections;
using UnityEngine;

namespace KerbinFauna
{
	// Where Parallax Continued stands its trees and rocks, read at runtime by reflection (no dependency: without Parallax, or if its fields
	// change, there are simply none). For every collideable scatter on the finest terrain quads Parallax keeps its objects'
	// quad-local positions on the CPU (CollisionManager.collisionData, read back for its colliders, which it builds only for objects
	// touching a craft). Each object: the scatter's collision mesh (meshLOD1: an oak's trunk with its branches) and its world matrix,
	// stood upright on the quad (radial up), turned by its rotation about up, scaled.
	// Land animals walk round what is in their way (InTheWay, FaunaWorld.Obstruct); flocks land in the upright ones (Near).
	static class ParallaxTrees
	{
		static bool tried, ok, warned;
		public static string Seen = "";   // the last Near: quads with data, objects on them, the nearest one's distance
		static FieldInfo fData, fQuadSystem, fQuad, fLocal, fDisposed, fIndex, fScatters, fRenderer, fMesh, fDist, fAlign;

		static int Offset(Type t, string field) => (int)System.Runtime.InteropServices.Marshal.OffsetOf(t, field);

		static bool Init()
		{
			if (tried) return ok;
			tried = true;
			try
			{
				Type cm = null;
				foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies()) if ((cm = a.GetType("Parallax.CollisionManager", false)) != null) break;
				if (cm == null) return false;
				Assembly pa = cm.Assembly;
				Type data = pa.GetType("Parallax.ScatterColliderData"), sys = pa.GetType("Parallax.ScatterSystemQuadData"), sc = pa.GetType("Parallax.Scatter"),
					rend = pa.GetType("Parallax.ScatterRenderer"), dist = pa.GetType("Parallax.DistributionParams"), pos = pa.GetType("Parallax.PositionData");
				fData = cm.GetField("collisionData"); fScatters = cm.GetField("collideableScatters");
				fQuadSystem = data.GetField("scatterSystemQuad"); fLocal = data.GetField("quadLocalData"); fDisposed = data.GetField("disposed"); fIndex = data.GetField("collideableScattersIndex");
				fQuad = sys.GetField("quad"); fRenderer = sc.GetField("renderer"); fMesh = rend.GetField("meshLOD1"); fDist = sc.GetField("distributionParams"); fAlign = dist.GetField("alignToTerrainNormal");
				// read as a struct of the same layout (its objects boxed one by one would cost milliseconds a quad): only while the layout is the known one
				bool known = System.Runtime.InteropServices.Marshal.SizeOf(pos) == 32 && Offset(pos, "localPos") == 0 && Offset(pos, "localScale") == 12 && Offset(pos, "rotation") == 24 && Offset(pos, "index") == 28;
				normalAt = sys.GetMethod("GetTerrainNormal", new[] { typeof(uint) });
				asPlaced = typeof(NativeArray<>).MakeGenericType(pos).GetMethod("Reinterpret", new[] { typeof(int) })?.MakeGenericMethod(typeof(Placed));
				ok = known && asPlaced != null && fData != null && fScatters != null && fQuadSystem != null && fLocal != null && fDisposed != null && fIndex != null && fQuad != null && fRenderer != null && fMesh != null && fDist != null && fAlign != null;
			}
			catch (Exception e) { Debug.LogWarning("[KerbinFauna] Parallax trees not readable: " + e.Message); ok = false; }
			Debug.Log("[KerbinFauna] Parallax trees " + (ok ? "and rocks readable: flocks can land in them, land animals walk round them" : "not found: flocks land on the ground"));
			return ok;
		}

		// Parallax's PositionData as it lies in memory
#pragma warning disable 0649   // filled by Parallax, not here
		struct Placed { public Vector3 pos, scale; public float turn; public uint index; }
#pragma warning restore 0649
		// each quad's objects, the box they lie in, the largest scale, and the slope's normal under each (the quad's own space; zero: not looked up yet)
		sealed class Quad { public Placed[] v; public Vector3[] normal; public Bounds box; public float large; }
		static readonly System.Runtime.CompilerServices.ConditionalWeakTable<object, Quad> read = new System.Runtime.CompilerServices.ConditionalWeakTable<object, Quad>();
		static MethodInfo asPlaced, normalAt;

		static Quad Read(object d) => read.GetValue(d, _ =>
		{
			var q = new Quad { v = ((NativeArray<Placed>)asPlaced.Invoke(fLocal.GetValue(d), new object[] { 32 })).ToArray() };
			q.normal = new Vector3[q.v.Length];
			if (q.v.Length > 0) q.box = new Bounds(q.v[0].pos, Vector3.zero);
			foreach (Placed p in q.v) { q.box.Encapsulate(p.pos); q.large = Mathf.Max(q.large, p.scale.x, p.scale.z); }
			return q;
		});

		// calls see(mesh, world matrix, distance) for the objects within radius of centre (world) whose model stands at least `low` m over
		// its foot; tilted: those that lie on the slope too (rocks), and those that only reach in: a slab's origin lay 50 m off, its side at 20 (Tylo)
		internal static void Visit(Vector3 centre, float radius, bool tilted, float low, Action<Mesh, Matrix4x4, float, bool> see)   // see: mesh, where, how far, laid on the slope (rocks) or upright (trees)
		{
			if (!Init()) return;
			try
			{
				var scatters = (Array)fScatters.GetValue(null);
				if (!(fData.GetValue(null) is IEnumerable all) || scatters == null) return;
				int quads = 0, reached = 0, objects = 0; float nearest = float.MaxValue;
				foreach (object d in all)
				{
					quads++;
					if ((bool)fDisposed.GetValue(d)) continue;
					object scatter = scatters.GetValue((int)fIndex.GetValue(d));
					bool lies = (int)fAlign.GetValue(fDist.GetValue(scatter)) == 1;
					if (lies && !tilted) continue;
					var mesh = fMesh.GetValue(fRenderer.GetValue(scatter)) as Mesh;
					var quad = fQuad.GetValue(fQuadSystem.GetValue(d)) as PQ;
					if (mesh == null || quad == null) continue;
					Transform qt = quad.gameObject.transform;
					Vector3 at = qt.InverseTransformPoint(centre);
					if (at.magnitude > radius + 1500) continue;   // a finest quad is under a kilometre across (Kerbin): not even read
					Quad q = Read(d);
					Vector3 min = mesh.bounds.min, max = mesh.bounds.max;   // how far it reaches from its origin
					float reach = tilted ? new Vector2(Mathf.Max(-min.x, max.x), Mathf.Max(-min.z, max.z)).magnitude : 0, far = radius + reach * q.large;
					if (q.box.SqrDistance(at) > far * far) continue;
					reached++;
					float tall = mesh.bounds.max.y;
					Quaternion upright = Quaternion.FromToRotation(Vector3.up, qt.InverseTransformDirection((qt.position - quad.sphereRoot.transform.position).normalized));
					Matrix4x4 toWorld = qt.localToWorldMatrix;
					for (int k = 0; k < q.v.Length; k++)
					{
						Placed p = q.v[k];
						float r = (p.pos - at).magnitude;
						objects++; nearest = Mathf.Min(nearest, r);
						if (r > radius + reach * Mathf.Max(p.scale.x, p.scale.z) || tall * p.scale.y < low) continue;
						if (lies && normalAt == null) lies = false;   // another Parallax version: upright
						if (lies && q.normal[k] == Vector3.zero) q.normal[k] = qt.InverseTransformDirection((Vector3)normalAt.Invoke(fQuadSystem.GetValue(d), new object[] { p.index }));
						see(mesh, toWorld * Matrix4x4.TRS(p.pos, (lies ? Quaternion.FromToRotation(Vector3.up, q.normal[k]) : upright) * Quaternion.AngleAxis(p.turn, Vector3.up), p.scale), r, lies);
					}
				}
				Seen = quads + " quads with collideable data, " + reached + " in reach, " + objects + " objects on those, nearest " + nearest.ToString("F0", System.Globalization.CultureInfo.InvariantCulture) + " m";
			}
			catch (Exception e) { if (!warned) { warned = true; Debug.LogWarning("[KerbinFauna] Parallax trees: " + e); } }
		}

		// the upright objects within radius of centre (world), nearest first: their collision mesh and world matrix
		public static List<KeyValuePair<Mesh, Matrix4x4>> Near(Vector3 centre, float radius)
		{
			var found = new List<KeyValuePair<Mesh, Matrix4x4>>(); var dist = new List<float>();
			Visit(centre, radius, false, 0, (mesh, m, r, _) =>
			{
				int k = dist.BinarySearch(r); if (k < 0) k = ~k;
				dist.Insert(k, r); found.Insert(k, new KeyValuePair<Mesh, Matrix4x4>(mesh, m));
			});
			return found;
		}

		// ---- what an animal can't walk through ----

		const int Levels = 32, Strips = 4;
		// a model's separate pieces (a rock pile is many): what it takes up in each of 32 layers from its foot to the top, in 4 strips along x, as
		// boxes x0, z0, x1, z1 (x1 < x0: nothing there)
		static readonly Dictionary<Mesh, List<Vector4[]>> outlines = new Dictionary<Mesh, List<Vector4[]>>();
		static readonly Vector4 Nothing = new Vector4(float.MaxValue, float.MaxValue, float.MinValue, float.MinValue);
		static Vector4 Both(Vector4 a, Vector4 b) => new Vector4(Mathf.Min(a.x, b.x), Mathf.Min(a.y, b.y), Mathf.Max(a.z, b.z), Mathf.Max(a.w, b.w));

		static List<Vector4[]> Outline(Mesh mesh)
		{
			if (outlines.TryGetValue(mesh, out List<Vector4[]> pieces)) return pieces;
			outlines[mesh] = pieces = new List<Vector4[]>();
			Vector3[] v = mesh.vertices; int[] t = mesh.triangles;
			float step = mesh.bounds.max.y / Levels;
			if (step <= 0) return pieces;
			// pieces: triangles that share a corner (by place: a seam has the same corner twice)
			var root = new int[v.Length]; var first = new Dictionary<Vector3, int>();
			for (int i = 0; i < v.Length; i++) { if (!first.TryGetValue(v[i], out int same)) first[v[i]] = same = i; root[i] = same; }
			int Root(int i) { while (root[i] != i) i = root[i] = root[root[i]]; return i; }
			for (int k = 0; k + 2 < t.Length; k += 3) { root[Root(t[k])] = Root(t[k + 1]); root[Root(t[k + 1])] = Root(t[k + 2]); }
			var side = new Dictionary<int, Vector2>();   // each piece from x to x
			for (int i = 0; i < v.Length; i++) { int r = Root(i); side[r] = side.TryGetValue(r, out Vector2 x) ? new Vector2(Mathf.Min(x.x, v[i].x), Mathf.Max(x.y, v[i].x)) : new Vector2(v[i].x, v[i].x); }
			var byRoot = new Dictionary<int, Vector4[]>();
			for (int k = 0; k + 2 < t.Length; k += 3)
			{
				int r = Root(t[k]);
				if (!byRoot.TryGetValue(r, out Vector4[] o)) { byRoot[r] = o = Enumerable.Repeat(Nothing, Levels * Strips + 1).ToArray(); pieces.Add(o); }
				const int Fine = 16;   // points strewn evenly over the triangle
				for (int i = 0; i <= Fine; i++)
					for (int j = 0; i + j <= Fine; j++)
					{
						Vector3 p = v[t[k]] + (v[t[k + 1]] - v[t[k]]) * i / Fine + (v[t[k + 2]] - v[t[k]]) * j / Fine;
						int l = Mathf.FloorToInt(p.y / step), s = Mathf.Clamp((int)((p.x - side[r].x) / Mathf.Max(side[r].y - side[r].x, 1e-5f) * Strips), 0, Strips - 1);
						if (l >= 0) { l = Mathf.Min(l, Levels - 1); o[l * Strips + s] = Both(o[l * Strips + s], new Vector4(p.x, p.z, p.x, p.z)); }
					}
			}
			foreach (Vector4[] o in pieces) o[Levels * Strips] = o.Aggregate(Both);   // the last: all of it, seen from above
			return pieces;
		}

		public struct Round { public Vector3 at; public float radius, height; public int rock; public bool tree; }   // tree: on a narrow foot, or hanging in the air: nothing to stand on

		// trunks and rocks within radius of centre (world) in the way of an animal this tall, as rounds (a big slab: a row for each of its strips). It
		// steps over what is lower than 0.15 of its height (0.35 looked wrong: shins through half-metre rocks, KSP 2026-12-22); over 0.7 are branches.
		// over: how high a point lies over the drawn ground. A group of slabs is one stiff model: 20 m from its origin it stands a metre off.
		// Places are relative to centre (the world shifts under a flying craft), worked out piece by piece as they are asked for: the caller can
		// go on next frame (all at once took up to 22 ms on Tylo). radius 0: a piece that is not in the way.
		public static IEnumerable<Round> InTheWay(Vector3 centre, float radius, float height, Func<Vector3, float> over)
		{
			var things = new List<KeyValuePair<Mesh, Matrix4x4>>(); var laid = new List<bool>(); int rock = 0, next = 0;
			Visit(centre, radius, true, 0.15f * height, (mesh, m, r, lies) => { things.Add(new KeyValuePair<Mesh, Matrix4x4>(mesh, Matrix4x4.Translate(-centre) * m)); laid.Add(lies); });
			return Rounds();
			IEnumerable<Round> Rounds() { foreach (KeyValuePair<Mesh, Matrix4x4> thing in things)
			{
				Mesh mesh = thing.Key; Matrix4x4 m = thing.Value; bool lies = laid[next++];
				if (mesh == null) continue;   // Parallax unloaded it since
				Vector3 s = m.lossyScale;
				float step = mesh.bounds.max.y / Levels * s.y;
				Vector3 origin = m.MultiplyPoint3x4(Vector3.zero);
				float Off(Vector3 at) => (at - origin).sqrMagnitude > 9 ? over(at) : 0;
				Vector3 Mid(Vector4 b) => m.MultiplyPoint3x4(new Vector3((b.x + b.z) / 2, 0, (b.y + b.w) / 2));
				foreach (Vector4[] o in Outline(mesh))
				{
					Vector4 all = o[Levels * Strips];
					Vector3 middle = Mid(all);
					if (middle.magnitude > radius + new Vector2((all.z - all.x) * s.x, (all.w - all.y) * s.z).magnitude / 2) continue;   // one of a group, out of reach
					rock++;
					yield return default;
					float off = Off(middle);
					var strips = new Vector4[Strips]; var tops = new int[Strips]; Vector4 whole = Nothing; int top = -1;
					for (int k = 0; k < Strips; k++)
					{
						strips[k] = Nothing; tops[k] = -1;
						for (int l = 0; l < Levels; l++)
						{
							Vector4 at = o[l * Strips + k];
							if (at.z < at.x) continue;
							tops[k] = l;
							if ((l + 1) * step + off > 0.15f * height && l * step + off <= 0.7f * height) strips[k] = Both(strips[k], at);
						}
						top = Mathf.Max(top, tops[k]); whole = Both(whole, strips[k]);
					}
					float Wide(Vector4 b) => Mathf.Max((b.z - b.x) * s.x, (b.w - b.y) * s.z);
					Vector4 foot = Nothing;
					for (int l = 0; l < Levels / 8; l++) for (int k = 0; k < Strips; k++) foot = Both(foot, o[l * Strips + k]);
					bool tree = !lies && (foot.z < foot.x || Wide(foot) < 0.5f * Wide(all));
					bool big = Mathf.Max((whole.z - whole.x) * s.x, (whole.w - whole.y) * s.z) > 1.5f * height;
					for (int strip = 0; strip < (big ? Strips : 1); strip++)
					{
						Vector4 at = big ? strips[strip] : whole;
						float x = (at.z - at.x) * s.x, z = (at.w - at.y) * s.z;   // its sides
						if (x <= 0 || z <= 0) continue;
						int n = Mathf.Clamp(Mathf.RoundToInt(Mathf.Max(x, z) / Mathf.Min(x, z)), 1, 8);
						for (int k = 0; k < n; k++)
						{
							float along = (k + 0.5f) / n;
							Vector3 spot = m.MultiplyPoint3x4(new Vector3(Mathf.Lerp(at.x, at.z, x > z ? along : 0.5f), 0, Mathf.Lerp(at.y, at.w, x > z ? 0.5f : along)));
							float tall = ((big ? tops[strip] : top) + 1) * step + (big ? Off(spot) : off);
							if (tall > 0.15f * height) yield return new Round { at = spot, radius = (Mathf.Min(x, z) + Mathf.Max(x, z) / n) / 3, height = tall, rock = rock, tree = tree };   // nearly out to the corners
						}
					}
				}
			} }
		}
	}
}
