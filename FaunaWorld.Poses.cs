using System;
using System.Collections.Generic;
using System.Linq;
using KerbinFauna.Logic;
using UnityEngine;

namespace KerbinFauna
{
	// How far animals move: every clip of a level's model sampled into one texture (each vertex a column, each pose two rows: where it is and its
	// normal). The creature shader takes an animal's pose from it, in between two samples, and fades from one clip into the next. All animals of a
	// level are drawn together, whatever they do.
	public sealed partial class FaunaWorld
	{
		const int PoseBudget = 800000;   // vertices times poses a level: 13 MB on the graphics card

		// what an animal does in the far tier, and what it did before while it fades from that
		internal struct Doing { public string clip, was; public float wasAt, fade; internal Level level; public Matrix4x4 at; public Vector4 pose; public int frame; }   // the last ones: how it was drawn (FaunaWorld.Motion.cs)

		// our shader (one that knows poses) on everything, and vertices that can be read
		static bool Posable(Visual v) => SystemInfo.supportsInstancing && SystemInfo.SupportsTextureFormat(TextureFormat.RGBAHalf) && v.parts.Count > 0
			&& v.levels.TrueForAll(l => l.parts.TrueForAll(p => p.instanced && p.mesh.isReadable && p.mats.All(m => m == null || m.HasProperty("_PoseSize"))));

		static void BakePoses(SpeciesDef about, Visual v, Level lv, GameObject probe, Animation pa)
		{
			// gait: 12 poses a second of the clip; calm: 4; held: one
			var clips = new List<KeyValuePair<string, int>>(); int verts = lv.parts.Sum(p => p.mesh.vertexCount);
			void Add(string c, float rate, int least, bool held = false)
			{
				if (c != null && pa[c] != null && !clips.Exists(k => k.Key == c)) clips.Add(new KeyValuePair<string, int>(c, held ? 1 : Mathf.Clamp(Mathf.CeilToInt(pa[c].length * rate), least, 48)));
			}
			foreach (string c in new[] { v.walk, v.run, v.stalk, v.swim, v.fly, v.glide }) Add(c, 12, 8);
			Add(v.rest, 4, 4, v.restHold >= 0f); Add(v.die, 0, 1, true); Add(v.graze, 4, 4); Add(v.idle, 4, 4);
			if (clips.Count == 0) return;
			int Total() => clips.Sum(k => k.Value > 1 ? k.Value + 1 : 1);
			if ((long)verts * Total() > PoseBudget)
			{
				float share = (PoseBudget / (float)verts - clips.Count) / clips.Sum(k => k.Value);
				clips = clips.Select(k => new KeyValuePair<string, int>(k.Key, Mathf.Clamp((int)(k.Value * share), Math.Min(k.Value, k.Key == v.idle || k.Key == v.graze || k.Key == v.rest ? 2 : 4), k.Value))).ToList();
				Debug.Log("[KerbinFauna] " + about.Name + ": " + verts + " vertices, so fewer poses far away: " + string.Join(", ", clips.Select(k => k.Key + " " + k.Value).ToArray()));
			}
			int wide = Math.Min(verts, 8192), deep = (verts + wide - 1) / wide, all = Total(), high = all * deep * 2;
			if (high > SystemInfo.maxTextureSize) return;
			var px = new ushort[wide * high * 4]; int first = 0;
			// each vertex its place in the texture; a mesh of the model itself is copied for that
			foreach (DrawPart p in lv.parts)
			{
				if (probe.GetComponentsInChildren<MeshFilter>(true).Any(f => f.sharedMesh == p.mesh)) p.mesh = Instantiate(p.mesh);
				var at = new List<Vector2>(); for (int i = 0; i < p.mesh.vertexCount; i++) at.Add(new Vector2((first + i) % wide, (first + i) / wide));
				p.mesh.SetUVs(3, at); first += p.mesh.vertexCount;
			}
			void Write(int pose, List<DrawPart> parts)
			{
				int from = 0;
				for (int i = 0; i < parts.Count; i++)
				{
					Vector3[] q = parts[i].mesh.vertices, n = parts[i].mesh.normals; Matrix4x4 m = lv.parts[i].local.inverse * parts[i].local;
					for (int k = 0; k < q.Length; k++)
					{
						int c = from + k, o = 4 * (c % wide + wide * 2 * (pose * deep + c / wide)); Vector3 a = m.MultiplyPoint3x4(q[k]), b = k < n.Length ? m.MultiplyVector(n[k]).normalized : Vector3.up;
						px[o] = Mathf.FloatToHalf(a.x); px[o + 1] = Mathf.FloatToHalf(a.y); px[o + 2] = Mathf.FloatToHalf(a.z);
						o += 4 * wide; px[o] = Mathf.FloatToHalf(b.x); px[o + 1] = Mathf.FloatToHalf(b.y); px[o + 2] = Mathf.FloatToHalf(b.z);
					}
					from += q.Length;
				}
			}
			var own = new HashSet<Mesh>(probe.GetComponentsInChildren<MeshFilter>(true).Select(f => f.sharedMesh));
			var bones = new Dictionary<string, Transform>(); foreach (Transform t in probe.GetComponentsInChildren<Transform>(true)) if (!bones.ContainsKey(t.name)) bones[t.name] = t;
			int row = 0;
			foreach (var c in clips)
			{
				AnimationState st = pa[c.Key]; int n = c.Value;
				foreach (AnimationState o in pa) { o.enabled = false; o.weight = 0f; }
				st.enabled = true; st.weight = 1f;
				lv.flips[c.Key] = new Flip { length = st.length, row = row, count = n };
				for (int k = 0; k < (n > 1 ? n + 1 : 1); k++, row++)   // a loop ends with its first pose again: the shader never has to jump back
				{
					st.normalizedTime = c.Key == v.die ? 0.999f : c.Key == v.rest && v.restHold >= 0f ? v.restHold : (float)(k % n) / n;
					pa.Sample();
					if (v.rootMotion.TryGetValue(c.Key, out var rm) && bones.TryGetValue(rm.Key, out Transform rb)) rb.localPosition -= rm.Value * ((float)(k % n) / n);   // walked in place
					List<DrawPart> pose = Snapshot(probe, v.parts); if (v.lift.TryGetValue(c.Key, out Vector2 up)) Raise(v, pose, up);
					Write(row, pose);
					foreach (DrawPart p in pose) if (!own.Contains(p.mesh)) DestroyImmediate(p.mesh);
				}
				st.enabled = false;
			}
			lv.poses = new Texture2D(wide, high, TextureFormat.RGBAHalf, false, true) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
			lv.poses.SetPixelData(px, 0); lv.poses.Apply(false, true);
			lv.poseSize = new Vector4(wide, high, deep, 0);
		}

		// the pose of animal i for the shader: x where in the texture, y the one it fades from, z how much of that is left
		static Vector4 PoseOf(ref Doing d, Level lv, string clip, float phase, float dt, float fade)
		{
			if (d.clip != clip)
			{
				if (d.clip != null && lv.flips.ContainsKey(d.clip)) { d.was = d.clip; d.wasAt = phase; d.fade = 1f; } else d.fade = 0f;
				d.clip = clip;
			}
			else d.fade = Mathf.Max(0f, d.fade - dt / fade);
			float At(Flip f, float p) => f.row + (f.count > 1 ? p * f.count : 0f);
			return new Vector4(At(lv.flips[clip], phase), d.fade > 0f ? At(lv.flips[d.was], d.wasAt) : 0f, d.fade * d.fade * (3f - 2f * d.fade), 0f);
		}
	}
}
