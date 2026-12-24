// Heads: an animal turns its head before its body, to what it watches, hunts or walks towards. Close up only, after the clips have been
// played: the turn is shared out over the neck and the head, about the animal's own upright, so a rig's bone axes don't matter.
using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using KerbinFauna.Logic;
using UnityEngine;

namespace KerbinFauna
{
	public sealed partial class FaunaWorld
	{
		const float NeckLimit = 70f, HeadLimit = 35f;   // degrees to the side; the second: a head without a neck (insects)

		// the neck's bones from the shoulders up and the head, by their names; null: none found, it doesn't look (MODEL headBone names it, "none" switches it off)
		static string[] LookBones(GameObject prefab, string named)
		{
			Transform head = null; int depth = int.MaxValue; var necks = new List<Transform>();
			foreach (Transform t in prefab.GetComponentsInChildren<Transform>(true))
			{
				int d = 0; for (Transform p = t; p != null; p = p.parent) d++;
				if (t.name.Contains("MCH") || t.GetComponent<Renderer>() != null) continue;   // a rig's helpers; a mesh called "head"
				if (named != null ? t.name == named : Regex.IsMatch(t.name, "head", RegexOptions.IgnoreCase)) { if (d < depth) { head = t; depth = d; } }
				else if (Regex.IsMatch(t.name, "neck", RegexOptions.IgnoreCase)) necks.Add(t);
			}
			if (named != null && head == null) return null;
			var r = new List<string>();
			if (head != null) { r.Add(head.name); for (Transform t = head.parent; t != null && necks.Contains(t); t = t.parent) r.Insert(0, t.name); }
			else foreach (Transform t in necks) r.Add(t.name);   // a neck that carries the skull itself (the pteranodons)
			return r.Count > 0 ? r.ToArray() : null;
		}

		// after the clips: h's near animal i turns its head
		const float YoungHead = 1.3f;
		static void Look(LiveHerd h, int i, NearModel m, Visual vis, float dt)
		{
			if (vis.look == null || dt <= 0) return;
			if (m.look == null)
			{
				m.look = new Transform[vis.look.Length]; m.lookWas = new Quaternion[vis.look.Length]; m.lookSet = new Quaternion[vis.look.Length];
				foreach (Transform t in m.go.GetComponentsInChildren<Transform>(true)) { int k = Array.IndexOf(vis.look, t.name); if (k >= 0 && m.look[k] == null) m.look[k] = t; }
			}
			Animal a = h.herd.A[i];
			float limit = vis.look.Length > 1 ? NeckLimit : HeadLimit, want = 0f;
			if (a.Alive && !Herd.Airborne(a))
				switch (a.State)
				{
					case AnimalState.Alert: want = Side(a, h.herd.ThreatX, h.herd.ThreatY); break;
					case AnimalState.Stalk: want = Side(a, a.TargetX, a.TargetY); break;
					case AnimalState.Walk when h.herd.Duelling(i) && a.Speed < 0.1: { Animal o = h.herd.A[h.herd.Rival(i)]; want = Side(a, o.X, o.Y); break; }
					case AnimalState.Walk: case AnimalState.Flee: case AnimalState.Chase: want = -(float)a.YawRate * Mathf.Rad2Deg * 0.7f; break;   // where it will head in 0.7 s
				}
			// it looks as far as the neck goes, and gives up on what lies behind it; heavier heads turn slower
			want = Mathf.Abs(want) > 150f ? 0f : Mathf.Clamp(want, -limit, limit);
			m.turn = Mathf.SmoothDamp(m.turn, want, ref m.turnPace, 0.12f + 0.08f * Mathf.Sqrt((float)h.sp.Length), 180f, dt);
			Vector3 up = m.go.transform.rotation * (vis.fix.inverse.rotation * Vector3.up);
			for (int k = 0; k < m.look.Length; k++)
			{
				Transform t = m.look[k]; if (t == null) continue;
				if (t.localRotation == m.lookSet[k]) t.localRotation = m.lookWas[k];   // a clip that leaves this bone alone: off last frame's turn first
				m.lookWas[k] = t.localRotation;
				if (Mathf.Abs(m.turn) > 0.1f) t.rotation = Quaternion.AngleAxis(m.turn / m.look.Length, up) * t.rotation;
				m.lookSet[k] = t.localRotation;
			}
			// a young one has a big head for its size; a model taken over from one gets its own back
			Transform head = m.look[m.look.Length - 1]; bool young = h.herd.Young(i);
			if (head == null || !young && m.headWas == Vector3.zero) return;
			if (m.headWas == Vector3.zero) m.headWas = head.localScale;
			head.localScale = young ? m.headWas * YoungHead : m.headWas;
			if (!young) m.headWas = Vector3.zero;
		}

		// degrees to the right of the way it faces (the herd's angles run the other way round)
		static float Side(in Animal a, double x, double y) => -(float)(Herd.Wrap(Math.Atan2(y - a.Y, x - a.X) - a.Heading) * 180 / Math.PI);
	}
}
