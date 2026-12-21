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
			bool tagged = true;        // the numbers for "every world that has" are open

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

			void HomeTab()
			{
				bool air = node.GetValue("medium") == "air", water = node.GetValue("medium") == "water";
				CelestialBody open = Worlds().FirstOrDefault(b => b.bodyName == looking);
				if (open != null) Map(open);
				GUILayout.Label("On every world that has", GUILayout.ExpandWidth(true));
				ConfigNode any = node.GetNodes("HABITAT").FirstOrDefault(n => !n.HasValue("body")), t = any ?? new ConfigNode("HABITAT"); HashSet<string> noted = Noted();
				string[] kinds = Kinds(Listed(t, "tags"));
				for (int i = 0; i < kinds.Length; i += 3)
				{
					GUILayout.BeginHorizontal();
					for (int k = i; k < i + 3 && k < kinds.Length; k++) { GUI.enabled = noted.Contains(kinds[k]) || Listed(t, "tags").Contains(kinds[k]); Tick(t, "tags", kinds[k], kinds[k], true, GUILayout.Width(120)); }
					GUI.enabled = true; GUILayout.EndHorizontal();
				}
				if (OwnWord("Your own kind of place") is string mine) next = () => { List<string> l = Listed(t, "tags"); if (!l.Contains(mine)) l.Add(mine); t.SetValue("tags", string.Join(", ", l.ToArray()), true); };
				if (any == null && t.HasValue("tags")) next = () => { t.SetValue("density", node.GetNode("HABITAT")?.GetValue("density") ?? "0.1", true); node.AddNode(t); };
				else if (any != null && !t.HasValue("tags")) next = () => node.RemoveNode(t);
				List<string> on = Listed(t, "tags");
				bool wet = water || node.GetValue("seaFloor") == "true";
				if (on.Count > 0 && wet != on.Contains("ocean") && (wet || on.Count == 1)) GUILayout.Label(wet ? (water ? "A swimmer" : "A sea-floor walker") + " needs ocean." : "Only swimmers and sea-floor walkers live in the ocean.", warn);
				GUILayout.Label("Worlds whose maker noted such places: for now " + string.Join(", ", Nodes("FAUNA_BIOMES").Select(n => n.Get("body")).Distinct().ToArray()) + ". No world has the grey ones.", small);
				if (any != null && on.Count > 0 && (tagged = GUILayout.Toggle(tagged, " How many, how high, how steep"))) Numbers(any, water, Worlds().FirstOrDefault(w => w.isHomeWorld));

				GUILayout.Space(6); GUILayout.Label("And on these worlds");
				foreach (CelestialBody b in Worlds().Where(w => !w.isStar))   // a sun: nothing lives in it
				{
					ConfigNode own = HomeOn(b); List<ConfigNode> spots = SpotsOn(b); bool lives = own != null || spots.Count > 0;
					GUILayout.BeginHorizontal();
					GUI.enabled = b.hasSolidSurface || air;   // no ground: fliers only, in its air
					bool ticked = GUILayout.Toggle(lives, " " + Called(b), GUILayout.Width(120));
					if (ticked != lives) next = () => { if (ticked) { Settle(b); looking = b.bodyName; } else { if (own != null) node.RemoveNode(own); foreach (ConfigNode s in spots) node.RemoveNode(s); } };
					GUILayout.Label(!lives && livesOn.Contains(b.bodyName) ? "lives there already: see above" : About(b), value);
					GUILayout.FlexibleSpace();
					if (GUILayout.Button(looking == b.bodyName ? "v" : ">", GUILayout.Width(30))) next = () => looking = looking == b.bodyName ? null : b.bodyName;
					GUI.enabled = true;
					GUILayout.EndHorizontal();
					if (lives && air && !b.atmosphere) GUILayout.Label("There is no air on " + Called(b) + ": nothing could fly there. It will all the same.", warn);
					if (lives && water && !b.ocean) GUILayout.Label("There is no ocean on " + Called(b) + ": it will never show up there.", warn);
					if (!lives || looking != b.bodyName) continue;
					bool roams = own != null;
					if (GUILayout.Toggle(roams, " Herds wherever it fits") != roams) next = () => { if (own == null) Settle(b); else node.RemoveNode(own); };
					if (own != null)
					{
						if (b.BiomeMap != null)
						{
							GUILayout.Label("In these biomes (none ticked: in all of them)", small);
							string[] all = b.BiomeMap.Attributes.Select(a => a.name).Distinct().ToArray();
							if (GUILayout.Button("Add to all biomes")) next = () => own.SetValue("biomes", string.Join(", ", all), true);
							foreach (string name in all) Tick(own, "biomes", name, name, true);
						}
						Numbers(own, water, b);
					}
					GUILayout.Label("Spots: one herd each, always there. Click on the map, or go there in flight and press \"Let a herd always live here\".", small);
					foreach (ConfigNode s in spots)
					{
						double[] v = Catalogue.Vec(s.GetValue("spot")); if (v == null || v.Length != 3) continue;
						float la = (float)v[0], lo = (float)v[1], r = (float)v[2]; bool moved = Slide("Latitude", ref la, -90f, 90f, "°"); moved |= Slide("Longitude", ref lo, -180f, 180f, "°"); moved |= Slide("Within", ref r, 50f, 5000f, " m", true);
						if (moved) s.SetValue("spot", la.ToString("0.####", CultureInfo.InvariantCulture) + ", " + lo.ToString("0.####", CultureInfo.InvariantCulture) + ", " + N(r));
						if (GUILayout.Button("Remove this spot")) next = () => node.RemoveNode(s);
					}
				}
				GUILayout.Space(6);
				GUILayout.Label(worlds.Length > 0 ? "Found on: " + worlds : "No world here has such a place.", worlds.Length > 0 ? small : warn);
				GUILayout.Space(12); PlacesPart();
			}

			// b: the world the numbers are for (the home world for "every world that has")
			void Numbers(ConfigNode h, bool water, CelestialBody b)
			{
				bool high = h.HasValue("minHeight") || h.HasValue("minPressure"), thick = h.HasValue("minPressure");
				if (node.GetValue("medium") == "air" && b != null)
				{
					if (b.hasSolidSurface && GUILayout.Toggle(high, " In a layer of air: up there while awake, rests on the ground below") != high) next = () => AirLayer(h, b, !high);
					if (high && b.atmosphere && GUILayout.Toggle(thick, " By how thick the air is: the same air on every world, at its own height there") != thick) next = () => Thick(h, b, !thick);
					if (high && thick)
					{
						float p0 = (float)b.GetPressure(0);   // log sliders: a few kPa high up, thousands deep in Jool
						if (Slide("Air from", h, "minPressure", p0 * 0.2f, 0.01f, p0, " kPa", true) && F(h, "maxPressure", p0 * 0.5f) <= F(h, "minPressure", 0f)) h.SetValue("maxPressure", N(F(h, "minPressure", 0f) * 1.5f), true);
						if (Slide("thick to", h, "maxPressure", p0 * 0.5f, 0.01f, p0, " kPa", true) && F(h, "minPressure", p0 * 0.2f) >= F(h, "maxPressure", 0f)) h.SetValue("minPressure", N(F(h, "maxPressure", 0f) / 1.5f), true);
						GUILayout.Label("Thinner air is higher up. On a world whose air is never as thick as " + N(F(h, "minPressure", 0f)) + " kPa it doesn't live.", small);
					}
					else if (high) Range("Air from", "Air to", h, "minHeight", "maxHeight", Top(b) * 0.2f, Top(b) * 0.3f, 0f, Top(b), " m");
					if (high) Heights(h, b);
				}
				Slide("Herds per km²", h, "density", 0.1f, 0.005f, 1f, "", true);
				float within = F(h, "density", 0.1f) * Mathf.PI * (float)(spawnRadius * spawnRadius / 1e6);   // one roll per km² and species: 1 is the most
				GUILayout.Label(within < 0.95f ? "Rare: you meet one in about " + Mathf.Round(1f / within) + " such places." : "About " + Mathf.Round(within) + " near you at any time.", small);
				if (!water && b?.hasSolidSurface != false)
				{
					Range("Not below", "Not above", h, "minAltitude", "maxAltitude", 0f, 6000f, 0f, 6000f, " m");
					Range("Not flatter than", "Not steeper than", h, "minSlope", "maxSlope", 0f, 90f, 0f, 90f, "°");
					bool coast = h.HasValue("maxCoast");
					if (GUILayout.Toggle(coast, " Only near the sea") != coast) { if (coast) h.RemoveValue("maxCoast"); else h.SetValue("maxCoast", "2000", true); }
					if (coast) Slide("Not farther from the sea than", h, "maxCoast", 2000f, 100f, 20000f, " m", true);
					bool sites = h.GetValue("launchSites") == "true";
					if (GUILayout.Toggle(sites, " At the space centre and launch sites too") != sites) { if (sites) h.RemoveValue("launchSites"); else h.SetValue("launchSites", "true", true); }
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
				var notes = new List<KeyValuePair<float, string>> { new KeyValuePair<float, string>(air > 0f ? air : top, b.atmosphere ? "Air ends at " + Km(air) : "No air: nothing could fly there. It will all the same.") };
				if (land > 0f) notes.Add(new KeyValuePair<float, string>(land, (grounds.ContainsKey(b.bodyName) ? "Ground up to about " + Km(land) + " (map)" : "Ground up to " + Km(land))));
				notes.Add(new KeyValuePair<float, string>((lo + hi) / 2f, "Lives " + Km(lo) + " to " + Km(hi) + (b.atmosphere && lo < air ? " (" + Atm(lo) + " to " + Atm(hi) + " atm)" : "")));
				notes.Add(new KeyValuePair<float, string>(0f, "Sea level"));
				notes.Sort((x, y) => y.Key.CompareTo(x.Key));
				float last = r.y - 20f;
				foreach (var n in notes) { float y = Mathf.Min(Mathf.Max(Y(n.Key) - 9f, last + 18f), r.yMax - 9f); GUI.Label(new Rect(r.x + 90f, y, 290f, 20f), n.Value, value); last = y; }
				if (land > lo) GUILayout.Label("Where the land reaches above " + Km(hi) + ", none live; over lower land they fly.", small);
			}

			// ---- the map ----

			const int MapW = 256, MapH = 128;
			sealed class Relief { public float[] alt = new float[MapW * MapH]; public string[] biome = new string[MapW * MapH]; public float top = 1f; }
			readonly Dictionary<string, Relief> grounds = new Dictionary<string, Relief>();
			Texture2D map; string mapOf; internal int fits;   // fits: share of the map it lives on, %

			void Map(CelestialBody b)
			{
				if (known == null || def == null || !b.hasSolidSurface) return;
				string of = b.bodyName + "|" + def.Stats.Medium + string.Join("|", node.GetNodes("HABITAT").Select(h => h.ToString()).ToArray());
				if (of != mapOf && !mapping && GUIUtility.hotControl == 0) next = () => StartCoroutine(DrawMap(b, of));
				GUILayout.Label(mapping ? "Reading " + Called(b) + "..." : "Green: where it can live on " + Called(b) + " (" + (fits == 0 ? "nowhere" : fits + " %") + "). Steepness doesn't show.", small);
				Rect r = GUILayoutUtility.GetRect(380f, 190f, GUILayout.Width(380f), GUILayout.Height(190f));
				if (map != null) GUI.DrawTexture(r, map);
				foreach (ConfigNode s in SpotsOn(b)) { double[] v = Catalogue.Vec(s.GetValue("spot")); if (v != null && v.Length == 3) { Color was = GUI.color; GUI.color = new Color(1f, 0.85f, 0.2f); GUI.DrawTexture(new Rect(r.x + r.width * (float)(v[1] + 180) / 360f - 3f, r.y + r.height * (float)(90 - v[0]) / 180f - 3f, 6f, 6f), Texture2D.whiteTexture); GUI.color = was; } }
				Event e = Event.current;
				if (e.type == EventType.MouseDown && e.button == 0 && r.Contains(e.mousePosition) && !mapping)
				{
					double lat = 90 - 180 * (e.mousePosition.y - r.y) / r.height, lon = 360 * (e.mousePosition.x - r.x) / r.width - 180; e.Use();
					next = () => Spot(b, lat, lon);
				}
			}

			internal IEnumerator DrawMap(CelestialBody b, string of)
			{
				mapping = true;
				if (!grounds.TryGetValue(b.bodyName, out Relief g))
				{
					g = new Relief(); var watch = System.Diagnostics.Stopwatch.StartNew();
					for (int i = 0; i < g.alt.Length; i++)
					{
						double lat = (i / MapW + 0.5) * 180 / MapH - 90, lon = (i % MapW + 0.5) * 360 / MapW - 180;
						g.alt[i] = (float)b.TerrainAltitude(lat, lon, true); g.top = Mathf.Max(g.top, g.alt[i]);
						g.biome[i] = b.BiomeMap != null ? b.BiomeMap.GetAtt(lat * Mathf.Deg2Rad, lon * Mathf.Deg2Rad).name : "";
						if (watch.ElapsedMilliseconds > 12) { yield return null; watch.Reset(); watch.Start(); }
					}
					grounds[b.bodyName] = g;
				}
				mapping = false; mapOf = of; if (def == null || known == null) yield break;
				var px = new Color[g.alt.Length]; int n = 0;
				for (int i = 0; i < px.Length; i++)
				{
					float a = g.alt[i]; double lat = (i / MapW + 0.5) * 180 / MapH - 90; bool sea = b.ocean && a < 0f;
					px[i] = sea ? new Color(0.08f, 0.14f, 0.26f) : Color.white * (0.22f + 0.4f * Mathf.Clamp01(a / g.top));
					if (known.Density(def, b.bodyName, g.biome[i], a, lat, false, null, out Habitat won) > 0 && (won.Layer || Stands(b, def, a))) { px[i] = Color.Lerp(px[i], new Color(0.3f, 0.95f, 0.3f), 0.6f); n++; }
					px[i].a = 1f;
				}
				fits = n == 0 ? 0 : Mathf.Max(1, Mathf.RoundToInt(100f * n / px.Length));
				if (map == null) map = new Texture2D(MapW, MapH, TextureFormat.RGB24, false) { filterMode = FilterMode.Point };
				map.SetPixels(px); map.Apply();
			}

			// ---- for planet makers: the places of a world ----

			internal bool placing, mapping; string tabled, biomeOpen; ConfigNode table;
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
				GUILayout.BeginHorizontal(); GUILayout.Label(label, GUILayout.Width(170));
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
				placing = GUILayout.Toggle(placing, " For planet makers: the biomes of a world");
				if (!placing) return;
				GUILayout.Label("Note which biome is grassland, desert and so on. Every animal that lives in such places, ours too, then lives on your world.", small);
				List<CelestialBody> can = Worlds().Where(b => b.hasSolidSurface && b.BiomeMap != null).ToList();
				for (int i = 0; i < can.Count; i += 4)
				{
					GUILayout.BeginHorizontal();
					foreach (CelestialBody b in can.Skip(i).Take(4)) if (GUILayout.Toggle(tabled == b.bodyName, Called(b), GUI.skin.button, GUILayout.Width(92)) && tabled != b.bodyName) next = () => Table(b);
					GUILayout.EndHorizontal();
				}
				CelestialBody w = can.FirstOrDefault(b => b.bodyName == tabled); if (w == null) return;
				string[] names = w.BiomeMap.Attributes.Select(a => a.name).Distinct().ToArray();
				if (GUILayout.Button("Suggest for every biome with nothing noted (from its name, else its land)")) next = () => SuggestAll(w);
				foreach (string name in names)
				{
					GUILayout.BeginHorizontal();
					if (GUILayout.Toggle(biomeOpen == name, name, GUI.skin.button, GUILayout.Width(170)) != (biomeOpen == name)) next = () => biomeOpen = biomeOpen == name ? null : name;
					bool none = table.GetValue(name) != null && Empty(w).Contains(name);
					GUILayout.Label(table.GetValue(name) == null ? "nothing noted: no animals" : table.GetValue(name) + (none ? ": no animal lives in such places" : ""), none ? warnValue : value);
					GUILayout.EndHorizontal();
					if (biomeOpen != name) continue;
					string[] kinds = Kinds(Listed(table, name));
					for (int i = 0; i < kinds.Length; i += 3) { GUILayout.BeginHorizontal(); foreach (string t in kinds.Skip(i).Take(3)) Tick(table, name, t, t, true, GUILayout.Width(120)); GUILayout.EndHorizontal(); }
					GUILayout.BeginHorizontal();
					if (GUILayout.Button("Suggest", GUILayout.Width(90))) next = () => table.SetValue(name, string.Join(", ", Suggest(w, name).ToArray()), true);
					GUILayout.EndHorizontal();
					if (OwnWord("Your own kind of place here") is string mine) next = () => { List<string> l = Listed(table, name); if (!l.Contains(mine)) l.Add(mine); table.SetValue(name, string.Join(", ", l.ToArray()), true); };
				}
				folder = Creator.Id(Words("Folder", folder, 200f));
				GUI.enabled = folder.Length > 0; if (GUILayout.Button("Save the places of " + Called(w))) next = SavePlaces; GUI.enabled = true;
			}

			internal void SavePlaces()
			{
				try
				{
					string to = Path.Combine(GameData, folder + "/Biomes/" + tabled + ".cfg"); Directory.CreateDirectory(Path.GetDirectoryName(to));
					var root = new ConfigNode(); root.AddNode(table.CreateCopy());
					if (!root.Save(to, "Made with Kerbin Fauna's creature editor: what each biome is like, for the animals")) throw new IOException("The file could not be written: " + to);
					places.Remove(tabled); places[tabled] = table.CreateCopy(); catalogue = null; noted = null; zoo = null; done = null; mapOf = null;
					status = "Saved in GameData/" + folder + "/Biomes/" + tabled + ".cfg. Put that file into your planet pack.";
				}
				catch (Exception e) { Failed(e); }
			}
		}
	}
}
