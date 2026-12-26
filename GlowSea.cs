// The drawn sea of a bloom of glowing plankton (Shaders/GlowSea.shader): its own breakers at the shore, and a map of the stirred water that
// follows the camera. Works in the bloom's frame: x east, y up, z north, 0 at its middle on the sea. No KSP in here: the offline rig runs it too.
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace KerbinFauna
{
	public sealed class GlowSea : IDisposable
	{
		const int Even = 14; public const float Window = 160f;   // the stirred part round the focus: steps to its pressure; m
		readonly int Map, Flow;   // points of its light and of its flow
		const float Reach = 900f;   // m the grid goes from its middle: across a bloom of 450 m, wider for a wider one
		static Texture2D noise; static float[] even; static Mesh grid;
		readonly Material m; readonly float radius; RenderTexture stir, next, flow, flowNext; Texture2D shore;
		readonly Mesh quads = new Mesh { indexFormat = IndexFormat.UInt32 }; readonly CommandBuffer cb = new CommandBuffer { name = "KerbinFauna glow" };
		readonly List<Vector3> v = new List<Vector3>(); readonly List<Vector4> at = new List<Vector4>(); readonly List<Vector4> power = new List<Vector4>(); readonly List<int> tri = new List<int>();
		Vector2 middle; bool begun; float clock, still;
		public float Tall = 1.2f, Period = 6f;   // m, a big wave's height; s between waves

		public GlowSea(Shader sh, float radius, float curve, bool coarse = false)
		{
			Map = coarse ? 768 : 1536; Flow = coarse ? 256 : 512;
			this.radius = radius; m = new Material(sh); if (noise == null) noise = Noise(); if (grid == null) grid = Grid(Reach);
			m.SetTexture("_Noise", noise); m.SetFloat("_Bloom", radius); m.SetFloat("_Curve", curve); m.SetFloat("_Wider", Mathf.Max(1, 2 * radius / Reach));
		}

		/// <summary>The ground's height over the sea on n x n points across wide m (the bloom in the middle), and the time to the shore (Surf.Travel).</summary>
		public void Shore(float[] bed, float[] travel, int n, float wide)
		{
			if (shore != null) Kill(shore);
			shore = new Texture2D(n, n, TextureFormat.RGFloat, false, true) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
			var c = new Vector2[n * n]; for (int i = 0; i < c.Length; i++) c[i] = new Vector2(bed[i], travel[i]);
			shore.SetPixelData(c, 0); shore.Apply(false, true);
			m.SetTexture("_Shore", shore); m.SetFloat("_ShoreWide", wide);
		}
		public bool HasShore => shore != null;

		/// <summary>How thick they float at a point (x east, z north), as the shader has it (Thick).</summary>
		public static float Thick(float x, float z, float radius)
		{
			if (noise == null) noise = Noise();
			float u = Mathf.Repeat(x / 700 * 256 - 0.5f, 256), w = Mathf.Repeat(z / 700 * 256 - 0.5f, 256); int i = (int)u & 255, j = (int)w & 255, i1 = (i + 1) & 255, j1 = (j + 1) & 255; u -= Mathf.Floor(u); w -= Mathf.Floor(w);
			float n = Mathf.Lerp(Mathf.Lerp(even[j * 256 + i], even[j * 256 + i1], u), Mathf.Lerp(even[j1 * 256 + i], even[j1 * 256 + i1], u), w), r = Mathf.Sqrt(x * x + z * z) / radius;
			return Mathf.Clamp01(3 * (1 - r)) * Mathf.Lerp(0.3f, 1f, Mathf.SmoothStep(0, 1, Mathf.InverseLerp(0.35f, 0.6f, n)));
		}

		/// <summary>Something wide m went through the water from one point to the other (z: north) since the last step.
		/// push: the speed it gives the water there; firm: how much of that at once (0..1); ribbons: it leaves the cells in ribbons behind it.</summary>
		public void Stir(Vector2 from, Vector2 to, float wide, float how, Vector2 push = default(Vector2), float firm = 0f, bool ribbons = false)
		{
			if (how <= 0 && firm <= 0 || v.Count > 60000) return;
			Vector2 way = to - from; float len = way.magnitude; Vector2 a = len > 1e-4f ? way / len : Vector2.right, b = new Vector2(-a.y, a.x); int k = v.Count;
			void Corner(float s, float t) { Vector2 q = from + a * (s * wide + (s > 0 ? len : 0)) + b * (t * wide); v.Add(new Vector3(q.x, 0, q.y)); at.Add(new Vector4((s * wide + (s > 0 ? len : 0)) / wide, t, len / wide, ribbons ? wide : 0)); power.Add(new Vector4(how, push.x, push.y, firm)); }
			Corner(-1, -1); Corner(-1, 1); Corner(1, 1); Corner(1, -1);
			tri.Add(k); tri.Add(k + 1); tri.Add(k + 2); tri.Add(k); tri.Add(k + 2); tri.Add(k + 3);
		}

		// a piece of a bow wave's crest, running outwards by itself since the hull threw it up
		struct Crest { public Vector2 at, go, along; public float age, lasts, how, wide, gust; }
		readonly List<Crest> crests = new List<Crest>(); Vector2 bowWas; float gone, owed;

		static float Gust(float x, float y) => Mathf.Clamp01(1.6f * Mathf.PerlinNoise(x + 31.7f, y + 7.3f) - 0.3f);

		/// <summary>A hull wide and deep m (across and along its way) goes on its way (a unit vector) at speed, its bow now here. Its bow throws up a
		/// wave to each side: pieces that run outwards on their own, so the wake bends where the craft turned, some strong, some hardly there. Behind
		/// its stern the water follows it, and sways from side to side as behind every blunt body: about once in five widths of the way.</summary>
		public void Wake(Vector2 bow, Vector2 way, float speed, float wide, float deep)
		{
			Vector2 side = new Vector2(-way.y, way.x); float went = (bow - bowWas).magnitude; bowWas = bow; if (went > 30f) { owed = 0; return; }   // another craft, or the first time
			gone += went; owed += went; float every = Mathf.Max(0.3f, 0.03f * speed);
			for (; owed > every && crests.Count < 600; owed -= every)
				for (int s = -1; s <= 1; s += 2)
				{
					float how = Gust(gone / 4.1f, s * 40), run = 0.354f * speed * Mathf.Clamp(1.5f * Mathf.PerlinNoise(gone / 7.3f, 90 + s * 20) + 0.3f * (UnityEngine.Random.value - 0.5f), 0.1f, 1f);   // at most 19.5 degrees to each side, as every ship's in deep water; most lag behind, so there is no edge
					crests.Add(new Crest { at = bow - way * owed + side * (s * 0.45f * wide), go = side * (s * run), along = (way - side * (s * 0.35f)).normalized, lasts = Mathf.Min(4f, 45f / speed) * (0.5f + how), how = 0.09f * Mathf.Min(speed - 1f, 9f) * how, wide = 0.2f + 0.05f * wide, gust = UnityEngine.Random.value * 50 });
				}
			Vector2 stern = bow - way * deep; wide = Mathf.Max(wide, 1.8f); float beat = gone / (5f * wide);
			float sway = Mathf.Sin(2 * Mathf.PI * beat + 5 * Mathf.PerlinNoise(beat * 0.7f, 3.1f)) * (0.3f + Mathf.PerlinNoise(beat * 1.3f, 17.9f));
			Stir(stern - way * went, stern, 0.55f * wide, 0.02f * Mathf.Min(speed, 12f), way * (0.55f * speed) + side * (0.75f * speed * sway), 0.85f, true);
			for (int s = -1; s <= 1; s += 2) Stir(bow - way * (went + 0.4f * wide), bow - way * 0.4f * wide, 0.3f * wide, 0, side * (s * 0.3f * speed) + way * 0.2f * speed, 0.5f);   // the bow parts it
		}

		/// <summary>An animal long m and 2 x broad wide swims along fore (a unit vector), its middle here: it lights up all along, and its tail throws the
		/// water to one side and the other. cruise: the speed it goes at by itself; push: 1 at the surface, less from deeper down.</summary>
		public void Swim(Vector2 mid, Vector2 fore, float speed, float cruise, float len, float broad, float how, float push, int who)
		{
			float half = Mathf.Max(0, 0.5f * len - broad); Stir(mid - fore * half, mid + fore * half, broad, how);
			float sway = Mathf.Sin(2 * Mathf.PI * (clock * 1.4f * cruise / len + who * 0.37f) + 4 * Mathf.PerlinNoise(clock * cruise / len, who * 7.7f)); Vector2 tail = mid - fore * 0.5f * len;
			Stir(tail - fore * 0.1f, tail + fore * 0.1f, Mathf.Max(0.6f * broad, 0.15f), 0, (fore * 0.3f + new Vector2(-fore.y, fore.x) * sway) * (speed * push), 0.8f, true);
		}

		void Run(float dt)
		{
			for (int i = crests.Count - 1; i >= 0; i--)
			{
				Crest c = crests[i]; c.age += dt; if (c.age > c.lasts) { crests[i] = crests[crests.Count - 1]; crests.RemoveAt(crests.Count - 1); continue; }
				Vector2 from = c.at; c.at += c.go * dt; crests[i] = c; float u = c.age / c.lasts, left = Mathf.SmoothStep(0, 1, 5 * u) * (1 - u) * (1 - u), breaks = Gust(c.gust, c.age * 1.1f);   // it topples now here, now there
				Stir(c.at - c.along * 0.35f, c.at + c.along * 0.35f, c.wide * (1 + 0.6f * c.age), c.how * left * (0.15f + 1.2f * breaks), c.go * 1.2f, 0.6f * breaks * left);
			}
		}

		/// <summary>focus: where stirred water is shown, null for none; dark: 0 by day to 1 at night; rust: the colour it gives the sea by day, lit, w how strongly.</summary>
		public void Step(float dt, Vector2? focus, float dark, Vector4 rust)
		{
			clock += dt; Run(dt); m.SetFloat("_Clock", clock); m.SetFloat("_Dark", dark); m.SetVector("_Rust", rust); m.SetFloat("_Tall", Tall); m.SetFloat("_Period", Period);
			still = v.Count > 0 ? 0 : still + dt;
			if (dark <= 0f || focus == null || still > 25f) { begun = false; crests.Clear(); v.Clear(); at.Clear(); power.Clear(); tri.Clear(); m.SetVector("_StirAt", new Vector4(1e6f, 1e6f, Window, 0)); return; }   // by day, or once the last light has gone out, nothing of it is seen
			if (stir == null || !stir.IsCreated())
			{
				Release(); stir = Make(Map, true); next = Make(Map, true); flow = Make(Flow, false); flowNext = Make(Flow, false); begun = false; m.SetFloat("_StirSize", Map); m.SetFloat("_FlowSize", Flow);
			}
			float px = Window / Map; Vector2 to = new Vector2(Mathf.Round(focus.Value.x / px) * px, Mathf.Round(focus.Value.y / px) * px);
			Vector2 moved = begun ? (to - middle) / Window : Vector2.one * 9; middle = to; begun = true;
			m.SetVector("_StirAt", new Vector4(to.x, to.y, Window, 0)); m.SetVector("_Moved", moved); m.SetFloat("_Dt", dt); m.SetTexture("_Stir", stir);
			RenderTexture was = RenderTexture.active; bool any = v.Count > 0;
			if (any) { quads.Clear(); quads.SetVertices(v); quads.SetUVs(0, at); quads.SetUVs(1, power); quads.SetTriangles(tri, 0, false); v.Clear(); at.Clear(); power.Clear(); tri.Clear(); }
			void Water(int pass) { m.SetTexture("_Flow", flow); Graphics.Blit(flow, flowNext, m, pass); RenderTexture y = flow; flow = flowNext; flowNext = y; }
			void Things(RenderTexture on, int pass) { cb.Clear(); cb.SetRenderTarget(on); cb.DrawMesh(quads, Matrix4x4.identity, m, 0, pass); Graphics.ExecuteCommandBuffer(cb); }
			Water(3); if (any) Things(flow, 4); for (int i = 0; i < Even; i++) Water(5); Water(6); m.SetTexture("_Flow", flow);
			Graphics.Blit(stir, next, m, 1); if (any) Things(next, 2);
			RenderTexture.active = was; RenderTexture x = stir; stir = next; next = x; m.SetTexture("_Stir", stir);
		}

		public void Draw(Matrix4x4 world, Vector2 eye, Camera cam, int layer)
		{
			if (shore == null) return;
			eye = Vector2.ClampMagnitude(eye, radius);   // from outside, or far above: its nearest point, so the grid always covers all of it
			cam.depthTextureMode |= DepthTextureMode.Depth; m.SetVector("_Middle", new Vector4(eye.x, 0, eye.y, 0));
			Graphics.DrawMesh(grid, world, m, layer, cam, 0, null, ShadowCastingMode.Off, false, null, LightProbeUsage.Off);
		}

		static void Kill(UnityEngine.Object o) { if (Application.isPlaying) UnityEngine.Object.Destroy(o); else UnityEngine.Object.DestroyImmediate(o); }   // the rig runs in the editor
		static RenderTexture Make(int size, bool far)
		{
			var r = new RenderTexture(size, size, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear) { wrapMode = TextureWrapMode.Clamp, filterMode = far ? FilterMode.Trilinear : FilterMode.Bilinear, useMipMap = far }; r.Create();   // smaller ones: a wake seen from far off
			RenderTexture was = RenderTexture.active; RenderTexture.active = r; GL.Clear(false, true, Color.clear); RenderTexture.active = was; return r;
		}
		void Release() { foreach (RenderTexture r in new[] { stir, next, flow, flowNext }) if (r != null) { r.Release(); Kill(r); } stir = next = flow = flowNext = null; }
		public void Dispose() { Release(); if (shore != null) Kill(shore); Kill(m); Kill(quads); cb.Release(); }

		// rings round the camera, each a little wider than the last: fine near by, coarse far off
		static Mesh Grid(float reach)
		{
			const int around = 256; var r = new List<float> { 0f, 0.3f }; while (r[r.Count - 1] < reach) r.Add(r[r.Count - 1] * 1.026f + 0.02f);
			var p = new Vector3[r.Count * around]; var t = new int[(r.Count - 1) * around * 6]; int k = 0;
			for (int i = 0; i < r.Count; i++) for (int j = 0; j < around; j++)
			{
				float a = j * 2 * Mathf.PI / around; p[i * around + j] = new Vector3(r[i] * Mathf.Cos(a), 0, r[i] * Mathf.Sin(a)); if (i == 0) continue;
				int q = (j + 1) % around, o = i * around, n = o - around; t[k++] = n + j; t[k++] = o + j; t[k++] = o + q; t[k++] = n + j; t[k++] = o + q; t[k++] = n + q;
			}
			var g = new Mesh { indexFormat = IndexFormat.UInt32, vertices = p }; g.SetTriangles(t, 0, false); g.bounds = new Bounds(Vector3.zero, Vector3.one * 4 * reach); g.UploadMeshData(true); return g;
		}

		// what the shader draws all its detail from, tiling. r: smooth, g: thin ridges, b: distance to the nearest of scattered points, a: single values
		static Texture2D Noise()
		{
			const int n = 256; var rng = new System.Random(5); var one = new float[4096]; for (int i = 0; i < one.Length; i++) one[i] = (float)rng.NextDouble();
			float Value(float x, float y, int cells, int seed)
			{
				int i = (int)x, j = (int)y; float u = x - i, w = y - j; u = u * u * (3 - 2 * u); w = w * w * (3 - 2 * w);
				float At(int a, int b) => one[((a % cells) * 57 + (b % cells) * 131 + seed * 977) & 4095];
				return Mathf.Lerp(Mathf.Lerp(At(i, j), At(i + 1, j), u), Mathf.Lerp(At(i, j + 1), At(i + 1, j + 1), u), w);
			}
			const int spots = 9; var sx = new float[spots * spots]; var sy = new float[spots * spots]; for (int i = 0; i < sx.Length; i++) { sx[i] = (float)rng.NextDouble(); sy[i] = (float)rng.NextDouble(); }
			var c = new Color[n * n]; even = new float[n * n];
			for (int y = 0; y < n; y++) for (int x = 0; x < n; x++)
			{
				float smooth = 0, ridge = 0, amount = 0.5f; int cells = 8;
				for (int o = 0; o < 4; o++) { float f = cells / (float)n; smooth += amount * Value(x * f, y * f, cells, o); ridge += amount * (1 - Mathf.Abs(2 * Value(x * f, y * f, cells, o + 7) - 1)); amount *= 0.5f; cells *= 2; }
				float gx = x * spots / (float)n, gy = y * spots / (float)n, best = 9; int ix = (int)gx, iy = (int)gy;
				for (int j = -1; j <= 1; j++) for (int i = -1; i <= 1; i++) { int q = (iy + j + spots) % spots * spots + (ix + i + spots) % spots; float dx = ix + i + sx[q] - gx, dy = iy + j + sy[q] - gy; best = Mathf.Min(best, dx * dx + dy * dy); }
				c[y * n + x] = new Color(smooth / 0.9375f, Mathf.Pow(ridge / 0.9375f, 3), Mathf.Clamp01(Mathf.Sqrt(best)), (float)rng.NextDouble()); even[y * n + x] = c[y * n + x].r;
			}
			var t = new Texture2D(n, n, TextureFormat.RGBA32, true, true) { wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Trilinear }; t.SetPixels(c); t.Apply(true, true); return t;
		}
	}
}
