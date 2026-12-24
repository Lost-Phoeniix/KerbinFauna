// Migrations in game (Logic/Migration.cs). In a migrant's season, with the camera low over a body it lives on, a swarm passes now and
// then: a few flocks one behind the other on their way to the equator, the track a few hundred metres to one side of the camera or
// over it. A flock far off is a point moving at cruise along the swarm's bearing; within Migration.MakeAt of the camera it becomes a
// GPU flock (in the air, Travel along the bearing, its own frame where it was made), a point again past Migration.DropAt; the swarm
// is forgotten when all its flocks are past Migration.ForgetAt.
using System;
using System.Collections.Generic;
using System.Globalization;
using KerbinFauna.Logic;
using UnityEngine;

namespace KerbinFauna
{
	public sealed partial class FaunaWorld
	{
		sealed class Migrant { public double lat, lon; public LiveHerd frame; public BirdFlock flock; }   // one flock of a swarm
		sealed class Swarm { public SpeciesDef sp; public MigrationDef def; public CelestialBody body; public double bearing; public Migrant[] flocks; public string put = ""; }

		readonly List<Swarm> swarms = new List<Swarm>();
		readonly Dictionary<SpeciesDef, double> nextSwarm = new Dictionary<SpeciesDef, double>();
		static readonly Dictionary<SpeciesDef, MigrationDef> migrationDefs = new Dictionary<SpeciesDef, MigrationDef>();
		readonly System.Random swarmRng = new System.Random();

		internal static MigrationDef Migrations(SpeciesDef s)
		{
			if (!migrationDefs.TryGetValue(s, out MigrationDef m)) migrationDefs[s] = m = s.Stats.Medium == Medium.Air ? MigrationDef.From(s.Model, s.Width) : null;
			return m;
		}

		void Migrate(float dt)
		{
			CelestialBody b = place.mainBody;
			Camera cam = FlightCamera.fetch != null ? FlightCamera.fetch.mainCamera : null;
			Vector3d eye = cam != null ? (Vector3d)cam.transform.position : place.At;
			double ut = Planetarium.GetUniversalTime();
			if (b.GetAltitude(eye) < 5000)
				foreach (SpeciesDef s in catalogue.Species)
				{
					MigrationDef m = Migrations(s);
					if (m == null || visuals.TryGetValue(s, out Visual vis) && vis.noSwarm != null || !catalogue.CanLiveOn(s, b.bodyName) || swarms.Exists(w => w.sp == s)) continue;
					if (!Migration.InSeason(ut, KSPUtil.dateTimeFormatter.Year, m.SeasonFrom, m.SeasonTo)) continue;
					if (!nextSwarm.TryGetValue(s, out double next)) nextSwarm[s] = next = ut + m.Every * swarmRng.NextDouble();
					if (ut < next) continue;
					nextSwarm[s] = ut + m.Every * (0.5 + swarmRng.NextDouble());
					Spawn(s, b, b.GetLatitude(eye), b.GetLongitude(eye), Migration.MakeAt + 300, (swarmRng.NextDouble() * 2 - 1) * 600);
				}
			for (int k = swarms.Count - 1; k >= 0; k--)
			{
				Swarm w = swarms[k];
				bool near = false;
				foreach (Migrant g in w.flocks) near |= Fly(w, g, dt, cam, eye);
				if (!near || w.body != b) { foreach (Migrant g in w.flocks) g.flock?.Dispose(); swarms.RemoveAt(k); Debug.Log("[KerbinFauna] " + w.sp.Name + " swarm gone by"); }
			}
		}

		// "Send a migration past" (the same debug setting as "Put some here"): in any season, from 400 m off. False: at the equator they have arrived
		internal bool SendMigration(SpeciesDef s)
		{
			ForgetSwarms();
			if (place == null) return false;
			Vector3d at = place.At; CelestialBody b = place.mainBody;
			Spawn(s, b, b.GetLatitude(at), b.GetLongitude(at), 400, 150);
			foreach (Swarm w in swarms) w.put = "/put/";   // photos of them bring nothing
			return swarms.Count > 0;
		}

		void ForgetSwarms() { foreach (Swarm w in swarms) foreach (Migrant g in w.flocks) g.flock?.Dispose(); swarms.Clear(); }

		// a swarm whose track passes `side` m beside (lat, lon) (+: to the right looking along it), its first flock `ahead` m before
		// that point, the others Gap behind each other; none where they have arrived (near the equator)
		void Spawn(SpeciesDef s, CelestialBody b, double lat, double lon, double ahead, double side)
		{
			MigrationDef m = Migrations(s);
			double bearing = Migration.Bearing(lat, (swarmRng.NextDouble() * 2 - 1) * 0.4);
			if (m == null || double.IsNaN(bearing)) return;
			var w = new Swarm { sp = s, def = m, body = b, bearing = bearing, flocks = new Migrant[m.Flocks] };
			for (int i = 0; i < m.Flocks; i++)
			{
				double la = lat, lo = lon;
				Migration.Step(ref la, ref lo, bearing + Math.PI / 2, side + (swarmRng.NextDouble() * 2 - 1) * 80, b.Radius);
				Migration.Step(ref la, ref lo, bearing + Math.PI, ahead + i * m.Gap, b.Radius);
				w.flocks[i] = new Migrant { lat = la, lon = lo };
			}
			swarms.Add(w);
			Debug.Log("[KerbinFauna] " + s.Name + " swarm on its way to the equator: " + m.Flocks + " flocks of " + m.Birds + ", bearing " + (bearing * 180 / Math.PI).ToString("F0", CultureInfo.InvariantCulture) + " deg, passing " + side.ToString("F0", CultureInfo.InvariantCulture) + " m to the side, first " + ahead.ToString("F0", CultureInfo.InvariantCulture) + " m off");
		}

		// one flock of a swarm, a frame: a point stepped along it, made a GPU flock near the camera, a point again once past.
		// False: far gone (or not yet near)
		bool Fly(Swarm w, Migrant g, float dt, Camera cam, Vector3d eye)
		{
			CelestialBody b = w.body;
			if (g.flock == null)
			{
				Migration.Step(ref g.lat, ref g.lon, w.bearing, w.sp.Stats.FlySpeed * dt, b.Radius);
				double d = (b.GetWorldSurfacePosition(g.lat, g.lon, b.GetAltitude(eye)) - eye).magnitude;
				// at the height it will fly: judged by the ground distance alone, one far below the camera was made and dropped every other frame
				if (d < Migration.MakeAt && (b.GetWorldSurfacePosition(g.lat, g.lon, Math.Max(0, b.TerrainAltitude(g.lat, g.lon)) + w.def.Height) - eye).magnitude < Migration.MakeAt) Make(w, g);
				return d < Migration.ForgetAt;
			}
			Matrix4x4 toWorld = SchoolFrame(g.frame);
			Vector3d c = toWorld.MultiplyPoint3x4(g.flock.Centre);
			if ((c - eye).magnitude > Migration.DropAt)
			{
				g.lat = b.GetLatitude(c); g.lon = b.GetLongitude(c);
				g.flock.Dispose(); g.flock = g.frame.flock = null;
				return true;
			}
			g.flock.Advance(dt, flockThreats, CraftThreats(g.flock, b, toWorld.inverse, 1e5f, true));
			SunFor(g.flock, toWorld);
			if (cam != null) g.flock.Draw(toWorld, cam, (float)Math.Min(FogFar(), Math.Max(1000, 1400 * w.sp.Width)), drawLayer);   // a 0.7 m wingspan is under a pixel past 800 m
			return true;
		}

		void Make(Swarm w, Migrant g)
		{
			g.frame = new LiveHerd { sp = w.sp, body = w.body, lat0 = g.lat, lon0 = g.lon, key = w.sp.Name + " migrant" + w.put };
			BirdFlock f = NewFlock(g.frame, swarmRng.Next(), w.def.Birds);
			if (f == null) return;   // no compute shaders: it stays a point, unseen
			var along = new Vector2((float)Math.Sin(w.bearing), (float)Math.Cos(w.bearing));   // frame x east, y north
			f.Travel = along; f.Spacing = (float)w.def.Spacing; f.FlyHeight = (float)w.def.Height; f.ModeLeft = float.MaxValue; f.HomeRadius = 200;
			// its ground: the way ahead while it is near, from here to past the camera.
			// shortcut: nodes about 180 m apart (hills between them smoothed under a 40 m floor), regrid as it flies if birds meet a hillside
			f.Regrid(1600, along * 2000);
			g.flock = g.frame.flock = f;
		}
	}
}
