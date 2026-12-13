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
		public static Mesh[][] Build(GameObject prefab, double[] shares)
		{
			var parts = new List<Component>(Holders(prefab));
			var r = new Mesh[shares.Length + 1][];
			for (int l = 0; l < r.Length; l++) r[l] = new Mesh[parts.Count];
			for (int i = 0; i < parts.Count; i++)
			{
				Mesh m = r[0][i] = Of(parts[i]);
				if (m == null) continue;
				if (!m.isReadable) return null;
				Vector3[] v = m.vertices;
				var pos = new float[v.Length * 3];
				for (int k = 0; k < v.Length; k++) { pos[3 * k] = v[k].x; pos[3 * k + 1] = v[k].y; pos[3 * k + 2] = v[k].z; }
				var subs = new int[m.subMeshCount][];
				for (int s = 0; s < subs.Length; s++) subs[s] = m.GetTriangles(s);
				int[][][] levels = Simplify.Levels(pos, subs, shares);
				for (int l = 0; l < levels.Length; l++) r[l + 1][i] = Compact(m, v, levels[l]);
			}
			return r;
		}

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

		// the level's triangles with only the vertices they use
		static Mesh Compact(Mesh m, Vector3[] v, int[][] subs)
		{
			var to = new int[v.Length]; var used = new List<int>();
			foreach (int[] s in subs) for (int k = 0; k < s.Length; k++) { int a = s[k]; if (to[a] == 0) { used.Add(a); to[a] = used.Count; } s[k] = to[a] - 1; }
			T[] Take<T>(T[] all) => all.Length == 0 ? all : Array.ConvertAll(used.ToArray(), k => all[k]);
			var r = new Mesh { name = m.name, indexFormat = m.indexFormat };
			r.vertices = Take(v); r.normals = Take(m.normals); r.uv = Take(m.uv); r.boneWeights = Take(m.boneWeights); r.bindposes = m.bindposes;
			r.subMeshCount = subs.Length;
			for (int s = 0; s < subs.Length; s++) r.SetTriangles(subs[s], s);
			r.RecalculateBounds();
			return r;
		}
	}
}
