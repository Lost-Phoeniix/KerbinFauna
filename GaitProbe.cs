using System.Collections.Generic;
using UnityEngine;

namespace KerbinFauna
{
	// How fast a looping gait clip moves over the ground, read from the legs: while a foot is planted its vertices move backwards
	// (-Z, the model faces +Z) at exactly the ground speed. Works for any rig and any number of legs. Unity only (no KSP), so
	// work/kk/unity's KFFaunaBuild runs the same file over every exported creature.
	public static class GaitProbe
	{
		public struct Contact { public Vector3 At; public float Pace; public int Count; }   // Pace: how fast it moves back over the ground, as a share of the animal's speed (1: it stays put)

		/// <summary>Where the skin touches the ground in each 1/n of the clip's cycle, one contact per foot. fix: model to animal (metres,
		/// +Z ahead); speed: the animal's, m/s; carrier, travel: a root motion to take out (Result.RootBone, RootDelta).</summary>
		public static List<Contact>[] Contacts(GameObject inst, Animation anim, string clip, Matrix4x4 fix, float speed, string carrier, Vector3 travel, int n = 32)
		{
			var r = new List<Contact>[n];
			AnimationState st = anim[clip];
			SkinnedMeshRenderer[] skins = inst.GetComponentsInChildren<SkinnedMeshRenderer>();
			Transform root = null;
			if (carrier != null) foreach (Transform t in inst.GetComponentsInChildren<Transform>(true)) if (t.name == carrier) { root = t; break; }
			foreach (AnimationState o in anim) { o.enabled = false; o.weight = 0f; }
			st.enabled = true; st.weight = 1f;
			var mesh = new Mesh(); var last = new List<Vector3>(); float lastLow = 0f;
			for (int f = 0; f <= n; f++)
			{
				st.normalizedTime = Mathf.Min((float)f / n, 0.9999f); anim.Sample();
				if (root != null) root.localPosition -= travel * ((float)f / n);
				var now = new List<Vector3>(last.Count); float low = float.MaxValue, high = float.MinValue;
				foreach (SkinnedMeshRenderer sr in skins)
				{
					sr.BakeMesh(mesh);
					Matrix4x4 m = fix * inst.transform.worldToLocalMatrix * Matrix4x4.TRS(sr.transform.position, sr.transform.rotation, Vector3.one);
					foreach (Vector3 v in mesh.vertices) { Vector3 p = m.MultiplyPoint3x4(v); now.Add(p); low = Mathf.Min(low, p.y); high = Mathf.Max(high, p.y); }
				}
				if (f > 0)
				{
					var feet = r[f - 1] = new List<Contact>(); float band = 0.015f * (high - low), near = 0.12f * (high - low);   // the band as in Measure
					for (int k = 0; k < now.Count; k++)
					{
						if (last[k].y > lastLow + band || now[k].y > low + band) continue;
						float pace = (last[k].z - now[k].z) / (st.length / n) / Mathf.Max(speed, 0.01f);
						int i = feet.FindIndex(c => (new Vector2(c.At.x - last[k].x, c.At.z - last[k].z)).magnitude < near);
						if (i < 0) { feet.Add(new Contact { At = last[k], Pace = pace, Count = 1 }); continue; }
						Contact q = feet[i]; q.Count++; q.At += (last[k] - q.At) / q.Count; q.Pace += (pace - q.Pace) / q.Count; feet[i] = q;
					}
				}
				last = now; lastLow = low;
			}
			st.enabled = false; Object.DestroyImmediate(mesh);
			return r;
		}

		public struct Result { public float Speed, Contact; public int Samples; public string RootBone; public Vector3 RootDelta; public float Off; }   // RootDelta: the root bone's travel per cycle (parent space), when the clip carries root motion; Off: 0, or the degrees (90, -90, 180) the walk heads off the model's +Z

		// the clip sampled at n points of its cycle; a vertex counts as planted while within `band` of that frame's lowest point
		// (band: 1.5% of the model height, at least 5 mm) in two consecutive frames
		public static Result Measure(GameObject inst, Animation anim, string clip, int n = 40)
		{
			var r = new Result();
			AnimationState st = anim != null && clip != null ? anim[clip] : null;
			if (st == null || st.length <= 0f) return r;
			SkinnedMeshRenderer[] skins = inst.GetComponentsInChildren<SkinnedMeshRenderer>();
			if (skins.Length == 0) return r;
			foreach (AnimationState s in anim) { s.enabled = false; s.weight = 0f; }
			st.enabled = true; st.weight = 1f;
			// root motion: a bone that ends the cycle further forward than it began walks the whole model forward and snaps it back
			// at the loop. Its travel per cycle is then the ground speed (the game strips it and moves the animal itself).
			Transform rootT = inst.transform, travelBone = null;
			Vector3 travel = Vector3.zero, localTravel = Vector3.zero;
			var bones = new List<Transform>();
			foreach (SkinnedMeshRenderer sr in skins) foreach (Transform bt in sr.bones) if (bt != null && !bones.Contains(bt)) bones.Add(bt);
			var p0 = new Vector3[bones.Count]; var l0 = new Vector3[bones.Count];
			st.normalizedTime = 0f; anim.Sample();
			for (int k = 0; k < bones.Count; k++) { p0[k] = rootT.InverseTransformPoint(bones[k].position); l0[k] = bones[k].localPosition; }
			st.normalizedTime = 0.999f; anim.Sample();
			var dz = new Vector3[bones.Count];
			for (int k = 0; k < bones.Count; k++) { dz[k] = rootT.InverseTransformPoint(bones[k].position) - p0[k]; if (dz[k].z > travel.z) travel = dz[k]; }
			// the topmost bone that carries (nearly) all of it: its children carry it too
			for (int k = 0; k < bones.Count; k++)
				if (dz[k].z > 0.9f * travel.z && (travelBone == null || travelBone.IsChildOf(bones[k]))) { travelBone = bones[k]; localTravel = bones[k].localPosition - l0[k]; }
			var frames = new List<Vector3[]>();
			var mesh = new Mesh();
			Matrix4x4 toRoot = inst.transform.worldToLocalMatrix;
			for (int f = 0; f <= n; f++)
			{
				st.normalizedTime = (float)f / n;
				anim.Sample();
				var pts = new List<Vector3>();
				foreach (SkinnedMeshRenderer sr in skins)
				{
					sr.BakeMesh(mesh);
					Matrix4x4 m = toRoot * Matrix4x4.TRS(sr.transform.position, sr.transform.rotation, Vector3.one);
					foreach (Vector3 v in mesh.vertices) pts.Add(m.MultiplyPoint3x4(v));
				}
				frames.Add(pts.ToArray());
			}
			st.enabled = false;
			Object.DestroyImmediate(mesh);

			float lo = float.MaxValue, hi = float.MinValue;
			foreach (Vector3 p in frames[0]) { lo = Mathf.Min(lo, p.y); hi = Mathf.Max(hi, p.y); }
			float band = Mathf.Max(0.005f, 0.015f * (hi - lo)), dt = st.length / n;
			var speeds = new List<float>(); var sideways = new List<float>();
			int planted = 0, total = 0;
			for (int f = 0; f < n; f++)
			{
				Vector3[] a = frames[f], b = frames[f + 1];
				float minA = float.MaxValue, minB = float.MaxValue;
				foreach (Vector3 p in a) minA = Mathf.Min(minA, p.y);
				foreach (Vector3 p in b) minB = Mathf.Min(minB, p.y);
				for (int k = 0; k < a.Length; k++)
				{
					total++;
					if (a[k].y > minA + band || b[k].y > minB + band) continue;
					planted++;
					speeds.Add(-(b[k].z - a[k].z) / dt); sideways.Add(-(b[k].x - a[k].x) / dt);
				}
			}
			if (travelBone != null)
			{
				float size = 0f;
				foreach (Vector3 p in frames[0]) size = Mathf.Max(size, Mathf.Abs(p.z));
				if (travel.z > 0.1f * size)
				{
					r.RootBone = travelBone.name; r.RootDelta = localTravel / 0.999f;
					r.Speed = travel.z / 0.999f / st.length; r.Samples = speeds.Count;
					return r;
				}
			}
			if (speeds.Count < n) return r;
			speeds.Sort();
			// the planted feet are the fastest-backward contact; something dragging (a tail, a belly) sits near 0 and is left out
			r.Speed = Mathf.Max(0f, speeds[(int)(speeds.Count * 0.75f)]);
			// the same measure each way: feet sliding fastest sideways or forwards mean the model faces that way, not +Z
			float Fast(List<float> l, float sign) { var c = l.ConvertAll(x => sign * x); c.Sort(); return c[(int)(c.Count * 0.75f)]; }
			float toX = Fast(sideways, 1), toMinusX = Fast(sideways, -1), back = Fast(speeds, -1);
			// a model facing another way slides its planted feet that way only (at least three in four samples) and far faster than forwards;
			// a swaying body slides both ways (arma), a slow sideways shuffle stays under 4x (ditch_dog 2.3x; the raw hound 15x)
			float fwd = speeds[(int)(speeds.Count * 0.75f)];
			if (toX > 4 * r.Speed && toMinusX < 0) r.Off = 90;
			else if (toMinusX > 4 * r.Speed && toX < 0) r.Off = -90;
			else if (back > 0.05f && fwd < 0) r.Off = 180;
			r.Contact = (float)planted / total;
			r.Samples = speeds.Count;
			return r;
		}
	}
}
