using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using KerbinFauna.Logic;
using UnityEngine;

namespace KerbinFauna
{
	// Plants (diet = plant): herds that stand still. They grow wild in their own homes, and where a big herd feeds on their kind (`eats`) a stand
	// of them is on each of its patches (Logic/Patches.cs): eaten down while the herd is there, growing back when it has moved on.
	// Round some of them live animals of their own (`livesAt`), on trails from its foot (Logic/Trails.cs).
	public sealed partial class FaunaWorld
	{
		const double StandNear = 900, GuestNear = 400;   // m from the craft: from there on they are made

		// clumps, none in another; the first in the middle
		static void Plant(LiveHerd h, int seed)
		{
			if (!h.sp.Plant) return;
			var rng = new System.Random(seed); Animal[] a = h.herd.A; double apart = 0.6 * Math.Max(h.sp.Width, h.sp.Length), wide = h.sp.Stats.Spread;
			for (int i = 0; i < a.Length; i++)
			{
				bool ok = false;
				for (int k = 0; k < 20 && !ok; k++)
				{
					double t = 2 * Math.PI * rng.NextDouble(), r = i == 0 ? k * 0.1 * wide : wide * Math.Sqrt(rng.NextDouble()); int by = i > 1 && rng.Next(2) == 0 ? rng.Next(i) : -1;
					a[i].X = by < 0 ? r * Math.Cos(t) : a[by].X + apart * (1.2 + 2 * rng.NextDouble()) * Math.Cos(t); a[i].Y = by < 0 ? r * Math.Sin(t) : a[by].Y + apart * (1.2 + 2 * rng.NextDouble()) * Math.Sin(t);
					ok = h.herd.Habitable(a[i].X, a[i].Y); for (int j = 0; j < i && ok; j++) ok = !a[j].Alive || Herd.Dist(a[j].X - a[i].X, a[j].Y - a[i].Y) > apart;
				}
				a[i].Alive = ok; a[i].Carcass = false; a[i].Speed = 0; a[i].Z = 0; a[i].State = AnimalState.Rest; a[i].Heading = 2 * Math.PI * rng.NextDouble();
			}
		}

		// once a second: the stands of the herds here, and those who live at a plant
		void Stands(CelestialBody b, Vector3d eye)
		{
			double ut = Planetarium.GetUniversalTime(); int made = 0;
			foreach (LiveHerd h in herds.ToArray())
			{
				if (h.body != b) continue;
				if (h.sp.Eats.Count > 0)
					for (int k = 0; k < h.herd.Lawns && made < 3; k++)
					{
						string key = h.key + "/food" + k; if (live.ContainsKey(key) || empty.Contains(key)) continue;
						h.herd.Lawn(k, ut, out double x, out double y, out _); ToLatLon(h, x, y, out double lat, out double lon);
						if ((b.GetWorldSurfacePosition(lat, lon, b.TerrainAltitude(lat, lon, true)) - eye).magnitude > StandNear) continue;
						int seed = Catalogue.Seed(key); var rng = new System.Random(seed);
						SpeciesDef[] kinds = catalogue.Species.Where(p => p.Plant && h.sp.Eats.Contains(Catalogue.Norm(p.Name)) && Density(b, p, lat, lon) > 0).ToArray();
						if (kinds.Length == 0) { empty.Add(key); continue; }
						SpeciesDef s = kinds[rng.Next(kinds.Length)]; if (!visuals.ContainsKey(s)) continue;   // its model comes
						Spawn(b, s, key, lat, lon, rng.Next(s.HerdMin, s.HerdMax + 1), seed); made++;
						LiveHerd q = herds[herds.Count - 1]; q.with = h.key; q.eater = h; q.patch = k;
						var at = new List<double[]>(); for (int i = 0; i < q.herd.A.Length; i++) if (q.herd.A[i].Alive) { FromWorld(h, HerdWorld(q, q.herd.A[i].X, q.herd.A[i].Y), out double px, out double py); at.Add(new[] { px, py }); }
						h.herd.Food[k] = at.ToArray(); h.herd.FoodRadius = Foot(s);
					}
				if (!h.sp.Plant || !h.herd.A[0].Alive || (AnimalWorld(h, 0) - eye).magnitude > GuestNear) continue;
				foreach (SpeciesDef s in catalogue.Species)
				{
					string key = h.key + "/" + s.Name; if (s.LivesAt == null || s.LivesAt != Catalogue.Norm(h.sp.Name) || live.ContainsKey(key) || !visuals.ContainsKey(s) || made >= 3) continue;
					Animal at = h.herd.A[0]; ToLatLon(h, at.X, at.Y, out double lat, out double lon); int seed = Catalogue.Seed(key);
					Spawn(b, s, key, lat, lon, new System.Random(seed).Next(s.HerdMin, s.HerdMax + 1), seed); herds[herds.Count - 1].with = h.key; made++;
				}
			}
		}

		// m from a plant's middle to where its stem ends: what nobody walks through. One wider than high has none: it is all body
		static double Foot(SpeciesDef s) => (s.Height < s.Width ? 0.45 : 0.2) * Math.Min(s.Width, s.Length);

		// how much of a plant still stands, 1: all of it
		internal static float Grown(LiveHerd h, int i)
		{
			if (h.eater == null) return 1f;
			h.eater.herd.Lawn(h.patch, Planetarium.GetUniversalTime(), out _, out _, out double cover);
			return 0.12f + 0.88f * (float)Herd.PlantLeft(cover, Mathf.Repeat(i * 0.618f, 1f));
		}

		// the plane it is bitten off at (Shaders/Creature.shader): what is above isn't drawn
		static Vector4 BittenAt(LiveHerd h, int i, Visual vis, Vector3 foot)
		{
			if (!vis.bitten)
			{
				vis.bitten = true;
				foreach (Level lv in vis.levels) foreach (DrawPart part in lv.parts) foreach (Material m in part.mats) if (m != null) { m.EnableKeyword("_BITTEN"); m.SetFloat("_Cull", 0f); }
			}
			float left = Grown(h, i); Vector3 up = ((Vector3d)foot - h.body.position).normalized;
			return new Vector4(up.x, up.y, up.z, left > 0.99f ? 1e9f : Vector3.Dot(up, foot) + left * (float)h.sp.Height * SizeOf(h, i));
		}

		void Walk(float dt)
		{
			foreach (LiveHerd h in herds)
			{
				if (h.trails == null) continue;
				h.trails.Step(h.herd.A, dt, h.herd.Awake, h.herd.ThreatTimer > 0);
			}
		}

		// the ground they have worn along their trails: a row of dim patches, each to the next point
		static void Tracks(LiveHerd h, Vector3d cam)
		{
			const int n = Trails.Points; const float see = 60f; double away = (SpotWorld(h, 0, 0, h.shownAlt[0]) - cam).magnitude;
			if (away > see + h.trails.Length || !Patches()) return;
			if (h.trackAlt == null) h.trackAlt = Enumerable.Repeat(double.NaN, n * h.trails.Count).ToArray();
			double lat, lon, x, y;
			for (int k = 0; k < 6; k++)   // in turns: the drawn ground changes its detail as the camera comes nearer
			{
				int at = h.trackNext++ % h.trackAlt.Length; h.trails.Track(at / n, at % n, out x, out y); ToLatLon(h, x, y, out lat, out lon);
				h.trackAlt[at] = DrawnGround.Sample(h.body, lat, lon, out double g, out _) ? g : h.body.TerrainAltitude(lat, lon, true);
			}
			float wide = 7f * (float)h.sp.Width; Vector3 up = ((Vector3)(HerdWorld(h, 0, 0) - h.body.position)).normalized;
			for (int k = 0; k < h.trails.Count; k++)
			{
				Vector3d last = Vector3d.zero; bool has = false;
				for (int j = 0; j < n; j++)
				{
					double worn = h.trails.Track(k, j, out x, out y), alt = h.trackAlt[k * n + j]; if (double.IsNaN(alt)) { has = false; continue; }
					Vector3d p = SpotWorld(h, x, y, alt); Vector3 way = (Vector3)(p - last); bool on = has && way.sqrMagnitude > 1e-4f; last = p; has = true; if (!on) continue;
					float clear = 0.24f * (float)worn * h.grow * Mathf.Clamp01(2f - 2f * (float)(p - cam).magnitude / see); if (clear < 0.01f) continue;
					shades.Add(new Drawn { at = Matrix4x4.TRS((Vector3)p - way * 0.5f, Quaternion.LookRotation(way, up), new Vector3(wide, 1f, 2f * way.magnitude)), tint = new Vector4(clear, 0, 0, 0) });
				}
			}
		}

		// the plants near a herd, as things it walks round
		void PlantPosts(LiveHerd h, double cx, double cy, double radius, List<Post> to)
		{
			foreach (LiveHerd q in herds)
				if (q.sp.Plant && q.body == h.body && q.sp.SeaFloor == h.sp.SeaFloor && (HerdWorld(q, 0, 0) - SpotWorld(h, cx, cy, 0)).magnitude < radius + 200)
					for (int i = 0; i < q.herd.A.Length; i++)
					{
						if (!q.herd.A[i].Alive) continue;
						FromWorld(h, HerdWorld(q, q.herd.A[i].X, q.herd.A[i].Y), out double x, out double y);
						if (Herd.Dist(x - cx, y - cy) < radius) to.Add(new Post { X = x, Y = y, R = Foot(q.sp), Height = q.sp.Height, Tree = true });
					}
		}
	}
}
