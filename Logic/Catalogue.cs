// Pure C#: reads species and planet biome maps from config nodes, and answers "who lives here, how densely".
// Third parties add creatures with a FAUNA_SPECIES node and planets with a FAUNA_BIOMES node; no code needed.
using System;
using System.Collections.Generic;
using System.Globalization;

namespace KerbinFauna.Logic
{
	/// <summary>A config node without KSP types (the game side copies ConfigNode into it; tests parse text).</summary>
	public sealed class CfgNode
	{
		public string Name = "";
		public readonly List<KeyValuePair<string, string>> Values = new List<KeyValuePair<string, string>>();
		public readonly List<CfgNode> Nodes = new List<CfgNode>();
		public string Source = "";   // file, for warnings

		public string Get(string key)
		{
			foreach (var kv in Values) if (string.Equals(kv.Key, key, StringComparison.OrdinalIgnoreCase)) return kv.Value;
			return null;
		}
	}

	public enum Diet { Grazer, Predator, Plant }
	public enum Activity { Day, Night, Always }

	public sealed class Habitat
	{
		public HashSet<string> Tags = Names(null), Biomes = Names(null);
		public string Body;   // null = any body that maps its biomes to the tags
		public double Density = 0.1, MinAltitude = -1e9, MaxAltitude = 1e9, MinLatitude = 0, MaxLatitude = 90, MinSlope = 0, MaxSlope = 90;
		public double MaxCoast = double.PositiveInfinity;   // m: only this near the sea
		public bool LaunchSites;   // also at the space centre and the launch sites, which are kept clear otherwise
		public double[] Spot;      // latitude, longitude, radius (m): one herd, always there; null: herds by density wherever the rest fits
		public double MinHeight = double.NaN, MaxHeight = double.NaN;   // a layer of air (m above sea level): it lives up there, over the habitat's places, and never lands
		public double MinPressure = double.NaN, MaxPressure = double.NaN;   // or the layer by how thick the air is (kPa): its heights on each world from HeightOf
		public bool ByPressure => !double.IsNaN(MinPressure) && !double.IsNaN(MaxPressure);
		public bool Layer => ByPressure || !double.IsNaN(MinHeight) && !double.IsNaN(MaxHeight);
		/// <summary>Game side: the height (m above sea level) where a body's air has this pressure (kPa); 0 where it is never that thick,
		/// the top of the air where it is thinner; NaN: a body without air.</summary>
		public static Func<string, double, double> HeightOf;

		/// <summary>The layer's heights on this body (m above sea level); false: no layer here (not a layer, or air never that thick).</summary>
		public bool Heights(string body, out double lo, out double hi)
		{
			if (!ByPressure) { lo = MinHeight; hi = MaxHeight; return Layer; }
			lo = hi = double.NaN;
			if (HeightOf == null) return false;
			lo = HeightOf(body, MaxPressure); hi = HeightOf(body, MinPressure);   // thinner air higher up
			return hi > lo;   // NaN (no air) or the air never as thick as MinPressure: false
		}

		/// <summary>Is this within the spot's radius?</summary>
		public bool Near(double lat, double lon, double bodyRadius)
		{
			const double d = Math.PI / 180;
			double a = Math.Sin((lat - Spot[0]) * d / 2), o = Math.Sin((lon - Spot[1]) * d / 2);
			return 2 * bodyRadius * Math.Asin(Math.Min(1, Math.Sqrt(a * a + Math.Cos(lat * d) * Math.Cos(Spot[0] * d) * o * o))) <= Spot[2];
		}

		internal static HashSet<string> Names(string list)
		{
			var set = new HashSet<string>(StringComparer.Ordinal);
			if (!string.IsNullOrEmpty(list)) foreach (string p in list.Split(',')) { string n = Catalogue.Norm(p); if (n.Length > 0) set.Add(n); }
			return set;
		}
	}

	public sealed class SpeciesDef
	{
		public string Name, Title, About = "";
		public readonly SpeciesStats Stats = new SpeciesStats();
		public readonly List<Habitat> Habitats = new List<Habitat>();
		public HashSet<string> Prey = Habitat.Names(null);   // predators: species names; empty = every grazer
		public int HerdMin = 4, HerdMax = 10, Groups;   // Groups: small groups (2 to 8) some hundred metres round each herd
		public bool Provinces;                          // missing from parts of its biomes, denser in the others (Catalogue.Province)
		public double Mass = 100, RegrowTime = 6 * 21600;   // s until an eaten animal's place is filled again (6 Kerbin days)
		public double Width = 0.8, Height = 1.2, Length = 2;
		public double Science;   // photo science of both halves together (camera and in person); 0: from its rarity and size (Logic/Photo.cs)
		public readonly Dictionary<string, SoundDef> Sounds = new Dictionary<string, SoundDef>(StringComparer.OrdinalIgnoreCase);   // by kind (Logic/Sounds.cs)
		public CfgNode Model;   // MODEL node, read by the game side
		public string Colour = "0.5,0.5,0.5,1";
		public string Behaviour;   // its own behaviour's class (a pack's code), or null
		public double ColourVariation = 1, RareChance = -1;   // its shade differences (times the usual); its herds' chance of a rare one (-1: the game's)
		public bool PushesCraft, RamsBoats;   // a pack's creature may shove craft it walks into / ram boats; none of ours do
		public bool Scavenger;  // a flier that comes down to the dead
		public HashSet<string> Eats = Habitat.Names(null);   // a big herd's own food plants: species names
		public HashSet<string> EatenBy = Habitat.Names(null);   // a plant's own list of who eats it: a pack's plant for our animals, their files untouched
		public string Follows;   // the kind it goes with: half of that kind's herds have one of this kind near by
		public string LivesAt; public int Trails;   // a plant species it lives at, and there only; how many trails it walks from there
		public bool Plant => Stats.Diet == Diet.Plant;
		public Gathering Gathers;   // key gathering: thousands of them in a few places
		public bool Unique;     // one of a kind: one animal at each spot (one per world), never hunted
		public bool SeaFloor;   // a walker (medium land) whose ground is the sea bed: lives under water, hears under water
	}

	public sealed class Catalogue
	{
		public readonly List<SpeciesDef> Species = new List<SpeciesDef>();
		public readonly List<string> Warnings = new List<string>();
		// body -> normalised biome name -> habitat tags
		readonly Dictionary<string, Dictionary<string, HashSet<string>>> biomeTags = new Dictionary<string, Dictionary<string, HashSet<string>>>(StringComparer.OrdinalIgnoreCase);

		public static string Norm(string s) => s == null ? "" : s.Replace(" ", "").Replace("_", "").Trim().ToLowerInvariant();

		static readonly HashSet<string> SpeciesKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
		{
			"name", "title", "description", "diet", "prey", "eats", "eatenBy", "livesAt", "trails", "follows", "activity", "size", "mass", "science", "regrowTime", "herdMin", "herdMax", "groups", "provinces", "duels", "lookout", "young", "scavenger", "gathering", "colour",
			"walkSpeed", "runSpeed", "trotSpeed", "stalkSpeed", "accel", "lateralAccel", "pivotRate", "fleeRadius", "alertRadius",
			"calmAfter", "spread", "range", "rangeSpeed", "endurance", "recovery", "huntRadius", "chaseRadius", "hungerTime", "eatTime", "meal",
			"yawAccel", "vigilance", "cohesion", "escapeUphill", "alertNoise", "fleeNoise",
			"medium", "flight", "flySpeed", "minFlySpeed", "climbRate", "flyHeight", "flightInterval", "swimDepth", "depthRange", "breathes", "waterDepth", "swimSpeed", "draft", "sinks",
			"behaviour",   // a class in a pack's DLL (FaunaBehaviour) that moves it in its own way
			"colourVariation", "rareChance",   // how much its animals differ in shade (1 the usual); its own chance of a rare colouring (0 to 1)
			"pushesCraft", "ramsBoats", "seaFloor", "unique",   // true: a land animal leans on and charges craft in its way / a swimmer may ram a boat
			"author", "licence", "source"   // about the model: for people, not read by the game
		};
		static readonly HashSet<string> HabitatKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
		{ "tags", "body", "biomes", "density", "minAltitude", "maxAltitude", "minLatitude", "maxLatitude", "minSlope", "maxSlope", "maxCoast", "launchSites", "spot", "minHeight", "maxHeight", "minPressure", "maxPressure" };
		static readonly HashSet<string> ModelKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "mu", "glb", "home", "bundle", "asset", "scale", "rotation", "offset", "tint", "lods", "triangles", "hide", "feet", "headBone", "ik", "school", "schoolPixels", "flock", "flockPixels", "colony", "buried", "bloom", "nest", "migrationFlock", "migrationSeason", "migrationHeight", "migrationEvery", "migrationSpacing" };   // school: a swimmer drawn as a GPU school of that many fish (FishSchool); schoolPixels: its levels of detail; flock: a flier drawn as a GPU flock of that many birds (BirdFlock); flockPixels: its levels of detail; migration*: swarms of it flying to the equator in its season (Logic/Migration.cs, FaunaWorld.Migration.cs)
		static readonly HashSet<string> AnimationKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
		{ "idle", "walk", "run", "graze", "rest", "alert", "eat", "fly", "glide", "takeoff", "land", "swim", "stalk", "die", "walkSpeed", "runSpeed", "runPlay", "measure" };
		static readonly HashSet<string> ClipKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "name", "from", "start", "end" };

		/// <param name="disabled">species names switched off in the settings</param>
		public void Load(IEnumerable<CfgNode> speciesNodes, IEnumerable<CfgNode> biomeNodes, IEnumerable<string> disabled)
		{
			foreach (CfgNode n in biomeNodes)
			{
				string body = n.Get("body");
				if (string.IsNullOrEmpty(body)) { Warn(n, "FAUNA_BIOMES without body"); continue; }
				if (!biomeTags.TryGetValue(body, out var map)) biomeTags[body] = map = new Dictionary<string, HashSet<string>>();
				foreach (var kv in n.Values) if (!string.Equals(kv.Key, "body", StringComparison.OrdinalIgnoreCase)) map[Norm(kv.Key)] = Habitat.Names(kv.Value);   // later nodes win
			}
			var off = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			if (disabled != null) foreach (string d in disabled) off.Add(d.Trim());
			var byName = new Dictionary<string, SpeciesDef>(StringComparer.OrdinalIgnoreCase);
			foreach (CfgNode n in speciesNodes)
			{
				SpeciesDef s = Read(n);
				if (s == null || off.Contains(s.Name)) continue;
				if (byName.ContainsKey(s.Name)) { Warn(n, "species '" + s.Name + "' defined twice; the later one is used"); Species.Remove(byName[s.Name]); }
				byName[s.Name] = s; Species.Add(s);
			}
			foreach (SpeciesDef p in Species) if (p.Plant) foreach (SpeciesDef s in Species) if (s.Stats.Diet == Diet.Grazer && p.EatenBy.Contains(Norm(s.Name))) s.Eats.Add(Norm(p.Name));
			foreach (SpeciesDef s in Species)
			{
				foreach (string p in s.Eats) if (!Species.Exists(o => o.Plant && Norm(o.Name) == p)) Warnings.Add("species '" + s.Name + "': plant '" + p + "' is not installed (ignored)");
				if (s.Follows != null && !Species.Exists(o => o != s && Norm(o.Name) == s.Follows)) { Warnings.Add("species '" + s.Name + "': follows '" + s.Follows + "', which is not installed"); s.Follows = null; }
				if (s.LivesAt == null) continue;
				SpeciesDef at = Species.Find(o => o.Plant && Norm(o.Name) == s.LivesAt);
				if (at == null) Warnings.Add("species '" + s.Name + "': lives at '" + s.LivesAt + "', a plant that is not installed: it never spawns");
				s.Habitats.Clear(); if (at != null) s.Habitats.AddRange(at.Habitats);   // where that plant is
			}
			foreach (SpeciesDef s in Species)
				foreach (string p in s.Prey)
				{
					bool found = false;
					foreach (SpeciesDef o in Species) if (Norm(o.Name) == p) found = true;
					if (!found) Warnings.Add("species '" + s.Name + "': prey '" + p + "' is not installed (ignored)");
				}
		}

		SpeciesDef Read(CfgNode n)
		{
			var s = new SpeciesDef { Name = n.Get("name") };
			if (string.IsNullOrEmpty(s.Name)) { Warn(n, "FAUNA_SPECIES without name (skipped)"); return null; }
			foreach (var kv in n.Values) if (!SpeciesKeys.Contains(kv.Key)) Warn(n, s.Name + ": unknown key '" + kv.Key + "'");
			s.Title = n.Get("title") ?? s.Name; s.About = n.Get("description") ?? "";
			SpeciesStats t = s.Stats;
			Enum(n, "diet", ref t.Diet); Enum(n, "activity", ref t.Activity); Enum(n, "medium", ref t.Medium); Enum(n, "flight", ref t.Flight);
			s.Prey = Habitat.Names(n.Get("prey")); s.Eats = Habitat.Names(n.Get("eats")); s.EatenBy = Habitat.Names(n.Get("eatenBy"));
			if (!string.IsNullOrEmpty(n.Get("follows"))) s.Follows = Norm(n.Get("follows"));
			if (!string.IsNullOrEmpty(n.Get("livesAt"))) s.LivesAt = Norm(n.Get("livesAt")); I(n, "trails", ref s.Trails);
			if (s.Plant && t.Medium != Medium.Land) { Warn(n, s.Name + ": a plant stands on the ground or the sea floor (medium = land)"); t.Medium = Medium.Land; }
			if (s.Eats.Count > 0 && t.Diet != Diet.Grazer) { Warn(n, s.Name + ": only a grazer eats plants; eats is ignored"); s.Eats.Clear(); }
			double[] size = Vec(n.Get("size"));
			if (size != null && size.Length == 3) { s.Width = size[0]; s.Height = size[1]; s.Length = size[2]; }
			else if (n.Get("size") != null) Warn(n, s.Name + ": size needs width, height, length");
			t.BodyLength = s.Length; t.BodyWidth = s.Width;
			D(n, "mass", ref s.Mass); t.Mass = s.Mass; D(n, "science", ref s.Science); D(n, "regrowTime", ref s.RegrowTime);
			if (s.Science < 0) { Warn(n, s.Name + ": science below 0, worked out instead"); s.Science = 0; } I(n, "herdMin", ref s.HerdMin); I(n, "herdMax", ref s.HerdMax); I(n, "groups", ref s.Groups); bool.TryParse(n.Get("provinces") ?? "", out s.Provinces); bool.TryParse(n.Get("scavenger") ?? "", out s.Scavenger);
			if (n.Get("gathering") != null && (s.Gathers = Gathering.Parse(n.Get("gathering"))) == null) Warn(n, s.Name + ": gathering needs the least and the most animals (5000 at most) and the km from one to the next; ignored");
			s.Colour = n.Get("colour") ?? s.Colour; s.Behaviour = n.Get("behaviour");
			D(n, "colourVariation", ref s.ColourVariation); D(n, "rareChance", ref s.RareChance);
			if (s.ColourVariation < 0) { Warn(n, s.Name + ": colourVariation below 0, 0 used"); s.ColourVariation = 0; }
			if (n.Get("rareChance") != null && (s.RareChance < 0 || s.RareChance > 1)) { Warn(n, s.Name + ": rareChance is a share from 0 to 1, the game's used"); s.RareChance = -1; }
			bool.TryParse(n.Get("pushesCraft") ?? "", out s.PushesCraft); bool.TryParse(n.Get("ramsBoats") ?? "", out s.RamsBoats);
			bool.TryParse(n.Get("seaFloor") ?? "", out s.SeaFloor); bool.TryParse(n.Get("unique") ?? "", out s.Unique);
			if (s.SeaFloor && t.Medium != Medium.Land) { Warn(n, s.Name + ": seaFloor is for walkers (medium = land); ignored"); s.SeaFloor = false; }
			D(n, "walkSpeed", ref t.WalkSpeed); D(n, "runSpeed", ref t.RunSpeed); D(n, "accel", ref t.Accel);
			D(n, "lateralAccel", ref t.LateralAccel); D(n, "pivotRate", ref t.PivotRate); D(n, "fleeRadius", ref t.FleeRadius);
			t.AlertRadius = t.FleeRadius * 2; D(n, "alertRadius", ref t.AlertRadius);
			t.TrotSpeed = Math.Max(t.WalkSpeed, t.RunSpeed * 0.45); D(n, "trotSpeed", ref t.TrotSpeed);
			t.StalkSpeed = t.WalkSpeed * 0.7; D(n, "stalkSpeed", ref t.StalkSpeed);
			D(n, "calmAfter", ref t.CalmAfter); D(n, "spread", ref t.Spread); D(n, "range", ref t.Range); D(n, "rangeSpeed", ref t.RangeSpeed);
			D(n, "endurance", ref t.Endurance); D(n, "recovery", ref t.Recovery);
			D(n, "yawAccel", ref t.YawAccel); D(n, "vigilance", ref t.Vigilance); D(n, "cohesion", ref t.Cohesion); D(n, "escapeUphill", ref t.EscapeUphill);
			D(n, "alertNoise", ref t.AlertNoise); D(n, "fleeNoise", ref t.FleeNoise);
			D(n, "flySpeed", ref t.FlySpeed); D(n, "minFlySpeed", ref t.MinFlySpeed); D(n, "climbRate", ref t.ClimbRate); D(n, "flyHeight", ref t.FlyHeight); D(n, "flightInterval", ref t.FlightInterval);
			D(n, "swimDepth", ref t.SwimDepth); D(n, "depthRange", ref t.DepthRange); D(n, "breathes", ref t.Breathes);
			if (t.Breathes != 0 && (t.Medium != Medium.Water || t.Breathes < 20)) { Warn(n, s.Name + ": breathes is for swimmers, 20 s or more between two breaths; ignored"); t.Breathes = 0; }
			else if (t.Breathes > 0 && t.SwimDepth / Math.Max(t.ClimbRate, 0.1) > 0.6 * t.Breathes) Warn(n, s.Name + ": breathes is too short a time to come up from swimDepth at its climbRate; it never reaches the surface");
			if (t.Breathes > 0) t.Breach = 0.6 * s.Height;
			bool.TryParse(n.Get("duels") ?? "", out t.Duels); bool.TryParse(n.Get("lookout") ?? "", out t.Lookout);
			if ((t.Duels || t.Lookout) && (t.Medium != Medium.Land || t.Diet != Diet.Grazer || s.SeaFloor)) { Warn(n, s.Name + ": duels and lookout are for grazers on land; ignored"); t.Duels = t.Lookout = false; }
			D(n, "young", ref t.Young); t.Young = Math.Max(0, Math.Min(0.4, t.Young));
			t.Draft = 0.8 * s.Height; D(n, "waterDepth", ref t.WaterDepth); D(n, "swimSpeed", ref t.SwimSpeed); D(n, "draft", ref t.Draft); bool.TryParse(n.Get("sinks") ?? "", out t.Sinks);
			if (t.WaterDepth > 0)
			{
				if (t.Medium != Medium.Land || s.SeaFloor) { Warn(n, s.Name + ": waterDepth is for animals of land and water (medium = land, no seaFloor); ignored"); t.WaterDepth = 0; }
				if (t.SwimSpeed <= 0 || t.Draft <= 0) { Warn(n, s.Name + ": swimSpeed and draft must be > 0"); t.SwimSpeed = Math.Max(t.SwimSpeed, 0.1); t.Draft = Math.Max(t.Draft, 0.05); }
				if (n.Get("climbRate") == null) t.ClimbRate = 0.8;
			}
			if (t.YawAccel <= 0 || t.PivotRate <= 0) Warn(n, s.Name + ": yawAccel and pivotRate must be > 0");
			if (t.Medium == Medium.Air && (t.MinFlySpeed <= 0 || t.FlySpeed < t.MinFlySpeed || t.ClimbRate <= 0)) Warn(n, s.Name + ": a flier needs 0 < minFlySpeed <= flySpeed and climbRate > 0");
			D(n, "huntRadius", ref t.HuntRadius); D(n, "chaseRadius", ref t.ChaseRadius); D(n, "hungerTime", ref t.HungerTime); D(n, "eatTime", ref t.EatTime); D(n, "meal", ref t.Meal);
			if (s.HerdMin < 1 || s.HerdMax < s.HerdMin) { Warn(n, s.Name + ": herdMin/herdMax invalid, using 1/1"); s.HerdMin = s.HerdMax = Math.Max(1, s.HerdMin); }
			if (s.HerdMax > 20000) { Warn(n, s.Name + ": herds of 20,000 are the most"); s.HerdMax = 20000; s.HerdMin = Math.Min(s.HerdMin, 20000); }
			if (t.RunSpeed < t.WalkSpeed || t.Accel <= 0 || t.LateralAccel <= 0) Warn(n, s.Name + ": runSpeed < walkSpeed or accel/lateralAccel <= 0");

			foreach (CfgNode c in n.Nodes)
			{
				if (c.Name == "MODEL")
				{
					s.Model = c;
					if (t.Diet == Diet.Predator && t.Medium == Medium.Air && c.Get("flock") != null) Warn(n, s.Name + ": a huge swarm does not hunt; take flock out of its MODEL");
					foreach (var kv in c.Values) if (!ModelKeys.Contains(kv.Key)) Warn(n, s.Name + " MODEL: unknown key '" + kv.Key + "'");
					foreach (CfgNode a in c.Nodes)
					{
						if (a.Name == "CLIP")
						{
							foreach (var kv in a.Values) if (!ClipKeys.Contains(kv.Key)) Warn(n, s.Name + " CLIP: unknown key '" + kv.Key + "'");
							if (a.Get("name") == null || a.Get("from") == null) Warn(n, s.Name + " CLIP: needs name and from");
							continue;
						}
						if (a.Name != "ANIMATION") { Warn(n, s.Name + " MODEL: unknown node '" + a.Name + "'"); continue; }
						foreach (var kv in a.Values) if (!AnimationKeys.Contains(kv.Key)) Warn(n, s.Name + " ANIMATION: unknown key '" + kv.Key + "'");
					}
					if (c.Get("bloom") == null && c.Get("mu") == null && c.Get("glb") == null && (c.Get("bundle") == null || c.Get("asset") == null)) Warn(n, s.Name + " MODEL: needs glb, or mu, or bundle and asset");
					continue;
				}
				if (c.Name == "SOUND")
				{
					foreach (var kv in c.Values)
					{
						if (!KerbinFauna.Logic.Sounds.Usual.ContainsKey(kv.Key)) { Warn(n, s.Name + " SOUND: unknown key '" + kv.Key + "' (call, alarm, footstep, wings, splash)"); continue; }
						SoundDef d = SoundDef.From(kv.Key, kv.Value, out string wrong);
						if (wrong != null) Warn(n, s.Name + " SOUND " + kv.Key + ": " + wrong);
						if (d != null) s.Sounds[kv.Key] = d;
					}
					continue;
				}
				if (c.Name != "HABITAT") { Warn(n, s.Name + ": unknown node '" + c.Name + "'"); continue; }
				foreach (var kv in c.Values) if (!HabitatKeys.Contains(kv.Key)) Warn(n, s.Name + " HABITAT: unknown key '" + kv.Key + "'");
				var h = new Habitat { Tags = Habitat.Names(c.Get("tags")), Biomes = Habitat.Names(c.Get("biomes")), Body = c.Get("body") };
				D(c, "density", ref h.Density); D(c, "minAltitude", ref h.MinAltitude); D(c, "maxAltitude", ref h.MaxAltitude);
				D(c, "minLatitude", ref h.MinLatitude); D(c, "maxLatitude", ref h.MaxLatitude);
				D(c, "minSlope", ref h.MinSlope); D(c, "maxSlope", ref h.MaxSlope); D(c, "maxCoast", ref h.MaxCoast);
				if (!(h.MaxCoast > 0)) { Warn(n, s.Name + " HABITAT: maxCoast is a distance over 0 m; ignored"); h.MaxCoast = double.PositiveInfinity; }
				bool.TryParse(c.Get("launchSites") ?? "", out h.LaunchSites);
				D(c, "minHeight", ref h.MinHeight); D(c, "maxHeight", ref h.MaxHeight);
				if (double.IsNaN(h.MinHeight) != double.IsNaN(h.MaxHeight) || h.MinHeight > h.MaxHeight) { Warn(n, s.Name + " HABITAT: a layer of air needs minHeight below maxHeight; it lives on the ground there"); h.MinHeight = h.MaxHeight = double.NaN; }
				D(c, "minPressure", ref h.MinPressure); D(c, "maxPressure", ref h.MaxPressure);
				if (double.IsNaN(h.MinPressure) != double.IsNaN(h.MaxPressure) || h.MinPressure >= h.MaxPressure || h.MinPressure < 0) { if (!double.IsNaN(h.MinPressure) || !double.IsNaN(h.MaxPressure)) Warn(n, s.Name + " HABITAT: a layer by pressure needs 0 <= minPressure < maxPressure (kPa); ignored"); h.MinPressure = h.MaxPressure = double.NaN; }
				else if (h.Body == null && h.Tags.Count == 0) Warn(n, s.Name + " HABITAT: a layer by pressure needs tags or a body");
				if (c.Get("spot") != null && ((h.Spot = Vec(c.Get("spot"))) == null || h.Spot.Length != 3 || h.Body == null)) { Warn(n, s.Name + " HABITAT: spot needs a body and latitude, longitude, radius (m); skipped"); continue; }
				if (h.Tags.Count == 0 && h.Body == null) Warn(n, s.Name + " HABITAT: needs tags or body (never matches)");
				s.Habitats.Add(h);
			}
			if (s.Unique)
			{
				s.HerdMin = s.HerdMax = 1;
				if (s.Habitats.RemoveAll(h => h.Spot == null) > 0) Warn(n, s.Name + ": one of a kind (unique) lives only at its spot; its other homes are ignored");
				var worlds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
				if (s.Habitats.RemoveAll(h => !worlds.Add(h.Body)) > 0) Warn(n, s.Name + ": one of a kind (unique) has one spot per world; the first is kept");
				if (s.Habitats.Count == 0) Warn(n, s.Name + ": one of a kind (unique) needs a HABITAT with a body and a spot; it never spawns");
			}
			if (s.Habitats.Count == 0 && s.LivesAt == null) Warn(n, s.Name + ": no HABITAT, it never spawns");
			return s;
		}

		/// <summary>Bodies where at least one habitat of the species can match (a biome map with its tags, or an explicit body).</summary>
		public bool CanLiveOn(SpeciesDef s, string body)
		{
			biomeTags.TryGetValue(body, out var map);
			foreach (Habitat h in s.Habitats)
			{
				if (h.Body != null) { if (string.Equals(h.Body, body, StringComparison.OrdinalIgnoreCase)) return true; continue; }
				if (map != null) foreach (var tags in map.Values) if (tags.Overlaps(h.Tags)) return true;
			}
			return false;
		}

		/// <summary>Dry, loose ground there: runners raise dust. A world without a table of places: all of it.</summary>
		public bool Dusty(string body, string biome) => !biomeTags.TryGetValue(body, out var map) || map.TryGetValue(Norm(biome), out var tags) && (tags.Contains("desert") || tags.Contains("badland"));

		// what keeps a habitat from being this place, the nearest miss last
		enum Miss { World, Place, Latitude, Low, High, Flat, Steep, Inland, LaunchSite, None }

		static Miss Fits(Habitat h, string body, string b, HashSet<string> tags, double altitude, double lat, bool launchSite, Func<double> slope, Func<double, bool> seaWithin = null)
		{
			if (h.Body != null && !string.Equals(h.Body, body, StringComparison.OrdinalIgnoreCase)) return Miss.World;
			if (h.Body != null ? h.Biomes.Count > 0 && !h.Biomes.Contains(b) : tags == null || !tags.Overlaps(h.Tags)) return Miss.Place;
			double hi = double.NaN;
			if (h.Layer && !h.Heights(body, out _, out hi)) return Miss.World;   // by pressure: no air here, or never that thick
			if (lat < h.MinLatitude || lat > h.MaxLatitude) return Miss.Latitude;
			if (altitude < h.MinAltitude) return Miss.Low;
			if (altitude > h.MaxAltitude || h.Layer && altitude > hi) return Miss.High;
			if (slope != null && (h.MinSlope > 0 || h.MaxSlope < 90)) { double d = slope(); if (d < h.MinSlope) return Miss.Flat; if (d > h.MaxSlope) return Miss.Steep; }
			if (seaWithin != null && !double.IsInfinity(h.MaxCoast) && !seaWithin(h.MaxCoast)) return Miss.Inland;
			return launchSite && !h.LaunchSites && !h.Layer ? Miss.LaunchSite : Miss.None;   // the air over the space centre is open
		}

		/// <summary>Why this species has no herds at a place (spots aside), in words for a player; null: it can live there.</summary>
		public string Why(SpeciesDef s, string body, string biome, double altitude, double latitude, bool launchSite, Func<double> slope, Func<double, bool> seaWithin = null)
		{
			string b = Norm(biome); HashSet<string> tags = null;
			if (biomeTags.TryGetValue(body, out var map)) map.TryGetValue(b, out tags);
			Miss best = Miss.World; Habitat near = null;
			foreach (Habitat h in s.Habitats)
			{
				if (h.Spot != null) continue;
				Miss m = Fits(h, body, b, tags, altitude, Math.Abs(latitude), launchSite, slope, seaWithin);
				if (m >= best) { best = m; near = h; }
			}
			if (near == null) return "It only lives at the spots chosen for it.";
			string N(double v) => Math.Round(v).ToString("#,0", CultureInfo.InvariantCulture);
			switch (best)
			{
				case Miss.None: return null;
				case Miss.World: return "It doesn't live on this world.";
				case Miss.Place:
					if (near.Body == null && map == null) return "It lives in these landscapes: " + string.Join(", ", new List<string>(near.Tags).ToArray()) + ". Nobody has said yet where this world has them.";
					return "This is " + biome + ". It lives in " + (near.Body != null ? "these biomes: " : "these landscapes: ") + string.Join(", ", new List<string>(near.Body != null ? near.Biomes : near.Tags).ToArray()) + ".";
				case Miss.Latitude: return "It lives between " + N(near.MinLatitude) + "° and " + N(near.MaxLatitude) + "° from the equator; this is " + N(Math.Abs(latitude)) + "°.";
				case Miss.Low:
					if (altitude < 0) return "The water is too deep here (" + N(-altitude) + " m). It lives where it is at most " + N(-near.MinAltitude) + " m deep.";
					return "The land is too low here (" + N(altitude) + " m). It lives above " + N(near.MinAltitude) + " m.";
				case Miss.High: if (near.Heights(body, out double lo, out double hi) && altitude > hi) return "The land here (" + N(altitude) + " m) reaches above the air it lives in (" + N(lo) + " to " + N(hi) + " m).";
					if (altitude < 0) return "The water is too shallow here (" + N(-altitude) + " m). It lives where it is at least " + N(-near.MaxAltitude) + " m deep.";
					return "The land is too high here (" + N(altitude) + " m). It lives below " + N(near.MaxAltitude) + " m.";
				case Miss.Flat: return "It is too flat here. It lives on slopes over " + N(near.MinSlope) + "°.";
				case Miss.Steep: return "It is too steep here. It lives on slopes under " + N(near.MaxSlope) + "°.";
				case Miss.Inland: return "The sea is too far from here. It lives within " + N(near.MaxCoast) + " m of the sea.";
				default: return "The Space Center and the launch sites are kept clear of animals.";
			}
		}

		/// <summary>Herds per km² of this species at a place (0 = it doesn't live here; its spots don't count). The best matching habitat wins.</summary>
		public double Density(SpeciesDef s, string body, string biome, double altitude, double latitude, bool launchSite = false, Func<double> slope = null) => Density(s, body, biome, altitude, latitude, launchSite, slope, out _);
		/// <summary>The same, and the habitat that won (null: none).</summary>
		public double Density(SpeciesDef s, string body, string biome, double altitude, double latitude, bool launchSite, Func<double> slope, out Habitat won, Func<double, bool> seaWithin = null)
		{
			won = null;
			string b = Norm(biome);
			HashSet<string> tags = null;
			if (biomeTags.TryGetValue(body, out var map)) map.TryGetValue(b, out tags);
			double best = 0, lat = Math.Abs(latitude);
			foreach (Habitat h in s.Habitats)
			{
				if (h.Spot == null && h.Density > best && Fits(h, body, b, tags, altitude, lat, launchSite, slope, seaWithin) == Miss.None) { best = h.Density; won = h; }
			}
			return best;
		}

		/// <summary>How many herds of a species with `provinces` there are at a place against its density: 0 in two fifths of the land (hunters:
		/// a quarter), more in the rest, so the mean stays. Its own slow pattern over the globe, provinces about 45 km wide with edges of some 8 km.</summary>
		public static double Province(SpeciesDef s, double latitude, double longitude, double radius)
		{
			if (!s.Provinces) return 1;
			double la = latitude * Math.PI / 180, lo = longitude * Math.PI / 180, x = radius * Math.Cos(la) * Math.Cos(lo), y = radius * Math.Cos(la) * Math.Sin(lo), z = radius * Math.Sin(la), sum = 0;
			var rng = new Random(Seed(s.Name + "/provinces"));
			const int waves = 8;
			for (int i = 0; i < waves; i++)
			{
				double kz = 2 * rng.NextDouble() - 1, t = 2 * Math.PI * rng.NextDouble(), r = Math.Sqrt(1 - kz * kz), k = 2 * Math.PI / (70000 + 40000 * rng.NextDouble());
				sum += Math.Cos(k * (r * Math.Cos(t) * x + r * Math.Sin(t) * y + kz * z) + 2 * Math.PI * rng.NextDouble());
			}
			bool hunter = s.Stats.Diet == Diet.Predator;
			double u = sum / Math.Sqrt(waves / 2.0) - (hunter ? -0.67 : -0.25);   // spread like a bell curve: under this a quarter or two fifths of it
			u = Math.Max(0, Math.Min(1, u / 0.6 + 0.5));
			return u * u * (3 - 2 * u) / (hunter ? 0.75 : 0.6);
		}

		/// <summary>Does the species live in a layer of air within reach of this height (m above sea level)?</summary>
		public static bool LayerWithin(SpeciesDef s, string body, double altitude, double reach)
		{
			foreach (Habitat h in s.Habitats) if ((h.Body == null || string.Equals(h.Body, body, StringComparison.OrdinalIgnoreCase)) && h.Heights(body, out double lo, out double hi) && altitude >= lo - reach && altitude <= hi + reach) return true;
			return false;
		}

		/// <summary>The hunters living on the body with nothing they eat living there too.</summary>
		public List<string> HuntersWithoutPrey(string body)
		{
			var here = Species.FindAll(s => CanLiveOn(s, body)); var r = new List<string>();
			foreach (SpeciesDef p in here) if (p.Stats.Diet == Diet.Predator && !here.Exists(q => Eats(p, q))) r.Add(p.Name);
			return r;
		}

		/// <summary>The body's biomes no species lives in (by place only: height, latitude and slope not counted; spots aside).</summary>
		public List<string> EmptyBiomes(string body, IEnumerable<string> biomes)
		{
			biomeTags.TryGetValue(body, out var map); var r = new List<string>();
			foreach (string biome in biomes)
			{
				string b = Norm(biome); HashSet<string> tags = null; map?.TryGetValue(b, out tags);
				if (!Species.Exists(s => s.Habitats.Exists(h => h.Spot == null && Fits(h, body, b, tags, 0, 0, false, null) > Miss.Place))) r.Add(biome);
			}
			return r;
		}

		/// <summary>Whether `prey` is on the predator's menu.</summary>
		public static bool Eats(SpeciesDef predator, SpeciesDef prey) =>
			predator.Stats.Diet == Diet.Predator && prey != predator &&
			(predator.Prey.Count == 0 ? prey.Stats.Diet == Diet.Grazer && prey.LivesAt == null && prey.Model?.Get("bloom") == null : predator.Prey.Contains(Norm(prey.Name)));

		/// <summary>Stable seed from a cell key (string.GetHashCode differs between runtimes). FNV-1a.</summary>
		public static int Seed(string key)
		{
			unchecked
			{
				uint h = 2166136261;
				foreach (char c in key) { h ^= c; h *= 16777619; }
				return (int)h;
			}
		}

		void Warn(CfgNode n, string what) => Warnings.Add((n.Source.Length > 0 ? n.Source + ": " : "") + what);

		static void D(CfgNode n, string k, ref double v) { string s = n.Get(k); if (s != null && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double r)) v = r; }
		static void I(CfgNode n, string k, ref int v) { string s = n.Get(k); if (s != null && int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out int r)) v = r; }
		void Enum<T>(CfgNode n, string k, ref T v) where T : struct { string s = n.Get(k); if (s == null) return; if (System.Enum.TryParse(s.Trim(), true, out T r)) v = r; else Warn(n, n.Get("name") + ": " + k + " = " + s + " is not one of " + string.Join(", ", System.Enum.GetNames(typeof(T)))); }

		public static double[] Vec(string s)
		{
			if (string.IsNullOrEmpty(s)) return null;
			string[] p = s.Split(',');
			var r = new double[p.Length];
			for (int i = 0; i < p.Length; i++) if (!double.TryParse(p[i].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out r[i])) return null;
			return r;
		}
	}
}
