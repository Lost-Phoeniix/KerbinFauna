using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using KerbinFauna.Logic;
using KSP.UI.Screens;
using UnityEngine;
using UnityEngine.Rendering;

namespace KerbinFauna
{
	public sealed partial class FaunaWorld
	{
		// The creature editor: a button at the side of KSP's main menu. Takes a .glb model, gives its clips their parts, makes its levels of
		// detail, shows it walking on moving ground as the game will (the same LoadVisual, Clip and Pose), and saves it as a folder anyone can
		// install; several saved ones build into an animal pack for SpaceDock and CKAN.
		// The creature being edited is its own FAUNA_SPECIES node: every control reads and writes that, so saving is writing it out.
		[KSPAddon(KSPAddon.Startup.MainMenu, false)]
		public sealed partial class CreatureEditor : MonoBehaviour
		{
			const int Layer = 8;   // as the Bestiary's card pictures: the stage has its own camera and lights on it
			const string Lock = "KerbinFaunaCreatureEditor";
			const float Panel = 496f;
			static readonly string[] tabs = { "Model", "Animations", "Performance", "Behaviour", "Home", "Save", "Config text", "Sounds" };
			static readonly int[] steps = { 0, 1, 3, 4, 5 };   // the way through; the other three are optional
			static readonly string[] tags = { "grassland", "upland", "mountain", "desert", "badland", "tundra", "shore", "ice", "forest", "swamp", "ocean" };
			static string GameData => Path.Combine(KSPUtil.ApplicationRootPath, "GameData");

			internal static CreatureEditor Instance;
			internal bool open;
			// what the editor says at the foot of the panel, and how: a remark, done, needs you, went wrong
			enum Tone { Info, Good, Needs, Bad }
			Tone tone; string message = "";
			internal string status { get { return message; } set { message = value ?? ""; tone = Tone.Info; } }
			void Say(string what, Tone how) { status = what; tone = how; }
			Action next;   // a button's work, done after the window is drawn: it may change what the window shows
			// the creature
			internal ConfigNode node;
			string file;   // its .glb
			GlbModel model; Mesh[][] lod; Visual vis; SpeciesDef def;
			string modelKey, lodKey, done;   // what the model, its levels and the whole were last made from
			Bounds natural;   // the standing model, turned, before scaling
			float lift;       // m: raised or sunk by hand
			List<string> warnings = new List<string>();
			string worlds = ""; readonly HashSet<string> livesOn = new HashSet<string>(), noRoom = new HashSet<string>();   // bodyNames; noRoom: at home there, but no place fits its limits
			readonly List<ConfigNode> undo = new List<ConfigNode>(); ConfigNode last;
			// the stage
			GameObject arrow; Mesh front; Material yellow;   // where its front is, while the Model tab is open
			GameObject stage, ground, kerbal; Camera cam; Light sun; Material soil, green, red; Texture2D soilTex;
			readonly List<Camera> camsOff = new List<Camera>(); readonly List<Light> lightsOff = new List<Light>();
			Color ambient; AmbientMode mode; bool fog;
			internal float slope;   // degrees, uphill ahead
			Quaternion Tilt => Quaternion.Euler(-slope, 0f, 0f);
			float Rise => Mathf.Tan(slope * Mathf.Deg2Rad);
			internal float yaw = 120f, zoom = 1f, pitch = 12f; float way, light = 50f, square = 1f;
			// what plays
			internal string role = "walk";
			internal bool side;
			string solo; float soloAt; bool paused, herding, cutting, typing; double herdTime;
			LiveHerd one, many; readonly Ecosystem world = new Ecosystem();
			float share; int shown;
			BirdFlock birds; FishSchool fishes; Vector3 mid; float wide, scared; readonly Vector4[] threat = new Vector4[1];   // the swarm on the stage: its middle (its own frame) and radius, eased
			bool Swarming => birds != null || fishes != null;
			// speed tests of this creature in this number (triedOn): the triangles and what it cost
			readonly List<int> triedWith = new List<int>(); readonly List<double> triedMs = new List<double>(); string triedOn;
			internal float target = 1f; internal bool testing; bool hidden; Action untest;
			readonly Dictionary<string, List<GaitProbe.Contact>[]> feet = new Dictionary<string, List<GaitProbe.Contact>[]>();   // per clip and 1/32 of its cycle
			readonly List<GameObject> marks = new List<GameObject>();
			internal float slide = -1f;   // how far off the ground's speed the planted feet of the clip that plays are, on average
			// the window
			internal int tab; internal Vector2 scroll; Vector2 scroll2; float ui = 1f; 
			string picking = "idle", cutName = "", sure;   // picking: the action the Animations page is about, the one the preview plays
			ConfigNode basis;   // the animal as opened, or as copied from another: what a slider's mark and "Reset" go back to
			readonly HashSet<string> opened = new HashSet<string>();   // the folds that are open
			bool Opened(string id) => opened.Contains(id);
			void Opened(string id, bool on) { if (on) opened.Add(id); else opened.Remove(id); }
			readonly HashSet<int> seen = new HashSet<int>(); int step;   // pages visited, and the last of the steps
			float cutA, cutB = 1f; internal string folder = "MyAnimals";
			internal string packName = "", packVersion = "1.0.0", packAuthor = "";
			internal bool browsing, choosing, swap; internal string soundFor;   // the sound a file is being chosen for; null: a model
			static string modelDir, soundDir; string dir { get => soundFor != null ? soundDir : modelDir; set { if (soundFor != null) soundDir = value; else modelDir = value; } }   // each its own last folder
			string[] dirs = new string[0], files = new string[0];
			readonly HashSet<string> packed = new HashSet<string>();
			List<CfgNode> others; List<ConfigNode> mine;   // read again after a save

			void Awake() { Instance = this; GameEvents.onGUIApplicationLauncherReady.Add(AddButton); if (ApplicationLauncher.Ready) AddButton(); }
			void OnDestroy()
			{
				if (open) Close(); if (Instance == this) Instance = null;
				GameEvents.onGUIApplicationLauncherReady.Remove(AddButton); if (button != null && ApplicationLauncher.Instance != null) ApplicationLauncher.Instance.RemoveModApplication(button);
				if (icon != null) Destroy(icon);
			}

			// in KSP's own bar at the edge of the main menu
			ApplicationLauncherButton button; Texture2D icon;
			void AddButton()
			{
				if (button != null) return; if (icon == null) icon = Finder.Paw();
				button = ApplicationLauncher.Instance.AddModApplication(() => { if (InputLockManager.IsLocked(ControlTypes.MAIN_MENU)) button.SetFalse(false); else if (!open) next = Open; }, () => { }, null, null, null, null, ApplicationLauncher.AppScenes.MAINMENU, icon);
			}

			// ---- open and close ----

			internal void Open()
			{
				open = true;
				InputLockManager.SetControlLock(ControlTypes.MAIN_MENU, Lock);
				try { if (!File.Exists(PluginFile("unsaved.cfg")) && Directory.Exists(PluginFile("Sounds"))) Directory.Delete(PluginFile("Sounds"), true); }   // copies of sounds that were tried: only unsaved work still needs them
				catch (Exception e) { Debug.LogWarning("[KerbinFauna] creature editor: old sound copies stay: " + e.Message); }
				foreach (Camera c in Camera.allCameras) { c.enabled = false; camsOff.Add(c); }   // the menu's buttons are clicked through its cameras
				foreach (Light l in FindObjectsOfType<Light>()) if (l.enabled) { l.enabled = false; lightsOff.Add(l); }
				ambient = RenderSettings.ambientLight; mode = RenderSettings.ambientMode; fog = RenderSettings.fog; RenderSettings.fog = false; RenderSettings.ambientMode = AmbientMode.Flat;
				stage = new GameObject("kfStage");
				Camera Eye(string name, float depth)
				{
					Camera c = new GameObject(name).AddComponent<Camera>(); c.transform.SetParent(stage.transform, false);
					c.clearFlags = CameraClearFlags.SolidColor; c.backgroundColor = Color.black; c.cullingMask = 0; c.depth = depth; c.renderingPath = RenderingPath.Forward; return c;
				}
				Eye("kfStageBlack", 99f);   // behind the panel
				cam = Eye("kfStageCamera", 100f); cam.cullingMask = 1 << Layer; cam.backgroundColor = new Color(0.50f, 0.62f, 0.74f); cam.fieldOfView = 40f;
				sun = new GameObject("kfStageSun").AddComponent<Light>(); sun.transform.SetParent(stage.transform, false); sun.type = LightType.Directional; sun.cullingMask = 1 << Layer; sun.shadows = LightShadows.Soft;
				Shader sh = Creature() ?? Shader.Find("Standard");
				Material Plain(Color c) { var m = new Material(sh) { color = c }; m.SetFloat("_Glossiness", 0f); return m; }
				soilTex = Soil(); soil = Plain(Color.white); soil.mainTexture = soilTex;
				ground = Shape(PrimitiveType.Quad, soil, Vector3.zero, new Vector3(400f, 400f, 1f), stage); ground.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
				arrow = new GameObject("kfFront"); arrow.transform.SetParent(stage.transform, false); arrow.layer = Layer;
				arrow.AddComponent<MeshFilter>().sharedMesh = front = new Mesh { vertices = new[] { new Vector3(-0.5f, 0f, 0f), new Vector3(0f, 0f, 1f), new Vector3(0.5f, 0f, 0f) }, triangles = new[] { 0, 1, 2 }, normals = new[] { Vector3.up, Vector3.up, Vector3.up } };
				arrow.AddComponent<MeshRenderer>().sharedMaterial = yellow = Plain(new Color(1f, 0.8f, 0.1f));
				green = Plain(new Color(0.1f, 0.8f, 0.2f)); red = Plain(new Color(0.95f, 0.15f, 0.1f));
				kerbal = new GameObject("kfKerbal"); kerbal.transform.SetParent(stage.transform, false);   // as tall as one: 1 m with the helmet
				Shape(PrimitiveType.Capsule, soil, new Vector3(0f, 0.3f, 0f), new Vector3(0.36f, 0.3f, 0.3f), kerbal).GetComponent<MeshRenderer>().material = Plain(new Color(0.5f, 0.5f, 0.5f));
				Shape(PrimitiveType.Sphere, soil, new Vector3(0f, 0.74f, 0f), new Vector3(0.48f, 0.5f, 0.46f), kerbal).GetComponent<MeshRenderer>().material = Plain(new Color(0.5f, 0.5f, 0.5f));
				if (visuals == null) visuals = new Dictionary<SpeciesDef, Visual>();
				mine = null; others = null; zoo = null; speeds = null; draft = null;
				done = null; last = null;
			}

			internal void Close()
			{
				Footing(false); open = false; if (button != null) button.SetFalse(false);
				InputLockManager.RemoveControlLock(Lock);
				StopAllCoroutines(); looking2 = mapping = reading = false; untest?.Invoke(); untest = null; testing = hidden = false;
				Drop(); FreeLods();
				if (model != null) { model.Dispose(); model = null; modelKey = null; }
				ClearStage(); if (stage != null) Destroy(stage);
				marks.Clear();
				foreach (UnityEngine.Object o in new UnityEngine.Object[] { soilTex, soil, green, red, front, yellow, map }) if (o != null) Destroy(o);
				foreach (Camera c in camsOff) if (c != null) c.enabled = true;
				foreach (Light l in lightsOff) if (l != null) l.enabled = true;
				camsOff.Clear(); lightsOff.Clear();
				RenderSettings.ambientMode = mode; RenderSettings.ambientLight = ambient; RenderSettings.fog = fog;
			}

			static GameObject Shape(PrimitiveType t, Material m, Vector3 at, Vector3 size, GameObject under)
			{
				GameObject g = GameObject.CreatePrimitive(t);
				DestroyImmediate(g.GetComponent<Collider>());
				g.layer = Layer; g.transform.SetParent(under.transform, false); g.transform.localPosition = at; g.transform.localScale = size;
				MeshRenderer r = g.GetComponent<MeshRenderer>(); r.sharedMaterial = m; r.reflectionProbeUsage = ReflectionProbeUsage.Off;
				return g;
			}

			// ten by ten squares, each a little different: the ground can be seen moving
			static Texture2D Soil()
			{
				const int n = 320, cell = 32;
				var rnd = new System.Random(5); var px = new Color[n * n]; var tone = new float[100];
				for (int i = 0; i < 100; i++) tone[i] = 0.9f + 0.2f * (float)rnd.NextDouble();
				for (int y = 0; y < n; y++)
					for (int x = 0; x < n; x++)
					{
						float k = tone[y / cell * 10 + x / cell] * (0.94f + 0.12f * (float)rnd.NextDouble()) * (x < 2 || y < 2 ? 0.5f : x % cell == 0 || y % cell == 0 ? 0.75f : 1f);
						px[y * n + x] = new Color(0.36f * k, 0.40f * k, 0.24f * k);
					}
				var t = new Texture2D(n, n, TextureFormat.RGB24, true) { wrapMode = TextureWrapMode.Repeat, anisoLevel = 8 };
				t.SetPixels(px); t.Apply(true);
				return t;
			}

			// ---- the creature ----

			internal void Import(string path)
			{
				try
				{
					GlbModel g = GlbModel.Load(path, Creature() ?? Shader.Find("Standard"));
					Drop(); FreeLods();
					if (model != null) model.Dispose();
					model = g; modelKey = null; file = path; Watch(path); lift = 0f; fresh = true; undo.Clear(); solo = null; herding = side = false;
					string title = Plain(g.Title.Trim().Length > 0 ? g.Title : Path.GetFileNameWithoutExtension(path)), id = Creator.Id(title);
					node = new ConfigNode("FAUNA_SPECIES");
					foreach (string kv in new[] { "name=" + (id.Length > 0 ? id : "Creature"), "title=" + title, "diet=grazer", "activity=day", "medium=land", "size=1, 1, 1", "mass=50", "herdMin=3", "herdMax=8", "spread=20", "fleeRadius=60",
						"author=" + Plain(g.Author), "licence=" + Plain(g.Licence), "source=" + Plain(g.Source) }) node.AddValue(kv.Substring(0, kv.IndexOf('=')), kv.Substring(kv.IndexOf('=') + 1));
					ConfigNode m = node.AddNode("MODEL"), a = m.AddNode("ANIMATION"), h = node.AddNode("HABITAT");
					m.AddValue("glb", "(not saved yet)"); m.AddValue("rotation", "0, 0, 0"); m.AddValue("lods", Levels);
					Dictionary<string, string> guess = Creator.Guess(g.Clips);
					foreach (var kv in guess) a.AddValue(kv.Key, kv.Value);
					bool water = guess.ContainsKey("swim") && !guess.ContainsKey("walk");
					if (water) node.SetValue("medium", "water");
					else if (guess.ContainsKey("fly")) { node.SetValue("medium", "air"); node.AddValue("flight", guess.ContainsKey("walk") ? "sometimes" : "always"); }
					h.AddValue("tags", water ? "ocean" : "grassland"); h.AddValue("density", "0.1");
					modelKey = Key();
					string back = string.Join(", ", Backdrops().ToArray());
					if (back.Length > 0) { m.AddValue("hide", back); Load(); }
					Measure();
					if (guess.TryGetValue("walk", out string walk))
					{
						// made facing another way, it would walk sideways
						GameObject probe = Instantiate(model.Prefab);
						float off = GaitProbe.Measure(probe, probe.GetComponent<Animation>(), walk).Off;
						DestroyImmediate(probe);
						if (off != 0f) Turn(0f, -off, 0f);
					}
					if (g.Triangles > 8000) { Keep(8000); g.Notes.Add("Simplified from " + g.Triangles.ToString("#,0") + " triangles to 8,000, so that a herd doesn't slow the game. Change it under Performance."); }
					float made = natural.size.z;
					Size(made > 0.05f && made < 30f ? made : 1.5f);   // the size it was made in, if that is an animal's; else (centimetres, inches) a deer's
					node.SetValue("mass", N(Heft(Catalogue.Vec(node.GetValue("size")))));
					if (back.Length > 0) g.Notes.Add("Hidden, because it looks like a stand: " + back + ". Show it again on this page if it belongs to the animal.");
					if (g.Clips.Any(x => x.ToLowerInvariant().Contains("attack") || x.ToLowerInvariant().Contains("bite"))) g.Notes.Add("It has attack animations. If it hunts, choose \"other animals\" under Behaviour.");
					role = picking = guess.ContainsKey("walk") ? "walk" : water ? "swim" : guess.ContainsKey("fly") ? "fly" : "idle";
					if (g.Clips.Count == 0) { TakeRoot(true); g.Notes.RemoveAll(x => x.StartsWith("This model has no ")); g.Notes.Add("It has no animations, so it was taken for a plant. If it is an animal, say so under Behaviour, and use a model with a walking animation."); }
					Fresh(); done = null; last = null; status = string.Join(" ", g.Notes.ToArray());
					Rebuild();
				}
				catch (Exception e) { Failed(e); }
			}

			// another animal is open: from the first step
			void Fresh() { zoom = 1f; tab = step = 0; scroll = Vector2.zero; seen.Clear(); opened.Clear(); basis = null; dry = null; replaceOld = false; text = textSaid = null; }

			// the samples (CREDITS.md): a land animal, a bird (the flitter) and a fish (the lumenfin's model, its clip named swim): file, author, licence, source, what to try
			static readonly string[][] samples = {
				new[] { "Sample creature", "Ryzom / Winch Gate Property Ltd.", "CC BY-SA 3.0", "ryzom.com", "Press the actions under the preview, then go through the steps." },
				new[] { "Sample bird", "Ryzom / Winch Gate Property Ltd.", "CC BY-SA 3.0", "ryzom.com", "A swarm: it flies, lands and takes off. \"Trees\" under the preview (with Parallax) gives it a wood to roost in." },
				new[] { "Sample fish", "BlueMesh", "CC BY 4.0", "sketchfab.com/3d-models/paracheirodon-innesi---tetra-neon-2fabf5db754746b7b81ebfa0bbe99161", "A swarm in the sea, as the game draws it there. \"Scare them\" makes it burst." } };
			static string Sample(int k) => Path.Combine(GameData, "KerbinFauna/Sample/" + samples[k][0] + ".glb");
			internal void TrySample(int k = 0)
			{
				string[] s = samples[k];
				Import(Sample(k)); if (node == null) return;
				node.SetValue("title", s[0], true); node.SetValue("author", s[1], true); node.SetValue("licence", s[2], true); node.SetValue("source", s[3], true); fresh = true;
				if (k > 0) Many(k == 1 ? 1000 : 5000);   // the swarm the Behaviour tab's switch starts
				status = "A " + s[0].Substring(7) + " to try things with. " + s[4];
			}

			// stiff parts bigger than the whole animated body: the slab or sphere a model was shown on. Measured with it, the animal came out too small
			List<string> Backdrops()
			{
				GameObject probe = Instantiate(model.Prefab);
				MeshFilter[] stiff = probe.GetComponentsInChildren<MeshFilter>(true).Where(f => f.sharedMesh != null && f.GetComponent<MeshRenderer>() != null).ToArray();
				List<DrawPart> parts = Snapshot(probe, null);   // the stiff ones first, in this order
				float Big(List<DrawPart> l) { Vector3 e = Extent(l); return Mathf.Max(e.x, e.y, e.z); }
				float body = Big(parts.Skip(stiff.Length).ToList());
				var r = new List<string>();
				if (body > 0f) for (int i = 0; i < stiff.Length; i++) if (Big(parts.GetRange(i, 1)) > body) r.Add(stiff[i].name);
				Free(parts, true); DestroyImmediate(probe);
				return r;
			}

			const string Levels = "0.5, 0.2, 0.05";

			internal void Edit(ConfigNode n, string from = null)
			{
				ConfigNode was = node; string wasFile = file; float wasLift = lift;
				try
				{
					node = n.CreateCopy(); string glb = Home(node) ?? ""; file = Variant ? null : from ?? Path.Combine(GameData, glb); Watch(Variant ? null : from);
					Load(); Measure(); ReadLift();
					if (glb.Contains("/")) folder = Creator.Id(glb.Split('/')[0]); fresh = from == null; saved = null; undo.Clear(); done = null; last = null; solo = null; herding = side = false; status = "";
					ConfigNode a = node.GetNode("MODEL").GetNode("ANIMATION"); role = picking = new[] { "walk", "swim", "fly" }.FirstOrDefault(r => a?.HasValue(r) == true) ?? "idle";
					Fresh(); foreach (int k in steps) if (from == null) seen.Add(k);   // saved before: nothing new to go through
					Rebuild();
				}
				catch (Exception e) { node = was; file = wasFile; lift = wasLift; done = null; Failed(e); }
			}

			// another file for the same creature (the model exported again): all settings stay
			internal void Swap(string path)
			{
				string was = file; float length = Length;
				try
				{
					file = path; Watch(path); modelKey = null; Load(); if (model.Triangles > 8000 && !node.GetNode("MODEL").HasValue("triangles")) Keep(8000); Measure(); Size(length); done = null;   // the same path may hold a newer file
					ConfigNode a = node.GetNode("MODEL").GetNode("ANIMATION"); var lost = new List<string>();
					if (a != null) foreach (string r in Creator.Roles) if (a.HasValue(r) && !model.Clips.Contains(a.GetValue(r))) { lost.Add(means[r] + " (" + a.GetValue(r) + ")"); a.RemoveValue(r); }
					Say("The new model is in, the settings stay." + (lost.Count > 0 ? " It no longer has the animations for: " + string.Join(", ", lost.ToArray()) + "." : "") + " Save to keep it.", lost.Count > 0 ? Tone.Needs : Tone.Good);
				}
				catch (Exception e) { file = was; modelKey = null; try { Load(); Measure(); } catch (Exception x) { Debug.LogWarning("[KerbinFauna] creature editor: " + x); } done = null; Failed(e); }
			}

			// the file the model came from: exported again (Blender), it comes in by itself
			string watched; DateTime watchedAt; float nextLook;
			void Watch(string path) { watched = path; watchedAt = path != null && File.Exists(path) ? File.GetLastWriteTimeUtc(path) : default(DateTime); }
			void Reexported()
			{
				if (watched == null || node == null || Time.unscaledTime < nextLook || !File.Exists(watched)) return;
				nextLook = Time.unscaledTime + 1f; DateTime t = File.GetLastWriteTimeUtc(watched);
				if (t == watchedAt || (DateTime.UtcNow - t).TotalSeconds < 1) return;   // unchanged, or still being written
				Swap(watched); status = "The model file changed: loaded again. " + status;
			}

			void ReadLift()
			{
				ConfigNode m = node.GetNode("MODEL"); double[] off = Catalogue.Vec(m.GetValue("offset"));
				lift = off != null && off.Length == 3 ? (float)off[1] + natural.min.y * F(m, "scale", 1f) : 0f;
			}

			void Failed(Exception e)
			{
				Say(e is InvalidDataException || e is IOException || e is UnauthorizedAccessException ? e.Message : "That didn't work: " + e.Message + " (more in KSP.log)", Tone.Bad);
				Debug.LogWarning("[KerbinFauna] creature editor: " + e);
			}

			// text that survives a .cfg: there "//" starts a comment and braces a node
			static string Plain(string s) => s.Replace("https://", "").Replace("http://", "").Replace("//", "/").Replace("{", "(").Replace("}", ")").Replace("\n", " ").Replace("\r", "").TrimStart();

			string Key() { ConfigNode m = node.GetNode("MODEL"); return file + "|" + m.GetValue("hide") + "|" + m.GetValue("tint") + "|" + string.Join("|", m.GetNodes("CLIP").Select(c => c.ToString()).ToArray()); }

			// the model as MODEL says: read again only when a cut, a hidden part or the tint changed
			void Load()
			{
				ConfigNode m = node.GetNode("MODEL");
				string key = Key();
				if (model != null && modelKey == key)
				{
					int most = int.TryParse(m.GetValue("triangles"), out int t) ? t : int.MaxValue;
					if (most != model.Asked) { Drop(); FreeLods(); model.Reduce(most); }
					return;
				}
				GlbModel g = Variant ? Borrow(m) : Glb(Copy(m, ""), file, true);
				Drop(); FreeLods();
				if (model != null) model.Dispose();
				model = g; modelKey = key;
			}

			// a variant of one of ours: no model file of its own, the bundle's model (MODEL bundle, asset) with its tint
			internal bool Variant => node != null && OwnGlb(node) == null;
			GlbModel Borrow(ConfigNode m)
			{
				if (m.GetValue("glb") != null) return Glb(Copy(m, ""), Path.Combine(GameData, m.GetValue("glb")), true);   // one of our plants
				GameObject a = Bundle(m.GetValue("bundle") ?? "")?.LoadAsset<GameObject>(m.GetValue("asset") ?? "");
				if (a == null) throw new IOException("Our model " + m.GetValue("asset") + " isn't there: is fauna.bundle in GameData/KerbinFauna?");
				GlbModel g = GlbModel.FromPrefab(a, Called(node));
				double[] tint = Catalogue.Vec(m.GetValue("tint"));
				if (tint != null && tint.Length == 3) foreach (Renderer r in g.Prefab.GetComponentsInChildren<Renderer>(true)) foreach (Material mt in r.sharedMaterials) if (mt != null) mt.color *= new Color((float)tint[0], (float)tint[1], (float)tint[2]);
				return g;
			}

			internal void MakeVariant(ConfigNode stock)
			{
				ConfigNode was = node; string wasFile = file; float wasLift = lift;
				try
				{
					node = stock.CreateCopy(); node.SetValue("title", Called(stock) + " variant", true); node.SetValue("name", Creator.Id(Called(stock)) + "Variant", true);
					ConfigNode m = node.GetNode("MODEL"); m.RemoveValue("home"); if (!Variant) m.RemoveValue("glb");
					file = null; Watch(null); modelKey = null; Load(); Measure(); ReadLift();
					fresh = true; saved = null; undo.Clear(); done = null; last = null; solo = null; herding = side = false; Fresh();
					role = picking = m.GetNode("ANIMATION")?.HasValue("walk") == true ? "walk" : m.GetNode("ANIMATION")?.HasValue("swim") == true ? "swim" : m.GetNode("ANIMATION")?.HasValue("fly") == true ? "fly" : "idle";
					Rebuild();
					status = "Your own " + Called(stock) + ": change its name, colour, size, behaviour and home, then save it. The original stays as it is.";
				}
				catch (Exception e) { node = was; file = wasFile; lift = wasLift; done = null; Failed(e); }
			}
			internal bool varying { get { return Opened("ours"); } set { Opened("ours", value); } }   // the list of ours to make a variant of

			// the box round the standing model, turned as MODEL says
			void Measure()
			{
				GameObject probe = Instantiate(model.Prefab);
				Animation pa = probe.GetComponent<Animation>();
				ConfigNode a = node.GetNode("MODEL").GetNode("ANIMATION");
				string clip = new[] { "idle", "walk", "swim", "fly" }.Select(r => a?.GetValue(r)).FirstOrDefault(c => c != null && pa != null && pa[c] != null);
				if (clip != null) { AnimationState st = pa[clip]; st.enabled = true; st.weight = 1f; st.normalizedTime = 0f; pa.Sample(); st.enabled = false; }
				Vector3 lo = Vector3.one * float.MaxValue, hi = -lo;
				List<DrawPart> parts = Snapshot(probe, null);
				foreach (DrawPart p in parts)
				{
					Matrix4x4 w = Matrix4x4.Rotate(Turned()) * p.local;
					foreach (Vector3 v in p.mesh.vertices) { Vector3 q = w.MultiplyPoint3x4(v); lo = Vector3.Min(lo, q); hi = Vector3.Max(hi, q); }
				}
				Free(parts, true);
				DestroyImmediate(probe);
				natural.SetMinMax(lo, hi);
			}

			Quaternion Turned() { double[] r = Catalogue.Vec(node.GetNode("MODEL").GetValue("rotation")); return r != null && r.Length == 3 ? Quaternion.Euler((float)r[0], (float)r[1], (float)r[2]) : Quaternion.identity; }
			float Length { get { double[] s = Catalogue.Vec(node.GetValue("size")); return s != null && s.Length == 3 ? (float)s[2] : 1f; } }

			static float Heft(double[] s) => Mathf.Max(0.02f, (float)(100 * s[0] * s[1] * s[2]));   // a deer's box, 0.5 x 1.3 x 1.6 m, holds about 100 kg

			// so long from nose to tail, feet on the ground, middle over its place
			internal void Size(float length)
			{
				float s = length / Mathf.Max(natural.size.z, 1e-5f);
				var at = new Vector3(-natural.center.x * s, -natural.min.y * s + lift, -natural.center.z * s);
				ConfigNode m = node.GetNode("MODEL");
				double[] old = Catalogue.Vec(node.GetValue("size")); float mass = F(node, "mass", 0f);
				bool follows = old != null && old.Length == 3 && Mathf.Abs(mass - Heft(old)) < 0.03f * mass;   // not set by hand
				node.SetValue("size", N(natural.size.x * s) + ", " + N(natural.size.y * s) + ", " + N(length), true);
				if (follows) node.SetValue("mass", N(Heft(Catalogue.Vec(node.GetValue("size")))), true);
				m.SetValue("scale", s.ToString("G5", CultureInfo.InvariantCulture), true);
				m.SetValue("offset", N(at.x) + ", " + N(at.y) + ", " + N(at.z), true);
				if (vis != null && vis.prefab != null) vis.fix = Matrix4x4.TRS(at, Turned(), Vector3.one * s);   // at once, while the slider moves
			}

			void Turn(float x, float y, float z)
			{
				ConfigNode m = node.GetNode("MODEL"); Vector3 e = (Quaternion.Euler(x, y, z) * Turned()).eulerAngles;
				m.SetValue("rotation", N(e.x) + ", " + N(e.y) + ", " + N(e.z), true);
				Measure(); Size(natural.size.z * F(m, "scale", 1f));   // another side is the length now: the model stays as big
			}

			// after a change (once the mouse lets go): the creature made anew, as the game makes it at load
			internal void Rebuild()
			{
				if (node.ToString() == done) return;
				if (last != null) { undo.Add(last); if (undo.Count > 50) undo.RemoveAt(0); }
				try
				{
					float length = Length;
					Load(); Measure(); Size(length);
					ConfigNode m = node.GetNode("MODEL");
					foreach (ConfigNode h in node.GetNodes("HABITAT"))
						if (node.GetValue("medium") == "water") h.SetValue("maxAltitude", N(-F(node, "swimDepth", 6f) - 6f), true);   // water deep enough for it
						else if (F(h, "maxAltitude", 0f) < 0f && node.GetValue("seaFloor") != "true") h.RemoveValue("maxAltitude");   // a sea-floor walker keeps its depth
					Drop();
					if (node.GetValue("medium") != "air" || node.GetValue("diet") == "predator") { m.RemoveValue("flock"); NoMigration(m); } if (node.GetValue("medium") != "water") m.RemoveValue("school");
					string key = modelKey + "|" + m.GetValue("triangles") + "|" + m.GetValue("lods");
					if (lodKey != key)
					{
						FreeLods();
						double[] shares = Catalogue.Vec(m.GetValue("lods"));
						if (shares != null) lod = Lods.Build(model.Prefab, shares);
						lodKey = key;
					}
					var c = new Catalogue();
					c.Load(new[] { Copy(node, "") }.Concat(Plants().Where(p => Catalogue.Norm(p.Get("name")) == Catalogue.Norm(node.GetValue("livesAt")) && p.Get("name") != node.GetValue("name"))), Nodes("FAUNA_BIOMES"), null);   // and the plant it lives at
					warnings = c.Warnings.Where(w => !w.Contains("is not installed")).ToList();
					def = c.Species[0]; known = c;
					Homes();
					vis = LoadVisual(def, model.Prefab, lod);
					visuals[def] = vis;
					foreach (string n in new[] { vis.walk, vis.run, vis.stalk }) if (n != null && !feet.ContainsKey(n)) Feet(n);
					one = Band(1);
					if (herding) Gather();
				}
				catch (Exception e) { Failed(e); }
				last = node.CreateCopy(); done = node.ToString(); if (basis == null) basis = last;
				if (fresh) { fresh = false; saved = done; }
				Draft();
			}

			// what isn't saved yet is kept in a file too: a crash, or leaving by mistake, loses nothing
			string saved; bool fresh; internal Action leaving;
			internal bool Unsaved => node != null && done != null && done != saved;
			static string PluginFile(string name) => Path.Combine(GameData, "KerbinFauna/PluginData/" + name);
			void Draft()
			{
				try
				{
					if (!Unsaved) { if (File.Exists(PluginFile("unsaved.cfg"))) File.Delete(PluginFile("unsaved.cfg")); return; }
					var root = new ConfigNode(); root.AddValue("file", file ?? ""); root.AddNode(node.CreateCopy());
					Directory.CreateDirectory(PluginFile("")); root.Save(PluginFile("unsaved.cfg"));
				}
				catch (Exception e) { Debug.LogWarning("[KerbinFauna] creature editor: no copy of unsaved work: " + e.Message); }
			}
			ConfigNode Kept() { ConfigNode d = File.Exists(PluginFile("unsaved.cfg")) ? ConfigNode.Load(PluginFile("unsaved.cfg")) : null; ConfigNode m = d?.GetNode("FAUNA_SPECIES")?.GetNode("MODEL"); return m != null && (OwnGlb(d.GetNode("FAUNA_SPECIES")) == null || File.Exists(d.GetValue("file") ?? "")) ? d : null; }   // a variant of ours has no file

			// asks first if there is unsaved work
			internal void Leave(Action go) { if (Unsaved) leaving = go; else go(); }

			void Undo()
			{
				if (undo.Count == 0) return;
				node = undo[undo.Count - 1]; undo.RemoveAt(undo.Count - 1);
				last = null; done = null;
				try { Load(); Measure(); ReadLift(); } catch (Exception e) { Failed(e); }
				Rebuild();
			}

			// meshes made for these parts (not the model's or its levels' own) and, with mats, their copies of the materials
			void Free(List<DrawPart> parts, bool mats)
			{
				var keep = new HashSet<Mesh>();
				foreach (MeshFilter f in model.Prefab.GetComponentsInChildren<MeshFilter>(true)) keep.Add(f.sharedMesh);
				if (lod != null) foreach (Mesh[] l in lod) foreach (Mesh x in l) keep.Add(x);
				foreach (DrawPart p in parts) { if (!keep.Contains(p.mesh)) Destroy(p.mesh); if (mats) foreach (Material mt in p.mats) if (mt != null) Destroy(mt); }
			}

			// what stands on the stage goes, with the meshes baked for it
			void Drop()
			{
				Still(); Wood(false); Disband(one); Disband(many); one = many = null; world.Members.Clear(); feet.Clear(); vis?.swarm?.Dispose(); Unpaint();
				if (vis != null) while (vis.pool.Count > 0) { NearModel m = vis.pool.Pop(); if (m.go != null) Destroy(m.go); }
				if (vis != null && model != null) foreach (Level l in vis.levels) { Free(l.parts, l == vis.levels[0]); if (l.poses != null) Destroy(l.poses); else foreach (Flip f in l.flips.Values) foreach (List<DrawPart> frame in f.frames) Free(frame, false); }
				if (def != null && visuals != null) visuals.Remove(def);
				vis = null; def = null; foreach (GameObject g in marks) if (g != null) g.SetActive(false);
			}

			static void Disband(LiveHerd h) { if (h != null) foreach (NearModel m in h.near) if (m?.go != null) Destroy(m.go); }

			void FreeLods()
			{
				if (lod != null) foreach (Mesh[] l in lod.Skip(1)) foreach (Mesh m in l) if (m != null) Destroy(m);
				lod = null; lodKey = null;
			}

			LiveHerd Band(int n)
			{
				var h = new LiveHerd { sp = def, member = new Ecosystem.Member { Herd = new Herd(def.Stats, n, 1, 0), Species = def }, near = new NearModel[n], phase = new float[n], doing = new Doing[n],
					tint = Enumerable.Range(0, n).Select(i => { float[] t = Variety.Tint(i * 7919 + 1, F(node, "colourVariation", 1f)); return new Vector4(t[0], t[1], t[2], t[3]); }).ToArray() };   // the little differences in colour, as in flight
				for (int i = 0; i < Math.Min(n, nearMax); i++) h.near[i] = Staged();
				if (n > 1) Plant(h, 7);
				if (n > 1 && def.Trails > 0) h.trails = new Trails(def.Stats, h.herd.A, def.Trails, 7, (x, y) => true);
				h.member.OwnsMotion = h.trails != null || def.Plant;
				h.size = Enumerable.Range(0, n).Select(i => def.Plant ? Variety.PlantSize(i * 7919 + 1, i == 0) : h.herd.Young(i) ? Variety.YoungSize(i * 7919 + 1) : Variety.Size(i * 7919 + 1)).ToArray(); h.herd.Size = i => h.size[i];
				return h;
			}

			NearModel Staged()
			{
				NearModel m = vis.pool.Count > 0 ? vis.pool.Pop() : MakeNear(vis);
				m.go.transform.SetParent(stage.transform, false); m.go.SetActive(true); m.clip = null;
				foreach (Transform t in m.go.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = Layer;
				return m;
			}

			internal void Gather()
			{
				Still(); Disband(many); many = null; world.Members.Clear();
				herdTime = 0; herding = true; solo = null; side = false;
				int n = SwarmSize(def); SpeciesStats t = def.Stats;
				if (vis.swarm != null && t.Medium == Medium.Air && FlockReady()) { birds = MakeFlock(def, vis, n, 7, (float x, float y, out float z) => { z = 0f; return true; }, trees ? (BirdFlock.PerchFn)Perch : null, true); if (trees) birds.CanopyAt = Canopy; }
				else if (vis.swarm != null && t.Medium == Medium.Water && SchoolReady()) fishes = MakeSchool(def, vis, n, 7, (float)t.SwimDepth, (float)t.DepthRange);
				if (Swarming) { slope = 0f; mid = birds != null ? new Vector3(0f, 0f, birds.FlyHeight) : new Vector3(0f, 0f, -fishes.Depth); wide = birds != null ? 3f * (float)def.Length * Mathf.Pow(n, 1f / 3f) : fishes.Radius; return; }
				many = Band(def.HerdMax); world.Members.Add(many.member);
				if (def.Stats.Activity == Activity.Night) light = Mathf.Min(light, 3f); else if (def.Stats.Activity == Activity.Day) light = Mathf.Max(light, 15f);   // the time it is awake; the Sun slider puts it to sleep
			}

			void Still() { birds?.Dispose(); fishes?.Dispose(); birds = null; fishes = null; scared = 0f; }

			// the swarm as in flight, over flat ground; the ground moves, its middle stays in the picture
			void Swarm(float dt)
			{
				Vector3 c = birds != null ? birds.Centre : fishes.Readbacks > 0 ? fishes.Centre : mid; float r = birds == null ? fishes.Radius : birds.Now == BirdFlock.Mode.Flying ? birds.Width : birds.LandRadius;
				if (birds != null && birds.Alive == 0) { c = mid; r = wide; }   // not heard from it yet
				float ease = 1f - Mathf.Exp(-2f * dt); mid = Vector3.Lerp(mid, c, ease); wide = Mathf.Lerp(wide, r, ease);
				threat[0] = new Vector4(c.x, c.y, c.z, Mathf.Max(10f, 0.8f * r)); int n = (scared -= dt) > 0f ? 1 : 0;
				var to = new Matrix4x4(new Vector4(1f, 0f, 0f, 0f), new Vector4(0f, 0f, 1f, 0f), new Vector4(0f, 1f, 0f, 0f), new Vector4(-mid.x, Lifted, -mid.y, 1f));
				birds?.Advance(dt, threat, n); birds?.Draw(to, cam, 2000f, Layer);
				fishes?.Advance(dt, threat, n); fishes?.Draw(to, cam, 2000f, Layer, ShadowCastingMode.Off);
				Ground(mid.x, mid.y);
			}
			float Lifted => fishes != null ? fishes.Depth + fishes.DepthRange + 2f : 0f;   // the ground is the sea floor under a school

			// ---- the speed test ----

			// what the herd or swarm adds to a frame: the same view with it and without, the graphics card made to finish every frame so
			// its work counts too. A close view, so the result is nearer the worst case. The first second and a half wakes the graphics card up
			internal IEnumerator Bench()
			{
				string on = modelKey + node.GetNode("MODEL").GetValue("lods") + def.Length + "|" + SwarmSize(def) + "|" + def.HerdMax;
				if (on != triedOn) { triedOn = on; triedWith.Clear(); triedMs.Clear(); } speedChanged = false;
				testing = true; int sync = QualitySettings.vSyncCount, most = Application.targetFrameRate;
				untest = () => { QualitySettings.vSyncCount = sync; Application.targetFrameRate = most; };
				QualitySettings.vSyncCount = 0; Application.targetFrameRate = -1;
				paused = false; Gather(); yaw = 120f; pitch = 12f; zoom = 0.5f;
				yield return new WaitForSecondsRealtime(2f);   // the flock spreads out
				double Middle(List<double> l) { l.Sort(); return l[l.Count / 2]; }
				var dot = new Texture2D(1, 1); var adds = new List<double>(); double without = 0; var watch = System.Diagnostics.Stopwatch.StartNew();
				for (int pass = 0; pass < 26; pass++)
				{
					hidden = pass % 2 == 0; double end = watch.Elapsed.TotalSeconds + 0.25, last = 0; var times = new List<double>();
					for (int f = 0; f < 12 || watch.Elapsed.TotalSeconds < end; f++)
					{
						yield return new WaitForEndOfFrame();
						dot.ReadPixels(new Rect(0, 0, 1, 1), 0, 0); double t = watch.Elapsed.TotalMilliseconds;
						if (f > 4) times.Add(t - last); last = t;
					}
					if (hidden) without = Middle(times); else if (pass > 5) adds.Add(Middle(times) - without);   // each against the moment before it
				}
				Destroy(dot); hidden = false; untest(); untest = null; testing = false;
				double ms = measured = Math.Max(0.0, Middle(adds));
				if (triedWith.Where((t, k) => Creator.Disagree(model.Shown, ms, t, triedMs[k])).Any()) { speedChanged = true; triedWith.Clear(); triedMs.Clear(); }
				int same = triedWith.IndexOf(model.Shown);
				if (same >= 0) { ms = (ms + triedMs[same]) / 2; triedWith.RemoveAt(same); triedMs.RemoveAt(same); }   // tested again: one result, not two that disagree
				triedWith.Add(model.Shown); triedMs.Add(ms);
			}
			internal double measured;   // ms, the last test alone
			internal bool speedChanged;   // the last test showed the computer runs at another speed than before
			internal List<string> TestClips() => model.Clips;
			internal string TestSwarm() => vis?.swarm == null ? "none: " + vis?.noSwarm : string.Join(" / ", vis.swarm.Triangles.Select(x => x.ToString()).ToArray()) + " triangles, " + vis.swarm.Pixels.Select(x => x.ToString("0")).Aggregate((x, y) => x + " / " + y) + " pixels, span " + vis.swarm.Span.ToString("0.00") + " m, " + vis.swarm.Beats + " beats a clip, lands " + vis.swarm.Lands + ", walks " + vis.swarm.Walk.ToString("0.00") + " m/s";
			internal string Tried => string.Join("; ", triedWith.Select((t, k) => t.ToString("#,0") + " triangles: " + triedMs[k].ToString("0.00") + " ms").ToArray());
			internal int Fits => Creator.Fit(triedWith, triedMs, target, model.Triangles);

			internal void Keep(int triangles) { ConfigNode m = node.GetNode("MODEL"); if (triangles >= model.Triangles) m.RemoveValue("triangles"); else m.SetValue("triangles", triangles.ToString(CultureInfo.InvariantCulture), true); }

			internal void Show(string what) { Still(); role = what; picking = what == "trot" ? "run" : what; solo = null; herding = false; Disband(many); many = null; world.Members.Clear(); }

			internal void Scare()
			{
				scared = 2f; if (many == null) return;
				double x = 0, y = 0; Animal[] a = many.member.Herd.A;
				foreach (Animal b in a) { x += b.X / a.Length; y += b.Y / a.Length; }
				world.Threaten(x + def.Stats.FleeRadius * 0.3, y, 6);
			}

			void Feet(string clip)
			{
				GameObject probe = Instantiate(vis.prefab);
				Animation pa = probe.GetComponentInChildren<Animation>();
				vis.rootMotion.TryGetValue(clip, out var rm);
				if (pa != null && pa[clip] != null) feet[clip] = GaitProbe.Contacts(probe, pa, clip, vis.fix, (float)(clip == vis.run ? vis.runClipSpeed : vis.walkClipSpeed), rm.Key, rm.Value, 32, Picked() ? vis.feet : null);
				DestroyImmediate(probe);
			}

			// on the ground the body lies in the ground's plane, as in flight (FaunaWorld.Rotation)
			Quaternion Lie(Animal a) => def.Stats.Medium == Medium.Water || Herd.Airborne(a) ? Quaternion.identity : Tilt;

			// ---- every frame ----

			void Update()
			{
				Action now = next; next = null; now?.Invoke();
				if (!open) return;
				if (hearing != null) HearIt();
				if (!testing) Reexported();
				if (node != null && GUIUtility.hotControl == 0 && !typing) Rebuild();
				if (testing && one == null) return;
				if (node != null && known != null && !testing && !mapping && !reading) { CelestialBody unread = Worlds().FirstOrDefault(b => livesOn.Contains(b.bodyName) && b.hasSolidSurface && !grounds.ContainsKey(b.bodyName)); if (unread != null) StartCoroutine(Survey(unread)); }
				if (footing && (one == null || tab != 0 || herding || role != "idle" || solo != null)) Footing(false);
				Look(); if (footing) PickFeet();
				RenderSettings.ambientLight = Color.white * Mathf.Lerp(0.08f, 0.36f, Mathf.InverseLerp(-5f, 30f, light));
				sun.intensity = Mathf.Lerp(0f, 0.95f, Mathf.InverseLerp(-5f, 12f, light)); sun.transform.rotation = Quaternion.Euler(Mathf.Max(light, 3f), 200f, 0f);
				bool sea = node != null && node.GetValue("medium") == "water";   // a swimmer is shown in the sea
				CelestialBody home = sea || node == null ? null : Worlds().FirstOrDefault(b => b.bodyName == looking && livesOn.Contains(b.bodyName)) ?? Worlds().FirstOrDefault(b => livesOn.Contains(b.bodyName));
				cam.backgroundColor = sea ? new Color(0.05f, 0.24f, 0.34f) : home != null && !home.atmosphere ? new Color(0.02f, 0.02f, 0.03f) : new Color(0.50f, 0.62f, 0.74f); soil.color = sea ? new Color(1f, 0.85f, 1f) : home != null && !home.ocean ? Dust(home) : Color.white;
				Water(sea && def != null);
				arrow.SetActive(one != null && tab == 0 && !Rooted && !herding && !side);
				if (one != null) { float big = 0.25f * (float)Math.Max(def.Length, def.Width); arrow.transform.localPosition = Tilt * new Vector3(0f, 0.01f * big, (float)def.Length * 0.5f + 0.6f * big); arrow.transform.localRotation = Tilt; arrow.transform.localScale = Vector3.one * big; }
				kerbal.SetActive(one != null && !herding);
				if (one == null) return;
				bool tall = def.Height > 3; kerbal.transform.localPosition = new Vector3(((float)def.Width * 0.5f + 0.6f) * (tall ? 1f : -1f), 0f, (float)def.Length * 0.5f + (tall ? 0f : 1.25f));   // hides neither its head nor the arrow
				one.near[0].go.SetActive(!herding);
				float dt = paused ? 0f : Time.deltaTime;
				if (Swarming) { if (hidden) Ground(mid.x, mid.y); else Swarm(dt); } else if (herding && many != null) Roam(dt); else Act(dt);
				Wood(trees && birds != null);
			}

			// a dry world's own colour, from its picture from space
			readonly Dictionary<string, Color> dust = new Dictionary<string, Color>();
			Color Dust(CelestialBody b)
			{
				if (dust.TryGetValue(b.bodyName, out Color c)) return c;
				Texture t = b.scaledBody != null ? b.scaledBody.GetComponent<Renderer>()?.sharedMaterial?.mainTexture : null; c = Color.white;
				if (t != null)
				{
					Color sum = Color.clear; foreach (Color p in SwarmModel.Small(t, 32)) sum += p / 1024f;
					c = new Color(sum.r / 0.36f, sum.g / 0.40f, sum.b / 0.24f);   // over the soil's own colour
				}
				return dust[b.bodyName] = c;
			}

			double Speed(string r)
			{
				SpeciesStats t = def.Stats; if (def.Plant) return 0;
				switch (r)
				{
					case "walk": case "swim": return t.WalkSpeed;
					case "trot": return t.TrotSpeed;
					case "run": return t.RunSpeed;
					case "stalk": return t.StalkSpeed;
					case "fly": case "glide": return t.FlySpeed;
					case "takeoff": case "land": return t.MinFlySpeed;
					default: return 0;
				}
			}

			// one animal in the middle, the ground moving under it at its speed
			void Act(float dt)
			{
				NearModel m = one.near[0]; Animal[] a = one.member.Herd.A;
				float speed = solo == null ? (float)Speed(role) : 0f, height = (float)def.Height;
				bool up = role == "fly" || role == "glide", near = role == "takeoff" || role == "land", dead = role == "die", falls = vis.die == null || m.anim == null || m.anim[vis.die] == null;
				double timer = dead && a[0].Carcass ? a[0].Timer + dt : 0;
				if (timer > 4 + (falls ? 0 : m.anim[vis.die].length)) timer = 0;   // and again
				a[0] = new Animal
				{
					Alive = !dead, Carcass = dead, Timer = timer, Heading = Math.PI / 2, Speed = speed, Z = up ? 10 : near ? 1 : 0, VZ = role == "glide" ? -1 : role == "takeoff" ? 1 : role == "land" ? -0.5 : 0,
					State = role == "graze" ? AnimalState.Graze : role == "eat" ? AnimalState.Eat : role == "rest" ? AnimalState.Rest : role == "alert" ? AnimalState.Alert : role == "stalk" ? AnimalState.Stalk : role == "land" ? AnimalState.Land : role == "run" ? AnimalState.Flee : AnimalState.Walk
				};
				Pose(one, 0, Vector3.zero, Lie(a[0]), vis);
				if (solo != null && m.anim != null && m.anim[solo] != null)
				{
					// a clip by itself, or the piece of it that is being cut out
					AnimationState st = m.anim[solo]; float from = cutting ? cutA : 0f, to = cutting ? Mathf.Min(cutB, st.length) : st.length;
					soloAt += dt; if (soloAt >= to || soloAt < from) soloAt = from;
					foreach (AnimationState o in m.anim) if (o != st) { o.enabled = false; o.weight = 0f; }
					st.enabled = true; st.weight = 1f; st.speed = 0f; st.time = soloAt; m.clip = null;
				}
				else
				{
					if (paused && m.anim != null && m.clip != null && m.anim[m.clip] != null) m.anim[m.clip].speed = 0f;
					if (dead && falls)
					{
						// no death clip: it keels over, as Draw has it
						float down = Mathf.Clamp01((float)timer / 0.7f), roll = 90f * down * down;
						Matrix4x4 w = Matrix4x4.Rotate(Lie(a[0])) * Matrix4x4.TRS(new Vector3(0f, Mathf.Sin(roll * Mathf.Deg2Rad) * (float)def.Width * 0.5f, 0f), Quaternion.Euler(0f, 0f, -roll), Vector3.one) * vis.fix;
						m.go.transform.SetPositionAndRotation(w.GetColumn(3), w.rotation);
					}
				}
				way += speed * dt;
				Ground(0f, way);
				share = 0.5f / Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad) * Mathf.Max((float)def.Length, height) / Mathf.Max(0.001f, (cam.transform.position - Vector3.up * height * 0.5f).magnitude);
				if (side) { if (m.level != 0) { Lods.Apply(m.go, vis.levels[0].meshes); m.level = 0; } Row(speed, dt); }
				else if (vis.levels.Count > 1 && !footing) Detail(vis, m, share);
				shown = m.level;
			}

			// the coarser levels beside the model, in the frames far animals are drawn with
			readonly List<Drawn> beside = new List<Drawn>();
			void Row(float speed, float dt)
			{
				string clip = Clip(one, 0, vis, null, 1, out float play);
				if (clip != null && vis.Far(1, clip) != null) one.phase[0] = Mathf.Repeat(one.phase[0] + dt * play / Mathf.Max(vis.Far(1, clip).flips[clip].length, 0.05f), 1f);
				for (int l = 1; l < vis.levels.Count; l++)
				{
					Level lv = vis.levels[l]; List<DrawPart> parts = lv.parts;
					string c = role == "die" ? vis.die : speed > 0f || role == "rest" ? clip : null;
					if (lv.poses != null)
					{
						Doing d = default; string go = c != null && lv.flips.ContainsKey(c) ? c : clip ?? vis.idle; beside.Clear();
						if (go == null || !lv.flips.ContainsKey(go)) go = lv.flips.Keys.First();
						beside.Add(new Drawn { at = Matrix4x4.TRS(Beside(l), Lie(one.member.Herd.A[0]), Vector3.one) * vis.fix, tint = new Vector4(1, 1, 1, 0), pose = PoseOf(ref d, lv, go, one.phase[0], 0f, 1f) });
						DrawAll(lv.parts, beside, UnityEngine.Rendering.ShadowCastingMode.On, Layer, true, lv, cam); continue;
					}
					if (c != null && lv.flips.TryGetValue(c, out Flip f)) parts = f.frames[(int)(one.phase[0] * f.frames.Length) % f.frames.Length];
					Matrix4x4 at = Matrix4x4.TRS(Beside(l), Lie(one.member.Herd.A[0]), Vector3.one) * vis.fix;
					foreach (DrawPart p in parts) for (int s = 0; s < p.mats.Length && s < p.mesh.subMeshCount; s++) if (p.mats[s] != null) Graphics.DrawMesh(p.mesh, at * p.local, p.mats[s], Layer, cam, s);
				}
			}

			Vector3 Beside(int l) => Tilt * new Vector3(0f, 0f, -l * 1.25f * (float)Math.Max(def.Length, def.Width));

			bool Scattered => def.Stats.Spread * 1.5 > 30 * def.Length;   // small animals far apart: in a view of them all they are specks, so it follows one

			int[] order = new int[0]; float[] far = new float[0];   // a big herd by distance from the eye
			// the real herd logic on flat ground
			void Roam(float dt)
			{
				if (testing) foreach (NearModel m in many.near) m?.go.SetActive(!hidden);
				if (hidden) return;
				herdTime += dt; if (dt > 0f) world.Step(Math.Min(dt, 0.1), herdTime);
				Animal[] a = many.member.Herd.A; Vector3 mid = Vector3.zero; if (dt > 0f && many.trails != null) many.trails.Step(a, Math.Min(dt, 0.1), many.herd.Awake, many.herd.ThreatTimer > 0);
				float sun = Mathf.Sin(light * Mathf.Deg2Rad); many.herd.Daylight = Mathf.Clamp01((sun + 0.1f) / 0.2f); many.herd.High = sun > Herd.HighSun;   // the Sun slider, as in flight (Daylight)
				Vector3 At(Animal b) => new Vector3((float)b.X, (float)b.Z, (float)b.Y);
				if (many.Rooted || many.trails != null) Nest(Vector3.zero); else if (Scattered) mid = At(a[0]); else foreach (Animal b in a) mid += At(b) / a.Length;
				Vector3 Here(int i) { Vector3 p = At(a[i]) - mid; p.y += p.z * Rise; return p; }
				if (a.Length > nearMax)
				{
					// as in flight: the nearest get a full animated model, the rest are drawn as far animals
					if (order.Length != a.Length) { order = new int[a.Length]; far = new float[a.Length]; }
					for (int i = 0; i < a.Length; i++) { order[i] = i; far[i] = (Here(i) - cam.transform.position).sqrMagnitude; }
					Array.Sort(far, order);
					for (int k = nearMax; k < a.Length; k++) if (many.near[order[k]] != null) Release(many, order[k]);
					for (int k = 0; k < nearMax; k++) if (many.near[order[k]] == null) many.near[order[k]] = Staged();
				}
				ClearFar(vis); float tall = 0.5f / Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad) * (float)Math.Max(def.Length, def.Height);
				for (int i = 0; i < a.Length; i++)
				{
					Vector3 up = Lie(a[i]) * Vector3.up, p = Here(i);
					Quaternion q = Quaternion.LookRotation(Vector3.ProjectOnPlane(new Vector3((float)Math.Cos(a[i].Heading), 0f, (float)Math.Sin(a[i].Heading)), up), up) * Quaternion.Euler(0f, 0f, -(float)Bank(def, a[i]));
					NearModel m = many.near[i]; float big = tall / Mathf.Max(0.001f, (cam.transform.position - p).magnitude);
					if (m == null) { if (big * Screen.height > 1.5f) FarOne(many, i, vis, Lods.Pick(big, vis.levels.Count - 1), Matrix4x4.TRS(p, q, Vector3.one) * vis.fix, dt); continue; }
					Pose(many, i, p, q, vis);
					if (vis.levels.Count > 1) Detail(vis, m, big);
					if (paused && m.anim != null && m.clip != null && m.anim[m.clip] != null) m.anim[m.clip].speed = 0f;
				}
				DrawFar(vis, ShadowCastingMode.On, Layer);
				Ground(mid.x, mid.z); ground.transform.localPosition = Vector3.down * mid.y;
			}

			void Ground(float x, float z)
			{
				z /= Mathf.Cos(slope * Mathf.Deg2Rad);   // speeds and places count level, as in flight: the way along a slope is longer
				ground.transform.localRotation = Tilt * Quaternion.Euler(90f, 0f, 0f);
				sun.shadowBias = 0.05f * Mathf.Min(1f, (float)def.Length);   // m: the usual one put an ant's shadow a length away from its feet
				square = Mathf.Pow(10f, Mathf.Round(Mathf.Log10(Mathf.Max((float)def.Length, 0.01f)))) * 0.5f;
				float tile = 10f * square, size = node?.GetValue("medium") == "water" ? 4000f : Mathf.Max(herding ? 400f : 40f, 400f * square);   // under water: on into the fog (dark from 300 m on Kerbin)
				ground.transform.localPosition = Vector3.zero; ground.transform.localScale = new Vector3(size, size, 1f);
				soil.mainTextureScale = Vector2.one * (size / tile); soil.mainTextureOffset = new Vector2(Mathf.Repeat((x - size * 0.5f) / tile, 1f), Mathf.Repeat((z - size * 0.5f) / tile, 1f));
			}

			void LateUpdate()
			{
				if (!open || one == null) return;
				if (solo == null) StayPut(one.near[0], vis);
				if (many != null) foreach (NearModel m in many.near) if (m != null) StayPut(m, vis);
				Marks();
			}

			// a disc under each foot that carries weight: green while it stays put on the ground, red while it slides
			const float Holds = 0.3f;   // share of the ground's speed the feet may be off
			void Marks()
			{
				int used = 0; NearModel m = one.near[0]; slide = -1f;
				if (!herding && solo == null && Speed(role) > 0 && m.anim != null && m.clip != null && feet.TryGetValue(m.clip, out var f))
				{
					float need = 1f / Mathf.Cos(slope * Mathf.Deg2Rad), skin = 0f, off = 0f, r = 0.09f * (float)Math.Max(def.Height, 0.3 * def.Length);
					foreach (GaitProbe.Contact c in f.SelectMany(x => x)) { skin += c.Count; off += c.Count * Mathf.Min(Mathf.Abs(c.Pace - need), 1f); }
					if (skin > 0f) slide = off / skin;
					foreach (GaitProbe.Contact c in f[(int)(Mathf.Repeat(m.anim[m.clip].normalizedTime, 1f) * f.Length) % f.Length])
					{
						if (marks.Count <= used) marks.Add(Shape(PrimitiveType.Cylinder, green, Vector3.zero, new Vector3(r, 0.01f * r, r), stage));
						GameObject g = marks[used++]; g.SetActive(true);
						g.transform.localPosition = Tilt * new Vector3(c.At.x, 0.01f * r, c.At.z); g.transform.localRotation = Tilt; g.transform.localScale = new Vector3(r, 0.01f * r, r);
						g.GetComponent<MeshRenderer>().sharedMaterial = slide < Holds || Mathf.Abs(c.Pace - need) < 0.4f ? green : red;
					}
				}
				for (int i = used; i < marks.Count; i++) marks[i].SetActive(false);
			}

			// is the mouse over the picture, not over the panel, the bar or a list?
			bool OnPicture() => Input.mousePosition.x / ui > Panel && Input.mousePosition.y / ui > 90f && !browsing && !choosing;

			void Look()
			{
				if (!testing && OnPicture() && GUIUtility.hotControl == 0)
				{
					if (Input.GetMouseButton(0) || Input.GetMouseButton(1)) { yaw += Input.GetAxis("Mouse X") * 6f; pitch = Mathf.Clamp(pitch - Input.GetAxis("Mouse Y") * 4f, -5f, 85f); }
					zoom = Mathf.Clamp(zoom * Mathf.Pow(0.3f, Input.GetAxis("Mouse ScrollWheel")), 0.25f, 400f);
				}
				float size = 1f; Vector3 at = Vector3.up * 0.5f;
				if (def != null)
				{
					size = herding ? Mathf.Max(Mathf.Clamp((float)def.Stats.Spread * 1.5f, 6f * (float)def.Length, 30f * (float)def.Length), many == null ? 0f : 0.9f * (float)def.Length * Mathf.Sqrt(many.near.Length)) : (float)Math.Max(def.Length, Math.Max(def.Height, def.Width)); at = Vector3.up * (float)def.Height * 0.5f;
					if (Swarming) { size = Mathf.Max(wide * 1.3f, 5f * (float)def.Length); at = Vector3.up * Mathf.Max(0f, mid.z + Lifted); }
					if (side) { at += Beside(vis.levels.Count - 1) * 0.5f; size *= 0.75f * vis.levels.Count; }
				}
				if (!herding && !side) size = Mathf.Max(size, Mathf.Min(1.1f, 2f * size));   // the Kerbal beside a small one whole too
				float d = size * 2.3f * zoom, x = Panel * ui / Screen.width; at.y -= 0.025f * d;   // a little up in the picture: the bar at the foot hides no feet
				cam.rect = new Rect(x, 0f, 1f - x, 1f);
				Vector3 p = at - Quaternion.Euler(pitch, yaw + 180f, 0f) * Vector3.forward * d; p.y = Mathf.Max(p.y, p.z * Rise + 0.03f * d);   // never inside the hill
				cam.transform.position = p; cam.transform.rotation = Quaternion.LookRotation(at - p);
				cam.nearClipPlane = d * 0.02f; cam.farClipPlane = d * 4f + 400f;
			}

			// ---- numbers and words in the node ----

			static string N(float v) => v.ToString(Mathf.Abs(v) < 1f ? "0.####" : "0.###", CultureInfo.InvariantCulture);
			static float F(ConfigNode n, string k, float other) => float.TryParse(n.GetValue(k), NumberStyles.Float, CultureInfo.InvariantCulture, out float v) ? v : other;

			// a slider; log: for a wide range. usual: where its mark stands; back: what "Reset" does, if there is something to undo; unset: words in place of the number. True when moved
			static bool Slide(string label, ref float v, float lo, float hi, string unit = "", bool log = false, bool whole = false, float usual = float.NaN, Action back = null, string unset = null)
			{
				GUILayout.BeginHorizontal();
				GUILayout.Label(Tip(label), GUILayout.Width(176));
				bool was = GUI.changed; GUI.changed = false; float at = Mathf.Clamp(v, lo, hi);
				float s = log ? Mathf.Exp(GUILayout.HorizontalSlider(Mathf.Log(at), Mathf.Log(lo), Mathf.Log(hi), GUILayout.Width(118))) : GUILayout.HorizontalSlider(at, lo, hi, GUILayout.Width(118));
				bool moved = GUI.changed; GUI.changed |= was;
				if (Event.current.type == EventType.Repaint && usual >= lo && usual <= hi)
				{
					Rect r = GUILayoutUtility.GetLastRect(); float u = log ? Mathf.InverseLerp(Mathf.Log(lo), Mathf.Log(hi), Mathf.Log(usual)) : Mathf.InverseLerp(lo, hi, usual), thumb = Mathf.Max(GUI.skin.horizontalSliderThumb.fixedWidth, 10f);
					Color c = GUI.color; GUI.color = GUI.skin.button.normal.textColor; GUI.DrawTexture(new Rect(r.x + thumb * 0.5f + u * (r.width - thumb) - 1f, r.yMax - 1f, 2f, 6f), Texture2D.whiteTexture); GUI.color = c;
				}
				if (moved) v = whole ? Mathf.Round(s) : float.Parse(s.ToString("G3", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
				bool clock = unit == " s" && v >= 120f; moved |= Typed(label, ref v, clock ? "Click to type it in seconds." : "Click to type a number.", unset ?? (clock ? Span(v) : (whole || lo < 0f && Mathf.Abs(v) < 1e-4f ? v.ToString("0;-0;0") : Mathf.Abs(v) >= 100f ? v.ToString("#,0") : v.ToString("G3")) + unit), lo, whole);
				GUILayout.FlexibleSpace();   // the button is always laid out, or a slider's first move would add a control in the middle of a pass
				if (GUILayout.Button(back != null ? new GUIContent("Reset", float.IsNaN(usual) ? "Back to what the game takes by itself." : "Back to the mark: " + (unit == " s" && usual >= 120f ? Span(usual) : N(usual) + unit)) : GUIContent.none, back != null ? quiet : GUIStyle.none, GUILayout.Width(48), GUILayout.Height(22)) && back != null) Instance.next = back;
				GUILayout.EndHorizontal();
				return moved;
			}

			// a click on the number: type it, beyond the slider's end too. Enter, or a click elsewhere, takes it
			static string typedAt, typed; static bool typedNew; static Rect typedIn;
			static bool Typed(string label, ref float v, string tip, string shown, float lo, bool whole)
			{
				string id = label + GUIUtility.GetControlID(FocusType.Passive);   // with its name: a number must never land in another slider when the window changes
				if (typedAt != id)
				{
					if (GUILayout.Button(new GUIContent(shown, tip), value)) { typedAt = id; typed = v.ToString("R", CultureInfo.InvariantCulture); typedNew = true; }
					return false;
				}
				GUI.SetNextControlName("kfTyped"); typed = GUILayout.TextField(typed, GUILayout.Width(80));
				if (Event.current.type == EventType.Repaint) typedIn = GUILayoutUtility.GetLastRect();
				if (typedNew) { GUI.FocusControl("kfTyped"); if (GUI.GetNameOfFocusedControl() == "kfTyped") typedNew = false; return false; }
				if (Event.current.type == EventType.Layout && Input.GetMouseButtonDown(0) && !typedIn.Contains(Event.current.mousePosition)) GUIUtility.keyboardControl = 0;
				if (Event.current.type != EventType.Layout || GUI.GetNameOfFocusedControl() == "kfTyped" && GUIUtility.keyboardControl != 0) return false;
				typedAt = null;
				if (!float.TryParse(typed.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out float n) || float.IsNaN(n) || float.IsInfinity(n)) return false;
				v = whole ? Mathf.Max(Mathf.Round(n), lo) : lo > 0f ? Mathf.Max(n, 1e-4f) : lo == 0f ? Mathf.Max(n, 0f) : n; return true;
			}

			// a name with its explanation: a grey ? beside it says there is one, pointing at it shows it
			static GUIContent Tip(string label, string before = "") => tips.TryGetValue(label, out string t) ? new GUIContent(before + label + "\u00a0<color=#8f8d84><size=12>?</size></color>", t) : new GUIContent(before + label);
			static readonly Dictionary<string, string> tips = new Dictionary<string, string>
			{
				{ "Description", "The line on its card in the Bestiary." }, { "Height", "From the ground to its top. Width and weight follow." }, { "Length", "From nose to tail. Width, height and weight follow." }, { "Height above ground", "Raise or lower the animal until its feet touch the ground." }, { "Weight", "Follows the size until you set it yourself. A heavy animal feeds a hunter for longer, and its wings beat slower." },
				{ "Triangles", "The small faces the model is made of. Fewer are quicker to draw, more look finer close up." }, { "Time allowed", "How much of each frame all these animals together may take. At 60 frames a second there are 16.7 ms for everything." },
				{ "Lives", "Where it moves about. This decides which animations it needs and which home suits it." }, { "Eats", "Plants: it grazes. Other animals: it stalks, chases and eats them." }, { "Awake", "Asleep it lies down, and notices you later." }, { "Flies", "Now and then: it feeds on the ground and flies to a new place. All the time: it only lands to sleep." },
				{ "Smallest herd", "No herd is smaller than this when you meet it." }, { "Biggest herd", "No herd is bigger than this. Herds of 20 and more also eat plants down." }, { "Smallest flock", "No flock is smaller than this when you meet it." }, { "Biggest flock", "No flock is bigger than this." }, { "Smallest school", "No school is smaller than this when you meet it." }, { "Biggest school", "No school is bigger than this." }, { "Animals", "How many are in the swarm. Test the speed under Performance to see what your computer manages." },
				{ "Migrates", "In its season flocks cross the country on their way to the equator." }, { "Season starts", "0 is the first day of the year, 50 the middle. A season may run over the year's end." }, { "Season ends", "0 is the first day of the year, 50 the middle. A season may run over the year's end." },
				{ "Huge swarm", "Hundreds to thousands that move as one, drawn by the graphics card." },
				{ "Runs away within", "It runs when a craft, a Kerbal or a hunter comes nearer than this." }, { "Alertness", "How much of its time it looks round instead of feeding. A calm one lets you come closer." },
				{ "Stay together", "When it runs: 0 each its own way, 1 all together." }, { "Can sprint for", "How long it runs at full speed before it tires." },
				{ "Notices prey within", "How far away a hungry hunter finds prey." }, { "Starts its sprint at", "How near it creeps before it charges." },
				{ "Flying speed", "Its usual speed in the air. A gull flies at about 12 m/s." }, { "Slowest flying speed", "Slower than this it can't stay in the air." }, { "Flying height", "How high above the ground it flies." },
				{ "Swimming speed", "Its usual speed in the water. Scared, it swims at the next one." }, { "Fleeing speed", "Its speed when scared." }, { "Depth", "How far below the surface it swims. It needs water a little deeper than that." },
				{ "Tail beat fits", "The speed at which the tail beat looks right. If the tail beats too fast, raise it." }, { "Running speed-up", "Plays the running animation faster, and the animal runs faster by as much." },
				{ "Walk", "The speed at which the walking animation's feet don't slide." }, { "Run", "The speed at which the running animation's feet don't slide." }, { "Moment", "Drag through the animation by hand." },
				{ "Science", "What both photos of it bring together (by a craft's camera and by a Kerbal). Otherwise it goes by how rare and how big it is." }, { "Choose the science reward yourself", "Otherwise it goes by how rare and how big it is." },
				{ "Colour variation", "How much the animals of a herd differ in shade. 1 is usual, 0 makes them all alike." }, { "Its own chance of a rare colour", "Now and then one of a herd has a rare colour, a photo of its own. Off: the chance in the game's settings." }, { "Herds with a rare colour", "0.1 is one herd in ten." },
				{ "Walks on the sea floor", "A walker that lives under water, on the sea floor." }, { "One of a kind", "A single animal at a spot you choose, one per world. Nothing hunts it, KerbNet shows it as a \"?\", and a photo of it is a moment of its own." },
				{ "Pushes craft in its way", "It leans on craft it walks into. A charge can break a part." }, { "Rams boats that come close", "Frightened by a boat, it may ram it. That can break a part." },
				{ "Smallest stand", "How many plants stand together at least." }, { "Biggest stand", "How many plants stand together at most." }, { "Width of a stand", "How far apart the plants of a stand grow." },
				{ "Trails", "How many trails lead from its home." }, { "Length of a trail", "How far from the plant it goes for food." },
				{ "Eats dead animals", "It lands at a dead animal and eats from it once the hunters have gone." },
				{ "Lives on land and in water", "It rests on the beach, feeds in the sea and flees into it." }, { "Down to a depth of", "The deepest water it goes into." }, { "Speed in the water", "How fast it swims, or walks on the bottom." }, { "Walks on the bottom", "It never floats. Off: it swims once the water carries it." }, { "Feet below the surface", "How deep its feet hang below the surface when it swims." },
				{ "Share of young ones", "0.2: at most one in five is small, with a bigger head, and stays with its mother. No hunter takes them." }, { "Small groups nearby", "A few of its kind, two to eight together, some hundred metres round each herd." }, { "Two of a herd fight now and then", "Now and then two stand head to head, walk side by side and stand again. One gives in and trots off, mostly the smaller." }, { "One keeps a lookout", "On hilly ground one of five or more stands on the highest spot near for some minutes, then another. The others look up less." }, { "Lives only in some regions", "Some regions have none, the others more. It makes places differ." },
				{ "Great gatherings", "A few plains where thousands of them stand together." }, { "Animals from", "The smallest gathering." }, { "Animals to", "The biggest gathering. 5,000 is the most." }, { "One in every", "About one gathering in every square with sides this long." },
				{ "How common", "Herds per square kilometre. 1 is the most." }, { "Lowest ground", "Metres above sea level. It lives on no land lower than this." }, { "Highest ground", "Metres above sea level. It lives on no land higher than this." },
				{ "Deepest", "The deepest sea floor it walks on." }, { "Shallowest", "The shallowest sea floor it walks on." },
				{ "Gentlest slope", "0: level ground too. 20 and more: only hillsides." }, { "Steepest slope", "Keeps big animals off cliffs. 90: anywhere." },
				{ "Latitude from", "Degrees of latitude: 0 is the equator, 90 a pole. North and south count alike." }, { "Latitude to", "Degrees of latitude: 0 is the equator, 90 a pole. North and south count alike." },
				{ "Only near the sea", "It never lives further inland than the distance you set." }, { "Distance to the sea", "At most this far inland." }, { "At the Space Center too", "The land round the Space Center and the launch sites is kept clear of animals unless you tick this." },
				{ "High up in the air", "It spends its waking time in a layer of air high above the land, and rests on the ground below." }, { "Lowest", "Metres above sea level." }, { "Highest", "Metres above sea level." },
				{ "Set it by air pressure", "The same air on every world, at whatever height it is there. Thinner air is higher up." }, { "Thinnest air", "The top of its layer. Kerbin has 101 kPa at sea level." }, { "Thickest air", "The bottom of its layer. Kerbin has 101 kPa at sea level." },
				{ "Birds in a flock", "How many fly in each flock." }, { "Flocks", "How many flocks fly past together, one behind the other." }, { "One comes past every", "How long you wait for the next in its season, if you stay in one place." }, { "Migrates at a height of", "How high above the ground they pass." },
				{ "Loudness", "How loud it is 1 m away. A voice is about 60 dB, a lion's roar 110. It also decides how far away you hear it." }, { "Pitch from", "Each time it plays a little higher or lower, between these two. 1 is as recorded, 2 twice as high." }, { "Pitch to", "Each time it plays a little higher or lower, between these two. 1 is as recorded, 2 twice as high." },
				{ "Roams within", "How far from the spot they wander." }, { "Latitude", "North is above 0, south below." }, { "Longitude", "East is above 0, west below." }
			};

			// what a value was when the animal was opened (or copied from another), else what the game takes; a mark on the slider, and "Reset"
			static bool Slide(string label, ConfigNode n, string k, float other, float lo, float hi, string unit = "", bool log = false, bool whole = false, bool guess = false, string unset = null)
			{
				ConfigNode start = n == Instance.node ? Instance.basis : null; bool had = start != null && start.HasValue(k);
				float v = F(n, k, other), usual = had ? F(start, k, other) : guess ? float.NaN : other;   // guess: `other` is only what it is now
				bool off = n.HasValue(k) && (float.IsNaN(usual) || Mathf.Abs(v - usual) > 0.004f * Mathf.Max(Mathf.Abs(usual), 0.01f));
				if (!Slide(label, ref v, lo, hi, unit, log, whole, usual, !off ? null : had ? (Action)(() => n.SetValue(k, start.GetValue(k), true)) : () => n.RemoveValue(k), n.HasValue(k) ? null : unset)) return false;
				n.SetValue(k, N(v), true); return true;
			}

			// on or off
			static bool Switch(string label, bool on) => GUILayout.Toggle(on, Tip(label, " "));
			static void Flag(string label, ConfigNode n, string k) { bool on = n.GetValue(k) == "true"; if (Switch(label, on) != on) { if (on) n.RemoveValue(k); else n.SetValue(k, "true", true); } }

			// a part of the page that opens and closes
			bool Fold(string id, string label)
			{
				if (GUILayout.Button((Opened(id) ? "-   " : "+   ") + label, fold)) next = () => Opened(id, !Opened(id));
				return Opened(id);
			}
			static void Head(string text) { GUILayout.Space(8); GUILayout.Label(text, head); }

			// two sliders, from and to: neither passes the other. open: what the second says while it is not set, when there is no limit then
			static void Range(string from, string to, ConfigNode n, string a, string b, float x, float y, float lo, float hi, string unit, bool whole = false, string open = null)
			{
				if (Slide(from, n, a, x, lo, hi, unit, whole, whole) && F(n, b, open != null ? float.PositiveInfinity : y) < F(n, a, x)) n.SetValue(b, n.GetValue(a), true);
				if (Slide(to, n, b, y, lo, hi, unit, whole, whole, false, open) && F(n, a, x) > F(n, b, y)) n.SetValue(a, n.GetValue(b), true);
			}

			// one of a few
			static readonly Dictionary<string, string> named = new Dictionary<string, string> { { "diet:grazer", "plants" }, { "diet:predator", "other animals" }, { "diet:plant", "nothing: a plant" }, { "medium:land", "on land" }, { "medium:air", "in the air" }, { "medium:water", "in water" },
				{ "activity:day", "by day" }, { "activity:night", "at night" }, { "activity:always", "always" }, { "flight:sometimes", "now and then" }, { "flight:always", "all the time" } };
			static bool Choice(string label, ConfigNode n, string k, string other, params string[] options)
			{
				string v = n.GetValue(k) ?? other; bool changed = false;
				GUILayout.BeginHorizontal(); GUILayout.Label(Tip(label), GUILayout.Width(90));
				foreach (string o in options) if (GUILayout.Toggle(v == o, named[k + ":" + o], chip) && v != o) { n.SetValue(k, o, true); changed = true; }
				GUILayout.EndHorizontal();
				return changed;
			}

			static string Words(string label, string v, float width = 0f)
			{
				GUILayout.BeginHorizontal(); GUILayout.Label(label, GUILayout.Width(90)); v = GUILayout.TextField(v, width > 0f ? GUILayout.Width(width) : GUILayout.MinWidth(100), GUILayout.Height(26)); GUILayout.EndHorizontal();
				return v;
			}

			void Field(string label, string k) { string v = node.GetValue(k) ?? "", w = Words(label, v); if (w != v) node.SetValue(k, Plain(w), true); }

			static List<string> Listed(ConfigNode n, string k) => (n.GetValue(k) ?? "").Split(',').Select(x => x.Trim()).Where(x => x.Length > 0).ToList();

			// a tick that puts a word on a comma list of the node, or takes it off. chips: as a button that stays pressed, for several of many
			static void Tick(ConfigNode n, string k, string word, string label, bool ticked, params GUILayoutOption[] o)
			{
				List<string> l = Listed(n, k); bool on = l.Contains(word) == ticked;
				if (GUILayout.Toggle(on, label, chip, o) == on) return;
				if (!l.Remove(word)) l.Add(word);
				if (l.Count > 0) n.SetValue(k, string.Join(", ", l.ToArray()), true); else n.RemoveValue(k);
			}

			// ---- the window ----

			// a copy of KSP's skin for windows like this one, with the pictures of KSP's dialogs. They are the same ones, but Unity drops the skin's
			// when it clears up and reads them from KSP's files again, and what a theme had painted on them is gone (seen with ZTheme)
			internal static GUISkin KspSkin()
			{
				GUISkin s = Instantiate(HighLogic.Skin); s.hideFlags = HideFlags.HideAndDontSave;
				UISkinDef d = UISkinManager.defaultSkin; if (d == null) return s;
				var pictures = new Dictionary<string, Texture2D>();
				foreach (UIStyle u in new[] { d.window, d.box, d.button, d.toggle, d.textField, d.textArea, d.horizontalSlider, d.horizontalSliderThumb, d.verticalScrollbar, d.verticalScrollbarThumb })
					foreach (UIStyleState t in new[] { u.normal, u.highlight, u.active }) if (t?.background != null) pictures[t.background.texture.name] = t.background.texture;
				if (d.button.active?.background != null) pictures["rect_round_down_dark"] = d.button.active.background.texture;   // a pressed button: the dialogs have their own
				foreach (GUIStyle g in s) foreach (GUIStyleState t in States(g)) if (t.background != null && pictures.TryGetValue(t.background.name, out Texture2D p)) t.background = p;
				if (d.font != null) { s.font = d.font; foreach (GUIStyle g in s) g.font = null; }   // one lettering for all
				foreach (GUIStyleState t in States(s.label)) t.textColor = s.toggle.normal.textColor;   // white: KSP's yellow-green is for titles
				s.horizontalSlider.margin.top += 5;   // on the middle of the text beside it
				return s;
			}
			/// <summary>The one skin of the mod's small windows (the finder, the camera view).</summary>
			internal static GUISkin Shared => shared != null ? shared : (shared = KspSkin());
			static GUISkin shared;
			static GUIStyleState[] States(GUIStyle s) => new[] { s.normal, s.hover, s.active, s.focused, s.onNormal, s.onHover, s.onActive, s.onFocused };

			// KSP's own windows, buttons and text colours, nothing drawn here: a theme that repaints KSP's pictures (HUDReplacer: ZTheme and others)
			// repaints this window with them. A copy of the skin only for the text: white instead of KSP's yellow-green, which is for titles
			static GUISkin look; static GUIStyle small, note, body, value, head, warn, warnValue, good, goodLine, bad, quiet, main, chip, fold, stepNow, stepOpen, stepDone, stepNeeds, caption, box, window;
			static void Styles()
			{
				if (look != null) return;
				look = KspSkin();
				Color white = look.toggle.normal.textColor, grey = XKCDColors.KSPNeutralUIGrey, lime = look.window.normal.textColor, orange = XKCDColors.KSPNotSoGoodOrange, red = new Color(1f, 0.45f, 0.4f);
				void Ink(GUIStyle s, Color c) { foreach (GUIStyleState t in States(s)) t.textColor = c; }
				GUIStyle Say(int size, Color c, bool wrap, FontStyle face = FontStyle.Normal) { var s = new GUIStyle(look.label) { fontSize = size, fontStyle = face, wordWrap = wrap, stretchWidth = wrap, richText = true }; Ink(s, c); return s; }
				GUIStyle Key(int size, Color? ink = null) { var s = new GUIStyle(look.button) { fontSize = size }; if (ink != null) Ink(s, ink.Value); return s; }
				look.label.richText = look.toggle.richText = true; look.label.wordWrap = look.button.wordWrap = true; look.toggle.wordWrap = false;   // a wrapped toggle breaks by letters: KSP's lamp takes its width
				small = Say(15, grey, true); note = Say(15, grey, false); body = Say(16, white, true); value = Say(15, white, false); caption = Say(16, white, false, FontStyle.Bold); head = Say(16, lime, true, FontStyle.Bold);
				warn = Say(15, orange, true); warnValue = Say(15, orange, false); good = Say(15, lime, true); goodLine = Say(15, lime, false); bad = Say(15, red, true);
				Ink(look.textField, white); Ink(look.textArea, white);   // KSP's orange says "needs you" here
				main = Key(17, Color.white); chip = Key(15); chip.onNormal.textColor = chip.onHover.textColor = chip.onActive.textColor = chip.onFocused.textColor = lime; fold = Key(15); fold.alignment = TextAnchor.MiddleLeft; fold.padding.left = 10;
				quiet = Key(13); quiet.wordWrap = false; quiet.padding = new RectOffset(4, 4, 3, 3);
				stepOpen = Key(13); stepDone = Key(13, lime); stepNeeds = Key(13, orange); stepNow = Key(13, Color.white); stepNow.normal.background = stepNow.hover.background = look.button.onNormal.background;   // pressed in
				window = look.window; box = new GUIStyle(look.box); box.normal.background = look.window.normal.background; box.padding = new RectOffset(8, 8, 6, 6);
			}

			void OnGUI()
			{
				ui = Mathf.Min(Mathf.Clamp(GameSettings.UI_SCALE, 0.8f, 2f), Screen.height / 960f);   // as KSP scales its own windows, as long as the panel fits
				if (!open) return;
				Styles(); GUI.skin = look; GUI.matrix = Matrix4x4.Scale(new Vector3(ui, ui, 1f));
				float w = Screen.width / ui, h = Screen.height / ui;
				if (testing) { GUI.Box(new Rect(Panel + 20f, 20f, 380f, 34f), "", box); GUI.Label(new Rect(Panel + 32f, 25f, 360f, 26f), "Testing the speed, about nine seconds..."); return; }
				Event e = Event.current; typing = GUIUtility.keyboardControl != 0;
				if (typing && (e.type == EventType.KeyDown && (e.keyCode == KeyCode.Return && !(tab == 6 && node != null) || e.keyCode == KeyCode.Escape) || e.type == EventType.MouseDown && OnPicture())) GUIUtility.keyboardControl = 0;   // the config text has lines
				try
				{
					Side(h);
					if (one != null) { Bar(new Rect(Panel + 10f, h - 86f, w - Panel - 20f, 80f)); Caption(w); }
					if (browsing) Browser(h); else if (choosing) Mine(h);
					if (GUI.tooltip.Length > 0 && e.type == EventType.Repaint)
					{
						var tip = new GUIContent(GUI.tooltip); float high = small.CalcHeight(tip, 300f); var at = new Rect(Panel + 12f, Mathf.Clamp(e.mousePosition.y - 12f, 8f, h - high - 24f), 320f, high + 14f);
						GUI.Box(at, "", box); GUI.Box(at, "", box); small.Draw(new Rect(at.x + 10f, at.y + 7f, 300f, high), tip, false, false, false, false);
					}
				}
				catch (ArgumentException) when (e.type != EventType.Layout && e.type != EventType.Repaint) { GUIUtility.ExitGUI(); }   // a click added a control in the middle of drawing: it is laid out from the next pass on
			}

			// the one button to press next, green: the theme's own picture, tinted
			static bool Main(string label, params GUILayoutOption[] o)
			{
				Color was = GUI.backgroundColor; GUI.backgroundColor = new Color(0.45f, 0.85f, 0.3f);
				bool pressed = GUILayout.Button(label, main, o); GUI.backgroundColor = was; return pressed;
			}

			// what the animal still lacks to show up in the game: on which page, in words, and the action that has no animation
			struct Need { public int page; public string what, role; }
			List<Need> Needs()
			{
				var r = new List<Need>(); if (node == null || vis == null || def == null) return r;
				string medium = node.GetValue("medium"); bool always = medium == "air" && node.GetValue("flight") == "always";
				if ((node.GetValue("title") ?? "").Trim().Length == 0) r.Add(new Need { page = 0, what = "a name" });
				if (def.Plant) { }   // stands still
				else if (medium == "water") { if (vis.swim == null && vis.swarm == null) r.Add(new Need { page = 1, what = "a swimming animation", role = "swim" }); }
				else if (!always && vis.walk == null) r.Add(new Need { page = 1, what = "a walking animation", role = "walk" });
				if (medium == "air" && vis.fly == null) r.Add(new Need { page = 1, what = "a flying animation", role = "fly" });
				if (livesOn.Count == 0 && !Nesting) r.Add(new Need { page = 4, what = def.Unique ? "a spot on the map" : noRoom.Count > 0 ? "a home within its limits" : Wet ? "a home in the sea" : "a home" });
				return r;
			}
			internal string Missing() => string.Join(", ", Needs().Select(n => n.what).ToArray());
			bool Wet => node.GetValue("medium") == "water" || node.GetValue("seaFloor") == "true";

			internal string Picking => picking; internal float Across => ground.transform.localScale.x; internal float Square => square;   // for the in-game test
			internal bool SaidGood => tone == Tone.Good;
			internal void TestLives(string medium) { node.SetValue("medium", medium, true); node.RemoveValue("seaFloor"); Rehome(); Rebuild(); }
			internal void TestOpen(params string[] folds) { foreach (string f in folds) Opened(f, true); }
			internal void TestStart() => Clear();

			internal void Go(int page) { tab = page; cutting = false; scroll = Vector2.zero; status = ""; }
			float lit;   // until then the landscapes on the Home page glow: "Take me there"
			void Take(Need n) { Go(n.page); if (n.role != null) picking = n.role; if (n.page == 4 && noRoom.Count > 0) Opened("limits", true); lit = Time.unscaledTime + 2.5f; }

			// back to the start page; the changes, if any, are gone
			void Clear() { Drop(); FreeLods(); node = null; done = saved = null; status = ""; Draft(); draft = null; scroll = Vector2.zero; }

			// the panel: the steps on top, the page, and at its foot what the editor has to say and the one button to press next
			void Side(float h)
			{
				GUILayout.BeginArea(new Rect(0f, 0f, Panel, h), node == null ? "Creature editor" : "Creature editor: " + Called(node), window);
				GUILayout.BeginHorizontal();
				GUILayout.Label(node != null && leaving == null && Unsaved ? "Not saved" : "", note, GUILayout.Height(22)); GUILayout.FlexibleSpace();
				if (node != null)
				{
					GUI.enabled = undo.Count > 0; if (GUILayout.Button("Undo", quiet, GUILayout.Width(52))) next = Undo; GUI.enabled = true;
					if (GUILayout.Button(new GUIContent("Start page", "Open or make another animal."), quiet, GUILayout.Width(80))) next = () => Leave(Clear);
				}
				if (GUILayout.Button("Close", quiet, GUILayout.Width(56))) next = () => Leave(Close);
				GUILayout.EndHorizontal();
				if (leaving != null && node != null)
				{
					GUILayout.Label("Leave without saving your changes to " + Called(node) + "?", warn);
					if (Main("Save them first")) next = () => { leaving = null; Go(5); };
					GUILayout.BeginHorizontal();
					if (GUILayout.Button("Leave, don't save")) next = () => { Action go = leaving; leaving = null; Clear(); go(); };
					if (GUILayout.Button("Stay here")) next = () => leaving = null;
					GUILayout.EndHorizontal();
				}
				List<Need> needs = Needs();
				if (node != null)
				{
					if (Array.IndexOf(steps, tab) >= 0) step = tab; seen.Add(tab);
					GUILayout.BeginHorizontal();
					for (int i = 0; i < steps.Length; i++)
					{
						int k = steps[i]; bool lacks = needs.Any(n => n.page == k), ready = !lacks && (k == 5 ? !Unsaved && (Home(node) ?? "").IndexOf('/') > 0 : seen.Contains(k) && tab != k);
						if (GUILayout.Button((i + 1) + (lacks ? " !" : ready ? " \u2713" : "") + "\n" + tabs[k], tab == k ? stepNow : lacks ? stepNeeds : ready ? stepDone : stepOpen, GUILayout.Width((Panel - 32f) / 5f), GUILayout.Height(44f)) && tab != k) next = () => Go(k);
					}
					GUILayout.EndHorizontal();
					GUILayout.BeginHorizontal(); GUILayout.Label("Optional:", small, GUILayout.Width(66));
					foreach (int k in new[] { 2, 7, 6 }) if (GUILayout.Toggle(tab == k, tabs[k], quiet, GUILayout.Width(110)) && tab != k) next = () => Go(k);
					GUILayout.EndHorizontal();
				}
				scroll = GUILayout.BeginScrollView(scroll, GUIStyle.none, GUI.skin.verticalScrollbar);
				if (node == null) StartPage();
				else switch (tab) { case 0: ModelTab(); break; case 1: ClipsTab(); break; case 2: DetailTab(); break; case 3: BehaviourTab(); break; case 4: HomeTab(); break; case 5: SaveTab(); break; case 7: SoundTab(); break; default: TextTab(); break; }
				GUILayout.EndScrollView();
				if (node != null) foreach (string w in warnings.Where(w => !w.Contains("one of a kind (unique)") && !w.Contains("no HABITAT"))) GUILayout.Label(w, warn);   // those the Home page says in its own words
				if (status.Length > 0) GUILayout.Label(status, tone == Tone.Good ? good : tone == Tone.Needs ? warn : tone == Tone.Bad ? bad : small);
				if (node != null && leaving == null) Foot(needs);
				GUILayout.EndArea();
			}

			void Foot(List<Need> needs)
			{
				bool there = needs.Any(n => n.page == tab);   // on the page that can mend it: no button to it
				if (needs.Count > 0)
				{
					GUILayout.BeginHorizontal(); GUILayout.Label("Still missing: " + string.Join(", ", needs.Select(n => n.what).ToArray()), warn);
					if (!there && tab != 5 && GUILayout.Button("Take me there", GUILayout.Width(130))) next = () => Take(needs[0]);
					GUILayout.EndHorizontal();
				}
				if (tab == 2 || tab == 6 || tab == 7)
				{
					bool typedIn = tab == 6 && text != null && text != textShown;
					if (Main(typedIn ? "Check and keep my changes" : "Done, back to " + tabs[step], GUILayout.Height(38))) next = typedIn ? (Action)TakeText : () => Go(step);
				}
				else if (tab != 5)
				{
					int to = steps[Array.IndexOf(steps, tab) + (tab == 0 && Rooted ? 2 : 1)];   // a plant has no animations
					if (Main("Next: " + tabs[to], GUILayout.Height(38))) next = () => Go(to);
				}
				else
				{
					// the main button is what helps most: with something missing that is mending it, but saving is always open
					if (needs.Count > 0 && Main("Take me to what is missing", GUILayout.Height(38))) next = () => Take(needs[0]);
					if (savingWhy != null) GUILayout.Label(savingWhy, warn);
					GUI.enabled = saving != null; Action go = saving;
					if (needs.Count > 0 ? GUILayout.Button(saving != null && Unsaved ? savingWord + " as it is" : savingWord, GUILayout.Height(38)) : Main(savingWord, GUILayout.Height(38))) next = go;
					GUI.enabled = true;
				}
			}

			ConfigNode draft;   // unsaved work of last time

			// nothing open yet: what to start with, and below that the tools for packs and planets
			void StartPage()
			{
				if (draft == null) draft = Kept() ?? new ConfigNode();
				ConfigNode d = draft.GetNode("FAUNA_SPECIES");
				if (d != null && Main("Go on with " + Called(d) + " (not saved yet)", GUILayout.Height(40))) next = () => Edit(d, draft.GetValue("file"));
				Head("New animal or plant from a 3D model");
				GUILayout.Label("A .glb file, as Sketchfab and Blender export it. An animal needs animations, a plant doesn't. Five steps lead from there to an animal in your game.", small);
				if (d == null ? Main("Open a model file...", GUILayout.Height(40)) : GUILayout.Button("Open a model file...", GUILayout.Height(40))) next = () => { swap = false; soundFor = null; List(dir ?? Downloads()); browsing = true; choosing = false; };
				GUILayout.Label("No model at hand? Practise with one of ours:", small);
				GUILayout.BeginHorizontal();
				for (int k = 0; k < samples.Length; k++) { int s = k; if (File.Exists(Sample(s)) && GUILayout.Button(new[] { "Land animal", "Bird swarm", "Fish swarm" }[s])) next = () => TrySample(s); }
				GUILayout.EndHorizontal();
				Head("Existing animals");
				if (GUILayout.Button("Change one of my animals...", GUILayout.Height(34))) next = () => { choosing = true; browsing = false; };
				if (Fold("ours", "Recolour or resize a Kerbin Fauna animal or plant"))
				{
					GUILayout.Label("Choose one. It becomes a new one of your own, the original stays.", small);
					ConfigNode[] ours = GameDatabase.Instance.GetConfigNodes("FAUNA_SPECIES").Where(x => (x.GetNode("MODEL")?.GetValue("bundle") ?? x.GetNode("MODEL")?.GetValue("glb") ?? "").StartsWith("KerbinFauna/", StringComparison.OrdinalIgnoreCase)).OrderBy(Called).ToArray();
					for (int i = 0; i < ours.Length; i += 3)
					{
						GUILayout.BeginHorizontal();
						foreach (ConfigNode s in ours.Skip(i).Take(3)) if (GUILayout.Button(Called(s), chip, GUILayout.Width(136))) next = () => MakeVariant(s);
						GUILayout.EndHorizontal();
					}
				}
				Head("Share and install");
				if (Fold("pack", "Share my animals: build a pack")) PackPart();
				if (Fold("install", "Install an animal pack")) InstallPart();
				Head("For planet makers");
				if (Fold("places", "The landscapes of a world")) PlacesPart();
			}

			void ModelTab()
			{
				ConfigNode m = node.GetNode("MODEL"); float length = Length;
				Field("Name", "title"); if (Clash) GUILayout.Label(Taken, warn);
				string about = node.GetValue("description") ?? "", now;
				GUILayout.BeginHorizontal(); GUILayout.Label(Tip("Description"), GUILayout.Width(90)); now = GUILayout.TextArea(about, GUILayout.MinWidth(100), GUILayout.MinHeight(26)); GUILayout.EndHorizontal();
				if (now != about) node.SetValue("description", Plain(now.Replace("\n", " ")), true);
				double[] s = Catalogue.Vec(node.GetValue("size")), first = Catalogue.Vec(basis?.GetValue("size")); float tall = Rooted ? (float)s[1] / length : 1f;   // a plant is as big as it is high
				length *= tall; float was = first != null && first.Length == 3 ? (float)first[Rooted ? 1 : 2] : length;
				if (Slide(Rooted ? "Height" : "Length", ref length, 0.05f, 40f, " m", true, false, was, Mathf.Abs(length - was) > 0.004f * was ? (Action)(() => Size(was / tall)) : null)) Size(length / tall);
				s = Catalogue.Vec(node.GetValue("size")); length = (float)s[2];
				GUILayout.Label(s[0].ToString("0.00") + " m wide, " + (Rooted ? s[2].ToString("0.00") + " m across" : s[1].ToString("0.00") + " m high") + ". The figure beside it is a Kerbal, 1 m tall.", small);
				Slide("Weight", node, "mass", 100f, 0.02f, 50000f, " kg", true);
				GUILayout.Space(6);
				if (Fold("stand", Rooted ? "It floats or sinks" : "It faces the wrong way, floats or sinks"))
				{
					void Turns(string label, params KeyValuePair<string, Vector3>[] b)
					{
						GUILayout.BeginHorizontal(); GUILayout.Label(label, GUILayout.Width(90));
						foreach (var t in b) if (GUILayout.Button(t.Key)) next = () => Turn(t.Value.x, t.Value.y, t.Value.z);
						GUILayout.EndHorizontal();
					}
					KeyValuePair<string, Vector3> By(string label, float x, float y, float z) => new KeyValuePair<string, Vector3>(label, new Vector3(x, y, z));
					if (!Rooted) GUILayout.Label("The yellow arrow on the ground shows its front.", small);
					Turns("Turn", By("< 90°", 0f, -90f, 0f), By("< 5°", 0f, -5f, 0f), By("5° >", 0f, 5f, 0f), By("90° >", 0f, 90f, 0f));
					Turns("Tip over", By("Forward", 90f, 0f, 0f), By("Back", -90f, 0f, 0f), By("Left", 0f, 0f, 90f), By("Right", 0f, 0f, -90f));
					if (Slide("Height above ground", ref lift, -0.25f * length, 0.25f * length, " m", false, false, 0f, Mathf.Abs(lift) > 1e-4f ? (Action)(() => { lift = 0f; Size(Length); }) : null)) Size(length);
					if (!Variant) FeetPart();
				}
				if (Fold("colour", "Colour"))
				{
					double[] t3 = Catalogue.Vec(m.GetValue("tint")); if (t3 == null || t3.Length != 3) t3 = new[] { 1.0, 1.0, 1.0 };
					void Tint(int i, float v) { t3[i] = v; m.SetValue("tint", string.Join(", ", t3.Select(x => N((float)x)).ToArray()), true); }
					for (int i = 0; i < 3; i++) { int k = i; float v = (float)t3[i]; if (Slide(new[] { "Red", "Green", "Blue" }[i], ref v, 0f, 1.5f, "", false, false, 1f, Mathf.Abs(v - 1f) > 0.004f ? (Action)(() => Tint(k, 1f)) : null)) Tint(i, v); }
					GUILayout.Label("1 is the model's own colour.", small);
				}
				if (model != null && model.Parts.Count > 1 && Fold("parts", "Hide parts of the model"))
				{
					GUILayout.Label("Blue parts are shown. Press a stand or a backdrop to hide it.", small);
					foreach (string p in model.Parts) Tick(m, "hide", p, p, false);
				}
				if (Variant) return;
				GUILayout.Space(10);
				if (GUILayout.Button(new GUIContent("Replace the model, keep all settings...", "For a model you changed and exported again."))) next = () => { swap = true; soundFor = null; List(dir ?? Downloads()); browsing = true; choosing = false; };
			}

			// ---- the feet: every clip on the ground is set down on them (FaunaWorld.Stand). Found by themselves, or clicked on the model ----

			internal bool footing; string under = ""; Vector3 pressed; GameObject painted;
			sealed class Skin { public SkinnedMeshRenderer sr; public Mesh own, copy; public Material[] mats; public int[] tris; public BoneWeight[] weights; }
			readonly List<Skin> paint = new List<Skin>();
			bool Picked() => !string.IsNullOrEmpty(node.GetNode("MODEL").GetValue("feet"));
			internal string[] FeetNow => vis?.feet ?? new string[0];

			internal void Footing(bool on)
			{
				if (!on) { Unpaint(); footing = false; return; }
				Show("idle"); footing = true; under = ""; Opened("stand", true);
			}

			void FeetPart()
			{
				if (vis == null || node.GetValue("medium") == "water") return;
				if (vis.prefab.GetComponentInChildren<SkinnedMeshRenderer>() == null) { GUILayout.Label("This model has no bones, so it has no feet to choose. Its lowest point is the ground.", small); return; }
				GUILayout.BeginHorizontal(); GUILayout.Label("Feet: " + FeetNow.Length + (Picked() ? " chosen" : " found"), GUILayout.Width(135));
				if (GUILayout.Button(footing ? "Done" : "Choose the feet...")) next = () => Footing(!footing);
				GUILayout.EndHorizontal();
				if (!footing) return;
				GUILayout.Label("Green parts are its feet: every animation puts them on the ground. Click a part of the animal in the preview to make it a foot, click a green one to take it away.", small);
				foreach (string f in FeetNow)
				{
					GUILayout.BeginHorizontal(); GUILayout.Label(f, small, GUILayout.Width(180)); string up = Above(f);
					GUI.enabled = up != null; if (GUILayout.Button(new GUIContent("Up the leg", "Takes the next bone up, so more of the leg counts as foot."))) next = () => SetFeet(FeetNow.Select(x => x == f ? up : x));
					GUI.enabled = true; if (GUILayout.Button("Remove")) next = () => SetFeet(FeetNow.Where(x => x != f));
					GUILayout.EndHorizontal();
				}
				GUILayout.Label(under.Length > 0 ? "Under the mouse: " + under : " ", small);
				if (Picked() && GUILayout.Button("Find the feet by itself again")) next = () => node.GetNode("MODEL").RemoveValue("feet");
			}

			string Above(string bone)
			{
				foreach (SkinnedMeshRenderer sr in vis.prefab.GetComponentsInChildren<SkinnedMeshRenderer>())
					foreach (Transform b in sr.bones) if (b != null && b.name == bone && Array.IndexOf(sr.bones, b.parent) >= 0) return b.parent.name;
				return null;
			}

			void SetFeet(IEnumerable<string> names)
			{
				string[] n = names.Distinct().ToArray();
				if (n.Length == 0) { Say("One foot has to stay. Choose the right one first, then remove this one.", Tone.Needs); return; }
				status = ""; node.GetNode("MODEL").SetValue("feet", string.Join(", ", n), true);
			}

			// what is under the mouse lights up yellow, a click (not a drag, that turns the view) adds or removes it
			void PickFeet()
			{
				Skin s = null; int v = -1; string now = "";
				if (painted != one.near[0].go) { Unpaint(); Copies(); under = null; }
				if (OnPicture() && GUIUtility.hotControl == 0 && Hit(Input.mousePosition, out s, out v)) now = s.sr.bones[s.weights[v].boneIndex0].name;
				if (now != under) { under = now; Paint(); }
				if (Input.GetMouseButtonDown(0)) pressed = Input.mousePosition;
				if (Input.GetMouseButtonUp(0) && s != null && (Input.mousePosition - pressed).magnitude < 6f) Choose(s, v);
			}

			void Choose(Skin s, int v)
			{
				string bone = s.sr.bones[s.weights[v].boneIndex0].name, lit = FeetNow.FirstOrDefault(f => GaitProbe.Skin(s.sr, new[] { f })?[v] == true);
				SetFeet(lit != null ? FeetNow.Where(f => f != lit) : FeetNow.Concat(new[] { bone }));
			}
			internal bool InBar => button != null; internal int Herding => many?.near.Length ?? 0;
			internal Vector3 FootAt(string bone) => Middle(bone);
			Vector3 Middle(string bone)   // of the foot's skin on the screen
			{
				Vector3 sum = Vector3.zero; int n = 0; var mesh = new Mesh();
				foreach (Skin s in paint) { bool[] on = GaitProbe.Skin(s.sr, new[] { bone }); if (on == null) continue; s.sr.BakeMesh(mesh); Vector3[] p = mesh.vertices; Matrix4x4 m = Matrix4x4.TRS(s.sr.transform.position, s.sr.transform.rotation, Vector3.one); for (int i = 0; i < p.Length; i++) if (on[i]) { sum += m.MultiplyPoint3x4(p[i]); n++; } }
				Destroy(mesh); return cam.WorldToScreenPoint(sum / Mathf.Max(n, 1));
			}
			internal bool ClickFoot(Vector3 mouse) { if (!Hit(mouse, out Skin s, out int v)) return false; Choose(s, v); return true; }

			// copies of the meshes with two more layers of faces: the feet, and what is under the mouse
			void Copies()
			{
				NearModel m = one.near[0]; painted = m.go;
				if (m.level != 0) { Lods.Apply(m.go, vis.levels[0].meshes); m.level = 0; }
				foreach (SkinnedMeshRenderer sr in m.go.GetComponentsInChildren<SkinnedMeshRenderer>())
				{
					Mesh own = sr.sharedMesh; if (own == null || !own.isReadable || own.boneWeights.Length == 0) continue;
					var s = new Skin { sr = sr, own = own, copy = Instantiate(own), mats = sr.sharedMaterials, tris = own.triangles, weights = own.boneWeights };
					int n = own.subMeshCount; s.copy.subMeshCount = n + 2; sr.sharedMesh = s.copy;
					sr.sharedMaterials = Enumerable.Range(0, n).Select(k => s.mats[Math.Min(k, s.mats.Length - 1)]).Concat(new[] { green, yellow }).ToArray(); paint.Add(s);
				}
			}

			void Paint()
			{
				foreach (Skin s in paint)
					for (int k = 0; k < 2; k++)
					{
						bool[] on = GaitProbe.Skin(s.sr, k == 0 ? FeetNow : new[] { under }); var t = new List<int>();
						if (on != null) for (int i = 0; i < s.tris.Length; i += 3) if ((on[s.tris[i]] ? 1 : 0) + (on[s.tris[i + 1]] ? 1 : 0) + (on[s.tris[i + 2]] ? 1 : 0) >= 2) { t.Add(s.tris[i]); t.Add(s.tris[i + 1]); t.Add(s.tris[i + 2]); }
						s.copy.SetTriangles(t, s.own.subMeshCount + k, false);
					}
			}

			void Unpaint()
			{
				foreach (Skin s in paint) { if (s.sr != null) { s.sr.sharedMesh = s.own; s.sr.sharedMaterials = s.mats; } Destroy(s.copy); }
				paint.Clear(); painted = null;
			}

			// the nearest face of the animal, in the pose it is in, under this point of the screen; vertex: that corner of it nearest to the point
			bool Hit(Vector3 mouse, out Skin skin, out int vertex)
			{
				skin = null; vertex = -1; float best = float.MaxValue; Ray ray = cam.ScreenPointToRay(mouse); var mesh = new Mesh();
				foreach (Skin s in paint)
				{
					s.sr.BakeMesh(mesh); Vector3[] p = mesh.vertices;
					Matrix4x4 m = Matrix4x4.TRS(s.sr.transform.position, s.sr.transform.rotation, Vector3.one).inverse; Vector3 o = m.MultiplyPoint3x4(ray.origin), d = m.MultiplyVector(ray.direction);
					for (int i = 0; i < s.tris.Length; i += 3)
					{
						Vector3 a = p[s.tris[i]], e = p[s.tris[i + 1]] - a, f = p[s.tris[i + 2]] - a, h = Vector3.Cross(d, f); float det = Vector3.Dot(e, h); if (Mathf.Abs(det) < 1e-12f) continue;
						Vector3 q = o - a, r = Vector3.Cross(q, e); float u = Vector3.Dot(q, h) / det, w = Vector3.Dot(d, r) / det, at = Vector3.Dot(f, r) / det;
						if (u < 0f || w < 0f || u + w > 1f || at <= 0f || at >= best) continue;
						best = at; skin = s; vertex = s.tris[1f - u - w >= Mathf.Max(u, w) ? i : u >= w ? i + 1 : i + 2];
					}
				}
				Destroy(mesh); return skin != null;
			}

			static readonly Dictionary<string, string> means = new Dictionary<string, string>
			{
				{ "idle", "Standing" }, { "walk", "Walking" }, { "run", "Running" }, { "graze", "Grazing" }, { "eat", "Eating prey" }, { "rest", "Lying down" }, { "alert", "Looking up" }, { "stalk", "Stalking" },
				{ "die", "Dying" }, { "fly", "Flying" }, { "glide", "Gliding" }, { "takeoff", "Taking off" }, { "land", "Landing" }, { "swim", "Swimming" }, { "trot", "Trotting" }
			};
			static readonly Dictionary<string, string> without = new Dictionary<string, string>
			{
				{ "walk", "needed" }, { "swim", "needed" }, { "fly", "needed" }, { "run", "not set: it can't sprint" }, { "die", "not set: it falls over" }, { "idle", "not set: it stops in mid-step" }, { "stalk", "not set: it walks" }, { "glide", "not set: it flaps" }
			};

			// what an animal of this kind does
			IEnumerable<string> Acts()
			{
				string medium = node.GetValue("medium"); bool hunts = node.GetValue("diet") == "predator";
				if (Rooted) return new[] { "idle" };
				if (medium == "water") return new[] { "swim", "die" };
				var r = new List<string> { "idle", "walk", "run", hunts ? "eat" : "graze", "rest", "alert" };
				if (hunts) r.Add("stalk");
				r.Add("die");
				if (medium == "air") r.AddRange(new[] { "fly", "glide", "takeoff", "land" });
				return r;
			}

			float Long(string c) { AnimationClip k = model.Prefab.GetComponent<Animation>()?.GetClip(c); return k != null ? k.length : 0f; }

			void ClipsTab()
			{
				if (Rooted) { GUILayout.Label("A plant needs no animation: there is nothing to do here.", good); return; }
				if (node.GetValue("medium") == "water" && vis?.swarm != null) { GUILayout.Label("The game moves the tails of a fish swarm itself. It needs no animations: there is nothing to do here.", good); return; }
				ConfigNode m = node.GetNode("MODEL"), a = m.GetNode("ANIMATION") ?? m.AddNode("ANIMATION");
				string[] acts = Acts().ToArray(); if (Array.IndexOf(acts, picking) < 0) picking = acts[0];
				int set = acts.Count(r => a.HasValue(r)); List<Need> needs = Needs(); bool lacks = needs.Any(n => n.page == 1);
				GUILayout.Label(lacks ? "Choose the orange action, then press \"Use\" beside the animation that shows it." : set + " of " + acts.Length + " actions have an animation. The rest is optional, so there is nothing you must do here.", lacks ? warn : good);
				Head("Choose an action");
				foreach (string r in acts)
				{
					string c = a.GetValue(r); bool must = needs.Any(n => n.role == r);
					GUILayout.BeginHorizontal();
					if (GUILayout.Toggle(picking == r, means[r], chip, GUILayout.Width(120)) && picking != r) next = () => Show(r);
					GUILayout.Label(c ?? (without.TryGetValue(r, out string x) && !(r == "idle" && acts.Contains("swim")) ? x : r == "idle" ? "not set" : "not set: it stands"), must ? warnValue : c == null ? note : value);
					GUILayout.FlexibleSpace(); if (c != null && GUILayout.Button("Clear", quiet, GUILayout.Width(52))) next = () => a.RemoveValue(r);
					GUILayout.EndHorizontal();
				}
				Head("Choose its animation");
				GUILayout.Label("Press a name to watch it, then \"Use\" to take it for " + means[picking].ToLowerInvariant() + ".", small);
				if (model == null) return;
				ConfigNode[] cuts = m.GetNodes("CLIP");
				foreach (string c in model.Clips)
				{
					GUILayout.BeginHorizontal();
					if (GUILayout.Toggle(solo == c, c, chip, GUILayout.Width(200)) && solo != c) next = () => { string keep = picking; Show("idle"); picking = keep; solo = c; soloAt = 0f; side = cutting = false; };
					GUILayout.Label(Long(c).ToString("0.0") + " s", small, GUILayout.Width(40)); GUILayout.FlexibleSpace();
					if (a.GetValue(picking) == c) GUILayout.Label("in use", good, GUILayout.Width(70)); else if (GUILayout.Button("Use", quiet, GUILayout.Width(70))) next = () => { a.SetValue(picking, c, true); Show(picking); };
					ConfigNode made = cuts.FirstOrDefault(q => q.GetValue("name") == c);
					if (made != null && GUILayout.Button("Delete", quiet, GUILayout.Width(56))) next = () => sure = sure == "clip " + c ? null : "clip " + c;
					GUILayout.EndHorizontal();
					if (made == null || sure != "clip " + c) continue;
					string used = string.Join(", ", Creator.Roles.Where(r => a.GetValue(r) == c).Select(r => means[r].ToLowerInvariant()).ToArray());
					GUILayout.Label("Delete the piece \"" + c + "\"?" + (used.Length > 0 ? " It is in use for " + used + "." : ""), warn);
					if (GUILayout.Button("Delete it")) next = () => { sure = null; m.RemoveNode(made); foreach (string r in Creator.Roles) if (a.GetValue(r) == c) a.RemoveValue(r); Show("idle"); };
				}
				if (solo != null && !cutting && Slide("Moment", ref soloAt, 0f, Long(solo), " s")) paused = true;
				if (solo != null && !Variant && !cuts.Any(q => q.GetValue("name") == solo))
				{
					bool cut = GUILayout.Toggle(cutting, " Cut a piece out of this animation");
					if (cut != cutting) next = () => { cutting = cut; cutA = 0f; cutB = Long(solo); cutName = "my " + means[picking].ToLowerInvariant(); };
					if (cutting)
					{
						float len = Long(solo);
						if (Slide("From", ref cutA, 0f, len, " s")) { cutA = Mathf.Min(cutA, cutB - 0.05f); soloAt = cutA; }
						if (Slide("To", ref cutB, 0f, len, " s")) { cutB = Mathf.Max(cutB, cutA + 0.05f); soloAt = Mathf.Max(cutA, cutB - 0.4f); }
						GUILayout.Label("For one long animation that holds several. Only that piece plays now. Move the ends until it repeats without a jerk.", small);
						cutName = Words("Call it", cutName, 200f); string n = cutName.Trim();
						GUI.enabled = n.Length > 0 && !model.Clips.Contains(n) && n.IndexOfAny("{}=,/".ToCharArray()) < 0;
						if (GUILayout.Button("Cut it out and use it for " + means[picking].ToLowerInvariant())) next = () =>
						{
							ConfigNode q = m.AddNode("CLIP"); q.AddValue("name", n); q.AddValue("from", solo); q.AddValue("start", N(cutA)); q.AddValue("end", N(cutB));
							a.SetValue(picking, n, true); cutting = false; Show(picking);
						};
						GUI.enabled = true;
					}
				}
				GUILayout.Space(8);
				if (!Fold("pace", node.GetValue("medium") == "water" ? "The tail beats too fast or too slow" : "The feet slide, or it runs too slowly")) return;
				if (node.GetValue("medium") == "water") { Slide("Tail beat fits", a, "walkSpeed", 1.3f, 0.05f, 10f, " m/s", true); return; }
				bool hand = a.GetValue("measure") == "false", by = GUILayout.Toggle(hand, " Set the ground speeds yourself");
				if (by && !hand && vis != null) next = () => { a.SetValue("measure", "false", true); a.SetValue("walkSpeed", N((float)vis.walkClipSpeed), true); a.SetValue("runSpeed", N((float)Math.Max(vis.runClipSpeed, vis.walkClipSpeed * 1.3)), true); };
				if (!by && hand) next = () => { a.RemoveValue("measure"); a.RemoveValue("walkSpeed"); a.RemoveValue("runSpeed"); };
				if (hand) { Slide("Walk", a, "walkSpeed", 1f, 0.02f, 10f, " m/s", true, false, true); if (a.HasValue("run")) Slide("Run", a, "runSpeed", 4f, 0.05f, 40f, " m/s", true, false, true); }
				else GUILayout.Label("The editor measures them from the feet. Set them yourself only if the discs under the feet stay red.", small);
				Slide("Running speed-up", a, "runPlay", 1f, 1f, 8f, " x", true);
			}

			internal bool advanced { get { return Opened("numbers"); } set { Opened("numbers", value); } }
			bool Fit(int k) => triedMs[k] <= 1.1 * target;   // two tests differ by some percent

			void DetailTab()
			{
				ConfigNode m = node.GetNode("MODEL"); bool swarm = def != null && SwarmSize(def) > 0; if (model == null) return;
				if (Variant) { GUILayout.Label("This is a Kerbin Fauna model. It is already made for speed, there is nothing to set.", small); return; }
				float count = Mathf.Min(F(m, "triangles", model.Triangles), model.Triangles);
				GUILayout.Label("How finely it is drawn. New models start at High. Try Low: if it doesn't look blocky close up, keep it, and the game runs faster.", small);
				GUILayout.BeginHorizontal();
				int[] levels = swarm ? new[] { 300, 600, 1000 } : new[] { 1500, 4000, 8000 }; bool simple = false;
				for (int k = 0; k < 3; k++)
				{
					int most = Mathf.Min(levels[k], model.Triangles); bool all = k > 0 && levels[k - 1] >= model.Triangles; simple |= all;   // a simple model is at its finest already
					GUI.enabled = !all; if (GUILayout.Toggle(!all && (int)count == most, new[] { "Low", "Medium", "High" }[k], chip, GUILayout.Height(30)) && !all && (int)count != most) next = () => { Keep(most); if (!swarm) m.SetValue("lods", Levels, true); };
				}
				GUI.enabled = true; GUILayout.EndHorizontal();
				if (simple) GUILayout.Label("Your model has only " + model.Triangles.ToString("#,0") + " triangles, so the grey ones would look the same.", small);
				GUILayout.Space(6);
				if (GUILayout.Button("Test the speed of a " + (swarm ? "swarm" : "herd") + " (9 seconds)", GUILayout.Height(34))) next = () => StartCoroutine(Bench());
				if (triedWith.Count > 0)
				{
					double ms = triedMs[triedMs.Count - 1]; bool fits = Fit(triedMs.Count - 1);
					GUILayout.Label((fits ? "Runs well: it uses " : "Too heavy: it uses ") + (ms / 0.1667).ToString("0") + " % of the time of a frame at 60 fps.", fits ? good : warn);
					if (!fits && swarm)
					{
						int n = (int)Math.Max(50, SwarmSize(def) * target / ms); int tens = (int)Math.Pow(10, Math.Max(0, (int)Math.Log10(n) - 1)); n = n / tens * tens;   // two digits
						if (GUILayout.Button("Use " + n.ToString("#,0") + " animals: that should just fit")) next = () => { m.SetValue(node.GetValue("medium") == "water" ? "school" : "flock", N(n), true); };
					}
					if (speedChanged) GUILayout.Label("Your computer runs at another speed than in the last test (heat or battery), so the older results are gone.", warn);
					GUILayout.Label("Measured on this computer, close to the animals. If you share it, leave room for slower ones.", small);
				}
				GUILayout.Space(8);
				if (!Fold("numbers", "Exact numbers")) return;
				if (Slide("Triangles", ref count, 30f, Mathf.Max(31f, model.Triangles), "", true, true)) Keep((int)count);
				GUILayout.Label("Of " + model.Triangles.ToString("#,0") + " in your file, which stays as it is. Kerbin Fauna's own animals have 250 to 1,100 in a swarm and 1,000 to 7,500 in a herd.", small);
				GUILayout.Space(6);
				Slide("Time allowed", ref target, 0.1f, 8f, " ms", true);
				GUILayout.Label("That is " + (target / 0.1667f).ToString("0") + " % of a frame at 60 fps.", small);
				for (int k = Math.Max(0, triedWith.Count - 5); k < triedWith.Count; k++)
					GUILayout.Label(triedWith[k].ToString("#,0") + " triangles: " + triedMs[k].ToString("0.00") + " ms, " + (Fit(k) ? "fits" : "too slow"), Fit(k) ? value : warnValue);
				if (triedWith.Count > 0)
				{
					int fit = Fits;
					if (fit <= 50 && !Fit(triedMs.Count - 1)) GUILayout.Label("Fewer triangles alone are not enough. Have fewer animals, or allow more time.", warn);
					else if (Mathf.Abs(fit - model.Shown) > 0.25f * model.Shown && GUILayout.Button("Use " + fit.ToString("#,0") + " triangles: that should just fit")) next = () => Keep(fit);
				}
				GUILayout.Space(10);
				if (vis != null && vis.swarm != null)
				{
					GUILayout.Label("A swarm makes its simpler versions by itself:", small);
					for (int l = 0; l < vis.swarm.Triangles.Length; l++) GUILayout.Label(vis.swarm.Triangles[l].ToString("#,0") + " triangles down to " + vis.swarm.Pixels[l].ToString("0") + " pixels on the screen", value);
					return;
				}
				GUILayout.Label("Far away it is drawn with simpler versions of the model. That keeps herds fast.", small);
				if (!m.HasValue("lods") && GUILayout.Button("Make the simpler versions")) next = () => { m.SetValue("lods", Levels, true); Show(role); side = true; };
				if (m.HasValue("lods") && GUILayout.Button("Always draw the full model")) next = () => { m.RemoveValue("lods"); side = false; };
				if (vis == null) return;
				GUILayout.Space(6);
				string[] when = { "", "; below 25 %", "; below 8 %", "; below 2.5 %" };
				GUILayout.Label("Each is used once the animal is smaller than this share of the screen's height:", small);
				for (int l = 0; l < vis.levels.Count; l++)
				{
					int frames = vis.walk != null && vis.levels[l].flips.TryGetValue(vis.walk, out Flip f) ? f.frames?.Length ?? -1 : 0;
					GUILayout.Label(Level(l) + ": " + Triangles(l) + ", " + (l == 0 || frames < 0 ? "moves smoothly" : frames > 0 ? frames + " frames a step" : "still") + when[l], value);
				}
				if (model.Shown > 60000) GUILayout.Label("A heavy model: your first flight takes a few seconds longer to load.", warn);
				if (vis.levels.Count > 1) { bool row = GUILayout.Toggle(side, " Show them side by side"); if (row != side) next = () => { Show(role); side = row; }; }
				GUILayout.Label("Or zoom out with the mouse wheel: they change as they will in flight.", small);
			}

			static string Level(int l) => l == 0 ? "Full model" : "Simpler version " + l;
			string Triangles(int l) => (lod != null ? Lods.Triangles(lod[l]) : model.Shown).ToString("#,0") + " triangles";
			List<CfgNode> Others() => others ?? (others = Nodes("FAUNA_SPECIES"));

			internal void Many(int count)
			{
				ConfigNode m = node.GetNode("MODEL"); m.SetValue(node.GetValue("medium") == "water" ? "school" : "flock", N(count), true);
				if (!m.HasValue("triangles") && model.Triangles > 600) Keep(600);   // a start that runs anywhere; the speed test says how much more
				Rebuild(); Gather();
			}

			// why this prey is never hunted, if so
			Catalogue zoo; ConfigNode speeds;
			Catalogue Zoo() { if (zoo == null) { zoo = new Catalogue(); zoo.Load(Others(), Nodes("FAUNA_BIOMES"), null); } return zoo; }   // every other creature
			ConfigNode Speeds() => speeds ?? (speeds = (File.Exists(PluginFile("speeds.cfg")) ? ConfigNode.Load(PluginFile("speeds.cfg")) : null) ?? new ConfigNode());
			string Doubt(string prey)
			{
				SpeciesDef p = Zoo().Species.Find(s => s.Name == prey); if (p == null || def == null) return "";
				if (!livesOn.Any(b => zoo.CanLiveOn(p, b))) return "  (not on its worlds)";
				if ((p.Stats.Medium == Medium.Water) != (def.Stats.Medium == Medium.Water)) return "  (out of reach)";
				if (def.Stats.Medium == Medium.Air) return p.Mass > def.Mass ? "  (too heavy for it)" : "";
				return def.Stats.Medium != Medium.Water && F(Speeds(), prey, 0f) > 0.9f * def.Stats.RunSpeed ? "  (too fast for it)" : "";
			}

			// another animal's ways, without its looks, size or home
			static readonly string[] ways = { "diet", "prey", "activity", "herdMin", "herdMax", "accel", "lateralAccel", "pivotRate", "yawAccel", "fleeRadius", "alertRadius", "calmAfter", "spread", "range", "rangeSpeed", "endurance", "recovery", "huntRadius", "chaseRadius",
				"hungerTime", "eatTime", "meal", "vigilance", "cohesion", "escapeUphill", "alertNoise", "fleeNoise", "flight", "flySpeed", "minFlySpeed", "climbRate", "flyHeight", "flightInterval", "swimDepth", "depthRange", "breathes", "follows", "eats", "livesAt", "trails", "groups", "provinces", "duels", "lookout", "scavenger", "gathering", "waterDepth", "swimSpeed", "sinks", "draft", "young" };
			internal bool copying { get { return Opened("copy"); } set { Opened("copy", value); } }
			internal bool every { get { return Opened("every"); } set { Opened("every", value); } }
			internal void Like(CfgNode n)
			{
				foreach (string k in ways.Concat(node.GetValue("medium") == "water" ? new[] { "walkSpeed", "runSpeed" } : new string[0])) { string v = n.Get(k); if (v != null) node.SetValue(k, v, true); else node.RemoveValue(k); }
				copying = false; basis = null; Say("It behaves like " + (n.Get("title") ?? n.Get("name")) + " now. Change what you like.", Tone.Good);
			}

			void CopyPart()
			{
				if (!Fold("copy", "Copy the behaviour of another animal")) return;
				GUILayout.Label("This replaces the settings below. The nearest in weight come first.", small);
				float mass = Mathf.Max(F(node, "mass", 50f), 1e-3f); string medium = node.GetValue("medium");
				foreach (CfgNode n in Others().Where(n => n.Get("name") != node.GetValue("name") && (n.Get("medium") ?? "land") == medium && n.Get("diet") != "plant").OrderBy(n => Math.Abs(Math.Log(Math.Max(Heavy(n), 1e-3) / mass))).Take(12))
					if (GUILayout.Button((n.Get("title") ?? n.Get("name")) + ":  " + (n.Get("diet") == "predator" ? "hunter" : "plant eater") + ", " + Heavy(n).ToString("#,0.#") + " kg, herds to " + (n.Get("herdMax") ?? "10"), chip)) next = () => Like(n);
			}
			static double Heavy(CfgNode n) => double.TryParse(n.Get("mass"), NumberStyles.Float, CultureInfo.InvariantCulture, out double m) ? m : 100;

			// what the simple list leaves out: key, name, range, unit, who has it (l land or air, h hunter, a flier, w swimmer, . all), what it is
			static readonly string[][] rest =
			{
				new[] { "alertRadius", "Watches you within", "2", "1000", " m", ".", "Nearer than this it stops and watches you. Normally twice the distance it runs away at." }, new[] { "calmAfter", "Calm again after", "1", "600", " s", ".", "How long it stays on guard once the danger is gone." },
				new[] { "alertNoise", "Noise it looks up at", "20", "140", " dB", ".", "Sounds this loud make it look up." }, new[] { "fleeNoise", "Noise it runs from", "20", "160", " dB", ".", "Sounds this loud make it run." },
				new[] { "spread", "Spread", "1", "200", " m", ".", "How far apart they stand." }, new[] { "range", "Home range", "10", "3000", " m", ".", "How far they wander from where you first meet them." }, new[] { "rangeSpeed", "Home range moves", "0.01", "2", " m/s", ".", "How quickly the middle of their range moves." },
				new[] { "accel", "Speeds up", "0.5", "30", " m/s²", ".", "How quickly it reaches its speed." }, new[] { "lateralAccel", "Turns while running", "0.5", "30", " m/s²", ".", "How tightly it turns at speed." }, new[] { "pivotRate", "Turns on the spot", "0.1", "6", " rad/s", ".", "How quickly it turns on the spot." }, new[] { "yawAccel", "Starts turning", "0.2", "20", " rad/s²", ".", "How quickly a turn begins." },
				new[] { "recovery", "Rests for", "5", "1000", " s", ".", "How long it needs from exhausted to fresh." }, new[] { "escapeUphill", "Flees uphill", "0", "1", "", "l", "0: anywhere. 1: straight up the slope, as goats do." }, new[] { "trotSpeed", "Trotting speed", "0.1", "20", " m/s", "l", "Between walking and running." },
				new[] { "stalkSpeed", "Creeping speed", "0.05", "10", " m/s", "h", "How fast it creeps up on prey." }, new[] { "hungerTime", "Hungry after", "60", "50000", " s", "h", "How long after a meal it hunts again." }, new[] { "eatTime", "Eats for", "10", "5000", " s", "h", "How long it stays at a kill." }, new[] { "meal", "Stops hunting after", "0", "5000", " kg", "h", "The group hunts on until it has eaten this much. 0: one kill is enough." },
				new[] { "climbRate", "Climbing speed", "0.2", "30", " m/s", "a", "How quickly it gains height." }, new[] { "flightInterval", "Flies every", "10", "10000", " s", "a", "How often the herd flies to a new place." }, new[] { "depthRange", "Dives deeper by", "0", "100", " m", "w", "How much deeper a scared one dives." },
				new[] { "regrowTime", "Dead ones replaced after", "600", "1000000", " s", ".", "How long until another takes a dead one's place. A day is Kerbin's, six hours." }
			};

			void EveryPart(bool hunts, bool air, bool water)
			{
				if (!Fold("every", "Every other setting") || def == null) return;
				GUILayout.Label("The game chooses these by itself. Change one only if you know what you want.", small);
				foreach (string[] r in rest)
				{
					if (r[5] == "l" && water || r[5] == "h" && !hunts || r[5] == "a" && !air || r[5] == "w" && !water) continue;
					tips[r[1]] = r[6]; string field = char.ToUpper(r[0][0]) + r[0].Substring(1); float lo = float.Parse(r[2], CultureInfo.InvariantCulture);
					float now = Convert.ToSingle(typeof(SpeciesStats).GetField(field)?.GetValue(def.Stats) ?? def.RegrowTime);   // what it is if the file doesn't say
					Slide(r[1], node, r[0], now, lo, float.Parse(r[3], CultureInfo.InvariantCulture), r[4], lo > 0f, false, true);
				}
				GUILayout.Label("Walking and running speed come from the animations: see the Animations step.", small);
			}

			// a long time as on a clock (a day is Kerbin's)
			static string Span(float s) => s < 5400f ? (s / 60f).ToString("0.#") + " min" : s < 21600f ? (s / 3600f).ToString("0.#") + " h" : (s / 21600f).ToString("0.#") + " d";

			// another way of life needs another home and other animations: the landscapes follow it, and come back when it does. Called before Rebuild: def is still what it was
			string dry;
			void Rehome()
			{
				bool other = def != null && Wet != (def.Stats.Medium == Medium.Water || def.SeaFloor);
				foreach (ConfigNode h in node.GetNodes("HABITAT"))
				{
					if (node.GetValue("medium") != "air") AirLayer(h, null, false);
					if (other) foreach (string k in new[] { "minAltitude", "maxAltitude", "minSlope", "maxSlope", "maxCoast" }) h.RemoveValue(k);   // of the other element, and a swimmer's page has no sliders for them
				}
				ConfigNode any = node.GetNodes("HABITAT").FirstOrDefault(n => !n.HasValue("body")); if (any == null) return;
				if (Creator.HomeFits(Listed(any, "tags"), Wet, any.HasValue("minHeight") || any.HasValue("minPressure"))) return;
				if (Wet) { dry = any.GetValue("tags"); any.SetValue("tags", "ocean", true); } else any.SetValue("tags", dry ?? "grassland", true);
				status = "Its home is now " + (Wet ? "the ocean" : any.GetValue("tags")) + ". Change that under Home.";
			}

			void BehaviourTab()
			{
				bool hunts = node.GetValue("diet") == "predator", air = node.GetValue("medium") == "air", water = node.GetValue("medium") == "water", swarm = vis != null && vis.swarm != null;
				ConfigNode m = node.GetNode("MODEL"); string k = water ? "school" : "flock";
				if (Rooted)
				{
					GUILayout.Label("It is a plant: it stands still and needs no animation.", body); if (GUILayout.Button("Make it an animal", quiet, GUILayout.Width(150))) next = () => { node.SetValue("diet", "grazer", true); TakeRoot(false); };
					PlantPart(); Head("Looks and science"); Slide("Colour variation", node, "colourVariation", 1f, 0f, 4f); SciencePart();
					return;
				}
				CopyPart();
				GUILayout.Space(6);
				if (Choice("Lives", node, "medium", "land", "land", "air", "water")) next = () => { node.RemoveValue("seaFloor"); Rehome(); };
				if (air) Choice("Flies", node, "flight", "sometimes", "sometimes", "always");
				Choice("Eats", node, "diet", "grazer", "grazer", "predator");
				Choice("Awake", node, "activity", "day", "day", "night", "always");
				if (air || water)
				{
					bool hunter = air && hunts; GUI.enabled = !hunter;
					bool on = m.HasValue(k), want = Switch("Huge swarm", on); GUI.enabled = true;
					if (hunter) GUILayout.Label("Not for a bird that hunts: huge swarms only eat plants.", small);
					if (want != on) next = () => { if (want) Many(water ? 5000 : 1000); else { m.RemoveValue(k); NoMigration(m); Show(role); } };
					if (on)
					{
						Slide("Animals", m, k, 1000f, 50f, water ? 20000f : 65000f, "", true, true);
						GUILayout.Label((water ? "In a swarm the game moves the tails, not your animation. " : "") + "Needs DirectX 11; players without it see a herd. (KSP Retooled: DirectX 12, Vulkan and OpenGL too.)", small);
						if (vis != null && vis.noSwarm != null)
						{
							GUILayout.Label("No swarm yet, only a herd of up to " + N(F(node, "herdMax", 10f)) + ": " + vis.noSwarm + ".", warn);
							if (model.Shown > 5000 && GUILayout.Button("Use 5,000 triangles")) next = () => Keep(5000);   // at most 3 points each: always fits
						}
						else if (air) Migrates(m);
					}
				}
				if (!swarm && node.GetValue("unique") != "true") Range("Smallest " + Crowd, "Biggest " + Crowd, node, "herdMin", "herdMax", 4f, 10f, 1f, 60f, "", true);
				if (!swarm && F(node, "herdMax", 10f) > maxAnimals) GUILayout.Label("The game keeps about " + maxAnimals.ToString("#,0") + " animals round you. A " + Crowd + " this big comes whole, but little else lives beside it. Test its speed under Performance. 20,000 is the most.", warn);
				Slide("Runs away within", node, "fleeRadius", 120f, 2f, 500f, " m", true);
				GUILayout.Label("\"" + (swarm ? "Watch the swarm" : "Watch the " + Crowd) + "\" under the preview shows them living by these settings. The Sun slider there makes it day or night.", small);
				GUILayout.Space(8);
				if (!hunts && !air && !water && node.GetValue("seaFloor") != "true") FoodPart();
				CompanyPart();
				if (hunts && Fold("prey", "What it hunts (" + (Listed(node, "prey").Count > 0 ? Listed(node, "prey").Count + " chosen" : air ? "every plant eater no heavier than it" : water ? "every plant eater in the water" : "every plant eater it can outrun") + ")"))
				{
					GUILayout.Label((air ? "Choose none, and it dives on every plant eater no heavier than itself, birds too." : water ? "Choose none, and it hunts every plant eater in the water." : "Choose none, and it hunts every plant eater it can outrun.") + (!air && !water && Speeds().CountValues == 0 ? " After your first flight this list also shows which are too fast for it." : ""), small);
					scroll2 = GUILayout.BeginScrollView(scroll2, GUILayout.Height(170));
					foreach (CfgNode n in Others()) if (n.Get("name") != null && n.Get("name") != node.GetValue("name") && n.Get("diet") != "predator" && n.Get("diet") != "plant") Tick(node, "prey", n.Get("name"), (n.Get("title") ?? n.Get("name")) + Doubt(n.Get("name")), true);
					GUILayout.EndScrollView();
				}
				if (GUILayout.Button(new GUIContent("It is a plant, not an animal", "A plant stands still, needs no animation, and big herds can feed on it."), quiet, GUILayout.Width(200))) next = () => TakeRoot(true);
				if (!Fold("more", "More settings")) return;
				if (air || water) Head("Movement");
				if (air)
				{
					if (Slide("Flying speed", node, "flySpeed", 12f, 2f, 60f, " m/s", true) && F(node, "minFlySpeed", 6f) > F(node, "flySpeed", 12f)) node.SetValue("minFlySpeed", node.GetValue("flySpeed"), true);
					if (Slide("Slowest flying speed", node, "minFlySpeed", 6f, 1f, 60f, " m/s", true) && F(node, "flySpeed", 12f) < F(node, "minFlySpeed", 6f)) node.SetValue("flySpeed", node.GetValue("minFlySpeed"), true);
					Slide("Flying height", node, "flyHeight", 40f, 5f, 2000f, " m", true);
				}
				if (water)
				{
					if (Slide("Swimming speed", node, "walkSpeed", 1.4f, 0.1f, 10f, " m/s", true) && F(node, "runSpeed", 10f) < F(node, "walkSpeed", 1.4f)) node.SetValue("runSpeed", node.GetValue("walkSpeed"), true);
					if (Slide("Fleeing speed", node, "runSpeed", 10f, 0.2f, 25f, " m/s", true) && F(node, "walkSpeed", 1.4f) > F(node, "runSpeed", 10f)) node.SetValue("walkSpeed", node.GetValue("runSpeed"), true);
					Slide("Depth", node, "swimDepth", 6f, 1f, 200f, " m", true);
					if (Slide("Comes up for air every", node, "breathes", 0f, 0f, 600f, F(node, "breathes", 0f) < 20f ? " s, never" : " s", false, true) && F(node, "breathes", 0f) < 20f) node.RemoveValue("breathes");
				}
				Head("Character");
				float eyes = F(node, "vigilance", 0.3f), near = F(node, "cohesion", 0.5f);
				Slide("Alertness", node, "vigilance", 0.3f, 0f, 1f, eyes < 0.2f ? ", calm" : eyes <= 0.4f ? ", normal" : ", nervous");
				Slide("Stay together", node, "cohesion", 0.5f, 0f, 1f, near < 0.4f ? ", loose" : near <= 0.7f ? ", normal" : ", tight");
				Slide("Can sprint for", node, "endurance", 40f, 2f, 300f, " s", true);
				if (hunts) { Slide("Notices prey within", node, "huntRadius", 250f, 20f, 1000f, " m", true); Slide("Starts its sprint at", node, "chaseRadius", 40f, 3f, 200f, " m", true); }
				Head("Looks and science");
				Slide("Colour variation", node, "colourVariation", 1f, 0f, 4f);
				if (!swarm)   // swarms have no rare one
				{
					bool ownRare = node.HasValue("rareChance"), setRare = Switch("Its own chance of a rare colour", ownRare);
					if (setRare != ownRare) next = () => { if (setRare) node.SetValue("rareChance", "0.1", true); else node.RemoveValue("rareChance"); };
					if (ownRare) Slide("Herds with a rare colour", node, "rareChance", 0.1f, 0f, 1f, "");
				}
				SciencePart();
				if (!swarm) Head("Special");
				if (!air && !water && !Nesting && !node.HasValue("waterDepth"))
				{
					bool floor = node.GetValue("seaFloor") == "true";
					if (Switch("Walks on the sea floor", floor) != floor) next = () => { if (floor) node.RemoveValue("seaFloor"); else node.SetValue("seaFloor", "true", true); Rehome(); };
				}
				if (!swarm && !Nesting) Flag("One of a kind", node, "unique");
				if (!swarm) SpecialWays(hunts, air, water);
				string acts = swarm || air ? null : water ? "ramsBoats" : "pushesCraft";   // none of ours do; a pack's creature may
				if (acts != null) Flag(water ? "Rams boats that come close" : "Pushes craft in its way", node, acts);
				GUILayout.Space(8); EveryPart(hunts, air, water);
			}

			void SciencePart()
			{
				bool own = node.HasValue("science"), set = Switch("Choose the science reward yourself", own);
				if (set != own) next = () => { if (set) node.SetValue("science", "6", true); else node.RemoveValue("science"); };
				if (own) Slide("Science", node, "science", 6f, 1f, 60f, "", false, true);
			}

			// two numbers under one key: "birds, flocks" and "from, to"
			static void NoMigration(ConfigNode m) { foreach (string k in new[] { "migrationFlock", "migrationSeason", "migrationHeight", "migrationEvery", "migrationSpacing" }) m.RemoveValue(k); }
			void Migrates(ConfigNode m)
			{
				bool goes = m.HasValue("migrationFlock"), go = Switch("Migrates", goes);
				if (go != goes) next = () => { if (go) { m.SetValue("migrationFlock", "2000, 3", true); m.SetValue("migrationSeason", "0, 0.1", true); } else NoMigration(m); };
				MigrationDef d = goes ? MigrationDef.From(Copy(m, ""), def?.Width ?? 1) : null;
				if (d == null) return;
				float birds = d.Birds, flocks = d.Flocks, from = (float)d.SeasonFrom * 100f, to = (float)d.SeasonTo * 100f;
				if (Slide("Birds in a flock", ref birds, 100f, 20000f, "", true, true) | Slide("Flocks", ref flocks, 1f, 8f, "", false, true)) m.SetValue("migrationFlock", N(birds) + ", " + N(flocks), true);
				if (Slide("Season starts", ref from, 0f, 100f, " % of the year", false, true) | Slide("Season ends", ref to, 0f, 100f, " % of the year", false, true)) m.SetValue("migrationSeason", N(from / 100f) + ", " + N(to / 100f), true);
				Slide("One comes past every", m, "migrationEvery", 300f, 60f, 3600f, " s", true);
				Slide("Migrates at a height of", m, "migrationHeight", 50f, 20f, 2000f, " m", true);
			}

			// ---- sounds ----

			static readonly Dictionary<string, string> soundWords = new Dictionary<string, string> { { "call", "Call" }, { "alarm", "Alarm call" }, { "footstep", "Footstep" }, { "wings", "Wingbeat" }, { "splash", "Splash" } };
			static readonly Dictionary<string, string> soundWhen = new Dictionary<string, string> { { "call", "Now and then while it is calm, more often at dawn and dusk." }, { "alarm", "Once, when the herd starts to flee." }, { "footstep", "At every step of the animals near you. Choose a single step." },
				{ "wings", "At every wingbeat of the birds near you. Choose a single beat." }, { "splash", "When one swims at the surface near you, or runs into the water." } };
			internal bool TestHeard => speaker != null && speaker.clip != null && hearing == null;
			AudioSource speaker; SoundDef hearing; string heard; double heardAt;   // to be heard once its file is read
			static string ReadySounds => Path.Combine(GameData, "KerbinFauna/Sounds/PluginData");

			void SoundTab()
			{
				if (Rooted) { GUILayout.Label("A plant makes no sound.", small); return; }
				GUILayout.Label("All optional: without a sound it is silent. Files are .ogg or .wav. They are copied beside the animal when you save, and go into its pack. Over 400 ready-made ones come with the mod, free to use and pass on.", small);
				string medium = node.GetValue("medium") ?? "land"; ConfigNode s = node.GetNode("SOUND"); bool swarm = vis?.swarm != null;
				foreach (string k in medium == "water" ? new[] { "call", "alarm", "splash" } : medium == "air" ? new[] { "call", "alarm", "wings", "footstep" } : node.HasValue("waterDepth") ? new[] { "call", "alarm", "footstep", "splash" } : new[] { "call", "alarm", "footstep" })
				{
					if (swarm && k != "call" && k != "alarm") continue;   // a swarm sounds as one
					Head(soundWords[k]); GUILayout.Label(soundWhen[k], small);
					SoundDef d = s != null && s.HasValue(k) ? SoundDef.From(k, s.GetValue(k), out _) : null;
					GUILayout.BeginHorizontal();
					GUILayout.Label(d == null ? "none" : string.Join(", ", d.Files.Select(f => f.Substring(f.LastIndexOf('/') + 1)).ToArray()), d == null ? note : value); GUILayout.FlexibleSpace();
					if (d != null && GUILayout.Button("Hear it", quiet, GUILayout.Width(70))) next = () => hearing = d;
					if (GUILayout.Button(d == null ? "Choose a file..." : "Another...", quiet, GUILayout.Width(d == null ? 120 : 80))) next = () => { soundFor = k; swap = choosing = false; browsing = true; List(dir ?? (Directory.Exists(ReadySounds) ? ReadySounds : Downloads())); };
					if (d != null && GUILayout.Button("Clear", quiet, GUILayout.Width(52))) next = () => { s.RemoveValue(k); if (s.CountValues == 0) node.RemoveNode("SOUND"); };
					GUILayout.EndHorizontal();
					if (d == null) continue;
					float level = (float)d.Level, lo = (float)d.PitchMin, hi = (float)d.PitchMax;
					if (Slide("Loudness", ref level, 20f, 130f, " dB", false, true, (float)Sounds.Usual[k]) | Slide("Pitch from", ref lo, 0.1f, 3f, " x", true) | Slide("Pitch to", ref hi, 0.1f, 3f, " x", true))
					{
						d.Level = level; d.PitchMin = Math.Min(lo, hi); d.PitchMax = Math.Max(lo, hi); s.SetValue(k, d.ToString());
					}
					bool under = Wet && k != "splash";
					GUILayout.Label((under ? "Under water you hear it up to " : "In air you hear it up to ") + Noise.Reach(d.Level, Sounds.Quiet, under ? Noise.WaterAbsorb : Noise.AirAbsorb).ToString("#,0") + " m away" + (under ? ", above the water not at all." : "."), small);
				}
			}

			// each frame: what "Hear it" asked for, as loud as from 5 m
			static readonly System.Random dice = new System.Random();
			void HearIt()
			{
				SoundDef d = hearing; if (heard == null) heard = d.Take(dice, out heardAt); AudioClip c = FaunaWorld.Clip(heard);
				if (c == null) { if (FaunaWorld.SoundFile(heard) == null) { Say("The sound file is gone: " + heard, Tone.Bad); hearing = null; heard = null; } return; }   // still being read: next frame
				if (speaker == null) { speaker = FaunaWorld.Speaker("KerbinFauna editor voice"); speaker.spatialBlend = 0f; speaker.transform.SetParent(transform, false); }
				speaker.Stop(); speaker.clip = c; speaker.pitch = (float)heardAt; speaker.volume = (float)Sounds.Volume(Noise.At(d.Level, 5, Noise.AirAbsorb)); speaker.Play();
				hearing = null; heard = null;
			}

			const string Chosen = "KerbinFauna/PluginData/Sounds/";   // chosen, not saved yet: KSP never loads PluginData
			internal void TakeSound(string kind, string path)
			{
				soundFor = null;
				try
				{
					string id = Creator.Id(Path.GetFileNameWithoutExtension(path)), end = Path.GetExtension(path).ToLowerInvariant(); if (id.Length == 0) id = kind;
					string name = id; ConfigNode old = node.GetNode("SOUND");   // not the name of one it has: at saving that would go over it
					for (int k = 2; FaunaWorld.SoundFile(Chosen + name) != null || old != null && old.values.Cast<ConfigNode.Value>().Any(v => v.value.Split(',')[0].Trim().EndsWith("/" + name, StringComparison.OrdinalIgnoreCase)); k++) name = id + k;
					Directory.CreateDirectory(PluginFile("Sounds")); File.Copy(path, Path.Combine(GameData, Chosen + name + end)); FaunaWorld.ForgetClip(Chosen + name);
					ConfigNode s = node.GetNode("SOUND") ?? node.AddNode("SOUND");
					SoundDef d = SoundDef.From(kind, s.GetValue(kind) ?? "x", out _); d.File = Chosen + name; s.SetValue(kind, d.ToString(), true);
					hearing = d;
				}
				catch (Exception e) { Failed(e); }
			}

			static string Renamed(ConfigNode.Value v, string file) { int c = v.value.IndexOf(','); return file + (c < 0 ? "" : v.value.Substring(c)); }

			// its sound files in its own folder (one it only borrows, KSP's or another mod's, is not its own)
			static List<string> OwnSounds(ConfigNode n)
			{
				ConfigNode s = n.GetNode("SOUND"); string home = Home(n); if (s == null || home == null) return new List<string>();
				string at = Path.GetFullPath(Path.GetDirectoryName(Path.Combine(GameData, home)));
				return s.values.Cast<ConfigNode.Value>().Select(v => FaunaWorld.SoundFile(v.value.Split(',')[0].Trim())).Where(f => f != null && string.Equals(Path.GetDirectoryName(f), at, StringComparison.OrdinalIgnoreCase)).Distinct().ToList();
			}

			// at saving: the chosen files, and those of the animal it was made from, into its folder (under GameData)
			void BringSounds(string into)
			{
				ConfigNode s = node.GetNode("SOUND"); if (s == null) return;
				List<string> own = OwnSounds(node);
				foreach (ConfigNode.Value v in s.values)
				{
					string file = v.value.Split(',')[0].Trim(), f = FaunaWorld.SoundFile(file), to = into + "/" + file.Substring(file.LastIndexOf('/') + 1);
					if (f == null || file == to || !file.StartsWith(Chosen, StringComparison.Ordinal) && !own.Contains(f)) continue;
					File.Copy(f, Path.Combine(GameData, to + Path.GetExtension(f)), true); FaunaWorld.ForgetClip(to); v.value = Renamed(v, to);
				}
			}

			// the creature's .cfg as text: typed changes are kept only when they read and pass the game's own checks, and keep the model file
			internal string text, textSaid; string textShown;
			void TextTab()
			{
				GUILayout.Label("Everything about this animal as Kerbin Fauna's config text, also what no page sets (CREATORS.md, \"Add a creature\"). What you type is checked before it is kept.", small);
				if (text == null || text == textShown && textShown != node.ToString()) text = textShown = node.ToString();   // untouched: follows the other pages
				text = GUILayout.TextArea(text, GUILayout.MinHeight(Mathf.Max(380f, Screen.height / ui - 420f)));
				if (text != textShown && GUILayout.Button("Discard what I typed", quiet)) next = () => { text = null; textSaid = null; };
				if (textSaid != null) GUILayout.Label(textSaid, textSaid == "Kept." ? good : bad);
			}
			void TakeText() { textSaid = KeepText(text); if (textSaid == null) { text = null; textSaid = "Kept."; } }

			/// <summary>Takes typed text as the creature: null when kept, else why not (nothing changed then).</summary>
			internal string KeepText(string typed)
			{
				string bare = string.Join("\n", typed.Split('\n').Select(l => l.IndexOf("//", StringComparison.Ordinal) is int c && c >= 0 ? l.Substring(0, c) : l).ToArray());
				if (bare.Count(ch => ch == '{') != bare.Count(ch => ch == '}')) return "The braces { } don't pair up: " + bare.Count(ch => ch == '{') + " open, " + bare.Count(ch => ch == '}') + " close.";   // KSP's reader takes an unclosed node
				ConfigNode read;
				try { read = ConfigNode.Parse(typed); } catch (Exception e) { return "It doesn't read as a config file: " + e.Message; }
				ConfigNode s = read?.GetNode("FAUNA_SPECIES");
				if (s == null || read.nodes.Count != 1 || read.values.Count != 0) return "It needs to be one FAUNA_SPECIES { ... } and nothing else (check the braces).";
				foreach (string k in new[] { "glb", "mu", "bundle", "asset" })
					if (s.GetNode("MODEL")?.GetValue(k) != node.GetNode("MODEL")?.GetValue(k)) return "The model file (MODEL " + k + ") can't be changed here. Use \"Replace the model\" on the Model page.";
				var c = new Catalogue();
				c.Load(new[] { Copy(s, "") }, Nodes("FAUNA_BIOMES"), null);
				List<string> bad = c.Warnings.Where(w => !w.Contains("is not installed")).ToList();
				if (c.Species.Count != 1 || bad.Count > 0) return "Not kept: " + (bad.Count > 0 ? string.Join(" | ", bad.ToArray()) : "the game can't read it as a creature.");
				node.ClearData(); s.CopyTo(node); Rebuild();
				return null;
			}

			// what the main button at the foot does, what it says, and why it can't yet; worked out by SaveTab as it is drawn
			Action saving; string savingWord = "", savingWhy; bool replaceOld;
			void SaveTab()
			{
				Field("Name", "title");
				folder = Creator.Id(Words("Folder", folder));
				string title = (node.GetValue("title") ?? "").Trim(), id = title.Length > 0 ? FileName(title) : "";
				string target = folder + "/" + id + "/" + id + (Variant ? ".cfg" : ".glb"), to = Path.Combine(GameData, target);
				bool own = string.Equals(Home(node), target, StringComparison.OrdinalIgnoreCase), there = !own && File.Exists(to), taken = !own && !there && Others().Any(n => string.Equals(n.Get("name"), id, StringComparison.OrdinalIgnoreCase));
				bool ours = string.Equals(folder, "KerbinFauna", StringComparison.OrdinalIgnoreCase);
				if (id.Length > 0 && folder.Length > 0) GUILayout.Label("It goes to GameData/" + folder + "/" + id + ".", small);
				ConfigNode before = own || (Home(node) ?? "").IndexOf('/') < 0 ? null : Made().FirstOrDefault(n => string.Equals(Home(n), Home(node), StringComparison.OrdinalIgnoreCase));
				if (before != null)
				{
					GUILayout.Label("You saved it before as " + Called(before) + " in GameData/" + Home(before).Split('/')[0] + ". What should happen to that one?", small);
					GUILayout.BeginHorizontal();
					if (GUILayout.Toggle(!replaceOld, "Keep both", chip) && replaceOld) next = () => replaceOld = false;
					if (GUILayout.Toggle(replaceOld, "Replace the old one", chip) && !replaceOld) next = () => replaceOld = true;
					GUILayout.EndHorizontal();
				}
				if (there && sure != target) { GUILayout.Label("There is already an animal called " + id + " in that folder.", warn); if (GUILayout.Button("Overwrite it")) next = () => sure = target; }

				savingWhy = id.Length == 0 ? "Give it a name first." : folder.Length == 0 ? "The folder needs a name of Latin letters or digits." : ours ? "Choose another folder: the next update of Kerbin Fauna would delete your animal together with this one."
					: taken ? Taken : there && sure != target ? "Give it another name or folder, or overwrite the one that is there." : null;
				bool saved = own && !Unsaved, old = before != null && replaceOld;
				savingWord = saved ? "Done: close the editor" : own ? "Save the changes" : before == null ? "Save" : old ? "Save, and remove the old " + Called(before) : "Save as a second animal";
				saving = saved ? Close : savingWhy != null ? null : (Action)(() => { if (!Save(target) || !old) return; string said = status; Tone how = tone; Delete(before); Say(said, how); });

				Head("Check it");
				Tell();
				GUILayout.Space(6);
				string by = node.GetValue("author") ?? "", under = node.GetValue("licence") ?? "";
				if (Fold("credits", "Credits: " + (by.Length > 0 ? by : "maker not given") + ", " + (under.Length > 0 ? under : "no licence given")))
				{
					GUILayout.Label("Who made the model, and under which licence. Models from Sketchfab bring both. You only need this to share the animal: whether you may is up to the licence.", small);
					Field("Model by", "author"); Field("Licence", "licence"); Field("From", "source");
				}
				if (Fold("values", "All values that will be saved")) Summary();
				if (Made().Count > 0 && Fold("pack", "Share my animals: build a pack")) PackPart();
				if (saved && GUILayout.Button("Make another animal")) next = Clear;
			}

			// the animal in a few sentences, and what would surprise its maker in flight
			void Tell()
			{
				if (def == null) return;
				string medium = node.GetValue("medium"); bool hunts = def.Stats.Diet == Diet.Predator, swarm = vis?.swarm != null;
				if (def.Plant) { GUILayout.Label("A plant" + (worlds.Length > 0 ? " on " + worlds : "") + ", in stands of " + def.HerdMin + " to " + def.HerdMax + ", " + def.Height.ToString("0.00") + " m high." + (Eaters.Length > 0 ? " Eaten by: " + Eaters + "." : ""), body); return; }
				if (livesOn.Count == 0) GUILayout.Label("It has no home yet, so you will not meet it.", warn);
				if (Nesting) GUILayout.Label("A colony lives at each stand of " + TitleOf(node.GetValue("livesAt")) + " and walks " + def.Trails + " trails of " + def.Stats.Range.ToString("0") + " m from there.", body);
				GUILayout.Label("It lives " + (def.SeaFloor ? "on the sea floor" : named["medium:" + (medium ?? "land")]) + (worlds.Length > 0 ? " on " + worlds : "") + ", " + (def.Unique ? "a single one" : swarm ? "in swarms of " + SwarmSize(def).ToString("#,0") : def.HerdMax == 1 ? "alone" : (def.Stats.Medium == Medium.Air ? "in flocks of " : def.Stats.Medium == Medium.Water ? "in schools of " : "in herds of ") + def.HerdMin + " to " + def.HerdMax) + ".", body);
				GUILayout.Label((hunts ? "It hunts other animals" : "It eats plants") + (def.Stats.Activity == Activity.Day ? " by day." : def.Stats.Activity == Activity.Night ? " at night." : " day and night.") + (def.Stats.FleeRadius <= 0 ? " Nothing scares it." : " It flees when you come within " + def.Stats.FleeRadius.ToString("0") + " m."), body);
				GUILayout.Label("It is " + def.Length.ToString("0.00") + " m long and weighs " + (def.Mass < 10 ? def.Mass.ToString("0.##") : def.Mass.ToString("#,0")) + " kg.", body);
				if (hunts)
					foreach (CelestialBody b in Worlds().Where(b => livesOn.Contains(b.bodyName) && !Zoo().Species.Exists(q => Zoo().CanLiveOn(q, b.bodyName) && Catalogue.Eats(def, q))))
						GUILayout.Label("Nothing it eats lives on " + Called(b) + ". There it only wanders.", warn);
				if (NotAtHome && livesOn.Contains(FlightGlobals.GetHomeBodyName())) GUILayout.Label("Don't look for it at the Space Center: animals keep 1.5 km away from there.", small);
			}
			bool NotAtHome => node.GetValue("medium") != "water" && !node.GetNodes("HABITAT").Any(h => h.GetValue("launchSites") == "true" || h.HasValue("minHeight") || h.HasValue("minPressure"));

			// what will be saved, in words, to check before saving: every value set, each home, and the heights of each layer of air
			static readonly Dictionary<string, string> homeWords = new Dictionary<string, string> { { "body", "on" }, { "biomes", "in" }, { "tags", "where there is" }, { "density", "herds per km²:" }, { "minHeight", "air from" }, { "maxHeight", "to" }, { "minPressure", "where the air is from (kPa)" }, { "maxPressure", "to (kPa)" },
				{ "minAltitude", "land not below" }, { "maxAltitude", "not above" }, { "minSlope", "slopes from" }, { "maxSlope", "to" }, { "maxCoast", "not farther from the sea than (m)" }, { "minLatitude", "from the equator" }, { "maxLatitude", "to" }, { "launchSites", "at the Space Center:" }, { "spot", "a spot (lat, lon, m):" } };
			static readonly Dictionary<string, string> words = new Dictionary<string, string> { { "name", "File name" }, { "title", "Name" }, { "description", "Description" }, { "medium", "Lives in" }, { "diet", "Eats" }, { "activity", "Awake" },
				{ "size", "Size (m)" }, { "mass", "Weight (kg)" }, { "herdMin", "Herds from" }, { "herdMax", "to" }, { "fleeRadius", "Runs from you at (m)" }, { "flight", "Flies" }, { "author", "Model by" },
				{ "licence", "Licence" }, { "seaFloor", "On the sea floor" }, { "unique", "One of a kind" }, { "source", "From" }, { "walkSpeed", "Walks (m/s)" }, { "runSpeed", "Runs (m/s)" }, { "flySpeed", "Flies at (m/s)" }, { "flyHeight", "Flies up to (m)" }, { "prey", "Hunts" }, { "eats", "Feeds on" }, { "eatenBy", "Eaten by" }, { "livesAt", "Lives at" }, { "trails", "Trails" }, { "groups", "Small groups round it" }, { "provinces", "Lives only in some regions" }, { "scavenger", "Eats dead animals" },
				{ "duels", "Two fight now and then" }, { "lookout", "One keeps a lookout" }, { "young", "Share of young ones" }, { "gathering", "Great gatherings (least, most, km)" }, { "waterDepth", "In the water down to (m)" }, { "swimSpeed", "Swims (m/s)" }, { "draft", "Floats with its feet at (m)" }, { "sinks", "Walks on the bottom" } };
			void Summary()
			{
				string Say(ConfigNode n, Func<string, string> word) => string.Join(", ", Enumerable.Range(0, n.values.Count).Select(i => word(n.values[i].name) + " " + n.values[i].value).ToArray());
				GUILayout.Label(Say(node, k => (words.TryGetValue(k, out string w) ? w : rest.FirstOrDefault(r => r[0] == k)?[1] ?? k) + ":"), small);
				GUILayout.Label("Model: " + Say(node.GetNode("MODEL"), k => k + ":"), small);
				ConfigNode[] homes = node.GetNodes("HABITAT");
				foreach (ConfigNode h in homes)
				{
					GUILayout.Label("Home " + Say(h, k => homeWords.TryGetValue(k, out string w) ? w : k), small);
					CelestialBody b = Worlds().FirstOrDefault(w => w.bodyName == h.GetValue("body"));
					if (h.HasValue("minHeight") || h.HasValue("minPressure")) { b = b ?? Worlds().FirstOrDefault(w => w.isHomeWorld); if (b != null) Heights(h, b); }
				}
				GUILayout.Space(6);
			}

			// a name without Latin letters makes no file name: Creature1 and so on, or the one it has
			internal string FileName(string title)
			{
				string id = Creator.Id(title); if (id.Any(char.IsLetter)) return id;
				string had = node.GetValue("name") ?? ""; if (had.StartsWith("Creature", StringComparison.Ordinal) && (Home(node) ?? "").IndexOf('/') > 0 && Made().Any(n => n.GetValue("name") == had && Called(n) == title)) return had;
				int k = 1; while (Others().Any(n => string.Equals(n.Get("name"), "Creature" + k, StringComparison.OrdinalIgnoreCase))) k++;
				return "Creature" + k;
			}

			internal bool Save(string target)
			{
				try
				{
					string to = Path.Combine(GameData, target), id = Path.GetFileNameWithoutExtension(target);
					Directory.CreateDirectory(Path.GetDirectoryName(to));
					BringSounds(Path.GetDirectoryName(target).Replace('\\', '/'));
					if (Variant) node.GetNode("MODEL").SetValue("home", target, true);   // ours: no model file, its .cfg is its home
					else
					{
						if (!string.Equals(Path.GetFullPath(file), Path.GetFullPath(to), StringComparison.OrdinalIgnoreCase)) File.Copy(file, to, true);
						node.GetNode("MODEL").SetValue("glb", target, true);
					}
					node.SetValue("name", id, true);
					FaunaWorld.Keep(node);
					if (!Variant) file = to;
					packed.Add(id); others = null; mine = null; done = null; last = null; sure = null; fresh = true;
					catalogue = null;
					string lacks = Missing();
					if (lacks.Length > 0) Say("Saved, but it isn't finished: you may never meet it in the game. Still missing: " + lacks + ".", Tone.Needs);
					else Say("Saved. It is in your next flight, no restart needed. The paw button there shows you the way to it.", Tone.Good);
					return true;
				}
				catch (Exception e) { Failed(e); return false; }
			}

			// every creature with a .glb of its own: saved now or installed
			internal List<ConfigNode> Made() => mine ?? (mine = WithGlb());
			internal void Delete(ConfigNode n)
			{
				try
				{
					string id = n.GetValue("name"), was = Path.GetDirectoryName(Home(n) ?? "").Replace('\\', '/'), glb = GlbOf(n), dir = Path.GetDirectoryName(glb), cfg = Path.ChangeExtension(glb, ".cfg");
					ConfigNode rest = Besides(n), keep = new ConfigNode();
					string bin = PluginFile("Deleted/" + id + "-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)); Directory.CreateDirectory(bin);   // PluginData: KSP never loads it
					keep.AddNode(n); keep.Save(Path.Combine(bin, Path.GetFileName(cfg)));
					if (OwnGlb(n) == null) { }   // a variant of ours: its .cfg is all it has
					else if (!WithGlb().Any(o => o.GetValue("name") != id && string.Equals(GlbOf(o), glb, StringComparison.OrdinalIgnoreCase))) File.Move(glb, Path.Combine(bin, Path.GetFileName(glb)));   // another may use the model
					else File.Copy(glb, Path.Combine(bin, Path.GetFileName(glb)));
					if (rest.CountNodes > 0) rest.Save(cfg); else File.Delete(cfg);
					foreach (string f in OwnSounds(n).Where(f => !rest.GetNodes().Any(o => OwnSounds(o).Contains(f)))) File.Move(f, Path.Combine(bin, Path.GetFileName(f)));
					if (Directory.GetFileSystemEntries(dir).Length == 0) Directory.Delete(dir);
					edited.Remove(id); gone.Add(id); packed.Remove(id); mine = null; others = null; zoo = null; catalogue = null; sure = null;
					if (node != null && string.Equals(Variant ? Path.GetFullPath(Path.Combine(GameData, Home(node) ?? "-")) : Path.GetFullPath(file), Path.GetFullPath(glb), StringComparison.OrdinalIgnoreCase)) { Drop(); FreeLods(); model?.Dispose(); model = null; modelKey = null; node = null; done = saved = null; Draft(); }
					Say(Called(n) + " is deleted. A copy is in GameData/KerbinFauna/PluginData/Deleted. To get it back, copy its files to GameData/" + was + ".", Tone.Good);
				}
				catch (Exception e) { Failed(e); }
			}

			static string Called(ConfigNode n) => n.GetValue("title") ?? n.GetValue("name");

			void PackPart()
			{
				if (Made().Count == 0) { GUILayout.Label("Save an animal first. Then any number of them can go into one pack for SpaceDock and CKAN.", small); return; }
				GUILayout.Label("The animals you tick go into one zip that players install like any mod, with credits, a version file and the recipe CKAN needs.", small);
				foreach (ConfigNode n in Made()) { string id = n.GetValue("name"); bool on = packed.Contains(id); if (GUILayout.Toggle(on, " " + Called(n)) != on && !packed.Remove(id)) packed.Add(id); }
				packName = Words("Pack name", packName); packVersion = Words("Version", packVersion, 80f); packAuthor = Words("Your name", packAuthor);
				List<ConfigNode> chosen = Made().Where(n => packed.Contains(n.GetValue("name"))).ToList();
				foreach (ConfigNode n in chosen) if (string.IsNullOrEmpty(n.GetValue("licence"))) GUILayout.Label(Called(n) + " has no licence given. You can build the pack all the same, but CKAN may ask about it.", warn);
				foreach (ConfigNode n in chosen)
				{
					string left = string.Join(", ", new[] { "livesAt", "eats", "prey" }.SelectMany(k => (n.GetValue(k) ?? "").Split(',')).Select(s => s.Trim()).Distinct().Where(s => Made().Any(m => m.GetValue("name") == s) && !packed.Contains(s)).Select(TitleOf).ToArray());
					if (left.Length > 0) GUILayout.Label(Called(n) + " needs " + left + ": tick it too, or players miss it.", warn);
					if (n.HasValue("behaviour")) GUILayout.Label(Called(n) + " has code of its own: add its .dll to the zip yourself.", warn);
				}
				if (Creator.Id(packName).Length < 2) GUILayout.Label("The pack's name needs two Latin letters or more: its file and CKAN use them.", warn);
				else if (Creator.Id(packName) == "MyAnimals") GUILayout.Label("Give the pack its own name: two packs called My Animals would overwrite each other.", warn);
				if (packAuthor.Trim().Length == 0) GUILayout.Label("Your name is empty: CKAN would list the pack without its maker.", warn);
				GUI.enabled = chosen.Count > 0 && Creator.Id(packName).Length > 1;
				if (GUILayout.Button("Build the pack", GUILayout.Height(34))) next = () => Pack(chosen);
				GUI.enabled = true;
			}

			internal string Pack(List<ConfigNode> chosen)
			{
				try
				{
					string id = Creator.Id(packName), title = packName.Trim(), outDir = Path.Combine(KSPUtil.ApplicationRootPath, "AnimalPacks");
					int[] v = { 1, 0, 0 }; string[] p = packVersion.Split('.'); for (int i = 0; i < 3 && i < p.Length; i++) if (int.TryParse(p[i].Trim(), out int x) && x >= 0) v[i] = x;
					string full = id + "-" + v[0] + "." + v[1] + "." + v[2] + ".zip", zip = Path.Combine(outDir, full), at = "GameData/" + id + "/";
					List<Creator.Animal> animals = chosen.Select(n => new Creator.Animal { Title = Called(n), Author = n.GetValue("author"), Licence = n.GetValue("licence"), Source = n.GetValue("source") }).ToList();
					Directory.CreateDirectory(outDir);
					using (var z = new Ionic.Zip.ZipFile(System.Text.Encoding.UTF8))
					{
						foreach (ConfigNode n in chosen)
						{
							string name = n.GetValue("name"), path = name + "/" + name; ConfigNode c = n.CreateCopy();
							if (OwnGlb(n) == null) c.GetNode("MODEL").SetValue("home", id + "/" + path + ".cfg", true);   // a variant of ours: the model is Kerbin Fauna's
							else
							{
								c.GetNode("MODEL").SetValue("glb", id + "/" + path + ".glb", true);
								z.AddEntry(at + path + ".glb", File.ReadAllBytes(Path.Combine(GameData, n.GetNode("MODEL").GetValue("glb"))));
							}
							foreach (string f in OwnSounds(n))
							{
								ConfigNode q = c.GetNode("SOUND"); string to = name + "/" + Path.GetFileName(f); z.AddEntry(at + to, File.ReadAllBytes(f));
								foreach (ConfigNode.Value one in q.values) if (FaunaWorld.SoundFile(one.value.Split(',')[0].Trim()) == f) one.value = Renamed(one, id + "/" + name + "/" + Path.GetFileNameWithoutExtension(f));
							}
							z.AddEntry(at + path + ".cfg", c.ToString());
						}
						z.AddEntry(at + "CREDITS.md", Creator.Credits(title, animals)); z.AddEntry(at + id + ".version", Creator.VersionFile(title, v));
						if (File.Exists(zip)) File.Delete(zip);   // the same version built again
						z.Save(zip);
					}
					File.WriteAllText(Path.Combine(outDir, id + ".netkan"), Creator.Netkan(id, title, packAuthor, animals));
					Say("Built AnimalPacks/" + full + " in your KSP folder. Give it to anyone who has Kerbin Fauna: they choose \"Install an animal pack\" on the start page. To publish it, upload it to SpaceDock and tick CKAN.", Tone.Good);
					return zip;
				}
				catch (Exception e) { Failed(e); return null; }
			}

			// under the preview: what it does, and the light
			void Bar(Rect at)
			{
				GUILayout.BeginArea(at, box);
				GUILayout.BeginHorizontal(); bool any = false;
				foreach (string r in Acts().SelectMany(r => r == "run" ? new[] { "trot", "run" } : new[] { r }))
				{
					if (r != "idle" && r != "die" && (r == "trot" || r == "run" ? vis.run == null : node.GetNode("MODEL").GetNode("ANIMATION")?.GetValue(r) == null)) continue;
					bool on = !herding && solo == null && role == r; any |= on;
					if (GUILayout.Toggle(on, means[r], chip) && !on) next = () => Show(r);
				}
				if (!any && !herding && solo == null && role != "idle") next = () => Show("idle");   // it does something it can't do any more, a swimmer walking
				if (GUILayout.Toggle(herding, vis.swarm != null ? "Watch the swarm" : Rooted ? "See a stand" : "Watch the " + Crowd, chip) != herding) next = herding ? (Action)(() => Show(role)) : Gather;
				if (herding && !Rooted && GUILayout.Button("Scare them")) next = Scare;
				if (birds != null && CanWood && GUILayout.Toggle(trees, "Trees", chip) != trees) next = () => { trees = !trees; Gather(); };   // a new flock: one that sat in the trees would sit on air
				GUILayout.EndHorizontal();
				GUILayout.BeginHorizontal();
				if (GUILayout.Button(paused ? "Play" : "Pause", GUILayout.Width(70))) paused = !paused;
				GUILayout.Label("Sun", GUILayout.Width(36)); light = GUILayout.HorizontalSlider(light, -10f, 80f, GUILayout.Width(150));
				if (node.GetValue("medium") != "water" && !Swarming) { GUILayout.Label("Slope " + slope.ToString("0") + "°", GUILayout.Width(80)); slope = Mathf.Round(GUILayout.HorizontalSlider(slope, -35f, 35f, GUILayout.Width(150))); }
				if (GUILayout.Button("Reset view", GUILayout.Width(100))) { zoom = 1f; yaw = 120f; pitch = 12f; slope = 0f; }
				GUILayout.Label("Drag to look round, mouse wheel to zoom.", small);
				GUILayout.EndHorizontal();
				GUILayout.EndArea();
			}

			// over the picture: how fast, whether the feet hold, which level
			void Caption(float w)
			{
				string s = "\"" + solo + "\"  " + soloAt.ToString("0.0") + " s"; GUIStyle feet = null; string said = "";
				if (Swarming) s = "A swarm of " + SwarmSize(def).ToString("#,0") + (birds != null && birds.Now != BirdFlock.Mode.Flying ? ", " + birds.Grounded.ToString("#,0") + " on the ground" : "");
				else if (herding) s = (Rooted ? "A stand of " : "A herd of ") + (many?.near.Length ?? 0).ToString("#,0") + (slope == 0f ? "" : " on a slope of " + slope.ToString("0") + "°");
				else if (solo == null)
				{
					double v = Speed(role);
					s = means[role] + (v > 0 ? " at " + v.ToString("0.00") + " m/s (" + (v * 3.6).ToString("0.0") + " km/h)" : "");
					if (slide >= 0f) { feet = slide < Holds ? good : warn; said = slide < Holds ? "Feet stay put" : (slide < 0.5f ? "Feet slide a little" : "Feet slide: try another animation, or set its speed") + " (" + (slide * 100f).ToString("0") + " %)"; }
				}
				void Shown(Rect r, string t, GUIStyle g) { float wide = Mathf.Min(g.CalcSize(new GUIContent(t)).x + 16f, w - r.x - 8f); GUI.Label(new Rect(r.x, r.y, wide, r.height), "", box); GUI.Label(new Rect(r.x + 8f, r.y + 2f, wide - 8f, r.height), t, g); }   // readable on any sky
				Shown(new Rect(Panel + 12f, 8f, 0f, 26f), s, caption);
				if (feet != null) Shown(new Rect(Panel + 20f + caption.CalcSize(new GUIContent(s)).x + 16f, 8f, 0f, 26f), said, feet == good ? goodLine : warnValue);
				s = "One square is " + square.ToString("0.###") + " m";
				if (!herding && !side && model.Shown > 0) s += tab == 2 ? ". " + Level(shown) + ", " + Triangles(shown) + ", " + (share * 100f).ToString("0") + " % of the screen's height" : "";
				Shown(new Rect(Panel + 12f, 38f, 0f, 24f), s, value);
				if (kerbal.activeSelf) { Vector3 f = cam.WorldToScreenPoint(kerbal.transform.position + Vector3.up); if (f.z > 0f && f.x / ui < w - 90f) Shown(new Rect(f.x / ui - 46f, (Screen.height - f.y) / ui - 24f, 0f, 24f), "Kerbal, 1 m", value); }
				if (arrow.activeSelf) { Vector3 f = cam.WorldToScreenPoint(arrow.transform.position); if (f.z > 0f) Shown(new Rect(f.x / ui - 26f, (Screen.height - f.y) / ui + 8f, 0f, 24f), "front", value); }
				if (!side) return;
				for (int l = 0; l < vis.levels.Count; l++)
				{
					Vector3 p = cam.WorldToScreenPoint(Beside(l) + Vector3.up * (float)def.Height * 1.15f);
					if (p.z > 0f) { GUI.Label(new Rect(p.x / ui - 90f, (Screen.height - p.y) / ui - 44f, 180f, 44f), "", box); GUI.Label(new Rect(p.x / ui - 82f, (Screen.height - p.y) / ui - 42f, 170f, 42f), Level(l) + "\n" + Triangles(l), value); }
				}
			}

			// ---- files ----

			static string Downloads()
			{
				string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), down = Path.Combine(home, "Downloads");
				return Directory.Exists(down) ? down : Directory.Exists(home) ? home : KSPUtil.ApplicationRootPath;
			}

			internal void List(string path)
			{
				try
				{
					path = Path.GetFullPath(path);   // KSP's own has a ".." in it
					string[] d = Directory.GetDirectories(path).Where(x => (File.GetAttributes(x) & FileAttributes.Hidden) == 0).ToArray();
					files = Directory.GetFiles(path).Where(f => (soundFor == null ? new[] { ".glb" } : new[] { ".ogg", ".wav" }).Contains(Path.GetExtension(f).ToLowerInvariant())).ToArray(); dirs = d; dir = path; scroll2 = Vector2.zero; status = "";
				}
				catch (Exception e) { dir = dir ?? path; Failed(e); }
			}

			static void PopUp(Rect at, string name) { Color was = GUI.color; GUI.color = new Color(0.12f, 0.13f, 0.14f); GUI.DrawTexture(new Rect(at.x + 4f, at.y + 4f, at.width - 8f, at.height - 8f), Texture2D.whiteTexture); GUI.color = was; GUI.Box(at, "", window); GUILayout.BeginArea(at, name, window); }   // twice: KSP's windows let the picture through

			void Browser(float h)
			{
				PopUp(new Rect(Panel + 20f, 68f, 560f, h - 168f), soundFor != null ? "Choose a sound (.ogg or .wav)" : swap ? "Choose the newer model" : "Choose a model (.glb)");
				GUILayout.BeginHorizontal(); GUILayout.Label(dir, small); GUILayout.EndHorizontal();
				GUILayout.BeginHorizontal();
				void To(string label, string path) { if (GUILayout.Button(label) && path != null) next = () => List(path); }
				To("Up", Directory.GetParent(dir)?.FullName); if (soundFor != null) To("Ready-made sounds", ReadySounds); To("Downloads", Downloads()); To("Desktop", Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory));
				foreach (string d in Directory.GetLogicalDrives()) To(d, d);
				GUILayout.EndHorizontal();
				scroll2 = GUILayout.BeginScrollView(scroll2);
				foreach (string d in dirs) if (GUILayout.Button("+   " + Path.GetFileName(d), fold)) next = () => List(d);
				if (soundFor != null && files.Length > 0) GUILayout.Label("Press \"Hear it\" to listen, or a name to choose that sound.", small);
				foreach (string f in files)
				{
					GUILayout.BeginHorizontal();
					if (soundFor != null && GUILayout.Button("Hear it", quiet, GUILayout.Width(70)))
					{
						string at = Path.Combine(Path.GetDirectoryName(f), Path.GetFileNameWithoutExtension(f)), kind = soundFor;
						next = () => { FaunaWorld.ForgetClip(at); hearing = new SoundDef { File = at, Level = Sounds.Usual[kind] }; };   // read anew: it may have been changed since
					}
					if (GUILayout.Button(Path.GetFileName(f), fold)) next = () => { browsing = false; if (soundFor != null) TakeSound(soundFor, f); else if (swap) Swap(f); else Leave(() => Import(f)); };
					GUILayout.EndHorizontal();
				}
				if (files.Length == 0) GUILayout.Label(soundFor != null ? "No .ogg or .wav file in this folder." : "No .glb file in this folder. On Sketchfab, choose \"glb\" when you download.", small);
				GUILayout.EndScrollView(); GUILayout.BeginHorizontal(); GUILayout.FlexibleSpace(); if (GUILayout.Button("Cancel", GUILayout.Width(100))) next = () => { browsing = false; soundFor = null; }; GUILayout.EndHorizontal(); GUILayout.EndArea();
			}

			void Mine(float h)
			{
				PopUp(new Rect(Panel + 20f, 68f, 440f, h - 168f), "My animals");
				scroll2 = GUILayout.BeginScrollView(scroll2);
				if (Made().Count > 0) GUILayout.Label("Click one to change it. Animals of packs you installed are here too.", small);
				foreach (ConfigNode n in Made())
				{
					string id = n.GetValue("name");
					GUILayout.BeginHorizontal();
					if (GUILayout.Button(Called(n), fold)) next = () => { choosing = false; Leave(() => Edit(n)); };
					if (GUILayout.Button("Delete", quiet, GUILayout.Width(60))) next = () => sure = sure == id ? null : id;
					GUILayout.EndHorizontal();
					if (sure != id) continue;
					GUILayout.Label("Delete " + Called(n) + (OwnGlb(n) != null ? " and its model" : "") + " from GameData/" + Home(n) + "? A copy stays in GameData/KerbinFauna/PluginData/Deleted.", warn);
					if (GUILayout.Button("Delete it")) next = () => Delete(n);
				}
				if (Made().Count == 0) GUILayout.Label("None yet. The animals you save show up here, and so do those of packs you installed.", small);
				GUILayout.EndScrollView(); GUILayout.BeginHorizontal(); GUILayout.FlexibleSpace(); if (GUILayout.Button("Close", GUILayout.Width(100))) next = () => choosing = false; GUILayout.EndHorizontal(); GUILayout.EndArea();
			}
		}
	}
}
