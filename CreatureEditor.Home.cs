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
				if (!b.hasSolidSurface) return "no ground to live on yet";
				string air = !b.atmosphere ? "no air" : (b.atmospherePressureSeaLevel / 101.325).ToString("0.##") + " atm" + (b.atmosphereContainsOxygen ? "" : ", no oxygen");
				return air + (b.ocean ? ", ocean" : "") + ", " + b.GeeASL.ToString("0.##") + " g";
			}

			ConfigNode HomeOn(CelestialBody b) => node.GetNodes("HABITAT").FirstOrDefault(n => n.GetValue("body") == b.bodyName && !n.HasValue("spot"));
			List<ConfigNode> SpotsOn(CelestialBody b) => node.GetNodes("HABITAT").Where(n => n.GetValue("body") == b.bodyName && n.HasValue("spot")).ToList();

			// a new world starts with the first home's numbers
			internal ConfigNode Settle(CelestialBody b)
			{
				ConfigNode like = node.GetNode("HABITAT"), h = node.AddNode("HABITAT"); h.AddValue("body", b.bodyName); h.AddValue("density", like?.GetValue("density") ?? "0.1");
				if (like != null) foreach (string k in new[] { "minAltitude", "maxAltitude", "minLatitude", "maxLatitude", "minSlope", "maxSlope" }) if (like.HasValue(k)) h.SetValue(k, like.GetValue(k), true);
				return h;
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
				for (int i = 0; i < tags.Length; i += 3)
				{
					GUILayout.BeginHorizontal();
					for (int k = i; k < i + 3 && k < tags.Length; k++) { GUI.enabled = noted.Contains(tags[k]) || Listed(t, "tags").Contains(tags[k]); Tick(t, "tags", tags[k], tags[k], true, GUILayout.Width(120)); }
					GUI.enabled = true; GUILayout.EndHorizontal();
				}
				if (any == null && t.HasValue("tags")) next = () => { t.SetValue("density", node.GetNode("HABITAT")?.GetValue("density") ?? "0.1", true); node.AddNode(t); };
				else if (any != null && !t.HasValue("tags")) next = () => node.RemoveNode(t);
				List<string> on = Listed(t, "tags");
				if (on.Count > 0 && water != on.Contains("ocean") && (water || on.Count == 1)) GUILayout.Label(water ? "A swimmer needs ocean." : "Only swimmers live in the ocean.", warn);
				GUILayout.Label("Worlds whose maker noted such places: for now " + string.Join(", ", Nodes("FAUNA_BIOMES").Select(n => n.Get("body")).Distinct().ToArray()) + ". No world has the grey ones.", small);
				if (any != null && on.Count > 0 && (tagged = GUILayout.Toggle(tagged, " How many, how high, how steep"))) Numbers(any, water);

				GUILayout.Space(6); GUILayout.Label("And on these worlds");
				foreach (CelestialBody b in Worlds())
				{
					ConfigNode own = HomeOn(b); List<ConfigNode> spots = SpotsOn(b); bool lives = own != null || spots.Count > 0;
					GUILayout.BeginHorizontal();
					GUI.enabled = b.hasSolidSurface;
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
							foreach (string name in b.BiomeMap.Attributes.Select(a => a.name).Distinct()) Tick(own, "biomes", name, name, true);
						}
						Numbers(own, water);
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

			void Numbers(ConfigNode h, bool water)
			{
				Slide("Herds per km²", h, "density", 0.1f, 0.005f, 1f, "", true);
				float within = F(h, "density", 0.1f) * Mathf.PI * (float)(spawnRadius * spawnRadius / 1e6);   // one roll per km² and species: 1 is the most
				GUILayout.Label(within < 0.95f ? "Rare: you meet one in about " + Mathf.Round(1f / within) + " such places." : "About " + Mathf.Round(within) + " near you at any time.", small);
				if (!water)
				{
					Range("Not below", "Not above", h, "minAltitude", "maxAltitude", 0f, 6000f, 0f, 6000f, " m");
					Range("Not flatter than", "Not steeper than", h, "minSlope", "maxSlope", 0f, 90f, 0f, 90f, "°");
					bool sites = h.GetValue("launchSites") == "true";
					if (GUILayout.Toggle(sites, " At the space centre and launch sites too") != sites) { if (sites) h.RemoveValue("launchSites"); else h.SetValue("launchSites", "true", true); }
				}
				Range("Latitude from", "Latitude to", h, "minLatitude", "maxLatitude", 0f, 90f, 0f, 90f, "°");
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
					if (Stands(b, def, a) && known.Density(def, b.bodyName, g.biome[i], a, lat) > 0) { px[i] = Color.Lerp(px[i], new Color(0.3f, 0.95f, 0.3f), 0.6f); n++; }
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

			internal void Table(CelestialBody b)
			{
				tabled = b.bodyName; biomeOpen = null; table = new ConfigNode("FAUNA_BIOMES"); table.AddValue("body", b.bodyName);
				foreach (string name in b.BiomeMap.Attributes.Select(a => a.name).Distinct())
					foreach (CfgNode n in Nodes("FAUNA_BIOMES").Where(n => n.Get("body") == b.bodyName)) foreach (var v in n.Values) if (Catalogue.Norm(v.Key) == Catalogue.Norm(name)) table.SetValue(name, v.Value, true);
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
				foreach (string name in w.BiomeMap.Attributes.Select(a => a.name).Distinct())
				{
					GUILayout.BeginHorizontal();
					if (GUILayout.Toggle(biomeOpen == name, name, GUI.skin.button, GUILayout.Width(170)) != (biomeOpen == name)) next = () => biomeOpen = biomeOpen == name ? null : name;
					GUILayout.Label(table.GetValue(name) ?? "nothing noted: no animals", value);
					GUILayout.EndHorizontal();
					if (biomeOpen != name) continue;
					for (int i = 0; i < tags.Length; i += 3) { GUILayout.BeginHorizontal(); foreach (string t in tags.Skip(i).Take(3)) Tick(table, name, t, t, true, GUILayout.Width(120)); GUILayout.EndHorizontal(); }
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
