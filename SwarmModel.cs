using System;
using System.Collections.Generic;
using System.Linq;
using KerbinFauna.Logic;
using UnityEngine;

namespace KerbinFauna
{
	// A creature's own model as the GPU swarms draw it, made at load from any readable prefab (the shipped flitter and lumenfin have theirs
	// in the bundle, made by fauna-tools/bird_to_json.py and fish_to_json.py; same frames and layout).
	// Bird (BirdFlock.shader): one mesh, its levels of detail as submeshes over the same vertices, and its clips as a vertex animation
	// texture. Fish (FishSchool.shader): a mesh per level in its straightest swimming pose; the shader beats the tail.
	// Both: one texture, so several materials are put side by side on one sheet. Unity only.
	public sealed class SwarmModel : IDisposable
	{
		public Mesh[] Levels;
		public Texture2D Vat;
		public Texture Colour;
		public float Cutoff;   // where Colour is less solid than this it is see-through; 0: nowhere
		public Color Mean = Color.grey;   // for the few triangles a far one is drawn with
		public float[] Pixels;            // level k for animals at least this big on screen (birds: wingspan, fish: length)
		public int[] Triangles;
		public Vector4 Seconds;           // of the idle, eat and walk clips
		public float Walk;                // m/s the walk clip covers
		public float Span;                // m, wings widest in flight
		public int Beats = 1;             // wingbeats in the fly clip
		public bool Lands;                // it has a pose to stand in
		readonly List<UnityEngine.Object> made = new List<UnityEngine.Object>();

		static readonly double[] shares = { 0.35, 0.12 };   // of the triangles, for the second and third level

		// the triangles of one material of one part, with vertices of their own (src: the part's)
		sealed class Piece { public int Part, First; public int[] Src, Tris; public Material Mat; }

		static List<KeyValuePair<Renderer, Mesh>> Parts(GameObject go)
		{
			var r = new List<KeyValuePair<Renderer, Mesh>>();
			foreach (MeshFilter f in go.GetComponentsInChildren<MeshFilter>(true)) { MeshRenderer m = f.GetComponent<MeshRenderer>(); if (m != null && f.sharedMesh != null) r.Add(new KeyValuePair<Renderer, Mesh>(m, f.sharedMesh)); }
			foreach (SkinnedMeshRenderer s in go.GetComponentsInChildren<SkinnedMeshRenderer>(true)) if (s.sharedMesh != null) r.Add(new KeyValuePair<Renderer, Mesh>(s, s.sharedMesh));
			return r;
		}

		static List<Piece> Cut(List<KeyValuePair<Renderer, Mesh>> parts, out int vertices)
		{
			var r = new List<Piece>(); vertices = 0;
			for (int i = 0; i < parts.Count; i++)
			{
				Mesh m = parts[i].Value; Material[] mats = parts[i].Key.sharedMaterials;
				if (!m.isReadable) throw new InvalidOperationException("the mesh " + m.name + " can't be read");
				for (int s = 0; s < m.subMeshCount; s++)
				{
					int[] t = m.GetTriangles(s); if (t.Length == 0) continue;
					var to = new Dictionary<int, int>(); var src = new List<int>();
					for (int k = 0; k < t.Length; k++) { if (!to.TryGetValue(t[k], out int v)) { to[t[k]] = v = src.Count; src.Add(t[k]); } t[k] = vertices + v; }
					r.Add(new Piece { Part = i, First = vertices, Src = src.ToArray(), Tris = t, Mat = mats.Length > 0 ? mats[Mathf.Min(s, mats.Length - 1)] : null });
					vertices += src.Count;
				}
			}
			return r;
		}

		// the pose the animal is in, in the swarms' frame: x forward, y left, z up, in lengths
		static void Pose(GameObject go, List<KeyValuePair<Renderer, Mesh>> parts, List<Piece> pieces, Matrix4x4 fix, float length, Mesh scratch, Vector3[] pos, Vector3[] nrm)
		{
			Matrix4x4 toRoot = fix * go.transform.worldToLocalMatrix; int at = -1; Vector3[] v = null, n = null; Matrix4x4 m = toRoot, mn = toRoot;
			foreach (Piece p in pieces)
			{
				if (p.Part != at)
				{
					at = p.Part; Transform t = parts[at].Key.transform; Mesh mesh = parts[at].Value;
					// BakeMesh keeps the renderer's scale: placed with position and rotation only
					if (parts[at].Key is SkinnedMeshRenderer s) { s.BakeMesh(scratch); mesh = scratch; m = toRoot * Matrix4x4.TRS(t.position, t.rotation, Vector3.one); } else m = toRoot * t.localToWorldMatrix;
					v = mesh.vertices; n = mesh.normals; mn = m.inverse.transpose;
				}
				for (int k = 0; k < p.Src.Length; k++)
				{
					Vector3 q = m.MultiplyPoint3x4(v[p.Src[k]]) / length, w = n.Length > 0 ? mn.MultiplyVector(n[p.Src[k]]).normalized : Vector3.up;
					pos[p.First + k] = new Vector3(q.z, -q.x, q.y); nrm[p.First + k] = new Vector3(w.z, -w.x, w.y);
				}
			}
		}

		static void Sample(Animation a, string clip, float at)
		{
			foreach (AnimationState o in a) { o.enabled = false; o.weight = 0f; }
			AnimationState st = a[clip]; st.enabled = true; st.weight = 1f; st.normalizedTime = Mathf.Min(at, 0.9999f); a.Sample();
		}

		static Vector3 Middle(Vector3[] p) { Vector3 s = Vector3.zero; foreach (Vector3 v in p) s += v; return s / Mathf.Max(p.Length, 1); }
		static float Wide(Vector3[] p, int axis) { float lo = float.MaxValue, hi = float.MinValue; foreach (Vector3 v in p) { lo = Mathf.Min(lo, v[axis]); hi = Mathf.Max(hi, v[axis]); } return hi - lo; }

		/// <param name="fix">model to animal (metres, +Z ahead, feet at 0)</param>
		/// <param name="length">nose to tail, m</param>
		public static SwarmModel Bird(GameObject prefab, Matrix4x4 fix, float length, string fly, string glide, string idle, string eat, string walk)
		{
			GameObject go = UnityEngine.Object.Instantiate(prefab); var r = new SwarmModel(); var scratch = new Mesh();
			try
			{
				Animation a = go.GetComponentInChildren<Animation>();
				string Has(params string[] c) => a == null ? null : c.FirstOrDefault(x => x != null && a[x] != null);
				var parts = Parts(go); List<Piece> pieces = Cut(parts, out int nv);
				if (nv > Mathf.Min(16384, SystemInfo.maxTextureSize)) throw new InvalidOperationException("the model is too detailed for that (" + nv.ToString("#,0") + " points; 16,384 is the most)");
				if ((fly = Has(fly)) == null) throw new InvalidOperationException("a swarm of birds needs a flying clip");
				r.Lands = Has(idle, walk) != null;
				// fly 16, glide 1, idle 16, eat 12, walk 12 (BirdFlock.Frames)
				string[] clips = { fly, Has(glide), Has(idle, walk, fly), Has(eat, idle, walk, fly), Has(walk, idle, fly) }; int[] counts = { 16, 1, 16, 12, 12 };
				bool still = Has(idle) == null;   // no standing clip: one moment of the walk
				var pos = new Vector3[BirdFlock.Frames][]; var nrm = new Vector3[BirdFlock.Frames][];
				void Take(int row, string clip, float at) { Sample(a, clip, at); Pose(go, parts, pieces, fix, length, scratch, pos[row] = new Vector3[nv], nrm[row] = new Vector3[nv]); }
				for (int c = 0, row = 0; c < 5; row += counts[c], c++)
				{
					if (clips[c] == null) continue;
					int n = counts[c]; bool held = n == 1 || still && c == 2 || still && c == 3 && Has(eat) == null;
					Take(row, clips[c], 0.9999f); Vector3 drift = Middle(pos[row]);
					for (int k = 0; k < n; k++) Take(row + k, clips[c], held ? 0f : (float)k / n);
					// a clip that travels is played on the spot
					drift -= Middle(pos[row]); if (held || drift.magnitude < 0.3f) drift = Vector3.zero;
					for (int k = 0; k < n; k++) for (int v = 0; v < nv; v++) pos[row + k][v] -= drift * ((float)k / n);
				}
				if (clips[1] == null)
				{
					// no glide: the moment of the beat with the wings widest
					int best = Enumerable.Range(0, 16).OrderByDescending(k => Wide(pos[k], 1)).First();
					pos[16] = (Vector3[])pos[best].Clone(); nrm[16] = nrm[best];
				}
				// in the air its middle is where it was standing (no jump at touchdown); on the ground its feet stay at 0, its middle over the spot
				Vector3 Mean(int from, int n) { Vector3 s = Vector3.zero; for (int k = 0; k < n; k++) s += Middle(pos[from + k]) / n; return s; }
				Vector3 stand = r.Lands ? Mean(17, 16) : new Vector3(0f, 0f, 0.1f);
				for (int c = 0, row = 0; c < 5; row += counts[c], c++)
				{
					Vector3 off = Mean(row, counts[c]); off = c < 2 || !r.Lands ? new Vector3(0f, 0f, stand.z) - off : new Vector3(-off.x, -off.y, 0f);
					for (int k = 0; k < counts[c]; k++) for (int v = 0; v < nv; v++) pos[row + k][v] += off;
				}
				Vector2[] uv = r.Paint(parts, pieces, nv);
				int[][] levels = r.Make(pos[17], nrm[17], ref uv, new[] { pos[0], pos[8], pos[16] }, pieces, 0.9f, 6f, out int[] src);   // seen by its wingspan, 1.8 lengths
				for (int f = 0; f < BirdFlock.Frames; f++) { pos[f] = Of(pos[f], src); nrm[f] = Of(nrm[f], src); }
				nv = src.Length;
				var px = new Color[nv * 2 * BirdFlock.Frames];
				for (int f = 0; f < BirdFlock.Frames; f++)
					for (int v = 0; v < nv; v++) { Vector3 p = pos[f][v], q = nrm[f][v]; px[f * nv + v] = new Color(p.x, p.y, p.z, 1f); px[(f + BirdFlock.Frames) * nv + v] = new Color(q.x, q.y, q.z, 1f); }
				r.Vat = r.Keep(new Texture2D(nv, 2 * BirdFlock.Frames, TextureFormat.RGBAFloat, false, true) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp });
				r.Vat.SetPixels(px); r.Vat.Apply(false, true);
				var mesh = r.Keep(new Mesh { indexFormat = UnityEngine.Rendering.IndexFormat.UInt32, vertices = pos[17], normals = nrm[17], uv = uv, uv2 = Enumerable.Range(0, nv).Select(k => new Vector2(k, 0f)).ToArray(), subMeshCount = levels.Length });
				for (int l = 0; l < levels.Length; l++) mesh.SetTriangles(levels[l], l);
				r.Levels = new[] { mesh };
				float Secs(string c) => Mathf.Max(a[c].length, 0.1f);
				r.Seconds = new Vector4(Secs(clips[2]), Secs(clips[3]), Secs(clips[4]), 0f);
				r.Walk = 0.3f * length;
				r.Span = Enumerable.Range(0, 16).Max(k => Wide(pos[k], 1)) * length;
				// the point furthest out, up through its middle height once a beat
				int tip = Enumerable.Range(0, nv).OrderByDescending(v => pos[16][v].y).First(); float mid = Enumerable.Range(0, 16).Average(k => pos[k][tip].z);
				r.Beats = Mathf.Max(1, Enumerable.Range(0, 16).Count(k => pos[k][tip].z < mid && pos[(k + 1) % 16][tip].z >= mid));
				if (Has(walk) != null)
				{
					var frame = new GameObject("KerbinFauna probe frame"); go.transform.SetParent(frame.transform, false); go.transform.localRotation = fix.rotation;
					float w = GaitProbe.Measure(frame, a, walk).Speed * fix.lossyScale.x; if (w > 0.01f) r.Walk = w;
					go.transform.SetParent(null, false); UnityEngine.Object.DestroyImmediate(frame);
				}
				return r;
			}
			catch { r.Dispose(); throw; }
			finally { UnityEngine.Object.DestroyImmediate(go); UnityEngine.Object.DestroyImmediate(scratch); }
		}

		public static SwarmModel Fish(GameObject prefab, Matrix4x4 fix, string swim)
		{
			GameObject go = UnityEngine.Object.Instantiate(prefab); var r = new SwarmModel(); var scratch = new Mesh();
			try
			{
				Animation a = go.GetComponentInChildren<Animation>();
				var parts = Parts(go); List<Piece> pieces = Cut(parts, out int nv);
				Vector3[] pos = null, nrm = null; float least = float.MaxValue;
				for (int k = 0; k < 16; k++)
				{
					bool moves = a != null && swim != null && a[swim] != null; if (moves) Sample(a, swim, k / 16f);
					var p = new Vector3[nv]; var q = new Vector3[nv]; Pose(go, parts, pieces, fix, 1f, scratch, p, q);
					if (Wide(p, 1) < least) { least = Wide(p, 1); pos = p; nrm = q; }
					if (!moves) break;
				}
				Vector3 lo = pos[0], hi = lo; foreach (Vector3 v in pos) { lo = Vector3.Min(lo, v); hi = Vector3.Max(hi, v); }
				float length = Mathf.Max(hi.x - lo.x, 1e-5f);
				for (int v = 0; v < nv; v++) { pos[v] = (pos[v] - (lo + hi) * 0.5f) / length; nrm[v] = -nrm[v]; }   // FishSchool.shader turns them by the frame's mirroring
				Vector2[] uv = r.Paint(parts, pieces, nv);
				int[][] levels = r.Make(pos, nrm, ref uv, new Vector3[0][], pieces, 0.5f, 4f, out int[] src); pos = Of(pos, src); nrm = Of(nrm, src);
				r.Levels = levels.Select(t =>
				{
					int[] used = t.Distinct().ToArray(); var to = new Dictionary<int, int>(); for (int k = 0; k < used.Length; k++) to[used[k]] = k;
					return r.Keep(new Mesh { indexFormat = UnityEngine.Rendering.IndexFormat.UInt32, vertices = Of(pos, used), normals = Of(nrm, used), uv = Of(uv, used), triangles = t.Select(k => to[k]).ToArray() });
				}).ToArray();
				return r;
			}
			catch { r.Dispose(); throw; }
			finally { UnityEngine.Object.DestroyImmediate(go); UnityEngine.Object.DestroyImmediate(scratch); }
		}

		// the levels' triangles, and from which size each is drawn: while the next one would be more than half a pixel off
		// (half: that, in pixels of what the swarm measures an animal by); last: from here on the far animal's few triangles do
		// A level may need a point again with another place on the texture: such copies come after the others (uv; src: the point each is)
		int[][] Make(Vector3[] pos, Vector3[] nrm, ref Vector2[] uv, Vector3[][] poses, List<Piece> pieces, float half, float last, out int[] src)
		{
			float[] flat = Lods.Flat(pos); Vector2[] own = uv; var all = new List<Vector2>(uv); var from = new List<int>(Enumerable.Range(0, pos.Length));
			int[][] subs = pieces.Select(p => p.Tris).ToArray();
			var r = new List<int[]> { subs.SelectMany(s => s).ToArray() }; var px = new List<float>();
			foreach (Simplify.Level l in Simplify.Levels(flat, Lods.Flat(nrm), Lods.Flat(uv), subs, shares, Array.ConvertAll(poses, Lods.Flat), false))
			{
				var id = new int[l.From.Length];
				for (int k = 0; k < id.Length; k++) { var p = new Vector2(l.Uv[2 * k], l.Uv[2 * k + 1]); id[k] = l.From[k]; if (p != own[id[k]] && all.Count < Mathf.Min(16384, SystemInfo.maxTextureSize)) { all.Add(p); from.Add(id[k]); id[k] = all.Count - 1; } }
				int[] t = l.Subs.SelectMany(s => s).Select(k => id[k]).ToArray();
				if (t.Length < 3 * 12 || t.Length > 0.8f * r[r.Count - 1].Length) continue;   // nothing left of it, or nothing gained
				float size = Mathf.Max(half / Mathf.Max(Off(flat, t, from), 1e-4f), last + 5f);   // a lost fin or toe (a fifth of its length) is 2 pixels by then
				r.Add(t); px.Add(size);
			}
			px.Add(last);
			for (int k = px.Count - 2; k >= 0; k--) px[k] = Mathf.Max(px[k], px[k + 1] + 0.1f);
			Pixels = px.ToArray(); Triangles = r.Select(t => t.Length / 3).ToArray();
			uv = all.ToArray(); src = from.ToArray();
			return r.ToArray();
		}
		static T[] Of<T>(T[] all, int[] src) => Array.ConvertAll(src, k => all[k]);

		// how far the model's points lie off a level's surface, in lengths (all but the worst 2 %: a lost whisker doesn't count)
		static float Off(float[] pos, int[] tris, List<int> from)
		{
			tris = Array.ConvertAll(tris, k => from[k]);
			var d = new List<double>(); int step = Mathf.Max(1, pos.Length / 3 / 1200);
			for (int v = 0; v < pos.Length / 3; v += step)
			{
				double best = double.MaxValue;
				for (int t = 0; t < tris.Length; t += 3) best = Math.Min(best, Simplify.Off(pos, v, tris[t], tris[t + 1], tris[t + 2]));
				d.Add(best);
			}
			d.Sort();
			return (float)Math.Sqrt(d[(int)(0.98f * (d.Count - 1))]);
		}

		// one texture for the whole animal: its own if it has just one, else every material's part of its texture on one sheet
		Vector2[] Paint(List<KeyValuePair<Renderer, Mesh>> parts, List<Piece> pieces, int nv)
		{
			var uv = new Vector2[nv]; int at = -1; Vector2[] all = null;
			foreach (Piece p in pieces)
			{
				if (p.Part != at) { at = p.Part; all = parts[at].Value.uv; }
				for (int k = 0; k < p.Src.Length; k++) uv[p.First + k] = all.Length > 0 ? all[p.Src[k]] : Vector2.zero;
			}
			Texture Of(Material m) => m != null && m.HasProperty("_MainTex") ? m.mainTexture : null;
			Color Tint(Material m) => m != null && m.HasProperty("_Color") ? m.color : Color.white;
			float Cut(Material m) => m != null && m.IsKeywordEnabled("_ALPHATEST_ON") ? m.GetFloat("_Cutoff") : 0f;
			List<Material> mats = pieces.Select(p => p.Mat).Distinct().ToList(); Cutoff = mats.Max(m => Cut(m));
			if (mats.Count == 1 && Of(mats[0]) != null && Tint(mats[0]) == Color.white) Colour = Of(mats[0]);
			else
			{
				if (Cutoff > 0f) Cutoff = 0.5f;   // one for the whole sheet
				int side = Mathf.CeilToInt(Mathf.Sqrt(mats.Count)), tile = Mathf.Min(1024, 2048 / side); const float edge = 0.02f;   // a margin, or neighbours bleed in at a distance
				var sheet = Keep(new Texture2D(side * tile, side * tile, TextureFormat.RGBA32, true));
				for (int i = 0; i < mats.Count; i++)
				{
					// the piece of the texture this material uses (it may repeat it), drawn over the tile
					Vector2 lo = Vector2.one * float.MaxValue, hi = -lo;
					foreach (Piece p in pieces) if (p.Mat == mats[i]) for (int k = 0; k < p.Src.Length; k++) { lo = Vector2.Min(lo, uv[p.First + k]); hi = Vector2.Max(hi, uv[p.First + k]); }
					Vector2 size = Vector2.Max(hi - lo, Vector2.one * 1e-3f); lo -= edge * size; size *= 1f + 2f * edge;
					Copy(Of(mats[i]) ?? Texture2D.whiteTexture, tile, size, lo, sheet, i % side * tile, i / side * tile, Tint(mats[i]), Cut(mats[i]));
					foreach (Piece p in pieces) if (p.Mat == mats[i]) for (int k = 0; k < p.Src.Length; k++) { Vector2 q = uv[p.First + k] - lo; uv[p.First + k] = new Vector2((i % side + q.x / size.x) / side, (i / side + q.y / size.y) / side); }
				}
				sheet.Apply(true, false); Colour = sheet;
			}
			var small = new Texture2D(64, 64, TextureFormat.RGBA32, false); Copy(Colour, 64, Vector2.one, Vector2.zero, small, 0, 0, Color.white, Cutoff);
			Color sum = Color.clear; int step = Mathf.Max(1, nv / 500);
			for (int v = 0; v < nv; v += step) { Color c = small.GetPixel((int)(Mathf.Repeat(uv[v].x, 1f) * 64f), (int)(Mathf.Repeat(uv[v].y, 1f) * 64f)); sum += c.a * new Color(c.r, c.g, c.b); }   // what is see-through doesn't colour it
			Mean = sum / Mathf.Max(sum.a, 1e-3f); Mean.a = 1f;
			UnityEngine.Object.DestroyImmediate(small);
			return uv;
		}

		/// <summary>A texture at n x n, its colours readable.</summary>
		public static Color[] Small(Texture t, int n)
		{
			var s = new Texture2D(n, n, TextureFormat.RGBA32, false); Copy(t, n, Vector2.one, Vector2.zero, s, 0, 0, Color.white, 0f);
			Color[] c = s.GetPixels(); UnityEngine.Object.DestroyImmediate(s); return c;
		}

		// a piece of a texture (which may not be readable) into another one, tinted; see-through below half there if it was below `cut` here, else solid
		static void Copy(Texture from, int size, Vector2 scale, Vector2 offset, Texture2D to, int x, int y, Color tint, float cut)
		{
			RenderTexture rt = RenderTexture.GetTemporary(size, size, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB), was = RenderTexture.active;
			Graphics.Blit(from, rt, scale, offset);
			RenderTexture.active = rt; to.ReadPixels(new Rect(0, 0, size, size), x, y); RenderTexture.active = was; RenderTexture.ReleaseTemporary(rt);
			to.SetPixels(x, y, size, size, to.GetPixels(x, y, size, size).Select(c => { c *= tint; c.a = cut > 0f ? Mathf.Clamp01(c.a * 0.5f / cut) : 1f; return c; }).ToArray());
		}

		T Keep<T>(T o) where T : UnityEngine.Object { made.Add(o); return o; }
		public void Dispose() { foreach (UnityEngine.Object o in made) if (Application.isPlaying) UnityEngine.Object.Destroy(o); else UnityEngine.Object.DestroyImmediate(o); made.Clear(); }
	}
}
