using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using KerbinFauna.Logic;
using UnityEngine;

namespace KerbinFauna
{
	// Unattended in-game test, after Unkerbal Things' KKTestBoot. Does nothing unless GameData/KerbinFauna/kftest.flag exists; started by
	// work/kk/fauna-ksptest/run.ps1. Makes saves/kf_test, launches Kerbal 1, then per scene holds it on rails at a spot picked by biome,
	// logs the herds, times frames with fauna on and off, photographs the nearest herds, and finally writes summary.txt and DONE (or FAILED).
	[KSPAddon(KSPAddon.Startup.Instantly, true)]
	public class FaunaTestBoot : MonoBehaviour
	{
		void Awake()
		{
			string flag = Path.Combine(KSPUtil.ApplicationRootPath, "GameData/KerbinFauna/kftest.flag");
			if (File.Exists(flag))
			{
				var go = new GameObject("KF_TestDriver");
				DontDestroyOnLoad(go);
				go.AddComponent<FaunaTestDriver>().flag = flag;
			}
			Destroy(this);
		}
	}

	sealed class FaunaTestDriver : MonoBehaviour
	{
		internal string flag;
		string outDir;
		readonly StringBuilder sum = new StringBuilder();
		bool holding, holdSplashed, failed;
		double holdLat, holdLon, holdAlt;
		static readonly CultureInfo ci = CultureInfo.InvariantCulture;

		void Start() => StartCoroutine(Guard(Run()));

		// a coroutine exception still ends the run, with FAILED
		IEnumerator Guard(IEnumerator body)
		{
			while (true)
			{
				object cur;
				try { if (!body.MoveNext()) yield break; cur = body.Current; }
				catch (Exception e) { Fail(e.ToString()); yield break; }
				if (cur is IEnumerator nested) { yield return Guard(nested); if (failed) yield break; }
				else yield return cur;
			}
		}

		void Fail(string msg)
		{
			failed = true;
			Debug.LogError("[KF Test] " + msg);
			if (outDir != null) { File.WriteAllText(Path.Combine(outDir, "summary.txt"), sum.ToString()); File.WriteAllText(Path.Combine(outDir, "FAILED"), msg); }
			Application.Quit();
		}

		void Note(string s) { Debug.Log("[KF Test] " + s); sum.AppendLine(s); if (outDir != null) File.WriteAllText(Path.Combine(outDir, "summary.txt"), sum.ToString()); }

		static IEnumerator WaitFor(Func<bool> ok, float seconds, string what)
		{
			float end = Time.realtimeSinceStartup + seconds;
			while (!ok()) { if (Time.realtimeSinceStartup > end) throw new TimeoutException("waiting for " + what); yield return null; }
		}

		IEnumerator Run()
		{
			ConfigNode f = ConfigNode.Load(flag);
			outDir = f.GetValue("outDir");
			Directory.CreateDirectory(outDir);
			string scenes = f.GetValue("scenes") ?? "grass_day,mountain_day,grass_night,ocean,desert_day";
			Application.runInBackground = true;
			yield return WaitFor(() => HighLogic.LoadedScene == GameScenes.MAINMENU, 1800f, "main menu");
			yield return new WaitForSecondsRealtime(3f);
			if (scenes.Contains("editor")) yield return EditorScene(f.GetValue("glb"));
			if (scenes.Contains("swarms")) foreach (string g in f.GetValue("glb").Split(';')) yield return SwarmEditor(g);
			if (scenes.Contains("habitats")) yield return HabitatScene();
			if (scenes.Contains("layers")) yield return LayerEditor();
			if (scenes.Contains("soi")) yield return SoiEditor();
			if (scenes.Contains("kit")) yield return KitEditor();
			if (scenes.Contains("text")) yield return TextEditor();
			if (scenes.Contains("tour")) yield return EditorTour();
			if (scenes.Contains("guide")) yield return GuideScene(f.GetValue("glb").Split(';').Select(g => g.Split('=').Last()).ToArray());
			if (scenes == "editor" || scenes == "swarms" || scenes == "guide" || scenes == "habitats" || scenes == "text" || scenes == "tour") { Finish(); yield break; }
			const string save = "kf_test";
			Game game = GamePersistence.CreateNewGame(save, scenes.Contains("window") || scenes.Contains("photo") || scenes.Contains("bestiary") || scenes.Contains("rnd") || scenes.Contains("moments") ? Game.Modes.SCIENCE_SANDBOX : Game.Modes.SANDBOX, new GameParameters(), "Squad/Flags/default", GameScenes.SPACECENTER, EditorFacility.VAB);   // photo: R&D for the science
			HighLogic.CurrentGame = game;
			HighLogic.SaveFolder = save;
			GamePersistence.SaveGame(game, "persistent", save, SaveMode.OVERWRITE);
			game.Start();
			yield return WaitFor(() => HighLogic.LoadedScene == GameScenes.SPACECENTER, 600f, "space center");
			yield return new WaitForSecondsRealtime(3f);
			if (scenes.Contains("rnd")) { yield return RndScene(); if (scenes == "rnd") { Finish(); yield break; } }
			if (scenes.Contains("ksc")) { yield return KscScene(); if (scenes == "ksc") { Finish(); yield break; } }
			string craft = Path.Combine(KSPUtil.ApplicationRootPath, "Ships/VAB/Kerbal 1.craft");
			if (scenes.Contains("photo") || scenes.Contains("night") || scenes.Contains("moments") || scenes.Contains("variety")) craft = PhotoCraft(craft);   // "algaephoto" too
			else if (new[] { "strike", "push", "ram", "behaviour" }.Any(scenes.Contains)) craft = ContactCraft(craft);
			FlightDriver.StartWithNewLaunch(craft, "Squad/Flags/default", "LaunchPad", HighLogic.CurrentGame.CrewRoster.DefaultCrewForVessel(ConfigNode.Load(craft)));
			yield return WaitFor(() => HighLogic.LoadedSceneIsFlight && FlightGlobals.ready && FlightGlobals.ActiveVessel != null && FaunaWorld.Instance != null, 600f, "flight");
			yield return new WaitForSecondsRealtime(5f);
			Note(FaunaWorld.Instance.TestCatalogue());
			foreach (string s in scenes.Split(',').Where(x => x.Trim() != "ksc" && x.Trim() != "rnd")) if (s.Trim().StartsWith("obstacles", StringComparison.Ordinal)) yield return ObstacleScene(s.Trim()); else if (s.Trim() == "models") { FaunaWorld.Instance.TestModels(Note); yield return null; } else if (s.Trim() == "blooms") yield return BloomsScene(); else if (s.Trim() == "algaephoto") yield return AlgaePhotoScene(); else if (s.Trim() == "react") yield return ReactScene(); else if (s.Trim() == "swarmcost") yield return SwarmCostScene(); else if (s.Trim() == "way") yield return WayScene(); else if (s.Trim() == "sea") yield return SeaScene(); else if (s.Trim() == "glow") yield return GlowScene(); else if (s.Trim() == "lawns") yield return LawnScene(); else if (s.Trim() == "air") yield return AirScene(); else if (s.Trim() == "gathering") yield return GatheringScene(); else if (s.Trim() == "ants") yield return AntScene(); else if (s.Trim().StartsWith("plants", StringComparison.Ordinal)) yield return PlantScene(s.Contains(":"), s.Contains(":bitten")); else if (s.Trim().StartsWith("company", StringComparison.Ordinal)) yield return CompanyScene(s.Contains(":late")); else if (new[] { "strike", "push", "ram", "behaviour" }.Contains(s.Trim())) yield return ContactScene(s.Trim()); else if (s.Trim() == "window") yield return WindowScene(); else if (s.Trim() == "sound") yield return SoundScene(); else if (s.Trim() == "kit") yield return KitFlight(); else if (s.Trim() == "habit") yield return HabitScene(); else if (s.Trim() == "foot") yield return FootScene(); else if (s.Trim() == "placement") yield return PlacementScene(); else if (s.Trim() == "habitsave") yield return HabitSaveScene(); else if (s.Trim() == "finder") yield return FinderScene(); else if (s.Trim() == "windows") yield return WindowsScene(); else if (s.Trim() == "layers") yield return LayerFlight(); else if (s.Trim() == "load") yield return LoadScene(); else if (s.Trim() == "soi") yield return SoiFlight(); else if (s.Trim() != "editor" && s.Trim() != "swarms" && s.Trim() != "guide" && s.Trim() != "habitats" && s.Trim() != "text" && s.Trim() != "tour") yield return Scene(s.Trim());
			Finish();
		}

		void Finish()
		{
			Note("done");
			File.WriteAllText(Path.Combine(outDir, "DONE"), "ok");
			Application.Quit();
		}

		// the editor's help for beginners and experts: sample, unsaved work, another's ways, homes on worlds of their own, the map, spots, rename,
		// delete, a newer model file, the places of a world. Saves "Wanderer": on Mun by biome, Duna high up, and one spot 2 km west of the space centre
		IEnumerator GuideScene(string[] glbs)
		{
			string glb = glbs[0];
			Note("== guide"); FaunaWorld.CreatureEditor e = FaunaWorld.CreatureEditor.Instance; int n = 0; ConfigNode Home(string body) => e.node.GetNodes("HABITAT").First(h => h.GetValue("body") == body);
			IEnumerator Picture(string what) { yield return new WaitForSecondsRealtime(1.2f); ScreenCapture.CaptureScreenshot(Path.Combine(outDir, "guide-" + n++.ToString("00") + "-" + what + ".png")); yield return new WaitForSecondsRealtime(0.4f); }
			void Check(string what, bool ok) => Note((ok ? "  ok: " : "  WRONG: ") + what);
			CelestialBody World(string name) => PSystemManager.Instance.localBodies.Find(b => b.bodyName == name);
			e.Open(); yield return Picture("start");
			foreach (string g in glbs.Skip(1)) { e.Import(g); if (e.node == null) { Note("  " + e.status); continue; } e.Show("walk"); yield return new WaitForSecondsRealtime(2.5f); float walk = e.slide; e.Show("run"); yield return new WaitForSecondsRealtime(2.5f); Note("  sample? " + Path.GetFileName(g) + ": feet off walking " + walk.ToString("F2", ci) + ", running " + e.slide.ToString("F2", ci)); }
			e.TrySample(); if (e.node == null) throw new Exception("no sample: " + e.status);
			yield return Picture("sample"); Check("nothing missing but maybe a home: \"" + e.Missing() + "\"", !e.Missing().Contains("animation")); Check("not unsaved yet", !e.Unsaved);
			// the feet: found, one clicked away and back again, then ten thousand of them
			Check("in KSP's own bar", e.InBar); e.tab = 0; e.Footing(true); yield return Picture("feet"); int found = e.FeetNow.Length; Check("feet found: " + string.Join(", ", e.FeetNow), found >= 2);
			string gone1 = null; foreach (string f in e.FeetNow) { Vector3 p = e.FootAt(f); if (!e.ClickFoot(p)) continue; Note("  click on " + f + ": " + string.Join(", ", e.node.GetNode("MODEL").GetValues("feet"))); if (e.node.GetNode("MODEL").GetValue("feet").Split(',').Length < found) { gone1 = f; e.Rebuild(); yield return Picture("foot-gone"); Check("a green one clicked is gone: " + f, e.FeetNow.Length == found - 1 && !e.FeetNow.Contains(f)); e.ClickFoot(p); e.Rebuild(); yield return Picture("foot-back"); Check("clicked again it is back: " + string.Join(", ", e.FeetNow), e.FeetNow.Length == found); break; } e.node.GetNode("MODEL").RemoveValue("feet"); }
			Check("one foot could be clicked", gone1 != null); e.node.GetNode("MODEL").RemoveValue("feet"); e.Rebuild(); e.Footing(false);
			string few = e.node.GetValue("herdMax"); e.node.SetValue("herdMax", "10000", true); e.Rebuild(); e.tab = 3; e.Gather(); yield return new WaitForSecondsRealtime(3f); float t0 = Time.realtimeSinceStartup; int f0 = Time.frameCount; yield return Picture("herd-10000");
			Check("a herd of " + e.Herding + " at " + ((Time.frameCount - f0) / (Time.realtimeSinceStartup - t0)).ToString("F0", ci) + " pictures a second", e.Herding == 10000); e.zoom = 0.15f; yield return Picture("herd-10000-near"); e.zoom = 1f; e.Show("walk");
			if (few != null) e.node.SetValue("herdMax", few, true); else e.node.RemoveValue("herdMax"); e.Rebuild();
			float mass = float.Parse(e.node.GetValue("mass"), ci); e.Size(3f); e.Rebuild(); Check("weight follows the size: " + mass + " -> " + e.node.GetValue("mass"), float.Parse(e.node.GetValue("mass"), ci) > 2 * mass);
			e.node.SetValue("mass", "77", true); e.Size(2f); e.Rebuild(); Check("a weight set by hand stays", e.node.GetValue("mass") == "77");
			bool gone = false; e.Leave(() => gone = true); Check("asks before unsaved work goes", !gone && e.leaving != null); yield return Picture("unsaved"); e.leaving = null;
			string kept = Path.Combine(KSPUtil.ApplicationRootPath, "GameData/KerbinFauna/PluginData/unsaved.cfg"); Check("a copy of it on the disk", File.Exists(kept));
			e.Close(); e.Open(); yield return Picture("go-on"); ConfigNode d = ConfigNode.Load(kept); e.Edit(d.GetNode("FAUNA_SPECIES"), d.GetValue("file")); Check("taken up again, still unsaved", e.node.GetValue("mass") == "77" && e.Unsaved);
			e.tab = 3; e.copying = true; yield return Picture("behave-like"); e.copying = false; e.every = true; yield return Picture("all-settings"); e.every = false;
			e.node.SetValue("diet", "predator", true); e.Rebuild(); yield return Picture("prey"); e.node.SetValue("diet", "grazer", true);
			e.tab = 2; yield return Picture("detail"); e.advanced = true; yield return Picture("detail-advanced"); e.advanced = false;
			e.tab = 4; foreach (ConfigNode h in e.node.GetNodes("HABITAT")) h.SetValue("density", "0.3", true);
			float t = Time.realtimeSinceStartup; e.looking = "Kerbin"; e.Rebuild(); yield return null; yield return null; yield return WaitFor(() => !e.mapping, 120f, "the map"); Note("  Kerbin's map after " + (Time.realtimeSinceStartup - t).ToString("F1", ci) + " s, lives on " + e.fits + " %"); yield return Picture("map-kerbin");
			e.Settle(World("Mun")).SetValue("biomes", "Midlands", true); e.Settle(World("Duna")).SetValue("minAltitude", "3000", true); Home("Mun").SetValue("density", "0.5", true);
			CelestialBody kerbin = World("Kerbin"); double west = -74.557 - 2000 / kerbin.Radius * (180 / Math.PI); e.Spot(kerbin, -0.097, west);
			foreach (string w in new[] { "Mun", "Duna" }) { e.looking = w; e.Rebuild(); yield return null; yield return null; yield return WaitFor(() => !e.mapping, 120f, "the map"); yield return Picture("map-" + w); Note("  " + w + ": lives on " + e.fits + " %"); }
			Check("every world keeps its own numbers", Home("Mun").GetValue("density") == "0.5" && Home("Duna").GetValue("density") == "0.3" && Home("Duna").GetValue("minAltitude") == "3000" && !Home("Mun").HasValue("minAltitude"));
			e.looking = null; e.placing = true; e.Table(World("Duna")); yield return Picture("places"); e.placing = false;
			e.node.SetValue("title", "Rover", true); e.Rebuild(); Check("saved: " + e.Save("KFGuide/Rover/Rover.glb"), true); e.Rebuild(); Check("saved is saved", !e.Unsaved && !File.Exists(kept));
			string more = Path.Combine(KSPUtil.ApplicationRootPath, "GameData/KFGuide/Rover/Rover.cfg"); File.AppendAllText(more, "\nKF_OTHER\n{\n\tkeep = me\n}\n"); e.Save("KFGuide/Rover/Rover.glb"); Check("what else a file holds stays when saving", File.ReadAllText(more).Contains("keep = me"));
			ConfigNode alone = ConfigNode.Load(more); alone.RemoveNodes("KF_OTHER"); alone.Save(more);
			e.node.SetValue("title", "Wanderer", true); e.Rebuild(); e.tab = 5; yield return Picture("rename"); ConfigNode old = e.Made().Find(x => x.GetValue("name") == "Rover"); e.Save("KFGuide/Wanderer/Wanderer.glb"); e.Delete(old); e.Rebuild();
			Check("renamed: the old one is gone, the new one there", !Directory.Exists(Path.Combine(KSPUtil.ApplicationRootPath, "GameData/KFGuide/Rover")) && File.Exists(Path.Combine(KSPUtil.ApplicationRootPath, "GameData/KFGuide/Wanderer/Wanderer.cfg")) && !e.Made().Exists(x => x.GetValue("name") == "Rover") && e.node != null);
			string size = e.node.GetValue("size"); e.Swap(glb); e.Rebuild(); Note("  another model file: " + e.status); Check("its length stays", e.node.GetValue("size").Split(',')[2] == size.Split(',')[2]); e.tab = 0; yield return Picture("other-model");
			File.SetLastWriteTimeUtc(glb, DateTime.UtcNow.AddSeconds(-5)); yield return new WaitForSecondsRealtime(2.5f); Check("exported again, in by itself: " + e.status, e.status.StartsWith("The model file changed", StringComparison.Ordinal));
			// a name without Latin letters, twice; a file kept short
			e.Edit(e.Made().Find(x => x.GetValue("name") == "Wanderer")); e.node.SetValue("title", "Лиса", true); string fox = e.FileName("Лиса"); e.Save("KFGuide/" + fox + "/" + fox + ".glb"); e.Rebuild();
			Check("a Cyrillic name saves as " + fox + ", another gets " + e.FileName("Волк"), fox == "Creature1" && e.FileName("Лиса") == "Creature1" && e.FileName("Волк") == "Creature2" && e.Made().Exists(x => x.GetValue("title") == "Лиса"));
			e.Delete(e.Made().Find(x => x.GetValue("name") == fox)); string bin = Path.Combine(KSPUtil.ApplicationRootPath, "GameData/KerbinFauna/PluginData/Deleted");
			Check("deleted, kept in PluginData/Deleted", Directory.Exists(bin) && Directory.GetDirectories(bin, fox + "-*").Any(x => Directory.GetFiles(x, "*.glb").Length == 1 && Directory.GetFiles(x, "*.cfg").Length == 1));
			Directory.Delete(bin, true); foreach (string g in glbs.Where(g => g.Contains("goldfish"))) { e.Import(g); Check("a heavy model is slimmed: " + e.status, e.node.GetNode("MODEL").GetValue("triangles") == "8000"); yield return Picture("heavy"); }
			e.leaving = null; e.Edit(e.Made().Find(x => x.GetValue("name") == "Wanderer")); e.choosing = true; yield return Picture("my-creatures"); e.choosing = false; e.Close(); yield return new WaitForSecondsRealtime(1f);
		}

		// "Why don't I see it?" in flight: the answers at the pad and at the Wanderer's spot, animals put there, a home given, files read again
		// every window of a flight as a player sees it: the settings pages, "Why don't I see it?" before and after an animal is known
		IEnumerator WindowsScene()
		{
			Note("== windows"); FaunaWorld w = FaunaWorld.Instance; FaunaWorld.Finder f = FaunaWorld.Finder.Instance; int n = 0;
			IEnumerator Picture(string what) { yield return new WaitForSecondsRealtime(1.5f); ScreenCapture.CaptureScreenshot(Path.Combine(outDir, "windows-" + n++.ToString("00") + "-" + what + ".png")); yield return new WaitForSecondsRealtime(0.4f); }
			yield return new WaitForSecondsRealtime(4f);
			DifficultyOptionsMenu menu = DifficultyOptionsMenu.Create(HighLogic.CurrentGame.Mode, HighLogic.CurrentGame.Parameters, false, (p, changed) => { });
			var section = typeof(DifficultyOptionsMenu).GetField("currentSection", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
			yield return new WaitForSecondsRealtime(1f); section.SetValue(menu, "Kerbin Fauna"); yield return Picture("settings");
			foreach (UnityEngine.UI.ScrollRect r in FindObjectsOfType<UnityEngine.UI.ScrollRect>()) r.verticalNormalizedPosition = 0f;
			yield return Picture("settings-end");
			foreach (PopupDialog d in FindObjectsOfType<PopupDialog>()) d.Dismiss();
			Destroy(menu.gameObject); yield return new WaitForSecondsRealtime(1f);
			f.open = true; yield return Picture("finder-open"); f.Ask(w.TestSpecies("strider")); yield return Picture("finder-unmet");
			foreach (string s in new[] { "strider", "gyrewing", "potbelly", "hornling", "flitter" }) Bestiary.Met(w.TestSpecies(s), "Grasslands");
			foreach (string s in new[] { "strider", "gyrewing", "potbelly", "hornling", "flitter" }) { f.Ask(w.TestSpecies(s)); yield return Picture("finder-" + s); }
			f.Ask(w.TestSpecies("strider")); f.PutHere(); yield return Picture("finder-put"); f.open = false;
			FlightDriver.SetPause(true); yield return Picture("paused"); FlightDriver.SetPause(false);
		}

		IEnumerator FinderScene()
		{
			Note("== finder"); FaunaWorld w = FaunaWorld.Instance; FaunaWorld.Finder f = FaunaWorld.Finder.Instance; CelestialBody kerbin = FlightGlobals.GetHomeBody(); Vector3d? way; int n = 0;
			IEnumerator Picture(string what) { yield return new WaitForSecondsRealtime(1.5f); ScreenCapture.CaptureScreenshot(Path.Combine(outDir, "finder-" + n++.ToString("00") + "-" + what + ".png")); yield return new WaitForSecondsRealtime(0.4f); }
			void Check(string what, bool ok) => Note((ok ? "  ok: " : "  WRONG: ") + what);
			yield return new WaitForSecondsRealtime(4f);
			foreach (string s in new[] { "Wanderer", "strider", "dunewing", "lumenfin", "gloamer" }) { SpeciesDef sp = w.TestSpecies(s); Note("  " + s + ": " + (sp == null ? "not there" : w.Where(sp, out way))); }
			SpeciesDef me = w.TestSpecies("Wanderer"); if (me == null) yield break;
			Game.Modes mode = HighLogic.CurrentGame.Mode; HighLogic.CurrentGame.Mode = Game.Modes.CAREER; SpeciesDef unmet = w.TestSpecies("gyrewing"); Bestiary.Entries.Remove(unmet.Name);
			string hidden = FaunaWorld.Known(unmet); Bestiary.Met(unmet, "Shores"); Check("not met yet: \"" + hidden + "\", met: \"" + FaunaWorld.Known(unmet) + "\"", hidden.StartsWith("Unknown animal") && FaunaWorld.Known(unmet) == unmet.Title);
			Bestiary.Entries.Remove(unmet.Name); HighLogic.CurrentGame.Mode = mode;
			string a = w.Where(me, out way); Check("the herd of the spot, 2 km west of the pad", w.TestHerds(FlightGlobals.ActiveVessel.GetWorldPos3D()).Any(l => l.Contains("Wanderer") && l.Contains("spot")));
			f.open = true; f.Ask(me); yield return Picture("pad"); f.Ask(w.TestSpecies("dunewing")); yield return Picture("not-here");
			f.Ask(w.TestSpecies("strider")); f.PutHere(); Note("  put: " + f.said); yield return Picture("put"); Vector3d ours = w.TestNearestAnimal("strider", FlightGlobals.ActiveVessel.GetWorldPos3D()); yield return Shot("finder-put-near", ours, (FlightGlobals.ActiveVessel.GetWorldPos3D() - ours).normalized * 9 + (ours - kerbin.position).normalized * 3); a = w.Where(w.TestSpecies("strider"), out way); Check("put ones are found: " + a, way != null && (way.Value - FlightGlobals.ActiveVessel.GetWorldPos3D()).magnitude < 500);
			var seen = new List<FaunaWorld.Subject>(); w.Subjects(FlightGlobals.ActiveVessel.GetWorldPos3D(), 200, seen); Check("no science from them", !seen.Any(s => s.sp.Name == "strider"));
			f.Ask(me); ConfigNode mine = FaunaWorld.WithGlb().Find(x => x.GetValue("name") == "Wanderer"); f.LiveHere(mine); Note("  home: " + f.said); yield return new WaitForSecondsRealtime(3f); a = w.Where(me, out way); Check("lives here now: " + a, way != null && (way.Value - FlightGlobals.ActiveVessel.GetWorldPos3D()).magnitude < 700); yield return Picture("home");
			f.LiveHere(FaunaWorld.WithGlb().Find(x => x.GetValue("name") == "Wanderer"));
			string cfg = Path.Combine(KSPUtil.ApplicationRootPath, "GameData/KFGuide/Wanderer/Wanderer.cfg"); Check("two homes given, two in the file besides the editor's", System.Text.RegularExpressions.Regex.Matches(File.ReadAllText(cfg), "spot =").Count == 3); File.WriteAllText(cfg, File.ReadAllText(cfg).Replace("title = Wanderer", "title = Changed by hand"));
			yield return new WaitForEndOfFrame(); float t = Time.realtimeSinceStartup; Note("  " + w.Reload() + " (" + (Time.realtimeSinceStartup - t).ToString("F1", ci) + " s)"); Check("the file's change counts", w.TestSpecies("Wanderer")?.Title == "Changed by hand"); f.Ask(w.TestSpecies("Wanderer")); yield return Picture("read-again"); f.open = false;
			for (int k = 0; k < 5; k++) { yield return new WaitForEndOfFrame(); w.Reload(); yield return new WaitForSecondsRealtime(2f); GC.Collect(); Note("  read again: " + UnityEngine.Profiling.Profiler.GetTotalAllocatedMemoryLong() / 1048576 + " MB in Unity"); }
			File.WriteAllText(cfg, System.Text.RegularExpressions.Regex.Replace(File.ReadAllText(cfg), "herdM(in|ax) = \\d+", "herdM$1 = 10000")); yield return new WaitForEndOfFrame(); t = Time.realtimeSinceStartup; w.Reload(); yield return new WaitForSecondsRealtime(6f);
			t = Time.realtimeSinceStartup; int frames = Time.frameCount; yield return new WaitForSecondsRealtime(4f); Note("  with the big herd: " + ((Time.realtimeSinceStartup - t) * 1000 / (Time.frameCount - frames)).ToString("F1", ci) + " ms a picture; " + string.Join(" | ", w.TestHerds(FlightGlobals.ActiveVessel.GetWorldPos3D()).Where(l => l.Contains("Wanderer")).ToArray()));
			Vector3d big; if (w.TestHerdCentre(0, FlightGlobals.ActiveVessel.GetWorldPos3D() + 2000 * Vector3d.Cross(FlightGlobals.ActiveVessel.GetWorldPos3D() - kerbin.position, Vector3d.up).normalized, out _, out big, "Wanderer")) { yield return Shot("finder-herd-10000", big, (FlightGlobals.ActiveVessel.GetWorldPos3D() - big).normalized * 60 + (big - kerbin.position).normalized * 25); t = Time.realtimeSinceStartup; frames = Time.frameCount; FlightCamera.fetch.DeactivateUpdate(); for (int k = 0; k < 120; k++) { Aim(big, (FlightGlobals.ActiveVessel.GetWorldPos3D() - big).normalized * 60 + (big - kerbin.position).normalized * 25); yield return null; } Note("  looking at it: " + ((Time.realtimeSinceStartup - t) * 1000 / (Time.frameCount - frames)).ToString("F1", ci) + " ms a picture"); FlightCamera.fetch.ActivateUpdate(); }
			File.WriteAllBytes(Path.ChangeExtension(cfg, ".glb"), new byte[] { 1, 2, 3 }); yield return new WaitForEndOfFrame(); w.Reload(); Check("a broken model: a capsule, the others live", w.TestSpecies("Wanderer") != null && w.TestHasModel("strider"));
		}

		// the creature editor at the main menu: a .glb taken in, every tab and act photographed, saved, opened again, packed
		IEnumerator EditorScene(string glb)
		{
			Note("== editor: " + glb);
			FaunaWorld.CreatureEditor e = FaunaWorld.CreatureEditor.Instance; int n = 0;
			IEnumerator Picture(string name) { yield return new WaitForSecondsRealtime(1.5f); ScreenCapture.CaptureScreenshot(Path.Combine(outDir, "editor-" + n++.ToString("00") + "-" + name + ".png")); yield return new WaitForSecondsRealtime(0.5f); }
			yield return Picture("menu");
			e.Open(); yield return Picture("empty");
			float t = Time.realtimeSinceStartup; e.Import(glb);
			Note("import " + (Time.realtimeSinceStartup - t).ToString("F1", ci) + " s; status: " + e.status);
			if (e.node == null) throw new Exception("import failed: " + e.status);
			for (int k = 0; k < 6; k++) { e.tab = k; yield return Picture("tab" + k); }
			foreach (string r in new[] { "idle", "walk", "run", "graze", "rest", "die" }) { e.Show(r); yield return Picture(r); Note(r + ": feet off by " + e.slide.ToString("F2", ci)); }
			foreach (float s in new[] { 25f, -25f }) { e.Show("walk"); e.slope = s; yield return Picture("slope" + s); Note("slope " + s + ": feet off by " + e.slide.ToString("F2", ci)); e.Gather(); yield return Picture("herd-slope" + s); }
			e.slope = 0f;
			e.Show("walk"); e.tab = 2; e.side = true; yield return Picture("levels"); e.side = false;
			e.Gather(); yield return Picture("herd");
			// filmed: turning, the gaits, a slope, the levels far off, a herd
			filming = true; StartCoroutine(ViewFilm("editor")); e.tab = 1;
			IEnumerator Frames(int count, Action<float> each) { for (int k = 0; k < count; k++) { each((float)k / count); yield return null; } }
			e.Show("walk"); yield return Frames(90, u => e.yaw = 120f + 90f * u);
			e.Show("run"); yield return Frames(75, u => { });
			e.Show("walk"); yield return Frames(90, u => e.slope = 25f * Mathf.Min(1f, 2f * u));
			e.tab = 2; yield return Frames(90, u => e.zoom = Mathf.Pow(14f, u)); e.zoom = 1f; e.slope = 0f;
			e.side = true; yield return Frames(75, u => { }); e.side = false;
			e.tab = 3; e.Gather(); yield return Frames(90, u => { }); e.Scare(); yield return Frames(120, u => { });
			filming = false; yield return null;
			string id = e.node.GetValue("name"), target = "KFEditorTest/" + id + "/" + id + ".glb";
			Note("saved: " + e.Save(target) + "; " + e.status);
			ConfigNode made = e.Made().Find(x => x.GetValue("name") == id);
			e.Edit(made); e.tab = 5; yield return Picture("opened-again");
			Note("same after opening again: " + (e.node.ToString() == made.ToString()));
			e.packName = "Test Animals"; Note("pack: " + e.Pack(new List<ConfigNode> { made }) + "; " + e.status);
			yield return Picture("packed");
			e.Close(); yield return Picture("closed");
		}

		// the same for a swarm: "name=model.glb", a bird (it has a flying clip) or a fish. Made a swarm, its speed tested at 600 triangles, with the
		// whole model and with what the editor says fits; filmed; given homes on other worlds; saved
		// the editor's bird and fish samples where they live: the flock over Parallax's wood (if installed), sent to land and roosting;
		// the school under the sea with KSP's underwater fog
		IEnumerator HabitatScene()
		{
			Note("== habitats"); FaunaWorld.CreatureEditor e = FaunaWorld.CreatureEditor.Instance; int n = 0;
			IEnumerator Picture(string what) { yield return new WaitForSecondsRealtime(1.5f); ScreenCapture.CaptureScreenshot(Path.Combine(outDir, "habitat-" + n++.ToString("00") + "-" + what + ".png")); yield return new WaitForSecondsRealtime(0.5f); }
			IEnumerator Frames(int count, Action<float> each) { for (int k = 0; k < count; k++) { each((float)k / count); yield return null; } }
			void Check(string what, bool ok) => Note((ok ? "  ok: " : "  WRONG: ") + what);
			e.Open(); e.TrySample(1); if (e.node == null) throw new Exception("no bird sample: " + e.status);
			Check("the bird sample is a flier with a flock: " + e.node.GetValue("medium") + ", " + e.TestSwarm(), e.node.GetValue("medium") == "air" && e.TestBirds != null);
			Note("  Parallax's trees here: " + FaunaWorld.CreatureEditor.CanWood);
			if (FaunaWorld.CreatureEditor.CanWood) { e.trees = true; e.Gather(); }
			e.zoom = 2.5f; e.tab = 3; yield return Picture("bird-flying");
			filming = true; StartCoroutine(ViewFilm("habitat-bird"));
			yield return Frames(150, u => e.yaw = 120f + 40f * u);
			e.TestBirds.ModeLeft = 0f;   // land now
			yield return Frames(900, u => e.yaw = 160f + 80f * u);
			BirdFlock f = e.TestBirds; Note("  " + e.TestTrees + " oaks; the flock " + f.Now + ", " + f.Grounded + " of " + f.Alive + " down, " + f.Perched + " with a branch");
			if (FaunaWorld.CreatureEditor.CanWood) Check("birds roost in the oaks", e.TestTrees > 50 && f.Perched > 0);
			e.zoom = 0.8f; yield return Frames(240, u => e.yaw = 240f + 40f * u); e.Scare(); yield return Frames(240, u => { });
			filming = false; yield return null; e.zoom = 0.8f; yield return Picture("bird-roost");
			e.TrySample(2); if (e.node == null) throw new Exception("no fish sample: " + e.status);
			Check("the fish sample is a swimmer with a school: " + e.node.GetValue("medium") + ", " + e.TestSwarm(), e.node.GetValue("medium") == "water");
			yield return new WaitForSecondsRealtime(3f);
			Check("KSP's underwater fog is on", Shader.GetGlobalVector("_LocalCameraDir").w > 0.5f && Shader.GetGlobalColor("_UnderwaterFogColor").b > 0.1f);
			e.zoom = 1f; yield return Picture("fish-school");
			filming = true; StartCoroutine(ViewFilm("habitat-fish"));
			yield return Frames(240, u => e.yaw = 120f + 60f * u); yield return Frames(90, u => e.zoom = Mathf.Lerp(1f, 0.35f, u)); e.Scare(); yield return Frames(240, u => { }); yield return Frames(120, u => e.pitch = Mathf.Lerp(12f, -5f, u));
			filming = false; yield return null; yield return Picture("fish-close");
			e.TrySample(0); yield return new WaitForSecondsRealtime(1f); Check("back on land: no fog", Shader.GetGlobalVector("_LocalCameraDir").w < 0.5f);
			e.Close();
		}

		// the first flight's load (every model measured, PluginData/measured.cfg written), then the same read again from that file:
		// both times, and every species' feet, lift and tilt the same to the last bit
		IEnumerator LoadScene()
		{
			Note("== load");
			yield return WaitFor(() => !FaunaWorld.Loading, 300f, "the models loading");
			double cold = FaunaWorld.LoadSeconds, worst = FaunaWorld.LoadWorstMs; var first = FaunaWorld.TestStands();
			Note("  first flight, in the background: " + cold.ToString("F1", ci) + " s for " + first.Count + " species, the longest frame " + worst.ToString("F0", ci) + " ms");
			Note((worst < 150 ? "  ok: " : "  WRONG: ") + "no long stall while loading (" + worst.ToString("F0", ci) + " ms)");
			yield return new WaitForSecondsRealtime(2f);
			Note("  " + FaunaWorld.Instance.Reload().Split('\n')[0]);
			yield return new WaitForSecondsRealtime(2f);
			yield return WaitFor(() => !FaunaWorld.Loading, 300f, "the models loading again");
			double warm = FaunaWorld.LoadSeconds; var again = FaunaWorld.TestStands();
			Note("  read again, in the background: " + warm.ToString("F1", ci) + " s");
			var differ = first.Keys.Where(k => again.ContainsKey(k) && again[k] != first[k]).ToList();   // a reload queues this world's kinds only
			foreach (string k in differ.Take(5)) Note("    " + k + ": " + first[k] + "  ->  " + (again.ContainsKey(k) ? again[k] : "gone"));
			Note((differ.Count == 0 ? "  ok: " : "  WRONG: ") + "every species stands the same from the file (" + (first.Count - differ.Count) + " of " + first.Count + ")");
			var here = FaunaWorld.Instance.TestLoaded().Where(n => first.ContainsKey(n)).ToList();
			Note((first.Keys.Count(k => again.ContainsKey(k)) >= again.Count && again.Count > 0 ? "  ok: " : "  WRONG: ") + "this world's kinds loaded again (" + again.Count + " of " + first.Count + "; kinds of other worlds wait for their world)");
		}

		// a creature of the Mun only (the sample creature as "Munling"): not loaded on Kerbin, loaded once the Mun is ahead on the map
		IEnumerator SoiEditor()
		{
			Note("== soi: editor"); FaunaWorld.CreatureEditor e = FaunaWorld.CreatureEditor.Instance;
			e.Open(); e.TrySample(0); if (e.node == null) throw new Exception("no sample: " + e.status);
			e.node.SetValue("title", "Munling", true); e.node.RemoveNodes("HABITAT");
			e.Settle(PSystemManager.Instance.localBodies.Find(b => b.bodyName == "Mun")).SetValue("density", "3", true);
			Note("  saved: " + e.Save("KFEditorTest/Munling/Munling.glb") + "; " + e.status); e.Close();
			yield return null;
		}

		// the craft on the Mun's own path, 13 degrees behind and a little lower: an encounter on the map; the Munling loads before
		// arrival; on the Mun its herds come; Kerbin's models go after a while there (shortened to 20 s)
		IEnumerator SoiFlight()
		{
			FaunaWorld w = FaunaWorld.Instance; Note("== soi");
			yield return WaitFor(() => !FaunaWorld.Loading, 300f, "Kerbin's models");
			w.Reload();   // the Munling, new, was measured at the start (KSP's loading screen); read again, it waits for its world
			yield return new WaitForSecondsRealtime(3f);
			yield return WaitFor(() => !FaunaWorld.Loading, 300f, "Kerbin's models again");
			int kerbin = w.TestLoaded().Count;
			Note((!w.TestLoaded().Contains("Munling") ? "  ok: " : "  WRONG: ") + "on Kerbin " + kerbin + " kinds loaded, not the Munling");
			CelestialBody mun = FlightGlobals.GetBodyByName("Mun"), home = FlightGlobals.GetHomeBody(); Orbit mo = mun.orbit;
			holding = false; Vessel cv = FlightGlobals.ActiveVessel;
			FlightGlobals.fetch.SetShipOrbit(FlightGlobals.Bodies.IndexOf(home), mo.eccentricity, mo.semiMajorAxis * 0.97, mo.inclination, mo.LAN, mo.meanAnomaly - 12 * Math.PI / 180, mo.argumentOfPeriapsis, 0);
			cv.Landed = false; cv.Splashed = false; cv.situation = Vessel.Situations.ORBITING;   // the test hold left it "landed": KSP plans no path for that
			string path = "";
			for (float t = 0; t < 60 && !w.TestLoaded().Contains("Munling"); t += 1)
			{
				yield return new WaitForSecondsRealtime(1f);
				path = ""; int n = 0; for (Orbit o = cv.orbit; o != null && n < 6; o = o.nextPatch, n++) { path += (o.referenceBody?.bodyName ?? "?") + (o.activePatch ? "" : "(inactive)") + " " + o.patchEndTransition + "; "; if (!o.activePatch) break; }
			}
			Note("  the path: " + path + " situation " + cv.situation + ", mean anomaly behind the Mun " + ((mo.meanAnomaly - cv.orbit.meanAnomaly) * 180 / Math.PI).ToString("F1", ci) + " deg");
			Note((w.TestLoaded().Contains("Munling") ? "  ok: " : "  WRONG: ") + "the Munling loaded while still on Kerbin's side (" + FlightGlobals.ActiveVessel.mainBody.bodyName + ")");
			FaunaWorld.UnloadAfter = 20;
			double lat = 0, lon = 0;
			if (!Find(w, mun, w.TestSpecies("Munling"), 0, out lat, out lon)) Note("  WRONG: no Munling place on the Mun");
			Hold(mun, lat, lon, false); FlightGlobals.fetch.SetVesselPosition(FlightGlobals.Bodies.IndexOf(mun), lat, lon, 5.0, Vector3.zero, false, true); KeepHold();
			yield return WaitFor(() => FlightGlobals.ActiveVessel != null && FlightGlobals.ActiveVessel.mainBody == mun, 60f, "reaching the Mun");
			yield return new WaitForSecondsRealtime(10f);
			Note("  on the Mun: " + string.Join("; ", w.TestHerds(FlightGlobals.ActiveVessel.GetWorldPos3D()).Take(3).ToArray()));
			Note((w.TestHerds(FlightGlobals.ActiveVessel.GetWorldPos3D()).Any(l => l.Contains("Munling")) ? "  ok: " : "  WRONG: ") + "Munlings on the Mun");
			yield return new WaitForSecondsRealtime(35f);
			int left = w.TestLoaded().Count;
			Note((left < kerbin ? "  ok: " : "  WRONG: ") + "Kerbin's models freed after a while on the Mun: " + left + " kinds loaded (" + string.Join(", ", w.TestLoaded().ToArray()) + ")");
			FaunaWorld.UnloadAfter = 300;
			yield return Film("soi-mun", () => FlightGlobals.ActiveVessel.GetWorldPos3D(), t => (Vector3d)(Quaternion.AngleAxis((float)(4 * t), (Vector3)(FlightGlobals.ActiveVessel.GetWorldPos3D() - mun.position).normalized) * Vector3.forward) * 30 + (FlightGlobals.ActiveVessel.GetWorldPos3D() - mun.position).normalized * 8, 8f);
		}

		// layers of air: the bird sample as "Skybird", homes only in the air (2-3 km over Kerbin's grasslands; Jool, which has no ground, at once), the height graph, the summary before saving
		IEnumerator LayerEditor()
		{
			Note("== layers: editor"); FaunaWorld.CreatureEditor e = FaunaWorld.CreatureEditor.Instance; int n = 0;
			IEnumerator Picture(string what) { yield return new WaitForSecondsRealtime(1.5f); ScreenCapture.CaptureScreenshot(Path.Combine(outDir, "layers-" + n++.ToString("00") + "-" + what + ".png")); yield return new WaitForSecondsRealtime(0.5f); }
			void Check(string what, bool ok) => Note((ok ? "  ok: " : "  WRONG: ") + what);
			e.Open(); e.TrySample(1); if (e.node == null) throw new Exception("no bird sample: " + e.status);
			e.node.SetValue("title", "Skybird", true); e.node.RemoveNodes("HABITAT");
			CelestialBody kerbin = PSystemManager.Instance.localBodies.Find(b => b.isHomeWorld), jool = PSystemManager.Instance.localBodies.Find(b => b.bodyName == "Jool");
			ConfigNode hk = e.Settle(kerbin), hj = e.Settle(jool);
			Check("Jool, without ground, gets a layer of air at once: " + hj.GetValue("minHeight") + " to " + hj.GetValue("maxHeight") + " m", hj.HasValue("minHeight") && !hj.HasValue("minAltitude"));
			Check("Kerbin, with ground, does not", !hk.HasValue("minHeight"));
			FaunaWorld.CreatureEditor.AirLayer(hk, kerbin, true); hk.SetValue("minHeight", "2000", true); hk.SetValue("maxHeight", "3000", true); hk.SetValue("biomes", "Grasslands", true);
			hk.SetValue("density", "2", true); hj.SetValue("density", "2", true);   // seen at once
			FaunaWorld.CreatureEditor.Thick(hj, jool, true);   // Jool's by how thick the air is: its heights from the pressures
			Check("Jool's layer by pressure: " + hj.GetValue("minPressure") + " to " + hj.GetValue("maxPressure") + " kPa", hj.HasValue("minPressure") && !hj.HasValue("minHeight"));
			e.tab = 4; e.looking = "Kerbin"; yield return Picture("home-kerbin"); e.scroll.y = 600f; yield return Picture("home-kerbin-600"); e.scroll.y = 1000f; yield return Picture("home-kerbin-1000");
			e.looking = "Jool"; e.scroll.y = 0f; yield return Picture("home-jool"); e.scroll.y = 5000f; yield return Picture("home-jool-graph");
			e.tab = 5; e.scroll.y = 0f; yield return Picture("summary"); e.scroll.y = 400f; yield return Picture("summary-more");
			Note("  saved: " + e.Save("KFEditorTest/Skybird/Skybird.glb") + "; " + e.status); e.Close();
		}

		// the Skybird in flight: in its layer over Kerbin's grasslands and over Jool, never down; the craft held in the layer
		IEnumerator LayerFlight()
		{
			FaunaWorld w = FaunaWorld.Instance; SpeciesDef sp = w.TestSpecies("Skybird");
			if (sp == null) { Note("== layers: WRONG: Skybird not loaded (run the layers editor part first)"); yield break; }
			// a layer where the air is 20 to 50 kPa on every world: at its own heights where the air is that thick, nowhere where it never is
			var band = new Habitat { MinPressure = 20, MaxPressure = 50 };
			foreach (string world in new[] { "Kerbin", "Eve", "Laythe", "Duna", "Jool" })
			{
				CelestialBody b = FlightGlobals.GetBodyByName(world); bool has = band.Heights(world, out double lo, out double hi);
				bool ok = b.GetPressure(0) <= 20 ? !has : has && Math.Abs(b.GetPressure(lo) - Math.Min(50, b.GetPressure(0))) < 0.05 && Math.Abs(b.GetPressure(hi) - 20) < 0.05;
				Note((ok ? "  ok: " : "  WRONG: ") + "20-50 kPa on " + world + " (" + b.GetPressure(0).ToString("F1", ci) + " kPa at sea level): " + (has ? lo.ToString("F0", ci) + " to " + hi.ToString("F0", ci) + " m" : "none"));
			}
			foreach (string world in new[] { "Kerbin", "Jool" })
			{
				CelestialBody b = FlightGlobals.GetBodyByName(world); Habitat layer = sp.Habitats.First(h => h.Body == world);
				layer.Heights(world, out double lo, out double hi); double lat = 0, lon = b.GetLongitude(Planetarium.fetch.Sun.position) - 40, mid = (lo + hi) / 2;
				if (b.hasSolidSurface && !Find(w, b, sp, lon, out lat, out lon)) { Note("== layers " + world + ": WRONG: no grassland found"); continue; }
				Note("== layers " + world + ": at " + lat.ToString("F2", ci) + ", " + lon.ToString("F2", ci) + ", ground " + b.TerrainAltitude(lat, lon, true).ToString("F0", ci) + " m, the craft at " + mid.ToString("F0", ci) + " m");
				double above = mid - b.TerrainAltitude(lat, lon, true);
				if (FlightGlobals.ActiveVessel.mainBody != b)
				{
					Hold(b, lat, lon, false, above); FlightGlobals.fetch.SetVesselPosition(FlightGlobals.Bodies.IndexOf(b), lat, lon, mid, Vector3.zero, false, true); KeepHold();
					yield return WaitFor(() => FlightGlobals.ActiveVessel != null && FlightGlobals.ActiveVessel.mainBody == b, 60f, "reaching " + world);
				}
				Hold(b, lat, lon, false, above);
				yield return Settle(w, 10f);
				string what = w.TestSwarmOf("Skybird", out Vector3d centre, out _); double alt = b.GetAltitude(centre);
				Note("  " + what + ", its middle " + alt.ToString("F0", ci) + " m up");
				bool ok = what != "no swarm" && !what.EndsWith("level ", StringComparison.Ordinal) && alt >= lo && alt <= hi + sp.Stats.FlyHeight * 2;
				Note((ok ? "  ok: " : "  WRONG: ") + "Skybirds fly, drawn, in their layer (" + lo.ToString("F0", ci) + " to " + hi.ToString("F0", ci) + " m) over " + world);
				if (what == "no swarm") continue;
				Func<Vector3d> at = Smooth(() => { w.TestSwarmOf("Skybird", out Vector3d c, out _); return c; });
				Vector3d up = (centre - b.position).normalized, sun = Vector3d.Exclude(up, Planetarium.fetch.Sun.position - centre).normalized;
				yield return Film("layers-" + world, at, t => (Vector3d)(Quaternion.AngleAxis((float)(-30 + 4 * t), (Vector3)up) * (Vector3)sun) * 40 + up * 6, 12f);
				w.TestSwarmOf("Skybird", out _, out _, 1);   // told to land: it must not
				yield return new WaitForSeconds(20f);
				what = w.TestSwarmOf("Skybird", out centre, out _); alt = b.GetAltitude(centre);
				Note((alt >= lo - 50 && !what.Contains("Landed") && !what.EndsWith("level ", StringComparison.Ordinal) ? "  ok: " : "  WRONG: ") + "told to land, it stays up: " + what + ", " + alt.ToString("F0", ci) + " m");
			}
		}

		IEnumerator SwarmEditor(string given)
		{
			string name = given.Substring(0, given.IndexOf('=')), glb = given.Substring(given.IndexOf('=') + 1); Note("== swarm editor: " + given);
			FaunaWorld.CreatureEditor e = FaunaWorld.CreatureEditor.Instance; int n = 0;
			IEnumerator Picture(string what) { yield return new WaitForSecondsRealtime(1.5f); ScreenCapture.CaptureScreenshot(Path.Combine(outDir, "swarm-" + name + "-" + n++.ToString("00") + "-" + what + ".png")); yield return new WaitForSecondsRealtime(0.5f); }
			e.Open(); e.Import(glb); if (e.node == null) throw new Exception("import failed: " + e.status);
			ConfigNode m = e.node.GetNode("MODEL"), a = m.GetNode("ANIMATION"); bool bird = a.HasValue("fly");
			if (name == "Hunter")   // no swarm: a predator of the land, with levels of detail, on Duna
			{
				e.node.SetValue("title", name, true); e.node.SetValue("diet", "predator", true); e.node.SetValue("herdMax", "5", true); e.Size(2.5f); e.Rebuild(); e.Gather(); e.tab = 2;
				yield return e.Bench(); yield return Picture("whole"); e.Keep(e.Fits); e.Rebuild(); e.Gather(); yield return e.Bench(); Note("  herd, tried, target " + e.target + " ms: " + e.Tried); yield return Picture("tested");
				m.SetValue("lods", "0.5, 0.2, 0.05", true); e.Rebuild(); e.Settle(PSystemManager.Instance.localBodies.Find(b => b.bodyName == "Duna")); e.tab = 4; yield return Picture("home");
				Note("  saved: " + e.Save("KFEditorTest/" + name + "/" + name + ".glb") + "; " + e.status); e.Close(); yield break;
			}
			e.node.SetValue("title", name, true); e.node.SetValue("mass", "0.2", true); e.node.SetValue("medium", bird ? "air" : "water", true);
			if (bird) { e.node.SetValue("flyHeight", "15", true); e.node.SetValue("flySpeed", "9", true); e.node.SetValue("minFlySpeed", "5", true); }
			else { a.SetValue("swim", e.TestClips()[0], true); e.node.SetValue("walkSpeed", "0.8", true); e.node.SetValue("runSpeed", "4", true); e.node.GetNode("HABITAT").SetValue("tags", "ocean", true); }
			e.Size(0.35f); e.Rebuild(); e.Show(bird ? "fly" : "swim"); e.tab = 1; yield return Picture("single"); e.zoom = 0.55f; e.yaw = 70f; yield return Picture("close"); e.zoom = 1f; e.yaw = 120f;
			float t = Time.realtimeSinceStartup; e.Many(bird ? 2000 : 5000); Note("  a swarm after " + (Time.realtimeSinceStartup - t).ToString("F2", ci) + " s: " + e.TestSwarm()); e.tab = 3;
			yield return new WaitForSecondsRealtime(4f); yield return Picture("swarm");
			yield return e.Bench();
			e.Keep(int.MaxValue); t = Time.realtimeSinceStartup; e.Rebuild(); Note("  the whole model after " + (Time.realtimeSinceStartup - t).ToString("F2", ci) + " s: " + e.TestSwarm());
			if (e.TestSwarm().StartsWith("none", StringComparison.Ordinal)) { e.tab = 3; yield return Picture("refused"); } else { yield return e.Bench(); e.tab = 2; yield return Picture("whole"); }
			e.Keep(Math.Max(e.Fits, 600)); e.Rebuild(); Note("  fits: " + e.TestSwarm());
			string again = ""; for (int k = 0; k < 5; k++) { yield return e.Bench(); again += e.measured.ToString("F2", ci) + " "; } Note("  the same test five times, ms: " + again + (e.speedChanged ? "(speed changed)" : "")); Note("  tried, target " + e.target + " ms: " + e.Tried); e.tab = 2; yield return Picture("tested");
			filming = true; StartCoroutine(ViewFilm("swarm-" + name));
			IEnumerator Frames(int count, Action<float> each) { for (int k = 0; k < count; k++) { each((float)k / count); yield return null; } }
			yield return Frames(240, u => e.yaw = 120f + 60f * u); yield return Frames(60, u => e.zoom = 0.5f * Mathf.Pow(0.4f, u)); yield return Frames(120, u => { }); e.zoom = 0.5f; e.Scare(); yield return Frames(150, u => { });
			filming = false; yield return null;
			foreach (string w in new[] { "Laythe", "Mun" }) e.Settle(PSystemManager.Instance.localBodies.Find(b => b.bodyName == w));
			e.tab = 4; yield return Picture("home");
			Note("  saved: " + e.Save("KFEditorTest/" + name + "/" + name + ".glb") + "; " + e.status); e.Close();
		}

		// ---- animals and craft (FaunaWorld.Craft.cs): the pod with its parachute (ContactCraft), released from the hold to fly, stand or float ----

		// the Kerbal 1 pod and its parachute only: light enough to be shoved, small enough to fly through a flock
		string ContactCraft(string stock)
		{
			ConfigNode src = ConfigNode.Load(stock), ship = new ConfigNode();
			foreach (ConfigNode.Value val in src.values) ship.AddValue(val.name, val.value);
			ConfigNode[] parts = src.GetNodes("PART");
			ConfigNode pod = parts[0].CreateCopy(), chute = parts.First(p => p.GetValue("part").StartsWith("parachuteSingle", StringComparison.Ordinal)).CreateCopy();
			string chuteId = chute.GetValue("part");
			foreach (string k in new[] { "link", "attN" }) { string[] keep = pod.GetValues(k).Where(x => x.Contains(chuteId)).ToArray(); pod.RemoveValues(k); foreach (string x in keep) pod.AddValue(k, x); }
			chute.RemoveValues("link");
			ship.AddNode(pod); ship.AddNode(chute);
			string path = Path.Combine(outDir, "contact.craft");
			ship.Save(path);
			return path;
		}

		// obstacles[@body[:species]]: land animals and Parallax's trees and rocks. The rounds they walk round are marked in red at the real trunks and rocks
		// (picture), then a herd bolts through them twice, first as before (no obstacles), then with them: filmed, bodies in trunks counted
		IEnumerator ObstacleScene(string id)
		{
			FaunaWorld w = FaunaWorld.Instance; int e = id.IndexOf('@');
			string[] what4 = id.Substring(e + 1).Split(':');   // obstacles@Tylo:colossus
			bool wood = e > 0 && what4[0] == "wood"; if (wood) e = 0;   // obstacles@wood:colossus: the oak wood by KSC, another animal
			CelestialBody b = e > 0 ? FlightGlobals.GetBodyByName(what4[0]) : FlightGlobals.GetHomeBody();
			string film = "obstacles-" + b.bodyName, kind = (e > 0 || wood) && what4.Length > 1 ? what4[1] : e > 0 ? "strider" : "mossback";
			void Check(string what, bool ok) => Note((ok ? "  ok: " : "  WRONG: ") + what);
			double lat = -0.220, lon = -74.808;   // the oak wood by KSC
			if (e > 0) { lat = 5; lon = b.GetLongitude(Planetarium.fetch.Sun.position) - 35; }
			Note("== " + id + ": " + kind + "s at " + lat.ToString("F2", ci) + ", " + lon.ToString("F2", ci));
			double above = e > 0 ? 40 : 1.5;   // over the slabs: held low it crashed into one (KSP 2026-12-22)
			Hold(b, lat, lon, false, above); FaunaWorld.TestCraftVelocity = Vector3d.zero;
			if (FlightGlobals.ActiveVessel.mainBody != b)
			{
				FlightGlobals.fetch.SetVesselPosition(FlightGlobals.Bodies.IndexOf(b), lat, lon, above, Vector3.zero, false, true); KeepHold();
				yield return WaitFor(() => FlightGlobals.ActiveVessel != null && FlightGlobals.ActiveVessel.mainBody == b, 60f, "reaching " + b.bodyName);
				yield return new WaitForSecondsRealtime(10f);
				Hold(b, lat, lon, false, above);
			}
			yield return Settle(w, 10f);
			Vector3d Spot() => b.GetWorldSurfacePosition(lat, lon, b.TerrainAltitude(lat, lon, true));
			Vector3d Up() => (Spot() - b.position).normalized;
			Vector3d Sun() => Vector3d.Exclude(Up(), Planetarium.fetch.Sun.position - Spot()).normalized;
			List<ParallaxTrees.Round> There(Vector3d c, float radius, double height) => ParallaxTrees.InTheWay(c, radius, (float)height, at => FaunaWorld.OverGround(b, c + (Vector3d)at)).Where(r => r.radius > 0).Select(r => { r.at += (Vector3)c; return r; }).ToList();
			// the herd is sent straight at one: the nearest tree, the widest slab
			SpeciesDef sp = w.TestSpecies(kind);
			List<ParallaxTrees.Round> there = There(Spot(), 200, sp.Height).Where(r => (r.at - (Vector3)Spot()).magnitude > 12).ToList();
			Check("trees or rocks there", there.Count > 0);
			if (there.Count == 0) yield break;
			ParallaxTrees.Round aim = e > 0 ? there.OrderByDescending(r => r.radius).First() : there.OrderBy(r => (r.at - (Vector3)Spot()).magnitude).First();
			Vector3 aimLocal = b.transform.InverseTransformPoint(aim.at);
			Vector3d Aimed() => b.transform.TransformPoint(aimLocal);
			Note("  sent at one " + (2 * aim.radius).ToString("F1", ci) + " m wide");
			int parts = FlightGlobals.ActiveVessel.parts.Count;
			foreach (bool on in new[] { false, true })
			{
				FaunaWorld.TestObstruct = on; FaunaWorld.PostsWorst = 0;
				Vector3d side = Vector3d.Cross(Up(), Sun());
				if (!w.TestSpawn(kind, Aimed() + side * (aim.radius + 16), 12, true)) { Check("a herd", false); yield break; }
				yield return new WaitForSeconds(4f);
				FaunaWorld.LiveHerd h = w.TestPutHerd(kind);
				FaunaWorld.FromWorld(h, Spot(), out double sx, out double sy);
				List<Post> all = FaunaWorld.PostsRound(h, Aimed, 200).Where(p => p.R > 0).ToList();
				if (!on) File.WriteAllLines(Path.Combine(outDir, film + "-rocks.csv"), all.Select(p => p.X.ToString("F2", ci) + "," + p.Y.ToString("F2", ci) + "," + p.R.ToString("F2", ci) + "," + p.Height.ToString("F2", ci)).ToArray());   // real ground for tests/ObstacleTests
				if (!on)
				{
					Note("  " + ParallaxTrees.Seen + "; in the way of a " + kind + " within 200 m: " + all.Count + (all.Count > 0 ? ", radius " + all.Min(p => p.R).ToString("F2", ci) + " to " + all.Max(p => p.R).ToString("F2", ci) + " m, up to " + all.Max(p => p.Height).ToString("F1", ci) + " m tall" : ""));
					// the nearest marked: a red drum as wide as the round, half a metre up
					var marks = new List<GameObject>(); Material red = new Material(Shader.Find("Unlit/Color") ?? Shader.Find("KSP/Unlit")) { color = Color.red };
					List<ParallaxTrees.Round> near = There(Aimed(), 60, h.sp.Height).OrderBy(r => (r.at - (Vector3)Aimed()).magnitude).Take(60).ToList();
					foreach (ParallaxTrees.Round r in near)
					{
						GameObject g = GameObject.CreatePrimitive(PrimitiveType.Cylinder); Destroy(g.GetComponent<Collider>());
						g.GetComponent<Renderer>().sharedMaterial = red; g.transform.up = Up(); g.transform.position = r.at + (Vector3)Up() * 0.5f; g.transform.localScale = new Vector3(2 * r.radius, 0.15f, 2 * r.radius);
						marks.Add(g);
					}
					Vector3 first = b.transform.InverseTransformPoint(near[0].at);
					yield return Shot(film + "-marks-close", () => b.transform.TransformPoint(first), Sun() * 7 + side * 3 + Up() * 4);
					yield return Shot(film + "-marks", Aimed, Sun() * 30 + Up() * 22);
					foreach (GameObject g in marks) Destroy(g);
				}
				else Note("  counted for the herd: " + (h.herd.Posts?.Posts.Count ?? 0) + " to go round, the low rest to step onto, look-ups up to " + FaunaWorld.PostsWorst.ToString("F2", ci) + " ms");
				double wide = Math.Min(h.sp.Width, h.sp.Length) / 2, ends = h.sp.Length / 2 - wide, deepest = 0; bool watch = true; var through = new HashSet<int>(); int left = 0, frames = 0; float highest = 0;
				// the rocks' real shapes too, not the rounds the herd knows: a collider each, felt for from above at its chest, middle and rump
				var shapes = new GameObject("KF test rocks"); shapes.transform.SetParent(b.transform, false); const int layer = 31;
				ParallaxTrees.Visit(Aimed(), 90, true, 0.15f * (float)h.sp.Height, (mesh, m, r, _) =>
				{
					var g = new GameObject("rock") { layer = layer }; g.transform.position = m.MultiplyPoint3x4(Vector3.zero); g.transform.rotation = m.rotation; g.transform.localScale = m.lossyScale;
					g.transform.SetParent(shapes.transform, true); g.AddComponent<MeshCollider>().sharedMesh = mesh;
				});
				int felt = 0, sunk = 0; float worst = 0; var who = new HashSet<int>();
				void Feel(int i)
				{
					Animal a = h.herd.A[i]; Vector3 up = Up(); float knee = 0.15f * (float)h.sp.Height, belly = 0.7f * (float)h.sp.Height;
					foreach (double along in new[] { -0.35, 0, 0.35 })
					{
						Vector3 foot = FaunaWorld.SpotWorld(h, a.X + along * h.sp.Length * Math.Cos(a.Heading), a.Y + along * h.sp.Length * Math.Sin(a.Heading), h.shownAlt[i]);
						felt++;
						if (!Physics.Raycast(foot + up * (belly + (e > 0 ? 5 : 0)), -up, out RaycastHit hit, belly + (e > 0 ? 5 : 0) - knee, 1 << layer)) continue;   // nothing over its knee; rocks from 5 m over it (under trees that finds branches)
						sunk++; who.Add(i); worst = Mathf.Max(worst, belly + (e > 0 ? 5 : 0) - hit.distance);
					}
				}
				// held between rocks: less than 5 m on in 3 s of fleeing
				int stuck = 0, spells = 0; double sinceT = -1; var fromX = new double[h.herd.A.Length]; var fromY = new double[h.herd.A.Length]; var ran = new bool[h.herd.A.Length];
				IEnumerator Watch()
				{
					while (watch)
					{
						for (int i = 0; i < ran.Length; i++) ran[i] &= h.herd.A[i].State == AnimalState.Flee;
						if (Time.time - sinceT > 3)
						{
							for (int i = 0; i < ran.Length; i++)
							{
								Animal a = h.herd.A[i];
								if (ran[i]) { spells++; if (Herd.Dist(a.X - fromX[i], a.Y - fromY[i]) < 5) stuck++; }
								fromX[i] = a.X; fromY[i] = a.Y; ran[i] = a.State == AnimalState.Flee;
							}
							sinceT = Time.time;
						}
						for (int i = 0; i < h.herd.A.Length; i++) if ((FaunaWorld.AnimalWorld(h, i) - Aimed()).magnitude < 85) Feel(i);
						for (int i = 0; i < h.herd.A.Length; i++)
							foreach (Post p in all)   // every rock, whether the herd minds it or not
							{
								Animal a = h.herd.A[i]; double ux = Math.Cos(a.Heading), uy = Math.Sin(a.Heading), ox = a.X - p.X, oy = a.Y - p.Y, s = Math.Max(-ends, Math.Min(ends, -(ox * ux + oy * uy)));
								double over = p.R + wide - Herd.Dist(ox + s * ux, oy + s * uy);
								if (over <= 0.05 || h.lift[i] > p.Height - 0.1) continue;   // beside it, or standing on it
								frames++; through.Add(i); deepest = Math.Max(deepest, over);
							}
						highest = Mathf.Max(highest, h.lift.Max());
						yield return null;
					}
				}
				StartCoroutine(Watch());
				FaunaWorld.FromWorld(h, Aimed() + side * (aim.radius + 45), out double tx, out double ty);
				IEnumerator Bolt() { yield return new WaitForSeconds(2f); h.herd.Threaten(tx, ty, 10, 1000); }
				StartCoroutine(Bolt());
				yield return Film(film + (on ? "-after" : "-before"), () => Aimed() + Up(), t => Sun() * (aim.radius * 2 + 20) + Up() * (aim.radius + 6), 11f, true);
				watch = false;
				string shape = "by the rocks' real shapes: " + who.Count + " of 12 in one, " + (100.0 * sunk / Math.Max(1, felt)).ToString("F1", ci) + "% of " + felt + " probes, up to " + (worst * 100).ToString("F0", ci) + " cm up its legs (" + shapes.transform.childCount + " rocks)";
				if (on) Check(shape, sunk < 0.01 * felt); else Note("  " + shape);
				Destroy(shapes);
				if (on)
				{
					Check("not stuck between rocks: " + stuck + " of " + spells + " times not 5 m on in 3 s of fleeing", stuck <= 0.05 * spells);
					var clock = System.Diagnostics.Stopwatch.StartNew(); int searches = 0;
					foreach (Animal a in h.herd.A) if (h.herd.Posts != null) { h.herd.Posts.Way(a.X, a.Y, a.X + 200, a.Y); searches++; }
					Note("  a way round searched in " + (clock.Elapsed.TotalMilliseconds / Math.Max(1, searches)).ToString("F2", ci) + " ms");
				}
				else Note("  stuck: " + stuck + " of " + spells);
				P0(h, out double cx, out double cy);
				foreach (Animal a in h.herd.A) if (Herd.Dist(a.X - cx, a.Y - cy) > 60) left++;
				string what = through.Count + " of 12 had a trunk or rock in the body (" + frames + " times in all, a frame each), deepest " + (deepest * 100).ToString("F0", ci) + " cm; the herd " + Herd.Dist(cx - sx, cy - sy).ToString("F0", ci) + " m on, " + left + " over 60 m from its middle, stood up to " + (highest * 100).ToString("F0", ci) + " cm up on rocks";
				Check("the craft whole, the game running", FlightGlobals.ActiveVessel != null && FlightGlobals.ActiveVessel.parts.Count == parts && !FlightDriver.Pause);
				if (on) Check("with obstacles: " + what + "; look-ups up to " + FaunaWorld.PostsWorst.ToString("F2", ci) + " ms, the last " + FaunaWorld.PostsMs.ToString("F2", ci) + " ms", frames < 10); else Note("  as before: " + what);
				w.TestClearPut(kind);
			}
		}

		static void P0(FaunaWorld.LiveHerd h, out double x, out double y) { x = h.herd.A.Average(a => a.X); y = h.herd.A.Average(a => a.Y); }

		IEnumerator ContactScene(string id)
		{
			FaunaWorld w = FaunaWorld.Instance; CelestialBody b = FlightGlobals.GetHomeBody();
			void Check(string what, bool ok) => Note((ok ? "  ok: " : "  WRONG: ") + what);
			bool sea = id == "ram" || id == "behaviour";
			// the strike's rule checks: the pod on the launch pad, in KSP's physics. Then everything on rails, held (KSP 2026-12-17: a pod on the
			// pad took no velocity change at all, a free, awake body back to 0 m/s the next step; let go from a hold it came out kilometres off)
			if (sea || id == "push")
			{
				if (!Find(w, b, w.TestSpecies(sea ? "clapclap" : "mossback"), b.GetLongitude(Planetarium.fetch.Sun.position) - 35, out double lat, out double lon)) { Note("== " + id + ": WRONG: no spot"); yield break; }
				Note("== " + id + ": held " + (sea ? "at sea" : "on land") + " at " + lat.ToString("F2", ci) + ", " + lon.ToString("F2", ci));
				Hold(b, lat, lon, sea);
				FaunaWorld.TestCraftVelocity = Vector3d.zero;   // held still
			}
			else Note("== " + id + ": on the launch pad, " + FlightGlobals.ActiveVessel.situation);
			yield return Settle(w, 6f);
			Vessel v = FlightGlobals.ActiveVessel;
			// world points go stale (the world is moved under the craft): always made anew, from where the pod is now
			Vector3d Up(Vector3d p) => (p - b.position).normalized;
			Vector3d East(Vector3d p) => Vector3d.Exclude(Up(p), b.GetWorldSurfacePosition(b.GetLatitude(p), b.GetLongitude(p) + 0.01, 0) - b.GetWorldSurfacePosition(b.GetLatitude(p), b.GetLongitude(p), 0)).normalized;
			Vector3d Off(Vector3d p, double e, double nth, double h) => East(p) * e + Vector3d.Cross(Up(p), East(p)) * nth + Up(p) * h;
			Vector3d Pod() => FlightGlobals.ActiveVessel.GetWorldPos3D();
			int s0 = FaunaWorld.Strikes, sh0 = FaunaWorld.Shoves, r0 = FaunaWorld.Rams, b0 = FaunaWorld.Broken, t0 = FaunaWorld.Touches;
			if (id == "strike")
			{
				// the rule in KSP: a 25 kg bird at 30 m/s into the parachute, a 1.2 kg one at 100 m/s into the pod
				Part pod = v.rootPart, chute = v.parts.FirstOrDefault(p => p != pod);
				bool chuteBroke = false; int parts0 = v.parts.Count;   // the photo scenes fly another craft
				if (chute != null)
				{
					double e = Impact.Energy(25, 30), s = Impact.Survives(chute.mass + chute.GetResourceMass(), chute.crashTolerance);
					chuteBroke = FaunaApi.Hit(chute, 25, -Up(Pod()) * 30, chute.transform.position);
					yield return new WaitForSeconds(1f);
					Check("a 25 kg bird at 30 m/s (" + (e / 1000).ToString("F1", ci) + " kJ) into the parachute (survives " + (s / 1000).ToString("F1", ci) + " kJ): " + (chuteBroke ? "broke" : "held"), chuteBroke == e > s && (chuteBroke ? FlightGlobals.ActiveVessel.parts.Count < parts0 : FlightGlobals.ActiveVessel.parts.Count == parts0));
				}
				double ep = Impact.Energy(1.2, 100), sp = Impact.Survives(pod.mass + pod.GetResourceMass(), pod.crashTolerance);
				bool podBroke = FaunaApi.Hit(pod, 1.2, Off(Pod(), 0, 1, 0) * 100, pod.transform.position);
				Check("a 1.2 kg bird at 100 m/s (" + (ep / 1000).ToString("F1", ci) + " kJ) into the pod (survives " + (sp / 1000).ToString("F1", ci) + " kJ): " + (podBroke ? "broke" : "held"), podBroke == ep > sp);
				yield return new WaitForSeconds(1f);
				// a flock of 3000 flitters 180 m east of the pad
				Note("  " + w.TestRoost("flitter", Pod() + Off(Pod(), 180, 0, 45), 3000));
				yield return new WaitForSeconds(10f);
				Note("  " + w.TestFlock(Pod(), out Vector3d c, out _));
				v = FlightGlobals.ActiveVessel;
				// carried on rails through its middle at 70 m/s, at its height over the ground: 150 m before it to 150 m after
				Vector3d ahead = East(c), from = c - ahead * 150, to = c + ahead * 150;
				double height = b.GetAltitude(c) - b.TerrainAltitude(b.GetLatitude(c), b.GetLongitude(c), true), secs = 300 / 70.0;
				Note("  the pod carried through the flock's middle at 70 m/s, " + height.ToString("F0", ci) + " m over the ground");
				FaunaWorld.TestCraftVelocity = ahead * 70;
				StartCoroutine(FlyBy(b, from, to, secs, height));
				yield return Film("strike", Pod, t => Off(Pod(), -22, 10, 4), (float)secs + 0.5f);
				FaunaWorld.TestCraftVelocity = Vector3d.zero;   // still held, at the end of the line
				Note("  after: " + w.TestFlock(Pod(), out _, out _));
				Check("birds struck: " + (FaunaWorld.Strikes - s0) + ", parts broken by them: " + (FaunaWorld.Broken - b0) + " (a 0.3 kg flitter at 70 m/s: " + (Impact.Energy(0.3, 70) / 1000).ToString("F2", ci) + " kJ, under what the pod survives)", FaunaWorld.Strikes - s0 > 0);
			}
			else if (id == "push")
			{
				// none of ours push craft: the test makes the mossback a pack's pushing animal (pushesCraft) for the scene
				Check("no stock species pushes craft or rams boats", !w.TestAnySpecies(s => s.PushesCraft || s.RamsBoats));
				w.TestSpecies("mossback").PushesCraft = true;
				Note("  " + (w.TestSpawn("mossback", Pod() + Off(Pod(), 7, 0, 0), 5, true) ? "5 mossbacks 7 m east" : "WRONG: no mossback"));
				yield return new WaitForSeconds(3f);
				Note("  the mossbacks " + w.TestMeanDistance("mossback", Pod(), out int nm).ToString("F0", ci) + " m from the pod (" + nm + ")");
				double la0 = v.latitude, lo0 = v.longitude, worst = 9;
				Vessel pushed = v; Vector3d spot = Pod();
				double sla = b.GetLatitude(spot), slo = b.GetLongitude(spot), salt = b.GetAltitude(spot);
				IEnumerator Watch() { for (int k = 0; k < 120; k++) { worst = Math.Min(worst, w.TestOverlap(pushed)); yield return new WaitForSeconds(0.1f); } }
				StartCoroutine(Watch());
				// nothing in a herd aims it at a craft (they walked past it, KSP 2026-12-17): moved here as a pack's behaviour would, at the pod
				// just over a trot (a charge; 824 kg at 13.7 m/s is 77 kJ, under the 82 kJ the pod survives), then on along their headings
				w.TestCharge("mossback", Pod(), true);
				IEnumerator Move() { for (float t = 0; t < 8; t += Time.deltaTime) { w.TestMoveOn("mossback", Time.deltaTime); yield return null; } w.TestCharge("mossback", Pod(), false); }
				StartCoroutine(Move());
				yield return Film("push", () => b.GetWorldSurfacePosition(sla, slo, salt), t => Off(b.GetWorldSurfacePosition(sla, slo, salt), 4, 32, 14), 12f);
				w.TestSpecies("mossback").PushesCraft = false;
				Note("  then the mossbacks " + w.TestMeanDistance("mossback", Pod(), out _).ToString("F0", ci) + " m from the pod");
				double moved = (b.GetWorldSurfacePosition(v.latitude, v.longitude, 0) - b.GetWorldSurfacePosition(la0, lo0, 0)).magnitude;
				Check("a charge and leaning on the pod: " + (FaunaWorld.Shoves - sh0) + " charges, the pod moved " + moved.ToString("F1", ci) + " m, broken " + (FaunaWorld.Broken - b0), moved > 0.3 || FaunaWorld.Shoves - sh0 > 0);
				Check("none walked through it: deepest in it " + (worst > 8 ? "none touched" : (worst * 100).ToString("F0", ci) + " % of an animal's radius from its middle"), worst >= 0.5 && worst < 8);
			}
			else
			{
				if (id == "ram") { FaunaWorld.RamChance = 1; FaunaWorld.RamRest = 15; w.TestSpecies("clapclap").RamsBoats = true; }   // made a pack's rammer for the scene
				Check("clapclaps: " + (id == "behaviour" ? "with the example's behaviour (" + w.TestSpecies("clapclap")?.Behaviour + ")" : "made to ram (ramsBoats)"), (id == "behaviour") == (w.TestSpecies("clapclap")?.Behaviour != null));
				Note("  " + (w.TestSpawn("clapclap", Pod() + Off(Pod(), 9, 0, -3), 5) ? "5 clapclaps 9 m east" : "WRONG: no clapclap"));
				if (id == "behaviour") Check("its herd got the behaviour", w.TestBehaving("clapclap"));
				Vessel boat = v; double ring = double.NaN;
				IEnumerator Watch() { for (int k = 0; k < 250; k++) { if (k == 80) ring = w.TestMeanDistance("clapclap", boat.GetWorldPos3D(), out _); yield return new WaitForSeconds(0.1f); } }
				StartCoroutine(Watch());
				yield return Film(id, () => boat.GetWorldPos3D() - Off(boat.GetWorldPos3D(), 0, 0, 2), t => Off(boat.GetWorldPos3D(), 8 - t, 26, 5), 25f);
				if (id == "ram") { Check("rams: " + (FaunaWorld.Rams - r0) + " (held on rails: no push), broken " + (FaunaWorld.Broken - b0), FaunaWorld.Rams - r0 > 0); FaunaWorld.RamChance = 1f / 3; FaunaWorld.RamRest = 60; w.TestSpecies("clapclap").RamsBoats = false; }
				else
				{
					Check("they circled under it: mean " + ring.ToString("F1", ci) + " m off after 8 s (the ring is 12 m)", ring > 6 && ring < 20);
					Check("one rammed it (the example's Touch): " + (FaunaWorld.Touches - t0) + " touches", FaunaWorld.Touches - t0 > 0);
				}
			}
		}

		// animals get used to a base (Logic/Habituation.cs): the pod held still on land, 5 mossbacks at half their flee distance (57 m) each round;
		// the pod "moves" for 3 s (its speed reading only, it stays held). New: they bolt. After 10 Kerbin days of time warp: they stay.
		// Calm again after that scare, half of it is gone: at 62.5 % of the distances (72 m) they bolt again
		// a kerbal on foot: standing still the striders let it be, walking 45 m off they look up, walking up to them they run
		IEnumerator FootScene()
		{
			FaunaWorld w = FaunaWorld.Instance; CelestialBody b = FlightGlobals.GetHomeBody();
			void Check(string what, bool ok) => Note((ok ? "  ok: " : "  WRONG: ") + what);
			if (!Find(w, b, w.TestSpecies("strider"), b.GetLongitude(Planetarium.fetch.Sun.position) - 45, out double lat, out double lon)) { Note("== foot: WRONG: no spot"); yield break; }
			Note("== foot: held on land at " + lat.ToString("F2", ci) + ", " + lon.ToString("F2", ci));
			Vessel pod = FlightGlobals.ActiveVessel;
			Hold(b, lat, lon, false); holdUpright = true; FaunaWorld.TestCraftVelocity = Vector3d.zero;
			yield return Settle(w, 6f);
			FlightEVA.fetch.spawnEVA(pod.GetVesselCrew()[0], pod.rootPart, pod.rootPart.airlock, true);
			yield return WaitFor(() => FlightGlobals.ActiveVessel != null && FlightGlobals.ActiveVessel.isEVA, 30f, "EVA");
			Vessel k = FlightGlobals.ActiveVessel;
			Vector3d Up(Vector3d p) => (p - b.position).normalized;
			Vector3d East(Vector3d p) => Vector3d.Exclude(Up(p), b.GetWorldSurfacePosition(b.GetLatitude(p), b.GetLongitude(p) + 0.01, 0) - b.GetWorldSurfacePosition(b.GetLatitude(p), b.GetLongitude(p), 0)).normalized;
			Hold(b, lat, lon, false); yield return new WaitForSeconds(2f);
			w.TestSpawn("strider", k.GetWorldPos3D() + East(k.GetWorldPos3D()) * 60, 12, true);
			yield return new WaitForSeconds(4f);
			Vector3d Near() => w.TestNearestAnimal("strider", k.GetWorldPos3D());
			Vector3d K() => k.GetWorldPos3D();
			// the camera `m` metres behind the kerbal, seen from the point halfway to the nearest strider
			Vector3d Behind(double m) { Vector3d d = Vector3d.Exclude(Up(K()), K() - Near()); return d * 0.5 + d.normalized * m + Vector3d.Cross(Up(K()), d.normalized) * 2 + Up(K()) * 2.5; }
			Vector3d Off(double back, double deg, double hgt) { Vector3d u = Up(K()), e = East(K()); return QuaternionD.AngleAxis(deg, u) * -e * back + u * hgt; }
			int alert = 0, fled = 0;
			IEnumerator Watch(double speed, float s) { alert = fled = 0; FaunaWorld.TestCraftVelocity = East(k.GetWorldPos3D()) * speed; for (float t = 0; t < s; t += 0.1f) { alert = Math.Max(alert, w.TestIn("strider", AnimalState.Alert)); fled = Math.Max(fled, w.TestIn("strider", AnimalState.Flee)); yield return new WaitForSeconds(0.1f); } }
			void To(double d) { Vector3d n = Near(), at = n + Vector3d.Exclude(Up(n), k.GetWorldPos3D() - n).normalized * d; Hold(b, b.GetLatitude(at), b.GetLongitude(at), false); }
			yield return Film("foot-graze", Near, t => Off(9, t * 4, 3), 10f);   // heads and steps out of time with each other
			To(40); yield return Watch(0, 6f);
			Check("standing still 40 m off: " + alert + " looked up, " + fled + " fled", alert == 0 && fled == 0);
			To(25); StartCoroutine(Watch(0.8, 7f));
			yield return Film("foot-walk", () => K() + (Near() - K()) * 0.5, t => Behind(5), 8f);
			Check("walking 25 m off: " + alert + " of 12 looked up, " + fled + " fled", alert >= 6 && fled == 0);
			FaunaWorld.TestCraftVelocity = Vector3d.zero; yield return new WaitForSeconds(12f);
			To(9); StartCoroutine(Watch(0.8, 7f));
			yield return Film("foot-close", () => K() + (Near() - K()) * 0.5, t => Behind(5), 8f);
			Check("walking 9 m off: " + fled + " of 12 fled", fled >= 10);
			// let go, with KSP's own reading of its speed: one that stands is no threat
			holding = false; FaunaWorld.TestCraftVelocity = null;
			var sv = new List<double>(); for (int i = 0; i < 240; i++) { sv.Add(k.srf_velocity.magnitude); yield return new WaitForSeconds(0.1f); }
			Note("  let go, its speed each second: " + string.Join(" ", sv.Where((x, i) => i % 10 == 0).Select(x => x.ToString("F2", ci)).ToArray()));
			Check("standing by itself it moves at most " + sv.Skip(140).Max().ToString("F2", ci) + " m/s after 14 s (" + k.situation + ", " + k.evaController.fsm.currentStateName + ")", sv.Skip(140).Max() < 0.3);
			w.TestClearPut("strider");
		}

		// animals and a craft that parks, nudges and runs them over; the body eaten; dust behind a stampede on dry ground
		// the sea: a worm garden by day (the pod sinks through it), glow algae at night (the pod and a school go through), the Bandpaddle,
		// and animals of land and water at the beach: ashore, scared into the sea, afloat and under it
		// a strider herd's patches in Parallax's grass: the one it stands on, the one it left last, one half grown
		IEnumerator LawnScene()
		{
			FaunaWorld w = FaunaWorld.Instance; CelestialBody b = FlightGlobals.GetHomeBody();
			void Check(string what, bool ok) => Note((ok ? "  ok: " : "  WRONG: ") + what);
			Note("== lawns");
			if (!Find(w, b, w.TestSpecies("strider"), b.GetLongitude(Planetarium.fetch.Sun.position) - 45, out double lat, out double lon)) { Note("  WRONG: no spot"); yield break; }
			Hold(b, lat, lon, false); holdUpright = true; FaunaWorld.TestCraftVelocity = Vector3d.zero; yield return Settle(w, 6f);
			Vector3d Pod() => FlightGlobals.ActiveVessel.GetWorldPos3D();
			void Set(bool on) => HighLogic.CurrentGame.Parameters.CustomParams<FaunaParams>().lawns = on;
			Set(false);   // the first spot as it was before they came
			w.TestSpawn("strider", Pod(), 190, true); yield return new WaitForSeconds(2f);
			FaunaWorld.LiveHerd h = w.TestPutHerd("strider"); double ut = Planetarium.GetUniversalTime(); h.herd.AnchorAt(ut, out double ax, out double ay);
			var by = Enumerable.Range(0, h.herd.Lawns).Select(k => { h.herd.Lawn(k, ut, out double x, out double y, out double c); return new { x, y, c, near = Herd.Dist(x - ax, y - ay) }; }).OrderBy(l => l.c).ToArray();
			Note("  " + by.Length + " patches " + h.herd.LawnRadius.ToString("F0", ci) + " m in radius, grass " + string.Join(", ", by.Select(l => (100 * l.c).ToString("F0", ci) + " %").ToArray()));
			foreach (var shot in new[] { new { name = "lawn-eaten", l = by[0] }, new { name = "lawn-grown", l = by[by.Length / 2] }, new { name = "lawn-herd", l = by.OrderBy(l => l.near).First() } })
			{
				double r = h.herd.LawnRadius; Vector3d edge = FaunaWorld.HerdWorld(h, shot.l.x - r, shot.l.y); double la = b.GetLatitude(edge), lo = b.GetLongitude(edge), alt = b.TerrainAltitude(la, lo);
				Hold(b, la, lo, false); yield return Settle(w, 6f); yield return new WaitForSeconds(6f);
				Func<Vector3d> at = () => { Vector3d p = FaunaWorld.HerdWorld(h, shot.l.x - r, shot.l.y); return b.GetWorldSurfacePosition(la, lo, alt + 0.5); };
				Vector3d U() => (at() - b.position).normalized; Vector3d In() => Vector3d.Exclude(U(), FaunaWorld.HerdWorld(h, shot.l.x, shot.l.y) - at()).normalized;
				if (shot.l == by[0])
				{
					yield return Film(shot.name + "-before", at, t => In() * -9 + Vector3d.Cross(U(), In()) * -6 + U() * 3.2, 1f);
					yield return Film(shot.name + "-above-before", () => at() + In() * (r * 0.5), t => In() * -45 + U() * 40, 1f);
					Set(true); yield return new WaitForSeconds(10f);
				}
				yield return Film(shot.name, at, t => In() * -9 + Vector3d.Cross(U(), In()) * (-6 + t) + U() * 3.2, 6f);   // over the edge, into it
				if (shot.l == by[0]) { int[] cut = w.TestBitten(); Check("plants bitten in view, lowest first: " + string.Join(", ", cut.Select(c => c.ToString()).ToArray()), cut.Sum() > 0); }
				yield return Film(shot.name + "-above", () => at() + In() * (r * 0.5), t => In() * -45 + U() * 40, 4f);
				if (shot.l == by[0]) yield return Film(shot.name + "-close", () => at() + In() * (r * 0.5) - U() * 0.2, t => In() * -2.2 + Vector3d.Cross(U(), In()) * (-1 + 0.4 * t) + U() * 1.1, 5f);
			}
			w.TestClearPut("strider");
		}

		// herds seen from an aircraft: from three heights the nearest big herd that lives there and one put there, and who is about
		IEnumerator AirScene()
		{
			FaunaWorld w = FaunaWorld.Instance; CelestialBody b = FlightGlobals.GetHomeBody();
			void Check(string what, bool ok) => Note((ok ? "  ok: " : "  WRONG: ") + what);
			Note("== air");
			if (!Find(w, b, w.TestSpecies("strider"), b.GetLongitude(Planetarium.fetch.Sun.position) - 50, out double lat, out double lon)) { Note("  WRONG: no spot"); yield break; }
			foreach (double up in new[] { 700.0, 2000, 4000 })
			{
				Hold(b, lat, lon, false, up); holdUpright = true; FaunaWorld.TestCraftVelocity = Vector3d.zero; yield return Settle(w, 6f); yield return new WaitForSeconds(8f);
				Vector3d Pod() => FlightGlobals.ActiveVessel.GetWorldPos3D();
				Vector3d U = (Pod() - b.position).normalized, side = Vector3d.Exclude(U, (Vector3d)b.transform.up).normalized, there = Pod() + side * Math.Min(up, 2500);
				w.TestSpawn("strider", there, 190, true); yield return new WaitForSeconds(5f);
				FaunaWorld.LiveHerd h = w.TestPutHerd("strider");
				Check("a put herd " + (there - Pod()).magnitude.ToString("F0", ci) + " m aside and " + (up).ToString("F0", ci) + " m under is still there", h != null);
				List<FaunaWorld.LiveHerd> all = w.TestLive; int walkers = all.Where(x => x.sp.Stats.Medium == Medium.Land).Sum(x => x.herd.A.Length);
				Check(up + " m up: " + all.Count + " herds, " + walkers + " land animals", walkers > (h?.herd.A.Length ?? 0));
				if (h == null) continue;
				Func<Vector3d> at = () => { Vector3d p = FaunaWorld.AnimalWorld(h, 0); return p; };
				yield return Film("air-" + up.ToString("F0", ci), at, t => Pod() + side * (15 + 15 * t) - at(), 6f);
				Note("  " + FaunaWorld.DotsDrawn + " drawn as dots");
				w.TestClearPut("strider");
			}
			// The Gathering: found, seen from 1200 m off and 500 m up, under the clouds, then a low pass through it
			SpeciesDef sp = w.TestSpecies("strider"); double[] site = null;
			for (int k = 0; k < 40 && site == null; k++) { site = w.TestGathering(b, sp, lat, lon + 3 * (k % 2 == 0 ? -k / 2 : k / 2 + 1), b.GetLongitude(Planetarium.fetch.Sun.position)); yield return null; }
			Check("a gathering by day" + (site == null ? "" : " at " + site[0].ToString("F2", ci) + ", " + site[1].ToString("F2", ci)), site != null); if (site == null) yield break;
			double off = 2600 / b.Radius * 180 / Math.PI; Hold(b, site[0] - off * 0.45, site[1], false, 500); yield return Settle(w, 6f); yield return new WaitForSeconds(20f);
			Vector3d Site() => b.GetWorldSurfacePosition(site[0], site[1], b.TerrainAltitude(site[0], site[1]));
			List<FaunaWorld.LiveHerd> great = w.TestLive.Where(x => x.key.Contains("/gather/")).ToList(); int heads = great.Sum(x => x.herd.AliveCount);
			Check(heads + " striders in " + great.Count + " herds, " + w.TestLive.Count + " herds in all", heads >= 700);
			Vector3d From() => (FlightGlobals.ActiveVessel.GetWorldPos3D() - Site()) * 0.97;
			yield return Film("gathering-far", Site, t => From() * (1 - 0.03 * t), 8f); Note("  " + FaunaWorld.DotsDrawn + " drawn as dots");
			Hold(b, site[0] - off / 5, site[1], false, 60); yield return Settle(w, 6f); yield return Time2("gathering", "at the gathering");
			Vector3d north = b.transform.up; Vector3d a0 = Site() - north * 500 + (Site() - b.position).normalized * 60, a1 = Site() + north * 500 + (Site() - b.position).normalized * 60;
			FaunaWorld.TestCraftVelocity = north * 100; StartCoroutine(FlyBy(b, a0, a1, 10, 60));
			yield return Film("gathering-pass", () => FlightGlobals.ActiveVessel.GetWorldPos3D() + north * 90 - (Site() - b.position).normalized * 45, t => north * -115 + (Site() - b.position).normalized * 65, 12f);
			FaunaWorld.TestCraftVelocity = Vector3d.zero; yield return Time2("gathering", "while they run");
			Check(great.Count(x => x.herd.A.Any(a => a.Alive && a.State == AnimalState.Flee)) + " of " + great.Count + " herds run from it", great.Any(x => x.herd.A.Any(a => a.Alive && a.State == AnimalState.Flee)));
		}

		// The Gathering from its edge, the craft out of their sight: a fixed camera zooming in, one looking over them, one close by
		IEnumerator GatheringScene()
		{
			FaunaWorld w = FaunaWorld.Instance; CelestialBody b = FlightGlobals.GetHomeBody(); Note("== gathering");
			double noon = b.GetLongitude(Planetarium.fetch.Sun.position); SpeciesDef sp = w.TestSpecies("strider"); double[] site = null;
			for (int k = 0; k < 40 && site == null; k++) { site = w.TestGathering(b, sp, -5, noon - 50 + 3 * (k % 2 == 0 ? -k / 2 : k / 2 + 1), noon); yield return null; }
			if (site == null) { Note("  WRONG: no gathering by day"); yield break; }
			Hold(b, site[0] - 700 / b.Radius * 180 / Math.PI, site[1], false); holdUpright = true; FaunaWorld.TestCraftVelocity = Vector3d.zero; yield return Settle(w, 6f); yield return new WaitForSeconds(20f);
			// the middle of their densest crowd
			Vector3d[] all = w.TestLive.Where(h => h.key.Contains("/gather/")).SelectMany(h => Enumerable.Range(0, h.herd.A.Length).Where(i => h.herd.A[i].Alive).Select(i => FaunaWorld.AnimalWorld(h, i))).ToArray();
			if (all.Length == 0) { Note("  WRONG: nobody there"); yield break; }
			Vector3d mid = all.OrderByDescending(p => all.Count(q => (q - p).sqrMagnitude < 3600)).First(), up = (mid - b.position).normalized, sun = Vector3d.Exclude(up, Planetarium.fetch.Sun.position - mid).normalized, side = Vector3d.Cross(up, sun);
			Note("  " + all.Length + " striders, " + all.Count(q => (q - mid).sqrMagnitude < 3600) + " of them within 60 m of the spot filmed, the craft " + (FlightGlobals.ActiveVessel.GetWorldPos3D() - mid).magnitude.ToString("F0", ci) + " m off");
			yield return Time2("gathering", "at the gathering"); FaunaWorld.TestHidden = true; yield return Time2("gathering", "there, the animals not drawn"); FaunaWorld.TestHidden = false;
			Func<Vector3d> Fix(Vector3d p, double h) { double la = b.GetLatitude(p), lo = b.GetLongitude(p), alt = b.TerrainAltitude(la, lo) + h; return () => b.GetWorldSurfacePosition(la, lo, alt); }
			Func<Vector3d> at = Fix(mid, 1.2), far = Fix(mid + sun * 170 + side * 60, 16), over = Fix(mid + sun * 95 - side * 30, 20), near = Fix(mid + sun * 32 + side * 10, 4);
			yield return Film("gathering-zoom", at, t => { FlightCamera.fetch.SetFoV((float)(50 * Math.Pow(7 / 50.0, Math.Max(0, Math.Min(1, (t - 2) / 10))))); return far() - at(); }, 15f);
			yield return Film("gathering-over", at, t => { FlightCamera.fetch.SetFoV(45); return over() - at(); }, 10f);
			yield return Film("gathering-near", at, t => { FlightCamera.fetch.SetFoV(45); return near() - at(); }, 10f);
		}

		// what some of a herd do: a duel, a guard, birds driving off a hunter; and a running herd far off, with its motion told to the anti-aliasing and without
		IEnumerator CompanyScene(bool late = false)   // late: from the young ones on
		{
			FaunaWorld w = FaunaWorld.Instance; CelestialBody b = FlightGlobals.GetHomeBody(); Note("== company");
			void Check(string what, bool ok) => Note((ok ? "  ok: " : "  WRONG: ") + what);
			Vector3d Pod() => FlightGlobals.ActiveVessel.vesselTransform.position; Vector3d Up(Vector3d p) => (p - b.position).normalized;
			Vector3d Light(Vector3d p) => Vector3d.Exclude(Up(p), Planetarium.fetch.Sun.position - p).normalized; Vector3d Side(Vector3d p) => Vector3d.Cross(Up(p), Light(p));
			Func<Vector3d> Fix(Vector3d p, double h) { double la = b.GetLatitude(p), lo = b.GetLongitude(p), alt = b.TerrainAltitude(la, lo) + h; return () => b.GetWorldSurfacePosition(la, lo, alt); }
			double noon = b.GetLongitude(Planetarium.fetch.Sun.position) - 35;
			if (!Find(w, b, w.TestSpecies("strider"), noon, out double lat, out double lon)) { Note("  WRONG: no spot"); yield break; }
			Hold(b, lat, lon, false); holdUpright = true; FaunaWorld.TestCraftVelocity = Vector3d.zero; yield return Settle(w, 8f);

			// far animals running: the same herd without and with their motion
			w.TestSpawn("strider", Pod() + 60 * Side(Pod()), 60, true); yield return new WaitForSeconds(5f); FaunaWorld.LiveHerd h = w.TestPutHerd("strider"); float till;
			w.TestCompany(h); yield return new WaitForSeconds(2f);   // the birds that go about with them: this herd's, and those of the herds that live here
			foreach (FaunaWorld.LiveHerd bird in w.TestLive.Where(bird => bird.key.Contains("/with/")).ToArray())
			{
				FaunaWorld.LiveHerd lead = w.TestLive.FirstOrDefault(o => o.key == bird.with); if (lead == null) { Check(bird.key + " has its lead", false); continue; }
				lead.herd.AnchorAt(Planetarium.GetUniversalTime(), out double gx, out double gy);   // a herd put at a spot is not on its grazing ground yet, the birds are
				double apart = lead == h ? (FaunaWorld.AnimalWorld(bird, 0) - FaunaWorld.HerdWorld(lead, gx, gy)).magnitude : Enumerable.Range(0, lead.herd.A.Length).Min(i => (FaunaWorld.AnimalWorld(bird, 0) - FaunaWorld.AnimalWorld(lead, i)).magnitude), among = bird.herd.A.Length < 2 ? 1 : (FaunaWorld.AnimalWorld(bird, 0) - FaunaWorld.AnimalWorld(bird, 1)).magnitude;
				Check(bird.herd.A.Length + " " + bird.sp.Name + " with " + lead.herd.A.Length + " " + lead.sp.Name + ", " + apart.ToString("F0", ci) + (lead == h ? " m from their grazing ground, " : " m from the nearest of them, ") + among.ToString("F1", ci) + " m between two", apart < 300 && among > 0.2);
			}
			Vector3d Crowd() { Vector3d s = Vector3d.zero; int n = 0; foreach (int i in Enumerable.Range(0, h.herd.A.Length)) if (h.herd.A[i].Alive) { s += FaunaWorld.AnimalWorld(h, i); n++; } return s / n; }
			Camera cam = FlightCamera.fetch.mainCamera; Note("  motion texture asked for: " + ((cam.depthTextureMode & DepthTextureMode.MotionVectors) != 0) + ", path " + cam.actualRenderingPath);
			if (!late)
			{
			// one run across the picture: every second and a half the motion is left out (frames 0-44, 90-134, 180-224) or told
			{
				FaunaWorld.TestFar = true; yield return new WaitForSeconds(10f); Vector3d c = Crowd(), l = Light(c), run = Vector3d.Cross(Up(c), l).normalized; FaunaWorld.FromWorld(h, c - run * 25, out double tx, out double ty);
				h.herd.Threaten(tx, ty, 14); yield return new WaitForSeconds(3f); Vector3d Middle() { Vector3d m = Crowd(); return m + Up(m) * 0.6; }
				yield return Film("motion", Middle, t => { FlightCamera.fetch.SetFoV(9); FaunaWorld.TestNoMotion = (int)(t * 30 / 45) % 2 == 0; Vector3d m = Middle(); return Light(m) * 95 + Up(m) * 14; }, 9f);
				Func<Vector3d> spot = Fix(Crowd() + run * 14, 1), off = Fix(Crowd() + run * 14 + Light(Crowd()) * 95, 15); FaunaWorld.FromWorld(h, Crowd() - run * 25, out tx, out ty); h.herd.Threaten(tx, ty, 14);
				yield return Film("motion-still", spot, t => { FlightCamera.fetch.SetFoV(14); FaunaWorld.TestNoMotion = (int)(t * 30 / 30) % 2 == 0; return off() - spot(); }, 4f);
			}
			FaunaWorld.TestNoMotion = FaunaWorld.TestFar = false; w.TestClearPut("strider");

			// GPU birds: the same turns, half a second each
			w.TestSpawn("flitter", Pod() + 80 * Light(Pod()), 600, true); yield return new WaitForSeconds(12f); FaunaWorld.LiveHerd birds = w.TestPutHerd("flitter"); Check("a flock of GPU birds, moving: " + birds?.flock?.Moving, birds?.flock != null);
			if (birds?.flock != null)
			{
				Vector3d There() => (Vector3d)w.TestFrame(birds).MultiplyPoint3x4(birds.flock.Centre); Func<Vector3d> eye = Fix(There() - Light(There()) * 70, 8);   // from one place, turning after the flock
				yield return Film("motion-birds", There, t => { FlightCamera.fetch.SetFoV(24); FaunaWorld.TestNoMotion = (int)(t * 30 / 15) % 2 == 0; return eye() - There(); }, 6f); FaunaWorld.TestNoMotion = false;
			}
			w.TestClearPut("flitter");

			// a duel, a guard
			w.TestSpawn("strider", Pod() + 45 * Light(Pod()), 40, true); yield return new WaitForSeconds(3f); h = w.TestPutHerd("strider"); h.herd.TestEager = true; Func<int> Who = () => Enumerable.Range(0, h.herd.A.Length).FirstOrDefault(i => h.herd.Duelling(i));
			till = Time.time + 60; while (Time.time < till && !Enumerable.Range(0, h.herd.A.Length).Any(h.herd.Duelling)) yield return null;
			int one = Who(), two = Enumerable.Range(0, h.herd.A.Length).LastOrDefault(i => h.herd.Duelling(i)); Check("two striders at a duel: " + one + " and " + two, one != two);
			if (one != two) { Func<Vector3d> mid = Fix((FaunaWorld.AnimalWorld(h, one) + FaunaWorld.AnimalWorld(h, two)) / 2, 0.7); yield return Film("duel", () => { if (h.herd.Duelling(one)) mid = Fix((FaunaWorld.AnimalWorld(h, one) + FaunaWorld.AnimalWorld(h, two)) / 2, 0.7); return mid(); }, t => Light(mid()) * 7 + Up(mid()) * 1.6, 24f); }
			}
			// a mother with her young, then two at play
			h.herd.TestEager = false; yield return new WaitForSeconds(25f); double Off(int i) => (FaunaWorld.AnimalWorld(h, i) - FaunaWorld.AnimalWorld(h, h.herd.Mother(i))).magnitude;
			int[] kids = Enumerable.Range(0, h.herd.A.Length).Where(i => h.herd.Young(i) && h.herd.A[i].Alive).OrderBy(Off).ToArray();
			Check(kids.Length + " young ones, m from their mothers: " + string.Join(", ", kids.Select(i => Off(i).ToString("F1", ci)).ToArray()), kids.Length > 0 && Off(kids[kids.Length / 2]) < 8);
			if (kids.Length > 0)
			{
				Func<int, Func<Vector3d>> On = i => () => { Vector3d m = FaunaWorld.AnimalWorld(h, i); return m + 0.6 * Up(m); };
				Func<Vector3d> kid = On(kids[0]); yield return Film("young", kid, t => Light(kid()) * 6 + Side(kid()) * 1.5 + Up(kid()) * 2.2, 12f);
				h.herd.TestEager = true; till = Time.time + 240; while (Time.time < till && !kids.Any(h.herd.Playing)) yield return null;
				int play = kids.FirstOrDefault(h.herd.Playing); Check("two at play", h.herd.Playing(play));
				if (h.herd.Playing(play)) { Func<Vector3d> her = On(play); yield return Film("play", her, t => Light(her()) * 11 + Up(her()) * 5, 15f); }
			}
			w.TestClearPut("strider");
			w.TestSpawn("bul", Pod() + 45 * Light(Pod()), 14, true); yield return new WaitForSeconds(3f); h = w.TestPutHerd("bul"); h.herd.TestEager = true;
			till = Time.time + 240; while (Time.time < till && !h.herd.Guarded) yield return null;
			Check("one stands guard: " + h.herd.Guard, h.herd.Guarded);
			if (h.herd.Guarded) { int g = h.herd.Guard; Func<Vector3d> at = Fix(FaunaWorld.AnimalWorld(h, g), 1.2); Vector3d to = Vector3d.Exclude(Up(at()), at() - Crowd()).normalized; yield return Film("guard", at, t => to * 10 + Side(at()) * 3 + Up(at()) * 7, 8f); }
			w.TestClearPut("bul");

			// dunewings and a gyrewing that has come down low
			w.TestSpawn("dunewing", Pod() + 60 * Light(Pod()), 25, true); w.TestSpawn("gyrewing", Pod() + 130 * Light(Pod()), 1, true); yield return new WaitForSeconds(4f);
			h = w.TestPutHerd("dunewing"); FaunaWorld.LiveHerd hunter = w.TestPutHerd("gyrewing"); h.herd.TestEager = true; Animal q = hunter.herd.A[0]; q.State = AnimalState.Fly; q.Z = 35; q.Speed = 11; q.Heading = -Math.PI / 2; hunter.herd.A[0] = q;
			yield return new WaitForSeconds(16f); Check("dunewings at the gyrewing: " + Enumerable.Range(0, h.herd.A.Length).Count(h.herd.AtHunter) + ", " + string.Join("/", Enumerable.Range(0, h.herd.A.Length).Where(h.herd.AtHunter).Select(i => (FaunaWorld.AnimalWorld(h, i) - FaunaWorld.AnimalWorld(hunter, 0)).magnitude.ToString("F0", ci)).ToArray()) + " m off, it is " + hunter.herd.A[0].Z.ToString("F0", ci) + " m up, " + hunter.herd.A[0].State, h.herd.Mobbing);
			Func<Vector3d> stand = Fix(FaunaWorld.AnimalWorld(hunter, 0) + Light(Pod()) * 40, 6);
			yield return Film("mobbing", () => FaunaWorld.AnimalWorld(hunter, 0), t => { FlightCamera.fetch.SetFoV(30); return (stand() - FaunaWorld.AnimalWorld(hunter, 0)).normalized * 45; }, 15f);
			w.TestClearPut("dunewing"); w.TestClearPut("gyrewing");
		}

		// a strider herd and the stands on its patches, the wild plants, a hollowhorn with its hornlings, a herd in the distance walking and running, Eve's plant
		// a hollowhorn in the desert, its hornlings and the tracks they have worn
		IEnumerator AntScene()
		{
			FaunaWorld w = FaunaWorld.Instance; CelestialBody b = FlightGlobals.GetHomeBody(); Note("== ants"); holdUpright = true; FaunaWorld.TestCraftVelocity = Vector3d.zero;
			void Check(string what, bool ok) => Note((ok ? "  ok: " : "  WRONG: ") + what);
			Vector3d Pod() => FlightGlobals.ActiveVessel.vesselTransform.position; Vector3d Up(Vector3d p) => (p - b.position).normalized;
			Vector3d Light(Vector3d p) => Vector3d.Exclude(Up(p), Planetarium.fetch.Sun.position - p).normalized; Vector3d Side(Vector3d p) => Vector3d.Cross(Up(p), Light(p));
			Func<Vector3d> Fix(Vector3d p, double h) { double la = b.GetLatitude(p), lo = b.GetLongitude(p), alt = b.TerrainAltitude(la, lo) + h; return () => b.GetWorldSurfacePosition(la, lo, alt); }
			double noon = b.GetLongitude(Planetarium.fetch.Sun.position) - 35;
			if (Find(w, b, w.TestSpecies("hollowhorn"), noon, out double lat, out double lon))
			{
				Hold(b, lat, lon, false); yield return Settle(w, 8f); w.TestSpawn("hollowhorn", Pod() + 20 * Light(Pod()), 2, true); yield return new WaitForSeconds(5f);
				FaunaWorld.LiveHerd q = w.TestPutHerd("hollowhorn"), ants = w.TestLive.FirstOrDefault(o => o.with == q?.key && o.sp.Name == "hornling");
				Check("hornlings at the hollowhorn: " + (ants?.herd.AliveCount ?? 0), ants != null);
				if (ants != null)
				{
					int Out() => ants.herd.A.Count(a => a.Alive && KerbinFauna.Logic.Herd.Dist(a.X, a.Y) > 1); Func<Vector3d> foot = Fix(FaunaWorld.AnimalWorld(q, 0), 0.6); int one = Enumerable.Range(0, ants.herd.A.Length).OrderBy(i => Math.Abs(KerbinFauna.Logic.Herd.Dist(ants.herd.A[i].X, ants.herd.A[i].Y) - 3)).First(); Func<Vector3d> trail = () => FaunaWorld.AnimalWorld(ants, one);
					Note("  " + Out() + " out on " + ants.sp.Trails + " trails");
					yield return Film("ants-nest", foot, t => Light(foot()) * 5 + Side(foot()) * 2 + Up(foot()) * 2.2, 10f);
					yield return Film("ants-tracks", foot, t => Light(foot()) * 7 + Side(foot()) * 5 + Up(foot()) * 9, 6f);
					yield return Film("ants-trail", trail, t => Light(trail()) * 1.6 + Side(trail()) * 0.5 + Up(trail()) * 0.8, 10f);
					ants.herd.Threaten(1, 1, 60); yield return new WaitForSeconds(45f); Check("scared: " + Out() + " still out", Out() == 0);
				}
			}
			else Note("  WRONG: no desert");
		}

		IEnumerator PlantScene(bool feed = false, bool bitten = false)   // feed: only the herd at its plants; bitten: only how the eaten ones look
		{
			FaunaWorld w = FaunaWorld.Instance; CelestialBody b = FlightGlobals.GetHomeBody(); Note("== plants");
			void Check(string what, bool ok) => Note((ok ? "  ok: " : "  WRONG: ") + what);
			Vector3d Pod() => FlightGlobals.ActiveVessel.vesselTransform.position; Vector3d Up(Vector3d p) => (p - b.position).normalized;
			Vector3d Light(Vector3d p) => Vector3d.Exclude(Up(p), Planetarium.fetch.Sun.position - p).normalized; Vector3d Side(Vector3d p) => Vector3d.Cross(Up(p), Light(p));
			Func<Vector3d> Fix(Vector3d p, double h) { double la = b.GetLatitude(p), lo = b.GetLongitude(p), alt = b.TerrainAltitude(la, lo) + h; return () => b.GetWorldSurfacePosition(la, lo, alt); }
			double noon = b.GetLongitude(Planetarium.fetch.Sun.position) - 35;
			if (!Find(w, b, w.TestSpecies("strider"), noon, out double lat, out double lon, 0, (x, y) => w.TestDensity(w.TestSpecies("foldcap"), b, x, y) > 0)) { Note("  WRONG: no spot"); yield break; }
			Hold(b, lat, lon, false); holdUpright = true; FaunaWorld.TestCraftVelocity = Vector3d.zero; yield return Settle(w, 6f);
			// a herd that is at one of its stands just now, not under way between them
			FaunaWorld.LiveHerd h = null; FaunaWorld.LiveHerd[] food = null; double ut = 0, ax = 0, ay = 0;
			double Way(FaunaWorld.LiveHerd q) { h.herd.Lawn(q.patch, ut, out double x, out double y, out _); return KerbinFauna.Logic.Herd.Dist(x - ax, y - ay); }
			for (int go = 0; go < 12; go++)
			{
				if (go > 0) w.TestClearPut("strider");
				w.TestSpawn("strider", Pod() + (60 + 25 * go) * Side(Pod()), 190, true); yield return new WaitForSeconds(4f);
				h = w.TestPutHerd("strider"); food = w.TestLive.Where(q => q.eater == h).ToArray(); ut = Planetarium.GetUniversalTime(); h.herd.AnchorAt(ut, out ax, out ay);
				if (food.Any(q => Way(q) < 20)) break;
			}
			Check(food.Length + " stands on its " + h.herd.Lawns + " patches", food.Length > 2);
			foreach (FaunaWorld.LiveHerd q in food) { h.herd.Lawn(q.patch, ut, out _, out _, out double c); Note("    patch " + q.patch + ": grass " + (100 * c).ToString("F0", ci) + " %, " + q.herd.AliveCount + " plants, left " + string.Join(", ", Enumerable.Range(0, Math.Min(6, q.herd.A.Length)).Select(i => FaunaWorld.Grown(q, i).ToString("F2", ci)).ToArray())); }
			FaunaWorld.LiveHerd here = food.OrderBy(Way).FirstOrDefault(), grown = food.OrderByDescending(q => FaunaWorld.Grown(q, 0)).FirstOrDefault();
			Application.targetFrameRate = 25;   // they come to them; slow pictures: less heat
			int Feeding() => here == null ? 0 : Enumerable.Range(0, h.herd.A.Length).Count(i => h.herd.A[i].State == AnimalState.Graze && Enumerable.Range(0, here.herd.A.Length).Any(k => here.herd.A[k].Alive && (FaunaWorld.AnimalWorld(here, k) - FaunaWorld.AnimalWorld(h, i)).magnitude < 2));
			for (int k = 0; k < 12 && !bitten && Feeding() < 3; k++)   // they may have 400 m to walk
			{
				yield return new WaitForSeconds(33f); ut = Planetarium.GetUniversalTime(); h.herd.AnchorAt(ut, out ax, out ay); var all = h.herd.A.Where(a => a.Alive).ToArray(); var yet = all.Select(a => KerbinFauna.Logic.Herd.Dist(a.X - ax, a.Y - ay)).OrderBy(d => d).ToArray();
				Note("    the nearest " + yet[0].ToString("F0", ci) + " m off, half of them within " + yet[yet.Length / 2].ToString("F0", ci) + " m");
				if (here != null) Note("    " + (33 * k + 33) + " s: the stand " + Way(here).ToString("F0", ci) + " m from the herd's middle, " + all.Count(a => KerbinFauna.Logic.Herd.Dist(a.X - ax, a.Y - ay) < 30) + " of " + all.Length + " within 30 m of it, " + all.Count(a => a.ToFood && a.State == AnimalState.Walk) + " on the way to a plant, plants known: " + (h.herd.Food[here.patch]?.Length ?? 0) + ", first " + (h.herd.Food[here.patch] == null ? "-" : KerbinFauna.Logic.Herd.Dist(h.herd.Food[here.patch][0][0] - ax, h.herd.Food[here.patch][0][1] - ay).ToString("F0", ci)) + " m; " + string.Join(", ", all.GroupBy(a => a.State).Select(g => g.Key + " " + g.Count()).ToArray()));
			}
			Application.targetFrameRate = GameSettings.FRAMERATE_LIMIT;
			if (here != null && !bitten)
			{
				int at = Feeding(); Check(at + " of them feed at a plant, the stand is " + Way(here).ToString("F0", ci) + " m from the herd's middle", at > 0);
				Func<Vector3d> mid = Fix(FaunaWorld.AnimalWorld(here, 0), 0.5); yield return Film("plants-eaten", mid, t => Light(mid()) * 12 + Side(mid()) * (6 - t) + Up(mid()) * 3, 10f);
			}
			// one plant half eaten, one eaten down, from close by
			foreach (double want in new[] { 0.55, 0 })
			{
			var some = food.SelectMany(q => Enumerable.Range(0, q.herd.A.Length).Where(i => q.herd.A[i].Alive).Select(i => new { q, i, left = FaunaWorld.Grown(q, i) })).OrderBy(x => Math.Abs(x.left - want)).FirstOrDefault();
			if (some != null)
			{
				Vector3d there = FaunaWorld.AnimalWorld(some.q, some.i); Hold(b, b.GetLatitude(there), b.GetLongitude(there) + 0.004, false); yield return Settle(w, 6f); yield return new WaitForSeconds(5f);
				Func<Vector3d> mid = Fix(there, 0.4); Note("    one with " + some.left.ToString("F2", ci) + " left"); yield return Film(want > 0 ? "plant-bitten" : "plant-stump", mid, t => (Light(mid()) * 2.6 + Side(mid()) * (1.5 - 0.5 * t) + Up(mid()) * 2) * (0.5 + some.q.sp.Height), 6f);
			}
			}
			if (feed) yield break;
			if (grown != null && grown != here) { int whole = Enumerable.Range(0, grown.herd.A.Length).OrderByDescending(i => FaunaWorld.Grown(grown, i)).First(); Func<Vector3d> mid = Fix(FaunaWorld.AnimalWorld(grown, whole), 0.4); Hold(b, b.GetLatitude(mid()), b.GetLongitude(mid()) + 0.01, false); yield return new WaitForSeconds(6f); mid = Fix(FaunaWorld.AnimalWorld(grown, whole), 0.4); yield return Film("plants-grown", mid, t => Light(mid()) * 6 + Side(mid()) * (3 - t) + Up(mid()) * 1.8, 5f); }

			// the same herd from afar, all of it drawn as far animals: calm, then scared
			Hold(b, lat, lon, false); yield return Settle(w, 4f);
			Vector3d Crowd() { Vector3d s = Vector3d.zero; int n = 0; foreach (int i in Enumerable.Range(0, h.herd.A.Length)) if (h.herd.A[i].Alive) { s += FaunaWorld.AnimalWorld(h, i); n++; } return s / n; }
			Func<Vector3d> look = Fix(Crowd(), 1), off = Fix(Crowd() + Light(Crowd()) * 185 + Side(Crowd()) * 40, 14);
			yield return Film("far-calm", look, t => { FlightCamera.fetch.SetFoV(9); return off() - look(); }, 10f);
			h.herd.Threaten(5, 5, 8); yield return Film("far-run", () => Crowd() + Up(Crowd()), t => { FlightCamera.fetch.SetFoV(12); return off() - Crowd(); }, 10f);
			w.TestClearPut("strider");

			foreach (string kind in new[] { "potbelly", "spitbloom", "spirestalk" })
			{
				w.TestSpawn(kind, Pod() + 25 * Light(Pod()), 7, true); yield return new WaitForSeconds(2f); FaunaWorld.LiveHerd q = w.TestPutHerd(kind); if (q == null) { Note("  WRONG: no " + kind); continue; }
				Func<Vector3d> mid = Fix(FaunaWorld.AnimalWorld(q, 0), 0.5 * q.sp.Height); yield return Film("plant-" + kind, mid, t => Light(mid()) * 6 + Side(mid()) * (3 - 1.2 * t) + Up(mid()) * 2.5, 4f); w.TestClearPut(kind);
			}

			yield return AntScene();

			CelestialBody eve = FlightGlobals.GetBodyByName("Eve"); lat = 5; lon = eve.GetLongitude(Planetarium.fetch.Sun.position) - 35; b = eve;
			if (!Find(w, eve, w.TestSpecies("emberspire"), lon, out lat, out lon)) { Note("  WRONG: no spot on Eve"); yield break; }
			Hold(eve, lat, lon, false, 5); FlightGlobals.fetch.SetVesselPosition(FlightGlobals.Bodies.IndexOf(eve), lat, lon, 5, Vector3.zero, false, true); KeepHold();
			yield return WaitFor(() => FlightGlobals.ActiveVessel != null && FlightGlobals.ActiveVessel.mainBody == eve, 60f, "reaching Eve"); yield return new WaitForSecondsRealtime(10f); Hold(eve, lat, lon, false, 5); yield return Settle(w, 10f);
			w.TestSpawn("emberspire", Pod() + 40 * Light(Pod()), 4, true); yield return new WaitForSeconds(4f); FaunaWorld.LiveHerd tower = w.TestPutHerd("emberspire"); Check("an emberspire on Eve", tower != null);
			if (tower != null) { Func<Vector3d> mid = Fix(FaunaWorld.AnimalWorld(tower, 0), 3); yield return Film("plant-emberspire", mid, t => Light(mid()) * 18 + Side(mid()) * (6 - 1.5 * t) + Up(mid()) * 2, 5f); }
		}

		// the glowing surf of a real bloom through the HD camera, from the beach: the photo, the science it brings, its card
		IEnumerator AlgaePhotoScene()
		{
			FaunaWorld w = FaunaWorld.Instance; CelestialBody b = FlightGlobals.GetHomeBody(); SpeciesDef alga = w.TestSpecies("glowalga"); Vessel v = FlightGlobals.ActiveVessel; Note("== algaephoto");
			void Check(string what, bool ok) => Note((ok ? "  ok: " : "  WRONG: ") + what);
			double deg = 180 / Math.PI / b.Radius, midnight = b.GetLongitude(Planetarium.fetch.Sun.position) + 180; ModuleFaunaCamera c = v.FindPartModulesImplementing<ModuleFaunaCamera>().First(m => m.part.partInfo.name == "kfHDCamera"); holdUpright = true;
			foreach (double[] p in w.TestBlooms(b, alga, out _).Where(p => Math.Abs(p[0]) < 45 && Math.Abs(Mathf.DeltaAngle((float)p[1], (float)midnight)) < 60 && p[2] - Planetarium.GetUniversalTime() > 2000).OrderBy(p => Math.Abs(p[0])))
			{
				double la = p[0], lo = p[1]; if (!FaunaWorld.Waterline(b, ref la, ref lo)) continue; double cos = Math.Cos(la * Math.PI / 180);
				double At(double a, double m) => b.TerrainAltitude(la + m * deg * Math.Sin(a), lo + m * deg * Math.Cos(a) / cos, true);
				double land = Enumerable.Range(0, 24).Select(k => k * Math.PI / 12).OrderBy(a => Math.Abs(At(a, 22) - 2.5) + (At(a, -25) < -0.5 ? 0 : 50) + (At(a, 10) > 0 ? 0 : 50)).First(); if (At(land, 22) < 0.8 || At(land, 22) > 7 || At(land, -25) > -0.5) continue;
				Hold(b, la + 22 * deg * Math.Sin(land), lo + 22 * deg * Math.Cos(land) / cos, false, 3.5); yield return Settle(w, 8f);
				FaunaWorld.LiveHerd h = w.TestLive.Find(q => q.bloom > 0 && !q.key.Contains("/put/")); yield return WaitFor(() => h != null && h.grow >= 1f && h.surf.Count > 0, 40f, "the bloom"); if (h == null || h.surf.Count == 0) continue;
				Note("  beach at " + la.ToString("F4", ci) + ", " + lo.ToString("F4", ci) + ", " + h.surf.Count + " places in its surf");
				Vector3d Eye() => c.part.transform.position; Vector3d Up() => (v.GetWorldPos3D() - b.position).normalized;
				Vector3d spot = Vector3d.zero; double far = double.MaxValue; foreach (float[] q in h.surf) { Vector3d s = FaunaWorld.HerdWorld(h, q[0], q[1]); double d = Math.Abs((s - Eye()).magnitude - 35); if (d < far && Vector3d.Angle(Vector3d.Exclude(Up(), s - Eye()), Vector3d.Exclude(Up(), (Vector3d)c.part.transform.forward)) < 140)   // it can't look back through the pod
				 { far = d; spot = s; } }
				double sla = b.GetLatitude(spot), slo = b.GetLongitude(spot); Func<Vector3d> aim = () => b.GetWorldSurfacePosition(sla, slo, 1);
				FieldCameraView.Toggle(c); for (float t = 0; t < 3f; t += Time.deltaTime) { Point(c, aim()); yield return null; }
				ScreenCapture.CaptureScreenshot(Path.Combine(outDir, "algae-viewfinder.png")); yield return null; yield return null;
				Snap(c, "the surf"); Check("it counts as " + (FieldCameraView.LastSpecies?.Title ?? "nothing"), FieldCameraView.LastSpecies == alga); if (FieldCameraView.LastSpecies == null) { FieldCameraView.Toggle(c); continue; }
				yield return new WaitForSecondsRealtime(2f); ScreenCapture.CaptureScreenshot(Path.Combine(outDir, "algae-result.png")); yield return new WaitForSecondsRealtime(1f);
				Note("  the camera holds " + string.Join(", ", c.GetData().Select(d => d.title + " (data " + d.dataAmount.ToString("F2", ci) + ")").ToArray()));
				foreach (PopupDialog d in FindObjectsOfType<PopupDialog>()) d.Dismiss(); FieldCameraView.Toggle(c); yield return null;
				if (Bestiary.TestHasPhoto("glowalga")) File.Copy(Bestiary.TestPhotoFile("glowalga"), Path.Combine(outDir, "algae-photo" + Path.GetExtension(Bestiary.TestPhotoFile("glowalga"))), true); Check("the photo is kept for the Bestiary", Bestiary.TestHasPhoto("glowalga"));
				yield break;
			}
			Note("  WRONG: no bloom with a beach by night");
		}

		// how many blooms there are, and one flown up to from beyond where it is made, by night and by day: it must come up out of the distance; then its days are over
		IEnumerator BloomsScene()
		{
			FaunaWorld w = FaunaWorld.Instance; CelestialBody b = FlightGlobals.GetHomeBody(); SpeciesDef alga = w.TestSpecies("glowalga"); FaunaWorld.Finder f = FaunaWorld.Finder.Instance;
			void Check(string what, bool ok) => Note((ok ? "  ok: " : "  WRONG: ") + what);
			Note("== blooms"); var clock = System.Diagnostics.Stopwatch.StartNew(); List<double[]> all = w.TestBlooms(b, alga, out int blocks); double ms = clock.Elapsed.TotalMilliseconds;
			double Off(double[] p, double la, double lo) => b.Radius * Vector3d.Angle(b.GetSurfaceNVector(p[0], p[1]), b.GetSurfaceNVector(la, lo)) * Math.PI / 180;
			Note("  " + all.Count + " on " + b.bodyName + " now, in " + blocks + " blocks, " + (ms / blocks).ToString("F3", ci) + " ms a block; from the Space Center: " + string.Join(", ", all.Select(p => Off(p, -0.1, -74.6) / 1000).OrderBy(d => d).Take(8).Select(d => d.ToString("F0", ci)).ToArray()) + " km");
			// a flight of 100 km along the coast: how many come within sight
			var way = all.OrderBy(p => Off(p, -0.1, -74.6)).ToList(); int flights = 0, met = 0; foreach (double[] p in way.Take(40)) { flights++; met += all.Count(q => Math.Abs(q[1] - p[1]) * b.Radius * Math.PI / 180 < 6000 && Math.Abs(q[0] - p[0] - 4.77) < 4.77); }
			Note("  north from a bloom, 100 km long and 12 km wide: " + ((double)met / Math.Max(1, flights)).ToString("F2", ci) + " more on average");
			Hold(b, -0.2, -75.5, false); yield return new WaitForSecondsRealtime(3f); f.open = true; f.Ask(alga); yield return new WaitForSecondsRealtime(1.5f); for (float t = 0; t < 60 && f.answer.Contains("Looking for"); t += Time.unscaledDeltaTime) yield return null; Note("  asked: " + f.answer); f.open = false;
			foreach (bool night in new[] { true, false })
			{
				double sun = b.GetLongitude(Planetarium.fetch.Sun.position) + (night ? 180 : 0), wla, wlo; double[] to = null;
				foreach (double[] p in all.Where(p => Math.Abs(p[0]) < 45).OrderBy(p => Math.Abs(Mathf.DeltaAngle((float)p[1], (float)sun)))) { wla = p[0]; wlo = p[1]; if (FaunaWorld.Waterline(b, ref wla, ref wlo) && p[2] - Planetarium.GetUniversalTime() > 1000) { to = new[] { wla, wlo }; break; } }
				if (to == null) { Note("  WRONG: none " + (night ? "at night" : "by day")); continue; }
				// from the side of the open sea, 23 km to 2.5 km off, 1500 m up
				double deg = 180 / Math.PI / b.Radius, cos = Math.Cos(to[0] * Math.PI / 180), from = Enumerable.Range(0, 24).Select(k => k * Math.PI / 12).OrderByDescending(a => Enumerable.Range(1, 22).Count(k => b.TerrainAltitude(to[0] + 1000 * k * deg * Math.Sin(a), to[1] + 1000 * k * deg * Math.Cos(a) / cos, true) < 0)).First();
				void Go(double m) { double la = to[0] + m * deg * Math.Sin(from), lo = to[1] + m * deg * Math.Cos(from) / cos; Hold(b, la, lo, false, 1500 - Math.Min(0, b.TerrainAltitude(la, lo, true))); }
				Vector3d There() => b.GetWorldSurfacePosition(to[0], to[1], 0); Vector3d Eye() => FlightGlobals.ActiveVessel.vesselTransform.position + (FlightGlobals.ActiveVessel.vesselTransform.position - b.position).normalized * 30;
				FaunaWorld.LiveHerd It() => w.TestLive.Where(h => h.bloom > 0 && h.body == b).OrderBy(h => (FaunaWorld.HerdWorld(h, 0, 0) - There()).magnitude).FirstOrDefault(h => (FaunaWorld.HerdWorld(h, 0, 0) - There()).magnitude < 1500);
				Go(23000); yield return Settle(w, 10f); Check((night ? "night" : "day") + ", " + to[0].ToString("F2", ci) + ", " + to[1].ToString("F2", ci) + ": none yet from 23 km", It() == null);
				double made = 0, first = 0, whole = 0; const float secs = 24;
				IEnumerator Fly()
				{
					for (float t = 0; t < secs; t += Time.deltaTime)
					{
						double m = 23000 * Math.Pow(2500.0 / 23000, t / secs); Go(m); FaunaWorld.LiveHerd h = It(); float s = h?.sea != null && h.sea.HasShore ? FaunaWorld.Shown(h, Eye()) : 0f;
						if (h != null && made == 0) made = m; if (s > 0 && first == 0) first = m; if (s > 0.98f && whole == 0) whole = m; yield return null;
					}
				}
				StartCoroutine(Fly()); yield return Film(night ? "bloom-night" : "bloom-day", There, t => Eye() - There(), secs, false, 40f);
				Check("made " + made.ToString("F0", ci) + " m off, first light from " + first.ToString("F0", ci) + " m, all of it from " + whole.ToString("F0", ci) + " m; blooms there: " + w.TestLive.Count(h => h.bloom > 0), made > 17000 && first > 12000 && whole > 8000);
				FaunaWorld.LiveHerd it = It(); if (it == null) { Note("  WRONG: gone"); continue; }
				it.over = Planetarium.GetUniversalTime(); yield return Film(night ? "bloom-over-night" : "bloom-over-day", There, t => Eye() - There(), 8f, false, 40f);
				Check("its days over: faded to " + it.grow.ToString("F2", ci) + ", " + (w.TestLive.Contains(it) ? "still there" : "gone"), it.grow <= 0 && !w.TestLive.Contains(it));
			}
			holding = false;
		}

		// the glowing surf: a beach at night from where a Kerbal stands, from the air, a boat along it, swimmers; the same water by day
		IEnumerator GlowScene()
		{
			FaunaWorld w = FaunaWorld.Instance; CelestialBody b = FlightGlobals.GetHomeBody(); SpeciesDef alga = w.TestSpecies("glowalga");
			void Check(string what, bool ok) => Note((ok ? "  ok: " : "  WRONG: ") + what);
			Vector3d Pod() => FlightGlobals.ActiveVessel.vesselTransform.position; Vector3d Up(Vector3d p) => (p - b.position).normalized;
			double Ground(double la, double lo) => b.TerrainAltitude(la, lo, true); double deg = 180 / Math.PI / b.Radius;
			// a beach: 40 m out at sea 1 to 4 m deep, 40 m inland 0.5 to 6 m high, on one line
			bool Beach(double la, double lo, out double wla, out double wlo, out double way, bool best)
			{
				wla = la; wlo = lo; way = 0; if (!FaunaWorld.Waterline(b, ref wla, ref wlo)) return false; double cos = Math.Cos(wla * Math.PI / 180);
				for (int k = 0; k < 16; k++)
				{
					way = k * Math.PI / 8; double y = 40 * deg * Math.Sin(way), x = 40 * deg * Math.Cos(way) / cos, sea = Ground(wla + y, wlo + x), land = Ground(wla - y, wlo - x);
					if (sea >= -1 || sea <= -4 || land <= 0.5 || land >= 6) continue;
					if (!best) return true;
					double c = Math.Cos(way), s = Math.Sin(way), la0 = wla, lo0 = wlo; double At(double e, double a) => Ground(la0 + (e * s + a * c) * deg, lo0 + (e * c - a * s) * deg / cos);   // flat and straight for the camera
					if (At(-15, 0) < 1.6 && new double[] { -60, -30, 30, 60 }.All(a => At(12, a) < 0 && At(-12, a) > 0)) return true;
				}
				return false;
			}
			foreach (bool night in new[] { true, false })
			{
				Note("== glow: " + (night ? "at night" : "by day")); double wla = 0, wlo = 0, way = 0;
				if (!new[] { true, false }.Any(best => Find(w, b, alga, b.GetLongitude(Planetarium.fetch.Sun.position) + (night ? 180 : 20), out _, out _, 0, (x, y) => Math.Abs(x) < 40 && (!best || Math.Abs(Mathf.DeltaAngle((float)y, (float)b.GetLongitude(Planetarium.fetch.Sun.position) + (night ? 180f : 20f))) < 50f) && Beach(x, y, out wla, out wlo, out way, best)))) { Note("  WRONG: no beach"); yield break; }   // the ice shelves have cliffs
				Vector3d Spot(double sea, double along, double high) { double c = Math.Cos(way), s = Math.Sin(way), e = sea * c - along * s, n = sea * s + along * c; return b.GetWorldSurfacePosition(wla + n * deg, wlo + e * deg / Math.Cos(wla * Math.PI / 180), high); }
				double Land(double sea, double along) { Vector3d p = Spot(sea, along, 0); double la = b.GetLatitude(p), lo = b.GetLongitude(p); return DrawnGround.Sample(b, la, lo, out double g, out _) ? g : Ground(la, lo); }
				Note("  beach at " + wla.ToString("F4", ci) + ", " + wlo.ToString("F4", ci) + ": ground 40, 20, 10 m out and in " + string.Join(", ", new double[] { 40, 20, 10, -10, -20, -40 }.Select(d => Land(d, 0).ToString("F1", ci)).ToArray()));
				Vector3d back = Spot(-120, -60, 0); Hold(b, b.GetLatitude(back), b.GetLongitude(back), false); yield return Settle(w, 8f);
				w.TestSpawn("glowalga", Spot(5, 0, 0), 1, true); FaunaWorld.LiveHerd h = w.TestPutHerd("glowalga"); if (h == null) { Note("  WRONG: no bloom"); yield break; }
				yield return WaitFor(() => h.sea != null && h.sea.HasShore, 60f, "the shore read"); yield return new WaitForSeconds(6f);
				double eye = Math.Max(Land(-14, 0), 0) + 1.7; string at = night ? "glow-" : "glow-day-";
				yield return Film(at + "beach", () => Spot(-14, 0, eye) + (Spot(18, 26, 0) - Spot(-14, 0, eye)).normalized * 10, t => -(Spot(18, 26, 0) - Spot(-14, 0, eye)).normalized * 10, night ? 14f : 4f, false, 60f);
				yield return Film(at + "above", () => Spot(15, 4 * 5, 0), t => Spot(-45, -70 + 4 * 5, 45) - Spot(15, 20, 0), night ? 10f : 4f, false, 55f);
				Check("shader drawn, algae at the waterline " + w.TestBloom(Spot(4, 0, 0)).ToString("F2", ci), h.sea != null);
				if (!night) { w.TestClearPut("glowalga"); continue; }
				double speed = 7, secs = 12, from = -45, far = new double[] { 55, 75, 95, 120, 150 }.FirstOrDefault(s => Enumerable.Range(0, 11).All(k => Land(s, from + 8.5 * k) < -1.5)); if (far == 0) far = 55;
				IEnumerator Sail() { for (float t = 0; t < secs + 1; t += Time.deltaTime) { double u = Math.Min(t, secs); Vector3d p = Spot(far, from + speed * u, 0); FaunaWorld.TestCraftVelocity = u < secs ? (Spot(far, 1, 0) - Spot(far, 0, 0)) * speed : Vector3d.zero; Hold(b, b.GetLatitude(p), b.GetLongitude(p), true); yield return null; } }
				Hold(b, b.GetLatitude(Spot(far, from, 0)), b.GetLongitude(Spot(far, from, 0)), true); yield return Settle(w, 3f); StartCoroutine(Sail());
				yield return Film("glow-boat", Pod, t => (Spot(55, 0, 0) - Spot(55, 15, 0)) + (Spot(66, 0, 0) - Spot(55, 0, 0)) + Up(Pod()) * 7, (float)secs, false, 50f); FaunaWorld.TestCraftVelocity = Vector3d.zero;
				// the same boat again, the camera going up and away from it: 15 m to 6 km
				speed = 4; secs = 15; Hold(b, b.GetLatitude(Spot(far, from, 0)), b.GetLongitude(Spot(far, from, 0)), true); yield return Settle(w, 3f); StartCoroutine(Sail());
				yield return Film("glow-zoom", Pod, t => ((Spot(75, 0, 0) - Spot(55, 0, 0)).normalized + Up(Pod())) * 0.7 * 15 * Math.Pow(400, Math.Min(1, t / 14)), (float)secs, false, 50f); FaunaWorld.TestCraftVelocity = Vector3d.zero;
				// the giant, where the bloom is deep enough; its next breath is not far off
				Vector3d deep = (from s in Enumerable.Range(3, 14) from a in Enumerable.Range(-8, 17) select Spot(25 * s, 25 * a, 0)).OrderBy(p => (Ground(b.GetLatitude(p), b.GetLongitude(p)) > -14 ? 1000 + Ground(b.GetLatitude(p), b.GetLongitude(p)) : 0) - 100 * w.TestBloom(p)).First();   // in the thick of it
				Note("  the giant's water: " + Ground(b.GetLatitude(deep), b.GetLongitude(deep)).ToString("F0", ci) + " m, algae " + w.TestBloom(deep).ToString("F2", ci)); Hold(b, b.GetLatitude(deep), b.GetLongitude(deep), true); yield return Settle(w, 3f);
				SpeciesDef great = w.TestSpecies("greatbandpaddle"); double breath = great.Stats.Breathes; great.Stats.Breathes = 30; w.TestSpawn("greatbandpaddle", deep + (Spot(0, 40, 0) - Spot(0, 0, 0)), 1, true); yield return new WaitForSeconds(2f); Func<Vector3d> fish = Smooth(() => w.TestNearestAnimal("greatbandpaddle", deep));
				yield return Film("glow-giant", () => { Vector3d f = fish(); return f - Up(f) * b.GetAltitude(f); }, t => (Spot(-24, -14, 0) - Spot(0, 0, 0)) + Up(fish()) * 11, 32f, false, 50f); great.Stats.Breathes = breath; Note("  " + w.TestSwim("greatbandpaddle")); w.TestClearPut("greatbandpaddle"); w.TestClearPut("glowalga");
			}
			holding = false;
		}

		IEnumerator SeaScene()
		{
			FaunaWorld w = FaunaWorld.Instance; CelestialBody b = FlightGlobals.GetHomeBody();
			void Check(string what, bool ok) => Note((ok ? "  ok: " : "  WRONG: ") + what);
			Vector3d Pod() => FlightGlobals.ActiveVessel.vesselTransform.position;   // where it is drawn: GetWorldPos3D was metres lower
			Vector3d Up(Vector3d p) => (p - b.position).normalized;
			Vector3d East(Vector3d p) => Vector3d.Exclude(Up(p), b.GetWorldSurfacePosition(b.GetLatitude(p), b.GetLongitude(p) + 0.01, 0) - b.GetWorldSurfacePosition(b.GetLatitude(p), b.GetLongitude(p), 0)).normalized;
			Vector3d Off(Vector3d p, double e, double nth, double h) => East(p) * e + Vector3d.Cross(Up(p), East(p)) * nth + Up(p) * h;
			double noon = b.GetLongitude(Planetarium.fetch.Sun.position); lowest = 0.35;
			Func<Vector3d> Fixed(double la, double lo, double alt) => () => b.GetWorldSurfacePosition(la, lo, alt);

			Note("== sea: the worm garden");
			SpeciesDef worm = w.TestSpecies("ribbonworm");
			double lat = 0, lon = 0; if (worm != null && Find(w, b, worm, noon, out lat, out lon, 0, (x, y) => b.TerrainAltitude(x, y, true) is double t && t > -16 && t < -8))
			{
				Hold(b, lat, lon, true); holdUpright = true; FaunaWorld.TestCraftVelocity = Vector3d.zero; yield return Settle(w, 8f);
				w.TestSpawn("ribbonworm", Pod() + Off(Pod(), 40, 0, 0), 1, true); yield return new WaitForSeconds(4f);
				FaunaWorld.LiveHerd g = w.TestPutHerd("ribbonworm");
				if (g?.colony == null) Note("  WRONG: no colony");
				else
				{
					int n = g.colony.x.Length; double cla = b.GetLatitude(FaunaWorld.HerdWorld(g, 0, 0)), clo = b.GetLongitude(FaunaWorld.HerdWorld(g, 0, 0)), floor = b.TerrainAltitude(cla, clo, true);
					for (int i = 0; i < n; i++) g.colony.back[i] = 0;
					Note("  " + n + " worms, " + g.colony.Up + " out of the sand, " + (-floor).ToString("F1", ci) + " m down; tide " + Math.Sin(4 * Math.PI * Planetarium.GetUniversalTime() / b.solarDayLength + clo * Math.PI / 90).ToString("F2", ci));
					for (int i = 0; i < n; i++) g.colony.shown[i] = 1f;   // whatever the hour of the tide: the film shows them out
					Func<Vector3d> mid = Fixed(cla, clo, floor + 0.7);
					yield return Film("sea-garden", mid, t => Off(mid(), -5 + 0.25 * t, -4, 1.2), 10f);
					Check(g.colony.Up + " of " + n + " out while nothing is near", g.colony.Up > n / 3);
					// the pod comes along the floor: a gap opens round it, and closes behind it
					Vector3d from = Pod(), to = from + (mid() - from) * 1.9; FaunaWorld.TestCraftVelocity = (to - from).normalized * 4; StartCoroutine(FlyBy(b, from, to, (to - from).magnitude / 4, 2.2));
					int least = n; IEnumerator Watch() { for (int k = 0; k < 200; k++) { least = Math.Min(least, g.colony.Up); yield return new WaitForSeconds(0.1f); } }
					StartCoroutine(Watch());
					yield return Film("sea-garden-dive", mid, t => Off(mid(), 3, -13, 5), 20f);
					Check("the pod coming through: at least " + least + " still out", least < n * 2 / 3);
					FaunaWorld.TestCraftVelocity = Vector3d.zero; Hold(b, lat, lon, true); int low = g.colony.Up; yield return new WaitForSeconds(75f);
					Check("75 s after it has gone: " + low + " -> " + g.colony.Up + " out", g.colony.Up > low);
					w.TestClearPut("ribbonworm");
				}
			}
			else Note("  no worms (not installed), or no place for them");

			Note("== sea: glow algae");
			if (Find(w, b, w.TestSpecies("glowalga"), noon + 180, out lat, out lon, 0, (x, y) => b.TerrainAltitude(x, y, true) < -15 && !FaunaWorld.Waterline(b, ref x, ref y)))   // it would move to that shore
			{
				Hold(b, lat, lon, true); yield return Settle(w, 8f);
				w.TestSpawn("glowalga", Pod(), 1, true); yield return WaitFor(() => w.TestPutHerd("glowalga")?.grow >= 1f, 60f, "the bloom");
				int still = FaunaWorld.Flashes; yield return new WaitForSeconds(3f); still = FaunaWorld.Flashes - still;
				double speed = 9, secs = 14; Vector3d from = Pod(), to = from + East(from) * speed * secs; double sla = b.GetLatitude(from), slo = b.GetLongitude(from), slo1 = b.GetLongitude(to);
				IEnumerator Sail() { for (float t = 0; t < secs + 3; t += Time.deltaTime) { double u = Math.Min(t / secs, 1); FaunaWorld.TestCraftVelocity = u < 1 ? East(Pod()) * speed : Vector3d.zero; Hold(b, sla, slo + (slo1 - slo) * u, true); yield return null; } }
				int before = FaunaWorld.Flashes; StartCoroutine(Sail());
				yield return Film("sea-glow-boat", Pod, t => Off(Pod(), -14, -9, 6), 14f);
				Check("lying still " + still + " flashes in 3 s; at " + speed + " m/s " + (FaunaWorld.Flashes - before) + " in 14 s", still == 0 && FaunaWorld.Flashes - before > 1000);
				FaunaWorld.TestCraftVelocity = Vector3d.zero;
				before = FaunaWorld.Flashes; Vector3d thick = (from x in Enumerable.Range(-6, 13) from y in Enumerable.Range(-6, 13) select Off(Pod(), 25 * x, 25 * y, 0)).OrderByDescending(o => w.TestBloom(Pod() + o) - (o.magnitude < 25 ? 1 : 0)).First();
				w.TestSpawn("bandpaddle", Pod() + thick, 2, true); yield return new WaitForSeconds(2f);
				Func<Vector3d> fish = Smooth(() => w.TestNearestAnimal("bandpaddle", Pod()));
				FaunaWorld.LiveHerd two = w.TestPutHerd("bandpaddle"); FaunaWorld.FromWorld(two, Pod(), out double px, out double py); two.herd.Threaten(px, py, 20, 1000);
				yield return Film("sea-glow-fish", fish, t => Off(fish(), -8, -8, 5), 12f);
				Check("two bandpaddles bolting: " + (FaunaWorld.Flashes - before) + " flashes; algae there " + w.TestBloom(fish()).ToString("F2", ci) + "; " + w.TestSwim("bandpaddle"), FaunaWorld.Flashes > before + 200);
				w.TestClearPut("bandpaddle"); w.TestClearPut("glowalga");
			}
			else Note("  WRONG: no place for the algae");

			Note("== sea: Bandpaddle");
			if (Find(w, b, w.TestSpecies("bandpaddle"), noon, out lat, out lon))
			{
				Hold(b, lat, lon, true); yield return Settle(w, 6f); w.TestSpawn("bandpaddle", Pod() + Off(Pod(), 80, 0, 0), 2, true); yield return new WaitForSeconds(3f);
				Func<Vector3d> fish = Smooth(() => w.TestNearestAnimal("bandpaddle", Pod())); Note("  " + w.TestSwim("bandpaddle"));
				yield return Film("sea-bandpaddle", fish, t => Off(fish(), 4 * Math.Cos(0.15 * t), 4 * Math.Sin(0.15 * t), 0.6), 10f); w.TestClearPut("bandpaddle");
			}
			else Note("  WRONG: no place for the Bandpaddle");

			foreach (string kind in new[] { "mudknuckle", "wallowback" })
			{
				Note("== sea: " + kind); SpeciesDef sp = w.TestSpecies(kind);
				if (!Find(w, b, sp, noon - 40, out lat, out lon)) { Note("  WRONG: no beach for it"); continue; }
				Hold(b, lat, lon, false); yield return Settle(w, 8f);
				foreach (string l in w.TestHerds(Pod()).Where(l => l.Contains(kind)).Take(3)) Note("  " + l);
				Vector3d near = w.TestNearestAnimal(kind, Pod()); if (near == Pod()) { Note("  none lives at this beach, some put there"); w.TestSpawn(kind, Pod(), sp.HerdMax); yield return new WaitForSeconds(2f); near = w.TestNearestAnimal(kind, Pod()); }
				Hold(b, b.GetLatitude(near), b.GetLongitude(near), false, 400); yield return Settle(w, 8f);
				FaunaWorld.LiveHerd h = w.TestHerdNear(kind, Pod()); Func<Vector3d> one = Smooth(() => w.TestNearestAnimal(kind, near));
				int Wet() => h.herd.A.Count(a => a.Alive && a.Bed < -0.5 * h.herd.S.Draft);
				Note("  " + h.herd.A.Length + " of them, " + Wet() + " in the water");
				yield return Film("sea-" + kind, one, t => Off(one(), 9, -9 + 0.3 * t, 3), 8f);
				int was = Wet(); FaunaWorld.FromWorld(h, near, out double tx, out double ty); double ax = 0, ay = 0; int alive = 0; foreach (Animal a in h.herd.A) if (a.Alive) { ax += a.X; ay += a.Y; alive++; }
				double gx = h.herd.A[0].X, gy = h.herd.A[0].Y; for (double r = 5; r < 300; r += 5) { bool up = false; for (int k = 0; k < 12 && !up; k++) { double x = ax / alive + r * Math.Cos(k * Math.PI / 6), y = ay / alive + r * Math.Sin(k * Math.PI / 6); if (h.herd.Bed != null && h.herd.Bed(x, y) > 4) { gx = x; gy = y; up = true; } } if (up) break; }
				h.herd.Threaten(gx, gy, 30, 1000);   // from up the beach
				Func<Vector3d> mid = Smooth(() => { double x = 0, y = 0; int n = 0; foreach (Animal a in h.herd.A) if (a.Alive) { x += a.X; y += a.Y; n++; } return FaunaWorld.SpotWorld(h, x / n, y / n, 1); });
				int splashes = FaunaWorld.Splashes;
				yield return Film("sea-" + kind + "-flee", mid, t => Off(mid(), 24, -24, 9), 14f);
				if (sp.Stats.Sinks) Check("scared from the land: " + was + " -> " + Wet() + " of " + alive + " wade, deepest " + (-h.herd.A.Min(a => a.Bed)).ToString("F1", ci) + " m", h.herd.AliveCount == alive && h.herd.A.All(a => -a.Bed <= sp.Stats.WaterDepth + 0.5));
				else Check("scared from the land: " + was + " -> " + Wet() + " of " + alive + " in the water, " + (FaunaWorld.Splashes - splashes) + " splashes, " + h.herd.A.Count(a => a.Alive && a.Bed < -0.1) + " with wet feet", h.herd.A.Count(a => a.Alive && a.Bed < -0.1) > Math.Min(was, alive / 2));   // 1 m/s: not all get there in 14 s
				yield return Film("sea-" + kind + "-afloat", one, t => Off(one(), 7, -7, 1.6), 8f);
			}
			lowest = 1; holdUpright = false; holding = false;
		}

		// "Find animals" for kinds that are not near: the way it names is followed, and the herd is there
		IEnumerator WayScene()
		{
			FaunaWorld w = FaunaWorld.Instance; FaunaWorld.Finder f = FaunaWorld.Finder.Instance; CelestialBody b = FlightGlobals.GetHomeBody();
			Note("== way"); f.open = true;
			IEnumerator Ask(SpeciesDef s) { f.Ask(s); yield return new WaitForSecondsRealtime(1.5f); for (float t = 0; t < 60 && f.answer.Contains("Looking for"); t += Time.unscaledDeltaTime) yield return null; }
			foreach (string name in new[] { "strider", "kakty", "gloamer", "mudknuckle", "lumenfin", "dunewing", "hornling", "zerx" })
			{
				SpeciesDef sp = w.TestSpecies(name); if (sp == null) { Note("  WRONG: no " + name); continue; }
				Hold(b, 0.5, -76, false); yield return new WaitForSecondsRealtime(3f);   // grassland west of the Space Center
				float t0 = Time.realtimeSinceStartup; yield return Ask(sp); Note("  " + name + " after " + (Time.realtimeSinceStartup - t0).ToString("F1", ci) + " s: " + f.answer);
				if (name == "strider") { f.shown = 100f; yield return null; ScreenCapture.CaptureScreenshot(Path.Combine(outDir, "way-shown.png")); yield return new WaitForSecondsRealtime(1f); f.shown = 0f; }
				for (int hop = 0; hop < 3 && w.TestNearestKind(sp) > 3000 && !f.answer.Contains("The nearest are") && w.TestFound(out double lat, out double lon); hop++)   // a place fit for it, then the herd nearest to that
				{
					Hold(b, lat, lon + 0.05, sp.Stats.Medium == Medium.Water); yield return new WaitForSecondsRealtime(12f);
					yield return Ask(sp); Note("    there: " + f.answer);
				}
				if (sp.LivesAt != null && f.way != null) { Vector3d at = f.way.Value; Hold(b, b.GetLatitude(at), b.GetLongitude(at) + 0.005, false); yield return new WaitForSecondsRealtime(8f); }
				double off = w.TestNearestKind(sp); Note((off < 3000 ? "  ok: " : "  WRONG: ") + name + " found " + off.ToString("F0", ci) + " m off");
			}
			f.open = false; holding = false;
		}

		IEnumerator ReactScene()
		{
			FaunaWorld w = FaunaWorld.Instance; CelestialBody b = FlightGlobals.GetHomeBody();
			void Check(string what, bool ok) => Note((ok ? "  ok: " : "  WRONG: ") + what);
			double hour = b.GetLongitude(Planetarium.fetch.Sun.position) - 45;
			if (!Find(w, b, w.TestSpecies("kakty"), hour, out double lat, out double lon)) { Note("== react: WRONG: no spot"); yield break; }   // open desert: in the meadow ferns hid all of it (2026-12-23)
			Note("== react: held on land at " + lat.ToString("F2", ci) + ", " + lon.ToString("F2", ci));
			Hold(b, lat, lon, false, 0.2); holdUpright = true; FaunaWorld.TestCraftVelocity = Vector3d.zero;
			yield return Settle(w, 6f);
			SpeciesStats st = w.TestSpecies("strider").Stats;
			Vector3d Pod() => FlightGlobals.ActiveVessel.vesselTransform.position;   // where it is drawn: GetWorldPos3D was metres lower
			Vector3d Up(Vector3d p) => (p - b.position).normalized;
			Vector3d East(Vector3d p) => Vector3d.Exclude(Up(p), b.GetWorldSurfacePosition(b.GetLatitude(p), b.GetLongitude(p) + 0.01, 0) - b.GetWorldSurfacePosition(b.GetLatitude(p), b.GetLongitude(p), 0)).normalized;
			Vector3d Off(Vector3d p, double e, double nth, double h) => East(p) * e + Vector3d.Cross(Up(p), East(p)) * nth + Up(p) * h;
			FaunaWorld.LiveHerd H() => w.TestPutHerd("strider");

			// a parked craft in the way of a herd that bolts
			w.TestSpawn("strider", Pod() + Off(Pod(), 14, 0, 0), 14, true);
			yield return WaitFor(() => H().herd.Posts != null, 20f, "the craft's posts");
			int posts = H().herd.Posts.Posts.Count(p => p.Tree && p.Rock == -1);
			Vessel parked = FlightGlobals.ActiveVessel; Check("the parked pod is " + posts + " posts in their way (" + parked.situation + ", landed " + parked.LandedOrSplashed + ", packed " + parked.packed + ", " + parked.vesselSize.magnitude.ToString("F1", ci) + " m wide, " + FaunaWorld.OverGround(b, parked.CoMD).ToString("F1", ci) + " m over the ground)", posts > 0);
			double inside = 0; int looks = 0; bool watch = true;
			IEnumerator Watch() { while (watch) { foreach (Animal a in H().herd.A) { looks++; foreach (Post p in H().herd.Posts.Posts) if (p.Rock == -1) inside = Math.Max(inside, p.R - Herd.Dist(p.X - a.X, p.Y - a.Y)); } yield return null; } }
			IEnumerator Bolt() { yield return new WaitForSeconds(1.5f); FaunaWorld.FromWorld(H(), Pod() + Off(Pod(), 45, 0, 0), out double x, out double y); H().herd.Threaten(x, y, 10, 1000); }
			StartCoroutine(Watch()); StartCoroutine(Bolt());
			yield return Film("react-park", Pod, t => Off(Pod(), -10, -16, 7), 8f);
			watch = false;
			Check("none ran through it: a body's middle at most " + inside.ToString("F2", ci) + " m inside a post (" + looks + " looks)", inside < 0.1);
			w.TestClearPut("strider");

			// without their fear of it, or none would stand there to be hit
			double flee = st.FleeRadius, alert = st.AlertRadius; st.FleeRadius = st.AlertRadius = 0.01;
			IEnumerator Drive(string film, double speed, double secs)
			{
				Vector3d from = Pod(), to = from + East(from) * speed * secs; w.TestSpawn("strider", from + East(from) * (speed * 1.5 + 4), 5, true);
				yield return new WaitForSeconds(1f);
				FaunaWorld.LiveHerd h = H(); for (int i = 0; i < 5; i++) { FaunaWorld.FromWorld(h, Pod() + Off(Pod(), speed * 1.2 + 4 + 3 * i, 0.5 * (i % 2), 0), out h.herd.A[i].X, out h.herd.A[i].Y); h.herd.A[i].State = AnimalState.Graze; h.herd.A[i].Timer = 60; h.herd.A[i].Heading = 1.4 + i; }
				yield return new WaitForSeconds(1f);
				FaunaWorld.TestCraftVelocity = East(Pod()) * speed; StartCoroutine(FlyBy(b, Pod(), to, secs, 0.2));
				yield return Film(film, () => Pod() + Off(Pod(), 0.4 * speed, 0, 0), t => Off(Pod(), 0, -10 - speed * 0.8, 5), (float)secs + 2f);
				FaunaWorld.TestCraftVelocity = Vector3d.zero;
			}
			int bumps = FaunaWorld.Bumps, over = FaunaWorld.Runover;
			yield return Drive("react-nudge", 4, 6);
			Check("at 4 m/s: " + (FaunaWorld.Bumps - bumps) + " touches push them aside, " + (FaunaWorld.Runover - over) + " die", FaunaWorld.Bumps > bumps && FaunaWorld.Runover == over);
			w.TestClearPut("strider"); over = FaunaWorld.Runover;
			yield return Drive("react-hit", 18, 3);
			int dead = FaunaWorld.Runover - over; FaunaWorld.LiveHerd hit = H();
			Check("at 18 m/s: " + dead + " of 5 die, " + hit.herd.A.Count(a => a.Carcass) + " bodies, slid with it: " + string.Join(", ", hit.herd.A.Where(a => a.Carcass).Select(a => a.Speed.ToString("F1", ci) + " m/s now").ToArray()), dead > 0 && hit.herd.A.Count(a => a.Carcass) == dead);
			st.FleeRadius = flee; st.AlertRadius = alert;
			if (dead > 0)
			{
				// a hungry pair of gloamers (made day animals for this) finds a body
				int bi = Array.FindIndex(hit.herd.A, a => a.Carcass); Vector3d Body() => FaunaWorld.AnimalWorld(hit, bi);
				SpeciesDef l = w.TestSpecies("gloamer"); Activity was = l.Stats.Activity; l.Stats.Activity = Activity.Always;
				w.TestSpawn("gloamer", Body() + Off(Body(), -35, 10, 0), 2, true); w.TestMakeHungry();
				FaunaWorld.LiveHerd two = w.TestPutHerd("gloamer"); float t0 = Time.time;
				yield return Film("react-find", Body, t => Off(Body(), 9, -9, 4), 10f);
				while (Time.time - t0 < 120 && !two.herd.A.Any(a => a.State == AnimalState.Eat)) yield return null;
				Check("gloamers eat at the body after " + (Time.time - t0).ToString("F0", ci) + " s", two.herd.A.Any(a => a.State == AnimalState.Eat));
				yield return new WaitForSeconds(20f);
				Animal old = hit.herd.A[bi]; Note("  of the body " + old.Left.ToString("P0", ci) + " left now, " + old.Goal.ToString("P0", ci) + " when they are done");
				hit.herd.A[bi].Left = hit.herd.A[bi].Goal;
				yield return Film("react-feed", Body, t => Off(Body(), 5, -5, 2.5), 8f);
				l.Stats.Activity = was; w.TestClearPut("gloamer");
			}
			w.TestClearPut("strider");

			// a stampede on dry ground
			if (!Find(w, b, w.TestSpecies("kakty"), hour, out lat, out lon)) { Note("  WRONG: no desert"); yield break; }
			Hold(b, lat, lon, false); yield return Settle(w, 6f);
			int puffs = FaunaWorld.Puffs; w.TestSpawn("mossback", Pod() + Off(Pod(), 30, 0, 0), 24, true); yield return new WaitForSeconds(3f);
			FaunaWorld.LiveHerd run = w.TestPutHerd("mossback"); FaunaWorld.FromWorld(run, Pod(), out double px, out double py); run.herd.Threaten(px, py, 25, 1000);
			Vector3d Mid() => w.TestNearestAnimal("mossback", Pod() + Off(Pod(), 500, 0, 0));
			yield return new WaitForSeconds(2f);
			yield return Film("react-dust", Mid, t => Off(Mid(), 25, -38, 8), 10f);
			Check("dust behind 24 mossbacks: " + (FaunaWorld.Puffs - puffs) + " puffs (dusty ground: " + run.dusty + ")", FaunaWorld.Puffs > puffs + 20);
			w.TestClearPut("mossback");
		}

		IEnumerator HabitScene()
		{
			FaunaWorld w = FaunaWorld.Instance; CelestialBody b = FlightGlobals.GetHomeBody();
			void Check(string what, bool ok) => Note((ok ? "  ok: " : "  WRONG: ") + what);
			if (!Find(w, b, w.TestSpecies("mossback"), b.GetLongitude(Planetarium.fetch.Sun.position) - 35, out double lat, out double lon)) { Note("== habit: WRONG: no spot"); yield break; }
			Note("== habit: held on land at " + lat.ToString("F2", ci) + ", " + lon.ToString("F2", ci));
			Hold(b, lat, lon, false); holdUpright = true;
			FaunaWorld.TestCraftVelocity = Vector3d.zero;
			yield return Settle(w, 6f);
			Guid id = FlightGlobals.ActiveVessel.id;
			Vector3d Pod() => FlightGlobals.ActiveVessel.GetWorldPos3D();
			Vector3d Up(Vector3d p) => (p - b.position).normalized;
			Vector3d East(Vector3d p) => Vector3d.Exclude(Up(p), b.GetWorldSurfacePosition(b.GetLatitude(p), b.GetLongitude(p) + 0.01, 0) - b.GetWorldSurfacePosition(b.GetLatitude(p), b.GetLongitude(p), 0)).normalized;
			Vector3d Off(Vector3d p, double e, double nth, double h) => East(p) * e + Vector3d.Cross(Up(p), East(p)) * nth + Up(p) * h;
			int fled = 0;
			IEnumerator Round(string film)
			{
				w.TestClearPut("mossback");
				Vector3d herd = Pod() + Off(Pod(), 57, 0, 0);
				w.TestSpawn("mossback", herd, 5, true);
				yield return new WaitForSeconds(3f);
				Note("  scale " + FaunaScenario.Tame.Scale(id).ToString("F3", ci) + "; the mossbacks " + w.TestMeanDistance("mossback", Pod(), out _).ToString("F0", ci) + " m off, nearest " + (w.TestNearestAnimal("mossback", Pod()) - Pod()).magnitude.ToString("F0", ci) + " m");
				fled = 0;
				IEnumerator Move() { yield return new WaitForSeconds(2f); FaunaWorld.TestCraftVelocity = East(Pod()) * 6; for (int k = 0; k < 30; k++) { fled = Math.Max(fled, w.TestFled("mossback")); yield return new WaitForSeconds(0.1f); } FaunaWorld.TestCraftVelocity = Vector3d.zero; for (int k = 0; k < 20; k++) { fled = Math.Max(fled, w.TestFled("mossback")); yield return new WaitForSeconds(0.1f); } }
				StartCoroutine(Move());
				Vector3d mid = Pod() + Off(Pod(), 28, 0, 0);
				double mla = b.GetLatitude(mid), mlo = b.GetLongitude(mid), malt = b.TerrainAltitude(mla, mlo, true) + 2;
				if (film != null) yield return Film(film, () => b.GetWorldSurfacePosition(mla, mlo, malt), t => Off(b.GetWorldSurfacePosition(mla, mlo, malt), 0, -75, 18), 9f);
				else yield return new WaitForSeconds(9f);
				Note("  " + w.TestStates("mossback", herd));
			}
			yield return Round("habit-new");
			Check("a craft new to them: " + fled + " of 5 bolted when it moved", fled >= 4);
			double ut0 = Planetarium.GetUniversalTime(), days = Habituation.Days * Habituation.Day;
			Note("  time warp for 10 Kerbin days");
			TimeWarp.SetRate(TimeWarp.fetch.warpRates.Length - 1, true);
			yield return WaitFor(() => Planetarium.GetUniversalTime() > ut0 + days + 600 || TimeWarp.CurrentRateIndex == 0, 300f, "10 days of warp");
			TimeWarp.SetRate(0, true);
			Note("  warped " + ((Planetarium.GetUniversalTime() - ut0) / Habituation.Day).ToString("F1", ci) + " Kerbin days");
			yield return Settle(w, 6f);
			Check("used to the pod after 10 days still: scale " + FaunaScenario.Tame.Scale(id).ToString("F3", ci), FaunaScenario.Tame.Scale(id) < 0.26);
			// one of a herd comes to look at the base they know, from ever nearer
			Vector3d beside = Pod() + Off(Pod(), 0, 45, 0); w.TestClearPut("mossback"); w.TestSpawn("strider", beside, 9, true); yield return new WaitForSeconds(2f); FaunaWorld.LiveHerd look = w.TestPutHerd("strider"); look.herd.TestEager = true;
			double Off2() => look.herd.Curious < 0 ? 999 : (FaunaWorld.AnimalWorld(look, look.herd.Curious) - Pod()).magnitude; int came = -1; double nearest = 999;
			for (int k = 0; k < 4 && Off2() >= 17; k++)   // three of four herds send one within 200 s
			{
				if (k > 0) { w.TestClearPut("strider"); w.TestSpawn("strider", beside, 9, true); yield return new WaitForSeconds(2f); look = w.TestPutHerd("strider"); look.herd.TestEager = true; came = -1; }
				for (float t = 0; t < 200f && Off2() >= 17; t += Time.deltaTime) { if (look.herd.Curious >= 0) came = look.herd.Curious; yield return null; }
			}
			Note("  visitor " + came + " is " + Off2().ToString("F0", ci) + " m off; known " + look.herd.ThingKnown.ToString("F2", ci) + ", hull " + look.herd.ThingWide.ToString("F1", ci) + " m, posts " + (look.herd.Posts?.Posts.Count(p => p.Rock == -1) ?? 0));
			if (came >= 0) yield return Film("visit", () => FaunaWorld.AnimalWorld(look, came), t => { double d = (FaunaWorld.AnimalWorld(look, came) - Pod()).magnitude; if (d < nearest) nearest = d; return Off(Pod(), 9, -7, 3); }, 30f, false, 50f);
			Check("it came up to the pod: " + nearest.ToString("F1", ci) + " m, visits " + look.herd.Visited, came >= 0 && look.herd.Visited > 0 && nearest < 6); w.TestClearPut("strider");
			yield return Round("habit-used");
			Check("a base they know: " + fled + " of 5 bolted when it moved", fled <= 1);
			yield return new WaitForSeconds(1f);
			Check("calm again after that scare, half of it gone: scale " + FaunaScenario.Tame.Scale(id).ToString("F3", ci), Math.Abs(FaunaScenario.Tame.Scale(id) - 0.625) < 0.01);
			yield return Round(null);
			Check("so the next move scares them again from 72 m: " + fled + " of 5 bolted", fled >= 4);
			w.TestClearPut("mossback");
			holding = false; holdUpright = false;
		}

		// every page of the editor as a new player meets it, and what it used to say wrongly (review 2026-12-22)
		IEnumerator EditorTour()
		{
			Note("== tour: editor"); FaunaWorld.CreatureEditor e = FaunaWorld.CreatureEditor.Instance; int n = 0;
			void Check(string what, bool ok) => Note((ok ? "  ok: " : "  WRONG: ") + what);
			IEnumerator Picture(string what) { yield return new WaitForSecondsRealtime(0.8f); ScreenCapture.CaptureScreenshot(Path.Combine(outDir, "tour-" + n++.ToString("00") + "-" + what + ".png")); yield return new WaitForSecondsRealtime(0.4f); }
			e.Open(); yield return Picture("start"); e.TestOpen("ours", "install"); yield return new WaitForSecondsRealtime(2f); e.scroll.y = 500f; yield return Picture("start-open");
			e.TrySample(); if (e.node == null) throw new Exception("no sample: " + e.status);
			string[] pages = { "model", "animations", "performance", "behaviour", "home", "save", "text", "sounds" };
			foreach (int k in new[] { 0, 1, 3, 4, 5, 2, 6, 7 })
			{
				e.Go(k); yield return null; yield return null; if (k == 4) yield return WaitFor(() => !e.mapping, 120f, "the map");
				yield return Picture(pages[k]);
			}
			e.Show("walk"); yield return null; yield return null;
			Check("the ground is as wide as its squares say: " + e.Across.ToString("F0", ci) + " m, squares of " + e.Square.ToString("F1", ci) + " m", Mathf.Abs(e.Across - 400f * e.Square) < 1f);
			Check("the Animations page is about what the preview plays: " + e.Picking, e.Picking == "walk"); e.Show("graze"); Check("and follows it: " + e.Picking, e.Picking == "graze"); e.Show("walk");
			Check("nothing missing for the sample", e.Missing() == "");
			e.Go(0); e.TestOpen("stand", "colour", "parts"); yield return Picture("model-open");
			e.Go(1); e.TestOpen("pace"); e.scroll.y = 400f; yield return Picture("animations-open");
			e.Go(3); e.node.SetValue("diet", "predator", true); e.node.SetValue("fleeRadius", "140", true); e.Rebuild(); e.TestOpen("more"); yield return Picture("behaviour-hunter"); e.scroll.y = 500f; yield return Picture("behaviour-hunter-more"); e.TestOpen("every"); e.scroll.y = 1100f; yield return Picture("behaviour-every");
			e.Go(4); e.TestOpen("limits"); e.scroll.y = 330f; yield return Picture("home-limits"); e.scroll.y = 900f; yield return Picture("home-worlds");
			// a grassland animal put into the water: before, "nothing is missing"
			ConfigNode home = e.node.GetNode("HABITAT"); e.node.SetValue("medium", "water", true); home.SetValue("tags", "grassland", true); e.Rebuild();
			Check("a swimmer at home in grassland: still missing " + e.Missing(), e.Missing().Contains("home in the sea"));
			e.Go(3); yield return Picture("missing-home"); e.Go(4); yield return Picture("missing-home-page");
			// sounds: chosen, heard, saved beside the animal, in its pack, gone with it (run with -With ../fauna-example/SoundTest)
			string tone = Path.Combine(KSPUtil.ApplicationRootPath, "GameData/SoundTest/"), kept = Path.Combine(KSPUtil.ApplicationRootPath, "GameData/KFTour/Tourist/"); bool tones = File.Exists(tone + "call.wav");
			if (tones) { e.TakeSound("call", tone + "call.wav"); e.TakeSound("footstep", tone + "step.wav"); e.Rebuild(); e.Go(7); yield return Picture("sounds-chosen"); Check("heard, and nothing wrong: " + e.TestHeard + " \"" + e.status + "\"", e.TestHeard && e.status == ""); }
			e.folder = "KFTour"; e.node.SetValue("title", "Tourist", true); e.Rebuild(); e.Go(5); yield return Picture("save-missing");
			e.Save("KFTour/Tourist/Tourist.glb"); e.Rebuild(); Check("saved without a home, it says so: " + e.status, e.status.Contains("isn't finished") && !e.SaidGood);
			e.node.SetValue("medium", "land", true); e.Rebuild(); e.TestLives("water"); Check("switched to water, its home moves to the " + e.node.GetNode("HABITAT").GetValue("tags"), e.node.GetNode("HABITAT").GetValue("tags") == "ocean" && !e.Missing().Contains("home"));
			e.TestLives("land"); Check("and back to " + e.node.GetNode("HABITAT").GetValue("tags"), e.node.GetNode("HABITAT").GetValue("tags") == "grassland" && e.Missing() == "");
			e.node.SetValue("seaFloor", "true", true); e.Rebuild(); Check("a sea-floor walker in grassland: still missing " + e.Missing(), e.Missing().Contains("home in the sea")); e.node.RemoveValue("seaFloor");
			e.node.SetValue("unique", "true", true); e.Rebuild(); e.Go(4); Check("one of a kind without a spot: still missing " + e.Missing(), e.Missing().Contains("spot")); yield return Picture("one-of-a-kind"); e.node.RemoveValue("unique"); e.Rebuild();
			e.Leave(e.Close); Check("asks before unsaved work goes", e.leaving != null); yield return Picture("leaving"); e.leaving = null;
			e.Go(5); yield return Picture("save-changes"); e.Save("KFTour/Tourist/Tourist.glb"); e.Rebuild(); yield return Picture("saved"); Check("saved: " + e.status, e.SaidGood);
			if (tones)
			{
				ConfigNode q = e.node.GetNode("SOUND"); Check("the sounds beside it: " + q.GetValue("call"), q.GetValue("call").StartsWith("KFTour/Tourist/call,", StringComparison.Ordinal) && File.Exists(kept + "call.wav") && File.Exists(kept + "step.wav"));
				string was = e.packName; e.packName = "KFTourPack"; string zip = e.Pack(e.Made().Where(x => x.GetValue("name") == "Tourist").ToList()); e.packName = was;
				using (var z = Ionic.Zip.ZipFile.Read(zip)) { var s = new MemoryStream(); z["GameData/KFTourPack/Tourist/Tourist.cfg"].Extract(s); Check("and in the pack, by its own path", z.ContainsEntry("GameData/KFTourPack/Tourist/call.wav") && System.Text.Encoding.UTF8.GetString(s.ToArray()).Contains("KFTourPack/Tourist/call,")); }
				File.Delete(zip); File.Delete(Path.ChangeExtension(zip, ".netkan"));
			}
			e.node.SetValue("title", "Second", true); e.Rebuild(); e.Go(5); yield return Picture("save-second"); e.node.SetValue("title", "Tourist", true); e.Rebuild();
			e.choosing = true; yield return Picture("my-animals"); e.choosing = false; e.List(Path.Combine(KSPUtil.ApplicationRootPath, "GameData/KerbinFauna/Sample")); e.browsing = true; yield return Picture("model-files"); e.soundFor = "call"; e.List(Path.Combine(KSPUtil.ApplicationRootPath, "GameData/KerbinFauna/Sounds/PluginData/Birds")); yield return Picture("sound-files"); e.browsing = false; e.soundFor = null;
			e.Delete(e.Made().Find(x => x.GetValue("name") == "Tourist")); yield return Picture("deleted"); Check("deleted: " + e.status, e.node == null && !File.Exists(kept + "call.wav"));
			e.TrySample(1); if (e.node == null) throw new Exception("no bird: " + e.status); yield return new WaitForSecondsRealtime(1f);
			e.Go(3); e.TestOpen("more"); yield return Picture("bird-behaviour"); e.Go(4); e.looking = "Kerbin"; yield return null; yield return null; yield return WaitFor(() => !e.mapping, 120f, "the map"); yield return Picture("bird-home");
			e.TrySample(2); if (e.node == null) throw new Exception("no fish: " + e.status); yield return new WaitForSecondsRealtime(1f); e.Go(1); yield return Picture("fish-animations"); Check("nothing missing for the fish: \"" + e.Missing() + "\"", e.Missing() == "");
			// a plant from a model without animations; a grazer that eats plants; one that lives at a plant; a variant of our plant
			string models = Path.Combine(KSPUtil.ApplicationRootPath, "GameData/KerbinFauna/Models/");
			e.Import(models + "foldcap.glb"); if (e.node == null) throw new Exception("no plant: " + e.status); yield return new WaitForSecondsRealtime(1f);
			Check("without animations it is a plant, nothing missing: \"" + e.Missing() + "\"", e.node.GetValue("diet") == "plant" && e.Missing() == ""); yield return Picture("plant-model"); e.Go(1); yield return Picture("plant-animations");
			e.Go(3); e.node.SetValue("eatenBy", "strider", true); e.Rebuild(); e.TestOpen("eaters"); e.Gather(); yield return Picture("plant-behaviour"); e.Go(5); yield return Picture("plant-save");
			e.TrySample(); e.Go(3); e.node.SetValue("herdMax", "40", true); e.node.SetValue("eats", "foldcap", true); e.node.SetValue("gathering", "1000, 1600, 40", true); e.Rebuild(); e.TestOpen("food", "more"); yield return Picture("eater-behaviour"); e.scroll.y = 700f; yield return Picture("eater-special");
			e.node.RemoveValue("gathering"); e.node.SetValue("waterDepth", "4", true); e.node.SetValue("swimSpeed", "0.8", true); e.Rebuild(); e.scroll.y = 700f; yield return Picture("shore-special"); Check("land and water reads: " + e.Missing(), e.Missing() == "");
			e.Import(models + "hornling.glb"); if (e.node == null) throw new Exception("no ant: " + e.status); e.node.SetValue("eats", "", true); e.node.RemoveValue("eats"); e.node.SetValue("livesAt", "hollowhorn", true); e.node.SetValue("trails", "3", true); e.node.SetValue("range", "14", true); e.node.SetValue("herdMax", "60", true); e.Rebuild(); e.Go(3); e.TestOpen("nest"); e.Gather(); yield return new WaitForSecondsRealtime(3f); yield return Picture("ants-behaviour"); e.Go(4); yield return Picture("ants-home");
			Check("it lives where the plant does: \"" + e.Missing() + "\"", e.Missing() == "");
			ConfigNode cap = GameDatabase.Instance.GetConfigNodes("FAUNA_SPECIES").First(x => x.GetValue("name") == "foldcap"); Check("our plants aren't among your animals", !e.Made().Any(x => x.GetValue("name") == "foldcap" || x.GetValue("name") == "hornling"));
			e.MakeVariant(cap); yield return Picture("plant-variant"); Check("a variant of our plant: \"" + e.status + "\"", e.node?.GetValue("title") == "Foldcap variant");
			e.TestStart(); e.Close();
		}

		// the editor's "Config text" page: a typed change kept; broken braces, a value the game refuses and another model file refused, nothing changed
		IEnumerator TextEditor()
		{
			Note("== text: editor"); FaunaWorld.CreatureEditor e = FaunaWorld.CreatureEditor.Instance; int n = 0;
			void Check(string what, bool ok) => Note((ok ? "  ok: " : "  WRONG: ") + what);
			IEnumerator Picture(string what) { yield return new WaitForSecondsRealtime(1.2f); ScreenCapture.CaptureScreenshot(Path.Combine(outDir, "text-" + n++.ToString("00") + "-" + what + ".png")); yield return new WaitForSecondsRealtime(0.4f); }
			e.Open(); e.TrySample(); if (e.node == null) throw new Exception("no sample: " + e.status);
			e.tab = 6; yield return Picture("shown");
			Check("it shows the creature's file", e.text != null && e.text.StartsWith("FAUNA_SPECIES", StringComparison.Ordinal));
			ConfigNode c = e.node.CreateCopy(); c.SetValue("herdMax", "7", true); c.SetValue("seaFloor", "true", true);
			e.text = c.ToString(); string said = e.KeepText(e.text);
			Check("a typed change kept: herdMax " + e.node.GetValue("herdMax") + ", seaFloor " + e.node.GetValue("seaFloor") + (said != null ? " (" + said + ")" : ""), said == null && e.node.GetValue("herdMax") == "7" && e.node.GetValue("seaFloor") == "true");
			string before = e.node.ToString();
			said = e.KeepText("FAUNA_SPECIES\n{\n\tname = broken\n"); Note("  broken braces: " + said);
			Check("broken braces refused, nothing changed", said != null && said.Contains("braces") && e.node.ToString() == before);
			c = e.node.CreateCopy(); c.SetValue("medium", "lava", true); e.text = c.ToString(); said = e.KeepText(e.text); e.textSaid = said; Note("  medium = lava: " + said);
			yield return Picture("refused");
			Check("a value the game refuses: refused, nothing changed", said != null && said.Contains("lava") && e.node.ToString() == before);
			c = e.node.CreateCopy(); c.GetNode("MODEL").SetValue("glb", "Somewhere/else.glb", true); said = e.KeepText(c.ToString()); Note("  another model: " + said);
			Check("another model file refused", said != null && said.Contains("MODEL") && e.node.ToString() == before);
			e.text = null; e.textSaid = null; e.node.RemoveValue("seaFloor"); e.Rebuild(); e.Close();
		}

		// placement for creators (test pack Placement): near the coast, a walker on the sea bed, one of a kind at its spot
		IEnumerator PlacementScene()
		{
			FaunaWorld w = FaunaWorld.Instance; CelestialBody b = FlightGlobals.GetHomeBody();
			void Check(string what, bool ok) => Note((ok ? "  ok: " : "  WRONG: ") + what);
			Vector3d Pod() => FlightGlobals.ActiveVessel.GetWorldPos3D();
			Vector3d Up(Vector3d p) => (p - b.position).normalized;
			Vector3d East(Vector3d p) => Vector3d.Exclude(Up(p), b.GetWorldSurfacePosition(b.GetLatitude(p), b.GetLongitude(p) + 0.01, 0) - b.GetWorldSurfacePosition(b.GetLatitude(p), b.GetLongitude(p), 0)).normalized;
			Vector3d Off(Vector3d p, double e, double nth, double h) => East(p) * e + Vector3d.Cross(Up(p), East(p)) * nth + Up(p) * h;
			double noon = b.GetLongitude(Planetarium.fetch.Sun.position);
			Note("== placement: near the coast");
			SpeciesDef cc = w.TestSpecies("coastcrawler"), bed = w.TestSpecies("bedcrawler"), el = w.TestSpecies("elder");
			if (cc == null || bed == null || el == null) { Note("  WRONG: the test pack is not installed"); yield break; }
			bool near = Find(w, b, cc, noon, out double la, out double lo);
			Check("a coast crawler's place " + la.ToString("F2", ci) + ", " + lo.ToString("F2", ci) + ": sea within 600 m", near && FaunaWorld.SeaWithin(b, la, lo, 600));
			bool inland = Find(w, b, w.TestSpecies("strider"), noon, out double ila, out double ilo, 0, (x, y) => !FaunaWorld.SeaWithin(b, x, y, 3000));
			Check("grassland 3 km and more from the sea (" + ila.ToString("F2", ci) + ", " + ilo.ToString("F2", ci) + "): no coast crawlers", inland && w.TestDensity(cc, b, ila, ilo) == 0);
			Note("== placement: the sea bed");
			IEnumerator Bed(string name, double lowFrom, double lowTo)
			{
				if (!Find(w, b, bed, noon, out la, out lo, 0, (x, y) => b.TerrainAltitude(x, y, true) is double t && t > lowTo && t < lowFrom)) { Note("  WRONG: no sea bed"); yield break; }
				Note("  held at sea over " + (-b.TerrainAltitude(la, lo, true)).ToString("F0", ci) + " m of water at " + la.ToString("F2", ci) + ", " + lo.ToString("F2", ci));
				Hold(b, la, lo, true); FaunaWorld.TestCraftVelocity = Vector3d.zero;
				yield return Settle(w, 8f);
				foreach (string l in w.TestHerds(Pod()).Where(l => l.Contains("bedcrawler")).Take(3)) Note("  " + l);
				Vector3d crab = w.TestNearestAnimal("bedcrawler", Pod());
				double depth = b.GetAltitude(crab), ground = b.TerrainAltitude(b.GetLatitude(crab), b.GetLongitude(crab), true);
				Check("a sea-bed crawler " + (crab - Pod()).magnitude.ToString("F0", ci) + " m off, " + (-depth).ToString("F1", ci) + " m down on a sea floor at " + (-ground).ToString("F1", ci) + " m", crab != Pod() && depth < -2 && Math.Abs(depth - ground) < 1.5);
				if (crab == Pod()) yield break;
				// what is drawn, with the camera near it (another path sets a near animal's height: it stood on the water there, owner 2026-12-22)
				Func<Vector3d> crabAt = Smooth(() => w.TestNearestAnimal("bedcrawler", Pod()));
				double worst = 0, eye = -1e9; int seen = 0;
				IEnumerator Watch() { for (int k = 0; k < 90; k++) { yield return new WaitForSeconds(0.1f); if (w.TestDrawn("bedcrawler", crabAt(), out Vector3d m)) { seen++; worst = Math.Max(worst, Math.Abs(b.GetAltitude(m) - b.TerrainAltitude(b.GetLatitude(m), b.GetLongitude(m), true))); eye = Math.Max(eye, b.GetAltitude(FlightCamera.fetch.transform.position)); } } }
				StartCoroutine(Watch());
				yield return Film("seafloor-" + name, crabAt, t => Off(crabAt(), 9 - 0.3 * t, -9, 3), 10f);
				Check("its drawn model, camera near: at most " + worst.ToString("F1", ci) + " m off the sea floor in " + seen + " looks; the camera at most at " + eye.ToString("F1", ci) + " m", seen > 20 && worst < 2 && eye < -5);
			}
			yield return Bed("shallow", -20, -60);
			yield return Bed("deep", -300, -390);
			Note("== placement: one of a kind");
			Hold(b, -0.1, -76.0 + 90 / b.Radius * (180 / Math.PI), false); holdUpright = true;
			yield return WaitFor(() => FlightGlobals.ActiveVessel.Landed, 60f, "landed at the spot");
			yield return Settle(w, 8f);
			Vector3d spot = b.GetWorldSurfacePosition(-0.1, -76.0, b.TerrainAltitude(-0.1, -76.0, true));
			double mean = w.TestMeanDistance("elder", spot, out int count);
			Check("the Elder: " + count + " animal, " + mean.ToString("F0", ci) + " m from its spot", count == 1 && mean < 250);
			var subs = new List<FaunaWorld.Subject>(); w.Subjects(Pod(), 600, subs);
			Check("a photo of it is the moment \"the only one\"", subs.Any(s => s.sp == el && s.moment == Moment.OnlyOne));
			if (count == 1) { Func<Vector3d> at = Smooth(() => w.TestNearestAnimal("elder", Pod())); yield return Film("unique", at, t => Off(at(), 10, -12 + 0.4 * t, 4), 10f); }
			// KerbNet from 20 km over it, every anomaly shown
			PQSSurfaceObject mark = b.pqsSurfaceObjects.FirstOrDefault(o => o.name == "KerbinFauna elder");
			double off = mark == null ? -1 : (mark.transform.position - (Vector3)spotNow()).magnitude;
			Vector3d spotNow() => b.GetWorldSurfacePosition(-0.1, -76.0, b.TerrainAltitude(-0.1, -76.0, true));
			Check("one KerbNet marker, " + off.ToString("F1", ci) + " m from its spot", mark != null && off < 5 && b.pqsSurfaceObjects.Count(o => o.name.StartsWith("KerbinFauna ", StringComparison.Ordinal)) == 1);
			holdUpright = false; Hold(b, 0.1, -75.8, false, 20000); HighLogic.CurrentGame.Parameters.Difficulty.EnableCommNet = false;   // 3 km to the side; KerbNet needs a signal otherwise
			yield return new WaitForSecondsRealtime(5f);
			KSP.UI.Dialogs.KerbNetDialog.Display(new Net());
			yield return new WaitForSecondsRealtime(3f);
			ScreenCapture.CaptureScreenshot(Path.Combine(outDir, "kerbnet.png")); yield return new WaitForSecondsRealtime(1f);
			KSP.UI.Dialogs.KerbNetDialog.Close();
			holding = false;
		}

		sealed class Net : KSP.UI.Dialogs.IAccessKerbNet
		{
			public Vessel GetKerbNetVessel() => FlightGlobals.ActiveVessel;
			public Part GetKerbNetPart() => FlightGlobals.ActiveVessel.rootPart;
			public List<string> GetKerbNetDisplayModes() => new List<string> { "Terrain", "Biome" };
			public float GetKerbNetMinimumFoV() => 5; public float GetKerbNetMaximumFoV() => 60;
			public float GetKerbNetAnomalyChance() => 1; public string GetKerbNetErrorState() => null;
		}

		// habituation with KSP's own readings (no TestCraftVelocity): the pod as launched, 10 days of warp, saved, to the space centre and back
		IEnumerator HabitSaveScene()
		{
			void Check(string what, bool ok) => Note((ok ? "  ok: " : "  WRONG: ") + what);
			Note("== habitsave: on the pad, " + FlightGlobals.ActiveVessel.situation);
			FaunaWorld.TestCraftVelocity = null; holding = false;
			Guid id = FlightGlobals.ActiveVessel.id; double packed = 0, loose = 0; bool watch = true;
			IEnumerator Watch() { while (watch) { Vessel v = FlightGlobals.fetch != null ? FlightGlobals.ActiveVessel : null; if (HighLogic.LoadedSceneIsFlight && v != null && v.id == id) { if (v.packed) packed = Math.Max(packed, v.srf_velocity.magnitude); else loose = Math.Max(loose, v.srf_velocity.magnitude); } yield return null; } }
			string Speeds() { string r = "KSP's speed reading at most " + packed.ToString("F1", ci) + " m/s on rails, " + loose.ToString("F1", ci) + " m/s off them"; packed = loose = 0; return r; }
			StartCoroutine(Watch());
			yield return new WaitForSecondsRealtime(5f);
			double ut = Planetarium.GetUniversalTime(), days = Habituation.Days * Habituation.Day;
			TimeWarp.SetRate(TimeWarp.fetch.warpRates.Length - 1, true);
			yield return WaitFor(() => Planetarium.GetUniversalTime() > ut + days + 600 || TimeWarp.CurrentRateIndex == 0, 300f, "10 days of warp");
			TimeWarp.SetRate(0, true);
			yield return new WaitForSecondsRealtime(8f);
			Note("  warped " + ((Planetarium.GetUniversalTime() - ut) / Habituation.Day).ToString("F1", ci) + " days; " + Speeds());
			Check("used to it after the warp: scale " + FaunaScenario.Tame.Scale(id).ToString("F3", ci), FaunaScenario.Tame.Scale(id) < 0.26);
			HighLogic.CurrentGame.Updated();
			GamePersistence.SaveGame(HighLogic.CurrentGame, "persistent", HighLogic.SaveFolder, SaveMode.OVERWRITE);
			FaunaScenario.Tame.Clear();   // what comes back comes from the save
			HighLogic.LoadScene(GameScenes.SPACECENTER);
			yield return WaitFor(() => HighLogic.LoadedScene == GameScenes.SPACECENTER, 300f, "space center");
			yield return new WaitForSecondsRealtime(5f);
			Check("at the space centre, from the save: scale " + FaunaScenario.Tame.Scale(id).ToString("F3", ci), FaunaScenario.Tame.Scale(id) < 0.26);
			GamePersistence.SaveGame("persistent", HighLogic.SaveFolder, SaveMode.OVERWRITE);
			FlightDriver.StartAndFocusVessel("persistent", HighLogic.CurrentGame.flightState.protoVessels.FindIndex(p => p.vesselID == id));
			yield return WaitFor(() => HighLogic.LoadedSceneIsFlight && FlightGlobals.ready && FlightGlobals.ActiveVessel != null && FaunaWorld.Instance != null, 600f, "flight");
			yield return new WaitForSecondsRealtime(15f);
			Note("  back in flight: " + Speeds());
			Check("back at the craft, still used to it: scale " + FaunaScenario.Tame.Scale(id).ToString("F3", ci), FaunaScenario.Tame.Scale(id) < 0.26);
			watch = false;
		}

		// the planet maker's kit, a variant of ours, an animal pack built, installed (and one with code, and a bad one), at the main menu
		IEnumerator KitEditor()
		{
			Note("== kit: editor"); FaunaWorld.CreatureEditor e = FaunaWorld.CreatureEditor.Instance; int n = 0;
			IEnumerator Picture(string what) { yield return new WaitForSecondsRealtime(1.5f); ScreenCapture.CaptureScreenshot(Path.Combine(outDir, "kit-" + n++.ToString("00") + "-" + what + ".png")); yield return new WaitForSecondsRealtime(0.5f); }
			void Check(string what, bool ok) => Note((ok ? "  ok: " : "  WRONG: ") + what);
			string gd = Path.Combine(KSPUtil.ApplicationRootPath, "GameData");
			e.Open();
			// suggestions for a world's biomes (Kerbin's names say it all; Duna's by its land)
			CelestialBody kerbin = PSystemManager.Instance.localBodies.Find(x => x.isHomeWorld), duna = PSystemManager.Instance.localBodies.Find(x => x.bodyName == "Duna");
			e.placing = true; e.Table(kerbin);
			foreach (string x in e.TestTable().values.Cast<ConfigNode.Value>().Select(x => x.name).Where(x => x != "body").ToList()) e.TestTable().RemoveValue(x);   // as a world nobody noted yet
			e.SuggestAll(kerbin);
			ConfigNode tk = e.TestTable();
			Note("  Kerbin suggested: " + string.Join("; ", tk.values.Cast<ConfigNode.Value>().Where(x => x.name != "body").Select(x => x.name + " = " + x.value).ToArray()));
			Check("Kerbin's biomes by their names", tk.GetValue("Grasslands") == "grassland" && tk.GetValue("Highlands") == "upland" && tk.GetValue("Mountains") == "mountain" && tk.GetValue("Water") == "ocean" && tk.GetValue("Shores") == "shore" && tk.GetValue("Ice Caps") == "ice");
			e.Table(duna); e.SuggestAll(duna); ConfigNode td = e.TestTable();
			Note("  Duna suggested: " + string.Join("; ", td.values.Cast<ConfigNode.Value>().Where(x => x.name != "body").Select(x => x.name + " = " + x.value).ToArray()));
			Check("every Duna biome got a kind of place", duna.BiomeMap.Attributes.Select(a => a.name).Distinct().All(x => td.GetValue(x) != null));
			yield return Picture("places-duna"); e.placing = false;
			// a variant of our strider: redder, a third bigger, saved as a .cfg only
			ConfigNode stock = GameDatabase.Instance.GetConfigNodes("FAUNA_SPECIES").First(x => x.GetValue("name") == "strider");
			e.MakeVariant(stock); Check("a variant of the strider: " + e.status, e.Variant && e.node.GetNode("MODEL").GetValue("asset") == "strider");
			yield return Picture("variant");
			e.node.SetValue("title", "Red strider", true); e.node.GetNode("MODEL").SetValue("tint", "1.4, 0.55, 0.5", true);
			double[] size = Catalogue.Vec(e.node.GetValue("size")); e.Size((float)size[2] * 1.3f);
			foreach (ConfigNode h in e.node.GetNodes("HABITAT")) h.SetValue("density", "2", true);   // seen at once
			e.Rebuild(); e.Show("walk"); yield return Picture("variant-red");
			e.folder = "KFEditorTest"; Check("saved: " + e.status, e.Save("KFEditorTest/RedStrider/RedStrider.cfg"));
			Check("its folder holds its .cfg and no model", File.Exists(Path.Combine(gd, "KFEditorTest/RedStrider/RedStrider.cfg")) && !Directory.GetFiles(Path.Combine(gd, "KFEditorTest/RedStrider")).Any(f => !f.EndsWith(".cfg", StringComparison.Ordinal)));
			ConfigNode red = e.Made().FirstOrDefault(x => x.GetValue("name") == "RedStrider");
			Check("in My creatures", red != null);
			// packed, deleted, and installed again from the zip
			e.packName = "KF Test Pack"; e.packAuthor = "Tester"; e.packVersion = "1.0.0";
			string zip = e.Pack(new List<ConfigNode> { red });
			using (Ionic.Zip.ZipFile z = Ionic.Zip.ZipFile.Read(zip)) Check("the pack: " + string.Join(", ", z.EntryFileNames.ToArray()), z.EntryFileNames.Any(x => x.EndsWith("RedStrider.cfg", StringComparison.Ordinal)) && !z.EntryFileNames.Any(x => x.EndsWith(".glb", StringComparison.Ordinal)));
			e.Delete(red); Check("deleted from KFEditorTest", !File.Exists(Path.Combine(gd, "KFEditorTest/RedStrider/RedStrider.cfg")));
			FaunaWorld.CreatureEditor.Offer o = e.Look(zip);
			Check("looked at: " + (o.refused ?? o.animals.Count + " animal(s) into " + string.Join(", ", o.folders.ToArray()) + ", code " + o.code), o.refused == null && o.animals.Count == 1 && !o.code);
			e.offer = o; e.TestOpen("install"); yield return new WaitForSecondsRealtime(1f); yield return Picture("install-offer");
			Check("installed: " + e.Install(o), File.Exists(Path.Combine(gd, "KFTestPack/RedStrider/RedStrider.cfg")) && FaunaWorld.edited.ContainsKey("RedStrider"));
			// a pack with code asks first; a zip reaching out of GameData is refused
			string codeZip = Path.Combine(outDir, "KFCodePack.zip"), badZip = Path.Combine(outDir, "KFBadPack.zip");
			using (var z = new Ionic.Zip.ZipFile()) { z.AddEntry("GameData/KFCodePack/Plugins/KFCodePack.dll", new byte[] { 77, 90 }); z.AddEntry("GameData/KFCodePack/CodeBeast.cfg", "FAUNA_SPECIES\n{\n\tname = CodeBeast\n\tMODEL\n\t{\n\t\tbundle = KerbinFauna/fauna.bundle\n\t\tasset = strider\n\t}\n\tHABITAT\n\t{\n\t\ttags = grassland\n\t}\n}\n"); z.Save(codeZip); }
			using (var z = new Ionic.Zip.ZipFile()) { z.AddEntry("GameData/KFBadPack/Bad.cfg", "FAUNA_SPECIES\n{\n\tname = Bad\n}\n"); z.AddEntry("GameData/KFBadPack/../../kf-evil.txt", "x"); z.Save(badZip); }
			FaunaWorld.CreatureEditor.Offer oc = e.Look(codeZip); e.trusted = false;
			Check("with code: asks first (" + e.Install(oc) + ")", oc.code && !Directory.Exists(Path.Combine(gd, "KFCodePack")));
			e.offer = oc; yield return Picture("install-code");
			e.trusted = true; Check("with code, trusted: " + e.Install(oc), Directory.Exists(Path.Combine(gd, "KFCodePack")));
			e.Uninstall("KFCodePack"); Check("removed again: " + e.status, !Directory.Exists(Path.Combine(gd, "KFCodePack")) && !FaunaWorld.edited.ContainsKey("CodeBeast"));
			FaunaWorld.CreatureEditor.Offer ob = e.Look(badZip);
			Check("a zip reaching out of GameData is refused: " + ob.refused, ob.refused != null && !File.Exists(Path.Combine(KSPUtil.ApplicationRootPath, "kf-evil.txt")));
			e.Close();
		}

		// the installed variant in flight: its herd near the pod, red and a third bigger
		IEnumerator KitFlight()
		{
			FaunaWorld w = FaunaWorld.Instance; CelestialBody b = FlightGlobals.GetHomeBody();
			void Check(string what, bool ok) => Note((ok ? "  ok: " : "  WRONG: ") + what);
			Note("== kit: flight");
			SpeciesDef red = w.TestSpecies("RedStrider");
			Check("the installed variant is in the game: " + (red == null ? "no" : red.Title + ", model " + red.Model?.Get("asset")), red != null && w.TestHasModel("RedStrider"));
			if (red == null) yield break;
			double sunLon = b.GetLongitude(Planetarium.fetch.Sun.position);
			if (!Find(w, b, w.TestSpecies("strider"), sunLon - 40, out double lat, out double lon)) yield break;
			Hold(b, lat, lon, false); yield return Settle(w, 6f);
			Vector3d here = FlightGlobals.ActiveVessel.GetWorldPos3D(), up = (here - b.position).normalized, east = (b.GetWorldSurfacePosition(lat, lon + 0.001, 0) - b.GetWorldSurfacePosition(lat, lon, 0)).normalized;
			w.TestSpawn("RedStrider", here + east * 25, 8); w.TestSpawn("strider", here + east * 25 + Vector3d.Cross(up, east) * 18, 8);
			yield return new WaitForSeconds(3f);
			string looks = w.TestLooks("RedStrider"); Note("  red: " + looks + "; ours: " + w.TestLooks("strider"));
			Check("red, the strider's own colour beside it", looks.Contains("mean tint") && w.TestLooksRedder("RedStrider", "strider"));
			yield return Film("kit-variant", () => here + east * 25, t => up * 5 - east * 4 + Vector3d.Cross(up, east) * 24, 8f);
		}

		IEnumerator Scene(string id)
		{
			if (id == "parts") { Note("== parts"); yield return PartsShow(); yield break; }
			if (id == "bestiary") { Note("== bestiary"); yield return BestiaryScene(); yield break; }   // last: it leaves flight
			FaunaWorld w = FaunaWorld.Instance;
			CelestialBody kerbin = FlightGlobals.GetHomeBody();
			int elsewhere = id.IndexOf('@');   // <scene>:<species>@<body>: there instead
			if (elsewhere > 0) { kerbin = FlightGlobals.GetBodyByName(id.Substring(elsewhere + 1)); id = id.Substring(0, elsewhere); }
			double sunLon = kerbin.GetLongitude(Planetarium.fetch.Sun.position);
			string target; double lonCentre = sunLon - 35, minLat = 0;   // mid-morning or afternoon: the sun well up, shadows readable
			switch (id)
			{
				case "grass_day": target = "strider"; break;
				case "mountain_day": target = "bul"; break;
				case "grass_night": target = "gloamer"; lonCentre = sunLon + 180; break;
				case "ocean": target = "lumenfin"; break;
				case "school": target = "lumenfin"; lonCentre = sunLon - 40; break;
				case "desert_day": target = "dunewing"; break;
				// behaviour in game: a herd scared by noise and by sight; a hungry predator's hunt at night
				case "scare": target = "strider"; lonCentre = sunLon - 45; break;
				// film_*: video shots for showing the mod (frames at a fixed 30 fps game step, encoded by work/kk/fauna-ksptest/encode.ps1)
				case "film_strider": case "film_scare": target = "strider"; lonCentre = sunLon - 50; break;
				case "film_filin": target = "filin"; lonCentre = sunLon - 50; break;
				case "film_fish": target = "lumenfin"; lonCentre = sunLon - 40; break;
				case "film_school": target = "lumenfin"; lonCentre = sunLon - 40; break;
				case "film_gloamer": target = "gloamer"; lonCentre = sunLon - 50; break;
				case "film_flock": target = "flitter"; lonCentre = sunLon - 50; break;
				case "film_perch": case "film_roost": case "diag_stray": target = "flitter"; break;   // the oak wood by KSC (the trees probe found it), whatever the hour there
				case string migrant when migrant.StartsWith("film_migration"): target = id.Contains(":") ? id.Substring(15) : "flitter"; lonCentre = sunLon - 50; minLat = 10; break;   // off the equator: there they have arrived
				case "film_dunewing": target = "dunewing"; lonCentre = sunLon - 50; break;
				case "film_plumebeak": target = "plumebeak"; lonCentre = sunLon - 50; break;
				case "film_gyrewing": target = "gyrewing"; lonCentre = sunLon - 50; break;
				case "film_sailcrest": target = "sailcrest"; lonCentre = sunLon - 50; break;
				case "film_emberkite": target = "emberkite"; lonCentre = sunLon - 50; break;
				case "film_duskvane": target = "duskvane"; lonCentre = sunLon + 86; break;   // dusk: awake, still light
				case "film_hunt": target = "gloamer"; lonCentre = sunLon + 70; break;   // before dusk, the sun 20 degrees up: night hunters awake, still light
				case "hunt": target = "gloamer"; lonCentre = sunLon + 180; break;
				// showcase scenes: sun about 35 degrees up, eye-level camera with the sun behind it, more herds, no timing
				case "show_grass": target = "strider"; lonCentre = sunLon - 55; break;
				case "show_mountain": target = "bul"; lonCentre = sunLon - 55; break;
				case "show_shore": target = "cococlaw"; lonCentre = sunLon - 55; break;
				// trees: what tree colliders the terrain mods give (Parallax), how far out, and where on a tree a bird can sit
				case "trees": target = "strider"; lonCentre = sunLon - 50; break;
				// the space centre is kept clear (FaunaWorld.InClearing): the craft there, the nearest land animal reported
				case "ksc": target = "strider"; break;
				// the wildlife cameras: looking through each lens, aim, zoom, shoot (craft from PhotoCraft)
				case "photo": target = "strider"; lonCentre = sunLon - 45; break;
				// special moments through the HD camera: a hunt, a kill, a stampede (dusk: the night hunters awake, still light)
				case "moments": target = "gloamer"; lonCentre = sunLon + 70; break;
				// colour variety: a strider herd with a rare one, its shades close up, the rare one photographed
				case "night": target = "gloamer"; lonCentre = sunLon + 180; break;
				case "variety": target = "strider"; lonCentre = sunLon - 45; break;
				default:
					// film_hunt:<predator>: that predator made hungry in its own hours (night hunters at dusk, still light), its chase filmed
					if (id.StartsWith("film_hunt:", StringComparison.Ordinal))
					{
						target = id.Substring(10);
						lonCentre = w.TestSpecies(target)?.Stats.Activity == Activity.Night ? sunLon + 95 : sunLon - 10;   // day: near noon (the pincerling's prey lives only in the polar tundra, where the sun stays low)
						break;
					}
					// film_walk:<species>: one walking animal close up in its own hours, its body's shake measured (Parallax bumps)
					if (id.StartsWith("film_walk:", StringComparison.Ordinal))
					{
						target = id.Substring(10);
						lonCentre = w.TestSpecies(target)?.Stats.Activity == Activity.Night ? sunLon + 95 : sunLon - 50;
						break;
					}
					// film_swarm:<species>: a GPU flock or school
					if (id.StartsWith("film_swarm:", StringComparison.Ordinal)) { target = id.Substring(11); lonCentre = sunLon - 40; break; }
					// film_night:<species>: a herd asleep at midnight, wide and close, its states logged
					if (id.StartsWith("film_night:", StringComparison.Ordinal)) { target = id.Substring(11); lonCentre = sunLon + 180; break; }
					// inspect:<species> for creators: one species, framed close from several sides, with its gap and foot numbers
					if (!id.StartsWith("inspect:", StringComparison.Ordinal)) throw new ArgumentException("unknown scene " + id);
					target = id.Substring(8); lonCentre = sunLon - 55; break;
			}
			SpeciesDef sp = w.TestSpecies(target) ?? throw new InvalidOperationException(target + " is not loaded");
			// a hunt needs its prey there too; a night hunter the sun 20 degrees up at that latitude (Kerbin has no tilt: far from
			// the equator dusk lies further round, at 70 degrees from the sun it is higher there)
			Func<double, double, bool> preyToo = id.StartsWith("film_hunt:", StringComparison.Ordinal) ? (la, lo) => sp.Prey.Any(p => w.TestSpecies(p) is SpeciesDef ps && Ecosystem.Hunts(sp, ps) && w.TestDensity(ps, kerbin, la, lo) > 0) : (Func<double, double, bool>)null;
			if (!Find(w, kerbin, sp, lonCentre, out double lat, out double lon, minLat, preyToo)) { Note(id + ": no spot for " + target + " found"); yield break; }
			if ((preyToo != null || id.StartsWith("film_walk:", StringComparison.Ordinal)) && sp.Stats.Activity == Activity.Night)   // dusk: awake, still light
				for (int k = 0; k < 2; k++)
				{
					double c = Math.Sin(20 * Math.PI / 180) / Math.Cos(lat * Math.PI / 180);
					if (Math.Abs(c) > 1 || !Find(w, kerbin, sp, sunLon + Math.Acos(c) * 180 / Math.PI, out lat, out lon, Math.Abs(lat), preyToo)) break;
				}
			if (id == "film_perch" || id == "film_roost" || id == "diag_stray") { lat = -0.220; lon = -74.808; }
			if (id == "ksc") { lat = SpaceCenter.Instance.Latitude; lon = SpaceCenter.Instance.Longitude; }
			bool water = sp.Stats.Medium == Medium.Water;
			Note("== " + id + ": " + target + " habitat at " + lat.ToString("F2", ci) + ", " + lon.ToString("F2", ci) + " (" + ScienceUtil.GetExperimentBiome(kerbin, lat, lon) + ", ground " + kerbin.TerrainAltitude(lat, lon, true).ToString("F0", ci) + " m)");
			// inspections need the species close by: thirty times the density (restored after the scene)
			FaunaWorld.TestDensityScale = id.StartsWith("inspect:", StringComparison.Ordinal) || id.StartsWith("film_hunt:", StringComparison.Ordinal) || id.StartsWith("film_walk:", StringComparison.Ordinal) || id.StartsWith("film_night:", StringComparison.Ordinal) || id == "ksc" || id == "scare" || id == "photo" || id == "moments" || id == "hunt" || id == "film_gyrewing" || id == "film_plumebeak" || id == "film_sailcrest" || id == "film_emberkite" || id == "film_duskvane" ? 30 : id.StartsWith("film_", StringComparison.Ordinal) ? 6 : 1;
			if (FlightGlobals.ActiveVessel.mainBody != kerbin)   // to another world first: its ground has to load
			{
				Hold(kerbin, lat, lon, water); FlightGlobals.fetch.SetVesselPosition(FlightGlobals.Bodies.IndexOf(kerbin), lat, lon, 5.0, Vector3.zero, false, true); KeepHold();
				yield return WaitFor(() => FlightGlobals.ActiveVessel != null && FlightGlobals.ActiveVessel.mainBody == kerbin, 60f, "reaching " + kerbin.bodyName);
				yield return new WaitForSecondsRealtime(10f);   // its ground loads; held all the while: dropped, it crashed
			}
			Hold(kerbin, lat, lon, water);
			bool show = id.StartsWith("show_", StringComparison.Ordinal) || id.StartsWith("inspect:", StringComparison.Ordinal);
			yield return Settle(w, show ? 15f : 6f);
			Vessel v = FlightGlobals.ActiveVessel;
			foreach (string line in w.TestHerds(v.GetWorldPos3D())) Note("  " + line);
			Note("  at " + v.mainBody.bodyName + " " + v.latitude.ToString("F2", ci) + ", " + v.longitude.ToString("F2", ci) + ", " + v.heightFromTerrain.ToString("F1", ci) + " m up, " + target + " there: " + w.TestDensity(sp, v.mainBody, v.latitude, v.longitude));
			Note("  " + w.TestGaps(300));
			Note("  " + DrawnGround.Tree(kerbin, FlightGlobals.ActiveVessel.latitude, FlightGlobals.ActiveVessel.longitude));

			// frame time with fauna and without (FaunaWorld.Update alone, then the whole frame incl. drawing and animation)
			yield return Time2(id, "on");
			FaunaWorld.TestOn = false;
			yield return Time2(id, "off");
			FaunaWorld.TestOn = true;
			yield return new WaitForSecondsRealtime(2f);
			Note("  motion: " + w.TestMotion());
			if (id.StartsWith("film_migration")) { yield return MigrationFilm(id.Replace(':', '-'), target, w, kerbin, v); yield break; }
			if (id == "film_roost") { yield return RoostFilm(id, w, kerbin, v); yield break; }
			if (id == "diag_stray") { yield return DiagStray(id, w, kerbin, v); yield break; }
			if (id == "ksc") { Note("  nearest land animal " + w.TestNearestAnimal(kerbin.GetWorldSurfacePosition(lat, lon, kerbin.TerrainAltitude(lat, lon, true))).ToString("F0", ci) + " m from the space centre (cleared: " + SpaceCenter.Instance.AreaRadius.ToString("F0", ci) + " m)"); yield return SettingsPage(w, v); yield break; }
			if (id.StartsWith("film_", StringComparison.Ordinal)) { yield return FilmScene(id, target, w, kerbin, v); yield break; }
			if (id == "trees") { yield return Trees(kerbin, v); yield break; }
			if (id == "scare") { yield return Scare(w, kerbin, v); yield break; }
			if (id == "photo") { yield return PhotoScene(w, kerbin, v); yield break; }
			if (id == "moments") { yield return MomentsScene(w, kerbin, v); yield break; }
			if (id == "night") { yield return NightScene(w, kerbin, v); yield break; }
			if (id == "variety") { yield return VarietyScene(w, kerbin, v); yield break; }
			if (id == "hunt") { yield return Hunt(w, kerbin, v); yield break; }
			if (id == "school") { yield return School(w, kerbin, v); yield break; }
			if (show) { yield return Showcase(id, w, kerbin, v, id.StartsWith("inspect:", StringComparison.Ordinal) ? target : null); yield break; }

			// photographs: up to three herds, nearest first, from 40 m with the craft between camera and herd
			var done = new HashSet<string>();
			for (int k = 0; k < 6 && done.Count < 3; k++)
			{
				if (!w.TestHerdCentre(k, v.GetWorldPos3D(), out string species, out Vector3d centre) || done.Contains(species)) continue;
				done.Add(species);
				Vector3d up = (centre - kerbin.position).normalized;
				Vector3d away = Vector3d.Exclude(up, v.GetWorldPos3D() - centre).normalized;
				if (away.sqrMagnitude < 0.5) away = Vector3d.Exclude(up, Vector3d.right).normalized;
				Vector3d spot = centre + away * 40;
				Hold(kerbin, kerbin.GetLatitude(spot), kerbin.GetLongitude(spot), water);
				yield return new WaitForSecondsRealtime(4f);
				w.TestHerdCentre(0, v.GetWorldPos3D(), out _, out centre, species);   // world positions shift with the floating origin
				up = (centre - kerbin.position).normalized;
				yield return Shot(id + "-" + species + "-near", centre, away * 16 + up * (water ? 1 : 3));
				yield return Shot(id + "-" + species + "-wide", centre, away * 160 + up * 70);
				foreach (string line in w.TestNear()) Note("    near " + line);
			}
		}

		// what tree colliders the terrain mods give (Parallax builds them only round the craft): the tree models' own meshes, then hops
		// of 500 m over the flock's habitat until tall colliders show up (count and reach of the colliders at each hop); then the nearest
		// tall one: rays straight down on a 0.3 m grid, the hits whose surface faces up (a bird could stand there) and how high
		IEnumerator Trees(CelestialBody kerbin, Vessel v)
		{
			foreach (string m in new[] { "oakTrunkLOD0", "pinetrunk0", "palmtreetrunk", "oakLeavesLOD1", "pineleaves1" })
			{
				GameObject g = GameDatabase.Instance.GetModelPrefab("Parallax_StockScatterTextures/Models/Kerbin/" + m);
				Note("  model " + m + ": " + (g == null ? "not in GameDatabase" : string.Join(", ", g.GetComponentsInChildren<MeshFilter>(true).Select(f => f.name + " " + (f.sharedMesh != null ? f.sharedMesh.vertexCount + "v " + f.sharedMesh.bounds.size.ToString("F2") : "-")).ToArray())
					+ (g != null ? "; colliders " + g.GetComponentsInChildren<MeshCollider>(true).Length : "")));
			}
			Collider tree = null; Vector3 up = Vector3.up, c = Vector3.zero;
			// oaks grow 52-2000 m up outside deserts, badlands, tundra, ice and water: spots on a spiral round KSC (its own mask keeps
			// trees off the centre) that could have them
			for (int hop = 0, k = 0; hop < 16 && k < 400 && tree == null; k++)
			{
				double la = -0.1 + 0.02 * k * Math.Sin(k * 2.4), lo = -74.6 + 0.02 * k * Math.Cos(k * 2.4), alt = kerbin.TerrainAltitude(la, lo, true);
				string biome = ScienceUtil.GetExperimentBiome(kerbin, la, lo);
				if (k < 8 || alt < 60 || alt > 1900 || biome != "Grasslands" && biome != "Highlands" && biome != "Shores" && biome != "Mountains") continue;
				hop++;
				Hold(kerbin, la, lo, false);
				yield return new WaitForSecondsRealtime(7f);
				c = v.transform.position; up = (c - (Vector3)kerbin.position).normalized;
				int n = 0, tall = 0; float reach = 0, treeD = float.MaxValue; var sizes = new Dictionary<string, int>();
				foreach (Collider col in Physics.OverlapSphere(c, 3000f, ~0, QueryTriggerInteraction.Ignore))
				{
					if (!col.gameObject.name.StartsWith("Parallax", StringComparison.Ordinal)) continue;
					float d = (col.bounds.center - c).magnitude, hgt = 2 * Vector3.Dot(col.bounds.extents, new Vector3(Mathf.Abs(up.x), Mathf.Abs(up.y), Mathf.Abs(up.z)));
					var mc = col as MeshCollider; string key = (mc != null && mc.sharedMesh != null ? mc.sharedMesh.vertexCount + "v" : col.GetType().Name) + " ~" + Mathf.Round(hgt) + "m";
					sizes[key] = sizes.TryGetValue(key, out int had) ? had + 1 : 1;
					n++; reach = Mathf.Max(reach, d);
					if (hgt > 4) { tall++; if (d < treeD) { treeD = d; tree = col; } }
				}
				Note("  hop " + hop + " at " + v.latitude.ToString("F3", ci) + ", " + v.longitude.ToString("F3", ci) + " (" + ScienceUtil.GetExperimentBiome(kerbin, v.latitude, v.longitude) + ", " + v.altitude.ToString("F0", ci) + " m): " + n + " Parallax colliders out to " + reach.ToString("F0", ci) + " m, " + tall + " over 4 m tall; " + string.Join(", ", sizes.OrderByDescending(s => s.Value).Take(8).Select(s => s.Value + "x " + s.Key).ToArray()));
			}
			if (tree == null) { Note("  trees: no tall Parallax collider found"); yield break; }
			Bounds b = tree.bounds; var mt = tree as MeshCollider;
			Vector3 baseP = b.center - up * Vector3.Dot(b.extents, new Vector3(Mathf.Abs(up.x), Mathf.Abs(up.y), Mathf.Abs(up.z)));
			Vector3 e1 = Vector3.Cross(up, Vector3.right).normalized, e2 = Vector3.Cross(up, e1);
			float r = Mathf.Max(b.extents.x, b.extents.z, b.extents.y), top = 2 * r;
			int rays = 0, hits = 0, perch = 0; var hs = new List<float>();
			for (float x = -r; x <= r; x += 0.3f)
				for (float y = -r; y <= r; y += 0.3f)
				{
					rays++;
					Vector3 o = baseP + e1 * x + e2 * y + up * top;
					if (!tree.Raycast(new Ray(o, -up), out RaycastHit hit, 2 * top)) continue;
					hits++;
					if (Vector3.Dot(hit.normal, up) > 0.7f) { perch++; hs.Add(Vector3.Dot(hit.point - baseP, up)); }
				}
			hs.Sort();
			Note("  tree " + tree.gameObject.name + " (" + (mt != null && mt.sharedMesh != null ? mt.sharedMesh.name + " " + mt.sharedMesh.vertexCount + "v" : "") + ", scale " + tree.transform.lossyScale.ToString("F2") + ", its up . radial " + Vector3.Dot(tree.transform.up, up).ToString("F3", ci) + ") at " + (b.center - c).magnitude.ToString("F0", ci) + " m, bounds " + b.size.ToString("F1") + ": " + rays + " rays, " + hits + " hit, " + perch + " on upward surfaces, heights above its base " +
				(hs.Count > 0 ? hs[0].ToString("F1", ci) + " / " + hs[hs.Count / 4].ToString("F1", ci) + " / " + hs[hs.Count / 2].ToString("F1", ci) + " / " + hs[3 * hs.Count / 4].ToString("F1", ci) + " / " + hs[hs.Count - 1].ToString("F1", ci) + " m (min/q1/median/q3/max)" : "-"));
			Vector3d tc = (Vector3d)b.center;
			Vector3d side = Vector3d.Exclude(up, (Vector3d)c - tc).normalized;
			yield return Shot("trees-nearest", tc, side * (1.5 * r + 10) + (Vector3d)up * 0.3 * r);
			yield return Shot("trees-wide", tc, side * (6 * r + 30) + (Vector3d)up * 2 * r);
		}

		// up to five modelled species: one animal framed from eye level at a distance that suits its size (the sun behind the camera,
		// a little to the side), then its herd from a rise
		IEnumerator Showcase(string id, FaunaWorld w, CelestialBody kerbin, Vessel v, string only)
		{
			var done = new HashSet<string>();
			for (int k = 0; k < 14 && done.Count < (only != null ? 1 : 5); k++)
			{
				if (!w.TestHerdCentre(k, v.GetWorldPos3D(), out string species, out Vector3d centre, only) || done.Contains(species) || !w.TestHasModel(species)) continue;
				done.Add(species);
				SpeciesDef sp = w.TestSpecies(species);
				Vector3d up = (centre - kerbin.position).normalized;
				Vector3d sun = Vector3d.Exclude(up, Planetarium.fetch.Sun.position - centre).normalized;
				Vector3d away = (Vector3d)(Quaternion.AngleAxis(35f, (Vector3)up) * (Vector3)sun);
				Vector3d spot = centre + away * 70;   // the craft stays out of the picture, behind the camera
				Hold(kerbin, kerbin.GetLatitude(spot), kerbin.GetLongitude(spot), false);
				yield return new WaitForSecondsRealtime(8f);
				w.TestHerdCentre(0, v.GetWorldPos3D(), out _, out centre, species);
				Vector3d one = w.TestNearestAnimal(species, centre + away * 30);
				up = (one - kerbin.position).normalized;
				double d = 2.2 * sp.Length + 1.2, hgt = Math.Max(1.4, sp.Height + 0.6);   // close, and over tall grass
				// followed every frame: the floating origin moves world positions, and the animal walks
				Func<Vector3d> animal = () => { one = w.TestNearestAnimal(species, one); return one + up * (0.5 * sp.Height); };
				Func<Vector3d> herd = () => { w.TestHerdCentre(0, v.GetWorldPos3D(), out _, out Vector3d c, species); return c; };
				yield return Shot(id + "-" + species + "-eye", animal, away * d + up * hgt);
				yield return new WaitForEndOfFrame();   // after LateUpdate: the pose as drawn
				Note("    " + species + " close up: " + w.TestGaps(80));
				if (only != null) yield return Burst(id + "-" + species + "-motion", animal, away * d + up * hgt, 10, 0.12f);
				if (only != null)   // the same animal frame by frame for 3 s, the camera on it (as in the burst), logged after the IK
				{
					FlightCamera.fetch.DeactivateUpdate();
					double turned = 0, walked = 0, worst = 0; Vector3 n0 = Vector3.zero, at0 = Vector3.zero;
					for (int f = 0; f < 180; f++)
					{
						Aim(animal(), away * d + up * hgt); yield return new WaitForEndOfFrame(); Note("    trace " + f + " dt " + Time.deltaTime.ToString("F3", ci) + ": " + w.TestTrace(species, one));
						// the ground plane the feet stand on: it should turn only as the land does, not with each bump of the mesh
						if (!w.TestPlane(species, one, out Vector3 n1, out Vector3 at1)) continue;
						if (n0 != Vector3.zero) { double t = Vector3.Angle(n0, n1); turned += t; worst = Math.Max(worst, t); walked += (at1 - at0).magnitude; }
						n0 = n1; at0 = at1;
					}
					Note("    " + species + " ground plane: turned " + turned.ToString("F1", ci) + " deg over " + walked.ToString("F1", ci) + " m (" + (turned / Math.Max(walked, 0.1)).ToString("F1", ci) + " deg/m), at most " + worst.ToString("F2", ci) + " deg in a frame");
					FlightCamera.fetch.ActivateUpdate();
				}
				if (only != null)
					foreach (float turn in new[] { 90f, 180f, 270f })
						yield return Shot(id + "-" + species + "-side" + turn.ToString("F0", ci), animal, (Vector3d)(Quaternion.AngleAxis(turn, (Vector3)up) * (Vector3)(away * d)) + up * hgt);
				yield return Shot(id + "-" + species + "-herd", herd, away * 30 + up * 7);
			}
		}

		// a jet heard from 300 m by the nearest land herd, then a threat seen at 40 m: who looks up, who bolts, and do they run with
		// their run clip. A burst follows the herd while it flees.
		IEnumerator Scare(FaunaWorld w, CelestialBody kerbin, Vessel v)
		{
			if (!w.TestHerdCentre(0, v.GetWorldPos3D(), out string species, out Vector3d centre, "strider")) { Note("  scare: no strider herd"); yield break; }
			Vector3d up = (centre - kerbin.position).normalized, away = Vector3d.Exclude(up, v.GetWorldPos3D() - centre).normalized;
			Hold(kerbin, kerbin.GetLatitude(centre + away * 90), kerbin.GetLongitude(centre + away * 90), false);
			yield return new WaitForSecondsRealtime(5f);
			w.TestHerdCentre(0, v.GetWorldPos3D(), out _, out centre, species);
			Note("  scare: before: " + w.TestStates(species, centre));
			w.TestHear(kerbin, centre + away * 300, Noise.Jet(100));
			yield return new WaitForSecondsRealtime(2f);
			Note("  scare: 2 s after a 100 kN jet heard at 300 m: " + w.TestStates(species, centre));
			yield return new WaitForSecondsRealtime(20f);
			w.TestHerdCentre(0, v.GetWorldPos3D(), out _, out centre, species);
			Note("  scare: 22 s later: " + w.TestStates(species, centre));
			FaunaApi.Threaten(kerbin, centre + away * 40, 120, 30);
			yield return new WaitForSecondsRealtime(1.5f);
			Note("  scare: 1.5 s after a threat seen at 40 m: " + w.TestStates(species, centre) + "; " + w.TestMotion());
			SpeciesDef sp = w.TestSpecies(species);
			Func<Vector3d> herd = () => { w.TestHerdCentre(0, v.GetWorldPos3D(), out _, out Vector3d c, species); return c; };
			yield return Burst("scare-" + species + "-flee", herd, away * 25 + up * 8, 10, 0.25f);
			Note("  scare: fleeing: " + w.TestStates(species, herd()) + "; " + w.TestMotion());
		}

		// the wildlife cameras on the photo craft: for each, the craft 45 m from a strider herd with the camera's side facing it; through
		// the lens the head turns onto the nearest animal, a shot at the widest zoom, zoom in, a shot; with the field camera the herd is
		// then scared and shot again; leaving the view must give the flight camera back as it was. Filmed through the viewfinder.
		IEnumerator PhotoScene(FaunaWorld w, CelestialBody kerbin, Vessel v)
		{
			holdUpright = true;
			yield return new WaitForSecondsRealtime(1f);
			var cams = v.FindPartModulesImplementing<ModuleFaunaCamera>();
			Note("  photo: cameras on the craft: " + string.Join(", ", cams.Select(c => c.part.partInfo.name + (c.Ready ? "" : " (no head)")).ToArray()));
			foreach (string name in new[] { "kfHDCamera", "kfFieldCamera" })
			{
				ModuleFaunaCamera c = cams.FirstOrDefault(m => m.part.partInfo.name == name);
				if (c == null) { Note("  photo: no " + name); continue; }
				if (!w.TestHerdCentre(0, v.GetWorldPos3D(), out string species, out Vector3d centre, "strider")) { Note("  photo: no strider herd"); yield break; }
				Vector3d up = (centre - kerbin.position).normalized, outward = Vector3d.Exclude(up, (Vector3d)c.part.transform.forward).normalized;
				Hold(kerbin, kerbin.GetLatitude(centre - outward * 45), kerbin.GetLongitude(centre - outward * 45), false, 3.5);   // the lenses over the tall grass
				yield return new WaitForSecondsRealtime(6f);
				w.TestHerdCentre(0, v.GetWorldPos3D(), out _, out centre, species);
				SpeciesDef sp = w.TestSpecies(species);
				Vector3d one = w.TestNearestAnimal(species, centre - outward * 15);
				Func<Vector3d> animal = () => { one = w.TestNearestAnimal(species, one); return one + up * (0.5 * sp.Height); };
				FlightCamera fc = FlightCamera.fetch;
				Vector3 pos0 = fc.transform.localPosition; float fov0 = fc.FieldOfView;
				FieldCameraView.Toggle(c);
				filming = true;
				StartCoroutine(ViewFilm("photo-" + name));
				yield return null; yield return null; yield return null;
				Note("  photo " + name + ": view on " + (FieldCameraView.Active == c) + ", flight camera " + (c.Eye(out Vector3 eye, out _) ? (fc.transform.position - eye).magnitude.ToString("F3", ci) : "-") + " m from the lens, the "
					+ species + " " + (animal() - (Vector3d)eye).magnitude.ToString("F0", ci) + " m off");
				for (float t = 0; t < 4f; t += Time.deltaTime) { Point(c, animal()); yield return null; }
				Snap(c, "widest zoom");
				yield return Results(c, animal);
				while (c.Zoom.In())
					for (float t = 0; t < 1.2f; t += Time.deltaTime) { Point(c, animal()); yield return null; }
				for (float t = 0; t < 1f; t += Time.deltaTime) { Point(c, animal()); yield return null; }
				Snap(c, "zoomed in");
				yield return Results(c, animal);
				if (name == "kfFieldCamera")
				{
					FaunaApi.Threaten(kerbin, v.GetWorldPos3D(), 120, 30);
					for (float t = 0; t < 1.5f; t += Time.deltaTime) { Point(c, animal()); yield return null; }
					Snap(c, "after a scare");
					yield return Results(c, animal);
					for (float t = 0; t < 2f; t += Time.deltaTime) { Point(c, animal()); yield return null; }
				}
				FieldCameraView.Toggle(c);   // leave
				yield return null; yield return null;
				filming = false;
				yield return null;
				Note("  photo " + name + ": left the view: view on " + (FieldCameraView.Active != null) + ", flight camera " + (fc.transform.localPosition - pos0).magnitude.ToString("F3", ci)
					+ " m from where it was, field of view " + fc.FieldOfView.ToString("F1", ci) + " (was " + fov0.ToString("F1", ci) + ")");
				yield return new WaitForSecondsRealtime(1f);
			}
			// science: the field camera's photo handed in first, then what the HD camera's photo of the same animal still pays
			ScienceData f = cams.First(m => m.part.partInfo.name == "kfFieldCamera").GetData().FirstOrDefault(), hd = cams.First(m => m.part.partInfo.name == "kfHDCamera").GetData().FirstOrDefault();
			ScienceSubject subj = f != null ? ResearchAndDevelopment.GetSubjectByID(f.subjectID) : null;
			if (subj != null && hd != null && hd.subjectID == f.subjectID)
			{
				float before = ResearchAndDevelopment.GetScienceValue(hd.dataAmount, subj), got = ResearchAndDevelopment.Instance.SubmitScienceData(f.dataAmount, subj);
				Note("  photo science: " + subj.id + " worth " + subj.scienceCap.ToString("F1", ci) + "; the HD photo alone " + before.ToString("F1", ci) + ", the field photo handed in " + got.ToString("F1", ci)
					+ ", the HD photo after it " + ResearchAndDevelopment.GetScienceValue(hd.dataAmount, subj).ToString("F1", ci));
			}
			else Note("  photo science: no common subject (field " + (f?.subjectID ?? "none") + ", HD " + (hd?.subjectID ?? "none") + ")");
			FaunaParamsShow fp = HighLogic.CurrentGame.Parameters.CustomParams<FaunaParamsShow>();
			fp.cameraExit = CameraKey.End;
			int keys = 0; foreach (CameraKey k in Enum.GetValues(typeof(CameraKey))) { fp.cameraExit = k; if (FaunaParams.CameraExitKey().ToString() == k.ToString()) keys++; }
			fp.cameraExit = CameraKey.End;
			Note("  photo exit key: set to End, read back " + FaunaParams.CameraExitKey() + "; " + keys + " of " + Enum.GetValues(typeof(CameraKey)).Length + " choices are Unity keys");
			fp.cameraExit = CameraKey.Tab;

			// the HD camera's fragile lens, cracked by hand (the rule itself is checked offline): the view refuses
			ModuleFaunaCamera hdCam = cams.First(m => m.part.partInfo.name == "kfHDCamera");
			hdCam.Crack("test");
			hdCam.View();
			yield return null;
			Note("  HD lens cracked: view on " + (FieldCameraView.Active != null) + ", ready " + hdCam.Ready + ", lens '" + hdCam.lens + "', fragile setting " + FaunaParams.FragileHD());

			// in person: the pod set down 35 m from the nearest strider; Jeb steps out with the digital camera (held 2.5 m up, over the
			// grass), photographs the nearest strider, boards again
			yield return WaitFor(() => !w.TestStates("strider", v.GetWorldPos3D()).Contains("Flee"), 60f, "the striders calm after the field camera's scare");
			w.TestHerdCentre(0, v.GetWorldPos3D(), out string sp0, out Vector3d c0, "strider");
			Vector3d near0 = w.TestNearestAnimal(sp0, v.GetWorldPos3D()), up0 = (near0 - kerbin.position).normalized, back0 = Vector3d.Exclude(up0, v.GetWorldPos3D() - near0).normalized;
			Hold(kerbin, kerbin.GetLatitude(near0 + back0 * 35), kerbin.GetLongitude(near0 + back0 * 35), false);
			yield return new WaitForSecondsRealtime(8f);
			KerbalEVA eva = FlightEVA.fetch.spawnEVA(v.GetVesselCrew()[0], v.rootPart, v.rootPart.airlock, true);
			yield return WaitFor(() => FlightGlobals.ActiveVessel != null && FlightGlobals.ActiveVessel.isEVA, 30f, "EVA");
			Vessel kv = FlightGlobals.ActiveVessel;
			Hold(kerbin, kv.latitude, kv.longitude, false, 2.5);
			ModuleInventoryPart inv = kv.rootPart.FindModuleImplementing<ModuleInventoryPart>();
			bool stored = inv != null && inv.StoreCargoPartAtSlot("kfDigitalCamera", 0);
			yield return new WaitForSecondsRealtime(10f);   // climbing out scared the herd 35 m off (8 s): let it settle
			ModuleFaunaEyeCamera ec = kv.FindPartModuleImplementing<ModuleFaunaEyeCamera>();
			Note("  digital camera: Kerbal " + kv.vesselName + " on EVA (" + (eva != null) + "), camera in the inventory " + stored + ", eye camera module " + (ec != null) + ", \"Camera view\" shown " + (ec != null && ec.Events["View"].active));
			if (ec == null) yield break;
			w.TestHerdCentre(0, kv.GetWorldPos3D(), out string sp2, out Vector3d c2, "strider");
			Vector3d mine = w.TestNearestAnimal(sp2, kv.GetWorldPos3D());
			Vector3d upK = (kv.GetWorldPos3D() - kerbin.position).normalized;
			Func<Vector3d> beast = () => { mine = w.TestNearestAnimal(sp2, mine); return mine + upK * (0.5 * w.TestSpecies(sp2).Height); };
			Vector3d podAt = kv.GetWorldPos3D(), toward = Vector3d.Exclude(upK, kv.GetWorldPos3D() - mine).normalized;   // the herd wanders off: Jeb walks up to 30 m first
			Hold(kerbin, kerbin.GetLatitude(mine + toward * 30), kerbin.GetLongitude(mine + toward * 30), false, 3.5);   // eye over the highland grass, as the craft cameras
			yield return new WaitForSecondsRealtime(1f);
			ec.View();
			filming = true;
			StartCoroutine(ViewFilm("photo-digital"));
			yield return null; yield return null;
			Note("  digital camera: the " + sp2 + " herd " + w.TestStates(sp2, mine));
			Note("  digital camera: view on " + (FieldCameraView.Active == ec) + ", the " + sp2 + " " + (beast() - kv.GetWorldPos3D()).magnitude.ToString("F0", ci) + " m off");
			for (float t = 0; t < 1.5f; t += Time.deltaTime) { PointEye(ec, beast()); yield return null; }
			Note("    aim: " + FieldCameraView.TestAim());
			if (ec.Eye(out Vector3 e1, out _))
			{
				string over = Physics.Raycast(e1, -(Vector3)upK, out RaycastHit hit, 50f, 1 << 15) ? hit.distance.ToString("F2", ci) + " m" : "no ground below";
				Note("    eye " + over + " over the drawn ground (held there), flight camera " + (FlightCamera.fetch.transform.position - e1).magnitude.ToString("F2", ci) + " m from it");
			}
			Snap(ec, "widest zoom");
			while (ec.Zoom.In())
				for (float t = 0; t < 1.2f; t += Time.deltaTime) { PointEye(ec, beast()); yield return null; }
			for (float t = 0; t < 1f; t += Time.deltaTime) { PointEye(ec, beast()); yield return null; }
			Snap(ec, "zoomed in");
			yield return Results(ec, beast);
			FieldCameraView.Toggle(ec);
			yield return null;
			filming = false;
			Hold(kerbin, kerbin.GetLatitude(podAt), kerbin.GetLongitude(podAt), false, 2.5);
			yield return new WaitForSecondsRealtime(1f);
			kv.evaController.BoardPart(v.rootPart);
			yield return new WaitForSecondsRealtime(3f);
			ModuleScienceContainer box = v.rootPart.FindModuleImplementing<ModuleScienceContainer>();
			Note("  digital camera: Jeb back in the pod " + (FlightGlobals.ActiveVessel == v) + "; the pod holds " + (box != null ? string.Join(", ", box.GetData().Select(d => d.title + " (data " + d.dataAmount.ToString("F2", ci) + ")").ToArray()) : "no container"));
		}

		// the Kerbal's eyes turned toward a world point: yaw from north and pitch above the horizon (ModuleFaunaEyeCamera.Eye)
		static void PointEye(ModuleFaunaEyeCamera c, Vector3d at)
		{
			if (!c.Eye(out Vector3 eye, out _)) return;
			Vector3 up = (eye - (Vector3)c.vessel.mainBody.position).normalized, d = (Vector3)(at - (Vector3d)eye), flat = Vector3.ProjectOnPlane(d, up);
			Vector3 north = Vector3.ProjectOnPlane(c.vessel.mainBody.transform.up, up);
			c.Pan.Push(Mathf.DeltaAngle(c.Pan.Target, Vector3.SignedAngle(north, flat, up)));
			c.Tilt.Push(Mathf.Atan2(Vector3.Dot(d, up), flat.magnitude) * Mathf.Rad2Deg - c.Tilt.Target);
		}

		// 2.5 s of the results dialog on screen (the head still on the animal), then what the camera holds; the dialogs closed
		// the HD camera on hungry predators at dusk: a stalk or chase (hunt), a predator eating (kill), then the herds round the craft
		// scared (stampede); each from 35 m with the craft held beside it, zoomed in until the animal fills about a third of the frame
		IEnumerator MomentsScene(FaunaWorld w, CelestialBody kerbin, Vessel v)
		{
			holdUpright = true;
			ModuleFaunaCamera c = v.FindPartModulesImplementing<ModuleFaunaCamera>().First(m => m.part.partInfo.name == "kfHDCamera");
			Note("  moments: " + w.TestMakeHungry() + " predator herds made hungry");
			string[] names = { "hunt", "kill", "stampede" };
			AnimalState[] states = { AnimalState.Stalk, AnimalState.Eat, AnimalState.Flee };
			for (int k = 0; k < names.Length; k++)
			{
				Func<Vector3d> at = null;
				if (k == 2) FaunaApi.Threaten(kerbin, v.GetWorldPos3D(), 400, 30);   // every herd within 400 m bolts
				float until = Time.realtimeSinceStartup + 240f;
				while (Time.realtimeSinceStartup < until && !w.TestChaser(out at, states[k], k == 2 ? Photo.StampedeMin : 1, k == 2) && !(k == 0 && w.TestChaser(out at))) yield return new WaitForSecondsRealtime(0.25f);
				if (at == null) { Note("  moments " + names[k] + ": none within 240 s"); continue; }
				Vector3d p = at(), up = (p - kerbin.position).normalized, outward = Vector3d.Exclude(up, (Vector3d)c.part.transform.forward).normalized;
				Hold(kerbin, kerbin.GetLatitude(p - outward * 35), kerbin.GetLongitude(p - outward * 35), false, 8);   // as on a mast: over the grassland's tall grass, which hides a crouching predator from 3.5 m
				yield return new WaitForSecondsRealtime(1f);
				Func<Vector3d> aim = () => at() + up * 0.6;
				FieldCameraView.Toggle(c);
				filming = true;
				StartCoroutine(ViewFilm("moments-" + names[k]));
				for (float t = 0; t < 2f; t += Time.deltaTime) { Point(c, aim()); yield return null; }
				Func<double> frac = () => 1.2 / (2 * (aim() - (Vector3d)c.part.transform.position).magnitude * Math.Tan(c.Zoom.Fov * 0.5 * Math.PI / 180));
				while (frac() < 0.35 && c.Zoom.In())
					for (float t = 0; t < 1.2f; t += Time.deltaTime) { Point(c, aim()); yield return null; }
				Snap(c, names[k]);
				Note("    moment caught: " + FieldCameraView.LastMoment);
				yield return Results(c, aim);
				FieldCameraView.Toggle(c);
				yield return null; yield return null;
				filming = false;
				yield return null;
			}
			Note("  moments in the Bestiary: " + string.Join(", ", Bestiary.Moments.ToArray()));
		}

		// a night hunter and what the HD camera makes of it with the sun far under
		IEnumerator NightScene(FaunaWorld w, CelestialBody kerbin, Vessel v)
		{
			holdUpright = true; ModuleFaunaCamera c = v.FindPartModulesImplementing<ModuleFaunaCamera>().First(m => m.part.partInfo.name == "kfHDCamera");
			Hold(kerbin, v.latitude, v.longitude, false, 3.5); yield return new WaitForSecondsRealtime(3f);   // it stands up only now
			Vector3d p = v.GetWorldPos3D(), up = (p - kerbin.position).normalized, ahead = Vector3d.Exclude(up, (Vector3d)c.part.transform.forward).normalized;
			w.TestSpawn("gloamer", p + ahead * 35, 2); yield return new WaitForSecondsRealtime(4f);
			Vector3d one = w.TestNearestAnimal("gloamer", p + ahead * 35); Func<Vector3d> aim = () => { one = w.TestNearestAnimal("gloamer", one); return one + up * 0.6; };
			FieldCameraView.Toggle(c); for (float t = 0; t < 2.5f; t += Time.deltaTime) { Point(c, aim()); yield return null; }
			c.Zoom.In(); for (float t = 0; t < 1.5f; t += Time.deltaTime) { Point(c, aim()); yield return null; }
			ScreenCapture.CaptureScreenshot(Path.Combine(outDir, "night-viewfinder.png")); yield return null; yield return null;
			Snap(c, "by night"); yield return new WaitForSecondsRealtime(1.5f); ScreenCapture.CaptureScreenshot(Path.Combine(outDir, "night-result.png")); yield return new WaitForSecondsRealtime(1f);
			foreach (PopupDialog d in FindObjectsOfType<PopupDialog>()) d.Dismiss();
			FieldCameraView.Toggle(c); yield return null;
		}

		// a herd of 12 striders 40 m to the camera's side, one in its species' rare colouring (the chance forced to 1): the herd's shades
		// filmed, the rare one photographed through the HD camera: the moment "a rare colouring", its flag and the photo on its card
		IEnumerator VarietyScene(FaunaWorld w, CelestialBody kerbin, Vessel v)
		{
			holdUpright = true;
			yield return new WaitForSecondsRealtime(2f);
			ModuleFaunaCamera c = v.FindPartModulesImplementing<ModuleFaunaCamera>().First(m => m.part.partInfo.name == "kfHDCamera");
			Vector3d up = (v.GetWorldPos3D() - kerbin.position).normalized, side = Vector3d.Exclude(up, (Vector3d)c.part.transform.forward).normalized;
			FaunaWorld.TestRareChance = 1; w.TestSpawn("strider", v.GetWorldPos3D() + side * 40, 12); FaunaWorld.TestRareChance = -1;
			yield return new WaitForSecondsRealtime(3f);
			Func<Vector3d> rare = w.TestRare(v.GetWorldPos3D(), out string about);
			Note("  " + about);
			if (rare == null) { Note("  WRONG: no rare one in the herd"); yield break; }
			Vector3d r0 = rare(), across = Vector3d.Cross(up, (r0 - v.GetWorldPos3D()).normalized).normalized;
			yield return Film("variety-herd", Smooth(rare), t => across * 9 + up * 2.5 - (r0 - v.GetWorldPos3D()).normalized * 4 + across * (0.3 * t), 8f);
			Func<Vector3d> aim = () => rare() + up * 0.6;
			FieldCameraView.Toggle(c);
			filming = true; StartCoroutine(ViewFilm("variety-photo"));
			for (float t = 0; t < 2f; t += Time.deltaTime) { Point(c, aim()); yield return null; }
			Func<double> frac = () => 1.2 / (2 * (aim() - (Vector3d)c.part.transform.position).magnitude * Math.Tan(c.Zoom.Fov * 0.5 * Math.PI / 180));
			while (frac() < 0.35 && c.Zoom.In())
				for (float t = 0; t < 1.2f; t += Time.deltaTime) { Point(c, aim()); yield return null; }
			Snap(c, "the rare one");
			Note((FieldCameraView.LastMoment == Moment.Rare ? "  ok: " : "  WRONG: ") + "the moment: " + FieldCameraView.LastMoment);
			yield return Results(c, aim);
			FieldCameraView.Toggle(c);
			yield return null; yield return null; filming = false; yield return null;
			BestiaryEntry e = Bestiary.Get("strider");
			Note((e.Rare && e.Shot > 0 && Bestiary.TestHasPhoto("strider") ? "  ok: " : "  WRONG: ") + "the Bestiary: rare colouring " + e.Rare + ", photo kept (quality " + e.Shot.ToString("F2", ci) + ") " + Bestiary.TestHasPhoto("strider"));
		}

		IEnumerator Results(ModuleFaunaCamera c, Func<Vector3d> animal)
		{
			for (float t = 0; t < 2.5f; t += Time.deltaTime) { Point(c, animal()); yield return null; }
			PopupDialog[] open = FindObjectsOfType<PopupDialog>().Where(d => d.dialogToDisplay != null && d.dialogToDisplay.name.StartsWith("kfPhotoResult", StringComparison.Ordinal)).ToArray();
			Note("    results dialogs open " + open.Length + "; the camera holds " + string.Join(", ", c.GetData().Select(d => d.title + " (data " + d.dataAmount.ToString("F2", ci)
				+ ", worth " + (ResearchAndDevelopment.GetSubjectByID(d.subjectID) is ScienceSubject su ? ResearchAndDevelopment.GetScienceValue(d.dataAmount, su).ToString("F1", ci) : "?") + ")").ToArray()));
			foreach (PopupDialog d in open) d.Dismiss();
		}

		// the head turned toward a world point: pan about the part's up from its +Z toward +X, elevation above the part's horizontal
		static void Point(ModuleFaunaCamera c, Vector3d at)
		{
			Vector3 d = c.part.transform.InverseTransformDirection((Vector3)(at - (Vector3d)c.part.transform.position));
			c.Pan.Push(Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg - c.Pan.Target);
			c.Tilt.Push(Mathf.Atan2(d.y, new Vector2(d.x, d.z).magnitude) * Mathf.Rad2Deg - c.Tilt.Target);
		}

		void Snap(ModuleFaunaCamera c, string what)
		{
			Note("    aim: " + FieldCameraView.TestAim());
			FieldCameraView.TestShoot();
			PhotoCandidate s = FieldCameraView.LastShot;
			Note("    shot at " + what + " (" + c.Zoom.Power.ToString("F1", ci) + "x, AZ " + c.Pan.Value.ToString("F0", ci) + ", EL " + c.Tilt.Value.ToString("F0", ci) + "): " + FieldCameraView.LastLine
				+ (FieldCameraView.LastSpecies != null ? ", " + (s.HeightFrac * 100).ToString("F0", ci) + " % of the frame at " + s.Distance.ToString("F0", ci) + " m" : ""));
		}

		bool filming, holdUpright; Quaternion? holdTurn;

		// what the player hears, as a .wav
		sealed class Ears : MonoBehaviour
		{
			readonly List<float> heard = new List<float>(); int ways = 2; public bool on;
			void OnAudioFilterRead(float[] data, int channels) { if (on) lock (heard) { ways = channels; heard.AddRange(data); } }
			public double Stop(string file)   // writes it; the loudest tenth of a second (0 to 1)
			{
				on = false; float[] d; lock (heard) { d = heard.ToArray(); heard.Clear(); }
				int rate = AudioSettings.outputSampleRate, part = rate / 10 * ways; double most = 0;
				for (int i = 0; i + part <= d.Length; i += part) { double e = 0; for (int k = i; k < i + part; k++) e += d[k] * d[k]; most = Math.Max(most, Math.Sqrt(e / part)); }
				using (var w = new BinaryWriter(File.Create(file)))
				{
					w.Write("RIFF".ToCharArray()); w.Write(36 + d.Length * 2); w.Write("WAVEfmt ".ToCharArray()); w.Write(16); w.Write((short)1); w.Write((short)ways); w.Write(rate); w.Write(rate * ways * 2); w.Write((short)(ways * 2)); w.Write((short)16);
					w.Write("data".ToCharArray()); w.Write(d.Length * 2); foreach (float x in d) w.Write((short)(Mathf.Clamp(x, -1, 1) * 32767));
				}
				return most;
			}
		}

		// sounds (test pack fauna-example/SoundTest): a herd walks and calls beside the craft, is scared, then birds; then nothing near
		IEnumerator SoundScene()
		{
			FaunaWorld w = FaunaWorld.Instance; CelestialBody b = FlightGlobals.GetHomeBody(); Vessel v = FlightGlobals.ActiveVessel;
			void Check(string what, bool ok) => Note((ok ? "  ok: " : "  WRONG: ") + what);
			string Counts() => string.Join(", ", FaunaWorld.Played.Select(p => p.Key + " " + p.Value).ToArray());
			double lat = 5, lon = b.GetLongitude(Planetarium.fetch.Sun.position) - 40;
			for (int k = 0; k < 200 && b.TerrainAltitude(lat, lon) < 100; k++) lon -= 0.5;
			Note("== sound: at " + lat.ToString("F2", ci) + ", " + lon.ToString("F2", ci));
			Check("the test pack is there (run.ps1 -With ../fauna-example/SoundTest)", w.TestSpecies("sound_strider") != null && w.TestSpecies("sound_strider").Sounds.Count == 3);
			if (w.TestSpecies("sound_strider") == null) yield break;
			Hold(b, lat, lon, false); holdUpright = true;
			yield return Settle(w, 10f);
			GameSettings.AMBIENCE_VOLUME = 1f; GameSettings.MASTER_VOLUME = 1f; AudioListener.volume = 1f;
			Ears ears = FlightCamera.fetch.AudioListenerGameObject.AddComponent<Ears>();
			int Got(string kind) => FaunaWorld.Played.TryGetValue(kind, out int n) ? n : 0;
			Vector3d Beside(double m) { Vector3d up = (v.GetWorldPos3D() - b.position).normalized; return v.GetWorldPos3D() + Vector3d.Exclude(up, FlightCamera.fetch.mainCamera.transform.forward).normalized * m; }
			FaunaWorld.Played.Clear(); FaunaWorld.TestCalls = 10; ears.on = true;
			yield return new WaitForSeconds(4f);
			double quiet = ears.Stop(Path.Combine(outDir, "sound-0-nobody.wav"));
			w.TestSpawn("sound_strider", Beside(15), 10, true); ears.on = true;
			yield return new WaitForSeconds(20f);
			double calm = ears.Stop(Path.Combine(outDir, "sound-1-herd.wav"));
			Check("a calm herd calls and steps: " + Counts() + "; loudest " + calm.ToString("F3", ci) + ", before " + quiet.ToString("F3", ci), Got("call") > 0 && Got("footstep") > 0 && Got("alarm") == 0 && calm > quiet);
			ears.on = true; w.Threaten(b, Beside(5), 60, 8);
			yield return new WaitForSeconds(8f);
			double flight = ears.Stop(Path.Combine(outDir, "sound-2-alarm.wav"));
			Check("scared: one alarm and running steps: " + Counts() + "; loudest " + flight.ToString("F3", ci) + ", voices now " + FaunaWorld.TestVoices, Got("alarm") == 1);
			w.TestSpawn("sound_bird", Beside(4), 12, true); yield return new WaitForSeconds(3f); ears.on = true; w.Threaten(b, Beside(4), 60, 8);
			yield return new WaitForSeconds(10f);
			ears.Stop(Path.Combine(outDir, "sound-3-birds.wav"));
			Check("birds beat their wings: " + Counts(), Got("wings") > 0);
			FlightDriver.SetPause(true); yield return new WaitForSecondsRealtime(1f);
			Check("silent in the pause menu: " + FaunaWorld.TestVoices + " voices", FaunaWorld.TestVoices == 0);
			FlightDriver.SetPause(false);
			// a swimmer at the surface off the coast
			double sea = lon; for (int k = 0; k < 400 && b.TerrainAltitude(lat, sea, true) > -30; k++) sea -= 0.5;
			Hold(b, lat, sea, true); yield return Settle(w, 6f);
			w.TestSpawn("sound_swimmer", Beside(12), 6, true); ears.on = true; yield return new WaitForSeconds(15f);
			ears.Stop(Path.Combine(outDir, "sound-4-splash.wav")); Note("    " + w.TestSwim("sound_swimmer"));
			Check("swimmers at the surface splash: " + Counts(), Got("splash") > 0);
			File.WriteAllText(Path.Combine(outDir, "steps.txt"), FaunaWorld.TestSteps());   // for work/kk/fauna-sounds/page.py
			// the mod's own animals: every file read, then a grassland evening of them
			string[] files = w.TestSounds(); foreach (string f in files) FaunaWorld.Clip(f);
			yield return new WaitForSecondsRealtime(4f);
			string[] gone = files.Where(f => FaunaWorld.Clip(f) == null || FaunaWorld.Clip(f).length < 0.05f).ToArray();
			Check("the mod's own sounds read: " + (files.Length - gone.Length) + " of " + files.Length + " " + string.Join(" ", gone), files.Length > 80 && gone.Length == 0);
			Hold(b, lat, lon, false); yield return Settle(w, 6f);
			foreach (string s in new[] { "strider", "mossback", "h02", "h01" }) w.TestSpawn(s, Beside(s == "mossback" ? 25 : 35), 5, true);
			FaunaWorld.TestCalls = 8; ears.on = true; yield return new WaitForSeconds(30f);
			double own = ears.Stop(Path.Combine(outDir, "sound-5-own-animals.wav")); Check("the mod's own herds are heard: loudest " + own.ToString("F3", ci) + ", " + Counts(), own > quiet + 0.005);
			FaunaWorld.TestCalls = 1; Destroy(ears); holdUpright = false;
		}

		// the Space Center view: a flock and big birds over the buildings; the cost of it
		IEnumerator KscScene()
		{
			FaunaWorld w = FaunaWorld.Instance;
			void Check(string what, bool ok) => Note((ok ? "  ok: " : "  WRONG: ") + what);
			Note("== ksc");
			Check("running in the Space Center view", w != null);
			if (w == null) yield break;
			yield return new WaitForSecondsRealtime(20f);   // models loading
			Note(w.TestKsc(out int over, out int land));
			Check("birds over the Space Center " + over + ", none on the ground there " + land, over > 0 && land == 0);
			for (int on = 0; on < 2; on++)
			{
				FaunaWorld.TestOn = on == 0; yield return new WaitForSecondsRealtime(2f);
				float t0 = Time.realtimeSinceStartup; int f0 = Time.frameCount;
				yield return new WaitForSecondsRealtime(8f);
				Note("  frame " + (1000 * (Time.realtimeSinceStartup - t0) / (Time.frameCount - f0)).ToString("F2", ci) + " ms, animals " + (on == 0 ? "on" : "off"));
			}
			FaunaWorld.TestOn = true; yield return new WaitForSecondsRealtime(3f);
			ScreenCapture.CaptureScreenshot(Path.Combine(outDir, "ksc.png")); yield return new WaitForSecondsRealtime(1f);
			filming = true; StartCoroutine(ViewFilm("ksc"));
			yield return new WaitForSeconds(25f);
						filming = false; yield return new WaitForSecondsRealtime(1f);
		}

		// photos through a craft's window: the pilot carries the digital camera; the pod is laid down so that its window looks over the ground, and
		// a herd put where it looks. Counted: what the window shows, a herd beside it (behind the wall) not
		IEnumerator WindowScene()
		{
			FaunaWorld w = FaunaWorld.Instance; CelestialBody b = FlightGlobals.GetHomeBody(); Vessel v = FlightGlobals.ActiveVessel;
			void Check(string what, bool ok) => Note((ok ? "  ok: " : "  WRONG: ") + what);
			IEnumerator Picture(string what) { yield return new WaitForSecondsRealtime(1.5f); ScreenCapture.CaptureScreenshot(Path.Combine(outDir, what + ".png")); yield return new WaitForSecondsRealtime(0.5f); }
			double lat = 5, lon = b.GetLongitude(Planetarium.fetch.Sun.position) - 40;
			for (int k = 0; k < 200 && b.TerrainAltitude(lat, lon) < 100; k++) lon -= 0.5;
			Note("== window: at " + lat.ToString("F2", ci) + ", " + lon.ToString("F2", ci));
			Hold(b, lat, lon, false, 4);
			yield return Settle(w, 10f);
			ProtoCrewMember who = v.GetVesselCrew()[0];
			ModuleFaunaWindowCamera none = ModuleFaunaWindowCamera.For(who.KerbalRef);
			who.KerbalInventoryModule.StoreCargoPartAtSlot("kfDigitalCamera", 0);
			CameraManager.Instance.SetCameraIVA(who.KerbalRef, true);
			yield return new WaitForSecondsRealtime(3f);
			ModuleFaunaWindowCamera cam = ModuleFaunaWindowCamera.For(who.KerbalRef);
			Check("the camera only with one carried: without " + (none != null) + ", with " + (cam != null) + ", inside view " + ModuleFaunaWindowCamera.Inside + ", ready " + (cam != null && cam.Ready), none == null && cam != null && cam.Ready);
			if (cam == null) yield break;
			// up from the instruments to the window
			var pitch = typeof(InternalCamera).GetField("currentPitch", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
			FieldCameraView.TestDump = Path.Combine(outDir, "probe-");
			FieldCameraView.Toggle(cam); pitch.SetValue(InternalCamera.Instance, -58f);   // so that the window is in the middle, and the zoom stays on it
			yield return new WaitForSecondsRealtime(2f);
			FieldCameraView.TestDump = null;
			yield return Picture("window-up");
			Vector2 mid = FieldCameraView.TestWindow(out float share);
			Check("a window in the view: " + (share * 100).ToString("F0", ci) + " % of it, middle " + mid.ToString("F2"), share > 0.01f && share < 0.9f);
			// the pod turned so that the line through the middle of the window falls 6 degrees under the horizon, away from the sun
			Vector3d up = (v.GetWorldPos3D() - b.position).normalized, sun = Vector3d.Exclude(up, Planetarium.fetch.Sun.position - v.GetWorldPos3D()).normalized;
			Vector3 want = (Vector3)(-sun * Math.Cos(0.105) - up * Math.Sin(0.105));
			for (int k = 0; k < 4; k++)
			{
				Vector3 now = FlightCamera.fetch.mainCamera.ViewportPointToRay(mid).direction, top = FlightCamera.fetch.mainCamera.transform.up;
				Quaternion q = Quaternion.LookRotation(want, (Vector3)up) * Quaternion.Inverse(Quaternion.LookRotation(now, top));
				holdTurn = Quaternion.Inverse(b.bodyTransform.rotation) * q * v.transform.rotation;
				yield return new WaitForSecondsRealtime(2f);
				mid = FieldCameraView.TestWindow(out share);
			}
			Vector3d at = v.GetWorldPos3D() - sun * 25;
			w.TestSpawn("strider", at, 6);   // not one put by hand: those are never photographed
			var zoom = typeof(InternalCamera).GetField("currentZoom", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance); zoom.SetValue(InternalCamera.Instance, 0.35f);   // the wheel, in to 21 degrees
			yield return new WaitForSecondsRealtime(4f);
			yield return Picture("window-herd");
			Note("    aim: " + FieldCameraView.TestAim() + "; " + FieldCameraView.TestCounted(out int seen, out int hidden));
			FieldCameraView.TestShoot();
			yield return new WaitForSecondsRealtime(1.5f);
			yield return Picture("window-photo");
			ModuleScienceContainer box = v.rootPart.FindModuleImplementing<ModuleScienceContainer>();
			Check("a photo through the window: " + FieldCameraView.LastLine + "; the pod holds " + box.GetData().Length + " (" + string.Join(", ", box.GetData().Select(d => d.title).ToArray()) + ")", FieldCameraView.LastSpecies != null && box.GetData().Length > 0);
			int kept = box.GetData().Length;
			FieldCameraView.TestShoot(); yield return new WaitForSecondsRealtime(1.5f);
			Check("the same again adds nothing: " + box.GetData().Length, box.GetData().Length == kept);
			foreach (PopupDialog d in FindObjectsOfType<PopupDialog>()) d.Dismiss();
			// turned a little aside: the herd behind the wall beside the window
			Quaternion aim = holdTurn.Value; zoom.SetValue(InternalCamera.Instance, 1f);
			int walls = 0;
			for (int k = 0; k < 12; k++)   // 60 degrees each way
			{
				holdTurn = Quaternion.Inverse(b.bodyTransform.rotation) * Quaternion.AngleAxis(k * 11 - 60, (Vector3)up) * b.bodyTransform.rotation * aim;
				yield return new WaitForSecondsRealtime(1f);
				string s = FieldCameraView.TestCounted(out seen, out hidden); walls += hidden; Note("    turned " + (k * 11 - 60) + ": " + s);
				if (k == 0 || k == 3) yield return Picture("window-turned" + k);
			}
			Check("animals behind the wall don't count: " + walls + " times", walls > 0);
			CameraManager.Instance.SetCameraFlight();
			yield return new WaitForSecondsRealtime(1f);
			Check("back outside: the view is gone " + (FieldCameraView.Active == null) + ", the camera free " + FlightCamera.fetch.updateActive, FieldCameraView.Active == null);
			holdTurn = null;
			string saved = Path.Combine(outDir, "craft.txt"); var pn = new ConfigNode("VESSEL"); v.BackupVessel().Save(pn); pn.Save(saved);
			Check("nothing of it in the save", !File.ReadAllText(saved).Contains("ModuleFaunaWindowCamera"));
		}

		// the screen as the player sees it through the lens (viewfinder, KSP's UI, the results dialog) at a 30 fps game step while `filming`
		// after the photo scene: what the flight met and photographed, saved and loaded at the space centre; the R&D building opened,
		// its Bestiary button pressed, the cards filmed while scrolling through Kerbin's
		// what KSP's R&D page is built from (its tabs), then the Bestiary on it
		IEnumerator RndScene()
		{
			Note("== rnd"); HighLogic.LoadScene(GameScenes.SPACECENTER);
			yield return WaitFor(() => HighLogic.LoadedScene == GameScenes.SPACECENTER && FindObjectOfType<RnDBuilding>() != null, 300f, "space center"); yield return new WaitForSecondsRealtime(6f);
			RnDBuilding rd = FindObjectOfType<RnDBuilding>(); rd.GetType().GetMethod("OnClicked", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).Invoke(rd, null);
			yield return WaitFor(() => KSP.UI.Screens.RDController.Instance != null, 30f, "R&D"); yield return new WaitForSecondsRealtime(2f);
			Transform top = KSP.UI.Screens.RDController.Instance.transform; while (top.parent != null && top.parent.parent != null) top = top.parent; var sb = new System.Text.StringBuilder();
			void Tell(Transform t, int deep)
			{
				var r = t as RectTransform; sb.Append(' ', 2 * deep).Append(t.name).Append(t.gameObject.activeSelf ? "" : " (off)").Append(": ").Append(string.Join(", ", t.GetComponents<Component>().Where(c => c != null && !(c is Transform)).Select(c => c.GetType().Name).ToArray()));
				if (r != null) sb.Append("  at ").Append(r.anchoredPosition).Append(" size ").Append(r.rect.size).Append(" anchors ").Append(r.anchorMin).Append(r.anchorMax);
				sb.AppendLine(); if (deep < 7 && t.childCount < 40) foreach (Transform c in t) Tell(c, deep + 1);
			}
			Tell(top, 0);
			foreach (var b in top.GetComponentsInChildren<KSP.UI.UIRadioButton>(true))
			{
				sb.AppendLine("radio " + b.name + " group " + b.RadioGroup + " " + b.CurrentState);
				foreach (var e in new UnityEngine.Events.UnityEventBase[] { b.onTrue, b.onFalse, b.onClick, b.onTrueBtn, b.onFalseBtn }) for (int i = 0; i < e.GetPersistentEventCount(); i++) sb.AppendLine("  " + e.GetType().Name + " " + e.GetPersistentTarget(i) + "." + e.GetPersistentMethodName(i));
			}
			File.WriteAllText(Path.Combine(outDir, "rnd.txt"), sb.ToString()); ScreenCapture.CaptureScreenshot(Path.Combine(outDir, "rnd.png")); yield return new WaitForSecondsRealtime(1f);
			var tabs = top.GetComponentsInChildren<KSP.UI.UIRadioButton>(true);
			tabs.First(t => t.name == "Archives").GetComponent<UnityEngine.UI.Button>().onClick.Invoke(); tabs.First(t => t.name == "Archives").Value = true; yield return new WaitForSecondsRealtime(2f); ScreenCapture.CaptureScreenshot(Path.Combine(outDir, "rnd-archives.png")); yield return new WaitForSecondsRealtime(1f);
			foreach (SpeciesDef sp in FaunaWorld.SpeciesOn(FlightGlobals.GetHomeBody()).Take(14)) Bestiary.Met(sp, "Grasslands"); foreach (SpeciesDef sp in FaunaWorld.SpeciesOn(FlightGlobals.GetHomeBody()).Skip(3).Take(8)) Bestiary.Photographed(sp, "Camera", "Highlands", "");
			Note(Bestiary.TestOpen() ? "  ok: the Bestiary tab" : "  WRONG: no Bestiary tab"); yield return new WaitForSecondsRealtime(3f); ScreenCapture.CaptureScreenshot(Path.Combine(outDir, "rnd-bestiary.png")); yield return new WaitForSecondsRealtime(1f);
			tabs.First(t => t.name == "TechTree").GetComponent<UnityEngine.UI.Button>().onClick.Invoke(); tabs.First(t => t.name == "TechTree").Value = true; yield return new WaitForSecondsRealtime(2f); ScreenCapture.CaptureScreenshot(Path.Combine(outDir, "rnd-back.png")); yield return new WaitForSecondsRealtime(1f);
		}

		IEnumerator BestiaryScene()
		{
			Func<string> entries = () => Bestiary.Entries.Count + " species: " + string.Join("; ", Bestiary.Entries.Select(kv => kv.Key + " (met " + string.Join("/", kv.Value.Met.ToArray()) + (kv.Value.Camera ? ", camera" : "") + (kv.Value.InPerson ? ", in person" : "") + ")").ToArray());
			Note("  in flight: " + entries());
			holding = false; if (FaunaWorld.Finder.Instance != null) FaunaWorld.Finder.Instance.open = true;   // its window drew once more while the flight was torn down
			ProtoScenarioModule saved = HighLogic.CurrentGame.Updated().scenarios.Find(m => m.moduleName == nameof(FaunaScenario));
			Note("  saved: " + (saved == null ? "no FaunaScenario" : saved.GetData().GetNodes("BESTIARY").Length + " BESTIARY nodes"));
			GamePersistence.SaveGame(HighLogic.CurrentGame, "persistent", HighLogic.SaveFolder, SaveMode.OVERWRITE);   // as the stock "Space Center" button: the space centre loads persistent.sfs
			HighLogic.LoadScene(GameScenes.SPACECENTER);   // FaunaScenario.OnLoad clears and refills the list from the save
			yield return WaitFor(() => HighLogic.LoadedScene == GameScenes.SPACECENTER, 300f, "space center");
			yield return new WaitForSecondsRealtime(5f);
			Note("  at the space centre, from the save: " + entries());
			RnDBuilding rd = FindObjectOfType<RnDBuilding>();
			rd.GetType().GetMethod("OnClicked", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).Invoke(rd, null);
			long openMs = 0;
			yield return WaitFor(() => { var sw = System.Diagnostics.Stopwatch.StartNew(); bool ok = Bestiary.TestOpen(); openMs = sw.ElapsedMilliseconds; return ok; }, 30f, "the Bestiary tab in R&D");
			Note("  R&D open, Bestiary opened from its tab in " + openMs + " ms (models loaded and cards rendered)");
			yield return new WaitForSecondsRealtime(2f);
			UnityEngine.UI.ScrollRect sr = Bestiary.TestScroll();
			Note("  scroll list " + (sr != null ? "found, content " + sr.content.rect.height.ToString("F0", ci) + " px high" : "missing"));
			string dir = Path.Combine(Path.Combine(outDir, "film"), "bestiary");
			Directory.CreateDirectory(dir);
			int fh = 1280 * Screen.height / Screen.width / 2 * 2;
			var rt = new RenderTexture(1280, fh, 0);
			var small = new Texture2D(1280, fh, TextureFormat.RGB24, false);
			Time.captureFramerate = 30;
			for (int f = 0; f < 420; f++)
			{
				if (sr != null) sr.verticalNormalizedPosition = 1f - Mathf.Clamp01((f - 60) / 330f);
				yield return new WaitForEndOfFrame();
				Grab(dir, f, rt, small);
				if (f == 40) ScreenCapture.CaptureScreenshot(Path.Combine(outDir, "bestiary.png"));
			}
			Time.captureFramerate = 0;
			rt.Release(); Destroy(small);
			Note("  film bestiary: 420 frames");
			// a book further on: its pages with some photographed, some met, as pictures (the test's save only)
			foreach (CelestialBody on in FlightGlobals.Bodies.Where(o => FaunaWorld.SpeciesOn(o).Count > 0 && (o.isHomeWorld || o.bodyName == "Laythe")))
			{
				int k = 0; foreach (SpeciesDef sp in FaunaWorld.SpeciesOn(on)) { if (k % 5 == 0) Bestiary.Photographed(sp, k % 2 == 0 ? "Camera" : "InPerson", "Highlands", ""); else if (k % 5 < 3) Bestiary.Met(sp, k % 2 == 0 ? "Grasslands" : "Badlands"); k++; }
				Bestiary.Caught(on, Moment.Hunt); Bestiary.TestPage(on.bodyName); yield return new WaitForSecondsRealtime(1.5f);
				ScreenCapture.CaptureScreenshot(Path.Combine(outDir, "bestiary-" + on.bodyName + ".png")); yield return new WaitForSecondsRealtime(0.5f);
				ScrollRect2(0f); yield return new WaitForSecondsRealtime(0.5f); ScreenCapture.CaptureScreenshot(Path.Combine(outDir, "bestiary-" + on.bodyName + "-end.png")); yield return new WaitForSecondsRealtime(0.5f);
			}
			void ScrollRect2(float to) { UnityEngine.UI.ScrollRect q = Bestiary.TestScroll(); if (q != null) q.verticalNormalizedPosition = to; }
			// every species' card picture and silhouette, 9 to a row, for checking the framing (cards.png)
			List<SpeciesDef> all = FaunaWorld.SpeciesOn(FlightGlobals.GetHomeBody());
			int cols = 9, rows = (all.Count + cols - 1) / cols * 2;
			var sheet = new Texture2D(cols * 160, rows * 110, TextureFormat.RGB24, false);
			for (int i = 0; i < all.Count; i++)
			{
				FaunaWorld.CardPicture(all[i], 160, 110, out Texture2D pic, out Texture2D sil);
				if (pic == null) { Note("  no picture: " + all[i].Name); continue; }
				int x = i % cols * 160, y = (rows - 1 - i / cols * 2) * 110;
				sheet.SetPixels(x, y, 160, 110, pic.GetPixels()); sheet.SetPixels(x, y - 110, 160, 110, sil.GetPixels());
				Destroy(pic); Destroy(sil);
			}
			sheet.Apply();
			File.WriteAllBytes(Path.Combine(outDir, "cards.png"), sheet.EncodeToPNG());
			Note("  cards.png: " + all.Count + " species (" + string.Join(", ", all.Select(sp => sp.Name).ToArray()) + "), picture above its silhouette");
		}

		IEnumerator ViewFilm(string name)
		{
			string dir = Path.Combine(Path.Combine(outDir, "film"), name);
			Directory.CreateDirectory(dir);
			int h = 1280 * Screen.height / Screen.width / 2 * 2, k = 0;
			var rt = new RenderTexture(1280, h, 0);
			var small = new Texture2D(1280, h, TextureFormat.RGB24, false);
			Time.captureFramerate = 30;
			while (filming) { yield return new WaitForEndOfFrame(); Grab(dir, k++, rt, small); }
			Time.captureFramerate = 0;
			rt.Release(); Destroy(small);
			Note("  film " + name + ": " + k + " frames");
		}

		// the nearest GPU school: its numbers with the Kerbal 40 m off; pictures under water (side, close, wide); then the Kerbal swims
		// right above it: fish within 8 m of the Kerbal before and after, and a burst of the school making room
		IEnumerator School(FaunaWorld w, CelestialBody kerbin, Vessel v)
		{
			Note("  school: " + w.TestSchool(v.GetWorldPos3D(), v.GetWorldPos3D(), out Vector3d centre));
			Vector3d up = (centre - kerbin.position).normalized, side = Vector3d.Exclude(up, Vector3d.Cross(up, Vector3d.right)).normalized;
			Vector3d surface = kerbin.GetWorldSurfacePosition(kerbin.GetLatitude(centre), kerbin.GetLongitude(centre), 0);
			Hold(kerbin, kerbin.GetLatitude(surface + side * 40), kerbin.GetLongitude(surface + side * 40), true);
			yield return new WaitForSecondsRealtime(8f);
			Func<Vector3d> school = () => { w.TestSchool(v.GetWorldPos3D(), v.GetWorldPos3D(), out Vector3d c); return c; };
			centre = school();
			surface = kerbin.GetWorldSurfacePosition(kerbin.GetLatitude(centre), kerbin.GetLongitude(centre), 0);
			Note("  school, Kerbal 40 m off: " + w.TestSchool(v.GetWorldPos3D(), surface, out centre));
			yield return Shot("school-side", school, side * 30);
			Note("  school, seen from 30 m: " + w.TestSchool(v.GetWorldPos3D(), surface, out centre));
			yield return Shot("school-close", school, side * 10 + up * 2);
			yield return Shot("school-wide", school, side * 70 + up * 6);
			yield return Shot("school-away", school, -side * 5);   // looking away from it: next to nothing drawn
			Note("  school, camera turned away: " + w.TestSchool(v.GetWorldPos3D(), surface, out centre));
			Hold(kerbin, kerbin.GetLatitude(surface), kerbin.GetLongitude(surface), true);   // the Kerbal right above the school
			yield return Burst("school-scare", school, side * 30 + up * 2, 10, 0.25f);
			Note("  school, Kerbal right above it for 3 s: " + w.TestSchool(v.GetWorldPos3D(), v.GetWorldPos3D(), out centre));
		}

		// predators made hungry at night, watched for 150 s: time spent stalking and chasing, kills (FaunaApi.Eaten), a chase burst
		IEnumerator Hunt(FaunaWorld w, CelestialBody kerbin, Vessel v)
		{
			int kills = 0; string last = "";
			Action<string, string, Vector3d> eaten = (prey, pred, at) => { kills++; last = pred + " took a " + prey; };
			FaunaApi.Eaten += eaten;
			Note("  hunt: " + w.TestMakeHungry() + " predator herds made hungry");
			float stalk = 0, chase = 0, end = Time.realtimeSinceStartup + 150f;
			bool shot = false;
			while (Time.realtimeSinceStartup < end)
			{
				int st = w.TestCount(AnimalState.Stalk), ch = w.TestCount(AnimalState.Chase);
				stalk += st > 0 ? 0.5f : 0; chase += ch > 0 ? 0.5f : 0;
				if (ch > 0 && !shot && w.TestChaser(out Func<Vector3d> at))
				{
					shot = true;
					Vector3d up = (at() - kerbin.position).normalized;
					Vector3d side = Vector3d.Exclude(up, Vector3d.Cross(up, Vector3d.right)).normalized;
					yield return Burst("hunt-chase", at, side * 18 + up * 6, 10, 0.2f);
				}
				yield return new WaitForSecondsRealtime(0.5f);
			}
			FaunaApi.Eaten -= eaten;
			Note("  hunt: over 150 s, stalking " + stalk.ToString("F0", ci) + " s, chasing " + chase.ToString("F0", ci) + " s, kills " + kills + (last != "" ? " (last: " + last + ")" : "") + "; " + w.TestMotion());
		}

		IEnumerator FilmScene(string id, string species, FaunaWorld w, CelestialBody kerbin, Vessel v)
		{
			if (id == "film_hunt" || id.StartsWith("film_hunt:", StringComparison.Ordinal))
			{
				string who = id == "film_hunt" ? null : species;   // film_hunt: any predator; film_hunt:<x>: that one
				SpeciesDef hunter = w.TestSpecies(species);
				Vector3d preyAt = Vector3d.zero; string preyName = null;
				if (who != null)
				{
					// the test puts two of the hunter 40 m from the nearest herd of its prey: a hunt within minutes, not whenever they meet
					double best = double.MaxValue;
					string easy = hunter.Prey.FirstOrDefault(p => w.TestSpecies(p) is SpeciesDef ps && Ecosystem.Hunts(hunter, ps));
					if (easy != null && !w.TestHerdCentre(0, v.GetWorldPos3D(), out _, out _, easy)) { w.TestSpawn(easy, v.GetWorldPos3D() + Vector3d.Exclude((v.GetWorldPos3D() - kerbin.position).normalized, Vector3d.up).normalized * 80, 12, true); yield return new WaitForSecondsRealtime(2f); }   // the world was full of others
					foreach (string p in hunter.Prey)
						if (w.TestSpecies(p) is SpeciesDef ps && Ecosystem.Hunts(hunter, ps) && w.TestHerdCentre(0, v.GetWorldPos3D(), out _, out Vector3d c, p) && (c - v.GetWorldPos3D()).magnitude < best) { best = (c - v.GetWorldPos3D()).magnitude; preyAt = c; preyName = p; }
					if (preyName == null) { Note("  " + id + ": none of its prey (" + string.Join(", ", hunter.Prey) + ") near"); yield break; }
					Vector3d upP = (preyAt - kerbin.position).normalized;
					double off = hunter.Stats.Medium == Medium.Air ? 300 : 40;
					w.TestSpawn(species, preyAt + Vector3d.Exclude(upP, Vector3d.right).normalized * off, 2);
					if (off > 40) w.TestAloft(species);
					Note("  " + id + ": two placed " + off.ToString(ci) + " m from a " + preyName + " herd " + best.ToString("F0", ci) + " m from the craft");
				}
				w.TestMakeHungry();
				float until = Time.realtimeSinceStartup + 240f, from = Time.realtimeSinceStartup, nextLog = from + 30;
				Func<Vector3d> chaser = null;
				while (Time.realtimeSinceStartup < until && !w.TestChaser(out chaser, species: who))
				{
					if (who != null && Time.realtimeSinceStartup > nextLog) { nextLog += 30; Note("    " + (Time.realtimeSinceStartup - from).ToString("F0", ci) + " s: " + w.TestStates(species, preyAt)); }
					yield return new WaitForSecondsRealtime(0.25f);
				}
				if (chaser == null) { Note("  " + id + ": no chase within 240 s; stalking now " + w.TestCount(AnimalState.Stalk) + ", chasing " + w.TestCount(AnimalState.Chase)); yield break; }
				Note("  " + id + ": a chase after " + (Time.realtimeSinceStartup - from).ToString("F0", ci) + " s");
				int kills = 0; string last = "";
				Action<string, string, Vector3d> eaten = (prey, pred, at) => { if (who == null || pred == hunter.Title) { kills++; last = prey; } };   // the predator comes by its title
				FaunaApi.Eaten += eaten;
				Vector3d up0 = (chaser() - kerbin.position).normalized;
				Vector3d side = Vector3d.Exclude(up0, Vector3d.Cross(up0, Vector3d.right)).normalized;
				SpeciesDef sp0 = w.TestSpecies(species);
				// close by its size, and from above (the grass and flowers in front hid it at 3 m): 4 lengths off, looking down
				double back = Math.Max(3, 4 * sp0.Length), high = Math.Max(2.5, Math.Min(4.5, 1.2 * back));
				// the hunter and the nearest animal it hunts both in the frame: aimed between them, as far back as their gap needs
				double apart = 0;
				Func<Vector3d> both = () =>
				{
					Vector3d a = chaser();
					apart = w.TestNearestPrey(sp0, a, out Vector3d q);
					if (apart > 40) { apart = 0; return a; }
					return (a + q) * 0.5;
				};
				both();
				double frame = Math.Max(back, 1.6 * apart);
				yield return Film(id.Replace(':', '-'), both, t => { frame += (Math.Max(back, 1.6 * apart) - frame) * 0.05; return side * frame + up0 * Math.Max(high, 0.45 * frame); }, 45f);
				FaunaApi.Eaten -= eaten;
				Note("  " + id + " after the film: " + w.TestStates(species, chaser()) + "; kills during it " + kills + (last != "" ? " (a " + last + ")" : ""));
				yield break;
			}
			if (!w.TestHerdCentre(0, v.GetWorldPos3D(), out _, out Vector3d centre, species)) { Note("  " + id + ": no " + species + " herd"); yield break; }
			Vector3d up = (centre - kerbin.position).normalized;
			Vector3d sun = Vector3d.Exclude(up, Planetarium.fetch.Sun.position - centre).normalized;
			Hold(kerbin, kerbin.GetLatitude(centre + sun * 120), kerbin.GetLongitude(centre + sun * 120), id == "film_fish" || id == "film_school");
			yield return new WaitForSecondsRealtime(8f);
			w.TestHerdCentre(0, v.GetWorldPos3D(), out _, out centre, species);
			SpeciesDef sp = w.TestSpecies(species);
			Vector3d one = w.TestNearestAnimal(species, centre);
			up = (one - kerbin.position).normalized;
			Func<Vector3d> animal = () => { one = w.TestNearestAnimal(species, one); return one + up * (0.45 * sp.Height); };
			Func<Vector3d> herd = () => { w.TestHerdCentre(0, v.GetWorldPos3D(), out _, out Vector3d c, species); return c + up * 0.8; };
			// the camera on the sun's side, circling slowly (a few degrees a second): light on the animals, the ground moving past
			Func<double, Vector3d> orbit(double dist, double height, double degPerSec) => t => (Vector3d)(Quaternion.AngleAxis((float)(-30 + degPerSec * t), (Vector3)up) * (Vector3)sun) * dist + up * height;
			// every shot follows one animal (a herd's centre is often empty ground); herd shots from further back, the others behind it
			double near = 2.2 * sp.Length + 1.5, eye = Math.Max(1.4, sp.Height + 0.4);
			switch (id)
			{
				case "film_scare":
					yield return Film(id + "-calm", animal, orbit(14, 3, 2), 4f);
					FaunaApi.Threaten(kerbin, one + sun * 30, 150, 30);   // seen from the camera's side: the herd bolts away past the camera
					yield return Film(id, animal, orbit(14, 3, 1), 10f);
					break;
				case "film_fish":
					// a GPU school (the herd's own fish aren't drawn): its centre from 25 m at its depth, circling; else one fish
					if (w.TestSchool(v.GetWorldPos3D(), v.GetWorldPos3D(), out _) != "no GPU school")
					{
						Func<Vector3d> school = Smooth(() => { w.TestSchool(v.GetWorldPos3D(), v.GetWorldPos3D(), out Vector3d c); return c; });
						yield return Film(id, school, orbit(25, 0, 4), 10f);
						yield return Film(id + "-still", school, orbit(30, 0, 0), 10f, true);
					}
					else yield return Film(id, animal, orbit(4, 0.8, 6), 10f);
					break;
				case "film_school":
				{
					// the school wide (45 m, circling slowly) for 20 s: swirling, splitting, joining; then the Kerbal swims in over it
					Func<Vector3d> school = Smooth(() => { w.TestSchool(v.GetWorldPos3D(), v.GetWorldPos3D(), out Vector3d c); return c; });
					yield return Film(id, school, orbit(45, 3, 2), 20f);
					yield return Film(id + "-still", school, orbit(45, 3, 0), 15f, true);
					yield return Film(id + "-close", school, orbit(6, 0, 6), 10f);   // among the fish: the near ones drawn as the lumenfin model, their roll in turns
					// a hungry pack of three clapclaps put 40 m off: the school scatters round them, splits and joins again
					int kills = 0;
					Action<string, string, Vector3d> eaten = (prey, pred, at) => { if (prey == "lumenfin") kills++; };
					FaunaApi.Eaten += eaten;
					Vector3d sc = school();
					Vector3d off = Vector3d.Exclude((sc - kerbin.position).normalized, Vector3d.right).normalized * 15;   // close: its fish the nearest prey (other schools nearby have logic fish too)
					Note("  " + id + ": predators placed " + (w.TestSpawn("clapclap", sc + off, 3) ? "" : "NOT ") + "(3 clapclaps, 15 m off); " + w.TestMakeHungry() + " predator herds made hungry");
					// filmed from the moment the pack is placed (it stalks, charges within seconds, takes a fish): the nearest clapclap from
					// 10 m off its side, its state noted every second of film time; then the school; then where the pack is
					Vector3d p0 = w.TestNearestAnimal("clapclap", school());
					Func<Vector3d> predator = () => { p0 = w.TestNearestAnimal("clapclap", p0); return p0; };
					Vector3d pup = (p0 - kerbin.position).normalized;
					var states = new List<string>();
					Func<double, Vector3d> beside = t =>
					{
						if (states.Count < t) states.Add(((int)t) + " s " + w.TestStates("clapclap", p0) + " " + (p0 - school()).magnitude.ToString("F0", ci) + " m from the school");
						return Vector3d.Exclude(pup, Vector3d.Cross(pup, Vector3d.right)).normalized * 10 + pup * 2;
					};
					yield return Film(id + "-predator", predator, beside, 20f);
					foreach (string line in states) Note("    pack " + line);
					yield return Film(id + "-hunt", school, orbit(40, 3, 3), 15f);
					Vector3d c = school(), pr = w.TestNearestAnimal("clapclap", c);
					Note("    snaps at school fish: " + FaunaWorld.SchoolCatches + " caught (a fish at the jaws), " + FaunaWorld.SchoolMisses + " missed (it had dodged), " + FaunaWorld.SchoolUnseen + " taken by the logic alone (school out of sight)");
					foreach (string m in FaunaWorld.MissInfo) Note("      miss: " + m);
					Note("    pack after the films: nearest clapclap " + (pr - c).magnitude.ToString("F0", ci) + " m from the school centre; " + w.TestStates("clapclap", pr) + "; school: " + w.TestSchool(v.GetWorldPos3D(), pr, out _));
					FaunaApi.Eaten -= eaten;
					Note("  " + id + ": after 40 s with the pack, " + kills + " lumenfin taken; " + w.TestSchool(v.GetWorldPos3D(), v.GetWorldPos3D(), out _));
					Vector3d c0 = school();
					Hold(kerbin, kerbin.GetLatitude(c0), kerbin.GetLongitude(c0), true);
					yield return Film(id + "-scare", school, orbit(30, 3, 2), 10f);
					Note("  " + id + ": " + w.TestSchool(v.GetWorldPos3D(), v.GetWorldPos3D(), out _));
					break;
				}
				case "film_gloamer": yield return Film(id, animal, orbit(near, 1.6, 5), 8f); break;
				case "film_flock":
				{
					// the GPU flock: on the ground (sent down first if it is up), the craft moved in next to it (up it goes), in the air,
					// sent down again with the craft 150 m off (the landing filmed from a fixed camera at its patch)
					Func<Vector3d> flock = Smooth(() => { w.TestFlock(v.GetWorldPos3D(), out Vector3d c, out _); return c; });
					string st = w.TestFlock(v.GetWorldPos3D(), out _, out Vector3d patch);
					Note("    " + st);
					if (st == "no GPU flock") break;
					if (!st.Contains(": Landed"))
					{
						w.TestFlock(v.GetWorldPos3D(), out _, out patch, true);
						yield return Film(id + "-landing0", () => patch, orbit(30, 6, 0), 20f, true);
						Note("    " + w.TestFlock(v.GetWorldPos3D(), out _, out patch));
					}
					yield return Film(id + "-ground", () => patch, orbit(9, 1.5, 3), 8f);
					yield return Film(id + "-ground-close", () => patch, orbit(4, 2.5, 4), 6f);   // eye 2.5 m: over the dry grass
					Note("    on the ground: " + w.TestFlock(v.GetWorldPos3D(), out _, out patch));
					Vector3d upP = (patch - kerbin.position).normalized, sunP = Vector3d.Exclude(upP, Planetarium.fetch.Sun.position - patch).normalized;
					Vector3d near0 = patch + sunP * 25;
					Hold(kerbin, kerbin.GetLatitude(near0), kerbin.GetLongitude(near0), false);   // the craft 25 m from the patch's centre
					yield return Film(id + "-takeoff", () => patch, orbit(28, 3, 0), 8f, true);
					Note("    the craft 25 m off: " + w.TestFlock(v.GetWorldPos3D(), out _, out patch));
					yield return Film(id + "-flying", flock, orbit(40, 6, 4), 15f);
					Note("    flying: " + w.TestFlock(v.GetWorldPos3D(), out _, out patch));
					Vector3d away = patch + sunP * 150;
					Hold(kerbin, kerbin.GetLatitude(away), kerbin.GetLongitude(away), false);
					yield return new WaitForSecondsRealtime(3f);
					w.TestFlock(v.GetWorldPos3D(), out _, out patch, true);
					Note("    sent down: " + w.TestFlock(v.GetWorldPos3D(), out _, out patch));
					yield return Film(id + "-landing", () => patch, orbit(30, 5, 0), 20f, true);
					Note("    after landing: " + w.TestFlock(v.GetWorldPos3D(), out _, out patch));
					yield return Film(id + "-landed", () => patch, orbit(7, 1.2, 3), 6f);
					break;
				}
				case "film_perch":
				{
					// the GPU flock sent down into the wood round it (a few birds to a tree), then the craft flies over the trees at 20 m and
					// 60 m/s: every tree empties, and the birds from all of them join up into one flock
					Func<Vector3d> flock = Smooth(() => { w.TestFlock(v.GetWorldPos3D(), out Vector3d c, out _); return c; });
					string st = w.TestFlock(v.GetWorldPos3D(), out _, out Vector3d patch);
					Note("    " + st);
					if (st == "no GPU flock") break;
					if (st.Contains(": Landed")) { Vector3d off = patch + sun * 150; Hold(kerbin, kerbin.GetLatitude(patch + sun * 20), kerbin.GetLongitude(patch + sun * 20), false); yield return new WaitForSecondsRealtime(6f); Hold(kerbin, kerbin.GetLatitude(off), kerbin.GetLongitude(off), false); yield return new WaitForSecondsRealtime(20f); }   // scared up first
					w.TestFlock(v.GetWorldPos3D(), out _, out patch, true);
					Note("    sent down: " + w.TestFlock(v.GetWorldPos3D(), out _, out patch));
					Vector3d upP = (patch - kerbin.position).normalized;
					yield return Film(id + "-landing", () => patch + upP * 8, orbit(80, 40, 0), 20f, true);   // the camera above the crowns (from 18 m up it was inside them)
					Note("    after landing: " + w.TestFlock(v.GetWorldPos3D(), out _, out patch));
					yield return Film(id + "-perched", () => w.TestPerchedBird(patch), orbit(6, 1, 6), 8f);
					// the fly-by: from 400 m off across the wood's centre, filmed from the side
					Vector3d across = Vector3d.Cross(upP, sun).normalized, from = patch - across * 400, to = patch + across * 400;
					// the 800 m pass would cross KSP's 500 m floating-origin threshold: the shift put two frames of the film in the wrong place
					float originSqr = FloatingOrigin.fetch.thresholdSqr;
					FloatingOrigin.fetch.thresholdSqr = 2000f * 2000f;
					StartCoroutine(FlyBy(kerbin, from, to, 800 / 60.0, 20));
					foreach (float at in new[] { 4f, 6f, 8f, 10f, 13f }) StartCoroutine(NoteLater(at, () => "    " + at.ToString("F0", ci) + " s into the fly-by: " + w.TestFlock(v.GetWorldPos3D(), out _, out _)));
					yield return Film(id + "-flyby", () => patch + upP * 10, orbit(100, 40, 0), 14f, true);
					yield return Film(id + "-regroup", flock, orbit(70, -20, 4), 12f);   // from under the flock: it against the sky, the crowns below it
					FloatingOrigin.fetch.thresholdSqr = originSqr;
					Note("    after: " + w.TestFlock(v.GetWorldPos3D(), out _, out patch));
					break;
				}
				case "film_dunewing": case "film_plumebeak": case "film_gyrewing": case "film_sailcrest": case "film_emberkite": case "film_duskvane":
				{
					// a big bird: on the ground (or as it is), then scared from the camera's side: take-off, and its flight followed
					double back = Math.Max(near * 1.5, 6 * sp.Length); eye = Math.Max(eye, 2.5);   // over the dry grass
					shake = species;
					yield return Film(id + "-ground", animal, orbit(back, eye, 3), 6f);
					Note("    " + w.TestJitterReport());
					Note("    " + w.TestTrace(species, one));
					FaunaApi.Threaten(kerbin, one + sun * 30, 150, 30);
					yield return Film(id + "-takeoff", animal, orbit(back * 1.5, eye, 2), 8f);
					Note("    " + w.TestJitterReport());
					Note("    " + w.TestTrace(species, one));
					yield return Film(id + "-flight", animal, orbit(back * 2, 2, 6), 12f);
					// and from beside it, level with it: its posture in flight is only seen so
					Vector3d last = animal(), beside = sun * back;
					yield return Film(id + "-side", animal, t => { Vector3d way = Vector3d.Exclude(up, one + up * (0.45 * sp.Height) - last); last = one + up * (0.45 * sp.Height); if (way.magnitude > 0.02 && way.magnitude < 5) beside = Vector3d.Lerp(beside, Vector3d.Cross(up, way).normalized * Math.Max(1.6 * sp.Width, 3 * sp.Length), 0.1); return beside; }, 8f);
					Note("    " + w.TestJitterReport()); shake = null;
					Note("    " + w.TestTrace(species, one));
					break;
				}
				case "film_strider": case "film_filin":
					yield return Film(id + "-herd", animal, orbit(14, 3, 3), 7f);
					yield return Film(id, animal, orbit(near, eye, 5), 8f);
					yield return Film(id + "-still", animal, orbit(9, eye, 0), 6f, true);   // fixed camera: it walks past
					break;
				default:
					if (id.StartsWith("film_night:", StringComparison.Ordinal))
					{
						// wide from 80 m (the far animals lie too, no glowing specks), then close (lain down, held, no head bob)
						for (int k = 0; k <= 4; k++)   // bedding down: every 30 s for 2 min, then filmed
						{
							Note("    " + species + " at night, " + (k * 30) + " s: " + w.TestStates(species, centre));
							if (k < 4) yield return new WaitForSecondsRealtime(30f);
						}
						yield return Film(id.Replace(':', '-') + "-wide", herd, orbit(80, 12, 2), 10f);
						yield return Film(id.Replace(':', '-') + "-close", animal, orbit(near, eye, 3), 12f);
						Note("    " + species + " at night, after the films: " + w.TestStates(species, one));
						break;
					}
					if (id.StartsWith("film_walk:", StringComparison.Ordinal))
					{
						if (w.TestChaser(out Func<Vector3d> walker, AnimalState.Walk, species: species)) one = walker();
						shake = species;
						yield return Film(id.Replace(':', '-'), animal, orbit(near, Math.Max(eye, Math.Min(0.8 * near, 3)), 4), 10f);   // small ones from higher: down into the grass
						Note("    " + species + " walking: " + w.TestJitterReport()); shake = null;
						IEnumerator Measure() { for (int k = 0; k < 8; k++) { yield return new WaitForSecondsRealtime(3f); yield return new WaitForEndOfFrame(); Note("    " + w.TestFeet(species, one)); } }
						StartCoroutine(Measure()); lowest = 0.15; yield return Film(id.Replace(':', '-') + "-low", animal, orbit(2.2 * sp.Length + 0.5, 0.02 - 0.5 * sp.Height + 0.25 * sp.Height, 4), 8f); lowest = 1;   // from the ground: do the feet stand on it?
						break;
					}
					if (id.StartsWith("film_swarm:", StringComparison.Ordinal))
					{
						w.TestSpawn(species, v.GetWorldPos3D() + sun * 150, 5); yield return new WaitForSecondsRealtime(4f);   // one close by
						string f = id.Replace(':', '-'), what = w.TestSwarmOf(species, out _, out _); Note("    " + what);
						if (what == "no swarm") break;
						Func<Vector3d> mid = Smooth(() => { w.TestSwarmOf(species, out Vector3d c, out _); return c; });
						if (w.TestSpecies(species).Stats.Medium == Medium.Water) { yield return Film(f, mid, orbit(20, 0, 4), 10f); yield return Film(f + "-close", mid, orbit(5, 0, 6), 8f); Note("    " + w.TestSwarmOf(species, out _, out _)); break; }
						w.TestSwarmOf(species, out _, out Vector3d patch, 1); yield return Film(f + "-landing", () => patch, orbit(25, 5, 0), 20f, true);
						Note("    " + w.TestSwarmOf(species, out _, out patch)); yield return Film(f + "-ground", () => patch, orbit(4, 1.5, 3), 8f);
						w.TestSwarmOf(species, out _, out patch, 2); yield return Film(f + "-rising", () => patch, orbit(25, 3, 0), 6f, true); yield return Film(f + "-flying", mid, orbit(30, 4, 4), 12f);
						Note("    " + w.TestSwarmOf(species, out _, out _)); break;
					}
					yield return Film(id, animal, orbit(near, eye, 5), 8f); break;
			}
		}

		// a roost of 4000 flitters (TestRoost) let down into the wood by KSC, the craft 350 m off (out of the landing patch's reach) on the sun's side: the swarm pouring
		// into the crowns; the birds sitting, now and then one hopping to another tree; then the craft creeping in at 6 m/s: the few in its
		// reach go first, the alarm runs through the wood and the whole roost rises; the swarm from under it, then from above with its shadow
		IEnumerator RoostFilm(string id, FaunaWorld w, CelestialBody body, Vessel v)
		{
			Func<Vector3d> fixedAt(Vector3d p) { Vector3 l = body.transform.InverseTransformPoint(p); return () => body.transform.TransformPoint(l); }
			Vector3d wood0 = v.GetWorldPos3D(), up = (wood0 - body.position).normalized;
			Func<Vector3d> wood = fixedAt(wood0);
			Vector3d sun = Vector3d.Exclude(up, Planetarium.fetch.Sun.position - wood0).normalized, across = Vector3d.Cross(up, sun).normalized;
			float originSqr = FloatingOrigin.fetch.thresholdSqr;
			FloatingOrigin.fetch.thresholdSqr = 2000f * 2000f;   // no origin shift while the craft moves (a shifted frame lands in the wrong place)
			Func<Vector3d> craftAt = fixedAt(wood0 + sun * 350);
			Hold(body, body.GetLatitude(craftAt()), body.GetLongitude(craftAt()), false);
			yield return new WaitForSecondsRealtime(4f);   // Parallax's tree colliders round the craft's new spot
			Note("  " + w.TestRoost("flitter", wood(), 4000));
			yield return new WaitForSecondsRealtime(3f);
			w.TestFlock(wood(), out _, out Vector3d patch0, true);
			Note("    sent down: " + w.TestFlock(wood(), out _, out patch0));
			Func<Vector3d> patch = fixedAt(patch0);
			Func<Vector3d> flock = Smooth(() => { w.TestFlock(patch(), out Vector3d c, out _); return c; });
			yield return Film(id + "-arrive", flock, t => sun * 120 + across * 40 + up * 10, 25f);   // from far off at about its height: the swarm against the sky, then down into the crowns
			for (int k = 0; k < 40 && !w.TestFlock(patch(), out _, out _).Contains(": Landed"); k++) yield return new WaitForSeconds(1f);
			Note("    settled: " + w.TestFlock(patch(), out _, out _, false, 600));   // kept down for the craft (its own time to go is 30-90 s)
			// birds on a crown (a 0.4 m bird, olive on the bark: close up or it is a leaf): 6 m off, then 2.5 m off another
			Func<Vector3d> sitter = fixedAt(w.TestPerchedBird(patch() + sun * 40 + up * 40));   // high on a crown at the wood's sunny edge: in view, not under the leaves
			yield return Film(id + "-roost", sitter, t => sun * 5 + across * 2 + up * 2, 12f, true);
			Func<Vector3d> close = fixedAt(w.TestPerchedBird(patch() - sun * 30 + up * 40));
			yield return Film(id + "-roost-close", close, t => sun * 2.2 + across * 0.8 + up * 0.9, 10f, true);
			Note("    after the roost shots: " + w.TestFlock(patch(), out _, out _));
			// the craft in at 6 m/s, 2 m over the ground, from 350 m off to the patch's centre; the wood filmed from its side and above, all of it in view
			StartCoroutine(FlyBy(body, craftAt(), patch(), (craftAt() - patch()).magnitude / 6.0, 2));
			foreach (float at in new[] { 20f, 30f, 35f, 40f, 45f, 50f, 55f }) StartCoroutine(NoteLater(at, () => "    " + at.ToString("F0", ci) + " s into the approach: " + w.TestFlock(patch(), out _, out _)));
			yield return Film(id + "-flush", () => patch() + up * 32, t => (sun * 0.5 + across * 0.87) * 170 + up * 6, 58f, true);   // at the treetops: crowns below, sky above, the birds rising into it
			yield return Film(id + "-rise", flock, t => (Vector3d)(Quaternion.AngleAxis((float)(3 * t), (Vector3)up) * (Vector3)sun) * 150 - up * 10, 15f);
			yield return Film(id + "-shadow", flock, t => sun * 80 + across * 25 + up * 45, 12f);   // from the sun's side, a little above: the swarm with its shadow on the ground beyond it
			Note("    after: " + w.TestFlock(patch(), out _, out _));
			FloatingOrigin.fetch.thresholdSqr = originSqr;
		}

		// the lone dark model at a flock's centre (KSP 2026-12-07): the centre of a 4000-bird roost in the air filmed from 60 m with
		// the flock's shadow draws off in turn, and what is drawn within 40 m of it named
		// the save's settings page (FaunaParams): off empties the scene, on brings the herds back; also after KSP swaps in a new
		// parameter set (what closing the Difficulty Options in flight does)
		// the field-science camera parts as KSP loaded them, each rendered alone (front, back, head panned 60 and tilted 25 degrees up)
		// into parts.png, numbers into the summary; the Unkerbal Things parts check (EntityTracker.TestParts.cs), shortened
		IEnumerator PartsShow()
		{
			const int T = 512;
			string[] names = { "kfFieldCamera", "kfHDCamera" };
			Vector3 stage = new Vector3(0f, 9000f, 0f);
			var cam = new GameObject("KF parts camera").AddComponent<Camera>();
			cam.enabled = false; cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = new Color(0.20f, 0.22f, 0.25f); cam.fieldOfView = 30f; cam.cullingMask = 1;
			var key = new GameObject("KF parts light").AddComponent<Light>();
			key.type = LightType.Directional; key.intensity = 1.1f; key.cullingMask = 1;
			var rt = new RenderTexture(T, T, 24);
			var sheet = new Texture2D(names.Length * T, 3 * T, TextureFormat.RGB24, false);
			for (int p = 0; p < names.Length; p++)
			{
				AvailablePart ap = PartLoader.getPartInfoByName(names[p]);
				Transform src = ap?.partPrefab?.transform.Find("model");
				if (src == null) { Note("  " + names[p] + ": NOT LOADED"); continue; }
				GameObject go = Instantiate(src.gameObject, stage, Quaternion.identity);
				foreach (Transform t in go.GetComponentsInChildren<Transform>(true)) { t.gameObject.layer = 0; t.gameObject.SetActive(true); }
				yield return null;
				Renderer[] rs = go.GetComponentsInChildren<Renderer>(true);
				Bounds b = rs[0].bounds;
				foreach (Renderer r in rs) b.Encapsulate(r.bounds);
				Note("  " + names[p] + ": " + ap.partPrefab.mass.ToString("F3", ci) + " t, srfAttach " + ap.partPrefab.attachRules.srfAttach + ", size " + (b.size * 100).ToString("F0") + " cm, lowest z " + (b.min.z - stage.z).ToString("F3", ci)
					+ ", " + string.Join(", ", rs.Select(r => r.name + " " + (r.sharedMaterial?.shader?.name ?? "none") + " " + (r.sharedMaterial?.mainTexture?.name ?? "NO TEXTURE")).ToArray())
					+ ", colliders " + go.GetComponentsInChildren<Collider>(true).Length);
				Transform pan = go.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == "pan"), tilt = go.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == "tilt");
				float dist = b.extents.magnitude / Mathf.Tan(15f * Mathf.Deg2Rad) * 1.15f;
				Vector3[] dirs = { new Vector3(0.6f, 0.45f, 1f), new Vector3(-0.7f, 0.4f, -1f), new Vector3(0.6f, 0.45f, 1f) };
				for (int view = 0; view < 3; view++)
				{
					if (view == 2 && pan != null && tilt != null)
					{
						// the head as the camera module will turn it: pan about the part's up (Unity y) at the pan pivot, tilt about the head's x
						Quaternion q = Quaternion.AngleAxis(60f, Vector3.up);
						pan.localRotation = q * pan.localRotation;
						tilt.localPosition = pan.localPosition + q * (tilt.localPosition - pan.localPosition);
						tilt.localRotation = q * Quaternion.AngleAxis(-25f, Vector3.right) * tilt.localRotation;
						yield return null;
					}
					Vector3 d = dirs[view].normalized;
					cam.transform.position = b.center + d * dist; cam.transform.LookAt(b.center, Vector3.up);
					cam.nearClipPlane = dist * 0.02f; cam.farClipPlane = dist * 6f;
					key.transform.rotation = Quaternion.LookRotation(cam.transform.forward + cam.transform.right * 0.5f - cam.transform.up * 0.6f);
					cam.targetTexture = rt; cam.Render();
					RenderTexture.active = rt;
					sheet.ReadPixels(new Rect(0, 0, T, T), p * T, (2 - view) * T);
					RenderTexture.active = null; cam.targetTexture = null;
				}
				Destroy(go);
				yield return null;
			}
			File.WriteAllBytes(Path.Combine(outDir, "parts.png"), sheet.EncodeToPNG());
			Destroy(cam.gameObject); Destroy(key.gameObject); rt.Release();
		}

		IEnumerator SettingsPage(FaunaWorld w, Vessel v)
		{
			var p = HighLogic.CurrentGame.Parameters.CustomParams<FaunaParams>();
			int Herds() => w.TestHerds(v.GetWorldPos3D()).Count(l => l.Contains(" alive ("));   // its last lines are ground checks, not herds
			int before = Herds();
			p.enabled = false;
			yield return new WaitForSecondsRealtime(2f);
			int off = Herds();
			var saved = new ConfigNode(); HighLogic.CurrentGame.Parameters.Save(saved);
			var copy = new GameParameters(saved);
			copy.CustomParams<FaunaParams>().enabled = true;
			HighLogic.CurrentGame.Parameters = copy;
			yield return new WaitForSecondsRealtime(3f);
			Note("  settings page: " + before + " herds, switched off " + off + ", on again (new parameter set) " + Herds());
		}

		IEnumerator DiagStray(string id, FaunaWorld w, CelestialBody body, Vessel v)
		{
			Vector3d wood = v.GetWorldPos3D(), up = (wood - body.position).normalized;
			Vector3d sun = Vector3d.Exclude(up, Planetarium.fetch.Sun.position - wood).normalized;
			Hold(body, body.GetLatitude(wood + sun * 350), body.GetLongitude(wood + sun * 350), false);
			yield return new WaitForSecondsRealtime(4f);
			Note("  " + w.TestRoost("flitter", wood, 4000));
			yield return new WaitForSecondsRealtime(8f);
			Func<Vector3d> flock = Smooth(() => { w.TestFlock(wood, out Vector3d c, out _); return c; });
			string[] names = { "both", "nosharp", "nosoft", "none" };
			for (int k = 0; k < 4; k++)
			{
				FaunaWorld.TestShadows(k % 2 == 0, k < 2);
				yield return Film(id + "-" + names[k], flock, t => sun * 60 - up * 5, 2f);
				Note("    " + names[k] + ": " + w.TestStray(flock()));
			}
			FaunaWorld.TestShadows(true, true);
		}

		// a migration (FaunaWorld.Migration.cs) sent past the craft, its first flock 350 m off, its track 150 m to one side: filmed from
		// the ground by the craft as the first flock passes, then from 120 m up as the second comes. Then the craft 4 km off (every
		// flock a point again) and back (flocks again)
		IEnumerator MigrationFilm(string id, string species, FaunaWorld w, CelestialBody body, Vessel v)
		{
			Note("  " + w.TestMigrate(species, v.GetWorldPos3D(), 350, 150));
			yield return new WaitForSecondsRealtime(3f);
			Note("    " + w.TestSwarm(v.GetWorldPos3D(), false));
			yield return Time2(id, "swarm");
			Note("    " + w.TestSwarm(v.GetWorldPos3D(), true));
			Vector3d craft = v.GetWorldPos3D(), up = (craft - body.position).normalized, aim = craft;
			Func<Vector3d> fixedAt(Vector3d p) { Vector3 l = body.transform.InverseTransformPoint(p); return () => body.transform.TransformPoint(l); }
			Func<Vector3d> eye = fixedAt(craft + up * 2), high = fixedAt(craft + up * 120);
			Func<Vector3d> first = Smooth(() => w.TestSwarmFlock(0, v.GetWorldPos3D())), second = Smooth(() => w.TestSwarmFlock(1, v.GetWorldPos3D()));
			var subs = new List<FaunaWorld.Subject>(); w.Subjects(v.GetWorldPos3D(), 2500, subs); int marked = subs.Count(s => s.moment == Moment.Migration);
			Note("  " + (marked > 0 ? "ok" : "WRONG") + ": migrating flocks a photo can catch: " + marked);
			yield return Film(id + "-pass", () => aim = first(), t => eye() - aim, 40f);
			Note("    " + w.TestSwarm(v.GetWorldPos3D(), true));
			yield return Film(id + "-high", () => aim = second(), t => high() - aim, 30f);
			Note("    " + w.TestSwarm(v.GetWorldPos3D(), true));
			double lat = body.GetLatitude(craft), lon = body.GetLongitude(craft);
			Vector3d away = craft + Vector3d.Exclude(up, Vector3d.right).normalized * 4000;
			Hold(body, body.GetLatitude(away), body.GetLongitude(away), false);
			yield return new WaitForSecondsRealtime(8f);
			Note("    the craft 4 km off: " + w.TestSwarm(v.GetWorldPos3D(), false));
			Hold(body, lat, lon, false);
			yield return new WaitForSecondsRealtime(8f);
			Note("    back: " + w.TestSwarm(v.GetWorldPos3D(), false));
		}

		// a target followed smoothly (about a quarter second behind): the school's centre only changes when the school steps (25 Hz)
		static Func<Vector3d> Smooth(Func<Vector3d> f)
		{
			CelestialBody body = FlightGlobals.currentMainBody;
			Vector3 cur = body.transform.InverseTransformPoint(f());
			return () => { cur = Vector3.Lerp(cur, body.transform.InverseTransformPoint(f()), 0.12f); return body.transform.TransformPoint(cur); };
		}

		string shake;   // a species: Film logs its nearest near model's shake every frame (TestJitter)

		// what a huge swarm costs a picture (no limit on the frame rate), its birds drawn with the levels before 1.2.0 (the full model down to 8.7 px of
		// wingspan), with those of now, and not at all; and a film of each
		IEnumerator SwarmCostScene()
		{
			Note("== swarmcost"); FaunaWorld w = FaunaWorld.Instance; CelestialBody b = FlightGlobals.GetHomeBody();
			if (!Find(w, b, w.TestSpecies("flitter"), b.GetLongitude(Planetarium.fetch.Sun.position) - 30, out double lat, out double lon)) { Note("  WRONG: no spot"); yield break; }
			Hold(b, lat, lon, false); FaunaWorld.TestCraftVelocity = Vector3d.zero; yield return Settle(w, 8f);
			Vector3d Pod() => FlightGlobals.ActiveVessel.GetWorldPos3D(); Vector3d Up(Vector3d q) => (q - b.position).normalized;
			foreach (int n in new[] { 16000, 65536 })
			{
				Note("  " + w.TestRoost("flitter", Pod() + Up(Pod()) * 30, n)); BirdFlock f = w.TestSwarmBirds; if (f == null) { Note("  WRONG: no GPU flock"); yield break; }
				float[] now = f.ModelPixels, was = { 8.7f, 6f }; f.ModeLeft = 1000; yield return new WaitForSeconds(12f);
				Vector3d Mid() => w.TestSwarmFlock(0, Pod()); Vector3d side = Vector3d.Exclude(Up(Pod()), Planetarium.fetch.Sun.position - Pod()).normalized; Func<double, Vector3d> eye = t => side * 60 - Up(Pod()) * 12;
				var ms = new Dictionary<string, double>();
				IEnumerator Time_(string what)
				{
					FlightCamera.fetch.DeactivateUpdate(); Transform parent = FlightCamera.fetch.transform.parent; FlightCamera.fetch.transform.parent = null; int limit = Application.targetFrameRate, sync = QualitySettings.vSyncCount; Application.targetFrameRate = -1; QualitySettings.vSyncCount = 0;
					var took = new List<double>(); for (int k = 0; k < 150; k++) { Aim(Mid(), eye(0)); yield return null; if (k >= 30) took.Add(Time.unscaledDeltaTime * 1000); }
					Application.targetFrameRate = limit; QualitySettings.vSyncCount = sync; FlightCamera.fetch.transform.parent = parent; FlightCamera.fetch.ActivateUpdate(); took.Sort(); ms[what + ms.Count] = took[took.Count / 2];
				}
				for (int turn = 0; turn < 2; turn++) { f.ModelPixels = was; yield return Time_("was"); if (turn == 0) Note("    before: drew " + string.Join(" + ", f.DrawnNow())); f.ModelPixels = now; yield return Time_("now"); if (turn == 0) Note("    now: drew " + string.Join(" + ", f.DrawnNow())); w.TestSwarmsHidden = true; yield return Time_("none"); w.TestSwarmsHidden = false; }
				double Of(string what) => ms.Where(m => m.Key.StartsWith(what, StringComparison.Ordinal)).Min(m => m.Value);
				Note("  " + n + " birds, ms a picture: without them " + Of("none").ToString("F2", ci) + ", before " + Of("was").ToString("F2", ci) + ", now " + Of("now").ToString("F2", ci) + "; the swarm " + (Of("was") - Of("none")).ToString("F2", ci) + " -> " + (Of("now") - Of("none")).ToString("F2", ci));
				f.ModelPixels = was; yield return Film("swarm-" + n + "-before", Mid, eye, 5f, false, 50f); f.ModelPixels = now; yield return Film("swarm-" + n + "-now", Mid, eye, 5f, false, 50f);
			}
			w.TestNoSwarms();
		}

		// frames at a fixed 30 fps game step (Time.captureFramerate: the world advances 1/30 s per frame however long saving takes),
		// 1280 px wide JPEGs into outDir/film/<name>/, the UI hidden, the camera placed by hand each frame.
		// still: the camera stays where it starts (held in the planet's frame), looking at where the target was: nothing the camera
		// does can show up as jitter of the animals
		IEnumerator Film(string name, Func<Vector3d> at, Func<double, Vector3d> camOffset, float seconds, bool still = false, float lens = 35f)
		{
			CelestialBody body = FlightGlobals.currentMainBody;
			Vector3 lookLocal = body.transform.InverseTransformPoint(at()), camLocal = body.transform.InverseTransformPoint(at() + camOffset(0));
			if (still)
			{
				at = () => body.transform.TransformPoint(lookLocal);
				camOffset = t => body.transform.TransformPoint(camLocal) - body.transform.TransformPoint(lookLocal);
			}
			string dir = Path.Combine(Path.Combine(outDir, "film"), name);
			Directory.CreateDirectory(dir);
			FlightCamera.fetch.DeactivateUpdate();
			// KSP hangs the camera under the active vessel: a moving craft (the fly-by) would drag it between Aim and the render
			Transform camParent = FlightCamera.fetch.transform.parent;
			FlightCamera.fetch.transform.parent = null;
			float fov = FlightCamera.fetch.FieldOfView;
			FlightCamera.fetch.SetFoV(lens);   // a longer lens than KSP's 60 degrees: the animal fills more of the frame
			GameEvents.onHideUI.Fire();
			for (int i = 0; i < 30; i++) { Aim(at(), camOffset(0)); yield return null; }   // settle: streaming, the UI gone
			int h = 1280 * Screen.height / Screen.width / 2 * 2;
			var rt = new RenderTexture(1280, h, 0);
			var small = new Texture2D(1280, h, TextureFormat.RGB24, false);
			Time.captureFramerate = 30;
			int frames = (int)(seconds * 30);
			for (int k = 0; k < frames; k++)
			{
				Aim(at(), camOffset(k / 30.0));
				yield return new WaitForEndOfFrame();
				if (shake != null) FaunaWorld.Instance?.TestJitter(shake, at());
				Grab(dir, k, rt, small);
			}
			Time.captureFramerate = 0;
			FlightCamera.fetch.SetFoV(fov);
			rt.Release(); Destroy(small);
			GameEvents.onShowUI.Fire();
			FlightCamera.fetch.transform.parent = camParent;
			FlightCamera.fetch.ActivateUpdate();
			Note("  film " + name + ": " + frames + " frames");
		}

		// the screen as drawn (IMGUI included) scaled to 1280 px, as dir/<k>.jpg; call after WaitForEndOfFrame
		void Grab(string dir, int k, RenderTexture rt, Texture2D small)
		{
			Texture2D full = ScreenCapture.CaptureScreenshotAsTexture();
			RenderTexture prev = RenderTexture.active;   // before the Blit: it makes rt the active target
			Graphics.Blit(full, rt);
			RenderTexture.active = rt;
			small.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
			RenderTexture.active = prev;
			Destroy(full);
			File.WriteAllBytes(Path.Combine(dir, k.ToString("0000") + ".jpg"), small.EncodeToJPG(92));
		}

		// the Kerbal 1 pod alone with both wildlife cameras radially on its sides: the field camera at +X, the HD camera at -X,
		// each looking out (part +Z) with the pod's up as its up. Written to outDir/photo.craft
		string PhotoCraft(string stock)
		{
			ConfigNode src = ConfigNode.Load(stock), ship = new ConfigNode();
			foreach (ConfigNode.Value val in src.values) ship.AddValue(val.name, val.value);
			ConfigNode pod = src.GetNodes("PART")[0].CreateCopy();
			pod.RemoveValues("link"); pod.RemoveValues("attN");
			string podId = pod.GetValue("part");
			ship.AddNode(pod);
			foreach (int side in new[] { 1, -1 })
			{
				string name = side > 0 ? "kfFieldCamera_1" : "kfHDCamera_2";
				pod.AddValue("link", name);
				var p = new ConfigNode("PART");
				p.AddValue("part", name);
				p.AddValue("partName", "Part");
				p.AddValue("pos", (side * 0.55f).ToString(ci) + ",14.85,0");
				p.AddValue("attPos", "0,0,0"); p.AddValue("attPos0", (side * 0.55f).ToString(ci) + ",-0.15,0");
				string rot = "0," + (side * 0.7071068f).ToString(ci) + ",0,0.7071068";   // +Z out along +X or -X
				p.AddValue("rot", rot); p.AddValue("attRot", "0,0,0,1"); p.AddValue("attRot0", rot);
				p.AddValue("mir", "1,1,1"); p.AddValue("symMethod", "Radial");
				foreach (string k in new[] { "istg", "sidx", "sqor", "sepI" }) p.AddValue(k, "-1");
				p.AddValue("dstg", "0"); p.AddValue("resPri", "0");
				p.AddValue("attm", "1"); p.AddValue("srfN", "srfAttach," + podId);
				ship.AddNode(p);
			}
			string path = Path.Combine(outDir, "photo.craft");
			ship.Save(path);
			return path;
		}

		// at least `min` s for the terrain to build, then until the herds near the craft stop appearing (3 s unchanged, 40 s at most)
		IEnumerator Settle(FaunaWorld w, float min)
		{
			yield return new WaitForSecondsRealtime(min);
			int last = -1; float since = 0f, end = Time.realtimeSinceStartup + 40f;
			while (since < 3f && Time.realtimeSinceStartup < end)
			{
				int n = w.TestHerds(FlightGlobals.ActiveVessel.GetWorldPos3D()).Count;
				if (n != last) { last = n; since = 0f; }
				yield return new WaitForSecondsRealtime(0.5f);
				since += 0.5f;
			}
		}

		bool Find(FaunaWorld w, CelestialBody b, SpeciesDef sp, double lonCentre, out double lat, out double lon, double minLat = 0, Func<double, double, bool> also = null)
		{
			// nearest to the wanted longitude first, low latitudes first
			for (double dlon = 0; dlon <= 180; dlon += 0.5)   // far off the wanted hour only if nothing nearer
				foreach (double sgn in new[] { 1.0, -1.0 })
					for (double la = minLat; la <= 80; la += 0.5)   // up to the tundra and ice
						foreach (double ls in new[] { 1.0, -1.0 })
						{
							lat = la * ls; lon = lonCentre + dlon * sgn;
							if (w.TestDensity(sp, b, lat, lon) > 0 && w.TestDensity(sp, b, lat + 0.02, lon) > 0 && w.TestDensity(sp, b, lat, lon + 0.02) > 0 && (also == null || also(lat, lon))) return true;
						}
			lat = lon = 0;
			return false;
		}

		void Hold(CelestialBody b, double lat, double lon, bool water, double above = 1.5)
		{
			holdLat = lat; holdLon = lon; holdSplashed = water;
			holdAlt = water ? 0 : b.TerrainAltitude(lat, lon, true) + above;
			holding = true;
		}

		// the craft moved along a straight line from `from` to `to` (world, now) at a height over the ground, in `seconds` (game time)
		IEnumerator FlyBy(CelestialBody b, Vector3d from, Vector3d to, double seconds, double height)
		{
			double la0 = b.GetLatitude(from), lo0 = b.GetLongitude(from), la1 = b.GetLatitude(to), lo1 = b.GetLongitude(to);
			for (float t = 0; t <= seconds; t += Time.deltaTime) { double u = t / seconds; Hold(b, la0 + (la1 - la0) * u, lo0 + (lo1 - lo0) * u, false, height); yield return null; }
		}
		IEnumerator NoteLater(float seconds, Func<string> line) { yield return new WaitForSeconds(seconds); Note(line()); }   // game time: films step it

		void Update() => KeepHold();
		void FixedUpdate() => KeepHold();

		// on rails as landed (or splashed): exactly at lat/lon/alt, cannot fall over (same as Unkerbal Things' test driver). Called right after
		// SetVesselPosition too: that clears Landed, and with the old world's lower altitude stock's CheckKill blew the craft up (KSP 2026-12-22)
		void KeepHold()
		{
			if (!holding || !FlightGlobals.ready || FlightGlobals.ActiveVessel == null) return;
			Vessel v = FlightGlobals.ActiveVessel;
			OrbitPhysicsManager.HoldVesselUnpack(10);
			if (!v.packed) v.GoOnRails();
			v.Landed = !holdSplashed; v.Splashed = holdSplashed;
			v.situation = holdSplashed ? Vessel.Situations.SPLASHED : Vessel.Situations.LANDED;
			v.heightFromTerrain = 1.5f;
			v.latitude = holdLat; v.longitude = holdLon; v.altitude = holdAlt;
			if (holdTurn != null) v.srfRelRotation = holdTurn.Value;
			else if (holdUpright)   // stood up to the local vertical, its heading kept (else it keeps the launch pad's tilt to the planet wherever it is held)
			{
				CelestialBody b = v.mainBody;
				Vector3 up = (b.GetWorldSurfacePosition(holdLat, holdLon, holdAlt) - b.position).normalized;
				v.srfRelRotation = Quaternion.Inverse(b.bodyTransform.rotation) * Quaternion.FromToRotation(v.transform.up, up) * v.transform.rotation;
			}
		}

		IEnumerator Time2(string id, string tag)
		{
			yield return new WaitForSecondsRealtime(2f);
			long t0 = FaunaWorld.UpdateClock.ElapsedTicks;
			long[] c0 = FaunaWorld.Clock.Select(c => c.ElapsedTicks).ToArray();
			var dts = new List<float>();
			for (int i = 0; i < 300; i++) { yield return null; dts.Add(Time.unscaledDeltaTime * 1000f); }
			Func<long, double> ms = t => t * 1000.0 / System.Diagnostics.Stopwatch.Frequency / 300;
			double logic = ms(FaunaWorld.UpdateClock.ElapsedTicks - t0);
			string parts = string.Join(", ", new[] { "cells", "logic", "ground", "draw+ik" }.Select((n, k) => n + " " + ms(FaunaWorld.Clock[k].ElapsedTicks - c0[k]).ToString("F3", ci)).ToArray());
			dts.Sort();
			Note("  frame time fauna " + tag + ": mean " + dts.Average().ToString("F2", ci) + " ms, median " + dts[150].ToString("F2", ci) + " ms, p95 " + dts[284].ToString("F2", ci) + " ms; FaunaWorld.Update " + logic.ToString("F3", ci) + " ms/frame (" + parts + ")");
		}

		// the flight camera paused and placed by hand each frame: at the target + camOffset (kept a metre above the drawn ground),
		// looking at the target. KSP's own camera smooths and clamps towards its target, which left animals at the edge of frame.
		double lowest = 1;   // m: the camera never nearer to the ground
		void Aim(Vector3d at, Vector3d camOffset)
		{
			CelestialBody b = FlightGlobals.currentMainBody;
			Vector3d cam = at + camOffset;
			double la = b.GetLatitude(cam), lo = b.GetLongitude(cam);
			if (DrawnGround.Sample(b, la, lo, out double g, out _) && b.GetAltitude(cam) < g + lowest) cam = b.GetWorldSurfacePosition(la, lo, g + lowest);
			Transform t = FlightCamera.fetch.transform;
			t.position = (Vector3)cam;
			t.rotation = Quaternion.LookRotation((Vector3)(at - cam), (Vector3)(cam - b.position).normalized);
		}

		IEnumerator Shot(string name, Vector3d at, Vector3d camOffset) => Shot(name, () => at, camOffset);

		IEnumerator Shot(string name, Func<Vector3d> at, Vector3d camOffset)
		{
			FlightCamera.fetch.DeactivateUpdate();
			GameEvents.onHideUI.Fire();
			for (int i = 0; i < 60; i++) { Aim(at(), camOffset); yield return null; }
			ScreenCapture.CaptureScreenshot(Path.Combine(outDir, name.Replace(":", "_") + ".png"));   // "inspect:x" would be an NTFS stream, not a file
			for (int i = 0; i < 20; i++) { Aim(at(), camOffset); yield return null; }
			GameEvents.onShowUI.Fire();
			FlightCamera.fetch.ActivateUpdate();
		}

		// frames a short time apart from a camera following the animal: how the feet move (planting, IK) shows only in motion
		IEnumerator Burst(string name, Func<Vector3d> at, Vector3d camOffset, int frames, float every)
		{
			FlightCamera.fetch.DeactivateUpdate();
			GameEvents.onHideUI.Fire();
			float next = 0f; int k = 0;
			for (int i = 0; i < 4000 && k < frames; i++)
			{
				Aim(at(), camOffset);
				if (i > 30 && Time.time >= next) { ScreenCapture.CaptureScreenshot(Path.Combine(outDir, name.Replace(":", "_") + "-" + (k++).ToString("00") + ".png")); next = Time.time + every; }
				yield return null;
			}
			for (int i = 0; i < 20; i++) { Aim(at(), camOffset); yield return null; }
			GameEvents.onShowUI.Fire();
			FlightCamera.fetch.ActivateUpdate();
		}
	}

	public sealed partial class FaunaWorld
	{
		// Space Center view: birds in the air inside the clearing, animals on the ground there; each kind: how many, nearest, how tall on the screen
		internal string TestKsc(out int over, out int ground)
		{
			over = ground = 0; var lines = new List<string>(); Camera cam = FlightCamera.fetch.mainCamera; Vector3d eye = cam.transform.position;
			foreach (LiveHerd h in herds)
			{
				double near = double.MaxValue; int n = 0, seen = 0;
				for (int i = 0; i < h.herd.A.Length; i++)
				{
					Animal a = h.herd.A[i]; if (!a.Alive) continue;
					Vector3d p = h.flock != null ? (Vector3d)SchoolFrame(h).MultiplyPoint3x4(h.flock.Centre) : AnimalWorld(h, i); n++;
					near = Math.Min(near, (p - eye).magnitude);
					Vector3 on = cam.WorldToViewportPoint(p); if (on.z > 0 && on.x > 0 && on.x < 1 && on.y > 0 && on.y < 1) seen++;
					if (h.sp.Stats.Medium != Medium.Water && InClearing(h.body, h.body.GetLatitude(p), h.body.GetLongitude(p))) if (Herd.Airborne(a) || h.flock != null) over++; else ground++;
				}
				lines.Add("    " + h.sp.Name + ": " + n + ", in the view " + seen + ", nearest " + near.ToString("F0") + " m, " + (Math.Max(h.sp.Height, h.sp.Width) / near / Math.Tan(cam.fieldOfView * Mathf.Deg2Rad / 2) / 2 * Screen.height).ToString("F1") + " px, " + (h.herd.Awake ? "awake" : "asleep"));
			}
			return "  " + herds.Count + " herds; camera " + (place != null ? place.heightFromTerrain.ToString("F0") : "?") + " m up, " + cam.fieldOfView.ToString("F0") + " deg\n" + string.Join("\n", lines.OrderBy(l => l).ToArray());
		}
		internal static bool TestOn
		{
			set
			{
				faunaOn = value;
				if (!value && Instance != null) foreach (LiveHerd h in Instance.herds) Instance.ReleaseNear(h);
			}
		}

		internal static void TestShadows(bool sharp, bool soft) { birdShadows = sharp; swarmShadows = soft; }   // Tick hands them to BirdFlock
		internal static double TestDensityScale { set { densityScale = value; Instance?.empty.Clear(); Instance?.lairs.Clear(); } }   // cells found empty are tried again

		internal string TestCatalogue() => catalogue.Species.Count + " species: " + string.Join(", ", catalogue.Species.Select(s => s.Name + (!visuals.TryGetValue(s, out Visual v) ? " (not loaded: lives elsewhere)" : v.prefab != null ? "" : " (placeholder)")).ToArray());

		// the rare animal of the nearest herd holding one: where it is, and what it is
		internal Func<Vector3d> TestRare(Vector3d from, out string about)
		{
			LiveHerd h = herds.Where(x => x.rare >= 0 && x.herd.A[x.rare].Alive).OrderBy(x => (HerdWorld(x, 0, 0) - from).magnitude).FirstOrDefault();
			if (h == null) { about = "no herd with a rare one"; return null; }
			Vector4 t = h.tint[h.rare]; int k = h.rare;
			about = h.sp.Name + " herd of " + h.herd.AliveCount + ": number " + k + " is " + Variety.RareNames[Variety.RareKind(h.sp.Name)] + " (tint " + t.ToString("F2") + "); the others' shades "
				+ h.tint.Where((x, j) => j != k).Min(x => x.y).ToString("F2", CultureInfo.InvariantCulture) + " .. " + h.tint.Where((x, j) => j != k).Max(x => x.y).ToString("F2", CultureInfo.InvariantCulture);
			Vector3d up = (HerdWorld(h, 0, 0) - h.body.position).normalized; double half = h.sp.Height / 2;
			return () => AnimalWorld(h, k) + up * half;
		}
		internal List<string> TestLoaded() => visuals.Keys.Select(s => s.Name).ToList();
		internal bool TestHasModel(string name) => Vis(TestSpecies(name)).prefab != null;

		internal Vector3d TestNearestAnimal(string species, Vector3d to)
		{
			Vector3d best = to; double bd = double.MaxValue;
			foreach (LiveHerd h in herds)
				if (h.sp.Name == species)
					for (int i = 0; i < h.herd.A.Length; i++)
						if (h.herd.A[i].Alive) { Vector3d p = AnimalWorld(h, i); double dd = (p - to).sqrMagnitude; if (dd < bd) { bd = dd; best = p; } }
			return best;
		}

		// the GPU school nearest `from`: its centre (world), and a line of numbers: fish alive, depth band, spread, what the last frame
		// drew (full / simple fish), and how many fish are within 8 m of `probe`
		internal string TestSchool(Vector3d from, Vector3d probe, out Vector3d centre)
		{
			LiveHerd best = null; double bd = double.MaxValue;
			foreach (LiveHerd h in herds)
				if (h.school != null) { double d = (SchoolFrame(h).MultiplyPoint3x4(h.school.Centre) - (Vector3)from).magnitude; if (d < bd) { bd = d; best = h; } }
			centre = from;
			if (best == null) return "no GPU school";
			Matrix4x4 m = SchoolFrame(best);
			centre = (Vector3d)m.MultiplyPoint3x4(best.school.Centre);
			Vector3 pl = m.inverse.MultiplyPoint3x4((Vector3)probe), c = best.school.Centre;
			int alive = 0, nearProbe = 0; float zMin = float.MaxValue, zMax = float.MinValue, spread = 0;
			foreach (Vector4 q in best.school.ReadNow())
			{
				if (q.w < 0.5f) continue;
				alive++; zMin = Mathf.Min(zMin, q.z); zMax = Mathf.Max(zMax, q.z); spread += ((Vector3)q - c).magnitude;
				if (((Vector3)q - pl).magnitude < 8f) nearProbe++;
			}
			best.school.DrawnNow(out int full, out int simple);
			Camera cam = FlightCamera.fetch != null ? FlightCamera.fetch.mainCamera : null;
			CelestialBody b = best.body;
			string view = cam == null ? "no camera" : "camera " + (cam.transform.position - (Vector3)centre).magnitude.ToString("F0", CultureInfo.InvariantCulture) + " m from the centre at altitude " + b.GetAltitude(cam.transform.position).ToString("F1", CultureInfo.InvariantCulture) + " m (FlightCamera.cameraAlt " + FlightCamera.fetch.cameraAlt.ToString("F1", CultureInfo.InvariantCulture) + "), draw limit (fog) " + FogFar().ToString("F1", CultureInfo.InvariantCulture) + " m; ocean fog: albedo scalar " + b.oceanAlbedoDistanceScalar.ToString("G4", CultureInfo.InvariantCulture) + ", max albedo " + b.oceanMaxAlbedoFog.ToString("F2", CultureInfo.InvariantCulture) + ", alpha scalar " + b.oceanAlphaDistanceScalar.ToString("G4", CultureInfo.InvariantCulture) + ", min alpha distance " + b.oceanMinAlphaFogDistance.ToString("F0", CultureInfo.InvariantCulture);
			return best.sp.Name + " school: " + alive + " of " + best.school.Count + " fish, " + best.school.Body.ToString("F2", CultureInfo.InvariantCulture) + " m long, depth " + (-zMax).ToString("F1", CultureInfo.InvariantCulture) + ".." + (-zMin).ToString("F1", CultureInfo.InvariantCulture) + " m, mean distance to its centre " + (spread / Math.Max(alive, 1)).ToString("F1", CultureInfo.InvariantCulture) + " m, centre " + bd.ToString("F0", CultureInfo.InvariantCulture) + " m away; last frame drew " + full + " full + " + simple + " simple fish; readbacks " + best.school.Readbacks + " done, " + best.school.ReadbackErrors + " errors, " + best.school.ReadbacksLost + " lost, newest " + (best.school.LastTime > 0 ? (Time.time - best.school.LastTime).ToString("F1", CultureInfo.InvariantCulture) + " s old" : "none") + "; " + nearProbe + " fish within 8 m of the probe; " + view;
		}

		// the GPU flock nearest `from`: its centre and its landing patch (world), and a line: mode, birds up and down, what the last frame
		// drew (model + far bird), and how far the birds on the ground stand off the drawn ground right under each. sendToLand: a flock
		// in the air is told to land now (its patch then picked). stay: a landed one stays down that many seconds unless scared.
		// the nearest GPU swarm of a species: its middle and landing patch; order 1: land, 2: up
		internal string TestSwarmOf(string species, out Vector3d centre, out Vector3d patch, int order = 0)
		{
			Vector3d from = FlightGlobals.ActiveVessel.GetWorldPos3D(); centre = patch = from;
			LiveHerd h = herds.Where(x => x.sp.Name == species && (x.flock != null || x.school != null)).OrderBy(x => (HerdWorld(x, 0, 0) - from).magnitude).FirstOrDefault();
			if (h == null) return "no swarm";
			Matrix4x4 m = SchoolFrame(h); BirdFlock f = h.flock;
			if (f == null) { centre = (Vector3d)m.MultiplyPoint3x4(h.school.Centre); return "school of " + h.school.Count + ", drawn by level " + string.Join(", ", h.school.DrawnNow().Select(x => x.ToString()).ToArray()); }
			if (order == 1 && f.Now == BirdFlock.Mode.Flying) { f.ModeLeft = 0; f.Advance(0, new Vector4[0], 0); }
			if (order == 2) f.ScareUp();
			if (f.Now == BirdFlock.Mode.Landed) f.ModeLeft = 60;
			centre = (Vector3d)m.MultiplyPoint3x4(f.Centre); patch = (Vector3d)m.MultiplyPoint3x4(new Vector3(f.LandAt.x, f.LandAt.y, f.GroundHeight(f.LandAt.x, f.LandAt.y)));
			return "flock of " + f.Count + ": " + f.Now + ", " + f.Grounded + " down, width " + f.Width.ToString("F0") + " m, drawn by level " + string.Join(", ", f.DrawnNow().Select(x => x.ToString()).ToArray());
		}

		internal string TestFlock(Vector3d from, out Vector3d centre, out Vector3d patch, bool sendToLand = false, float stay = 0)
		{
			LiveHerd best = null; double bd = double.MaxValue;
			foreach (LiveHerd h in Flocks())
				{ double d = (SchoolFrame(h).MultiplyPoint3x4(h.flock.Centre) - (Vector3)from).magnitude; if (d < bd) { bd = d; best = h; } }
			centre = patch = from;
			if (best == null) return "no GPU flock";
			BirdFlock f = best.flock;
			if (sendToLand && f.Now == BirdFlock.Mode.Flying) { f.ModeLeft = 0; f.Advance(0, new Vector4[0], 0); }
			if (stay > 0 && f.Now == BirdFlock.Mode.Landed) f.ModeLeft = stay;   // a landed flock kept down that long (unless scared)
			Matrix4x4 m = SchoolFrame(best);
			centre = (Vector3d)m.MultiplyPoint3x4(f.Centre);
			patch = (Vector3d)m.MultiplyPoint3x4(new Vector3(f.LandAt.x, f.LandAt.y, f.GroundHeight(f.LandAt.x, f.LandAt.y)));
			int air = 0, down = 0, branch = 0;
			var gaps = new List<double>(); var flying = new List<Vector3>(); var heights = new List<float>();
			foreach (Vector4 q in f.ReadNow())
			{
				if (q.w < 0.5f) continue;
				if (q.w < 1.5f) { air++; flying.Add(q); heights.Add(q.z - f.GroundHeight(q.x, q.y)); continue; }
				down++;
				Vector3d wp = (Vector3d)m.MultiplyPoint3x4((Vector3)q);
				if (!DrawnGround.Sample(best.body, best.body.GetLatitude(wp), best.body.GetLongitude(wp), out double g, out _)) continue;
				if (best.body.GetAltitude(wp) - g > 1) branch++;   // on a branch
				else gaps.Add(best.body.GetAltitude(wp) - g);
			}
			gaps.Sort(); heights.Sort();
			CultureInfo ci = CultureInfo.InvariantCulture;
			string over = "; treetops " + f.Canopy.ToString("F0", ci) + " m" + (heights.Count > 0 ? ", flying birds over the ground " + heights[heights.Count / 20].ToString("F0", ci) + " / " + heights[heights.Count / 2].ToString("F0", ci) + " / " + heights[heights.Count * 19 / 20].ToString("F0", ci) + " m (5 % / median / 95 %)" : "");
			return best.sp.Name + " flock: " + f.Now + " (" + f.ModeLeft.ToString("F0", ci) + " s left), " + air + " flying, " + down + " down (" + branch + " on branches, " + f.Perched + " given one) of " + f.Count + ", centre " + bd.ToString("F0", ci) + " m away; last frame drew " + string.Join(" + ", f.DrawnNow().Select(x => x.ToString(ci)).ToArray()) + " (model + far)" +
				Spread(flying) + over + (gaps.Count > 0 ? "; feet off the drawn ground " + gaps[0].ToString("F2", ci) + " / " + gaps[gaps.Count / 2].ToString("F2", ci) + " / " + gaps[gaps.Count - 1].ToString("F2", ci) + " m (min / median / max)" : "");
		}

		// what is drawn near `at` (world): renderers and projectors within 40 m, and the nearest flock's birds near its centre and
		// any marked on the ground (w > 1.5) but over a metre up
		internal string TestStray(Vector3d at)
		{
			var parts = new List<string>();
			foreach (Renderer r in FindObjectsOfType<Renderer>())
				if (r.enabled && r.bounds.SqrDistance((Vector3)at) < 1600) parts.Add(r.name + " (" + r.GetType().Name + ", layer " + r.gameObject.layer + ", " + Math.Sqrt(r.bounds.SqrDistance((Vector3)at)).ToString("F0", CultureInfo.InvariantCulture) + " m, origin " + (r.transform.position - FlightCamera.fetch.mainCamera.transform.position).magnitude.ToString("F1", CultureInfo.InvariantCulture) + " m from the camera)");
			foreach (Projector p in FindObjectsOfType<Projector>()) if (p.enabled) parts.Add("projector " + p.name + " " + ((Vector3d)p.transform.position - at).magnitude.ToString("F0", CultureInfo.InvariantCulture) + " m");
			LiveHerd best = Flocks().OrderBy(h => (SchoolFrame(h).MultiplyPoint3x4(h.flock.Centre) - (Vector3)at).magnitude).FirstOrDefault();
			if (best != null)
			{
				BirdFlock f = best.flock; int nearC = 0, high = 0;
				foreach (Vector4 q in f.ReadNow())
				{
					if (q.w < 0.5f) continue;
					if (((Vector3)q - f.Centre).magnitude < 3) nearC++;
					if (q.w > 1.5f && q.z - f.GroundHeight(q.x, q.y) > 1 && f.Perched == 0) high++;
				}
				parts.Add(nearC + " birds within 3 m of the centre, " + high + " marked down but up in the air (no perches), bird 0 " + ((Vector3)f.ReadNow()[0] - f.Centre).magnitude.ToString("F0", CultureInfo.InvariantCulture) + " m off it");
			}
			return string.Join("; ", parts.ToArray());
		}

		// the herds' GPU flocks and a test roost's (TestRoost)

		internal BirdFlock TestSwarmBirds => swarms.Count > 0 ? swarms[0].flocks[0].flock : null;
		internal bool TestSwarmsHidden { set { foreach (Swarm w in swarms) foreach (Migrant g in w.flocks) if (g.flock != null) g.flock.TestHidden = value; } }
		internal void TestNoSwarms() => ForgetSwarms();

		// tests: a roost of `birds` of `species` in the air over `at` (any swarm gone first), a home flock there: told to land it looks
		// for trees round it, hops between them, is flushed, flies, lands again. Kept as a swarm of one flock that goes nowhere.
		// shortcut: the camera must stay within Migration.DropAt of it (past that the swarm code steps it as a migrant and fails), test only
		internal string TestRoost(string species, Vector3d at, int birds)
		{
			SpeciesDef s = TestSpecies(species);
			CelestialBody b = FlightGlobals.currentMainBody;
			Vis(s);   // loaded in the background otherwise: maybe not yet
			ForgetSwarms();
			var g = new Migrant { lat = b.GetLatitude(at), lon = b.GetLongitude(at) };
			g.frame = new LiveHerd { sp = s, body = b, lat0 = g.lat, lon0 = g.lon, key = s.Name + " roost" };
			g.frame.flock = g.flock = NewFlock(g.frame, 7, birds);
			if (g.flock == null) return "no GPU flock";
			swarms.Add(new Swarm { sp = s, def = Migrations(s), body = b, flocks = new[] { g } });
			return s.Name + " roost of " + birds + " in the air over " + g.lat.ToString("F3", CultureInfo.InvariantCulture) + ", " + g.lon.ToString("F3", CultureInfo.InvariantCulture);
		}

		// tests: a swarm of `species` sent past `at` now (any swarm there is gone first), its first flock `ahead` m off, the track `side` m beside it
		internal string TestMigrate(string species, Vector3d at, double ahead, double side)
		{
			SpeciesDef s = TestSpecies(species);
			CelestialBody b = FlightGlobals.currentMainBody;
			ForgetSwarms();
			Spawn(s, b, b.GetLatitude(at), b.GetLongitude(at), ahead, side);
			return swarms.Count > 0 ? "swarm sent" : "no swarm (" + species + (Migrations(s) == null ? " has no migrationFlock" : " is at the equator here") + ")";
		}

		// where the swarm's flock k is (world): its birds' centre as a GPU flock, else the point
		internal Vector3d TestSwarmFlock(int k, Vector3d from)
		{
			if (swarms.Count == 0 || k >= swarms[0].flocks.Length) return from;
			Swarm w = swarms[0]; Migrant g = w.flocks[k];
			return g.flock != null ? (Vector3d)SchoolFrame(g.frame).MultiplyPoint3x4(g.flock.Centre) : w.body.GetWorldSurfacePosition(g.lat, g.lon, w.body.GetAltitude(from));
		}

		// the swarm: each flock a point or a GPU flock, how far from `from`; detail: a GPU flock's birds (height over the ground, spread)
		internal string TestSwarm(Vector3d from, bool detail)
		{
			if (swarms.Count == 0) return "no swarm";
			Swarm w = swarms[0];
			CultureInfo ci = CultureInfo.InvariantCulture;
			var parts = new List<string>();
			for (int k = 0; k < w.flocks.Length; k++)
			{
				BirdFlock f = w.flocks[k].flock;
				string d = (TestSwarmFlock(k, from) - from).magnitude.ToString("F0", ci) + " m off";
				if (f == null) { parts.Add("flock " + k + ": point " + d); continue; }
				string line = "flock " + k + ": GPU " + d + ", " + f.Now + ", drew " + string.Join(" + ", f.DrawnNow().Select(x => x.ToString(ci)).ToArray()) + " (model + far), depth " + f.Depth.ToString("F0", ci) + " m, treetops " + f.Canopy.ToString("F0", ci) + " m";
				if (detail)
				{
					var flying = new List<Vector3>(); var heights = new List<float>();
					foreach (Vector4 q in f.ReadNow()) if (q.w >= 0.5f && q.w < 1.5f) { flying.Add(q); heights.Add(q.z - f.GroundHeight(q.x, q.y)); }
					heights.Sort();
					if (heights.Count > 0) line += ", " + flying.Count + " flying, over the ground " + heights[heights.Count / 20].ToString("F0", ci) + " / " + heights[heights.Count / 2].ToString("F0", ci) + " / " + heights[heights.Count * 19 / 20].ToString("F0", ci) + " m (5 % / median / 95 %)" + Spread(flying);
				}
				parts.Add(line);
			}
			return w.sp.Name + " swarm, bearing " + (w.bearing * 180 / Math.PI).ToString("F0", ci) + " deg: " + string.Join("; ", parts.ToArray());
		}

		// how the flying birds hang together: median and 90th percentile distance from their centre, and how many groups (birds within
		// 10 m of each other, chained)
		static string Spread(List<Vector3> p)
		{
			if (p.Count < 2) return "";
			Vector3 c = Vector3.zero; foreach (Vector3 q in p) c += q / p.Count;
			var d = p.Select(q => (q - c).magnitude).OrderBy(x => x).ToList();
			var group = new int[p.Count]; for (int i = 0; i < p.Count; i++) group[i] = -1;
			int groups = 0;
			for (int i = 0; i < p.Count; i++)
			{
				if (group[i] >= 0) continue;
				var todo = new Stack<int>(); todo.Push(i); group[i] = groups;
				while (todo.Count > 0) { int a = todo.Pop(); for (int j = 0; j < p.Count; j++) if (group[j] < 0 && (p[j] - p[a]).magnitude < 10) { group[j] = groups; todo.Push(j); } }
				groups++;
			}
			CultureInfo ci = CultureInfo.InvariantCulture;
			return "; flying birds from their centre " + d[d.Count / 2].ToString("F0", ci) + " / " + d[d.Count * 9 / 10].ToString("F0", ci) + " m (median / 90 %), " + groups + " groups";
		}

		// the bird sitting on a branch (down, over a metre above the ground) nearest `near` (world); none: near itself
		internal Vector3d TestPerchedBird(Vector3d near)
		{
			Vector3d best = near; double bd = double.MaxValue;
			foreach (LiveHerd h in Flocks())
			{
				Matrix4x4 m = SchoolFrame(h);
				foreach (Vector4 q in h.flock.ReadNow())
				{
					if (q.w < 1.5f || q.z - h.flock.GroundHeight(q.x, q.y) < 1) continue;
					Vector3d wp = (Vector3d)m.MultiplyPoint3x4((Vector3)q);
					if ((wp - near).magnitude < bd) { bd = (wp - near).magnitude; best = wp; }
				}
			}
			return best;
		}

		// one line about the near model of `species` closest to `to`: state, speed, turn rate, every playing clip (weight, time, speed),
		// where the model is and what it plays
		internal string TestTrace(string species, Vector3d to)
		{
			LiveHerd bh = null; int bi = -1; double bd = double.MaxValue;
			foreach (LiveHerd h in herds)
				if (h.sp.Name == species)
					for (int i = 0; i < h.near.Length; i++)
						if (h.near[i] != null) { double d = (h.near[i].go.transform.position - (Vector3)to).magnitude; if (d < bd) { bd = d; bh = h; bi = i; } }
			if (bh == null) return "no near " + species;
			Animal a = bh.herd.A[bi]; NearModel m = bh.near[bi];
			var sb = new System.Text.StringBuilder(a.State.ToString() + " v " + a.Speed.ToString("F2", CultureInfo.InvariantCulture) + " yaw " + a.YawRate.ToString("F2", CultureInfo.InvariantCulture) + " at " + ((Vector3)(m.go.transform.position - (Vector3)to)).ToString("F2") + " | ");
			if (m.anim != null) foreach (AnimationState st in m.anim) if (st.enabled && st.weight > 0.01f) sb.Append(st.name + " w " + st.weight.ToString("F2", CultureInfo.InvariantCulture) + " t " + (st.time / Mathf.Max(st.length, 1e-3f)).ToString("F2", CultureInfo.InvariantCulture) + " x" + st.speed.ToString("F2", CultureInfo.InvariantCulture) + "; ");
			return sb.ToString();
		}

		// the ground plane (GroundPlane) under the nearest near `species` animal, and where that animal is
		internal bool TestPlane(string species, Vector3d to, out Vector3 n, out Vector3 at)
		{
			n = at = Vector3.zero;
			LiveHerd bh = null; int bi = -1; double bd = double.MaxValue;
			foreach (LiveHerd h in herds)
				if (h.sp.Name == species)
					for (int i = 0; i < h.near.Length; i++)
						if (h.near[i] != null) { double d = (h.near[i].go.transform.position - (Vector3)to).magnitude; if (d < bd) { bd = d; bh = h; bi = i; } }
			if (bh == null) return false;
			GroundPlane(bh, bi, out _, out n);
			at = bh.near[bi].go.transform.position;
			return true;
		}

		// shake check: every frame of a film, the nearest near `species` model's rotation jerk (deg, second difference), position jerk (m),
		// the bank and pitch the logic asked for, and clip switches; the same animal throughout (another one restarts the series)
		readonly List<double[]> jit = new List<double[]>(); LiveHerd jh; int ji = -1, jsw; Quaternion jq1, jq2; Vector3 jp1, jp2; string jclip;
		internal void TestJitter(string species, Vector3d to)
		{
			LiveHerd bh = null; int bi = -1; double bd = double.MaxValue;
			foreach (LiveHerd h in herds)
				if (h.sp.Name == species)
					for (int i = 0; i < h.near.Length; i++)
						if (h.near[i] != null) { double d = (h.near[i].go.transform.position - (Vector3)to).magnitude; if (d < bd) { bd = d; bh = h; bi = i; } }
			if (bh == null) return;
			Transform t = bh.near[bi].go.transform; Animal a = bh.herd.A[bi];
			string clip = bh.near[bi].clip;
			if (bh != jh || bi != ji) { jh = bh; ji = bi; jit.Add(null); jq1 = jq2 = t.rotation; jp1 = jp2 = t.position; jclip = clip; }
			if (clip != jclip) { jsw++; jclip = clip; }
			Quaternion w1 = jq1 * Quaternion.Inverse(jq2), w0 = t.rotation * Quaternion.Inverse(jq1);
			double bank = Bank(bh.sp, a);
			double pitch = Math.Atan2(a.VZ, Math.Max(a.Speed, Math.Max(0.5, bh.sp.Stats.MinFlySpeed))) * Mathf.Rad2Deg;   // as Rotation
			jit.Add(new[] { Quaternion.Angle(w0, w1), (t.position - 2 * jp1 + jp2).magnitude, bank, pitch });
			jq2 = jq1; jq1 = t.rotation; jp2 = jp1; jp1 = t.position;
		}
		internal string TestJitterReport()
		{
			var rj = new List<double>(); var pj = new List<double>(); var db = new List<double>(); var dp = new List<double>(); int flips = 0, n = 0, jumps = 0;
			for (int k = 2; k < jit.Count; k++)
			{
				double[] c = jit[k], b = jit[k - 1], z = jit[k - 2];
				if (c == null || b == null || z == null) continue;   // the first two frames of a series have no history
				rj.Add(c[0]); pj.Add(c[1]); if (c[1] > 0.1) jumps++; db.Add(Math.Abs(c[2] - b[2])); dp.Add(Math.Abs(c[3] - b[3]));
				if ((c[2] - b[2]) * (b[2] - z[2]) < 0 && Math.Abs(c[2] - b[2]) > 0.2) flips++;
				n++;
			}
			string Q(List<double> l, string f) { if (l.Count == 0) return "-"; l.Sort(); return l[l.Count / 2].ToString(f, CultureInfo.InvariantCulture) + "/" + l[(int)(l.Count * 0.95)].ToString(f, CultureInfo.InvariantCulture) + "/" + l[l.Count - 1].ToString(f, CultureInfo.InvariantCulture); }
			string r = "shake over " + n + " frames (median/p95/max): rotation jerk " + Q(rj, "F2") + " deg, position jerk " + Q(pj, "F3") + " m, bank change " + Q(db, "F2") + " deg, pitch change " + Q(dp, "F2") + " deg, bank zig-zags " + flips + ", position jumps over 10 cm " + jumps + ", clip switches " + jsw;
			jit.Clear(); jh = null; ji = -1; jsw = 0;
			return r;
		}

		// a herd of `species` placed at a world spot (tests: a predator pack next to a school)
		internal bool TestSpawn(string species, Vector3d at, int count, bool anywhere = false)
		{
			SpeciesDef sp = TestSpecies(species);
			CelestialBody b = FlightGlobals.currentMainBody;
			if (sp == null || b == null) return false;
			SpawnAt(b, sp, anywhere ? "/put/" : "/test/", at, count);   // put: free to move off its own habitat (as "Put animals here")
			return true;
		}

		internal string[] TestSounds() => catalogue.Species.SelectMany(s => s.Sounds.Values).SelectMany(d => d.Files).Distinct().ToArray();
		internal float TestBloom(Vector3d at) => Bloom(at);
		// can a player's variant of each flier and swimmer be a huge swarm, and which materials are drawn from both sides
		internal void TestModels(Action<string> note)
		{
			note("== models");
			foreach (SpeciesDef s in catalogue.Species.Where(s => s.Stats.Medium != Medium.Land && BloomSize(s) <= 0f && s.Model?.Get("flockPixels") == null && s.Model?.Get("schoolPixels") == null).GroupBy(s => s.Model.Get("asset")).Select(g => g.First()))
			{
				Visual v = Vis(s); string both = string.Join(", ", v.prefab.GetComponentsInChildren<Renderer>(true).SelectMany(r => r.sharedMaterials).Select(m => m.name + (m.GetFloat("_Cull") == 0f ? " both sides" : " one side")).ToArray()), swarm;
				try { using (SwarmModel m = s.Stats.Medium == Medium.Water ? SwarmModel.Fish(v.prefab, v.fix, v.swim) : SwarmModel.Bird(v.prefab, v.fix, (float)s.Length, v.fly, v.glide, v.idle, v.eat ?? v.graze, v.walk)) swarm = "ok: a swarm of " + string.Join(", ", m.Triangles.Select(x => x.ToString()).ToArray()) + " triangles"; }
				catch (Exception e) { swarm = (s.Stats.Medium == Medium.Water ? "WRONG: " : "no swarm: ") + e.Message; }
				note("  " + swarm + " (" + s.Name + "; " + both + ")");
			}
		}
		// every bloom on a world now: latitude, longitude, when it ends
		internal List<double[]> TestBlooms(CelestialBody b, SpeciesDef s, out int blocks)
		{
			var r = new List<double[]>(); blocks = 0; double deg = bloomBlocks.BlockDeg(b.Radius); int n = (int)Math.Floor(90 / deg), m = (int)Math.Floor(180 / deg);
			for (int la = -n; la < n; la++) for (int lo = -m; lo < m; lo++) { blocks++; if (BloomAt(b, s, la, lo, out _, out double over) is double[] at) r.Add(new[] { at[0], at[1], over }); }
			return r;
		}
		internal string TestSwim(string species)
		{
			LiveHerd h = TestPutHerd(species); if (h == null) return species + ": no herd";
			return species + ", near model, height over the sea, speed: " + string.Join("; ", h.herd.A.Select((a, i) => (h.near[i] != null) + " " + h.body.GetAltitude(AnimalWorld(h, i)).ToString("F2") + " " + a.Speed.ToString("F1")).ToArray());
		}

		internal LiveHerd TestHerdNear(string species, Vector3d to) => herds.Where(h => h.sp.Name == species).OrderBy(h => h.herd.A.Where(a => a.Alive).Select((a, i) => (AnimalWorld(h, i) - to).magnitude).DefaultIfEmpty(1e9).Min()).FirstOrDefault();
		internal List<LiveHerd> TestLive => herds;
		// the gathering of the block there, if it has one and the sun stands high enough on it to see it
		internal double[] TestGathering(CelestialBody b, SpeciesDef s, double lat, double lon, double noon)
		{
			double deg = s.Gathers.BlockDeg(b.Radius); int la = (int)Math.Floor(lat / deg), lo = (int)Math.Floor((lon > 180 ? lon - 360 : lon < -180 ? lon + 360 : lon) / deg);
			double[] at = s.Gathers.Site(Catalogue.Seed(b.bodyName + "/gather/" + la.ToString(CultureInfo.InvariantCulture) + "/" + lo.ToString(CultureInfo.InvariantCulture) + "/" + s.Name), la, lo, b.Radius, (a, o) => Density(b, s, a, o) > 0 && Province(b, s, a, o) > 0 && Slope(b, a, o) < 8);
			return at != null && Math.Cos((at[1] - noon) * Math.PI / 180) > 0.4 ? at : null;
		}
		internal void TestCompany(LiveHerd h) => Company(h.body, h.sp, h.key);
		internal LiveHerd TestPutHerd(string species) => herds.Find(h => h.sp.Name == species && h.key.Contains("/put/"));

		// where the nearest near model of a species is drawn
		internal bool TestDrawn(string species, Vector3d to, out Vector3d at)
		{
			at = to; double best = double.MaxValue;
			foreach (LiveHerd h in herds) if (h.sp.Name == species) foreach (NearModel m in h.near) if (m != null && ((Vector3d)m.go.transform.position - to).magnitude < best) { at = m.go.transform.position; best = (at - to).magnitude; }
			return best < double.MaxValue;
		}

		internal bool TestFound(out double lat, out double lon) { lat = found?.toLat ?? 0; lon = found?.toLon ?? 0; return found != null && found.off < double.MaxValue; }
		internal double TestNearestKind(SpeciesDef s) => Near().TryGetValue(s, out double d) ? d : double.MaxValue;
		internal SpeciesDef TestSpecies(string name) => catalogue.Species.Find(s => s.Name == name);
		internal int TestFled(string species) => TestIn(species, AnimalState.Flee);
		internal int TestIn(string species, AnimalState st) => herds.Where(h => h.sp.Name == species && h.key.Contains("/put/")).Sum(h => h.herd.A.Count(a => a.Alive && a.State == st));
		internal void TestClearPut(string species) { for (int i = herds.Count - 1; i >= 0; i--) if (herds[i].sp.Name == species && herds[i].key.Contains("/put/")) Despawn(i); }
		internal bool TestAnySpecies(Predicate<SpeciesDef> p) => catalogue.Species.Exists(p);

		// tests: the placed herds of a species moved by the test (as a pack's behaviour does, OwnsMotion), each headed at `at` just over a trot
		internal void TestCharge(string species, Vector3d at, bool on)
		{
			foreach (LiveHerd h in herds)
			{
				if (h.sp.Name != species || !h.key.Contains("/put/")) continue;
				h.member.OwnsMotion = on;
				if (!on) continue;
				FromWorld(h, at, out double x, out double y);
				for (int i = 0; i < h.herd.A.Length; i++) { ref Animal a = ref h.herd.A[i]; a.Heading = Math.Atan2(y - a.Y, x - a.X); a.Speed = h.herd.S.TrotSpeed + 1; a.State = AnimalState.Flee; }
			}
		}
		internal void TestMoveOn(string species, double dt)
		{
			foreach (LiveHerd h in herds)
				if (h.sp.Name == species && h.member.OwnsMotion)
					for (int i = 0; i < h.herd.A.Length; i++) { ref Animal a = ref h.herd.A[i]; a.X += Math.Cos(a.Heading) * a.Speed * dt; a.Y += Math.Sin(a.Heading) * a.Speed * dt; }
		}

		// tests, animals and craft: how deep any simulated animal near v is in it, as a share of its radius (1: only touching, 0: its
		// centre inside); 9 if none touches
		internal double TestOverlap(Vessel v)
		{
			double worst = 9; Vector3d c = v.CoMD, up = (c - v.mainBody.position).normalized;
			foreach (LiveHerd h in herds)
			{
				if (h.body != v.mainBody || h.school != null || h.flock != null) continue;
				for (int i = 0; i < h.herd.A.Length; i++)
				{
					if (!h.herd.A[i].Alive) continue;
					float k = SizeOf(h, i); double r = 0.5 * Math.Max(h.sp.Length, h.sp.Height) * k;
					Vector3d p = AnimalWorld(h, i) + up * (h.sp.Height * 0.5 * k);
					if ((p - c).magnitude > 60) continue;
					if (Touching(v, p, r, out Vector3d at) != null) worst = Math.Min(worst, (at - p).magnitude / r);
				}
			}
			return worst;
		}

		// tests: the mean distance across the ground from `to` of a species' living animals (herds, not swarms), and how many
		internal double TestMeanDistance(string species, Vector3d to, out int n)
		{
			double sum = 0; n = 0; Vector3d up = (to - FlightGlobals.currentMainBody.position).normalized;
			bool placed = herds.Any(h => h.sp.Name == species && (h.key.Contains("/put/") || h.key.Contains("/test/")));   // only the test's own herds when it placed some
			foreach (LiveHerd h in herds) if (h.sp.Name == species && h.school == null && h.flock == null && (!placed || h.key.Contains("/put/") || h.key.Contains("/test/")))
				for (int i = 0; i < h.herd.A.Length; i++) if (h.herd.A[i].Alive) { Vector3d d = AnimalWorld(h, i) - to; sum += (d - up * Vector3d.Dot(d, up)).magnitude; n++; }
			return n > 0 ? sum / n : double.NaN;
		}

		// tests: a species' herds' colours and sizes (mean red / green, smallest and biggest)
		internal string TestLooks(string species)
		{
			var tints = new List<Vector4>(); var sizes = new List<float>();
			foreach (LiveHerd h in herds) if (h.sp.Name == species && h.tint != null) for (int i = 0; i < h.tint.Length; i++) { tints.Add(h.tint[i]); sizes.Add(SizeOf(h, i)); }
			if (tints.Count == 0) return "none";
			return tints.Count + " animals, mean tint " + tints.Average(t => t.x).ToString("F2", CultureInfo.InvariantCulture) + " / " + tints.Average(t => t.y).ToString("F2", CultureInfo.InvariantCulture) + " / " + tints.Average(t => t.z).ToString("F2", CultureInfo.InvariantCulture)
				+ ", sizes " + sizes.Min().ToString("F3", CultureInfo.InvariantCulture) + " to " + sizes.Max().ToString("F3", CultureInfo.InvariantCulture);
		}
		internal bool TestLooksRedder(string a, string b)
		{
			double R(string s) { var l = herds.Where(h => h.sp.Name == s && h.tint != null).SelectMany(h => h.tint).ToList(); return l.Count > 0 ? l.Average(t => t.x / Math.Max(t.y, 1e-3)) : 0; }
			return R(a) > 1.8 * R(b);
		}
		internal bool TestBehaving(string species) => herds.Any(h => h.sp.Name == species && h.behaviour != null);

		internal double TestDensity(SpeciesDef s, CelestialBody b, double lat, double lon) => Density(b, s, lat, lon);

		// tests: how near the nearest land animal is to a spot (birds and fish left out: they may pass over)
		internal double TestNearestAnimal(Vector3d at)
		{
			double best = double.MaxValue;
			foreach (LiveHerd h in herds)
				if (h.school == null && h.flock == null && h.sp.Stats.Medium == Medium.Land)
					for (int i = 0; i < h.herd.A.Length; i++) if (h.herd.A[i].Alive) best = Math.Min(best, (AnimalWorld(h, i) - at).magnitude);
			return best;
		}

		// tests: the nearest animal `hunter` hunts; its distance (MaxValue: none)
		internal double TestNearestPrey(SpeciesDef hunter, Vector3d at, out Vector3d where)
		{
			double best = double.MaxValue; where = at;
			foreach (LiveHerd h in herds)
				if (Ecosystem.Hunts(hunter, h.sp))
					for (int i = 0; i < h.herd.A.Length; i++)
					{
						if (!h.herd.A[i].Alive) continue;
						Vector3d p = AnimalWorld(h, i); double d = (p - at).magnitude;
						if (d < best) { best = d; where = p; }
					}
			return best;
		}

		internal List<string> TestHerds(Vector3d from)
		{
			var r = new List<string>();
			int alive = 0;
			foreach (LiveHerd h in herds.OrderBy(h => (HerdWorld(h, 0, 0) - from).magnitude))
			{
				var states = h.herd.A.Where(a => a.Alive).GroupBy(a => a.State).Select(g => g.Key + " " + g.Count());
				alive += h.herd.AliveCount;
				r.Add(h.sp.Name + " at " + (HerdWorld(h, 0, 0) - from).magnitude.ToString("F0", CultureInfo.InvariantCulture) + " m: " + h.herd.AliveCount + " alive (" + string.Join(", ", states.ToArray()) + "), daylight " + h.herd.Daylight.ToString("F2", CultureInfo.InvariantCulture) + (h.key != null && h.key.Contains("/spot") ? " (spot)" : ""));
			}
			// the drawn height against KSP's own full-detail height at the same spots (they should agree to cm..1 m)
			var diffs = new List<double>();
			foreach (LiveHerd h in herds)
				for (int i = 0; i < h.herd.A.Length && diffs.Count < 200; i++)
				{
					ToLatLon(h, h.herd.A[i].X, h.herd.A[i].Y, out double la, out double lo);
					if (DrawnGround.Sample(h.body, la, lo, out double g, out _)) diffs.Add(g - h.body.TerrainAltitude(la, lo, true));
				}
			diffs.Sort();
			r.Insert(0, "drawn minus PQS height over " + diffs.Count + " spots: " + (diffs.Count > 0 ? "min " + diffs[0].ToString("F2", CultureInfo.InvariantCulture) + ", median " + diffs[diffs.Count / 2].ToString("F2", CultureInfo.InvariantCulture) + ", max " + diffs[diffs.Count - 1].ToString("F2", CultureInfo.InvariantCulture) + " m" : "-"));
			r.Insert(0, herds.Count + " herds, " + alive + " animals; drawn-ground samples: " + DrawnGround.Hits + " hit, " + DrawnGround.Rescued + " found by a full search, " + DrawnGround.Missed + " missed, " + DrawnGround.NoQuad + " no built quad, " + DrawnGround.NoPqs + " no PQS; a miss: " + DrawnGround.LastMiss + "; a hit: " + DrawnGround.LastHit);
			return r;
		}

		// the k-th nearest herd with animals alive: its species and the centre of its living animals
		internal bool TestHerdCentre(int k, Vector3d from, out string species, out Vector3d centre, string only = null)
		{
			species = null; centre = Vector3d.zero;
			var list = herds.Where(h => h.herd.AliveCount > 0 && (only == null || h.sp.Name == only)).OrderBy(h => (HerdWorld(h, 0, 0) - from).magnitude).ToList();
			if (k >= list.Count) return false;
			LiveHerd lh = list[k];
			int n = 0;
			for (int i = 0; i < lh.herd.A.Length; i++) if (lh.herd.A[i].Alive) { centre += AnimalWorld(lh, i); n++; }
			centre /= n;
			species = lh.sp.Name;
			return true;
		}

		// how far each animal's lowest point is above the drawn ground (+ floats, - clips into it), for every land animal on the ground
		// within range of the camera: its mesh as drawn (the posed near model, or the baked far-tier mesh), the 12 lowest vertices
		// each measured against DrawnGround right under it
		// each foot of the nearest animal in full detail: how high its lowest skin is over the ground under it, as drawn and as KSP's colliders have it
		internal string TestFeet(string species, Vector3d to)
		{
			LiveHerd h = null; int i = -1; double bd = double.MaxValue;
			foreach (LiveHerd o in herds) if (o.sp.Name == species) for (int k = 0; k < o.near.Length; k++) if (o.near[k] != null) { double d = (AnimalWorld(o, k) - to).magnitude; if (d < bd) { bd = d; h = o; i = k; } }
			if (h == null) return species + ": none near";
			Visual v = visuals[h.sp]; NearModel m = h.near[i]; CelestialBody b = h.body; Vector3 upN = (Vector3)(AnimalWorld(h, i) - b.position).normalized;
			GroundPlane(h, i, out Vector3 p0, out Vector3 n); Animal a = h.herd.A[i];
			string s = species + " " + a.State + " clip " + m.clip + " lift " + (m.lift.x * 100).ToString("F1") + " tilt " + m.lift.y.ToString("F1") + " slope " + h.slopeX[i].ToString("F2") + "," + h.slopeY[i].ToString("F2") + " ground tilt " + Vector3.Angle(n, upN).ToString("F1") + " body tilt " + Vector3.Angle(m.go.transform.up, upN).ToString("F1") + " between " + Vector3.Angle(m.go.transform.rotation * Quaternion.Inverse(v.fix.rotation) * Vector3.up, n).ToString("F1") + " fix " + v.fix.rotation.eulerAngles + " | cm over drawn/collider:";
			foreach (string f in v.feet ?? new string[0])
			{
				float low = float.MaxValue; Vector3 at = Vector3.zero;
				foreach (SkinnedMeshRenderer sr in m.go.GetComponentsInChildren<SkinnedMeshRenderer>())
				{
					bool[] on = GaitProbe.Skin(sr, new[] { f }); if (on == null) continue; var mesh = new Mesh(); sr.BakeMesh(mesh); Vector3[] p = mesh.vertices; Destroy(mesh);
					Matrix4x4 w = Matrix4x4.TRS(sr.transform.position, sr.transform.rotation, Vector3.one);
					for (int k = 0; k < p.Length; k++) if (on[k]) { Vector3 q = w.MultiplyPoint3x4(p[k]); float y = Vector3.Dot(q - p0, n); if (y < low) { low = y; at = q; } }
				}
				string drawn = DrawnGround.Sample(b, b.GetLatitude(at), b.GetLongitude(at), out double g, out _) ? ((b.GetAltitude(at) - g) * 100).ToString("F1") : "-";
				string coll = Physics.Raycast(at + upN * 20f, -upN, out RaycastHit hit, 60f, 1 << 15) ? ((hit.distance - 20f) * 100f).ToString("F1") : "-";
				s += "  " + f + " " + drawn + "/" + coll;
			}
			return s;
		}

		internal string TestGaps(double range)
		{
			Camera cam = FlightCamera.fetch != null ? FlightCamera.fetch.mainCamera : null;
			if (cam == null) return "gap: no camera";
			var gaps = new List<double>();
			string worst = "";
			double worstAbs = 0;
			foreach (LiveHerd h in herds)
			{
				Visual vis = visuals[h.sp];
				if (vis.prefab == null || h.flock != null || h.sp.Stats.Medium == Medium.Water) continue;   // a flock's birds: TestFlock measures their feet
				for (int i = 0; i < h.herd.A.Length; i++)
				{
					Animal a = h.herd.A[i];
					if (!a.Alive || Herd.Airborne(a) || (AnimalWorld(h, i) - (Vector3d)cam.transform.position).magnitude > range) continue;
					var pts = new List<Vector3>();
					if (h.near[i] != null)
						foreach (SkinnedMeshRenderer sr in h.near[i].go.GetComponentsInChildren<SkinnedMeshRenderer>())
						{
							var m = new Mesh(); sr.BakeMesh(m);
							Matrix4x4 w = Matrix4x4.TRS(sr.transform.position, sr.transform.rotation, Vector3.one);
							foreach (Vector3 vv in m.vertices) pts.Add(w.MultiplyPoint3x4(vv));
							Destroy(m);
						}
					else
					{
						Vector3d p = AnimalWorld(h, i);
						Matrix4x4 drawn = Matrix4x4.TRS((Vector3)p, Rotation(h, i, p), Vector3.one) * vis.fix;
						foreach (DrawPart part in vis.parts) if (part.mesh.isReadable) foreach (Vector3 vv in part.mesh.vertices) pts.Add((drawn * part.local).MultiplyPoint3x4(vv));
					}
					if (pts.Count == 0) continue;
					CelestialBody b = h.body;
					// lowest above the animal's own ground plane (on a slope, lowest by altitude would be the downhill side, even a lifted foot)
					Vector3d ap = AnimalWorld(h, i), o0 = HerdWorld(h, 0, 0);
					Vector3 upN = (Vector3)(ap - b.position).normalized, eastN = ((Vector3)(HerdWorld(h, 1, 0) - o0)).normalized, northN = ((Vector3)(HerdWorld(h, 0, 1) - o0)).normalized;
					Vector3 plane = (upN - eastN * (float)h.slopeX[i] - northN * (float)h.slopeY[i]).normalized;
					Vector3 basePt = (Vector3)ap;
					pts.Sort((x, y) => Vector3.Dot(x - basePt, plane).CompareTo(Vector3.Dot(y - basePt, plane)));
					double gap = double.MaxValue;
					for (int k = 0; k < Math.Min(12, pts.Count); k++)
					{
						Vector3d q = pts[k];
						if (!DrawnGround.Sample(b, b.GetLatitude(q), b.GetLongitude(q), out double g, out _)) continue;
						gap = Math.Min(gap, b.GetAltitude(q) - g);
					}
					if (gap == double.MaxValue) continue;
					gaps.Add(gap);
					if (Math.Abs(gap) > worstAbs) { worstAbs = Math.Abs(gap); worst = h.sp.Name + "#" + i + (h.near[i] != null ? " near " : " far ") + a.State + " " + (gap * 100).ToString("F0", CultureInfo.InvariantCulture) + " cm"; }
				}
			}
			if (gaps.Count == 0) return "gap: no land animals in range";
			gaps.Sort();
			int ok = gaps.Count(g => Math.Abs(g) <= 0.03), fl = gaps.Count(g => g > 0.03), cl = gaps.Count(g => g < -0.03);
			Func<double, string> cm = g => (g * 100).ToString("F1", CultureInfo.InvariantCulture);
			return "gap (lowest point above the drawn ground) over " + gaps.Count + " animals: " + ok + " within 3 cm, " + fl + " floating, " + cl + " clipping; median " + cm(gaps[gaps.Count / 2]) + " cm, range " + cm(gaps[0]) + " to " + cm(gaps[gaps.Count - 1]) + " cm; worst " + worst;
		}

		// moving animals by how they are shown: near model with its clip playing, near model frozen, far flipbook, far frozen
		internal string TestMotion()
		{
			int nearOk = 0, nearStill = 0, farFlip = 0, farStill = 0;
			var bad = new HashSet<string>();
			foreach (LiveHerd h in herds)
			{
				Visual vis = visuals[h.sp];
				if (vis.prefab == null) continue;
				for (int i = 0; i < h.herd.A.Length; i++)
				{
					Animal a = h.herd.A[i];
					if (!a.Alive || a.Speed < 0.3) continue;
					NearModel m = h.near[i];
					if (m != null)
					{
						AnimationState st = m.anim != null && m.clip != null ? m.anim[m.clip] : null;
						if (st != null && m.anim.isPlaying && st.enabled && st.speed > 0f) nearOk++; else { nearStill++; bad.Add(h.sp.Name + " near (" + (m.clip ?? "no clip") + ")"); }
					}
					else
					{
						string c = vis.flips.Count > 0 ? Clip(h, i, vis, null, 0, out float sp) : null;
						if (c != null && vis.flips.ContainsKey(c)) farFlip++; else { farStill++; bad.Add(h.sp.Name + " far"); }
					}
				}
			}
			return "moving animals: " + nearOk + " near animating, " + nearStill + " near frozen, " + farFlip + " far animating, " + farStill + " far frozen" + (bad.Count > 0 ? " (frozen: " + string.Join(", ", bad.ToArray()) + ")" : "");
		}

		// the states of a species' animals within 150 m of a point
		internal string TestStates(string species, Vector3d at)
		{
			var c = new Dictionary<AnimalState, int>();
			int fast = 0, n = 0;
			foreach (LiveHerd h in herds)
			{
				if (h.sp.Name != species) continue;
				for (int i = 0; i < h.herd.A.Length; i++)
				{
					Animal a = h.herd.A[i];
					if (!a.Alive || (AnimalWorld(h, i) - at).magnitude > 150) continue;   // the animals, not the herd's drifting anchor
					n++;
					c[a.State] = c.TryGetValue(a.State, out int k) ? k + 1 : 1;
					if (a.Speed > h.sp.Stats.TrotSpeed) fast++;
				}
			}
			var parts = new List<string>();
			foreach (var kv in c) parts.Add(kv.Key + " " + kv.Value);
			return n + " " + species + " (" + string.Join(", ", parts.ToArray()) + "), " + fast + " faster than a trot";
		}

		internal void TestHear(CelestialBody b, Vector3d at, double level)
		{
			Project(b, b.GetLatitude(at), b.GetLongitude(at), out double x, out double y);
			eco.Hear(x, y, level, false);
		}

		internal int TestMakeHungry()
		{
			int n = 0;
			foreach (LiveHerd h in herds) if (h.sp.Stats.Diet == Diet.Predator) { h.herd.Hunger = 0; n++; }
			return n;
		}

		internal int TestCount(AnimalState s)
		{
			int n = 0;
			foreach (LiveHerd h in herds) foreach (Animal a in h.herd.A) if (a.Alive && a.State == s) n++;
			return n;
		}

		// all of a flying species up at its height, on their way
		internal void TestAloft(string species)
		{
			foreach (LiveHerd h in herds) if (h.sp.Name == species) for (int i = 0; i < h.herd.A.Length; i++) { ref Animal a = ref h.herd.A[i]; a.State = AnimalState.Fly; a.Z = h.sp.Stats.FlyHeight; a.Speed = h.sp.Stats.FlySpeed; }
		}

		internal bool TestChaser(out Func<Vector3d> at, AnimalState state = AnimalState.Chase, int herdMin = 1, bool landOnly = false, string species = null)
		{
			at = null;
			foreach (LiveHerd h in herds)
				if ((!landOnly || h.sp.Stats.Medium == Medium.Land) && (species == null || h.sp.Name == species))
				for (int i = 0; i < h.herd.A.Length; i++)
					if (h.herd.A[i].Alive && h.herd.A[i].State == state && h.herd.A.Count(a => a.Alive && a.State == state) >= herdMin)
					{
						LiveHerd hh = h; int ii = i;
						at = () => AnimalWorld(hh, ii);
						return true;
					}
			return false;
		}

		internal List<string> TestNear()
		{
			var r = new List<string>();
			foreach (LiveHerd h in herds)
				for (int i = 0; i < h.near.Length; i++)
				{
					NearModel m = h.near[i];
					if (m == null) continue;
					r.Add(h.sp.Name + "#" + i + " " + h.herd.A[i].State + " " + h.herd.A[i].Speed.ToString("F1", CultureInfo.InvariantCulture) + " m/s clip " + (m.clip ?? "-") + (m.anim != null && m.anim.isPlaying ? " playing" : " NOT playing"));
				}
			return r;
		}
	}
}
