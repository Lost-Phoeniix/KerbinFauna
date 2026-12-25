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
		const int Map = 1024; public const float Window = 220f;   // the stirred part round the focus: points, m
		const float Reach = 900f;   // m the grid goes from its middle: across a bloom of 450 m, wider for a wider one
		static Texture2D noise; static float[] even; static Mesh grid;
		readonly Material m; readonly float radius; RenderTexture stir, next; Texture2D shore;
		readonly Mesh quads = new Mesh { indexFormat = IndexFormat.UInt32 }; readonly CommandBuffer cb = new CommandBuffer { name = "KerbinFauna glow" };
		readonly List<Vector3> v = new List<Vector3>(); readonly List<Vector4> at = new List<Vector4>(); readonly List<Vector2> power = new List<Vector2>(); readonly List<int> tri = new List<int>();
		Vector2 middle; bool begun; float clock;
		public float Tall = 1.2f, Period = 6f;   // m, a big wave's height; s between waves

		public GlowSea(Shader sh, float radius, float curve)
		{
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

		/// <summary>Something wide m went through the water from one point to the other (z: north) since the last step.</summary>
		public void Stir(Vector2 from, Vector2 to, float wide, float how)
		{
			if (how <= 0 || v.Count > 60000) return;
			Vector2 way = to - from; float len = way.magnitude; Vector2 a = len > 1e-4f ? way / len : Vector2.right, b = new Vector2(-a.y, a.x); int k = v.Count;
			void Corner(float s, float t) { Vector2 q = from + a * (s * wide + (s > 0 ? len : 0)) + b * (t * wide); v.Add(new Vector3(q.x, 0, q.y)); at.Add(new Vector4((s * wide + (s > 0 ? len : 0)) / wide, t, len / wide, 0)); power.Add(new Vector2(how, 0)); }
			Corner(-1, -1); Corner(-1, 1); Corner(1, 1); Corner(1, -1);
			tri.Add(k); tri.Add(k + 1); tri.Add(k + 2); tri.Add(k); tri.Add(k + 2); tri.Add(k + 3);
		}

		/// <summary>The bow wave of a hull wide m, on its way (a unit vector) at speed: two arms behind it at 19.5 degrees, as every ship's in deep water, ever fainter.</summary>
		public void Wake(Vector2 at, Vector2 way, float speed, float wide)
		{
			Vector2 side = new Vector2(-way.y, way.x); float how = 0.1f * Mathf.Min(speed - 1.5f, 9f), longest = Mathf.Min(4 * speed, 45f);
			for (int s = -1; s <= 1; s += 2)
				for (int k = 0; k < 6; k++)
				{
					Vector2 On(float d) => at - way * d + side * (s * (0.45f * wide + 0.354f * d));   // tan 19.5
					Stir(On(longest * k / 6), On(longest * (k + 1) / 6), 0.4f + 0.055f * wide + 0.012f * longest * k, how * Mathf.Exp(-0.45f * k));
				}
		}

		/// <summary>focus: where stirred water is shown, null for none; dark: 0 by day to 1 at night; rust: the colour it gives the sea by day, lit, w how strongly.</summary>
		public void Step(float dt, Vector2? focus, float dark, Vector4 rust)
		{
			clock += dt; m.SetFloat("_Clock", clock); m.SetFloat("_Dark", dark); m.SetVector("_Rust", rust); m.SetFloat("_Tall", Tall); m.SetFloat("_Period", Period);
			if (dark <= 0f || focus == null) { begun = false; v.Clear(); at.Clear(); power.Clear(); tri.Clear(); m.SetVector("_StirAt", new Vector4(1e6f, 1e6f, Window, 0)); return; }   // by day nothing of it is seen
			if (stir == null || !stir.IsCreated())
			{
				Release(); stir = Make(); next = Make(); begun = false;
			}
			float px = Window / Map; Vector2 to = new Vector2(Mathf.Round(focus.Value.x / px) * px, Mathf.Round(focus.Value.y / px) * px);
			Vector2 moved = begun ? (to - middle) / Window : Vector2.one * 9; middle = to; begun = true;
			m.SetVector("_StirAt", new Vector4(to.x, to.y, Window, 0)); m.SetVector("_Moved", moved); m.SetFloat("_Dt", dt); m.SetTexture("_Stir", stir);
			RenderTexture was = RenderTexture.active; Graphics.Blit(stir, next, m, 1);
			if (v.Count > 0)
			{
				quads.Clear(); quads.SetVertices(v); quads.SetUVs(0, at); quads.SetUVs(1, power); quads.SetTriangles(tri, 0, false);
				m.SetTexture("_Tired", stir); cb.Clear(); cb.SetRenderTarget(next); cb.DrawMesh(quads, Matrix4x4.identity, m, 0, 2); Graphics.ExecuteCommandBuffer(cb);
				v.Clear(); at.Clear(); power.Clear(); tri.Clear();
			}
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
		static RenderTexture Make()
		{
			var r = new RenderTexture(Map, Map, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear, useMipMap = true }; r.Create();   // smaller ones: a wake seen from far off
			RenderTexture was = RenderTexture.active; RenderTexture.active = r; GL.Clear(false, true, Color.clear); RenderTexture.active = was; return r;
		}
		void Release() { if (stir != null) { stir.Release(); Kill(stir); } if (next != null) { next.Release(); Kill(next); } stir = next = null; }
		public void Dispose() { Release(); if (shore != null) Kill(shore); Kill(m); Kill(quads); cb.Release(); }

		// rings round the camera, each a little wider than the last: fine near by, coarse far off
		static Mesh Grid(float reach)
		{
			const int around = 256; var r = new List<float> { 0.3f }; while (r[r.Count - 1] < reach) r.Add(r[r.Count - 1] * 1.026f + 0.02f);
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
