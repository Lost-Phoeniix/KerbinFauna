using System;
using System.Collections.Generic;
using System.Linq;
using KerbinFauna.Logic;
using UnityEngine;

namespace KerbinFauna
{
	// What a wildlife camera can photograph (FieldCamera.cs asks; Logic/Photo.cs judges the shot).
	public sealed partial class FaunaWorld
	{
		internal struct Subject { public SpeciesDef sp; public Vector3d at; public double size; public bool alert, many; public Moment moment; }

		IEnumerable<LiveHerd> Passing() => swarms.SelectMany(w => w.flocks).Select(g => g.frame).Where(h => h != null && h.flock != null);   // the migrating flocks: no herds
		IEnumerable<LiveHerd> AllFlocks() => herds.Where(h => h.flock != null).Concat(Passing());
		IEnumerable<LiveHerd> Flocks() => AllFlocks().Where(h => !Put(h));   // photos and tests: a flock put here by hand counts for nothing

		/// <summary>Everything within range of eye: each animal at its middle, sized by its biggest dimension; each GPU flock as its centre.</summary>
		internal void Subjects(Vector3d eye, double range, List<Subject> into)
		{
			into.Clear();
			double r2 = range * range;
			foreach (LiveHerd h in herds)
			{
				if (OnRails && !h.sp.Plant) continue;   // not drawn, not photographed
				if (h.flock != null || h.body != FlightGlobals.currentMainBody || Put(h)) continue;   // flocks below
				if (h.school != null)   // as a flock, but only from under water and near: it can't be seen through the waves
				{
					Vector3d m = (Vector3d)SchoolFrame(h).MultiplyPoint3x4(h.school.Centre);
					if (h.body.GetAltitude(eye) < 0 && (m - eye).sqrMagnitude <= Math.Min(r2, 100 * 100)) into.Add(new Subject { sp = h.sp, at = m, size = 10, many = true, alert = h.herd.ThreatTimer > 0, moment = Moment.None });
					continue;
				}
				Herd hd = h.herd;
				if (h.colony != null)
				{
					for (int i = 0; i < h.colony.x.Length; i++) if (h.colony.shown[i] > 0.6f) { Vector3d w = HerdWorld(h, h.colony.x[i], h.colony.y[i]); w += (w - h.body.position).normalized * (h.colony.ground[i] + h.sp.Height / 2); if ((w - eye).sqrMagnitude <= r2) into.Add(new Subject { sp = h.sp, at = w, size = h.sp.Height, alert = false, moment = Moment.None }); }
					continue;
				}
				if (h.bloom > 0f)   // its light is the picture
				{
					if (Time.time - glowSeen < 1f && (glowAt - HerdWorld(h, 0, 0)).magnitude < h.bloom && (glowAt - eye).sqrMagnitude <= r2) into.Add(new Subject { sp = h.sp, at = glowAt, size = 4, alert = false, moment = Moment.None });
					if (h.herd.Daylight < 0.25 && h.grow > 0.5f)   // and the glowing breakers
						foreach (float[] q in h.surf) { Vector3d w = HerdWorld(h, q[0], q[1]); w += (w - h.body.position).normalized; if ((w - eye).sqrMagnitude <= r2) into.Add(new Subject { sp = h.sp, at = w, size = 6, alert = false, moment = Moment.None }); }
					continue;
				}
				Vector3d o = HerdWorld(h, 0, 0);
				Vector3d up = (o - h.body.position).normalized;
				Vector3d d = o - eye;   // o is at sea level: measure along the ground, the eye may stand far above it
				if ((d - up * Vector3d.Dot(d, up)).magnitude > range + hd.S.Range + 500) continue;   // the whole herd is out of reach
				double size = Math.Max(h.sp.Height, Math.Max(h.sp.Length, h.sp.Width));
				int fleeing = 0;   // a stampede is a land herd's (fliers fleeing take off: no stampede)
				if (h.sp.Stats.Medium == Medium.Land && h.trails == null) foreach (Animal a in hd.A) if (a.Alive && a.State == AnimalState.Flee) fleeing++;
				for (int i = 0; i < hd.A.Length; i++)
				{
					if (!hd.A[i].Alive) continue;
					double tall = SizeOf(h, i) * (h.sp.Plant ? Grown(h, i) : 1);   // a plant eaten down is that small
					Vector3d p = AnimalWorld(h, i) + up * (h.sp.Height / 2 * tall);
					if ((p - eye).sqrMagnitude > r2) continue;
					AnimalState s = hd.A[i].State;
					into.Add(new Subject { sp = h.sp, at = p, size = size * tall, alert = hd.ThreatTimer > 0 || s == AnimalState.Alert || s == AnimalState.Flee, moment = h.sp.Unique ? Moment.OnlyOne : i == h.rare ? Moment.Rare : hd.Duelling(i) ? Moment.Duel : hd.AtHunter(i) ? Moment.Mobbing : Photo.MomentOf(s, fleeing, hd.A[i].Onto) });   // the rare one, the only one: their own moments
				}
			}
			if (!OnRails) foreach (LiveHerd h in Flocks())
			{
				if (h.body != FlightGlobals.currentMainBody || h.flock.Alive == 0) continue;
				Vector3d c = (Vector3d)SchoolFrame(h).MultiplyPoint3x4(h.flock.Centre);
				// shortcut: a flock counts as one subject at its centre, as wide as its thick middle; upgrade when flocks are photographed as birds (GPU readback of a few positions)
				// a migrating swarm's flock (not one of the herds); a roost lifting: flying again with part of it still on its perches
				Moment m = !herds.Contains(h) ? Moment.Migration : h.flock.Now == BirdFlock.Mode.Flying && h.flock.Grounded > 0 && h.flock.Grounded < h.flock.Alive ? Moment.RoostLifting : Moment.None;
				if ((c - eye).sqrMagnitude <= r2) into.Add(new Subject { sp = h.sp, at = c, size = Math.Max(10, 1.2 * h.flock.Width), many = true, alert = h.flock.Scared || h.herd?.ThreatTimer > 0, moment = m });
			}
		}
	}
}
