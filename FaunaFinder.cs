// "Why don't I see it?": a window in flight (toolbar button) that says where the nearest animals of a kind are, or why there are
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

		// Science and Career: an animal not met yet keeps its name to itself (the Bestiary's rule)
		internal static string Known(SpeciesDef s) => HighLogic.CurrentGame == null || HighLogic.CurrentGame.Mode == Game.Modes.SANDBOX || Bestiary.Entries.TryGetValue(s.Name, out BestiaryEntry e) && e.Met.Count > 0
			? s.Title : "Unknown " + (s.Stats.Medium == Medium.Air ? "flier" : s.Stats.Medium == Medium.Water ? "swimmer" : "animal");

		static readonly string[] winds = { "north", "north-east", "east", "south-east", "south", "south-west", "west", "north-west" };
		static string Far(double m) => m < 1000 ? (Math.Round(m / 10) * 10).ToString("0") + " m" : (m / 1000).ToString("0.0", CultureInfo.InvariantCulture) + " km";

		/// <summary>Where the nearest of this kind are, else why none are here. way: the animal, if there is one.</summary>
		internal string Where(SpeciesDef s, out Vector3d? way)
		{
			way = null; Vessel v = FlightGlobals.ActiveVessel; if (v == null) return "";
			CelestialBody b = v.mainBody; double lat = v.latitude, lon = v.longitude;
			if (!faunaOn || player != null && !player.enabled) return "Animals are switched off in the settings.";
			if (Off(b)) return "Animals are switched off on " + b.displayName.LocalizeRemoveGender() + ".";
			LiveHerd near = null; double best = double.MaxValue; Vector3d vp = v.GetWorldPos3D();
			foreach (LiveHerd h in herds)
			{
				if (h.sp != s || h.body != b) continue;
				for (int i = 0; i < h.herd.A.Length; i++)
				{
					if (!h.herd.A[i].Alive) continue;
					Vector3d at = h.school != null || h.flock != null ? (Vector3d)SchoolFrame(h).MultiplyPoint3x4(h.school?.Centre ?? h.flock.Centre) : AnimalWorld(h, i);
					double d = (at - vp).magnitude; if (d < best) { best = d; near = h; way = at; }
					if (h.school != null || h.flock != null) break;
				}
			}
			if (near != null)
			{
				double y = b.GetLatitude(way.Value) - lat, x = Wrap180(b.GetLongitude(way.Value) - lon) * Math.Cos(lat * Math.PI / 180);
				bool asleep = near.herd.A.Any(a => a.Alive && a.State == AnimalState.Rest) && near.herd.A.All(a => !a.Alive || a.State == AnimalState.Rest);
				return "The nearest " + (near.herd.AliveCount == 1 ? "one is " : "are ") + Far(best) + " to the " + winds[((int)Math.Round(Math.Atan2(x, y) / (Math.PI / 4)) + 8) % 8]
					+ (!asleep ? "." : s.Stats.Activity == Activity.Day && near.herd.Daylight < 0.5 ? ", asleep until it gets light." : s.Stats.Activity == Activity.Night && near.herd.Daylight > 0.5 ? ", asleep until it gets dark." : ", lying down.");
			}
			if (!catalogue.CanLiveOn(s, b.bodyName))
			{
				string on = string.Join(", ", FlightGlobals.Bodies.Where(o => catalogue.CanLiveOn(s, o.bodyName)).Select(o => o.displayName.LocalizeRemoveGender()).ToArray());
				return "It doesn't live on " + b.displayName.LocalizeRemoveGender() + ". " + (on.Length > 0 ? "It lives on: " + on + "." : "It lives on no world installed here.");
			}
			double lo = 0, hi = 0;
			Habitat layer = s.Habitats.FirstOrDefault(h => h.Heights(b.bodyName, out lo, out hi));
			if (layer != null && !Catalogue.LayerWithin(s, b.bodyName, v.altitude, spawnRadius)) return "It lives in the air from " + Far(lo) + " to " + Far(hi) + " up. They are there once you are within " + Far(spawnRadius) + " of that.";
			if (layer == null && v.heightFromTerrain > (FromAbove(s) ? spawnHeight : spawnRadius)) return "You are too high. They are there once you are within " + Far(FromAbove(s) ? spawnHeight : spawnRadius) + " of the ground.";
			double alt = b.TerrainAltitude(lat, lon, true);
			if (layer == null && !Stands(b, s, alt)) return s.SeaFloor ? "It walks on the sea floor, at least 2 m under water." : s.Stats.WaterDepth > 0 ? "It lives at the waterline: go to a beach." : s.Stats.Medium != Medium.Water ? "This is open water, and it lives on land." : "It needs water at least " + Math.Round(s.Stats.SwimDepth + s.Stats.DepthRange + 2) + " m deep.";
			string why = catalogue.Why(s, b.bodyName, ScienceUtil.GetExperimentBiome(b, lat, lon), alt, lat, s.Stats.Medium != Medium.Water && InClearing(b, lat, lon), () => Slope(b, lat, lon), d => SeaWithin(b, lat, lon, d));
			if (why != null) return "Not where you are. " + why;
			double part = Province(b, s, lat, lon);
			if (part < 0.05) return "There are none in this part of " + b.displayName.LocalizeRemoveGender() + "'s " + ScienceUtil.GetExperimentBiome(b, lat, lon) + ". It lives in other parts of it: look 20 to 50 km further on.";
			int alive = herds.Sum(h => h.herd.AliveCount);
			if (alive + s.HerdMin > maxAnimals) return "It lives here, but there are " + alive.ToString("#,0") + " animals round you already, and " + maxAnimals.ToString("#,0") + " is the most.";
			double every = 1 / Math.Max(1e-6, Math.Min(1, Density(b, s, lat, lon) * part * densityScale * (player?.density ?? 1)));
			return "It lives here, but none are within " + Far(spawnRadius) + ". There is about one herd in every " + every.ToString(every < 10 ? "0.#" : "#,0", CultureInfo.InvariantCulture) + " km²: look further on.";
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
			ForgetSwarms(); empty.Clear(); lairs.Clear(); waiting.Clear(); cellTimer = 0;
			foreach (Visual v in visuals.Values) while (v.pool.Count > 0) { NearModel m = v.pool.Pop(); if (m.go != null) Destroy(m.go); }
			LoadAll(); KerbNetMarks(); frameBody = null;   // the models of this world load again in the background
			return "Read again: " + catalogue.Species.Count + " kinds of animals." + (bad.Length > 0 ? " No .cfg of its own beside the model:" + bad + "." : "") + (catalogue.Warnings.Count > 0 ? "\n" + string.Join("\n", catalogue.Warnings.Take(5).ToArray()) : "");
		}

		[KSPAddon(KSPAddon.Startup.Flight, false)]
		public sealed class Finder : MonoBehaviour
		{
			internal static Finder Instance;
			internal bool open; internal SpeciesDef who; internal string answer = "", said = "";
			ApplicationLauncherButton button; Texture2D icon; GUIStyle text; Rect at = new Rect(70f, 60f, 380f, 0f);
			Vector2 scroll; Vector3d? way; float shown, asked; bool here = true; double radius = 500; List<SpeciesDef> list; List<ConfigNode> own; Action next;

			void Start()
			{
				Instance = this; icon = Paw();
				GameEvents.onHideUI.Add(Hide); GameEvents.onShowUI.Add(Unhide);   // F2
				GameEvents.onGUIApplicationLauncherReady.Add(AddButton); if (ApplicationLauncher.Ready) AddButton();
			}
			bool hidden; void Hide() => hidden = true; void Unhide() => hidden = false;
			void AddButton() { if (button == null) button = ApplicationLauncher.Instance.AddModApplication(() => open = true, () => open = false, null, null, null, null, ApplicationLauncher.AppScenes.FLIGHT, icon); }
			void OnDestroy()
			{
				GameEvents.onHideUI.Remove(Hide); GameEvents.onShowUI.Remove(Unhide); GameEvents.onGUIApplicationLauncherReady.Remove(AddButton);
				if (button != null && ApplicationLauncher.Instance != null) ApplicationLauncher.Instance.RemoveModApplication(button);
				InputLockManager.RemoveControlLock("kfFinder"); Destroy(icon); if (Instance == this) Instance = null;
			}

			internal static Texture2D Paw()
			{
				var t = new Texture2D(38, 38, TextureFormat.RGBA32, false); var c = new[] { new Vector3(19, 13, 9), new Vector3(7, 20, 4), new Vector3(14, 29, 4.5f), new Vector3(24, 29, 4.5f), new Vector3(31, 20, 4) };
				for (int y = 0; y < 38; y++) for (int x = 0; x < 38; x++) t.SetPixel(x, y, new Color(0.85f, 0.9f, 0.7f, c.Max(o => Mathf.Clamp01(o.z - new Vector2(x - o.x, (y - o.y) * (o.z > 8 ? 1.3f : 1f)).magnitude + 0.5f))));
				t.Apply(); return t;
			}

			void Update()
			{
				Vector2 mouse = Input.mousePosition / Scale; mouse.y = Screen.height / Scale - mouse.y;   // the wheel scrolls the list, not the camera
				bool over = open && !hidden && at.Contains(mouse); if (over != locked) { locked = over; if (over) InputLockManager.SetControlLock(ControlTypes.CAMERACONTROLS, "kfFinder"); else InputLockManager.RemoveControlLock("kfFinder"); }
				Action now = next; next = null;
				try { now?.Invoke(); } catch (Exception e) { said = e.Message; Debug.LogWarning("[KerbinFauna] finder: " + e); }
				shown -= Time.unscaledDeltaTime;
				if ((open || shown > 0) && who != null && FaunaWorld.Instance != null && (asked -= Time.unscaledDeltaTime) < 0) { asked = 1f; answer = FaunaWorld.Instance.Where(who, out way); }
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
				said = "Some are ahead of you now, until you leave. Photos of them bring no science.";
			}

			/// <summary>One herd of this creature of the player's own, always here from now on.</summary>
			internal void LiveHere(ConfigNode n)
			{
				Vessel v = FlightGlobals.ActiveVessel; CultureInfo ci = CultureInfo.InvariantCulture; n = n.CreateCopy();
				if (!Stands(v.mainBody, who, v.mainBody.TerrainAltitude(v.latitude, v.longitude, true))) { said = who.SeaFloor ? "It needs the sea floor." : who.Stats.WaterDepth > 0 ? "It needs a beach." : who.Stats.Medium == Medium.Water ? "It needs deep water." : "It can't live on water."; return; }
				ConfigNode h = n.AddNode("HABITAT"); h.AddValue("body", v.mainBody.bodyName); h.AddValue("spot", v.latitude.ToString("F4", ci) + ", " + v.longitude.ToString("F4", ci) + ", " + radius.ToString("0", ci));
				if (!File.Exists(Path.ChangeExtension(GlbOf(n), ".cfg"))) { said = "Its .cfg isn't beside its model: add the spot there yourself."; return; }
				Keep(n); own = null;   // a second spot goes on top of this one
				who.Habitats.Add(new Habitat { Body = v.mainBody.bodyName, Spot = new[] { Math.Round(v.latitude, 4), Math.Round(v.longitude, 4), radius } }); asked = 0f;
				said = "Saved. A herd of them lives within " + Far(radius) + " of here from now on.";
			}

			// at the frame's end: what this frame draws is drawn by then, and the old models can go
			IEnumerator ReadAgain() { yield return new WaitForEndOfFrame(); string name = who?.Name; said = FaunaWorld.Instance.Reload(); list = null; own = null; who = catalogue.Species.Find(s => s.Name == name); }

			void OnGUI()
			{
				if (FaunaWorld.Instance == null || catalogue == null || hidden) return;
				float ui = Scale; Matrix4x4 was = GUI.matrix; GUI.skin = look != null ? look : look = CreatureEditor.KspSkin(); GUI.matrix = Matrix4x4.Scale(new Vector3(ui, ui, 1f));
				if (text == null) text = new GUIStyle(GUI.skin.label) { fontSize = 15, wordWrap = true, stretchWidth = true };
				if (shown > 0 && way != null)
				{
					Vector3 p = FlightCamera.fetch.mainCamera.WorldToScreenPoint(way.Value); bool front = p.z > 0f;
					float x = front ? Mathf.Clamp(p.x / ui, 90f, Screen.width / ui - 90f) : p.x > Screen.width / 2f ? 90f : Screen.width / ui - 90f, y = Mathf.Clamp((Screen.height - p.y) / ui, 80f, Screen.height / ui - 80f);
					GUI.Box(new Rect(x - 80f, y - 56f, 160f, 26f), Known(who) + "  " + Far((way.Value - FlightGlobals.ActiveVessel.GetWorldPos3D()).magnitude)); GUI.Label(new Rect(x - 5f, y - 30f, 20f, 26f), front ? "v" : "<>");
				}
				if (open) at = GUILayout.Window(GetInstanceID(), at, Window, "Why don't I see it?");
				GUI.matrix = was;
			}

			void Window(int id)
			{
				CelestialBody b = FlightGlobals.currentMainBody;
				if (list == null || !list.Contains(who) && who != null || Event.current.type == EventType.Layout && b.bodyName + here != listed) { list = catalogue.Species.Where(s => !here || catalogue.CanLiveOn(s, b.bodyName)).OrderBy(s => Known(s).StartsWith("Unknown ", StringComparison.Ordinal)).ThenBy(Known).ToList(); listed = b.bodyName + here; }
				GUILayout.Label("Pick an animal.", text);
				here = GUILayout.Toggle(here, " Only those of " + b.displayName.LocalizeRemoveGender());
				scroll = GUILayout.BeginScrollView(scroll, GUILayout.Height(220f));
				foreach (SpeciesDef s in list) if (GUILayout.Toggle(who == s, Known(s), GUI.skin.button) && who != s) { SpeciesDef pick = s; next = () => Ask(pick); }
				if (list.Count == 0) GUILayout.Label("No animal lives on this world.", text);
				GUILayout.EndScrollView();
				if (who != null)
				{
					GUILayout.Label(Known(who) + ": " + answer, text);
					GUILayout.BeginHorizontal();
					GUI.enabled = way != null; if (GUILayout.Button("Show me the way")) shown = 120f; GUI.enabled = true;
					if (FaunaParams.DebugPut() && GUILayout.Button("Put some here")) next = PutHere;   // a debug setting: it skips where they live
					if (FaunaParams.DebugPut() && Migrations(who) != null && GUILayout.Button("Send a migration past")) next = () => said = FaunaWorld.Instance.SendMigration(who) ? "Look up: they come from 400 m off." : "They fly to the equator, and here they have arrived.";
					GUILayout.EndHorizontal();
					ConfigNode n = (own ?? (own = WithGlb())).FirstOrDefault(x => x.GetValue("name") == who.Name);
					if (n != null)
					{
						GUILayout.BeginHorizontal(); GUILayout.Label("Within", text, GUILayout.Width(50f));
						foreach (double r in new[] { 100.0, 500, 2000 }) if (GUILayout.Toggle(radius == r, Far(r), GUI.skin.button)) radius = r;
						GUILayout.EndHorizontal();
						if (GUILayout.Button("Let a herd always live here")) next = () => LiveHere(n);
					}
				}
				if ((own ?? (own = WithGlb())).Count > 0 && GUILayout.Button("Read my creatures' files again")) next = () => StartCoroutine(ReadAgain());
				if (said.Length > 0) GUILayout.Label(said, text);
				if (GUILayout.Button("Close")) { open = false; if (button != null) button.SetFalse(false); }
				GUI.DragWindow();
			}
			static GUISkin look; string listed; bool locked; static float Scale => Screen.height / 1080f * Mathf.Clamp(GameSettings.UI_SCALE, 0.8f, 1.5f);
		}
	}
}
