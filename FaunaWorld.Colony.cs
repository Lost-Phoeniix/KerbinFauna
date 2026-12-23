// Colonies on the sea floor (MODEL colony = N): N worms with one end in the sand, each at its own spot. To the rest of the mod it is a herd
// of one that never moves. A worm goes down into its hole when something comes near, along its own body's curve (the model's clip "hide"),
// and comes up again slowly once it has gone; nothing passes the news on: the gap that travels through the field is each one's own distance.
using System;
using System.Collections.Generic;
using System.Globalization;
using KerbinFauna.Logic;
using UnityEngine;

namespace KerbinFauna
{
	public sealed partial class FaunaWorld
	{
		internal sealed class Colony
		{
			public double[] x, y, ground; public float[] at;   // spots in the herd's frame, the drawn floor's height there and when it was last looked up
			public float[] shown, back, turn, phase;           // 0..1 of it out of the sand; the time it dares out again; degrees it faces; its place in the sway
			public int next;                                   // whose ground is looked up next
			public int Up { get { int n = 0; foreach (float s in shown) if (s > 0.8f) n++; return n; } }
		}

		const float Dive = 1f, Rise = 0.05f;   // m/s: snapping back, and coming out again
		static int ColonySize(SpeciesDef s) => int.TryParse(s.Model?.Get("colony") ?? "", NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) ? Math.Min(n, 2000) : 0;

		// out of clumps and gaps, none nearer than a third of its length to the next; on ground it can live on
		Colony NewColony(LiveHerd h, int seed)
		{
			int n = ColonySize(h.sp); if (n <= 0) return null;
			var rng = new System.Random(seed); n = (int)(n * (0.6 + 0.4 * rng.NextDouble()));
			var xs = new List<double>(); var ys = new List<double>(); double R = 0.5 * h.sp.Height * Math.Sqrt(n), apart = 0.35 * h.sp.Height; float ox = (float)rng.NextDouble() * 100, oy = (float)rng.NextDouble() * 100;
			for (int k = 0; k < 30 * n && xs.Count < n; k++)
			{
				double r = R * Math.Sqrt(rng.NextDouble()), t = 2 * Math.PI * rng.NextDouble(), x = 1.4 * r * Math.Cos(t), y = 0.8 * r * Math.Sin(t);
				if (rng.NextDouble() > 2.4 * Mathf.PerlinNoise(ox + (float)(x / (0.4 * R)), oy + (float)(y / (0.4 * R))) - 0.6 + 0.4 * (1 - r / R)) continue;
				bool free = true; for (int j = 0; j < xs.Count && free; j++) free = Herd.Dist(xs[j] - x, ys[j] - y) > apart;
				if (free && h.herd.Habitable(x, y)) { xs.Add(x); ys.Add(y); }
			}
			n = xs.Count; var c = new Colony { x = xs.ToArray(), y = ys.ToArray(), ground = new double[n], at = new float[n], shown = new float[n], back = new float[n], turn = new float[n], phase = new float[n] };
			for (int i = 0; i < n; i++) { c.at[i] = float.NegativeInfinity; c.phase[i] = (float)rng.NextDouble(); c.shown[i] = 1f; c.turn[i] = float.NaN; }
			return c;
		}

		static readonly List<KeyValuePair<Vector3d, float>> scares = new List<KeyValuePair<Vector3d, float>>();   // what they hide from: where, and from how far off

		void DrawColony(LiveHerd h, float dt, Camera cam)
		{
			Visual vis = visuals[h.sp]; Colony c = h.colony; int n = c.x.Length;
			if (cam == null || n == 0 || !vis.flips.TryGetValue("idle", out Flip sway) || !vis.flips.TryGetValue("hide", out Flip hide)) return;
			CelestialBody b = h.body; Vector3d o = HerdWorld(h, 0, 0), up = (o - b.position).normalized, mid = AnimalWorld(h, 0);
			double off = (mid - (Vector3d)cam.transform.position).magnitude, reach = Math.Min(FogFar(), 250);   // from above the water: no further than one sees into it
			if (off > reach + 60) return;
			Vector3 east = ((Vector3)(HerdWorld(h, 1, 0) - o)).normalized, north = ((Vector3)(HerdWorld(h, 0, 1) - o)).normalized;
			// the current: along one line, to and fro twice a day; they face it, and stay down while it is strongest
			double tide = 4 * Math.PI * Planetarium.GetUniversalTime() / Math.Max(b.solarDayLength, 1) + h.lon0 * Math.PI / 90, flow = Math.Sin(tide);
			float line = Mathf.Repeat(Catalogue.Seed(h.key) * 0.01f, 360f), face = flow > 0 ? line : line + 180f, most = Mathf.Clamp01((float)(1.6 - 1.25 * Math.Abs(flow) - (h.herd.Awake ? 0 : 1)));
			scares.Clear();
			foreach (Vessel v in FlightGlobals.VesselsLoaded)
				if (v != null && v.mainBody == b && (v.GetWorldPos3D() - mid).magnitude < 120)
				{
					bool still = VelocityOf(v).magnitude < 0.2;   // one that lies still they get used to: only from close by
					scares.Add(new KeyValuePair<Vector3d, float>(v.GetWorldPos3D(), (v.isEVA ? 3.5f : Mathf.Min(25f, 2f + 1.5f * Mathf.Max(v.vesselSize.x, v.vesselSize.z))) * (still ? 0.35f : 1f)));
				}
			foreach (LiveHerd q in herds)
				if (q != h && q.body == b && q.sp.Stats.Medium == Medium.Water && q.school == null && q.sp.Mass > 5)
					for (int i = 0; i < q.herd.A.Length; i++) if (q.herd.A[i].Alive) { Vector3d p = AnimalWorld(q, i); if ((p - mid).magnitude < 60) scares.Add(new KeyValuePair<Vector3d, float>(p, 1.5f + (float)q.sp.Length)); }
			for (int k = 0; k < Math.Min(n, 12); k++)   // the drawn floor changes its detail as the camera nears
			{
				int i = c.next; c.next = (c.next + 1) % n; if (Time.time - c.at[i] < 3f) continue;
				Look(h, c, i);
			}
			float tall = (float)h.sp.Height, travel = 1f / tall; reach *= reach;
			for (int i = 0; i < n; i++)
			{
				if (float.IsNegativeInfinity(c.at[i])) Look(h, c, i);
				Vector3d p = HerdWorld(h, c.x[i], c.y[i]) + up * c.ground[i];
				float own = 1f + 0.5f * (c.phase[i] - 0.5f), want = Mathf.Clamp01(most * (1.2f - 0.4f * c.phase[i])) > 0.35f ? 1f : 0f;
				foreach (var s in scares) if ((s.Key - p).sqrMagnitude < s.Value * s.Value * own * own) c.back[i] = Time.time + 20f + 40f * Mathf.Repeat(c.phase[i] * 7.3f + Time.time * 0.01f, 1f);
				bool scared = Time.time < c.back[i];
				if (scared) want = 0f;
				c.shown[i] = Mathf.MoveTowards(c.shown[i], want, dt * travel * (scared ? Dive : c.shown[i] < 0.15f ? 0.4f * Rise : Rise) * own);   // the head alone first, and slowly
				if (float.IsNaN(c.turn[i])) c.turn[i] = face;
				if (c.shown[i] <= 0.002f) { c.turn[i] = face; continue; }
				c.turn[i] = Mathf.MoveTowardsAngle(c.turn[i], face, 6f * dt * own);
				if (((Vector3)p - cam.transform.position).sqrMagnitude > reach) continue;
				Flip f; int k; float down = 0f;
				if (c.shown[i] >= 0.999f) { f = sway; c.phase[i] = Mathf.Repeat(c.phase[i] + dt * own / Mathf.Max(sway.length * 1.6f, 0.1f), 1f); k = (int)(c.phase[i] * sway.frames.Length) % sway.frames.Length; }
				else { f = hide; float at = (1f - c.shown[i]) * (hide.frames.Length - 1); k = Mathf.Min((int)at, hide.frames.Length - 1); down = (at - k) / (hide.frames.Length - 1) * tall; }
				float size = 0.75f + 0.5f * Mathf.Repeat(i * 0.754f, 1f), yaw = (c.turn[i] + 50f * (Mathf.Repeat(i * 0.618f, 1f) - 0.5f)) * Mathf.Deg2Rad;
				Quaternion rot = Quaternion.LookRotation(east * Mathf.Sin(yaw) + north * Mathf.Cos(yaw), (Vector3)up) * Quaternion.Euler(10f * (Mathf.Repeat(i * 0.337f, 1f) - 0.5f), 0f, 10f * (Mathf.Repeat(i * 0.471f, 1f) - 0.5f));
				float shade = 0.85f + 0.3f * Mathf.Repeat(i * 0.291f, 1f);
				f.draw[k].Add(new Drawn { at = Matrix4x4.TRS((Vector3)p - rot * Vector3.up * down * size, rot, Vector3.one * size), tint = new Vector4(shade, shade, shade * (0.9f + 0.2f * Mathf.Repeat(i * 0.853f, 1f)), 0) });
			}
		}

		static void Look(LiveHerd h, Colony c, int i)
		{
			ToLatLon(h, c.x[i], c.y[i], out double lat, out double lon); c.at[i] = Time.time;
			c.ground[i] = DrawnGround.Sample(h.body, lat, lon, out double g, out _) ? g : h.body.TerrainAltitude(lat, lon, true);
		}

		// its two clips as many still poses, standing with the buried part (MODEL buried, m) under the ground
		static void BakeColony(SpeciesDef s, Visual v, GameObject probe, Animation pa)
		{
			double.TryParse(s.Model.Get("buried") ?? "0", NumberStyles.Float, CultureInfo.InvariantCulture, out double under); Matrix4x4 set = Matrix4x4.identity; bool first = true;
			foreach (string c in new[] { "idle", "hide" })
			{
				AnimationState st = pa[c]; if (st == null) { Debug.LogWarning("[KerbinFauna] " + s.Name + ": a colony's model needs the clips idle and hide"); return; }
				int n = c == "idle" ? 40 : 48; var f = new Flip { length = st.length, frames = new List<DrawPart>[n], draw = new List<Drawn>[n] };
				foreach (AnimationState o in pa) { o.enabled = false; o.weight = 0f; }
				st.enabled = true; st.weight = 1f;
				for (int k = 0; k < n; k++)
				{
					st.normalizedTime = c == "idle" ? (float)k / n : Mathf.Min((float)k / (n - 1), 0.999f); pa.Sample();
					f.frames[k] = Snapshot(probe, v.parts); f.draw[k] = new List<Drawn>();
					if (first)
					{
						// the hole: under the lowest part of the standing worm
						first = false; float low = float.MaxValue; Vector3 sum = Vector3.zero; int m = 0;
						for (int pass = 0; pass < 2; pass++)
							foreach (DrawPart p in f.frames[0]) foreach (Vector3 q in p.mesh.vertices)
							{
								Vector3 w = (v.fix * p.local).MultiplyPoint3x4(q);
								if (pass == 0) low = Mathf.Min(low, w.y); else if (w.y < low + 0.05f * (float)s.Height) { sum += w; m++; }
							}
						set = Matrix4x4.Translate(new Vector3(-sum.x / m, -low - (float)under, -sum.z / m)) * v.fix;
					}
					foreach (DrawPart p in f.frames[k]) p.local = set * p.local;
				}
				st.enabled = false; v.levels[0].flips[c] = f;
			}
		}
	}
}
