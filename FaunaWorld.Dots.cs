using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace KerbinFauna
{
	// Animals under a pixel and a half on screen: a soft dot each, and its shadow (Shaders/Dot.shader). As strong as the animal is big, no stronger.
	public partial class FaunaWorld
	{
		// what a kind is at that size: an ellipsoid with the outline its model has from the side, above and the front, and its mean colour
		sealed class Speck { public Vector3 half, mid; public Color colour; }
		static readonly Dictionary<Visual, Speck> specks = new Dictionary<Visual, Speck>();
		static List<DrawPart> dot; static bool dotTried;
		static readonly List<Drawn> tiny = new List<Drawn>();
		internal static int DotsDrawn;

		static Speck SpeckOf(Visual v)
		{
			if (specks.TryGetValue(v, out Speck s)) return s;
			double side = 0, top = 0, front = 0, all = 0; Vector3 mid = Vector3.zero; Color sum = Color.clear; float weight = 0;
			foreach (DrawPart part in v.levels[v.levels.Count - 1].parts)
			{
				if (part.mesh == null || !part.mesh.isReadable) continue;
				Vector3[] p = part.mesh.vertices; Vector2[] uv = part.mesh.uv; Matrix4x4 m = v.fix * part.local;
				for (int i = 0; i < p.Length; i++) p[i] = m.MultiplyPoint3x4(p[i]);
				for (int sub = 0; sub < part.mesh.subMeshCount && sub < part.mats.Length; sub++)
				{
					int[] t = part.mesh.GetTriangles(sub); Texture2D small = Small(part.mats[sub]?.mainTexture); Color own = part.mats[sub] != null && part.mats[sub].HasProperty("_Color") ? part.mats[sub].color : Color.white;
					for (int k = 0; k + 2 < t.Length; k += 3)
					{
						Vector3 n = Vector3.Cross(p[t[k + 1]] - p[t[k]], p[t[k + 2]] - p[t[k]]) / 2; float area = n.magnitude;   // each outline is half the area facing that way or the other
						side += Math.Abs(n.x) / 2; top += Math.Abs(n.y) / 2; front += Math.Abs(n.z) / 2; all += area; mid += (p[t[k]] + p[t[k + 1]] + p[t[k + 2]]) / 3 * area;
						Vector2 at = uv.Length == p.Length ? (uv[t[k]] + uv[t[k + 1]] + uv[t[k + 2]]) / 3 : Vector2.zero;
						sum += (small != null ? small.GetPixelBilinear(at.x, at.y) : Color.white) * own * area; weight += area;
					}
					if (small != null) Destroy(small);
				}
			}
			// pi w h = front, pi h l = side, pi w l = top
			s = all <= 0 || side <= 0 || top <= 0 || front <= 0 ? null : new Speck
			{
				half = new Vector3((float)Math.Sqrt(top * front / side / Math.PI), (float)Math.Sqrt(side * front / top / Math.PI), (float)Math.Sqrt(side * top / front / Math.PI)),
				mid = mid / (float)all, colour = sum / weight
			};
			return specks[v] = s;
		}

		// a readable copy of a texture, 64 pixels wide: enough for a mean
		static Texture2D Small(Texture t)
		{
			if (t == null) return null;
			RenderTexture was = RenderTexture.active, r = RenderTexture.GetTemporary(64, 64, 0);
			Graphics.Blit(t, r); RenderTexture.active = r;
			var c = new Texture2D(64, 64); c.ReadPixels(new Rect(0, 0, 64, 64), 0, 0); c.Apply();
			RenderTexture.active = was; RenderTexture.ReleaseTemporary(r);
			return c;
		}

		static void Dot(LiveHerd h, int i, Visual vis, Vector3 p, Quaternion rot, float loom)
		{
			Speck s = SpeckOf(vis); if (s == null) return;
			float k = SizeOf(h, i) * h.grow * loom; Vector4 t = h.tint != null ? h.tint[i] : Vector4.one;
			tiny.Add(new Drawn { at = Matrix4x4.TRS(p + rot * (s.mid * k), rot, s.half * k), tint = new Vector4(s.colour.r * t.x, s.colour.g * t.y, s.colour.b * t.z, s.mid.y * k) });
		}

		static void DrawDots(CelestialBody b)
		{
			DotsDrawn = tiny.Count;
			if (tiny.Count == 0) return;
			if (!dotTried)
			{
				dotTried = true;
				Material m = Bundle("KerbinFauna/fauna.bundle")?.LoadAsset<Material>("Dot");   // null (an older bundle): they go out as before
				var v = new Vector3[8]; for (int i = 0; i < 8; i++) v[i] = new Vector3((i & 1) * 2 - 1, (i & 2) - 1, i / 4);
				if (m != null && SystemInfo.supportsInstancing) dot = new List<DrawPart> { Part(new Mesh { vertices = v, triangles = new[] { 0, 1, 3, 0, 3, 2, 4, 5, 7, 4, 7, 6 }, bounds = new Bounds(Vector3.zero, Vector3.one * 60) }, new[] { m }, Matrix4x4.identity) };   // wide: the shadow reaches past the body
			}
			if (dot != null && Planetarium.fetch != null && Planetarium.fetch.Sun != null)
			{
				Light sun = Sun.Instance != null ? Sun.Instance.sunLight : null; Vector3 at = tiny[0].at.GetColumn(3);
				Shader.SetGlobalVector("_DotTo", (Vector3)(Planetarium.fetch.Sun.position - (Vector3d)at).normalized);
				Shader.SetGlobalVector("_DotSun", sun != null && sun.isActiveAndEnabled ? (Vector4)(sun.color * sun.intensity) : Vector4.zero); Shader.SetGlobalVector("_DotSky", RenderSettings.ambientLight);
				DrawAll(dot, tiny, UnityEngine.Rendering.ShadowCastingMode.Off, drawLayer, false);
			}
			tiny.Clear();
		}
	}
}
