using System;
using System.Collections.Generic;
using UnityEngine;

namespace KerbinFauna
{
	// Legs, found once per species to pick the standing pose (the per-frame foot IK was removed 2026-12-10: it lifted feet wrongly
	// and jerked on the terrain's bumps; bodies lie on the ground's plane instead). In the walk clip, the bones that come down to the
	// ground; of each chain the topmost such bone is the foot (ankle). MODEL `feet = boneA, boneB` names them instead.
	sealed class LegRig
	{
		public string[] Feet;      // foot bone names
		public static string LastDebug;   // why Detect chose what it did (KSP.log and the Unity check)

		// The point in the walk cycle (24 samples) where a standing animal looks planted: the smallest lift of its worst foot. A foot's
		// lift is how far the lowest bone at or below it (the hoof or toe tip) is above that bone's lowest point over the cycle: a walk
		// always has a foot in the air, this picks the moment that foot is nearest the ground. Without detectable feet: 0.
		public static float StandPhase(GameObject probe, Animation pa, string walk, string feet)
		{
			LegRig rig = Detect(probe, pa, walk, string.IsNullOrEmpty(feet) ? null : feet.Split(','));
			if (rig == null) return 0f;
			var bones = new Dictionary<string, Transform>();
			foreach (Transform t in probe.GetComponentsInChildren<Transform>(true)) if (!bones.ContainsKey(t.name)) bones[t.name] = t;
			var tips = new List<Transform[]>();
			foreach (string f in rig.Feet) if (bones.TryGetValue(f, out Transform t)) tips.Add(t.GetComponentsInChildren<Transform>(true));
			const int n = 24;
			var low = new float[n, tips.Count];
			AnimationState st = pa[walk];
			foreach (AnimationState o in pa) { o.enabled = false; o.weight = 0f; }
			st.enabled = true; st.weight = 1f;
			for (int k = 0; k < n; k++)
			{
				st.normalizedTime = (float)k / n;
				pa.Sample();
				for (int f = 0; f < tips.Count; f++)
				{
					float y = float.MaxValue;
					foreach (Transform t in tips[f]) y = Mathf.Min(y, probe.transform.InverseTransformPoint(t.position).y);
					low[k, f] = y;
				}
			}
			st.enabled = false;
			float best = 0f, bestScore = float.MaxValue;
			for (int k = 0; k < n; k++)
			{
				float score = 0f;
				for (int f = 0; f < tips.Count; f++)
				{
					float floor = float.MaxValue;
					for (int j = 0; j < n; j++) floor = Mathf.Min(floor, low[j, f]);
					score = Mathf.Max(score, low[k, f] - floor);
				}
				if (score < bestScore) { bestScore = score; best = (float)k / n; }
			}
			return best;
		}

		public static LegRig Detect(GameObject probe, Animation anim, string walk, string[] named)
		{
			Transform root = probe.transform;
			var bones = new List<Transform>();
			foreach (SkinnedMeshRenderer sr in probe.GetComponentsInChildren<SkinnedMeshRenderer>())
				foreach (Transform b in sr.bones) if (b != null && !bones.Contains(b)) bones.Add(b);
			if (bones.Count == 0) return null;
			AnimationState st = anim != null && walk != null ? anim[walk] : null;
			var low = new float[bones.Count];
			for (int k = 0; k < low.Length; k++) low[k] = float.MaxValue;
			float top = float.MinValue, floor = float.MaxValue;
			const int n = 24;
			for (int f = 0; f < n; f++)
			{
				if (st != null) { foreach (AnimationState s in anim) { s.enabled = false; s.weight = 0; } st.enabled = true; st.weight = 1; st.normalizedTime = (float)f / n; anim.Sample(); }
				for (int k = 0; k < bones.Count; k++)
				{
					float y = root.InverseTransformPoint(bones[k].position).y;
					low[k] = Mathf.Min(low[k], y); top = Mathf.Max(top, y); floor = Mathf.Min(floor, y);
				}
				if (st == null) break;
			}
			if (st != null) st.enabled = false;
			var feet = new List<int>();
			if (named != null && named.Length > 0)
			{
				foreach (string name in named) { int k = bones.FindIndex(b => b.name == name.Trim()); if (k >= 0) feet.Add(k); }
			}
			else
			{
				// a leg ends in a bone that touches down (within 10% of the height, no lower bone below it); from there climb to the
				// ankle, the highest bone still within 25%, but never onto a hub that more than one leg hangs from (root, pelvis)
				float range = top - floor;
				Func<int, bool> low10 = k => low[k] < floor + 0.12f * range, low25 = k => low[k] < floor + 0.25f * range;
				var contact = new List<int>();
				// never legs: tails, heads (the bone or its parent says so), and rig helpers (Rigify's MCH-/ORG- bones)
				Func<Transform, bool> notLeg = t =>
				{
					if (t.name.StartsWith("MCH-") || t.name.StartsWith("ORG-")) return true;
					for (Transform p = t; p != null && p != root && p != t.parent?.parent; p = p.parent) { string l = p.name.ToLowerInvariant(); if (l.Contains("tail") || l.Contains("head") || l.Contains("neck") || l.Contains("jaw")) return true; }   // (not "ear": forEARm)
					return false;
				};
				for (int k = 0; k < bones.Count; k++)
				{
					if (!low10(k) || notLeg(bones[k])) continue;
					bool lowerBelow = false;
					for (int q = 0; q < bones.Count && !lowerBelow; q++) lowerBelow = q != k && low10(q) && bones[q].IsChildOf(bones[k]);
					if (!lowerBelow) contact.Add(k);
				}
				// a body hub (root, pelvis, chest) has legs that touch down far apart; a paw's toes touch down close together
				var rest = new Vector3[bones.Count];
				float minX = float.MaxValue, maxX = float.MinValue, minZ = float.MaxValue, maxZ = float.MinValue;
				for (int k = 0; k < bones.Count; k++)
				{
					rest[k] = root.InverseTransformPoint(bones[k].position);
					minX = Mathf.Min(minX, rest[k].x); maxX = Mathf.Max(maxX, rest[k].x); minZ = Mathf.Min(minZ, rest[k].z); maxZ = Mathf.Max(maxZ, rest[k].z);
				}
				float spread = 0.3f * Mathf.Max(maxX - minX, maxZ - minZ);   // legs of one body stand further apart than this; toes of one paw closer
				Func<Transform, bool> hub = t =>
				{
					var under = new List<Vector3>();
					foreach (int c in contact) if (bones[c].IsChildOf(t)) under.Add(rest[c]);
					for (int x = 0; x < under.Count; x++) for (int y = x + 1; y < under.Count; y++) { Vector3 d = under[x] - under[y]; d.y = 0; if (d.magnitude > spread) return true; }
					return false;
				};
				Func<string, bool> footName = nm => { string l = nm.ToLowerInvariant(); return l.Contains("ankle") || l.Contains("foot") || l.Contains("hand") || l.Contains("paw") || l.Contains("hoof") || l.Contains("wrist"); };
				var dbg = new System.Text.StringBuilder("floor " + floor.ToString("F3") + " top " + top.ToString("F3") + "; contacts:");
				foreach (int c in contact)
				{
					int f = c, byName = -1;
					while (true)
					{
						if (footName(bones[f].name)) byName = f;
						Transform p = bones[f].parent;
						int pk = p != null ? bones.IndexOf(p) : -1;
						// stop below the leg itself: the knee and hip above the foot must not be body hubs
						if (pk < 0 || !low25(pk) || hub(p) || p.parent == null || hub(p.parent) || p.parent.parent == null || hub(p.parent.parent)) break;
						f = pk;
					}
					if (byName >= 0) f = byName;
					Transform knee = bones[f].parent, hip = knee != null ? knee.parent : null;
					dbg.Append(" " + bones[c].name + "->" + bones[f].name);
					if (hip != null && hip != root && !hub(knee) && !notLeg(bones[f]) && !feet.Contains(f)) feet.Add(f);
				}
				// a foot's mirror image (L/R in the name) is a foot too, even if this clip never set it fully down
				foreach (int f in feet.ToArray())
					foreach (string[] pair in new[] { new[] { " L ", " R " }, new[] { ".L", ".R" }, new[] { "_L", "_R" }, new[] { "Left", "Right" }, new[] { "LF", "RF" }, new[] { "LB", "RB" }, new[] { "L_", "R_" } })
						foreach (int side in new[] { 0, 1 })
						{
							string nm = bones[f].name;
							if (!nm.Contains(pair[side])) continue;
							int m = bones.FindIndex(x => x.name == nm.Replace(pair[side], pair[1 - side]));
							if (m >= 0 && !feet.Contains(m) && bones[m].parent != null && bones[m].parent.parent != null) feet.Add(m);
						}
				LastDebug = dbg.ToString();
			}
			if (feet.Count < (named != null ? 1 : 2)) return null;
			var rig = new LegRig { Feet = new string[feet.Count] };
			for (int j = 0; j < feet.Count; j++) rig.Feet[j] = bones[feet[j]].name;
			return rig;
		}
	}
}
