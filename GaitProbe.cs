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

		/// <summary>Per vertex of a skin: does it belong to one of these bones or what hangs below them? By its weights, or where the mesh
		/// can't be read (a bundle's) by the bone nearest to it in the pose the model is in. Null: none of it does.</summary>
		public static bool[] Skin(SkinnedMeshRenderer sr, ICollection<string> feet, bool byPlace = false)
		{
			if (feet == null || feet.Count == 0 || sr.sharedMesh == null) return null;
			Transform[] bones = sr.bones; var foot = new bool[bones.Length]; bool any = false;
			for (int k = 0; k < bones.Length; k++) for (Transform t = bones[k]; t != null && !foot[k]; t = t.parent) foot[k] = feet.Contains(t.name);
			bool[] r;
			if (sr.sharedMesh.isReadable && !byPlace)
			{
				BoneWeight[] w = sr.sharedMesh.boneWeights; r = new bool[w.Length];
				var skinned = new bool[bones.Length]; foreach (BoneWeight x in w) if (x.boneIndex0 < skinned.Length) skinned[x.boneIndex0] = true;
				for (int k = 0; k < bones.Length; k++)   // a foot found at the bare tip of a leg: the skin of the nearest bone above it
				{
					if (bones[k] == null || !feet.Contains(bones[k].name) || System.Array.Exists(bones, b => b != null && b.IsChildOf(bones[k]) && skinned[System.Array.IndexOf(bones, b)])) continue;
					for (Transform t = bones[k].parent; t != null; t = t.parent) { int j = System.Array.IndexOf(bones, t); if (j >= 0 && skinned[j]) { foot[j] = true; break; } }
				}
				for (int i = 0; i < w.Length; i++) any |= r[i] = w[i].boneIndex0 < foot.Length && foot[w[i].boneIndex0];
			}
			else
			{
				var mesh = new Mesh(); sr.BakeMesh(mesh); Vector3[] v = mesh.vertices; mesh.RecalculateBounds(); float near = 0.0004f * mesh.bounds.size.sqrMagnitude; Object.DestroyImmediate(mesh); r = new bool[v.Length];
				Matrix4x4 m = Matrix4x4.TRS(sr.transform.position, sr.transform.rotation, Vector3.one);
				var at = System.Array.ConvertAll(bones, b => b == null ? Vector3.zero : b.position);   // read once: Transform.position per vertex and bone took 2 s (ditch_dog)
				for (int i = 0; i < v.Length; i++)
				{
					Vector3 p = m.MultiplyPoint3x4(v[i]); float ours = float.MaxValue, other = float.MaxValue;
					for (int k = 0; k < bones.Length; k++) { if (bones[k] == null) continue; float d = (at[k] - p).sqrMagnitude; if (foot[k]) ours = Mathf.Min(ours, d); else other = Mathf.Min(other, d); }
					any |= r[i] = ours <= 1.4f * other + near;   // a near tie is the foot's: helper bones sit on the tips of legs (needletail)
				}
			}
			return any ? r : null;
		}

		public enum Stance { Walk, Run, Stand, Lie }

		/// <summary>Whose skin each vertex is: the number of its foot, or -1.</summary>
		public static int[][] Feet(GameObject inst, IList<string> feet, bool byPlace = false)
		{
			return System.Array.ConvertAll(inst.GetComponentsInChildren<SkinnedMeshRenderer>(), sr =>
			{
				var r = new int[sr.sharedMesh == null ? 0 : sr.sharedMesh.vertexCount]; for (int i = 0; i < r.Length; i++) r[i] = -1;
				for (int f = 0; feet != null && f < feet.Count; f++) { bool[] on = Skin(sr, new[] { feet[f] }, byPlace); for (int i = 0; on != null && i < r.Length; i++) if (on[i]) r[i] = f; }
				return r;
			});
		}

		/// <summary>The height of the ground under a clip (the animal's space, as fix makes it), and the tilt (degrees, nose down) that brings
		/// front and hind feet to the same height first: some clips lean, and one pair hung in the air the whole time (the hind feet of h08,
		/// 6-11 cm, and of the gloamer, 20). stand: the standing clip's tilt; NaN: this is the standing clip.
		/// A walk always has a foot down: the middle of its lowest foot's heights. A run leaps: near its lowest foot's lowest (a toe dips deeper
		/// for an instant). Standing: as a walk, unless the body is far below the feet (it lies). Lying: the middle of the body's lowest
		/// points; no feet known: the lowest of the body; at: one moment of the clip only, 0..1.</summary>
		public static float Floor(GameObject inst, Animation anim, string clip, Matrix4x4 fix, int[][] who, Stance stance, ref float stand, out float tilt, float at = -1f, string carrier = null, Vector3 travel = default(Vector3))
		{
			const int n = 16; AnimationState st = anim[clip]; tilt = 0f;
			SkinnedMeshRenderer[] skins = inst.GetComponentsInChildren<SkinnedMeshRenderer>();
			Transform root = null;
			if (carrier != null) foreach (Transform t in inst.GetComponentsInChildren<Transform>(true)) if (t.name == carrier) { root = t; break; }
			foreach (AnimationState o in anim) { o.enabled = false; o.weight = 0f; }
			st.enabled = true; st.weight = 1f;
			int feet = 0; foreach (int[] w in who) foreach (int f in w) feet = Mathf.Max(feet, f + 1);
			var mesh = new Mesh(); var foot = new List<Vector3>[feet]; var lying = new List<float>(); float body = float.MaxValue, top = float.MinValue;   // of each foot its lowest point, per moment
			for (int f = 0; f < feet; f++) foot[f] = new List<Vector3>();
			for (int k = 0; k < (at >= 0f ? 1 : n); k++)
			{
				float phase = at >= 0f ? Mathf.Min(at, 0.999f) : (float)k / n; st.normalizedTime = phase; anim.Sample();
				if (root != null) root.localPosition -= travel * phase;
				for (int f = 0; f < feet; f++) foot[f].Add(Vector3.up * float.MaxValue);
				float here = float.MaxValue;
				for (int s = 0; s < skins.Length; s++)
				{
					skins[s].BakeMesh(mesh); Vector3[] v = mesh.vertices;
					Matrix4x4 m = fix * inst.transform.worldToLocalMatrix * Matrix4x4.TRS(skins[s].transform.position, skins[s].transform.rotation, Vector3.one);
					for (int i = 0; i < v.Length; i++)
					{
						Vector3 p = m.MultiplyPoint3x4(v[i]); here = Mathf.Min(here, p.y); top = Mathf.Max(top, p.y);
						int f = who[s][i]; if (f >= 0 && p.y < foot[f][k].y) foot[f][k] = p;
					}
				}
				lying.Add(here); body = Mathf.Min(body, here);
			}
			st.enabled = false; Object.DestroyImmediate(mesh);
			if (body == float.MaxValue) return 0f;   // no skin: nothing known
			var on = new List<List<Vector3>>(); foreach (List<Vector3> f in foot) if (f[0].y < float.MaxValue) on.Add(f);
			if (stance == Stance.Lie) { lying.Sort(); return lying[lying.Count / 2]; }   // the middle one: a head or dewlap that hangs lower for a moment lifted the whole body off the ground
			if (on.Count == 0) return body;
			float tall = top - body, low0 = float.MaxValue; foreach (List<Vector3> f in on) foreach (Vector3 p in f) low0 = Mathf.Min(low0, p.y);
			if (stance == Stance.Stand && low0 - body > 0.08f * tall) return body;
			// the line through the feet, from back to front: how far each comes down, at its middle place
			var down = on.ConvertAll(f => { var o = new List<Vector3>(f); o.Sort((a, b) => a.y.CompareTo(b.y)); float z = 0f; foreach (Vector3 p in f) z += p.z / f.Count; return new Vector3(0f, o[o.Count / (stance == Stance.Run ? 8 : 4)].y, z); });
			Vector3 mid = Vector3.zero; foreach (Vector3 p in down) mid += p / down.Count;
			float zz = 0f, zy = 0f, back = float.MaxValue, front = float.MinValue;
			foreach (Vector3 p in down) { zz += (p.z - mid.z) * (p.z - mid.z); zy += (p.z - mid.z) * (p.y - mid.y); back = Mathf.Min(back, p.z); front = Mathf.Max(front, p.z); }
			if (down.Count > 2 && front - back > 0.25f * tall && Mathf.Abs(zy / zz) * (front - back) > Leans * tall) tilt = Mathf.Atan(zy / zz) * Mathf.Rad2Deg;
			if (float.IsNaN(stand)) stand = tilt = Mathf.Clamp(tilt, -15f, 15f);
			else if (Mathf.Abs(tilt - stand) > (stance == Stance.Stand ? 9f : 15f)) tilt = stand;   // no lean but a pose: reared up, or food held in the front feet
			Quaternion turn = Quaternion.Euler(tilt, 0f, 0f); var low = new List<float>();
			for (int k = 0; k < on[0].Count; k++) { float y = float.MaxValue; foreach (List<Vector3> f in on) y = Mathf.Min(y, (turn * f[k]).y); low.Add(y); }
			low.Sort();
			return stance == Stance.Run || low[low.Count - 1] - low[0] > 0.1f * tall ? low[low.Count / 8] : low[low.Count / 2];   // lifted that high it hops (c07) or rears up
		}
		const float Leans = 0.04f;   // share of its height front and hind feet may differ before a clip is tilted

		/// <summary>Where the skin touches the ground in each 1/n of the clip's cycle, one contact per foot. fix: model to animal (metres,
		/// +Z ahead); speed: the animal's, m/s; carrier, travel: a root motion to take out (Result.RootBone, RootDelta).</summary>
		public static List<Contact>[] Contacts(GameObject inst, Animation anim, string clip, Matrix4x4 fix, float speed, string carrier, Vector3 travel, int n = 32, ICollection<string> only = null)
		{
			var r = new List<Contact>[n];
			AnimationState st = anim[clip];
			SkinnedMeshRenderer[] skins = inst.GetComponentsInChildren<SkinnedMeshRenderer>();
			Transform root = null;
			if (carrier != null) foreach (Transform t in inst.GetComponentsInChildren<Transform>(true)) if (t.name == carrier) { root = t; break; }
			foreach (AnimationState o in anim) { o.enabled = false; o.weight = 0f; }
			st.enabled = true; st.weight = 1f;
			var mesh = new Mesh(); var last = new List<Vector3>(); float lastLow = 0f; bool[][] mine = Mine(skins, only);
			for (int f = 0; f <= n; f++)
			{
				st.normalizedTime = Mathf.Min((float)f / n, 0.9999f); anim.Sample();
				if (root != null) root.localPosition -= travel * ((float)f / n);
				var now = new List<Vector3>(last.Count); float low = float.MaxValue, high = float.MinValue;
				for (int s = 0; s < skins.Length; s++)
				{
					SkinnedMeshRenderer sr = skins[s]; sr.BakeMesh(mesh); Vector3[] skin = mesh.vertices; if (mine != null && mine[s] == null) continue;
					Matrix4x4 m = fix * inst.transform.worldToLocalMatrix * Matrix4x4.TRS(sr.transform.position, sr.transform.rotation, Vector3.one);
					for (int i = 0; i < skin.Length; i++) { Vector3 p = m.MultiplyPoint3x4(skin[i]); high = Mathf.Max(high, p.y); if (mine != null && !mine[s][i]) continue; now.Add(p); low = Mathf.Min(low, p.y); }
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

		// the feet's skin in each renderer; null: there is none, everything counts
		static bool[][] Mine(SkinnedMeshRenderer[] skins, ICollection<string> only)
		{
			bool[][] r = System.Array.ConvertAll(skins, s => Skin(s, only)); return System.Array.Exists(r, x => x != null) ? r : null;
		}

		public struct Result { public float Speed, Contact; public int Samples; public string RootBone; public Vector3 RootDelta; public float Off; }   // RootDelta: the root bone's travel per cycle (parent space), when the clip carries root motion; Off: 0, or the degrees (90, -90, 180) the walk heads off the model's +Z

		// the clip sampled at n points of its cycle; a vertex counts as planted while within `band` of that frame's lowest point
		// (band: 1.5% of the model height, at least 5 mm) in two consecutive frames
		// only: the feet, where they were picked by hand; else whatever touches the ground
		public static Result Measure(GameObject inst, Animation anim, string clip, int n = 40, ICollection<string> only = null)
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
			var frames = new List<Vector3[]>(); bool[][] mine = Mine(skins, only); float tall = float.MinValue;
			var mesh = new Mesh();
			Matrix4x4 toRoot = inst.transform.worldToLocalMatrix;
			for (int f = 0; f <= n; f++)
			{
				st.normalizedTime = (float)f / n;
				anim.Sample();
				var pts = new List<Vector3>();
				for (int s = 0; s < skins.Length; s++)
				{
					SkinnedMeshRenderer sr = skins[s]; sr.BakeMesh(mesh); Vector3[] v = mesh.vertices;
					Matrix4x4 m = toRoot * Matrix4x4.TRS(sr.transform.position, sr.transform.rotation, Vector3.one);
					for (int i = 0; i < v.Length; i++) { Vector3 p = m.MultiplyPoint3x4(v[i]); if (f == 0) tall = Mathf.Max(tall, p.y); if (mine == null || mine[s] != null && mine[s][i]) pts.Add(p); }
				}
				frames.Add(pts.ToArray());
			}
			st.enabled = false;
			Object.DestroyImmediate(mesh);

			float lo = float.MaxValue, hi = tall;
			foreach (Vector3 p in frames[0]) lo = Mathf.Min(lo, p.y);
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
