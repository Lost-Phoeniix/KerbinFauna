// A worked example of an own behaviour (CREATORS.md: "Own behaviour (code)"). Our clapclap, a pack hunter of the shallows, circles under a
// boat that comes near, and after a while one of the pack rams it; then they back off and behave as the mod's own again.
// The same hooks would make a big sea serpent: OwnsMotion for its own way of swimming, Touch and Hit for its attack.
using System;
using KerbinFauna;
using KerbinFauna.Logic;
using UnityEngine;

namespace KerbinFaunaExample
{
	public sealed class ClapclapCircle : FaunaBehaviour
	{
		double circling;   // s round this boat; below 0: backing off after a ram (counts up to 0)
		int rammer = -1;   // the one charging the boat, or -1

		public override void Step(FaunaHerd herd, double dt)
		{
			int lead = Array.FindIndex(herd.Herd.A, x => x.Alive);
			Vessel boat = lead < 0 ? null : herd.Craft(lead, 60);
			bool afloat = boat != null && (boat.Splashed || boat.altitude < 0);
			if (!afloat || circling < 0)
			{
				herd.OwnsMotion = false; rammer = -1;   // the mod's own swimming
				circling = circling < 0 ? Math.Min(0, circling + dt) : 0;
				return;
			}
			herd.OwnsMotion = true; circling += dt;
			herd.Local(boat.CoMD, out double bx, out double by);
			double hull = herd.Body.GetAltitude(boat.CoMD);
			for (int i = 0; i < herd.Count; i++)
			{
				ref Animal a = ref herd.Herd.A[i];
				if (!a.Alive) continue;
				bool ram = i == rammer;
				double ang = circling * 0.4 + 2 * Math.PI * i / herd.Count;   // spread round a 12 m ring, going round
				double tx = ram ? bx : bx + 12 * Math.Cos(ang), ty = ram ? by : by + 12 * Math.Sin(ang);
				double depth = ram ? Math.Min(hull - 0.5, -0.5) : Math.Min(hull - 4, -2), speed = ram ? herd.Stats.RunSpeed : herd.Stats.WalkSpeed * 2;
				double dx = tx - a.X, dy = ty - a.Y, d = Math.Sqrt(dx * dx + dy * dy), step = Math.Min(d, speed * dt);
				if (d > 1e-6) { a.X += dx / d * step; a.Y += dy / d * step; a.Heading = Math.Atan2(dy, dx); }
				a.Speed = speed; a.State = ram ? AnimalState.Chase : AnimalState.Walk;
				double climb = Math.Max(-2 * dt, Math.Min(2 * dt, depth - a.Z));   // 2 m/s up or down at most
				a.Z += climb; a.VZ = climb / Math.Max(dt, 1e-3);
			}
			if (rammer < 0 && circling > 10) rammer = lead;   // ten seconds round it: the first one goes for it
			if (circling > 25) circling = -20;               // it got away: give up for a while
		}

		public override void Touch(FaunaHerd herd, int i, Part part, Vector3d meet)
		{
			if (i != rammer) return;
			bool broke = herd.Hit(i, part, meet, part.transform.position);
			Debug.Log("[KerbinFaunaExample] a clapclap rammed " + part.partInfo.title + " at " + meet.magnitude.ToString("F1") + " m/s" + (broke ? ": it broke" : ""));
			rammer = -1; circling = -20;   // back off for 20 s
		}
	}
}
