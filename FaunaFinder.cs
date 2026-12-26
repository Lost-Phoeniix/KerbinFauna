// "Find animals": a window in flight (the paw button in the toolbar) that says where the nearest animals of a kind are, or why there are
// none; shows the way, puts some here to look at, gives a creature of the player's own a home here, and reads changed files again.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using KerbinFauna.Logic;
using KSP.UI.Screens;
using UnityEngine;

namespace KerbinFauna
{
	public sealed partial class FaunaWorld
	{
		// put here by hand to look at: no science, no Bestiary
		static bool Put(LiveHerd h) => h.key != null && h.key.Contains("/put/");

		void SpawnAt(CelestialBody b, SpeciesDef s, string how, Vector3d at, int count)
		{
			Spawn(b, s, b.bodyName + how + s.Name + "/" + herds.Count, b.GetLatitude(at), b.GetLongitude(at), count, herds.Count * 7919 + 13);
			// a new herd stands round its grazing area, which can be hundreds of metres off: put these right at the spot
			Herd h = herds[herds.Count - 1].herd; h.GroupX = h.GroupY = 0; double gap = Math.Max(3, 1.5 * s.Length);
			for (int i = 0; i < h.A.Length; i++) { h.A[i].X = gap * Math.Sqrt(i) * Math.Cos(i * 2.4); h.A[i].Y = gap * Math.Sqrt(i) * Math.Sin(i * 2.4); }
		}

		// Science and Career: an animal not met yet keeps its name to itself (the Bestiary's rule); what can be told from afar is said. One of
		// the player's own, or without a Bestiary: its name
		internal static string Known(SpeciesDef s)
		{
			if (HighLogic.CurrentGame == null || HighLogic.CurrentGame.Mode == Game.Modes.SANDBOX || !FaunaParams.Photography() || Bestiary.Entries.TryGetValue(s.Name, out BestiaryEntry e) && e.Met.Count > 0
				|| s.Model?.Get("home") != null || s.Model?.Get("glb") is string g && !g.StartsWith("KerbinFauna/Models/", StringComparison.OrdinalIgnoreCase)) return s.Title;
			if (BloomSize(s) > 0f) return "Unknown light in the sea";
			bool air = s.Stats.Medium == Medium.Air, sea = s.Stats.Medium == Medium.Water;
			return "Unknown " + (s.Plant ? "plant" : s.Stats.Diet == Diet.Predator ? (air ? "flying " : sea ? "swimming " : "") + "hunter" : air ? "flier" : sea ? "swimmer" : "animal")
				+ (s.Plant ? "" : s.Stats.Activity == Activity.Day ? ", by day" : s.Stats.Activity == Activity.Night ? ", by night" : "") + ", " + Math.Max(s.Length, s.Height).ToString("0.0", CultureInfo.InvariantCulture) + (s.Length < s.Height ? " m high" : s.Plant ? " m across" : " m long");
		}

		// a bloom of glow algae is there for a few days only
		static string Lasts(double over)
		{
			double days = Math.Ceiling((over - Planetarium.GetUniversalTime()) / KSPUtil.dateTimeFormatter.Day);
			return double.IsInfinity(days) ? "" : days < 2 ? " It will be gone within a day." : " It will be there for about " + days.ToString("0") + " more days.";
		}

		// what a number of them is called
		static string Lot(SpeciesDef s) => BloomSize(s) > 0f ? "one bloom" : s.HerdMax == 1 ? "one" : "one " + (s.Plant ? "stand" : s.Stats.Medium == Medium.Air ? "flock" : s.Stats.Medium == Medium.Water ? "school" : "herd");

		static readonly string[] winds = { "north", "north-east", "east", "south-east", "south", "south-west", "west", "north-west" };
		static string Far(double m) => m < 1000 ? (Math.Round(m / 10) * 10).ToString("0") + " m" : (m / 1000).ToString(m < 20000 ? "0.0" : "0", CultureInfo.InvariantCulture) + " km";

		/// <summary>The kind of the nearest animals (null: none near).</summary>
		internal SpeciesDef Nearest()
		{
			Vessel v = FlightGlobals.ActiveVessel; if (v == null) return null;
			return herds.Where(h => h.body == v.mainBody && !h.sp.Plant && h.herd.AliveCount > 0).OrderBy(h => (HerdWorld(h, h.herd.GroupX, h.herd.GroupY) - v.GetWorldPos3D()).sqrMagnitude).FirstOrDefault()?.sp;
		}

		// how far off the nearest of this herd is, and where it stands
		static double Off(LiveHerd h, Vector3d from, out Vector3d at)
		{
			double best = double.MaxValue; at = from;
			if (h.school != null || h.flock != null)
			{
				if (h.flock != null && h.flock.Alive == 0) return best;
				at = (Vector3d)SchoolFrame(h).MultiplyPoint3x4(h.school?.Centre ?? h.flock.Centre); return (at - from).magnitude;
			}
			for (int i = 0; i < h.herd.A.Length; i++)
			{
				if (!h.herd.A[i].Alive) continue;
				Vector3d p = AnimalWorld(h, i); double d = (p - from).magnitude; if (d < best) { best = d; at = p; }
			}
			return best;
		}

		/// <summary>How far off the nearest of each kind near the craft are.</summary>
		internal Dictionary<SpeciesDef, double> Near()
		{
			var near = new Dictionary<SpeciesDef, double>(); Vessel v = FlightGlobals.ActiveVessel; if (v == null) return near;
			foreach (LiveHerd h in herds.Concat(Passing())) if (h.body == v.mainBody) { double d = Off(h, v.GetWorldPos3D(), out _); if (d < double.MaxValue && (!near.TryGetValue(h.sp, out double was) || d < was)) near[h.sp] = d; }
			return near;
		}

		// the animals that count against maxAnimals: without plants and the great gatherings
		int Counted() => herds.Where(h => !h.sp.Plant && !h.key.Contains("/gather/")).Sum(h => h.herd.AliveCount);

		/// <summary>Where the nearest of this kind are, else why none are here. way: the animal, if there is one.</summary>
		internal string Where(SpeciesDef s, out Vector3d? way)
		{
			way = null; Vessel v = FlightGlobals.ActiveVessel; if (v == null) return "";
			CelestialBody b = v.mainBody; double lat = v.latitude, lon = v.longitude;
			if (!faunaOn || player != null && !player.enabled) return "Animals are switched off. Turn them on in KSP's Difficulty Options, page Kerbin Fauna.";
			if (Off(b)) return "Animals are switched off on " + b.displayName.LocalizeRemoveGender() + ".";
			LiveHerd near = null; double best = double.MaxValue; Vector3d vp = v.GetWorldPos3D();
			string Wind(double la, double lo1) => winds[((int)Math.Round(Math.Atan2(Wrap180(lo1 - lon) * Math.Cos(lat * Math.PI / 180), la - lat) / (Math.PI / 4)) + 8) % 8];
			foreach (LiveHerd h in herds.Concat(Passing())) if (h.sp == s && h.body == b) { double d = Off(h, vp, out Vector3d at); if (d < best) { best = d; near = h; way = at; } }
			if (near != null)
			{
				string there = "The nearest " + (near.herd != null && near.herd.AliveCount == 1 ? "one is " : "are ") + Far(best) + " to the " + Wind(b.GetLatitude(way.Value), b.GetLongitude(way.Value));
				if (near.herd == null) return there + ", passing by on their way to the equator.";
				if (near.bloom > 0f) return there + ". The water lights up there at night, where something moves through it." + Lasts(near.over);
				if (near.key.Contains("/gather/")) return there + ", in a great gathering of many herds.";
				if (best < near.herd.S.FleeRadius && FaunaScenario.Tame.Scale(v.id) < 0.6) return there + ". They have got used to your craft.";
				bool asleep = !s.Plant && near.herd.A.Any(a => a.Alive && a.State == AnimalState.Rest) && near.herd.A.All(a => !a.Alive || a.State == AnimalState.Rest);
				return there + (!asleep ? "." : near.herd.Awake ? ", lying down." : s.Stats.Activity == Activity.Day ? ", asleep until it gets light." : ", asleep until the evening.");
			}
			if (!catalogue.CanLiveOn(s, b.bodyName))
			{
				string on = string.Join(", ", FlightGlobals.Bodies.Where(o => catalogue.CanLiveOn(s, o.bodyName)).Select(o => o.displayName.LocalizeRemoveGender()).ToArray());
				return "It doesn't live on " + b.displayName.LocalizeRemoveGender() + ". " + (on.Length > 0 ? "It lives on: " + on + "." : "It lives on no world installed here.");
			}
			// at chosen spots only on this world: the nearest of them; one of a kind is for the player to look for
			List<Habitat> homes = s.Habitats.Where(h => h.Body == b.bodyName || h.Body == null).ToList();
			if (homes.Count > 0 && homes.All(h => h.Spot != null))
			{
				if (s.Unique) return "There is only one, at one place on this world. KerbNet can show it as a \"?\".";
				double[] at = homes.Select(h => h.Spot).OrderBy(p => (b.GetWorldSurfacePosition(p[0], p[1], 0) - vp).sqrMagnitude).First();
				return "It lives at chosen places only. The nearest is " + Toward(v, at[0], at[1], out _, out way) + ".";
			}
			// one that lives at a plant comes out once you are near the plant
			if (s.LivesAt != null && catalogue.Species.Find(p => Catalogue.Norm(p.Name) == Catalogue.Norm(s.LivesAt)) is SpeciesDef plant) return "It lives at the foot of a plant (" + Known(plant) + "). " + Where(plant, out way);
			string why = NotHere(s, v, out bool full);
			return full ? why : why + Elsewhere(s, v, out way);
		}

		// why none of this kind are round the craft. full: there would be, but the game holds no more animals
		string NotHere(SpeciesDef s, Vessel v, out bool full)
		{
			full = false; if (BloomSize(s) > 0f) return "It drifts in near a coast, stays for about " + Blooms.Days.ToString("0") + " days, and later comes back somewhere else.";
			CelestialBody b = v.mainBody; double lat = v.latitude, lon = v.longitude;
			double lo = 0, hi = 0;
			Habitat layer = s.Habitats.FirstOrDefault(h => h.Heights(b.bodyName, out lo, out hi));
			if (layer != null && !Catalogue.LayerWithin(s, b.bodyName, v.altitude, spawnRadius)) return "It lives in the air from " + Far(lo) + " to " + Far(hi) + " up. They are there once you are within " + Far(spawnRadius) + " of that.";
			if (layer == null && v.heightFromTerrain > (FromAbove(s) ? spawnHeight : spawnRadius)) return "You are too high. They are there once you are within " + Far(FromAbove(s) ? spawnHeight : spawnRadius) + " of the ground.";
			double alt = b.TerrainAltitude(lat, lon, true);
			if (layer == null && !Stands(b, s, alt)) return s.SeaFloor ? "It walks on the sea floor, at least 2 m under water." : s.Stats.WaterDepth > 0 ? "It lives at the waterline: go to a beach." : s.Stats.Medium != Medium.Water ? "This is open water, and it lives on land." : "It needs water at least " + Math.Round(s.Stats.SwimDepth + s.Stats.DepthRange + 2) + " m deep.";
			if (s.Stats.WaterDepth > 0) { double la = lat, lo2 = lon; if (!Waterline(b, ref la, ref lo2)) return "It lives at the waterline: go to a beach."; }
			string why = catalogue.Why(s, b.bodyName, ScienceUtil.GetExperimentBiome(b, lat, lon), alt, lat, s.Stats.Medium != Medium.Water && InClearing(b, lat, lon), () => Slope(b, lat, lon), d => SeaWithin(b, lat, lon, d));
			if (why != null) return "Not where you are. " + why;
			double part = Province(b, s, lat, lon);
			if (part < 0.05) return "None live in this part of " + b.displayName.LocalizeRemoveGender() + "'s " + ScienceUtil.GetExperimentBiome(b, lat, lon) + ".";
			int alive = Counted(), most = (int)(maxAnimals * Detailed);
			full = !s.Plant && alive + s.HerdMin > most;
			if (full) return "It lives here, but there are " + alive.ToString("#,0") + " animals round you already. The game keeps " + most.ToString("#,0") + " at most.";
			double every = 1 / Math.Max(1e-6, Math.Min(1, Density(b, s, lat, lon) * part * densityScale * (player?.density ?? 1)));
			return "It lives here, but none are within " + Far(spawnRadius) + ". There is about " + Lot(s) + " in every " + every.ToString(every < 10 ? "0.#" : "#,0", CultureInfo.InvariantCulture) + " km².";
		}

		// The way to the nearest of a kind that is not near. The cells round the craft are asked, ring by ring out to `Rings` km, as they will be
		// when you come, so the herd named is really there; beyond that it is the nearest place fit for it. A little each frame (Look).
		// shortcut: 36 rays out there, a small home between two of them is missed; more rays if a kind with a tiny home is not found.
		sealed class Search { internal SpeciesDef s; internal CelestialBody b; internal double lat, lon, off = double.MaxValue, toLat, toLon, over = double.PositiveInfinity; internal bool herd; internal IEnumerator run; }
		Search looking, found; const double Rings = 40000;

		string Elsewhere(SpeciesDef s, Vessel v, out Vector3d? way)
		{
			way = null; CelestialBody b = v.mainBody; bool Old(Search q) => q == null || q.s != s || q.b != b || Planetarium.GetUniversalTime() > q.over;
			string to = ""; double off = double.MaxValue;
			if (!Old(found) && found.off < double.MaxValue) to = Toward(v, found.toLat, found.toLon, out off, out way);
			if (Old(looking) && (Old(found) || Arc(b, found.lat, found.lon, v.latitude, v.longitude) is double gone && (gone > Math.Max(1000, 0.2 * Math.Min(found.off, 1e5)) || off < 0.6 * spawnRadius && gone > 200)))
			{
				looking = new Search { s = s, b = b, lat = v.latitude, lon = v.longitude }; looking.run = BloomSize(s) > 0f ? SeekBloom(looking) : Seek(looking);
			}
			if (to.Length == 0) return Old(looking) ? "" : " Looking for the nearest ...";
			string lot = Lot(s); lot = lot == "one" ? "one" : lot.Substring(4);
			return (found.herd ? " The nearest " + lot + " is " : " The nearest place for it is about ") + to + "." + Lasts(found.over);
		}

		/// <summary>Goes on with the search, 2 ms a frame.</summary>
		internal void Look()
		{
			if (looking == null) return;
			var clock = System.Diagnostics.Stopwatch.StartNew();
			while (clock.Elapsed.TotalMilliseconds < 2) if (!looking.run.MoveNext()) { found = looking; looking = null; return; }
		}

		IEnumerator Seek(Search q)
		{
			CelestialBody b = q.b; double cellDeg = cellSize / b.Radius * (180 / Math.PI), cos = Math.Max(Math.Cos(q.lat * Math.PI / 180), 0.1);
			int la0 = (int)Math.Floor(q.lat / cellDeg), lo0 = (int)Math.Floor(q.lon / cellDeg), last = (int)(Math.Min(Rings, 0.5 * b.Radius) / cellSize);
			for (int r = Math.Max(1, (int)(spawnRadius / cellSize)); r <= last && q.off > (r - 1) * cellSize; r++)
			{
				int w = (int)Math.Ceiling(r / cos), inner = (int)Math.Ceiling((r - 1) / cos);
				for (int i = -r; i <= r; i++)
					for (int j = -w; j <= w; j++)
					{
						if (Math.Abs(i) < r && j == -inner) { j = inner; continue; }   // the rings before
						int la = la0 + i, lo = lo0 + j; if (Math.Abs(la * cellDeg) > 89) continue;
						string key = b.bodyName + "/" + la.ToString(CultureInfo.InvariantCulture) + "/" + lo.ToString(CultureInfo.InvariantCulture) + "/" + q.s.Name;
						if (empty.Contains(key)) continue;
						if (Rolled(b, q.s, key, la, lo, cellDeg, out double lat, out double lon, out _, out _, out System.Random rng))
						{
							if (Lies(q.s)) { double[] lair = LairOf(b, q.s, key, la, lo, cellDeg, rng, lat, lon); lat = lair[0]; lon = lair[1]; }
							double d = Arc(b, q.lat, q.lon, lat, lon);
							if (d > spawnRadius && d < q.off) { q.off = d; q.toLat = lat; q.toLon = lon; q.herd = true; }   // nearer: it would be there, and isn't
						}
						yield return null;
					}
			}
			if (q.off < double.MaxValue || densityScale * (player?.density ?? 1) <= 0) yield break;
			for (double d = last * cellSize; d < Math.PI * b.Radius; d *= 1.08)
				for (int k = 0; k < 36; k++)
				{
					Vector3d u = b.GetSurfaceNVector(q.lat, q.lon), east = b.GetSurfaceNVector(0, q.lon + 90), north = Vector3d.Exclude(u, b.transform.up).normalized;
					double t = k * Math.PI / 18, a = d / b.Radius; Vector3d at = b.position + b.Radius * (u * Math.Cos(a) + (north * Math.Cos(t) + east * Math.Sin(t)) * Math.Sin(a));
					double lat = b.GetLatitude(at), lon = b.GetLongitude(at);
					if ((q.s.Stats.WaterDepth <= 0 || Waterline(b, ref lat, ref lon)) && Province(b, q.s, lat, lon) > 0 && Density(b, q.s, lat, lon) > 0) { q.off = d; q.toLat = lat; q.toLon = lon; yield break; }
					yield return null;
				}
		}

		// blooms are not by the cell: block by block, ring by ring round the world
		IEnumerator SeekBloom(Search q)
		{
			double deg = bloomBlocks.BlockDeg(q.b.Radius), side = Blooms.Every * 1000, cos = Math.Max(Math.Cos(q.lat * Math.PI / 180), 0.1); int la0 = (int)Math.Floor(q.lat / deg), lo0 = (int)Math.Floor(q.lon / deg);
			for (int r = 0; r * side < Math.PI * q.b.Radius && q.off > (r - 1) * side; r++)
			{
				int w = (int)Math.Ceiling(r / cos), inner = r == 0 ? 0 : (int)Math.Ceiling((r - 1) / cos);
				for (int i = -r; i <= r; i++)
					for (int j = -w; j <= w; j++)
					{
						if (Math.Abs(i) < r && j == -inner && r > 0) { j = inner; continue; }   // the rings before
						if (Math.Abs((la0 + i) * deg) > 89 || Math.Abs(j * deg) > 180) continue;
						if (BloomAt(q.b, q.s, la0 + i, lo0 + j, out _, out double over) is double[] at && Arc(q.b, q.lat, q.lon, at[0], at[1]) is double d && d < q.off) { q.off = d; q.toLat = at[0]; q.toLon = at[1]; q.over = over; q.herd = true; }
						yield return null;
					}
			}
		}

		// along the ground
		static double Arc(CelestialBody b, double la0, double lo0, double la1, double lo1) => b.Radius * Vector3d.Angle(b.GetSurfaceNVector(la0, lo0), b.GetSurfaceNVector(la1, lo1)) * Math.PI / 180;

		// "14.2 km to the south-west". way: the place, or over the horizon the direction to it, that far off
		static string Toward(Vessel v, double lat, double lon, out double off, out Vector3d? way)
		{
			CelestialBody b = v.mainBody; Vector3d u = b.GetSurfaceNVector(v.latitude, v.longitude), to = Vector3d.Exclude(u, b.GetSurfaceNVector(lat, lon)).normalized; off = Arc(b, v.latitude, v.longitude, lat, lon);
			way = off < 20000 ? b.GetWorldSurfacePosition(lat, lon, b.ocean ? Math.Max(0, b.TerrainAltitude(lat, lon, true)) : b.TerrainAltitude(lat, lon, true)) : v.GetWorldPos3D() + to * off;
			double east = Vector3d.Dot(to, b.GetSurfaceNVector(0, v.longitude + 90)), north = Vector3d.Dot(to, Vector3d.Exclude(u, b.transform.up).normalized);
			return Far(off) + " to the " + winds[((int)Math.Round(Math.Atan2(east, north) / (Math.PI / 4)) + 8) % 8];
		}

		/// <summary>How well the animals here know the craft, once it stands still; "" where that says nothing.</summary>
		internal static string Used()
		{
			Vessel v = FlightGlobals.ActiveVessel;
			if (v == null || v.isEVA || !v.LandedOrSplashed || v.situation == Vessel.Situations.PRELAUNCH || Moves(v) || !faunaOn || Off(v.mainBody) || !catalogue.Species.Exists(s => catalogue.CanLiveOn(s, v.mainBody.bodyName))) return "";
			double known = FaunaScenario.Tame.Of(v.id), days = Math.Ceiling(FaunaScenario.Tame.Left(v.id) / KSPUtil.dateTimeFormatter.Day);
			string left = days.ToString("0") + (days == 1 ? " more quiet day here" : " more quiet days here");
			return known >= 1 ? "Your craft: the animals here are used to it." : known < 0.01 ? "Your craft: new to the animals here. After " + left.Replace("more ", "") + " they no longer mind it."
				: "Your craft: the animals here are " + Math.Floor(100 * known).ToString("0") + " % used to it. After " + left + " they no longer mind it.";
		}

		/// <summary>Creatures with a .glb of their own: saved in the editor now, or installed.</summary>
		internal static List<ConfigNode> WithGlb() => edited.Values.Concat(GameDatabase.Instance.GetConfigNodes("FAUNA_SPECIES").Where(n => !edited.ContainsKey(n.GetValue("name") ?? "")))
			.Where(n => !gone.Contains(n.GetValue("name") ?? "") && Home(n) != null && File.Exists(GlbOf(n))).ToList();
		// where a creature of the editor lives in GameData: its .glb, or a variant of ours (no model file of its own) its .cfg
		internal static string Home(ConfigNode n) => OwnGlb(n) ?? n.GetNode("MODEL")?.GetValue("home");
		// the .glb it brings itself, not one of ours (our plants are .glb files too)
		internal static string OwnGlb(ConfigNode n) => n.GetNode("MODEL")?.GetValue("glb") is string g && !g.StartsWith("KerbinFauna/Models/", StringComparison.OrdinalIgnoreCase) ? g : null;
		static string GlbOf(ConfigNode n) => Path.Combine(KSPUtil.ApplicationRootPath, "GameData/" + Home(n));

		// what else the creature's .cfg holds: a file written by hand may have more than one creature
		static ConfigNode Besides(ConfigNode n)
		{
			string cfg = Path.ChangeExtension(GlbOf(n), ".cfg"); var rest = new ConfigNode();
			if (File.Exists(cfg)) foreach (ConfigNode o in (ConfigNode.Load(cfg) ?? throw new IOException("This file can't be read, so it is left as it is: " + cfg)).nodes) if (o.name != "FAUNA_SPECIES" || o.GetValue("name") != n.GetValue("name")) rest.AddNode(o.CreateCopy());
			return rest;
		}

		/// <summary>Writes a creature's .cfg beside its .glb; it counts from now on.</summary>
		static void Keep(ConfigNode n)
		{
			ConfigNode root = Besides(n); root.AddNode(n.CreateCopy()); string cfg = Path.ChangeExtension(GlbOf(n), ".cfg");
			if (!root.Save(cfg, "Made with Kerbin Fauna's creature editor")) throw new IOException("The file could not be written: " + cfg);
			edited[n.GetValue("name")] = n.CreateCopy(); gone.Remove(n.GetValue("name"));
		}

		// the files of the creatures with a .glb, as they are on the disk now, and all animals made anew
		internal string Reload()
		{
			string bad = "";
			foreach (ConfigNode n in WithGlb())
			{
				ConfigNode f = ConfigNode.Load(Path.ChangeExtension(GlbOf(n), ".cfg"))?.GetNodes("FAUNA_SPECIES").FirstOrDefault(x => x.GetValue("name") == n.GetValue("name"));
				if (f == null) bad += " " + n.GetValue("name"); else edited[n.GetValue("name")] = f;
			}
			for (int i = herds.Count - 1; i >= 0; i--) Despawn(i);
			ForgetSwarms(); empty.Clear(); lairs.Clear(); waiting.Clear(); gatherings.Clear(); cellTimer = 0;
			foreach (Visual v in visuals.Values) while (v.pool.Count > 0) { NearModel m = v.pool.Pop(); if (m.go != null) Destroy(m.go); }
			LoadAll(); KerbNetMarks(); frameBody = null;   // the models of this world load again in the background
			return "Read again: " + catalogue.Species.Count + " species." + (bad.Length > 0 ? " These have no .cfg beside their model:" + bad + "." : "") + (catalogue.Warnings.Count > 0 ? "\n" + string.Join("\n", catalogue.Warnings.Take(5).ToArray()) : "");
		}

		[KSPAddon(KSPAddon.Startup.Flight, false)]
		public sealed class Finder : MonoBehaviour
		{
			internal static Finder Instance;
			internal bool open; internal SpeciesDef who; internal string answer = "", said = "", used = "";
			ApplicationLauncherButton button; Texture2D icon; GUIStyle text, row, far; Rect at = new Rect(10f, 60f, 400f, 0f);
			Vector2 scroll; internal Vector3d? way; internal float shown; float asked; bool here = true; double radius = 500; List<SpeciesDef> list; List<ConfigNode> own; Action next;

			// a new player's first look: nothing lives round the pad, so say where to look
			IEnumerator Hello()
			{
				yield return new WaitForSeconds(8f);
				if (HighLogic.CurrentGame?.Mode != Game.Modes.SANDBOX && FlightGlobals.ActiveVessel is Vessel v && v.situation == Vessel.Situations.PRELAUNCH && v.mainBody.isHomeWorld && FaunaParams.Photography() && FaunaWorld.Instance != null && faunaOn && (player == null || player.enabled) && !Bestiary.Entries.Values.Any(e => e.Met.Count > 0))
					ScreenMessages.PostScreenMessage("Kerbin Fauna: no animals live round the launch pad. The paw button in the toolbar shows the way to the nearest.", 10f, ScreenMessageStyle.UPPER_CENTER);
			}

			void Start()
			{
				Instance = this; icon = Paw(); StartCoroutine(Hello());
				GameEvents.onHideUI.Add(Hide); GameEvents.onShowUI.Add(Unhide);   // F2
				GameEvents.onGUIApplicationLauncherReady.Add(AddButton); if (ApplicationLauncher.Ready) AddButton();
			}
			bool hidden; void Hide() => hidden = true; void Unhide() => hidden = false;
			void AddButton() { if (button == null) button = ApplicationLauncher.Instance.AddModApplication(() => { open = true; list = null; }, () => open = false, null, null, null, null, ApplicationLauncher.AppScenes.FLIGHT, icon); }
			void OnDestroy()
			{
				GameEvents.onHideUI.Remove(Hide); GameEvents.onShowUI.Remove(Unhide); GameEvents.onGUIApplicationLauncherReady.Remove(AddButton);
				if (button != null && ApplicationLauncher.Instance != null) ApplicationLauncher.Instance.RemoveModApplication(button);
				InputLockManager.RemoveControlLock("kfFinder"); Destroy(icon); if (Instance == this) Instance = null;
			}

			internal static Texture2D Paw()
			{
				var t = new Texture2D(38, 38, TextureFormat.RGBA32, false); var c = new[] { new Vector3(19, 13, 9), new Vector3(7, 20, 4), new Vector3(14, 29, 4.5f), new Vector3(24, 29, 4.5f), new Vector3(31, 20, 4) };
				for (int y = 0; y < 38; y++) for (int x = 0; x < 38; x++) t.SetPixel(x, y, new Color(1f, 1f, 1f, c.Max(o => Mathf.Clamp01(o.z - new Vector2(x - o.x, (y - o.y) * (o.z > 8 ? 1.3f : 1f)).magnitude + 0.5f))));
				t.Apply(); return t;
			}

			void Update()
			{
				Vector2 mouse = Input.mousePosition / Scale; mouse.y = Screen.height / Scale - mouse.y;   // the wheel scrolls the list, not the camera
				bool over = open && !hidden && at.Contains(mouse); if (over != locked) { locked = over; if (over) InputLockManager.SetControlLock(ControlTypes.CAMERACONTROLS, "kfFinder"); else InputLockManager.RemoveControlLock("kfFinder"); }
				Action now = next; next = null;
				try { if (now != null) { now(); at.height = 0f; } } catch (Exception e) { said = e.Message; Debug.LogWarning("[KerbinFauna] finder: " + e); }
				if (way == null || FlightGlobals.ActiveVessel == null || (way.Value - FlightGlobals.ActiveVessel.GetWorldPos3D()).sqrMagnitude < spawnRadius * spawnRadius) shown -= Time.unscaledDeltaTime;   // a longer way is shown until you are there
				if ((open || shown > 0) && FaunaWorld.Instance != null) FaunaWorld.Instance.Look();
				if (open && who == null && FaunaWorld.Instance != null && FaunaWorld.Instance.Nearest() is SpeciesDef first) Ask(first);   // the first question is "where is one?"
				if ((open || shown > 0) && who != null && FaunaWorld.Instance != null && (asked -= Time.unscaledDeltaTime) < 0) { asked = 1f; string was = answer; answer = FaunaWorld.Instance.Where(who, out way); close = FaunaWorld.Instance.Near(); string knew = used; used = Used(); if (answer != was || used != knew) at.height = 0f; }   // the window shrinks again
			}

			internal void Ask(SpeciesDef s) { who = s; asked = 0f; way = null; answer = said = ""; shown = 0f; own = null; }

			// under the launch pad's mound, or in a house: the animals stand on the land below it
			static bool Built(CelestialBody b, Vector3d at)
			{
				Vector3d up = (at - b.position).normalized; double ground = b.TerrainAltitude(b.GetLatitude(at), b.GetLongitude(at), true);
				return Physics.Raycast(b.position + up * (b.Radius + ground + 300), -(Vector3)up, out RaycastHit hit, 299f, 1 << 15) && hit.collider.GetComponentInParent<PQSCity>() != null;
			}

			/// <summary>A herd of them 40 m ahead of the camera's view (a swimmer where the craft is).</summary>
			internal void PutHere()
			{
				Vessel v = FlightGlobals.ActiveVessel; CelestialBody b = v.mainBody; Vector3d vp = v.GetWorldPos3D(), up = (vp - b.position).normalized;
				Vector3d ahead = Vector3d.Exclude(up, FlightCamera.fetch.mainCamera.transform.forward).normalized, to = vp + ahead * (40 + 4 * who.Length);
				for (int k = 0; k < 10 && Built(b, to); k++) to += ahead * 40;
				if (v.heightFromTerrain > spawnRadius) { said = "Land first: you are too high."; return; }
				if (!Stands(b, who, b.TerrainAltitude(b.GetLatitude(to), b.GetLongitude(to), true))) { said = who.SeaFloor ? "It needs the sea floor there." : who.Stats.WaterDepth > 0 ? "It needs a beach: the water is too deep there." : who.Stats.Medium == Medium.Water ? "It needs deep water there." : "There is only water there."; return; }
				FaunaWorld.Instance.SpawnAt(b, who, "/put/", to, Math.Max(who.HerdMin, Math.Min(who.HerdMax, 5))); asked = 0f;
				said = "Some stand ahead of you now. They go when you leave, and photos of them bring no science.";
			}

			/// <summary>One herd of this creature of the player's own, always here from now on.</summary>
			internal void LiveHere(ConfigNode n)
			{
				Vessel v = FlightGlobals.ActiveVessel; CultureInfo ci = CultureInfo.InvariantCulture; n = n.CreateCopy(); if (who.LivesAt != null) { said = "It lives wherever its plant grows. Find a stand of that instead."; return; }
				if (!Stands(v.mainBody, who, v.mainBody.TerrainAltitude(v.latitude, v.longitude, true))) { said = who.SeaFloor ? "It needs the sea floor." : who.Stats.WaterDepth > 0 ? "It needs a beach." : who.Stats.Medium == Medium.Water ? "It needs deep water." : "It can't live on water."; return; }
				if (who.Unique) { foreach (ConfigNode was in n.GetNodes("HABITAT").Where(o => o.GetValue("body") == v.mainBody.bodyName).ToArray()) n.RemoveNode(was); }   // a single one: it moves here
				ConfigNode h = n.AddNode("HABITAT"); h.AddValue("body", v.mainBody.bodyName); h.AddValue("spot", v.latitude.ToString("F4", ci) + ", " + v.longitude.ToString("F4", ci) + ", " + radius.ToString("0", ci));
				if (!File.Exists(Path.ChangeExtension(GlbOf(n), ".cfg"))) { said = "Its .cfg isn't beside its model: add the spot there yourself."; return; }
				Keep(n); own = null;   // a second spot goes on top of this one
				if (who.Unique) who.Habitats.RemoveAll(o => o.Body == v.mainBody.bodyName);
				who.Habitats.Add(new Habitat { Body = v.mainBody.bodyName, Spot = new[] { Math.Round(v.latitude, 4), Math.Round(v.longitude, 4), radius } }); asked = 0f;
				said = who.Unique ? "Saved. It lives here from now on, once you have been away." : "Saved. A herd of them lives within " + Far(radius) + " of here from now on.";
			}

			// at the frame's end: what this frame draws is drawn by then, and the old models can go
			IEnumerator ReadAgain() { yield return new WaitForEndOfFrame(); string name = who?.Name; said = FaunaWorld.Instance.Reload(); list = null; own = null; who = catalogue.Species.Find(s => s.Name == name); }

			void OnGUI()
			{
				if (FaunaWorld.Instance == null || catalogue == null || hidden || FlightGlobals.currentMainBody == null) return;   // no world: the flight is being left
				float ui = Scale; Matrix4x4 was = GUI.matrix; GUI.skin = CreatureEditor.Shared; GUI.matrix = Matrix4x4.Scale(new Vector3(ui, ui, 1f));
				if (text == null) { text = new GUIStyle(GUI.skin.label) { fontSize = 15, wordWrap = true, stretchWidth = true }; row = new GUIStyle(GUI.skin.button) { alignment = TextAnchor.MiddleLeft }; row.padding.left = 10; far = new GUIStyle(text) { alignment = TextAnchor.MiddleRight }; }
				if (shown > 0 && way != null && FlightGlobals.ActiveVessel != null)
				{
					Vector3 p = FlightCamera.fetch.mainCamera.WorldToScreenPoint(way.Value); bool front = p.z > 0f;
					float x = front ? Mathf.Clamp(p.x / ui, 90f, Screen.width / ui - 90f) : p.x > Screen.width / 2f ? 90f : Screen.width / ui - 90f, y = Mathf.Clamp((Screen.height - p.y) / ui, 80f, Screen.height / ui - 80f);
					string to = Known(who).Split(',')[0] + "  " + Far((way.Value - FlightGlobals.ActiveVessel.GetWorldPos3D()).magnitude) + (front ? "" : ", turn round"); float wide = GUI.skin.box.CalcSize(new GUIContent(to)).x + 12f;
					GUI.Box(new Rect(x - wide / 2f, y - 58f, wide, 26f), to); GUI.DrawTexture(new Rect(x - 12f, y - 30f, 24f, 24f), icon);
				}
				if (open) at = GUILayout.Window(GetInstanceID(), at, Window, "Find animals");
				GUI.matrix = was;
			}

			void Window(int id)
			{
				CelestialBody b = FlightGlobals.currentMainBody;
				if (list == null) close = FaunaWorld.Instance.Near();   // those near you first
				if (list == null || !list.Contains(who) && who != null || Event.current.type == EventType.Layout && b.bodyName + here != listed) { list = catalogue.Species.Where(s => !here || catalogue.CanLiveOn(s, b.bodyName)).OrderBy(s => close.TryGetValue(s, out double d) ? d : double.MaxValue).ThenBy(s => Known(s).StartsWith("Unknown ", StringComparison.Ordinal)).ThenBy(Known).ToList(); listed = b.bodyName + here; }
				GUILayout.Label(close.Count > 0 ? "The nearest come first. Pick one to see where it is." : "None are near you. Pick one to see where it lives.", text);
				here = GUILayout.Toggle(here, " Only those of " + b.displayName.LocalizeRemoveGender());
				scroll = GUILayout.BeginScrollView(scroll, GUILayout.Height(220f));
				foreach (SpeciesDef s in list)
				{
					if (GUILayout.Toggle(who == s, Known(s), row) && who != s) { SpeciesDef pick = s; next = () => Ask(pick); }
					if (close.TryGetValue(s, out double off)) GUI.Label(GUILayoutUtility.GetLastRect(), Far(off) + "  ", far);
				}
				if (list.Count == 0) GUILayout.Label("No animal lives on this world.", text);
				GUILayout.EndScrollView();
				if (who != null)
				{
					GUILayout.Label(Known(who) + ": " + answer, text);
					GUILayout.BeginHorizontal();
					GUI.enabled = way != null; if (GUILayout.Button(shown > 0 ? "Hide the way" : "Show me the way")) shown = shown > 0 ? 0f : 120f; GUI.enabled = true;
					if (FaunaParams.DebugPut() && GUILayout.Button("Put some here")) next = PutHere;   // a debug setting: it skips where they live
					if (FaunaParams.DebugPut() && Migrations(who) != null && GUILayout.Button("Send a migration past")) next = () => said = FaunaWorld.Instance.SendMigration(who) ? "Look up: they come from 400 m off." : "They fly to the equator, and you are there. Try it further north or south.";
					GUILayout.EndHorizontal();
					ConfigNode n = (own ?? (own = WithGlb())).FirstOrDefault(x => x.GetValue("name") == who.Name);
					if (n != null)
					{
						GUILayout.BeginHorizontal(); GUILayout.Label("Its herd roams", text, GUILayout.Width(110f));
						foreach (double r in new[] { 100.0, 500, 2000 }) if (GUILayout.Toggle(radius == r, Far(r), GUI.skin.button)) radius = r;
						GUILayout.EndHorizontal();
						if (GUILayout.Button("Let a herd always live here")) next = () => LiveHere(n);
					}
				}
				if ((own ?? (own = WithGlb())).Count > 0 && GUILayout.Button("Read my animals' files again")) next = () => StartCoroutine(ReadAgain());
				if (used.Length > 0) GUILayout.Label(used, text);
				if (said.Length > 0) GUILayout.Label(said, text);
				GUILayout.BeginHorizontal(); GUILayout.FlexibleSpace(); bool shut = GUILayout.Button("Close", GUILayout.Width(100f)); GUILayout.EndHorizontal();
				if (shut) { open = false; if (button != null) button.SetFalse(false); }
				GUI.DragWindow();
			}
			Dictionary<SpeciesDef, double> close = new Dictionary<SpeciesDef, double>(); string listed; bool locked; static float Scale => Mathf.Clamp(GameSettings.UI_SCALE, 0.8f, 2f);   // as KSP scales its own windows
		}
	}
}
