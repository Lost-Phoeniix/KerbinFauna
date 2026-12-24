// Nests of tiny animals (MODEL nest = N): every "animal" of the herd is one nest, clay pipes on a dome, with raised clay roads leading off
// and up to N Tithers on each of them. They only ever walk on clay the mod draws itself: Parallax raises and lowers the visible soil by a
// hand's width, which would bury a four-centimetre animal. Who is where on a road follows from the metres walked (Shaders/Crawlers.shader).
using System;
using System.Collections.Generic;
using System.Globalization;
using KerbinFauna.Logic;
using UnityEngine;
using Random = System.Random;

namespace KerbinFauna
{
	public sealed partial class FaunaWorld
	{
		internal sealed class Road { public Vector4[] path = new Vector4[64]; public float length, share; public Mesh mesh; public float[] ground = new float[64]; public double[] x = new double[64], y = new double[64]; }
		internal sealed class Nest
		{
			public float size, ground = float.NaN, gx, gy; public Road[] roads; public int next; public float looked = float.NegativeInfinity;   // the slope of the ground there (m/m east, north)
			public float alarm, calm = float.NegativeInfinity;   // 0..1: how many guards are out; until when they stay
			public double walked, ran; public GameObject solid; public int shape;
		}

		const float DomeHigh = 0.6f, DomeWide = 2.6f, GuardRing = 1.25f, RoadHalf = 0.14f, RoadCurve = 1f;
		static readonly Mesh[] mounds = new Mesh[4]; static Mesh walkers, dots, mouth; static Material clay, crawlers; static bool nestTried;
		static readonly MaterialPropertyBlock nestProps = new MaterialPropertyBlock();
		internal static int NestSize(SpeciesDef s) => int.TryParse(s.Model?.Get("nest") ?? "", NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) ? Math.Min(n, 700) : 0;

		// nests stand some 30 m apart, never on a steep place
		Nest[] NewNests(LiveHerd h, int seed)
		{
			if (NestSize(h.sp) <= 0) return null;
			var rng = new Random(seed); int n = h.herd.A.Length; var all = new Nest[n]; double turn = rng.NextDouble() * 6.28;
			for (int i = 0; i < n; i++)
			{
				double r = 27 * Math.Sqrt(i + (n > 1 ? 0.4 : 0)), a = turn + 2.39996 * i; ref Animal at = ref h.herd.A[i];
				at.X = n == 1 ? 0 : r * Math.Cos(a) + 8 * (rng.NextDouble() - 0.5); at.Y = n == 1 ? 0 : r * Math.Sin(a) + 8 * (rng.NextDouble() - 0.5); at.State = AnimalState.Rest;
				if (!h.herd.Habitable(at.X, at.Y)) at.Alive = false;
				all[i] = new Nest { size = (float)(0.65 + 0.6 * rng.NextDouble()), shape = rng.Next(mounds.Length), roads = new Road[2 + rng.Next(3)], walked = rng.NextDouble() * 100, ran = rng.NextDouble() * 100 };
			}
			return all;
		}

		static float Dome(float r, float k) => DomeHigh * k * (1 - r * r / (DomeWide * DomeWide * k * k));

		static float GroundAt(LiveHerd h, double x, double y) { ToLatLon(h, x, y, out double la, out double lo); return (float)(DrawnGround.Sample(h.body, la, lo, out double g, out _) ? g : h.body.TerrainAltitude(la, lo, true)); }

		// a road wandering off from the nest; its spots stay, its heights follow the drawn ground (which gets finer as one comes nearer)
		static Road Lay(LiveHerd h, Nest q, int i, int k)
		{
			var rng = new Random(Catalogue.Seed(h.key + "/road/" + i + "/" + k)); var r = new Road { share = 0.35f + 0.65f * (float)rng.NextDouble() };
			double a = 2 * Math.PI * (k + 0.5 * rng.NextDouble()) / q.roads.Length + i, bend = 0, step = (9 + 13 * rng.NextDouble()) / 63;
			double x = h.herd.A[i].X + 0.75 * q.size * Math.Cos(a), y = h.herd.A[i].Y + 0.75 * q.size * Math.Sin(a);
			for (int j = 0; j < 64; j++) { r.x[j] = x; r.y[j] = y; bend = 0.9 * bend + 0.05 * (rng.NextDouble() - 0.5) * 2; a += bend * step / 0.3; x += step * Math.Cos(a); y += step * Math.Sin(a); }
			return r;
		}

		// looks the ground under it up again: its path in the nest's frame, and its mesh if that has changed. True: built
		static bool Follow(LiveHerd h, Nest q, int i, Road r)
		{
			float worst = r.mesh == null ? 1f : 0f; var g = new float[64];
			for (int j = 0; j < 64; j++) { g[j] = GroundAt(h, r.x[j], r.y[j]); worst = Mathf.Max(worst, Mathf.Abs(g[j] - r.ground[j])); }
			if (worst < 0.02f) return false;
			r.ground = g;
			for (int j = 0; j < 64; j++)
			{
				float x = (float)(r.x[j] - h.herd.A[i].X), z = (float)(r.y[j] - h.herd.A[i].Y), y = g[j] - q.ground + 0.2f;
				r.path[j] = new Vector4(x, Mathf.Max(y, Dome(Mathf.Sqrt(x * x + z * z), q.size) + q.gx * x + q.gy * z + 0.02f), z, 0);
			}
			for (int pass = 0; pass < 6; pass++) for (int j = 1; j < 63; j++) r.path[j].y = Mathf.Max(0.25f * r.path[j - 1].y + 0.5f * r.path[j].y + 0.25f * r.path[j + 1].y, r.path[j].y - 0.01f);   // no steps in it, and never lower than it was by much
			r.length = 0; for (int j = 1; j < 64; j++) r.length += ((Vector3)(r.path[j] - r.path[j - 1])).magnitude;
			// across: the walkable top, then sides that go down into the soil; three rings to a point, on the same smooth line the shader walks them along
			float[] ax = { -0.46f, -0.31f, -0.2f, -RoadHalf, -0.07f, 0, 0.07f, RoadHalf, 0.2f, 0.31f, 0.46f }, ay = { -0.5f, -0.22f, -0.06f, 0, 0, 0, 0, 0, -0.06f, -0.22f, -0.5f };
			const int Rings = 63 * 3 + 1; var v = new Vector3[Rings * 11]; var uv = new Vector2[v.Length]; var t = new List<int>();
			for (int k = 0; k < Rings; k++)
			{
				float u = Mathf.Min(k / 3f, 62.9999f); int j = (int)u; float f = u - j, f2 = f * f, f3 = f2 * f;
				Vector3 a = r.path[Math.Max(j - 1, 0)], b = r.path[j], c = r.path[j + 1], d = r.path[Math.Min(j + 2, 63)], m0 = (c - a) * 0.5f, m1 = (d - b) * 0.5f;
				Vector3 p = (2 * f3 - 3 * f2 + 1) * b + (f3 - 2 * f2 + f) * m0 + (3 * f2 - 2 * f3) * c + (f3 - f2) * m1, on = (6 * f2 - 6 * f) * (b - c) + (3 * f2 - 4 * f + 1) * m0 + (3 * f2 - 2 * f) * m1, side = Vector3.Cross(Vector3.up, on).normalized;
				for (int n = 0; n < 11; n++)
				{
					bool top = n >= 3 && n <= 7; float lump = top ? 0 : 0.10f * (Mathf.PerlinNoise(k * 0.21f + n * 7.7f, 3.1f) - 0.5f);
					v[k * 11 + n] = p + side * (ax[n] * (1 + lump * 3)) + Vector3.up * (ay[n] + lump - RoadCurve * Mathf.Min(ax[n] * ax[n], RoadHalf * RoadHalf));
					uv[k * 11 + n] = new Vector2(ax[n] * 0.9f + 0.5f, 0.1f + Mathf.PingPong(k * r.length / Rings * 0.45f, 0.85f));
					if (k > 0 && n > 0) { int e = k * 11 + n; t.Add(e - 12); t.Add(e - 1); t.Add(e); t.Add(e - 12); t.Add(e); t.Add(e - 11); }
				}
			}
			if (r.mesh == null) r.mesh = new Mesh(); r.mesh.Clear(); r.mesh.vertices = v; r.mesh.uv = uv; r.mesh.SetTriangles(t, 0); r.mesh.RecalculateNormals(); r.mesh.RecalculateBounds();
			return true;
		}

		void DrawNests(LiveHerd h, float dt, Camera cam)
		{
			if (cam == null || !NestMeshes(NestSize(h.sp))) return;
			Vector3d eye = cam.transform.position, o = HerdWorld(h, 0, 0); if ((AnimalWorld(h, 0) - eye).magnitude > 1500) { foreach (Nest q in h.nests) Unsolid(q); return; }
			Vector3d up = (o - h.body.position).normalized; Matrix4x4 frame = SchoolFrame(h); Vector4 east = frame.GetColumn(0), north = frame.GetColumn(1), high = frame.GetColumn(2);
			float day = Mathf.Clamp01((float)h.herd.Daylight * 3f), share = 0.12f + 0.88f * day; bool built = false;
			for (int i = 0; i < h.nests.Length; i++)
			{
				if (!h.herd.A[i].Alive) continue;
				Nest q = h.nests[i]; double nx = h.herd.A[i].X, ny = h.herd.A[i].Y;
				if (float.IsNaN(q.ground) || Time.time - q.looked > 4f) { q.looked = Time.time + 0.1f * i; q.ground = GroundAt(h, nx, ny); q.gx = Mathf.Clamp((GroundAt(h, nx + 2, ny) - GroundAt(h, nx - 2, ny)) / 4, -0.35f, 0.35f); q.gy = Mathf.Clamp((GroundAt(h, nx, ny + 2) - GroundAt(h, nx, ny - 2)) / 4, -0.35f, 0.35f); }
				Vector3d at = HerdWorld(h, nx, ny) + up * q.ground; float d = (float)(at - eye).magnitude;
				if (d > 600) { Unsolid(q); continue; }
				// x east, y up, z north; the dome lies on the slope (sheared), its pipes stand straight
				var place = new Matrix4x4(east, high, north, new Vector4((float)at.x, (float)at.y, (float)at.z, 1f));
				var slope = Matrix4x4.identity; slope.m10 = q.gx; slope.m12 = q.gy;
				Matrix4x4 mound = place * slope * Matrix4x4.Scale(Vector3.one * q.size * h.grow);
				Graphics.DrawMesh(mounds[q.shape], mound, clay, drawLayer, null, 0, null, UnityEngine.Rendering.ShadowCastingMode.On, true);
				if (d < 60) Solid(q, mound); else Unsolid(q);
				// what steps on the dome or comes down beside it
				float touch = DomeWide * q.size + 0.4f; bool hit = false;
				if (d < 300) foreach (Vessel v in FlightGlobals.VesselsLoaded) if (v != null && v.mainBody == h.body && (v.GetWorldPos3D() - at).magnitude < touch + (v.isEVA ? 0 : 0.5 * v.vesselSize.magnitude)) hit = true;
				if (hit) q.calm = Time.time + 25f;
				q.alarm = Mathf.MoveTowards(q.alarm, Time.time < q.calm ? 1f : 0f, dt * (Time.time < q.calm ? 0.12f : 0.02f));
				q.walked += dt * 0.12f * (1 + q.alarm) * (0.4f + 0.6f * day); q.ran += dt * 0.35f;
				if (d > 110) continue;
				for (int k = 0; k < q.roads.Length; k++)
				{
					if (q.roads[k] == null) { if (built) continue; q.roads[k] = Lay(h, q, i, k); Follow(h, q, i, q.roads[k]); built = true; }
					Road r = q.roads[k];
					Graphics.DrawMesh(r.mesh, place, clay, drawLayer, null, 0, null, UnityEngine.Rendering.ShadowCastingMode.Off, true);
					Vector4 e = r.path[63]; Graphics.DrawMesh(mouth, place * Matrix4x4.Translate(e), clay, drawLayer, null, 0, null, UnityEngine.Rendering.ShadowCastingMode.On, true);
					float near = float.MaxValue; for (int j = 0; j < 64; j += 7) near = Mathf.Min(near, (place.MultiplyPoint3x4(r.path[j]) - (Vector3)eye).magnitude);
					if (near < 45) Walk(near < 14 ? walkers : dots, place, r.path, new Vector4(64, r.length, RoadHalf, r.share * share), new Vector4(0, -RoadCurve, 1, 0), (float)(q.walked % (16 * r.length)));
				}
				if (!built && q.roads[q.next = (q.next + 1) % q.roads.Length] is Road old && old.mesh != null && Time.frameCount % 97 == i % 97) built = Follow(h, q, i, old);
				if (q.alarm > 0.01f && d < 45)
				{
					// the guards: round and round on the dome, spread over all its walkable width
					float ring = GuardRing * q.size; for (int j = 0; j < 64; j++) { float a = j / 63f * 2 * Mathf.PI, x = ring * Mathf.Cos(a), z = ring * Mathf.Sin(a); ringPath[j] = new Vector4(x, Dome(ring, q.size), z, 0); }   // side is outward
					float len = 2 * Mathf.PI * ring, fall = DomeHigh * q.size / (DomeWide * DomeWide * q.size * q.size);
					Walk(d < 14 ? walkers : dots, place * slope, ringPath, new Vector4(64, len, 0.55f * q.size, q.alarm), new Vector4(-2 * fall * ring, -fall, 2.2f, 1), (float)(q.ran % (16 * len)));
				}
			}
		}
		static readonly Vector4[] ringPath = new Vector4[64];

		static void Walk(Mesh m, Matrix4x4 place, Vector4[] path, Vector4 trail, Vector4 across, float walked)
		{
			nestProps.Clear(); nestProps.SetVectorArray("_Path", path); nestProps.SetVector("_Trail", trail); nestProps.SetVector("_Across", across); nestProps.SetFloat("_Walked", walked);
			Graphics.DrawMesh(m, place, crawlers, drawLayer, null, 0, nestProps, UnityEngine.Rendering.ShadowCastingMode.Off, true);
		}

		// a nest near the camera can be bumped into
		void Solid(Nest q, Matrix4x4 at)
		{
			if (q.solid == null) { q.solid = new GameObject("KerbinFauna nest") { layer = 15 }; q.solid.transform.SetParent(transform, false); q.solid.AddComponent<MeshCollider>().sharedMesh = mounds[q.shape]; }
			Transform t = q.solid.transform; Vector3 p = at.GetColumn(3);
			if ((t.position - p).sqrMagnitude > 1e-6f) { t.position = p; t.rotation = Quaternion.LookRotation(at.GetColumn(2), at.GetColumn(1)); t.localScale = Vector3.one * at.GetColumn(1).magnitude; }
		}
		static void Unsolid(Nest q) { if (q.solid != null) { Destroy(q.solid); q.solid = null; } }
		static void DropNests(LiveHerd h) { if (h.nests != null) foreach (Nest q in h.nests) { Unsolid(q); foreach (Road r in q.roads) if (r?.mesh != null) Destroy(r.mesh); } }

		// ---- made here: the clay and the walkers ----

		static bool NestMeshes(int count)
		{
			if (nestTried) return crawlers != null;
			nestTried = true;
			Shader walk = Bundle("KerbinFauna/fauna.bundle")?.LoadAsset<Shader>("CrawlersShader"), skin = Creature();
			if (walk == null || skin == null) { Debug.LogWarning("[KerbinFauna] an older fauna.bundle without the crawlers: no nests"); return false; }
			const int N = 256; var tex = new Texture2D(N, N, TextureFormat.RGB24, true) { wrapMode = TextureWrapMode.Mirror };
			for (int y = 0; y < N; y++) for (int x = 0; x < N; x++)
			{
				float a = Mathf.PerlinNoise(x * 0.06f, y * 0.06f), b = Mathf.PerlinNoise(x * 0.31f + 9, y * 0.31f), pellet = Mathf.PerlinNoise(x * 0.7f, y * 0.7f + 4), s = y < N / 20 ? 0.12f : 0.55f + 0.35f * a + 0.25f * b - 0.25f * Mathf.Clamp01(3 * pellet - 1.9f);
				tex.SetPixel(x, y, new Color(0.60f * s, 0.41f * s, 0.27f * s));   // the lowest strip dark: the holes
			}
			tex.Apply(true, true);
			clay = new Material(skin) { mainTexture = tex }; clay.SetFloat("_Glossiness", 0.1f); clay.SetFloat("_Cull", 0f);
			crawlers = new Material(walk);
			for (int k = 0; k < mounds.Length; k++) mounds[k] = Mound(new Random(41 + k), false);
			mouth = Mound(new Random(7), true); walkers = Walkers(count, true); dots = Walkers(count, false);
			return true;
		}

		// the dome with its pipes, leaning together; broad side east and west, so that the noon sun meets the thin edge. Small: one short pipe
		static Mesh Mound(Random rng, bool small)
		{
			var v = new List<Vector3>(); var uv = new List<Vector2>(); var t = new List<int>(); float R() => (float)rng.NextDouble();
			void Skin(int from, int rows, int cols) { for (int r = 1; r < rows; r++) for (int c = 1; c < cols; c++) { int e = from + r * cols + c; t.Add(e - cols - 1); t.Add(e - 1); t.Add(e); t.Add(e - cols - 1); t.Add(e); t.Add(e - cols); } }
			const int Cols = 25; float px = R() * 50;
			if (!small)
			{
				for (int r = 0; r < 12; r++) for (int c = 0; c < Cols; c++)
				{
					float d = 3.15f * r / 11, a = 2 * Mathf.PI * c / (Cols - 1), rough = d > 1.95f ? 0.12f * (Mathf.PerlinNoise(px + 1.5f * d * Mathf.Cos(a), 20 + 1.5f * d * Mathf.Sin(a)) - 0.5f) * Mathf.Min((d - 1.95f) * 2, 1) : 0;
					v.Add(new Vector3(d * Mathf.Cos(a), Dome(d, 1) + rough, d * Mathf.Sin(a))); uv.Add(new Vector2(0.5f + 0.4f * d * Mathf.Cos(a), 0.5f + 0.14f * d * Mathf.Sin(a)));
				}
				Skin(0, 12, Cols);
			}
			int pipes = small ? 1 : 5 + rng.Next(5);
			for (int k = 0; k < pipes; k++)
			{
				float a = 2.39996f * k + R(), d = small ? 0 : 0.17f + 0.13f * Mathf.Sqrt(k) + 0.06f * R(), high = small ? 0.22f : (1.5f - 0.13f * k) * (0.75f + 0.35f * R()), wide = small ? 0.09f : 0.15f + 0.05f * R(), lean = 0.55f + 0.2f * R(); int from = v.Count;
				Vector3 foot = new Vector3(d * Mathf.Cos(a), small ? -0.25f : 0.35f, 1.5f * d * Mathf.Sin(a)), tip = new Vector3(foot.x * (1 - lean), high + (small ? 0 : 0.45f), foot.z * (1 - lean * 0.6f)); float twist = R() * 6;
				const int Up = 14;   // the last three rings turn in and go down the hole
				for (int r = 0; r < Up + 3; r++) for (int c = 0; c < Cols; c++)
				{
					float s = Mathf.Min(r, Up - 1) / (float)(Up - 1), b = 2 * Mathf.PI * c / (Cols - 1), flute = 1 + 0.10f * Mathf.Cos(7 * b + twist + 2 * s), lump = 1 + 0.22f * (Mathf.PerlinNoise(px + k * 9 + 2.2f * s * high * 2, 1.3f * Mathf.Cos(b) + 3) - 0.5f), w = wide * (1.5f - 0.75f * s + 0.12f * Mathf.Clamp01((s - 0.85f) * 7)) * flute * lump;
					if (r >= Up) w *= r == Up ? 0.72f : 0.55f;
					Vector3 p = Vector3.Lerp(foot, tip, s) + new Vector3(0.62f * w * Mathf.Cos(b), 0, 1.25f * w * Mathf.Sin(b)); if (r > Up) p.y -= (r - Up) * 0.12f; else if (r == Up - 1) p.y += 0.02f * Mathf.Sin(3 * b);
					v.Add(p); uv.Add(new Vector2(c / 24f + k * 0.13f, r > Up ? 0.02f : 0.1f + 0.85f * Mathf.PingPong(s * high * 0.7f + k * 0.17f, 1)));
				}
				Skin(from, Up + 3, Cols);
			}
			var m = new Mesh { vertices = v.ToArray(), uv = uv.ToArray() }; m.SetTriangles(t, 0); m.RecalculateNormals(); m.RecalculateBounds(); return m;
		}

		// N Tithers 4 cm long in one mesh, all at the origin: the shader puts each in its place. full: with legs, fork and load; else a body of a few triangles
		static Mesh Walkers(int count, bool full)
		{
			var one = new List<Vector3>(); var nrm = new List<Vector3>(); var col = new List<Color>(); var leg = new List<Vector2>(); var tri = new List<int>();
			int Put(Vector3 p, Vector3 n, Color c, float phase = -1, float foot = 0) { one.Add(p); nrm.Add(n); col.Add(c); leg.Add(new Vector2(phase, foot)); return one.Count - 1; }
			Color black = new Color(0.05f, 0.045f, 0.05f, 0), rim = new Color(0.55f, 0.27f, 0.06f, 0), limb = new Color(0.16f, 0.09f, 0.06f, 0), load = new Color(0.3f, 0.4f, 0.12f, 1); int side = full ? 8 : 4; const float Body = 0.0165f;
			int topAt = Put(new Vector3(0, Body + 0.007f, -0.001f), Vector3.up, black), first = one.Count;
			for (int k = 0; k < side; k++) { float a = 2 * Mathf.PI * (k + 0.5f) / side; Put(new Vector3(0.0105f * Mathf.Sin(a), Body, 0.0155f * Mathf.Cos(a)), new Vector3(Mathf.Sin(a), 0.35f, Mathf.Cos(a)), full ? rim : black); }
			int under = Put(new Vector3(0, Body - 0.004f, 0), Vector3.down, black);
			for (int k = 0; k < side; k++) { int a = first + k, b = first + (k + 1) % side; tri.AddRange(new[] { topAt, a, b }); if (full) tri.AddRange(new[] { under, b, a }); }
			if (full)
			{
				for (int k = 0; k < 6; k++)
				{
					float s = k < 3 ? 1 : -1, z = 0.0105f * (1 - k % 3), phase = ((k % 3) + (k < 3 ? 0 : 1)) % 2 * 0.5f; var up = new Vector3(s * 0.4f, 0.9f, 0);
					int a = Put(new Vector3(s * 0.008f, Body, z * 0.7f - 0.0009f), up, limb, phase), b = Put(new Vector3(s * 0.008f, Body, z * 0.7f + 0.0009f), up, limb, phase);
					int c = Put(new Vector3(s * 0.017f, 0.025f, z * 1.3f - 0.0008f), up, limb, phase, 0.5f), d = Put(new Vector3(s * 0.017f, 0.025f, z * 1.3f + 0.0008f), up, limb, phase, 0.5f), f = Put(new Vector3(s * 0.025f, 0, z * 1.8f), up, limb, phase, 1);
					tri.AddRange(new[] { a, c, b, b, c, d, c, f, d });
				}
				foreach (float s in new[] { 1f, -1f }) { int a = Put(new Vector3(s * 0.003f, Body, 0.014f), Vector3.up, limb), b = Put(new Vector3(s * 0.006f, Body, 0.013f), Vector3.up, limb), c = Put(new Vector3(s * 0.005f, Body + 0.012f, 0.024f), Vector3.up, limb); tri.AddRange(new[] { a, b, c }); }
				int l0 = Put(new Vector3(0, Body + 0.009f, 0.021f), Vector3.right, load), l1 = Put(new Vector3(0.002f, Body + 0.026f, 0.034f), Vector3.right, load), l2 = Put(new Vector3(-0.001f, Body + 0.043f, 0.022f), Vector3.right, load), l3 = Put(new Vector3(0.001f, Body + 0.030f, 0.005f), Vector3.right, load);
				tri.AddRange(new[] { l0, l1, l2, l0, l2, l3 });
			}
			int n = one.Count; var v = new List<Vector3>(); var vn = new List<Vector3>(); var vc = new List<Color>(); var u0 = new List<Vector2>(); var u1 = new List<Vector2>(); var u2 = new List<Vector2>(); var t = new List<int>(); var rng = new Random(5);
			for (int k = 0; k < count; k++)
			{
				Vector2 where = new Vector2((float)rng.NextDouble(), (float)rng.NextDouble()), who = new Vector2((k + 0.5f) / count, (float)rng.NextDouble());
				v.AddRange(one); vn.AddRange(nrm); vc.AddRange(col); u2.AddRange(leg); for (int j = 0; j < n; j++) { u0.Add(where); u1.Add(who); } foreach (int j in tri) t.Add(j + k * n);
			}
			var m = new Mesh { indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 }; m.SetVertices(v); m.SetNormals(vn); m.SetColors(vc); m.SetUVs(0, u0); m.SetUVs(1, u1); m.SetUVs(2, u2); m.SetTriangles(t, 0); m.bounds = new Bounds(Vector3.zero, Vector3.one * 60); return m;
		}
	}
}
