// The creature editor's Home tab: where a creature lives. Places any world may have (tags), worlds and biomes by name, each with its
// own numbers, and single spots; a HABITAT node each. The map shows where that is. And for planet makers: what each biome is like.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using KerbinFauna.Logic;
using UnityEngine;

namespace KerbinFauna
{
	public sealed partial class FaunaWorld
	{
		public sealed partial class CreatureEditor
		{
			static List<CelestialBody> Worlds() => PSystemManager.Instance != null && PSystemManager.Instance.localBodies != null ? PSystemManager.Instance.localBodies : new List<CelestialBody>();
			static string Called(CelestialBody b) => b.displayName.LocalizeRemoveGender();
			internal string looking;   // the world that is open in the list, and on the map
			Catalogue known;           // this creature and every world's places

			static string About(CelestialBody b)
			{
				if (!b.hasSolidSurface) return b.atmosphere ? "no ground: fliers live in its air" : "no ground";
				string air = !b.atmosphere ? "no air" : (b.atmospherePressureSeaLevel / 101.325).ToString("0.##") + " atm" + (b.atmosphereContainsOxygen ? "" : ", no oxygen");
				return air + (b.ocean ? ", ocean" : "") + ", " + b.GeeASL.ToString("0.##") + " g";
			}

			ConfigNode HomeOn(CelestialBody b) => node.GetNodes("HABITAT").FirstOrDefault(n => n.GetValue("body") == b.bodyName && !n.HasValue("spot"));
			List<ConfigNode> SpotsOn(CelestialBody b) => node.GetNodes("HABITAT").Where(n => n.GetValue("body") == b.bodyName && n.HasValue("spot")).ToList();

			// a new world starts with the first home's numbers
			internal ConfigNode Settle(CelestialBody b)
			{
				ConfigNode like = node.GetNode("HABITAT"), h = node.AddNode("HABITAT"); h.AddValue("body", b.bodyName); h.AddValue("density", like?.GetValue("density") ?? "0.1");
				if (like != null) foreach (string k in b.hasSolidSurface ? new[] { "minAltitude", "maxAltitude", "minLatitude", "maxLatitude", "minSlope", "maxSlope" } : new[] { "minLatitude", "maxLatitude" }) if (like.HasValue(k)) h.SetValue(k, like.GetValue(k), true);   // no ground: no ground limits
				if (!b.hasSolidSurface) AirLayer(h, b, true);   // no ground: only the air
				return h;
			}

			// a layer of air (minHeight, maxHeight: m above sea level) a flier lives in, never landing; it starts a fifth to a third up the air
			static float Top(CelestialBody b) => b.atmosphere ? (float)b.atmosphereDepth : 20000f;   // the sliders' top: the air's, or 20 km over an airless world
			internal static void AirLayer(ConfigNode h, CelestialBody b, bool on)
			{
				if (!on) { foreach (string k in new[] { "minHeight", "maxHeight", "minPressure", "maxPressure" }) h.RemoveValue(k); return; }
				h.SetValue("minHeight", N(Mathf.Round(Top(b) * 0.2f / 100f) * 100f), true); h.SetValue("maxHeight", N(Mathf.Round(Top(b) * 0.3f / 100f) * 100f), true);
			}

			// the same layer by how thick its air is (kPa), or back to heights: the pressures at its heights on this world, and back
			internal static void Thick(ConfigNode h, CelestialBody b, bool on)
			{
				if (on && b.atmosphere)
				{
					h.SetValue("minPressure", N((float)b.GetPressure(F(h, "maxHeight", Top(b) * 0.3f))), true); h.SetValue("maxPressure", N((float)b.GetPressure(F(h, "minHeight", Top(b) * 0.2f))), true);
					h.RemoveValue("minHeight"); h.RemoveValue("maxHeight");
				}
				else if (!on && h.HasValue("minPressure"))
				{
					h.SetValue("minHeight", N(Mathf.Round((float)AirHeight(b.bodyName, F(h, "maxPressure", 50f)))), true); h.SetValue("maxHeight", N(Mathf.Round((float)AirHeight(b.bodyName, F(h, "minPressure", 20f)))), true);
					h.RemoveValue("minPressure"); h.RemoveValue("maxPressure");
				}
			}

			// the layer's heights on this world (m above sea level): its own, or where the air is as thick as it says
			static void LayerOn(ConfigNode h, CelestialBody b, out float lo, out float hi)
			{
				if (!h.HasValue("minPressure")) { lo = F(h, "minHeight", 0f); hi = F(h, "maxHeight", 0f); return; }
				double a = AirHeight(b.bodyName, F(h, "maxPressure", 0f)), c = AirHeight(b.bodyName, F(h, "minPressure", 0f));
				lo = double.IsNaN(a) ? 0f : (float)a; hi = double.IsNaN(c) ? 0f : (float)c;
			}

			internal void Spot(CelestialBody b, double lat, double lon)
			{
				CultureInfo ci = CultureInfo.InvariantCulture;
				ConfigNode h = node.AddNode("HABITAT"); h.AddValue("body", b.bodyName); h.AddValue("spot", lat.ToString("0.####", ci) + ", " + lon.ToString("0.####", ci) + ", 500");
			}

			// the worlds it lives on (livesOn, worlds), and those where it would, but no place on their map fits its limits (noRoom)
			void Homes()
			{
				livesOn.Clear(); noRoom.Clear();
				foreach (CelestialBody b in Worlds())
					if (known.CanLiveOn(def, b.bodyName) && (!Wet || b.ocean) && def.Habitats.Exists(h => (b.hasSolidSurface || h.Layer) && (h.Body == null ? Creator.HomeFits(h.Tags, Wet, h.Layer) : h.Body == b.bodyName))) (Room(b) ? livesOn : noRoom).Add(b.bodyName);
				worlds = string.Join(", ", Worlds().Where(b => livesOn.Contains(b.bodyName)).Select(Called).ToArray());
			}
			bool Room(CelestialBody b)
			{
				if (!b.hasSolidSurface || def.Habitats.Exists(h => h.Spot != null && h.Body == b.bodyName && Stands(b, def, b.TerrainAltitude(h.Spot[0], h.Spot[1], true)))) return true;
				if (def.Habitats.TrueForAll(h => h.Spot != null)) return false;
				return !grounds.TryGetValue(b.bodyName, out Relief g) || Enumerable.Range(0, g.alt.Length).Any(i => Here(b, g, i));   // not read yet: taken as true until then
			}

			// what is in the way where nothing fits
			string Cramped()
			{
				string on = string.Join(", ", Worlds().Where(b => noRoom.Contains(b.bodyName)).Select(Called).ToArray());
				if (def.Habitats.TrueForAll(h => h.Spot != null)) return "Its spot on " + on + " is " + (Wet ? "not under water deep enough for it" : "in the sea") + ". Click the map to choose another.";
				return "No place on " + on + " fits its limits. " + (node.GetValue("medium") == "water" ? "Choose other parts of the world or latitudes, or a smaller depth under Behaviour." : "Widen its heights or latitudes, or choose other parts of the world.");
			}

			void HomeTab()
			{
				bool air = node.GetValue("medium") == "air", water = node.GetValue("medium") == "water", one = node.GetValue("unique") == "true";
				if (Nesting) { GUILayout.Label("It lives wherever " + TitleOf(node.GetValue("livesAt")) + " grows" + (worlds.Length > 0 ? ": " + worlds : "") + ". There is nothing to choose here. To give it a home of its own, take that plant off under Behaviour.", good); return; }
				ConfigNode any = node.GetNodes("HABITAT").FirstOrDefault(n => !n.HasValue("body")), t = any ?? new ConfigNode("HABITAT"); HashSet<string> noted = Noted();
				GUILayout.Label(worlds.Length > 0 ? "It lives on: " + worlds : noRoom.Count > 0 ? Cramped() : (one || node.GetNode("HABITAT") == null ? "It has no home yet. " : "It can't live in this home. ") + (one ? "Click the map to give it its spot." : Wet ? "Choose \"ocean\" below, or tick a world with an ocean." : "Choose a landscape below, or tick a world."), worlds.Length > 0 ? good : warn);
				CelestialBody shown = Worlds().FirstOrDefault(b => b.bodyName == looking) ?? Worlds().FirstOrDefault(b => livesOn.Contains(b.bodyName) && b.hasSolidSurface) ?? Worlds().FirstOrDefault(b => b.isHomeWorld);
				if (shown != null) Map(shown);
				if (shown != null && looking == shown.bodyName) WorldPart(shown, one, water);
				if (!one)
				{
					Head("Landscapes");
					GUILayout.Label("It lives in these landscapes on every world that has them. Now that is: " + string.Join(", ", Nodes("FAUNA_BIOMES").Select(n => n.Get("body")).Distinct().ToArray()) + ". No world you have installed has the grey ones.", small);
					string[] kinds = Kinds(Listed(t, "tags")); Color was = GUI.backgroundColor; if (Time.unscaledTime < lit) GUI.backgroundColor = Color.Lerp(was, new Color(1f, 0.65f, 0.15f), 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * 8f));
					for (int i = 0; i < kinds.Length; i += 4)
					{
						GUILayout.BeginHorizontal();
						for (int k = i; k < i + 4 && k < kinds.Length; k++) { GUI.enabled = noted.Contains(kinds[k]) || Listed(t, "tags").Contains(kinds[k]); Tick(t, "tags", kinds[k], kinds[k], true, GUILayout.Width(101)); }
						GUI.enabled = true; GUILayout.EndHorizontal();
					}
					GUI.backgroundColor = was;
					if (any == null && t.HasValue("tags")) next = () => { t.SetValue("density", node.GetNode("HABITAT")?.GetValue("density") ?? "0.1", true); node.AddNode(t); };
					else if (any != null && !t.HasValue("tags")) next = () => node.RemoveNode(t);
					List<string> on = Listed(t, "tags");
					if (on.Count > 0 && !Creator.HomeFits(on, Wet, t.HasValue("minHeight") || t.HasValue("minPressure"))) GUILayout.Label(Wet ? "It lives in water, so it needs \"ocean\"." : "It can't live in the ocean: only swimmers and sea-floor walkers can.", warn);
					if (any != null && on.Count > 0) Numbers(any, water, Worlds().FirstOrDefault(w => w.isHomeWorld));
				}

				Head("Worlds");
				GUILayout.Label(one ? "One spot on each world you like: press \"Show\", then click the map." : "Tick a world to let it live there whatever its landscapes are. \"Show\" opens its map and settings.", small);
				foreach (CelestialBody b in Worlds().Where(w => !w.isStar))   // a sun: nothing lives in it
				{
					ConfigNode own = HomeOn(b); List<ConfigNode> spots = SpotsOn(b); bool lives = own != null || spots.Count > 0, open = looking == b.bodyName;
					GUILayout.BeginHorizontal();
					GUI.enabled = b.hasSolidSurface || air || lives;   // no ground: fliers only, in its air
					bool byLand = !lives && livesOn.Contains(b.bodyName), usable = GUI.enabled, ticked = lives;   // byLand: its landscapes are there, so the lamp is lit; a home of its own is under "Show"
					GUI.enabled = usable && !byLand;
					if (one) GUILayout.Label(Called(b), GUILayout.Width(120)); else ticked = GUILayout.Toggle(lives || byLand, " " + Called(b), GUILayout.Width(120)) && !byLand;
					GUI.enabled = usable;
					if (ticked != lives) next = () => { if (!ticked) { if (own != null) node.RemoveNode(own); foreach (ConfigNode s in spots) node.RemoveNode(s); } else Settle(b); };
					bool full = noRoom.Contains(b.bodyName); GUILayout.Label(full ? "no place there fits its limits" : byLand ? "lives here by its landscapes" : one && lives ? "its spot is set" : About(b), full ? warn : small);
					if (GUILayout.Button(open ? "Hide" : "Show", quiet, GUILayout.Width(52))) next = () => { looking = open ? null : b.bodyName; if (!open) scroll.y = 0f; };
					GUI.enabled = true;
					GUILayout.EndHorizontal();
					if (lives && air && !b.atmosphere) GUILayout.Label(Called(b) + " has no air to fly in. It will fly there all the same.", warn);
					if (lives && Wet && !b.ocean) GUILayout.Label(Called(b) + " has no ocean: it will never show up there.", warn);
				}
				Head("For planet makers");
				if (!one && Fold("word", "Add a landscape of your own"))
				{
					GUILayout.Label("A word of your own, such as \"lagoon\". The animal then lives wherever a planet pack uses that word.", small);
					if (OwnWord("Landscape") is string mine) next = () => { List<string> l = Listed(t, "tags"); if (!l.Contains(mine)) l.Add(mine); t.SetValue("tags", string.Join(", ", l.ToArray()), true); };
				}
				if (Fold("places", "The landscapes of a world")) PlacesPart();
			}

			// the open world's own settings, right under its map
			void WorldPart(CelestialBody b, bool one, bool water)
			{
				ConfigNode own = HomeOn(b); List<ConfigNode> spots = SpotsOn(b);
				Head("On " + Called(b));
				if (own != null)
				{
					if (b.BiomeMap != null)
					{
						GUILayout.Label("In these parts of " + Called(b) + ". Choose none for everywhere:", small);
						string[] all = b.BiomeMap.Attributes.Select(a => a.name).Distinct().ToArray();
						for (int i = 0; i < all.Length; i += 3) { GUILayout.BeginHorizontal(); foreach (string name in all.Skip(i).Take(3)) Tick(own, "biomes", name, name, true, GUILayout.Width(136)); GUILayout.EndHorizontal(); }
						if (GUILayout.Button("Choose all", quiet)) next = () => own.SetValue("biomes", string.Join(", ", all), true);
					}
					Numbers(own, water, b);
					if (spots.Count > 0 && GUILayout.Button("Only at the spots below", quiet)) next = () => node.RemoveNode(own);
				}
				else if (!one && (b.hasSolidSurface || node.GetValue("medium") == "air") && GUILayout.Button("Let it live all over " + Called(b), quiet)) next = () => Settle(b);
				if (b.hasSolidSurface) GUILayout.Label(one ? "Its spot: click the map above." : "Spots: a " + Crowd + " that is always at the same place. Click the map above to add one.", small);
				foreach (ConfigNode s in spots)
				{
					double[] v = Catalogue.Vec(s.GetValue("spot")); if (v == null || v.Length != 3) continue;
					float la = (float)v[0], lo = (float)v[1], r = (float)v[2]; bool moved = Slide("Latitude", ref la, -90f, 90f, "°"); moved |= Slide("Longitude", ref lo, -180f, 180f, "°"); moved |= Slide("Roams within", ref r, 50f, 5000f, " m", true);
					if (moved) s.SetValue("spot", la.ToString("0.####", CultureInfo.InvariantCulture) + ", " + lo.ToString("0.####", CultureInfo.InvariantCulture) + ", " + N(r));
					if (GUILayout.Button("Remove this spot", quiet)) next = () => node.RemoveNode(s);
				}
			}

			// b: the world the numbers are for (the home world for "every world that has")
			void Numbers(ConfigNode h, bool water, CelestialBody b)
			{
				bool high = h.HasValue("minHeight") || h.HasValue("minPressure"), thick = h.HasValue("minPressure");
				if (node.GetValue("medium") == "air" && b != null)
				{
					if (b.hasSolidSurface && Switch("High up in the air", high) != high) next = () => AirLayer(h, b, !high);
					if (high && b.atmosphere && Switch("Set it by air pressure", thick) != thick) next = () => Thick(h, b, !thick);
					if (high && thick)
					{
						float p0 = (float)b.GetPressure(0);   // log sliders: a few kPa high up, thousands deep in Jool
						if (Slide("Thinnest air", h, "minPressure", p0 * 0.2f, 0.01f, p0, " kPa", true) && F(h, "maxPressure", p0 * 0.5f) <= F(h, "minPressure", 0f)) h.SetValue("maxPressure", N(F(h, "minPressure", 0f) * 1.5f), true);
						if (Slide("Thickest air", h, "maxPressure", p0 * 0.5f, 0.01f, p0, " kPa", true) && F(h, "minPressure", p0 * 0.2f) >= F(h, "maxPressure", 0f)) h.SetValue("minPressure", N(F(h, "maxPressure", 0f) / 1.5f), true);
						GUILayout.Label("It lives on no world whose air never gets as thick as " + N(F(h, "minPressure", 0f)) + " kPa.", small);
					}
					else if (high) Range("Lowest", "Highest", h, "minHeight", "maxHeight", Top(b) * 0.2f, Top(b) * 0.3f, 0f, Top(b), " m");
					if (high) Heights(h, b);
				}
				Slide("How common", h, "density", 0.1f, 0.005f, 1f, " per km²", true);
				float within = F(h, "density", 0.1f) * Mathf.PI * (float)(spawnRadius * spawnRadius / 1e6);   // one roll per km² and species: 1 is the most
				if (livesOn.Count > 0) GUILayout.Label(within < 0.95f ? "Rare: you find a " + Crowd + " at about one in " + Mathf.Max(2, Mathf.Round(1f / within)) + " places." : "About " + Mathf.Round(within) + " " + (Mathf.Round(within) == 1f ? Crowd : Crowd == "school" ? "schools" : Crowd + "s") + " near you at any time.", small);
				string[] all = { "minAltitude", "maxAltitude", "minSlope", "maxSlope", "maxCoast", "launchSites", "minLatitude", "maxLatitude" }; int set = all.Count(k => h.HasValue(k) && !(water && k == "maxAltitude"));   // a swimmer's is worked out from its depth
				if (!Fold("limits", (water ? "Limits: latitude" : "Limits: height, slope, coast, latitude") + (set > 0 ? " (" + set + " set)" : ""))) return;
				if (!water && b?.hasSolidSurface != false)
				{
					if (node.GetValue("seaFloor") == "true") Range("Deepest", "Shallowest", h, "minAltitude", "maxAltitude", -1000f, -2f, -1000f, -2f, " m");
					else Range("Lowest ground", "Highest ground", h, "minAltitude", "maxAltitude", 0f, 6000f, 0f, 6000f, " m", false, "no limit");
					Range("Gentlest slope", "Steepest slope", h, "minSlope", "maxSlope", 0f, 90f, 0f, 90f, "°");
					bool coast = h.HasValue("maxCoast");
					if (Switch("Only near the sea", coast) != coast) next = () => { if (coast) h.RemoveValue("maxCoast"); else h.SetValue("maxCoast", "2000", true); };
					if (coast) Slide("Distance to the sea", h, "maxCoast", 2000f, 100f, 20000f, " m", true);
					Flag("At the Space Center too", h, "launchSites");
				}
				Range("Latitude from", "Latitude to", h, "minLatitude", "maxLatitude", 0f, 90f, 0f, 90f, "°");
			}

			// the heights of a world and the layer it lives in: its air (blue, to the top of the air), the highest ground (grey), the layer (green)
			void Heights(ConfigNode h, CelestialBody b)
			{
				LayerOn(h, b, out float lo, out float hi); float air = b.atmosphere ? (float)b.atmosphereDepth : 0f;
				float land = !b.hasSolidSurface ? 0f : grounds.TryGetValue(b.bodyName, out Relief g) ? g.top : (float)(b.pqsController.radiusMax - b.pqsController.radius);   // the map's highest sample, else PQS's bound
				float top = Mathf.Max(Mathf.Max(air, hi), Mathf.Max(land, 1000f)) * 1.08f;
				Rect r = GUILayoutUtility.GetRect(380f, 220f, GUILayout.Width(380f), GUILayout.Height(220f));
				float Y(float m) => r.yMax - r.height * Mathf.Sqrt(Mathf.Clamp01(m / top));   // square root: a layer of 2 km under 70 km of air still shows
				void Band(float x, float w, float a, float c, Color col) { Color was = GUI.color; GUI.color = col; GUI.DrawTexture(new Rect(r.x + x, Y(c), w, Mathf.Max(Y(a) - Y(c), 3f)), Texture2D.whiteTexture); GUI.color = was; }
				string Km(float m) => m < 1000f ? N(m) + " m" : (m / 1000f).ToString(m < 10000f ? "0.#" : "0", CultureInfo.InvariantCulture) + " km";
				string Atm(float m) => (b.GetPressure(Mathf.Min(m, air)) / 101.325).ToString("0.##", CultureInfo.InvariantCulture);
				Band(0f, 80f, 0f, top, new Color(0.02f, 0.02f, 0.05f));   // space
				if (air > 0f) Band(0f, 80f, 0f, air, new Color(0.30f, 0.50f, 0.80f));
				if (land > 0f) Band(0f, 18f, 0f, land, new Color(0.50f, 0.45f, 0.38f));
				Band(20f, 60f, lo, hi, new Color(0.25f, 0.95f, 0.30f));
				// the labels from the top down, each at its height but never on the one above
				var notes = new List<KeyValuePair<float, string>> { new KeyValuePair<float, string>(air > 0f ? air : top, b.atmosphere ? "Air ends at " + Km(air) : "No air to fly in. It will fly there all the same.") };
				if (land > 0f) notes.Add(new KeyValuePair<float, string>(land, (grounds.ContainsKey(b.bodyName) ? "Ground up to about " + Km(land) + " (map)" : "Ground up to " + Km(land))));
				notes.Add(new KeyValuePair<float, string>((lo + hi) / 2f, "Lives " + Km(lo) + " to " + Km(hi) + (b.atmosphere && lo < air ? " (" + Atm(lo) + " to " + Atm(hi) + " atm)" : "")));
				notes.Add(new KeyValuePair<float, string>(0f, "Sea level"));
				notes.Sort((x, y) => y.Key.CompareTo(x.Key));
				float last = r.y - 20f;
				foreach (var n in notes) { float y = Mathf.Min(Mathf.Max(Y(n.Key) - 9f, last + 18f), r.yMax - 9f); GUI.Label(new Rect(r.x + 90f, y, 290f, 20f), n.Value, value); last = y; }
				if (land > lo) GUILayout.Label("None live where the land is higher than " + Km(hi) + ".", small);
			}

			// ---- the map ----

			const int MapW = 256, MapH = 128;
			sealed class Relief { public float[] alt = new float[MapW * MapH]; public string[] biome = new string[MapW * MapH]; public float top = 1f; }
			readonly Dictionary<string, Relief> grounds = new Dictionary<string, Relief>();
			Texture2D map; string mapOf; internal int fits;   // fits: share of the map it lives on, %

			void Map(CelestialBody b)
			{
				if (known == null || def == null || !b.hasSolidSurface) return;
				string of = b.bodyName + "|" + def.Stats.Medium + def.SeaFloor + def.Unique + string.Join("|", node.GetNodes("HABITAT").Select(h => h.ToString()).ToArray());
				if (of != mapOf && !mapping && GUIUtility.hotControl == 0) next = () => StartCoroutine(DrawMap(b, of));
				GUILayout.Label(mapping ? "Drawing the map of " + Called(b) + "..." : def.Unique ? Called(b) + ": " + (SpotsOn(b).Count > 0 ? "the yellow dot is its spot. Click the map to move it." : "click the map where it should live.") : Called(b) + ": it can live where the map is green (" + (fits == 0 ? "nowhere" : fits + " %") + "). Slope and coast limits don't show.", small);
				Rect r = GUILayoutUtility.GetRect(424f, 212f, GUILayout.Width(424f), GUILayout.Height(212f));
				if (map != null) GUI.DrawTexture(r, map);
				foreach (ConfigNode s in SpotsOn(b)) { double[] v = Catalogue.Vec(s.GetValue("spot")); if (v != null && v.Length == 3) { Color was = GUI.color; GUI.color = new Color(1f, 0.85f, 0.2f); GUI.DrawTexture(new Rect(r.x + r.width * (float)(v[1] + 180) / 360f - 3f, r.y + r.height * (float)(90 - v[0]) / 180f - 3f, 6f, 6f), Texture2D.whiteTexture); GUI.color = was; } }
				Event e = Event.current;
				if (e.type == EventType.MouseDown && e.button == 0 && r.Contains(e.mousePosition) && !mapping)
				{
					double lat = 90 - 180 * (e.mousePosition.y - r.y) / r.height, lon = 360 * (e.mousePosition.x - r.x) / r.width - 180; e.Use();
					next = () => { if (node.GetValue("unique") == "true") foreach (ConfigNode s in SpotsOn(b)) node.RemoveNode(s); Spot(b, lat, lon); looking = b.bodyName; };   // one of a kind: the new spot replaces the old
				}
			}

			// a world's heights and biomes, some each frame (about half a second a world); then the worlds it lives on are known better
			bool reading;
			IEnumerator Survey(CelestialBody b)
			{
				reading = true; yield return null;
				var g = new Relief(); var watch = System.Diagnostics.Stopwatch.StartNew();
				for (int i = 0; i < g.alt.Length; i++)
				{
					double lat = (i / MapW + 0.5) * 180 / MapH - 90, lon = (i % MapW + 0.5) * 360 / MapW - 180;
					g.alt[i] = (float)b.TerrainAltitude(lat, lon, true); g.top = Mathf.Max(g.top, g.alt[i]);
					g.biome[i] = b.BiomeMap != null ? b.BiomeMap.GetAtt(lat * Mathf.Deg2Rad, lon * Mathf.Deg2Rad).name : "";
					if (watch.ElapsedMilliseconds > 12) { do yield return null; while (testing); watch.Reset(); watch.Start(); }   // not into a speed test
				}
				grounds[b.bodyName] = g; reading = false;
				if (node != null && def != null && known != null) Homes();
			}

			// does it live at this point of the map? Slope and coast aside
			bool Here(CelestialBody b, Relief g, int i) => known.Density(def, b.bodyName, g.biome[i], g.alt[i], (i / MapW + 0.5) * 180 / MapH - 90, false, null, out Habitat won) > 0 && (won.Layer || Stands(b, def, g.alt[i]));

			internal IEnumerator DrawMap(CelestialBody b, string of)
			{
				mapping = true;
				if (!grounds.ContainsKey(b.bodyName)) yield return StartCoroutine(Survey(b));
				Relief g = grounds[b.bodyName];
				mapping = false; mapOf = of; if (def == null || known == null) yield break;
				var px = new Color[g.alt.Length]; int n = 0;
				for (int i = 0; i < px.Length; i++)
				{
					float a = g.alt[i]; bool sea = b.ocean && a < 0f;
					px[i] = sea ? new Color(0.08f, 0.14f, 0.26f) : Color.white * (0.22f + 0.4f * Mathf.Clamp01(a / g.top));
					if (Here(b, g, i)) { px[i] = Color.Lerp(px[i], new Color(0.3f, 0.95f, 0.3f), 0.6f); n++; }
					px[i].a = 1f;
				}
				fits = n == 0 ? 0 : Mathf.Max(1, Mathf.RoundToInt(100f * n / px.Length));
				if (map == null) map = new Texture2D(MapW, MapH, TextureFormat.RGB24, false) { filterMode = FilterMode.Point };
				map.SetPixels(px); map.Apply();
			}

			// ---- for planet makers: the places of a world ----

			internal bool placing { get { return Opened("places"); } set { Opened("places", value); } }
			internal bool mapping; string tabled, biomeOpen; ConfigNode table;
			HashSet<string> noted; int notedOf = -1;
			HashSet<string> Noted()
			{
				if (notedOf != places.Count || noted == null) { notedOf = places.Count; noted = new HashSet<string>(Nodes("FAUNA_BIOMES").SelectMany(n => n.Values).Where(v => v.Key != "body").SelectMany(v => v.Value.Split(',')).Select(x => x.Trim())); }
				return noted;
			}

			// the kinds of place to tick: ours, every one noted in a FAUNA_BIOMES, the ones in this table, and those already ticked
			string[] Kinds(IEnumerable<string> ticked) =>
				tags.Concat(Noted().Select(Catalogue.Norm)).Concat(table != null ? table.values.Cast<ConfigNode.Value>().Where(v => v.name != "body").SelectMany(v => Listed(table, v.name)) : Enumerable.Empty<string>())
					.Concat(ticked).Where(x => x.Length > 0).Distinct().ToArray();

			// a word of the planet maker's own for a kind of place (a new tag): returned once when added
			string ownWord = "";
			string OwnWord(string label)
			{
				GUILayout.BeginHorizontal(); GUILayout.Label(label, GUILayout.Width(120));
				ownWord = GUILayout.TextField(ownWord, 30, GUILayout.Width(150));
				string w = Catalogue.Norm(ownWord); bool ok = w.Length > 1 && w.All(char.IsLetterOrDigit);
				GUI.enabled = ok; bool add = GUILayout.Button("Add", GUILayout.Width(50)); GUI.enabled = true;
				GUILayout.EndHorizontal();
				if (!add) return null;
				ownWord = ""; return w;
			}

			// what a biome probably is (Logic/Creator.SuggestTags): its name, else its land, read once per world on a 96 x 48 grid
			readonly Dictionary<string, Dictionary<string, double[]>> lands = new Dictionary<string, Dictionary<string, double[]>>();
			List<string> Suggest(CelestialBody b, string biome)
			{
				if (!lands.TryGetValue(b.bodyName, out var of))
				{
					lands[b.bodyName] = of = new Dictionary<string, double[]>();   // biome -> samples, sum of heights, highest, sum of slopes, sum of |latitude|, under the sea
					for (int y = 0; y < 48; y++)
						for (int x = 0; x < 96; x++)
						{
							double lat = (y + 0.5) * 180 / 48 - 90, lon = (x + 0.5) * 360 / 96 - 180, alt = b.TerrainAltitude(lat, lon, true);
							string n = b.BiomeMap.GetAtt(lat * Mathf.Deg2Rad, lon * Mathf.Deg2Rad).name;
							if (!of.TryGetValue(n, out double[] s)) of[n] = s = new[] { 0, 0, -1e9, 0, 0, 0 };
							s[0]++; s[1] += alt; s[2] = Math.Max(s[2], alt); s[3] += Slope(b, lat, lon); s[4] += Math.Abs(lat); if (b.ocean && alt < 0) s[5]++;
						}
				}
				of.TryGetValue(biome, out double[] v);
				return v == null ? Creator.SuggestTags(biome, 0, 0, 0, 0, 0) : Creator.SuggestTags(biome, v[1] / v[0], v[2], v[3] / v[0], v[4] / v[0], v[5] / v[0]);
			}

			internal ConfigNode TestTable() => table;
			internal void SuggestAll(CelestialBody w)
			{
				foreach (string n in w.BiomeMap.Attributes.Select(a => a.name).Distinct()) if (table.GetValue(n) == null) table.SetValue(n, string.Join(", ", Suggest(w, n).ToArray()), true);
			}

			internal void Table(CelestialBody b)
			{
				tabled = b.bodyName; biomeOpen = null; table = new ConfigNode("FAUNA_BIOMES"); table.AddValue("body", b.bodyName);
				foreach (string name in b.BiomeMap.Attributes.Select(a => a.name).Distinct())
					foreach (CfgNode n in Nodes("FAUNA_BIOMES").Where(n => n.Get("body") == b.bodyName)) foreach (var v in n.Values) if (Catalogue.Norm(v.Key) == Catalogue.Norm(name)) table.SetValue(name, v.Value, true);
			}

			// the world's biomes no animal lives in, with the places as noted here (not saved yet) and every creature, this one too
			Catalogue tableZoo; string tableOf;
			List<string> Empty(CelestialBody w)
			{
				string of = table.ToString() + "|" + Others().Count();
				if (of != tableOf)
				{
					tableOf = of; tableZoo = new Catalogue();   // no creature open (the start page): the others only
					tableZoo.Load(Others().Concat(node != null ? new[] { Copy(node, "") } : new CfgNode[0]).ToList(), Nodes("FAUNA_BIOMES").Where(n => n.Get("body") != w.bodyName).Concat(new[] { Copy(table, "") }).ToList(), null);
				}
				return tableZoo.EmptyBiomes(w.bodyName, w.BiomeMap.Attributes.Select(a => a.name).Distinct());
			}

			void PlacesPart()
			{
				GUILayout.Label("Say which parts of a world are grassland, desert and so on. Every animal of such landscapes, Kerbin Fauna's too, then lives there.", small);
				List<CelestialBody> can = Worlds().Where(b => b.hasSolidSurface && b.BiomeMap != null).ToList();
				for (int i = 0; i < can.Count; i += 4)
				{
					GUILayout.BeginHorizontal();
					foreach (CelestialBody b in can.Skip(i).Take(4)) if (GUILayout.Toggle(tabled == b.bodyName, Called(b), chip, GUILayout.Width(101)) && tabled != b.bodyName) next = () => Table(b);
					GUILayout.EndHorizontal();
				}
				CelestialBody w = can.FirstOrDefault(b => b.bodyName == tabled); if (w == null) return;
				string[] names = w.BiomeMap.Attributes.Select(a => a.name).Distinct().ToArray();
				if (GUILayout.Button("Fill in the empty ones by name and terrain")) next = () => SuggestAll(w);
				foreach (string name in names)
				{
					GUILayout.BeginHorizontal();
					if (GUILayout.Toggle(biomeOpen == name, name, chip, GUILayout.Width(170)) != (biomeOpen == name)) next = () => biomeOpen = biomeOpen == name ? null : name;
					bool none = table.GetValue(name) != null && Empty(w).Contains(name);
					GUILayout.Label(table.GetValue(name) == null ? "empty: no animals" : table.GetValue(name) + (none ? " (no animal lives there)" : ""), none ? warn : small);
					GUILayout.EndHorizontal();
					if (biomeOpen != name) continue;
					string[] kinds = Kinds(Listed(table, name));
					for (int i = 0; i < kinds.Length; i += 4) { GUILayout.BeginHorizontal(); foreach (string t in kinds.Skip(i).Take(4)) Tick(table, name, t, t, true, GUILayout.Width(101)); GUILayout.EndHorizontal(); }
					GUILayout.BeginHorizontal();
					if (GUILayout.Button("Suggest", GUILayout.Width(90))) next = () => table.SetValue(name, string.Join(", ", Suggest(w, name).ToArray()), true);
					GUILayout.EndHorizontal();
					if (OwnWord("Your own word") is string mine) next = () => { List<string> l = Listed(table, name); if (!l.Contains(mine)) l.Add(mine); table.SetValue(name, string.Join(", ", l.ToArray()), true); };
				}
				folder = Creator.Id(Words("Folder", folder, 200f));
				GUI.enabled = folder.Length > 0; if (GUILayout.Button("Save the landscapes of " + Called(w))) next = SavePlaces; GUI.enabled = true;
			}

			internal void SavePlaces()
			{
				try
				{
					string to = Path.Combine(GameData, folder + "/Biomes/" + tabled + ".cfg"); Directory.CreateDirectory(Path.GetDirectoryName(to));
					var root = new ConfigNode(); root.AddNode(table.CreateCopy());
					if (!root.Save(to, "Made with Kerbin Fauna's creature editor: what each biome is like, for the animals")) throw new IOException("The file could not be written: " + to);
					places.Remove(tabled); places[tabled] = table.CreateCopy(); catalogue = null; noted = null; zoo = null; done = null; mapOf = null;
					Say("Saved in GameData/" + folder + "/Biomes/" + tabled + ".cfg. Put that file into your planet pack.", Tone.Good);
				}
				catch (Exception e) { Failed(e); }
			}
		}
	}
}
