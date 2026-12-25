using System;
using System.Collections.Generic;
using KerbinFauna.Logic;
using UnityEngine;

namespace KerbinFauna
{
	// Levels of detail made at load from a model's own meshes (Logic/Simplify.cs). Unity only (work/kk/unity's KFGlbCheck runs it too).
	public static class Lods
	{
		// what each level is drawn down to: the animal's size as a share of the picture's height (level 0: the model itself)
		static readonly float[] until = { 0.25f, 0.08f, 0.025f };
		public static int Pick(float share, int levels) { int k = 0; while (k < levels && k < until.Length && share < until[k]) k++; return k; }

		static IEnumerable<Component> Holders(GameObject go)
		{
			foreach (MeshFilter f in go.GetComponentsInChildren<MeshFilter>(true)) yield return f;
			foreach (SkinnedMeshRenderer r in go.GetComponentsInChildren<SkinnedMeshRenderer>(true)) yield return r;
		}

		static Mesh Of(Component c) => c is MeshFilter f ? f.sharedMesh : ((SkinnedMeshRenderer)c).sharedMesh;

		/// <summary>Per level (0: the model's own) the mesh of every part; null if a mesh can't be read.</summary>
		/// <param name="asked">just that many triangles; else a level keeps more where its loss would show at the size it is drawn at</param>
		public static Mesh[][] Build(GameObject prefab, double[] shares, bool asked = false)
		{
			var parts = new List<Component>(Holders(prefab));
			var r = new Mesh[shares.Length + 1][];
			for (int l = 0; l < r.Length; l++) r[l] = new Mesh[parts.Count];
			for (int i = 0; i < parts.Count; i++) { r[0][i] = Of(parts[i]); if (r[0][i] != null && !r[0][i].isReadable) return null; }
			Vector3[][][] poses = Poses(prefab, parts.Count); float whole = Size(prefab, parts);
			for (int i = 0; i < parts.Count; i++)
			{
				Mesh m = r[0][i];
				if (m == null) continue;
				var subs = new int[m.subMeshCount][];
				for (int s = 0; s < subs.Length; s++) subs[s] = m.GetTriangles(s);
				// off by 0.7 of a pixel at most, on a picture 1440 high; a small part of a big model may stray further, for its size
				float share = whole > 0f ? Mathf.Clamp(Size(prefab, parts, i) / whole, 0.01f, 1f) : 1f;
				double[] off = asked ? null : Array.ConvertAll(shares, x => 0.7 / 1440 / until[Mathf.Min(Array.IndexOf(shares, x), until.Length - 1)] / share);
				Simplify.Level[] levels = Simplify.Levels(Flat(m.vertices), m.normals.Length > 0 ? Flat(m.normals) : null, m.uv.Length > 0 ? Flat(m.uv) : null, subs, shares, Array.ConvertAll(poses[i], Flat), true, off);
				for (int l = 0; l < levels.Length; l++) r[l + 1][i] = Made(m, levels[l]);
			}
			return r;
		}

		// what each skinned part looks like at two moments of its clips, a walk first: so the reducer sees how it bends
		static Vector3[][][] Poses(GameObject prefab, int parts)
		{
			var r = new Vector3[parts][][]; for (int i = 0; i < parts; i++) r[i] = new Vector3[0][];
			Animation from = prefab.GetComponentInChildren<Animation>(true);
			if (from == null || from.GetClipCount() == 0 || prefab.GetComponentInChildren<SkinnedMeshRenderer>(true) == null) return r;
			GameObject go = UnityEngine.Object.Instantiate(prefab); go.SetActive(true); var scratch = new Mesh();
			try
			{
				Animation a = go.GetComponentInChildren<Animation>(true); var clips = new List<string>(); foreach (AnimationState s in a) clips.Add(s.name);
				string Like(params string[] words) { foreach (string w in words) { string c = clips.Find(x => x.IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0); if (c != null) return c; } return clips[0]; }
				string[] of = { Like("walk", "swim", "fly", "run"), Like("run", "fly", "eat", "idle") }; var parted = new List<Component>(Holders(go));
				for (int k = 0; k < of.Length; k++)
				{
					foreach (AnimationState s in a) { s.enabled = false; s.weight = 0f; }
					AnimationState st = a[of[k]]; st.enabled = true; st.weight = 1f; st.normalizedTime = 0.25f + 0.5f * k; a.Sample();
					for (int i = 0; i < parts; i++) if (parted[i] is SkinnedMeshRenderer s && s.sharedMesh != null) { s.BakeMesh(scratch); Array.Resize(ref r[i], k + 1); r[i][k] = scratch.vertices; }
				}
			}
			finally { UnityEngine.Object.DestroyImmediate(go); UnityEngine.Object.DestroyImmediate(scratch); }
			return r;
		}

		// how big the model, or one part of it, is where it stands
		static float Size(GameObject prefab, List<Component> parts, int only = -1)
		{
			var b = new Bounds(); bool any = false;
			for (int i = 0; i < parts.Count; i++)
			{
				Mesh m = Of(parts[i]); if (m == null || only >= 0 && i != only) continue;
				Matrix4x4 to = parts[i].transform.localToWorldMatrix; if (parts[i] is SkinnedMeshRenderer s && s.bones.Length > 0 && s.bones[0] != null && m.bindposes.Length > 0) to = s.bones[0].localToWorldMatrix * m.bindposes[0];
				for (int k = 0; k < 8; k++) { Vector3 p = to.MultiplyPoint3x4(m.bounds.center + Vector3.Scale(m.bounds.extents, new Vector3((k & 1) * 2 - 1, (k & 2) - 1, (k >> 2) * 2 - 1))); if (any) b.Encapsulate(p); else { b = new Bounds(p, Vector3.zero); any = true; } }
			}
			return Mathf.Max(b.size.x, b.size.y, b.size.z);
		}

		internal static float[] Flat(Vector3[] v) { var r = new float[3 * v.Length]; for (int k = 0; k < v.Length; k++) { r[3 * k] = v[k].x; r[3 * k + 1] = v[k].y; r[3 * k + 2] = v[k].z; } return r; }
		internal static float[] Flat(Vector2[] v) { var r = new float[2 * v.Length]; for (int k = 0; k < v.Length; k++) { r[2 * k] = v[k].x; r[2 * k + 1] = v[k].y; } return r; }

		/// <summary>Gives a copy of the prefab the meshes of one level.</summary>
		public static void Apply(GameObject copy, Mesh[] level)
		{
			int i = 0;
			foreach (Component c in Holders(copy)) { if (c is MeshFilter f) f.sharedMesh = level[i++]; else ((SkinnedMeshRenderer)c).sharedMesh = level[i++]; }
		}

		public static int Triangles(Mesh[] level)
		{
			long n = 0;
			foreach (Mesh m in level) if (m != null) for (int s = 0; s < m.subMeshCount; s++) n += m.GetIndexCount(s) / 3;
			return (int)n;
		}

		static Mesh Made(Mesh m, Simplify.Level l)
		{
			Vector3[] V3(float[] f) { var v = new Vector3[f.Length / 3]; for (int k = 0; k < v.Length; k++) v[k] = new Vector3(f[3 * k], f[3 * k + 1], f[3 * k + 2]); return v; }
			var r = new Mesh { name = m.name, indexFormat = m.indexFormat };
			r.vertices = V3(l.Pos); if (l.Normal != null) r.normals = V3(l.Normal);
			if (l.Uv != null) { var uv = new Vector2[l.From.Length]; for (int k = 0; k < uv.Length; k++) uv[k] = new Vector2(l.Uv[2 * k], l.Uv[2 * k + 1]); r.uv = uv; }
			BoneWeight[] w = m.boneWeights; if (w.Length > 0) r.boneWeights = Array.ConvertAll(l.From, k => w[k]);
			r.bindposes = m.bindposes; r.subMeshCount = l.Subs.Length;
			for (int s = 0; s < l.Subs.Length; s++) r.SetTriangles(l.Subs[s], s);
			r.RecalculateBounds();
			return r;
		}
	}
}
