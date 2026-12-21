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
			const float Panel = 420f;
			static readonly string[] tabs = { "Model", "Animations", "Detail", "Behaviour", "Home", "Save & share", "As text" };
			static readonly string[] tags = { "grassland", "upland", "mountain", "desert", "badland", "tundra", "shore", "ice", "forest", "swamp", "ocean" };
			static string GameData => Path.Combine(KSPUtil.ApplicationRootPath, "GameData");

			internal static CreatureEditor Instance;
			internal bool open;
			internal string status = "";
			Action next;   // a button's work, done after the window is drawn: it may change what the window shows
			// the creature
			internal ConfigNode node;
			string file;   // its .glb
			GlbModel model; Mesh[][] lod; Visual vis; SpeciesDef def;
			string modelKey, lodKey, done;   // what the model, its levels and the whole were last made from
			Bounds natural;   // the standing model, turned, before scaling
			float lift;       // m: raised or sunk by hand
			List<string> warnings = new List<string>();
			string worlds = ""; readonly HashSet<string> livesOn = new HashSet<string>();   // bodyNames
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
			internal int tab; internal Vector2 scroll; Vector2 scroll2; float ui = 1f; static GUIStyle small, value, head, warn, warnValue;
			string picking = "idle", cutName = "", sure; float cutA, cutB = 1f; internal string folder = "MyAnimals";
			internal string packName = "My Animals", packVersion = "1.0.0", packAuthor = "";
			internal bool browsing, choosing, swap; static string dir; string[] dirs = new string[0], files = new string[0];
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
				Shape(PrimitiveType.Capsule, soil, new Vector3(0f, 0.3f, 0f), new Vector3(0.36f, 0.3f, 0.3f), kerbal).GetComponent<MeshRenderer>().material = Plain(new Color(0.9f, 0.9f, 0.88f));
				Shape(PrimitiveType.Sphere, soil, new Vector3(0f, 0.74f, 0f), new Vector3(0.48f, 0.5f, 0.46f), kerbal).GetComponent<MeshRenderer>().material = Plain(new Color(0.45f, 0.72f, 0.30f));
				if (visuals == null) visuals = new Dictionary<SpeciesDef, Visual>();
				mine = null; others = null; zoo = null; speeds = null; draft = null;
				done = null; last = null;
			}

			internal void Close()
			{
				Footing(false); open = false; if (button != null) button.SetFalse(false);
				InputLockManager.RemoveControlLock(Lock);
				StopAllCoroutines(); untest?.Invoke(); untest = null; testing = hidden = false;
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
					if (g.Triangles > 8000) { Keep(8000); g.Notes.Add("Slimmed from " + g.Triangles.ToString("#,0") + " triangles to 8,000, so that a herd doesn't slow the game. More or less: see Detail."); }
					float made = natural.size.z;
					Size(made > 0.05f && made < 30f ? made : 1.5f);   // the size it was made in, if that is an animal's; else (centimetres, inches) a deer's
					node.SetValue("mass", N(Heft(Catalogue.Vec(node.GetValue("size")))));
					if (back.Length > 0) g.Notes.Add("Switched off as a backdrop: " + back + ". Switch it on again under Model if it belongs to the animal.");
					if (g.Clips.Any(x => x.ToLowerInvariant().Contains("attack") || x.ToLowerInvariant().Contains("bite"))) g.Notes.Add("It has attack clips. If it hunts, say so under Behaviour: Eats other animals.");
					role = guess.ContainsKey("walk") ? "walk" : water ? "swim" : guess.ContainsKey("fly") ? "fly" : "idle"; picking = "idle";
					zoom = 1f; tab = 0; done = null; last = null; status = string.Join(" ", g.Notes.ToArray());
					Rebuild();
				}
				catch (Exception e) { Failed(e); }
			}

			// the samples (CREDITS.md): a land animal, a bird (the flitter) and a fish (the lumenfin's model, its clip named swim): file, author, licence, source, what to try
			static readonly string[][] samples = {
				new[] { "Sample creature", "Ryzom / Winch Gate Property Ltd.", "CC BY-SA 3.0", "ryzom.com", "Press Walking or Herd below the picture, and go through the tabs." },
				new[] { "Sample bird", "Ryzom / Winch Gate Property Ltd.", "CC BY-SA 3.0", "ryzom.com", "A flock: it flies, lands and takes off. Trees below the picture (with Parallax) give it a wood to roost in." },
				new[] { "Sample fish", "BlueMesh", "CC BY 4.0", "sketchfab.com/3d-models/paracheirodon-innesi---tetra-neon-2fabf5db754746b7b81ebfa0bbe99161", "A school under the sea, as the game draws it there. Scare them to see it burst." } };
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
					role = node.GetNode("MODEL").GetNode("ANIMATION")?.HasValue("walk") == true ? "walk" : "idle";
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
					status = "The new model is in, the settings stay." + (lost.Count > 0 ? " It has no clip any more for: " + string.Join(", ", lost.ToArray()) + "." : "") + " Save to keep it.";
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
				status = e is InvalidDataException || e is IOException || e is UnauthorizedAccessException ? e.Message : "That didn't work: " + e.Message + " (more in KSP.log)";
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
			internal bool Variant => node != null && node.GetNode("MODEL").GetValue("glb") == null;
			GlbModel Borrow(ConfigNode m)
			{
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
					ConfigNode m = node.GetNode("MODEL"); m.RemoveValue("glb"); m.RemoveValue("home");
					file = null; Watch(null); modelKey = null; Load(); Measure(); ReadLift();
					fresh = true; saved = null; undo.Clear(); done = null; last = null; solo = null; herding = side = false; tab = 0; zoom = 1f; varying = false;
					role = m.GetNode("ANIMATION")?.HasValue("walk") == true ? "walk" : m.GetNode("ANIMATION")?.HasValue("swim") == true ? "swim" : m.GetNode("ANIMATION")?.HasValue("fly") == true ? "fly" : "idle";
					Rebuild();
					status = "A variant of our " + Called(stock) + ": give it a colour (Tint) and a size, its own home and behaviour, then save it. Its model stays ours.";
				}
				catch (Exception e) { node = was; file = wasFile; lift = wasLift; done = null; Failed(e); }
			}
			internal bool varying;   // the list of ours to make a variant of is open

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
					if (node.GetValue("medium") != "air") m.RemoveValue("flock"); if (node.GetValue("medium") != "water") m.RemoveValue("school");
					string key = modelKey + "|" + m.GetValue("triangles") + "|" + m.GetValue("lods");
					if (lodKey != key)
					{
						FreeLods();
						double[] shares = Catalogue.Vec(m.GetValue("lods"));
						if (shares != null) lod = Lods.Build(model.Prefab, shares);
						lodKey = key;
					}
					var c = new Catalogue();
					c.Load(new[] { Copy(node, "") }, Nodes("FAUNA_BIOMES"), null);
					warnings = c.Warnings.Where(w => !w.Contains("is not installed")).ToList();
					def = c.Species[0]; known = c;
					livesOn.Clear(); foreach (CelestialBody b in Worlds()) if (c.CanLiveOn(def, b.bodyName) && (def.Stats.Medium != Medium.Water || b.ocean)) livesOn.Add(b.bodyName);
					worlds = string.Join(", ", Worlds().Where(b => livesOn.Contains(b.bodyName)).Select(Called).ToArray());
					vis = LoadVisual(def, model.Prefab, lod);
					visuals[def] = vis;
					foreach (string n in new[] { vis.walk, vis.run, vis.stalk }) if (n != null && !feet.ContainsKey(n)) Feet(n);
					one = Band(1);
					if (herding) Gather();
				}
				catch (Exception e) { Failed(e); }
				last = node.CreateCopy(); done = node.ToString();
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
			ConfigNode Kept() { ConfigNode d = File.Exists(PluginFile("unsaved.cfg")) ? ConfigNode.Load(PluginFile("unsaved.cfg")) : null; ConfigNode m = d?.GetNode("FAUNA_SPECIES")?.GetNode("MODEL"); return m != null && (m.GetValue("glb") == null || File.Exists(d.GetValue("file") ?? "")) ? d : null; }   // a variant of ours has no file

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
				if (vis != null && model != null) foreach (Level l in vis.levels) { Free(l.parts, l == vis.levels[0]); foreach (Flip f in l.flips.Values) foreach (List<DrawPart> frame in f.frames) Free(frame, false); }
				if (def != null && visuals != null) visuals.Remove(def);
				vis = null; def = null;
			}

			static void Disband(LiveHerd h) { if (h != null) foreach (NearModel m in h.near) if (m?.go != null) Destroy(m.go); }

			void FreeLods()
			{
				if (lod != null) foreach (Mesh[] l in lod.Skip(1)) foreach (Mesh m in l) if (m != null) Destroy(m);
				lod = null; lodKey = null;
			}

			LiveHerd Band(int n)
			{
				var h = new LiveHerd { sp = def, member = new Ecosystem.Member { Herd = new Herd(def.Stats, n, 1, 0), Species = def }, near = new NearModel[n], phase = new float[n],
					tint = Enumerable.Range(0, n).Select(i => { float[] t = Variety.Tint(i * 7919 + 1, F(node, "colourVariation", 1f)); return new Vector4(t[0], t[1], t[2], t[3]); }).ToArray() };   // the little differences in colour, as in flight
				for (int i = 0; i < Math.Min(n, nearMax); i++) h.near[i] = Staged();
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

			internal void Show(string what) { Still(); role = what; solo = null; herding = false; Disband(many); many = null; world.Members.Clear(); }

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
				if (!testing) Reexported();
				if (node != null && GUIUtility.hotControl == 0 && !typing) Rebuild();
				if (testing && one == null) return;
				if (footing && (one == null || tab != 0 || herding || role != "idle" || solo != null)) Footing(false);
				Look(); if (footing) PickFeet();
				RenderSettings.ambientLight = Color.white * Mathf.Lerp(0.08f, 0.36f, Mathf.InverseLerp(-5f, 30f, light));
				sun.intensity = Mathf.Lerp(0f, 0.95f, Mathf.InverseLerp(-5f, 12f, light)); sun.transform.rotation = Quaternion.Euler(Mathf.Max(light, 3f), 200f, 0f);
				bool sea = node != null && node.GetValue("medium") == "water";   // a swimmer is shown in the sea
				CelestialBody home = sea || node == null ? null : Worlds().FirstOrDefault(b => b.bodyName == looking && livesOn.Contains(b.bodyName)) ?? Worlds().FirstOrDefault(b => livesOn.Contains(b.bodyName));
				cam.backgroundColor = sea ? new Color(0.05f, 0.24f, 0.34f) : home != null && !home.atmosphere ? new Color(0.02f, 0.02f, 0.03f) : new Color(0.50f, 0.62f, 0.74f); soil.color = sea ? new Color(1f, 0.85f, 1f) : home != null && !home.ocean ? Dust(home) : Color.white;
				Water(sea && def != null);
				arrow.SetActive(one != null && tab == 0 && !herding && !side);
				if (one != null) { float big = 0.25f * (float)Math.Max(def.Length, def.Width); arrow.transform.localPosition = Tilt * new Vector3(0f, 0.01f * big, (float)def.Length * 0.5f + 0.6f * big); arrow.transform.localRotation = Tilt; arrow.transform.localScale = Vector3.one * big; }
				kerbal.SetActive(one != null && !herding);
				if (one == null) return;
				bool tall = def.Height > 3; kerbal.transform.localPosition = new Vector3(((float)def.Width * 0.5f + 0.6f) * (tall ? 1f : -1f), 0f, (float)def.Length * 0.5f + (tall ? 0f : 1f));   // hides neither its head nor the arrow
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
				SpeciesStats t = def.Stats;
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
			void Row(float speed, float dt)
			{
				string clip = Clip(one, 0, vis, c => vis.Far(1, c) != null, out float play);
				if (clip != null && vis.Far(1, clip) != null) one.phase[0] = Mathf.Repeat(one.phase[0] + dt * play / Mathf.Max(vis.Far(1, clip).flips[clip].length, 0.05f), 1f);
				for (int l = 1; l < vis.levels.Count; l++)
				{
					Level lv = vis.levels[l]; List<DrawPart> parts = lv.parts;
					string c = role == "die" ? vis.die : speed > 0f || role == "rest" ? clip : null;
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
				Animal[] a = many.member.Herd.A; Vector3 mid = Vector3.zero;
				Vector3 At(Animal b) => new Vector3((float)b.X, (float)b.Z, (float)b.Y);
				if (Scattered) mid = At(a[0]); else foreach (Animal b in a) mid += At(b) / a.Length;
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
				square = Mathf.Pow(10f, Mathf.Round(Mathf.Log10(Mathf.Max((float)def.Length, 0.01f)))) * 0.5f;
				float tile = 10f * square, size = node?.GetValue("medium") == "water" ? 4000f : Mathf.Max(herding ? 400f : 40f, 400f * square);   // under water: on into the fog (dark from 300 m on Kerbin) ground.transform.localPosition = Vector3.zero; ground.transform.localScale = new Vector3(size, size, 1f);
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
			bool OnPicture() => Input.mousePosition.x / ui > Panel && Input.mousePosition.y / ui > 92f && !browsing && !choosing;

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
				float d = size * 1.9f * zoom, x = Panel * ui / Screen.width;
				cam.rect = new Rect(x, 0f, 1f - x, 1f);
				Vector3 p = at - Quaternion.Euler(pitch, yaw + 180f, 0f) * Vector3.forward * d; p.y = Mathf.Max(p.y, p.z * Rise + 0.03f * d);   // never inside the hill
				cam.transform.position = p; cam.transform.rotation = Quaternion.LookRotation(at - p);
				cam.nearClipPlane = d * 0.02f; cam.farClipPlane = d * 4f + 400f;
			}

			// ---- numbers and words in the node ----

			static string N(float v) => v.ToString(Mathf.Abs(v) < 1f ? "0.####" : "0.###", CultureInfo.InvariantCulture);
			static float F(ConfigNode n, string k, float other) => float.TryParse(n.GetValue(k), NumberStyles.Float, CultureInfo.InvariantCulture, out float v) ? v : other;

			// a slider; log: for a wide range. True when moved
			static bool Slide(string label, ref float v, float lo, float hi, string unit = "", bool log = false, bool whole = false)
			{
				GUILayout.BeginHorizontal();
				GUILayout.Label(Tip(label), GUILayout.Width(135));
				bool was = GUI.changed; GUI.changed = false; float at = Mathf.Clamp(v, lo, hi);
				float s = log ? Mathf.Exp(GUILayout.HorizontalSlider(Mathf.Log(at), Mathf.Log(lo), Mathf.Log(hi), GUILayout.Width(150))) : GUILayout.HorizontalSlider(at, lo, hi, GUILayout.Width(150));
				bool moved = GUI.changed; GUI.changed |= was;
				if (moved) v = whole ? Mathf.Round(s) : float.Parse(s.ToString("G3", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
				moved |= Typed(label, ref v, (whole || lo < 0f && Mathf.Abs(v) < 1e-4f ? v.ToString("0;-0;0") : Mathf.Abs(v) >= 100f ? v.ToString("#,0") : v.ToString("G3")) + unit, lo, whole);
				GUILayout.EndHorizontal();
				return moved;
			}

			// a click on the number: type it, beyond the slider's end too. Enter, or a click elsewhere, takes it
			static string typedAt, typed; static bool typedNew; static Rect typedIn;
			static bool Typed(string label, ref float v, string shown, float lo, bool whole)
			{
				string id = label + GUIUtility.GetControlID(FocusType.Passive);   // with its name: a number must never land in another slider when the window changes
				if (typedAt != id)
				{
					if (GUILayout.Button(new GUIContent(shown, "Click to type a number."), value)) { typedAt = id; typed = v.ToString("R", CultureInfo.InvariantCulture); typedNew = true; }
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

			static GUIContent Tip(string label) => new GUIContent(label, tips.TryGetValue(label, out string t) ? t : "");
			static readonly Dictionary<string, string> tips = new Dictionary<string, string>
			{
				{ "Length", "From nose to tail, in metres. Width, height and weight follow." }, { "Feet up or down", "Raise or sink the animal until its feet touch the ground." },
				{ "Triangles", "The small faces the model is made of. Fewer are quicker to draw, more look finer close up." }, { "May cost", "How much of each picture's time all these animals together may take. At 60 pictures a second there are 16.7 ms for everything." },
				{ "Runs away at", "A craft or hunter nearer than this makes it run." }, { "Watchfulness", "How much of its feeding time it spends with its head up. A calm one lets you come closer." },
				{ "Keeps together", "When it runs: each its own way (0), or all with the others (1)." }, { "Can sprint for", "How long it runs at full speed before it is spent." },
				{ "Looks for prey in", "How far off a hungry hunter finds prey." }, { "Charges from", "How near it creeps before it sprints." }, { "Weight", "Follows the size until you set it yourself. Heavy animals yield more food, and big wings beat slower." },
				{ "Herds per km²", "How common it is. Each square kilometre holds one herd of it at the most." }, { "Not flatter than", "0: level ground too. 20 and more: only hillsides." }, { "Not steeper than", "Keeps big animals off cliffs. 90: anywhere." },
				{ "Latitude from", "0 is the equator, 90 a pole. It counts north and south alike." }, { "Latitude to", "0 is the equator, 90 a pole. It counts north and south alike." },
				{ "Science", "What both photos of it together bring. Otherwise it goes by how rare and how big it is." }, { "Stroke made for", "The speed the swimming clip was made for: if the tail beats too fast, raise it." },
				{ "Run clip played", "Plays the running clip faster, and the animal runs as much faster." }, { "How many", "Animals in the swarm. The speed test under Detail tells what your computer manages." },
				{ "Smallest herd", "Each herd has a number between these two." }, { "Biggest herd", "Each herd has a number between these two." }, { "Within", "How far from the spot they roam." }, { "Slowest", "Below this speed it can't stay in the air." }
			};

			static bool Slide(string label, ConfigNode n, string k, float other, float lo, float hi, string unit = "", bool log = false, bool whole = false)
			{
				float v = F(n, k, other);
				if (!Slide(label, ref v, lo, hi, unit, log, whole)) return false;
				n.SetValue(k, N(v), true); return true;
			}

			// two sliders, from and to: neither passes the other
			static void Range(string from, string to, ConfigNode n, string a, string b, float x, float y, float lo, float hi, string unit, bool whole = false)
			{
				if (Slide(from, n, a, x, lo, hi, unit, whole, whole) && F(n, b, y) < F(n, a, x)) n.SetValue(b, n.GetValue(a), true);
				if (Slide(to, n, b, y, lo, hi, unit, whole, whole) && F(n, a, x) > F(n, b, y)) n.SetValue(a, n.GetValue(b), true);
			}

			static void Choice(string label, ConfigNode n, string k, string other, params string[] options)
			{
				string v = n.GetValue(k) ?? other;
				GUILayout.BeginHorizontal(); GUILayout.Label(label, GUILayout.Width(80));
				foreach (string o in options) if (GUILayout.Toggle(v == o, o == "grazer" ? "plants" : o == "predator" ? "other animals" : o, GUI.skin.button) && v != o) n.SetValue(k, o, true);
				GUILayout.EndHorizontal();
			}

			static string Words(string label, string v, float width = 270f)
			{
				GUILayout.BeginHorizontal(); GUILayout.Label(label, GUILayout.Width(80)); v = GUILayout.TextField(v, GUILayout.Width(width)); GUILayout.EndHorizontal();
				return v;
			}

			void Field(string label, string k) { string v = node.GetValue(k) ?? "", w = Words(label, v); if (w != v) node.SetValue(k, Plain(w), true); }

			static List<string> Listed(ConfigNode n, string k) => (n.GetValue(k) ?? "").Split(',').Select(x => x.Trim()).Where(x => x.Length > 0).ToList();

			// a tick that puts a word on a comma list of the node, or takes it off
			static void Tick(ConfigNode n, string k, string word, string label, bool ticked, params GUILayoutOption[] o)
			{
				List<string> l = Listed(n, k); bool on = l.Contains(word) == ticked;
				if (GUILayout.Toggle(on, " " + label, o) == on) return;
				if (!l.Remove(word)) l.Add(word);
				if (l.Count > 0) n.SetValue(k, string.Join(", ", l.ToArray()), true); else n.RemoveValue(k);
			}

			// ---- the window ----

			void OnGUI()
			{
				ui = Screen.height / 1080f * Mathf.Clamp(GameSettings.UI_SCALE, 0.8f, 1.5f);
				GUI.skin = HighLogic.Skin; GUI.matrix = Matrix4x4.Scale(new Vector3(ui, ui, 1f));
				float w = Screen.width / ui, h = Screen.height / ui;
				if (!open)
				{
					return;
				}
				if (testing) { GUI.Box(new Rect(Panel + 20f, 20f, 380f, 34f), ""); GUI.Label(new Rect(Panel + 32f, 25f, 360f, 26f), "Testing the speed, about nine seconds..."); return; }
				if (small == null) { small = new GUIStyle(GUI.skin.label) { fontSize = 15, wordWrap = true, stretchWidth = true }; small.normal.textColor = new Color(0.85f, 0.87f, 0.9f); value = new GUIStyle(small) { wordWrap = false, stretchWidth = false }; head = new GUIStyle(GUI.skin.label) { fontStyle = FontStyle.Bold, fontSize = 16, wordWrap = false }; warn = new GUIStyle(small); warn.normal.textColor = new Color(1f, 0.75f, 0.3f); warnValue = new GUIStyle(warn) { wordWrap = false, stretchWidth = false }; }
				Event e = Event.current; typing = GUIUtility.keyboardControl != 0;
				if (typing && (e.type == EventType.KeyDown && (e.keyCode == KeyCode.Return || e.keyCode == KeyCode.Escape) || e.type == EventType.MouseDown && OnPicture())) GUIUtility.keyboardControl = 0;
				try
				{
					Side(h);
					if (one != null) { Bar(new Rect(Panel + 10f, h - 88f, w - Panel - 20f, 82f)); Caption(w); }
					if (browsing) Browser(h); else if (choosing) Mine(h);
					if (GUI.tooltip.Length > 0 && e.type == EventType.Repaint)
					{
						var tip = new GUIContent(GUI.tooltip); float high = small.CalcHeight(tip, 300f); var at = new Rect(Panel + 12f, Mathf.Clamp(e.mousePosition.y - 12f, 8f, h - high - 24f), 320f, high + 14f);
						GUI.Box(at, ""); GUI.Box(at, ""); small.Draw(new Rect(at.x + 10f, at.y + 7f, 300f, high), tip, false, false, false, false);
					}
				}
				catch (ArgumentException) when (e.type != EventType.Layout && e.type != EventType.Repaint) { GUIUtility.ExitGUI(); }   // a click added a control in the middle of drawing: it is laid out from the next pass on
			}

			void Side(float h)
			{
				GUILayout.BeginArea(new Rect(0f, 0f, Panel, h), GUI.skin.box);
				GUILayout.BeginHorizontal();
				GUILayout.Label("Creature editor", head); GUILayout.FlexibleSpace();
				GUI.enabled = undo.Count > 0; if (GUILayout.Button("Undo")) next = Undo; GUI.enabled = true;
				if (GUILayout.Button("Close")) next = () => Leave(Close);
				GUILayout.EndHorizontal();
				GUILayout.BeginHorizontal();
				if (GUILayout.Button("Open a model file...")) next = () => { swap = false; List(dir ?? Downloads()); browsing = true; choosing = false; };
				if (GUILayout.Button("My creatures...")) next = () => { choosing = true; browsing = false; };
				GUILayout.EndHorizontal();
				if (leaving != null)
				{
					GUILayout.Label("Your changes to " + Called(node) + " are not saved.", warn);
					GUILayout.BeginHorizontal();
					if (GUILayout.Button("Back, to save them")) next = () => { leaving = null; tab = 5; };
					if (GUILayout.Button("Throw them away")) next = () => { Action go = leaving; leaving = null; Drop(); FreeLods(); node = null; done = saved = null; Draft(); go(); };
					GUILayout.EndHorizontal();
				}
				string missing = node != null ? Missing() : "";
				if (node != null) { string[] names = tabs.Select((x, k) => k == 1 && missing.Contains("clip") || k == 4 && missing.Contains("home") ? x + " !" : k == 5 && Unsaved ? x + " *" : x).ToArray(); int t = GUILayout.SelectionGrid(tab, names, 3); if (t != tab) next = () => { tab = t; cutting = false; scroll = Vector2.zero; status = ""; }; }
				scroll = GUILayout.BeginScrollView(scroll, GUIStyle.none, GUI.skin.verticalScrollbar);
				if (node == null)
				{
					GUILayout.Label("Open a .glb file, the format Sketchfab and Blender export (glTF Binary). Take an animated model, with a walk if it is to walk.\n\nThe rest is done here: which animation is which, its size, its levels of detail, how it behaves and where it lives.");
					for (int k = 0; k < samples.Length; k++) { int s = k; if (File.Exists(Sample(s)) && GUILayout.Button("Try it with the " + samples[s][0].ToLowerInvariant(), GUILayout.Height(34))) next = () => TrySample(s); }
					if (GUILayout.Button("Make a variant of one of ours...", GUILayout.Height(34))) next = () => varying = !varying;
					if (varying)
						foreach (ConfigNode s in GameDatabase.Instance.GetConfigNodes("FAUNA_SPECIES").Where(x => (x.GetNode("MODEL")?.GetValue("bundle") ?? "").StartsWith("KerbinFauna/", StringComparison.OrdinalIgnoreCase)).OrderBy(Called))
							if (GUILayout.Button(Called(s))) next = () => MakeVariant(s);
					if (draft == null) draft = Kept() ?? new ConfigNode();
					if (draft.GetNode("FAUNA_SPECIES") is ConfigNode d && GUILayout.Button("Go on with " + Called(d) + " (not saved)", GUILayout.Height(34))) next = () => Edit(d, draft.GetValue("file"));
					GUILayout.Space(12); PackPart(); GUILayout.Space(12); InstallPart(); GUILayout.Space(12); PlacesPart();
				}
				else switch (tab) { case 0: ModelTab(); break; case 1: ClipsTab(); break; case 2: DetailTab(); break; case 3: BehaviourTab(); break; case 4: HomeTab(); break; case 5: SaveTab(); break; default: TextTab(); break; }
				GUILayout.EndScrollView();
				if (node != null) foreach (string w in warnings) GUILayout.Label(w, warn);
				if (status.Length > 0) GUILayout.Label(status, warn);
				if (node != null)
				{
					GUILayout.BeginHorizontal();
					GUILayout.Label(missing.Length > 0 ? "Still missing: " + missing : Unsaved ? "Nothing is missing. Not saved yet." : "", missing.Length > 0 ? warn : small);
					if (tab < tabs.Length - 1 && GUILayout.Button("Next: " + tabs[tab + 1], GUILayout.Width(150))) next = () => { tab++; cutting = false; scroll = Vector2.zero; status = ""; };
					GUILayout.EndHorizontal();
				}
				GUILayout.EndArea();
			}

			ConfigNode draft;   // unsaved work of last time

			internal string Missing()
			{
				if (vis == null || def == null) return "";
				string medium = node.GetValue("medium"); var m = new List<string>();
				if (medium == "water" ? vis.swim == null : medium == "air" && node.GetValue("flight") == "always" ? vis.fly == null : vis.walk == null) m.Add(medium == "water" ? "a swimming clip" : medium == "air" && node.GetValue("flight") == "always" ? "a flying clip" : "a walking clip");
				if (medium == "air" && node.GetValue("flight") != "always" && vis.fly == null) m.Add("a flying clip");
				if (livesOn.Count == 0) m.Add("a home");
				return string.Join(", ", m.ToArray());
			}

			void ModelTab()
			{
				ConfigNode m = node.GetNode("MODEL"); float length = Length;
				Field("Name", "title");
				if (!Variant && GUILayout.Button(new GUIContent("Take a newer model file, keep the settings...", "For a model you changed and exported again."))) next = () => { swap = true; List(dir ?? Downloads()); browsing = true; choosing = false; };
				if (Slide("Length", ref length, 0.05f, 40f, " m", true)) Size(length);
				double[] s = Catalogue.Vec(node.GetValue("size"));
				GUILayout.Label(s[0].ToString("0.00") + " m wide, " + s[1].ToString("0.00") + " m high. The figure beside it is a Kerbal.", small);
				void Turns(string label, params KeyValuePair<string, Vector3>[] b)
				{
					GUILayout.BeginHorizontal(); GUILayout.Label(label, GUILayout.Width(80));
					foreach (var t in b) if (GUILayout.Button(t.Key)) next = () => Turn(t.Value.x, t.Value.y, t.Value.z);
					GUILayout.EndHorizontal();
				}
				KeyValuePair<string, Vector3> By(string label, float x, float y, float z) => new KeyValuePair<string, Vector3>(label, new Vector3(x, y, z));
				Turns("Turn", By("< 90", 0f, -90f, 0f), By("< 5", 0f, -5f, 0f), By("5 >", 0f, 5f, 0f), By("90 >", 0f, 90f, 0f));
				Turns("Tip over", By("Forward", 90f, 0f, 0f), By("Back", -90f, 0f, 0f), By("Left", 0f, 0f, 90f), By("Right", 0f, 0f, -90f));
				if (Slide("Feet up or down", ref lift, -0.25f * length, 0.25f * length, " m")) Size(length);
				if (!Variant) FeetPart();
				GUILayout.Space(6); GUILayout.Label("Tint");
				double[] t3 = Catalogue.Vec(m.GetValue("tint")); if (t3 == null || t3.Length != 3) t3 = new[] { 1.0, 1.0, 1.0 };
				for (int i = 0; i < 3; i++) { float v = (float)t3[i]; if (Slide(new[] { "Red", "Green", "Blue" }[i], ref v, 0f, 1.5f)) { t3[i] = v; m.SetValue("tint", string.Join(", ", t3.Select(x => N((float)x)).ToArray()), true); } }
				if (model == null || model.Parts.Count < 2) return;
				GUILayout.Space(6); GUILayout.Label("Parts shown (switch off a backdrop or a stand)", GUILayout.ExpandWidth(true));
				foreach (string p in model.Parts) Tick(m, "hide", p, p, false);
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
				Show("idle"); footing = true; under = "";
			}

			void FeetPart()
			{
				if (vis == null || node.GetValue("medium") == "water") return;
				if (vis.prefab.GetComponentInChildren<SkinnedMeshRenderer>() == null) { GUILayout.Label("This model has no bones, so it has no feet to choose. Its lowest point is the ground.", small); return; }
				GUILayout.BeginHorizontal(); GUILayout.Label("Feet: " + FeetNow.Length + (Picked() ? " chosen" : " found"), GUILayout.Width(135));
				if (GUILayout.Button(footing ? "Done" : "Choose the feet...")) next = () => Footing(!footing);
				GUILayout.EndHorizontal();
				if (!footing) return;
				GUILayout.Label("Green parts are its feet: in every animation they are set down on the ground. Click a part of the animal to make it a foot, click a green one to take it away.", small);
				foreach (string f in FeetNow)
				{
					GUILayout.BeginHorizontal(); GUILayout.Label(f, small, GUILayout.Width(180)); string up = Above(f);
					GUI.enabled = up != null; if (GUILayout.Button(new GUIContent("Up the leg", "Takes the next bone up, so more of the leg counts as foot."))) next = () => SetFeet(FeetNow.Select(x => x == f ? up : x));
					GUI.enabled = true; if (GUILayout.Button("Remove")) next = () => SetFeet(FeetNow.Where(x => x != f));
					GUILayout.EndHorizontal();
				}
				GUILayout.Label(under.Length > 0 ? "Under the mouse: " + under : " ", small);
				if (Picked() && GUILayout.Button("Find them by itself again")) next = () => node.GetNode("MODEL").RemoveValue("feet");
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
				if (n.Length == 0) { status = "One foot has to stay. Choose the right one first, then remove this one."; return; }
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
				{ "walk", "missing: it would slide" }, { "swim", "missing: it would slide" }, { "fly", "missing: it can't flap" }, { "run", "none: it can't sprint" }, { "die", "none: it falls over" }, { "idle", "none: it holds its walk" }, { "stalk", "none: it walks" }, { "glide", "none: it flaps" }
			};

			// what an animal of this kind does
			IEnumerable<string> Acts()
			{
				string medium = node.GetValue("medium"); bool hunts = node.GetValue("diet") == "predator";
				if (medium == "water") return new[] { "idle", "swim", "die" };
				var r = new List<string> { "idle", "walk", "run", hunts ? "eat" : "graze", "rest", "alert" };
				if (hunts) r.Add("stalk");
				r.Add("die");
				if (medium == "air") r.AddRange(new[] { "fly", "glide", "takeoff", "land" });
				return r;
			}

			float Long(string c) { AnimationClip k = model.Prefab.GetComponent<Animation>()?.GetClip(c); return k != null ? k.length : 0f; }

			void ClipsTab()
			{
				ConfigNode m = node.GetNode("MODEL"), a = m.GetNode("ANIMATION") ?? m.AddNode("ANIMATION");
				GUILayout.Label("Pick what the animal does here, then press Use beside the clip that shows it.", small);
				foreach (string r in Acts())
				{
					string c = a.GetValue(r);
					GUILayout.BeginHorizontal();
					if (GUILayout.Toggle(picking == r, means[r], GUI.skin.button, GUILayout.Width(120)) && picking != r) next = () => { picking = r; Show(r); };
					GUILayout.Label(c ?? (without.TryGetValue(r, out string x) ? x : "none: it stands"), c == null && (r == "walk" && node.GetValue("flight") != "always" || r == "swim" || r == "fly") ? warnValue : value);
					GUILayout.FlexibleSpace(); if (c != null && GUILayout.Button("x", GUILayout.Width(26))) next = () => a.RemoveValue(r);
					GUILayout.EndHorizontal();
				}
				GUILayout.Space(6); GUILayout.Label("The model's clips (press one to see it). Use one for: " + means[picking]);
				if (model == null) return;
				ConfigNode[] cuts = m.GetNodes("CLIP");
				foreach (string c in model.Clips)
				{
					GUILayout.BeginHorizontal();
					if (GUILayout.Toggle(solo == c, c, GUI.skin.button, GUILayout.Width(215)) && solo != c) next = () => { Show("idle"); solo = c; soloAt = 0f; side = cutting = false; };
					GUILayout.Label(Long(c).ToString("0.0") + " s", small, GUILayout.Width(40));
					if (a.GetValue(picking) == c) GUILayout.Label("in use", value, GUILayout.Width(50)); else if (GUILayout.Button("Use", GUILayout.Width(50))) next = () => { a.SetValue(picking, c, true); Show(picking); };
					ConfigNode made = cuts.FirstOrDefault(q => q.GetValue("name") == c);
					if (made != null && GUILayout.Button("x", GUILayout.Width(26))) next = () => { m.RemoveNode(made); foreach (string r in Creator.Roles) if (a.GetValue(r) == c) a.RemoveValue(r); Show("idle"); };
					GUILayout.EndHorizontal();
				}
				if (solo != null && !cutting && Slide("Moment", ref soloAt, 0f, Long(solo), " s")) paused = true;
				if (solo != null && !Variant && !cuts.Any(q => q.GetValue("name") == solo))
				{
					bool cut = GUILayout.Toggle(cutting, " Cut a piece out of this clip (one long clip that holds several)");
					if (cut != cutting) next = () => { cutting = cut; cutA = 0f; cutB = Long(solo); cutName = "my " + means[picking].ToLowerInvariant(); };
					if (cutting)
					{
						float len = Long(solo);
						if (Slide("From", ref cutA, 0f, len, " s")) { cutA = Mathf.Min(cutA, cutB - 0.05f); soloAt = cutA; }
						if (Slide("To", ref cutB, 0f, len, " s")) { cutB = Mathf.Max(cutB, cutA + 0.05f); soloAt = Mathf.Max(cutA, cutB - 0.4f); }
						GUILayout.Label("Only that piece plays now. Move the ends until it repeats without a jerk.", small);
						cutName = Words("Call it", cutName, 200f); string n = cutName.Trim();
						GUI.enabled = n.Length > 0 && !model.Clips.Contains(n) && n.IndexOfAny("{}=,/".ToCharArray()) < 0;
						if (GUILayout.Button("Make the clip for: " + means[picking])) next = () =>
						{
							ConfigNode q = m.AddNode("CLIP"); q.AddValue("name", n); q.AddValue("from", solo); q.AddValue("start", N(cutA)); q.AddValue("end", N(cutB));
							a.SetValue(picking, n, true); cutting = false; Show(picking);
						};
						GUI.enabled = true;
					}
				}
				GUILayout.Space(6);
				if (node.GetValue("medium") == "water") { Slide("Stroke made for", a, "walkSpeed", 1.3f, 0.05f, 10f, " m/s", true); return; }
				bool hand = a.GetValue("measure") == "false", by = GUILayout.Toggle(hand, " Set the ground speeds by hand (if the feet slide)");
				if (by && !hand && vis != null) next = () => { a.SetValue("measure", "false", true); a.SetValue("walkSpeed", N((float)vis.walkClipSpeed), true); a.SetValue("runSpeed", N((float)Math.Max(vis.runClipSpeed, vis.walkClipSpeed * 1.3)), true); };
				if (!by && hand) next = () => { a.RemoveValue("measure"); a.RemoveValue("walkSpeed"); a.RemoveValue("runSpeed"); };
				if (hand) { Slide("Walk", a, "walkSpeed", 1f, 0.02f, 10f, " m/s", true); if (a.HasValue("run")) Slide("Run", a, "runSpeed", 4f, 0.05f, 40f, " m/s", true); }
				Slide("Run clip played", a, "runPlay", 1f, 1f, 8f, " x as fast", true);
			}

			internal bool advanced;
			bool Fit(int k) => triedMs[k] <= 1.1 * target;   // two tests differ by some percent

			void DetailTab()
			{
				ConfigNode m = node.GetNode("MODEL"); bool swarm = def != null && SwarmSize(def) > 0; if (model == null) return;
				if (Variant) { GUILayout.Label("Our own model is drawn as we made it, with its levels of detail.", small); return; }
				float count = Mathf.Min(F(m, "triangles", model.Triangles), model.Triangles);
				GUILayout.Label("How finely it is drawn. Low runs on any computer.", small);
				GUILayout.BeginHorizontal();
				int[] steps = swarm ? new[] { 300, 600, 1000 } : new[] { 1500, 4000, 8000 };
				for (int k = 0; k < 3; k++)
				{
					int most = Mathf.Min(steps[k], model.Triangles); bool all = k > 0 && steps[k - 1] >= model.Triangles;   // a simple model is at its finest already
					GUI.enabled = !all; if (GUILayout.Toggle(!all && (int)count == most, new[] { "Low", "Medium", "High" }[k], GUI.skin.button, GUILayout.Height(30)) && !all && (int)count != most) next = () => { Keep(most); if (!swarm) m.SetValue("lods", Levels, true); };
				}
				GUI.enabled = true; GUILayout.EndHorizontal();
				if (GUILayout.Button("Test the speed of " + (swarm ? "the swarm" : "a herd"), GUILayout.Height(34))) next = () => StartCoroutine(Bench());
				if (triedWith.Count > 0)
				{
					double ms = triedMs[triedMs.Count - 1]; bool fits = Fit(triedMs.Count - 1);
					GUILayout.Label((fits ? "Runs well: " : "Heavy: ") + (ms / 0.1667).ToString("0") + " % of each picture's time at 60 a second.", fits ? small : warn);
					if (!fits && swarm)
					{
						int n = (int)Math.Max(50, SwarmSize(def) * target / ms); int tens = (int)Math.Pow(10, Math.Max(0, (int)Math.Log10(n) - 1)); n = n / tens * tens;   // two digits
						if (GUILayout.Button("Use " + n.ToString("#,0") + " animals: should just fit")) next = () => { m.SetValue(node.GetValue("medium") == "water" ? "school" : "flock", N(n), true); };
					}
					if (speedChanged) GUILayout.Label("Your computer runs at another speed than in the test before (heat or battery), so the older results are gone.", warn);
					GUILayout.Label("Measured on this computer, close to the animals. For a pack, leave room for slower ones.", small);
				}
				GUILayout.Space(6); advanced = GUILayout.Toggle(advanced, " Advanced: the numbers");
				if (!advanced) return;
				if (Slide("Triangles", ref count, 30f, Mathf.Max(31f, model.Triangles), "", true, true)) Keep((int)count);
				GUILayout.Label("How finely the model is drawn close up, of the " + model.Triangles.ToString("#,0") + " in your file (which stays as it is). Our own: 250 to 1,100 in a swarm, 1,000 to 7,500 in a herd.", small);
				GUILayout.Space(6);
				Slide("May cost", ref target, 0.1f, 8f, " ms", true);
				GUILayout.Label("of each frame: " + (target / 0.1667f).ToString("0") + " % of one at 60 frames a second.", small);
				for (int k = Math.Max(0, triedWith.Count - 5); k < triedWith.Count; k++)
					GUILayout.Label(triedWith[k].ToString("#,0") + " triangles: " + triedMs[k].ToString("0.00") + " ms, " + (Fit(k) ? "fits" : "too slow"), Fit(k) ? value : warnValue);
				if (triedWith.Count > 0)
				{
					int fit = Fits;
					if (fit <= 50 && !Fit(triedMs.Count - 1)) GUILayout.Label("Fewer triangles alone won't do: have fewer animals, or allow more time.", warn);
					else if (Mathf.Abs(fit - model.Shown) > 0.25f * model.Shown && GUILayout.Button("Use " + fit.ToString("#,0") + " triangles: should just fit")) next = () => Keep(fit);
				}
				GUILayout.Space(10);
				if (vis != null && vis.swarm != null)
				{
					GUILayout.Label("A swarm makes its simpler versions by itself:", small);
					for (int l = 0; l < vis.swarm.Triangles.Length; l++) GUILayout.Label(vis.swarm.Triangles[l].ToString("#,0") + " triangles down to " + vis.swarm.Pixels[l].ToString("0") + " pixels on the screen", value);
					return;
				}
				GUILayout.Label("The further away the animal is, the fewer triangles and animation frames it is drawn with. That keeps herds cheap.", small);
				if (GUILayout.Button("Make the levels automatically", GUILayout.Height(34))) next = () => { m.SetValue("lods", Levels, true); Show(role); side = true; };
				if (m.HasValue("lods") && GUILayout.Button("No levels: always the full model")) next = () => { m.RemoveValue("lods"); side = false; };
				if (vis == null) return;
				GUILayout.Space(6);
				string[] when = { "", "; below 25 %", "; below 8 %", "; below 2.5 %" };
				GUILayout.Label("Drawn when the animal is smaller than this share of the picture's height:", small);
				for (int l = 0; l < vis.levels.Count; l++)
				{
					int frames = vis.walk != null && vis.levels[l].flips.TryGetValue(vis.walk, out Flip f) ? f.frames.Length : 0;
					GUILayout.Label(Level(l) + ": " + Triangles(l) + ", " + (l == 0 ? "every frame" : frames > 0 ? frames + " frames a step" : "still") + when[l], value);
				}
				if (model.Shown > 60000) GUILayout.Label("A heavy model: it adds a few seconds to loading the first flight.", warn);
				if (vis.levels.Count > 1) { bool row = GUILayout.Toggle(side, " Show the levels side by side"); if (row != side) next = () => { Show(role); side = row; }; }
				GUILayout.Label("Or zoom out with the mouse wheel: the level changes as it will in flight.", small);
			}

			static string Level(int l) => l == 0 ? "Full model" : "Level " + l;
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
				return def.Stats.Medium != Medium.Water && F(Speeds(), prey, 0f) > 0.9f * def.Stats.RunSpeed ? "  (too fast for it)" : "";
			}

			// another animal's ways, without its looks, size or home
			static readonly string[] ways = { "diet", "prey", "activity", "herdMin", "herdMax", "accel", "lateralAccel", "pivotRate", "yawAccel", "fleeRadius", "alertRadius", "calmAfter", "spread", "range", "rangeSpeed", "endurance", "recovery", "huntRadius", "chaseRadius",
				"hungerTime", "eatTime", "meal", "vigilance", "cohesion", "escapeUphill", "alertNoise", "fleeNoise", "flight", "flySpeed", "minFlySpeed", "climbRate", "flyHeight", "flightInterval", "swimDepth", "depthRange" };
			internal bool copying, every;
			internal void Like(CfgNode n)
			{
				foreach (string k in ways.Concat(node.GetValue("medium") == "water" ? new[] { "walkSpeed", "runSpeed" } : new string[0])) { string v = n.Get(k); if (v != null) node.SetValue(k, v, true); else node.RemoveValue(k); }
				copying = false; status = "It behaves like " + (n.Get("title") ?? n.Get("name")) + " now. Change what you like.";
			}

			void CopyPart()
			{
				if (GUILayout.Button(copying ? "Behave like... (pick one)" : "Behave like one of these animals...", GUILayout.Height(30))) next = () => copying = !copying;
				if (!copying) return;
				float mass = Mathf.Max(F(node, "mass", 50f), 1e-3f); string medium = node.GetValue("medium");
				foreach (CfgNode n in Others().Where(n => n.Get("name") != node.GetValue("name") && (n.Get("medium") ?? "land") == medium).OrderBy(n => Math.Abs(Math.Log(Math.Max(Heavy(n), 1e-3) / mass))).Take(12))
					if (GUILayout.Button((n.Get("title") ?? n.Get("name")) + ":  " + (n.Get("diet") == "predator" ? "hunter" : "plant eater") + ", " + Heavy(n).ToString("#,0.#") + " kg, herds to " + (n.Get("herdMax") ?? "10"))) next = () => Like(n);
				GUILayout.Label("The nearest in weight come first.", small);
			}
			static double Heavy(CfgNode n) => double.TryParse(n.Get("mass"), NumberStyles.Float, CultureInfo.InvariantCulture, out double m) ? m : 100;

			// what the simple list leaves out: key, name, range, unit, who has it (l land or air, h hunter, a flier, w swimmer, . all), what it is
			static readonly string[][] rest =
			{
				new[] { "alertRadius", "Looks up at", "2", "1000", " m", ".", "From here on it watches you. Normally twice the distance it runs away at." }, new[] { "calmAfter", "Calm again after", "1", "600", " s", ".", "How long it stays wary once the danger is gone." },
				new[] { "alertNoise", "Hears from", "20", "140", " dB", ".", "Sounds this loud make it look up." }, new[] { "fleeNoise", "Noise scares at", "20", "160", " dB", ".", "Sounds this loud make it run." },
				new[] { "spread", "Herd spread", "1", "200", " m", ".", "How far apart the herd feeds." }, new[] { "range", "Wanders within", "10", "3000", " m", ".", "How far the herd's feeding ground moves about." }, new[] { "rangeSpeed", "Wanders at", "0.01", "2", " m/s", ".", "How quickly the feeding ground moves." },
				new[] { "accel", "Speeds up", "0.5", "30", " m/s²", ".", "How quickly it reaches its speed." }, new[] { "lateralAccel", "Corners", "0.5", "30", " m/s²", ".", "How tightly it turns at speed." }, new[] { "pivotRate", "Turns standing", "0.1", "6", " rad/s", ".", "How quickly it turns on the spot." }, new[] { "yawAccel", "Starts turning", "0.2", "20", " rad/s²", ".", "How quickly a turn begins." },
				new[] { "recovery", "Gets breath in", "5", "1000", " s", ".", "From spent to fresh." }, new[] { "escapeUphill", "Flees uphill", "0", "1", "", "l", "0: anywhere. 1: straight up the slope, as goats do." }, new[] { "trotSpeed", "Trot", "0.1", "20", " m/s", "l", "Between walking and running." },
				new[] { "stalkSpeed", "Stalks at", "0.05", "10", " m/s", "h", "Its creeping speed." }, new[] { "hungerTime", "Hungry after", "60", "50000", " s", "h", "How long after a meal it hunts again." }, new[] { "eatTime", "Eats for", "10", "5000", " s", "h", "How long it stays at a kill." }, new[] { "meal", "Is full after", "0", "5000", " kg", "h", "The group hunts on until it has this much. 0: one kill." },
				new[] { "climbRate", "Climbs", "0.2", "30", " m/s", "a", "How quickly it gains height." }, new[] { "flightInterval", "Flies every", "10", "10000", " s", "a", "How often the flock moves to a new place." }, new[] { "depthRange", "Depth changes by", "0", "100", " m", "w", "How much deeper a scared one dives." },
				new[] { "regrowTime", "Comes back after", "600", "1000000", " s", ".", "How long until a killed one's place is filled again. A Kerbin day has 21,600 s." }
			};

			void EveryPart(bool hunts, bool air, bool water)
			{
				every = GUILayout.Toggle(every, " Show all settings");
				if (!every || def == null) return;
				foreach (string[] r in rest)
				{
					if (r[5] == "l" && water || r[5] == "h" && !hunts || r[5] == "a" && !air || r[5] == "w" && !water) continue;
					tips[r[1]] = r[6]; string field = char.ToUpper(r[0][0]) + r[0].Substring(1); float lo = float.Parse(r[2], CultureInfo.InvariantCulture);
					float now = Convert.ToSingle(typeof(SpeciesStats).GetField(field)?.GetValue(def.Stats) ?? def.RegrowTime);   // what it is if the file doesn't say
					GUILayout.BeginHorizontal();
					Slide(r[1], node, r[0], now, lo, float.Parse(r[3], CultureInfo.InvariantCulture), r[4], lo > 0f);
					if (node.HasValue(r[0]) && GUILayout.Button(new GUIContent("x", "Back to what the game takes by itself."), GUILayout.Width(24))) next = () => node.RemoveValue(r[0]);
					GUILayout.EndHorizontal();
				}
				GUILayout.Label("Walking and running speed come from the clips: set them under Animations.", small);
			}

			void BehaviourTab()
			{
				CopyPart();
				Choice("Eats", node, "diet", "grazer", "grazer", "predator");
				bool hunts = node.GetValue("diet") == "predator", air = node.GetValue("medium") == "air", water = node.GetValue("medium") == "water";
				if (hunts)
				{
					GUILayout.Label("Hunts (none ticked: every grazer it can outrun)." + (Speeds().CountValues == 0 ? " After your first flight this list also says which are too fast for it." : ""), small);
					scroll2 = GUILayout.BeginScrollView(scroll2, GUILayout.Height(130));
					foreach (CfgNode n in Others()) if (n.Get("name") != null && n.Get("name") != node.GetValue("name") && n.Get("diet") != "predator") Tick(node, "prey", n.Get("name"), (n.Get("title") ?? n.Get("name")) + Doubt(n.Get("name")), true);
					GUILayout.EndScrollView();
				}
				Choice("Moves", node, "medium", "land", "land", "air", "water");
				if (!air && !water) { bool floor = node.GetValue("seaFloor") == "true"; if (GUILayout.Toggle(floor, " Walks on the sea floor, under water") != floor) { if (floor) node.RemoveValue("seaFloor"); else node.SetValue("seaFloor", "true", true); } }
				else node.RemoveValue("seaFloor");
				bool one = node.GetValue("unique") == "true";
				if (GUILayout.Toggle(one, " One of a kind: a single animal, only at its spots (one per world; Home tab), never hunted") != one) { if (one) node.RemoveValue("unique"); else node.SetValue("unique", "true", true); }
				if (air) { Choice("Flies", node, "flight", "sometimes", "sometimes", "always"); Slide("Flying speed", node, "flySpeed", 12f, 2f, 60f, " m/s", true); Slide("Slowest", node, "minFlySpeed", 6f, 1f, 60f, " m/s", true); Slide("Flying height", node, "flyHeight", 40f, 5f, 2000f, " m", true); }
				if (water) { Slide("Swimming speed", node, "walkSpeed", 1.4f, 0.1f, 10f, " m/s", true); Slide("Fleeing speed", node, "runSpeed", 10f, 0.2f, 25f, " m/s", true); Slide("Depth", node, "swimDepth", 6f, 1f, 200f, " m", true); }
				if (air || water)
				{
					ConfigNode m = node.GetNode("MODEL"); string k = water ? "school" : "flock"; bool on = m.HasValue(k), want = GUILayout.Toggle(on, " Draw it as one big swarm");
					if (want != on) next = () => { if (want) Many(water ? 5000 : 1000); else { m.RemoveValue(k); Show(role); } };
					if (on)
					{
						Slide("How many", m, k, 1000f, 50f, water ? 20000f : 65000f, "", true, true);
						GUILayout.Label((water ? "The tail beat is made by the game, not by your clip. " : "") + "Needs DirectX 11 (Windows; in KSP Retooled also DirectX 12, Vulkan or OpenGL); others see a herd.", small);
						if (vis != null && vis.noSwarm != null)
						{
							GUILayout.Label("No swarm yet, only a herd of up to " + N(F(node, "herdMax", 10f)) + ": " + vis.noSwarm + ".", warn);
							if (model.Shown > 5000 && GUILayout.Button("Use 5,000 triangles")) next = () => Keep(5000);   // at most 3 points each: always fits
						}
					}
				}
				Choice("Awake", node, "activity", "day", "day", "night", "always");
				bool swarm = vis != null && vis.swarm != null;
				if (!swarm) Range("Smallest herd", "Biggest herd", node, "herdMin", "herdMax", 4f, 10f, 1f, 60f, "", true);
				if (!swarm && F(node, "herdMax", 10f) > maxAnimals) GUILayout.Label("The game keeps about " + maxAnimals.ToString("#,0") + " animals round you. A herd this big comes whole, but little else lives beside it. Test its speed under Detail; 20,000 are the most.", warn);
				Slide("Weight", node, "mass", 100f, 0.02f, 50000f, " kg", true);
				string acts = swarm || air ? null : water ? "ramsBoats" : "pushesCraft";   // none of ours do; a pack's creature may
				if (acts != null) { bool was = node.GetValue(acts) == "true", now = GUILayout.Toggle(was, water ? " Rams boats that come too close" : " Shoves craft it walks into (a charge can break a part)"); if (now != was) { if (now) node.SetValue(acts, "true", true); else node.RemoveValue(acts); } }
				Slide("Runs away at", node, "fleeRadius", 120f, 2f, 500f, " m", true);
				float eyes = F(node, "vigilance", 0.3f), near = F(node, "cohesion", 0.5f);
				Slide("Watchfulness", node, "vigilance", 0.3f, 0f, 1f, eyes < 0.2f ? " (calm)" : eyes <= 0.4f ? " (normal)" : " (nervous)");
				Slide("Keeps together", node, "cohesion", 0.5f, 0f, 1f, near < 0.4f ? " (loose)" : near <= 0.7f ? " (normal)" : " (tight)");
				Slide("Can sprint for", node, "endurance", 40f, 2f, 300f, " s", true);
				if (hunts) { Slide("Looks for prey in", node, "huntRadius", 250f, 20f, 1000f, " m", true); Slide("Charges from", node, "chaseRadius", 40f, 3f, 200f, " m", true); }
				bool own = node.HasValue("science"), set = GUILayout.Toggle(own, " Set the photo science by hand");
				if (set != own) next = () => { if (set) node.SetValue("science", "6", true); else node.RemoveValue("science"); };
				if (own) Slide("Science", node, "science", 6f, 1f, 60f, "", false, true);
				Slide("Colour variation", node, "colourVariation", 1f, 0f, 4f, " x the usual");
				if (!swarm)   // swarms have no rare one
				{
					bool ownRare = node.HasValue("rareChance"), setRare = GUILayout.Toggle(ownRare, " Its own chance of a rare colouring (else the game setting's)");
					if (setRare != ownRare) next = () => { if (setRare) node.SetValue("rareChance", "0.1", true); else node.RemoveValue("rareChance"); };
					if (ownRare) Slide("Herds with a rare one", node, "rareChance", 0.1f, 0f, 1f, "");
				}
				EveryPart(hunts, air, water);
				GUILayout.Space(6); GUILayout.Label("Press \"" + (swarm ? "Swarm" : "Herd") + "\" below the picture to watch them live by these settings.", small);
			}

			// the creature's .cfg as text: typed changes are kept only when they read and pass the game's own checks, and keep the model file
			internal string text, textSaid; string textShown;
			void TextTab()
			{
				GUILayout.Label("The creature as it will be saved. Change anything, then \"Keep my changes\": they are checked first. Everything the other tabs can't set goes here (README, \"Add a creature\").", small);
				if (text == null || text == textShown && textShown != node.ToString()) text = textShown = node.ToString();   // untouched: follows the other tabs
				text = GUILayout.TextArea(text, GUILayout.MinHeight(380));
				GUILayout.BeginHorizontal();
				if (GUILayout.Button("Keep my changes")) next = () => { textSaid = KeepText(text); if (textSaid == null) { text = null; textSaid = "Kept."; } };
				if (GUILayout.Button("Throw them away")) next = () => { text = null; textSaid = null; };
				GUILayout.EndHorizontal();
				if (textSaid != null) GUILayout.Label(textSaid, textSaid == "Kept." ? small : warn);
			}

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
					if (s.GetNode("MODEL")?.GetValue(k) != node.GetNode("MODEL")?.GetValue(k)) return "The model file (MODEL " + k + ") is the editor's: open another model on the Model tab instead.";
				var c = new Catalogue();
				c.Load(new[] { Copy(s, "") }, Nodes("FAUNA_BIOMES"), null);
				List<string> bad = c.Warnings.Where(w => !w.Contains("is not installed")).ToList();
				if (c.Species.Count != 1 || bad.Count > 0) return "Not kept: " + (bad.Count > 0 ? string.Join(" | ", bad.ToArray()) : "the game can't read it as a creature.");
				node.ClearData(); s.CopyTo(node); Rebuild();
				return null;
			}

			void SaveTab()
			{
				Field("Name", "title"); Field("Model by", "author"); Field("Licence", "licence"); Field("From", "source");
				GUILayout.Label("Who made the model, and under which licence? Sketchfab writes both into its files. You can save and share without them; the credits then say \"not given\". Whether you may share a model is up to its licence.", small);
				folder = Creator.Id(Words("Folder", folder, 200f)); if (folder.Length == 0) GUILayout.Label("The folder needs a name of Latin letters or digits.", warn);
				string title = (node.GetValue("title") ?? "").Trim(), id = title.Length > 0 ? FileName(title) : ""; if (id.Length == 0) GUILayout.Label("Give it a name first.", warn);
				string target = folder + "/" + id + "/" + id + (Variant ? ".cfg" : ".glb"), to = Path.Combine(GameData, target);
				bool own = string.Equals(Home(node), target, StringComparison.OrdinalIgnoreCase), there = !own && File.Exists(to), taken = !own && !there && Others().Any(n => string.Equals(n.Get("name"), id, StringComparison.OrdinalIgnoreCase));
				if (taken) GUILayout.Label("There is already a creature called " + id + " in another folder. " + (string.Equals(id, node.GetValue("name"), StringComparison.OrdinalIgnoreCase) && (Home(node) ?? "").IndexOf('/') > 0 ? "If that is this one: change its .cfg there by hand, then press \"Read my creatures' files again\" in flight. Or give this one another name." : "Give this one another name."), warn);
				if (there && sure != target) { GUILayout.Label("There is already a creature called " + id + " in that folder.", warn); if (GUILayout.Button("Replace it")) next = () => sure = target; }
				bool ours = string.Equals(folder, "KerbinFauna", StringComparison.OrdinalIgnoreCase); if (ours) GUILayout.Label("Take another folder: the next update of Kerbin Fauna would delete your creature with this one.", warn);
				GUI.enabled = id.Length > 0 && folder.Length > 0 && !ours && !taken && (!there || sure == target);
				ConfigNode before = own || (Home(node) ?? "").IndexOf('/') < 0 ? null : Made().FirstOrDefault(n => string.Equals(Home(n), Home(node), StringComparison.OrdinalIgnoreCase));
				if (before != null)
				{
					GUILayout.Label("It was saved as " + Called(before) + " in GameData/" + Home(before).Split('/')[0] + " before.", small);
					if (GUILayout.Button("Rename it: " + Called(before) + " goes", GUILayout.Height(34))) next = () => { if (Save(target)) { string said = status; Delete(before); status = said; } };
				}
				bool can = GUI.enabled; GUI.enabled = true; Summary(); GUI.enabled = can;
				if (GUILayout.Button(before != null ? "Save it as a second creature" : "Save the creature", GUILayout.Height(34))) next = () => Save(target);
				GUI.enabled = true;
				GUILayout.Space(14); PackPart();
			}

			// what will be saved, in words, to check before saving: every value set, each home, and the heights of each layer of air
			static readonly Dictionary<string, string> homeWords = new Dictionary<string, string> { { "body", "on" }, { "biomes", "in" }, { "tags", "where there is" }, { "density", "herds per km²:" }, { "minHeight", "air from" }, { "maxHeight", "to" }, { "minPressure", "where the air is from (kPa)" }, { "maxPressure", "to (kPa)" },
				{ "minAltitude", "land not below" }, { "maxAltitude", "not above" }, { "minSlope", "slopes from" }, { "maxSlope", "to" }, { "maxCoast", "not farther from the sea than (m)" }, { "minLatitude", "from the equator" }, { "maxLatitude", "to" }, { "launchSites", "at the space centre:" }, { "spot", "a spot (lat, lon, m):" } };
			static readonly Dictionary<string, string> words = new Dictionary<string, string> { { "name", "File name" }, { "title", "Name" }, { "medium", "Lives in" }, { "diet", "Eats" }, { "activity", "Awake" },
				{ "size", "Size (m)" }, { "mass", "Weight (kg)" }, { "herdMin", "Herds from" }, { "herdMax", "to" }, { "fleeRadius", "Runs from you at (m)" }, { "flight", "Flies" }, { "author", "Model by" },
				{ "licence", "Licence" }, { "seaFloor", "On the sea floor" }, { "unique", "One of a kind" }, { "source", "From" }, { "walkSpeed", "Walks (m/s)" }, { "runSpeed", "Runs (m/s)" }, { "flySpeed", "Flies at (m/s)" }, { "flyHeight", "Flies up to (m)" }, { "prey", "Hunts" } };
			void Summary()
			{
				GUILayout.Space(10); GUILayout.Label("Check it before you save", head);
				string Say(ConfigNode n, Func<string, string> word) => string.Join(", ", Enumerable.Range(0, n.values.Count).Select(i => word(n.values[i].name) + " " + n.values[i].value).ToArray());
				GUILayout.Label(Say(node, k => (words.TryGetValue(k, out string w) ? w : rest.FirstOrDefault(r => r[0] == k)?[1] ?? k) + ":"), small);
				GUILayout.Label("Model: " + Say(node.GetNode("MODEL"), k => k + ":"), small);
				ConfigNode[] homes = node.GetNodes("HABITAT");
				if (homes.Length == 0) GUILayout.Label("No home yet: it lives nowhere. Give it one under Home.", warn);
				if (def != null && def.Stats.Diet == Diet.Predator)
					foreach (CelestialBody b in Worlds().Where(b => livesOn.Contains(b.bodyName) && !Zoo().Species.Exists(q => Zoo().CanLiveOn(q, b.bodyName) && Catalogue.Eats(def, q))))
						GUILayout.Label("It hunts, but nothing it eats lives on " + Called(b) + ": there it only wanders.", warn);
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
					status = "Saved in GameData/" + folder + "/" + id + ". It lives in your next flight; no restart needed. The paw button there tells where they are." + (node.GetValue("medium") != "water" && !node.GetNodes("HABITAT").Any(h => h.GetValue("launchSites") == "true" || h.HasValue("minHeight") || h.HasValue("minPressure")) ? " Not at the space centre: the land round it is kept clear, unless you tick it under Home." : "");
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
					string id = n.GetValue("name"), glb = GlbOf(n), dir = Path.GetDirectoryName(glb), cfg = Path.ChangeExtension(glb, ".cfg");
					ConfigNode rest = Besides(n), keep = new ConfigNode();
					string bin = PluginFile("Deleted/" + id + "-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)); Directory.CreateDirectory(bin);   // PluginData: KSP never loads it
					keep.AddNode(n); keep.Save(Path.Combine(bin, Path.GetFileName(cfg)));
					if (n.GetNode("MODEL").GetValue("glb") == null) { }   // a variant of ours: its .cfg is all it has
					else if (!WithGlb().Any(o => o.GetValue("name") != id && string.Equals(GlbOf(o), glb, StringComparison.OrdinalIgnoreCase))) File.Move(glb, Path.Combine(bin, Path.GetFileName(glb)));   // another may use the model
					else File.Copy(glb, Path.Combine(bin, Path.GetFileName(glb)));
					if (rest.CountNodes > 0) rest.Save(cfg); else File.Delete(cfg);
					if (Directory.GetFileSystemEntries(dir).Length == 0) Directory.Delete(dir);
					edited.Remove(id); gone.Add(id); packed.Remove(id); mine = null; others = null; zoo = null; catalogue = null; sure = null;
					if (node != null && string.Equals(Variant ? Path.GetFullPath(Path.Combine(GameData, Home(node) ?? "-")) : Path.GetFullPath(file), Path.GetFullPath(glb), StringComparison.OrdinalIgnoreCase)) { Drop(); FreeLods(); model?.Dispose(); model = null; modelKey = null; node = null; done = saved = null; Draft(); }
					status = Called(n) + " is deleted. It is kept in GameData/KerbinFauna/PluginData/Deleted: move its files back to bring it back.";
				}
				catch (Exception e) { Failed(e); }
			}

			static string Called(ConfigNode n) => n.GetValue("title") ?? n.GetValue("name");

			void PackPart()
			{
				GUILayout.Label("Animal pack", head);
				if (Made().Count == 0) { GUILayout.Label("Save a creature first. Any number of them can then go into one pack for SpaceDock and CKAN.", small); return; }
				GUILayout.Label("The ticked creatures go into one zip that players install like any mod, with credits, a version file and the recipe CKAN needs.", small);
				foreach (ConfigNode n in Made()) { string id = n.GetValue("name"); bool on = packed.Contains(id); if (GUILayout.Toggle(on, " " + Called(n)) != on && !packed.Remove(id)) packed.Add(id); }
				packName = Words("Pack name", packName); packVersion = Words("Version", packVersion, 80f); packAuthor = Words("Your name", packAuthor);
				List<ConfigNode> chosen = Made().Where(n => packed.Contains(n.GetValue("name"))).ToList();
				foreach (ConfigNode n in chosen) if (string.IsNullOrEmpty(n.GetValue("licence"))) GUILayout.Label(Called(n) + " has no licence noted. It goes in all the same, but CKAN may ask about it.", warn);
				if (Creator.Id(packName).Length < 2) GUILayout.Label("The pack's name needs two Latin letters or more: its file and CKAN use them.", warn);
				else if (Creator.Id(packName) == "MyAnimals") GUILayout.Label("Give the pack a name of its own: two packs called My Animals would overwrite each other.", warn);
				if (packAuthor.Trim().Length == 0) GUILayout.Label("Your name is empty: CKAN would list the pack without its maker.", warn);
				GUI.enabled = chosen.Count > 0 && Creator.Id(packName).Length > 1;
				if (GUILayout.Button("Build the animal pack", GUILayout.Height(34))) next = () => Pack(chosen);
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
							if (n.GetNode("MODEL").GetValue("glb") == null) c.GetNode("MODEL").SetValue("home", id + "/" + path + ".cfg", true);   // a variant of ours: the model is Kerbin Fauna's
							else
							{
								c.GetNode("MODEL").SetValue("glb", id + "/" + path + ".glb", true);
								z.AddEntry(at + path + ".glb", File.ReadAllBytes(Path.Combine(GameData, n.GetNode("MODEL").GetValue("glb"))));
							}
							z.AddEntry(at + path + ".cfg", c.ToString());
						}
						z.AddEntry(at + "CREDITS.md", Creator.Credits(title, animals)); z.AddEntry(at + id + ".version", Creator.VersionFile(title, v));
						if (File.Exists(zip)) File.Delete(zip);   // the same version built again
						z.Save(zip);
					}
					File.WriteAllText(Path.Combine(outDir, id + ".netkan"), Creator.Netkan(id, title, packAuthor, animals));
					status = "Built AnimalPacks/" + full + " in your KSP folder. Upload it to SpaceDock and tick CKAN there, or send CKAN the .netkan file beside it.";
					return zip;
				}
				catch (Exception e) { Failed(e); return null; }
			}

			// under the picture: what it does, and the light
			void Bar(Rect at)
			{
				GUILayout.BeginArea(at, GUI.skin.box);
				GUILayout.BeginHorizontal();
				foreach (string r in Acts().SelectMany(r => r == "run" ? new[] { "trot", "run" } : new[] { r }))
				{
					if (r != "idle" && r != "die" && (r == "trot" || r == "run" ? vis.run == null : node.GetNode("MODEL").GetNode("ANIMATION")?.GetValue(r) == null)) continue;
					bool on = !herding && solo == null && role == r;
					if (GUILayout.Toggle(on, means[r], GUI.skin.button) && !on) next = () => Show(r);
				}
				if (GUILayout.Toggle(herding, vis.swarm != null ? "Swarm" : "Herd", GUI.skin.button) != herding) next = herding ? (Action)(() => Show(role)) : Gather;
				if (herding && GUILayout.Button("Scare them")) next = Scare;
				if (birds != null && CanWood && GUILayout.Toggle(trees, "Trees", GUI.skin.button) != trees) next = () => { trees = !trees; Gather(); };   // a new flock: one that sat in the trees would sit on air
				GUILayout.EndHorizontal();
				GUILayout.BeginHorizontal();
				if (GUILayout.Button(paused ? "Play" : "Pause", GUILayout.Width(70))) paused = !paused;
				GUILayout.Label("Sun", GUILayout.Width(34)); light = GUILayout.HorizontalSlider(light, -10f, 80f, GUILayout.Width(150));
				if (node.GetValue("medium") != "water" && !Swarming) { GUILayout.Label("Slope " + slope.ToString("0") + "°", GUILayout.Width(80)); slope = Mathf.Round(GUILayout.HorizontalSlider(slope, -35f, 35f, GUILayout.Width(150))); }
				if (GUILayout.Button("Centre", GUILayout.Width(70))) { zoom = 1f; yaw = 120f; pitch = 12f; slope = 0f; }
				GUILayout.Label("Drag to look round, wheel to go nearer or further.", value);
				GUILayout.EndHorizontal();
				GUILayout.EndArea();
			}

			// over the picture: how fast, whether the feet hold, which level
			void Caption(float w)
			{
				string s = "Clip \"" + solo + "\"  " + soloAt.ToString("0.0") + " s";
				if (Swarming) s = "A swarm of " + SwarmSize(def).ToString("#,0") + (birds != null && birds.Now != BirdFlock.Mode.Flying ? ", " + birds.Grounded.ToString("#,0") + " on the ground" : "");
				else if (herding) s = "A herd of " + (many?.near.Length ?? 0).ToString("#,0") + (slope == 0f ? " on flat ground" : " on a slope of " + slope.ToString("0") + "°");
				else if (solo == null)
				{
					double v = Speed(role);
					s = means[role] + (v > 0 ? " at " + v.ToString("0.00") + " m/s (" + (v * 3.6).ToString("0.0") + " km/h)" : "");
					if (slide >= 0f) s += "    " + (slide < Holds ? "Feet hold" : (slide < 0.5f ? "Feet slip a little" : "Feet slip: wrong clip, or set the speed by hand") + " (" + (slide * 100f).ToString("0") + " % off)");
				}
				GUI.Label(new Rect(Panel + 16f, 8f, w - Panel - 30f, 26f), s, head);
				s = "One square: " + square.ToString("0.###") + " m";
				if (!herding && !side) s += ".  " + Level(shown) + ", " + Triangles(shown) + "; it fills " + (share * 100f).ToString("0") + " % of the picture's height";
				GUI.Label(new Rect(Panel + 16f, 34f, w - Panel - 30f, 22f), s, small);
				if (arrow.activeSelf) { Vector3 f = cam.WorldToScreenPoint(arrow.transform.position); if (f.z > 0f) GUI.Label(new Rect(f.x / ui - 20f, (Screen.height - f.y) / ui + 8f, 80f, 24f), "front", small); }
				if (!side) return;
				for (int l = 0; l < vis.levels.Count; l++)
				{
					Vector3 p = cam.WorldToScreenPoint(Beside(l) + Vector3.up * (float)def.Height * 1.15f);
					if (p.z > 0f) GUI.Label(new Rect(p.x / ui - 60f, (Screen.height - p.y) / ui - 40f, 160f, 40f), Level(l) + "\n" + Triangles(l), small);
				}
			}

			// ---- files ----

			static string Downloads()
			{
				string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), down = Path.Combine(home, "Downloads");
				return Directory.Exists(down) ? down : Directory.Exists(home) ? home : KSPUtil.ApplicationRootPath;
			}

			void List(string path)
			{
				try
				{
					string[] d = Directory.GetDirectories(path).Where(x => (File.GetAttributes(x) & FileAttributes.Hidden) == 0).ToArray();
					files = Directory.GetFiles(path).Where(f => f.EndsWith(".glb", StringComparison.OrdinalIgnoreCase)).ToArray(); dirs = d; dir = path; scroll2 = Vector2.zero; status = "";
				}
				catch (Exception e) { dir = dir ?? path; Failed(e); }
			}

			void Browser(float h)
			{
				GUILayout.BeginArea(new Rect(Panel + 20f, 60f, 560f, h - 170f), GUI.skin.box);
				GUILayout.BeginHorizontal(); GUILayout.Label(dir, small); if (GUILayout.Button("Cancel", GUILayout.Width(80))) next = () => browsing = false; GUILayout.EndHorizontal();
				GUILayout.BeginHorizontal();
				void To(string label, string path) { if (GUILayout.Button(label) && path != null) next = () => List(path); }
				To("Up", Directory.GetParent(dir)?.FullName); To("Downloads", Downloads()); To("Desktop", Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory));
				foreach (string d in Directory.GetLogicalDrives()) To(d, d);
				GUILayout.EndHorizontal();
				scroll2 = GUILayout.BeginScrollView(scroll2);
				foreach (string f in files) if (GUILayout.Button(Path.GetFileName(f))) next = () => { browsing = false; if (swap) Swap(f); else Leave(() => Import(f)); };
				if (files.Length == 0) GUILayout.Label("No .glb file in this folder. On Sketchfab, choose \"glb\" when you download.", small);
				foreach (string d in dirs) if (GUILayout.Button("> " + Path.GetFileName(d), GUI.skin.label)) next = () => List(d);
				GUILayout.EndScrollView(); GUILayout.EndArea();
			}

			void Mine(float h)
			{
				GUILayout.BeginArea(new Rect(Panel + 20f, 60f, 400f, h - 170f), GUI.skin.box);
				GUILayout.BeginHorizontal(); GUILayout.Label("My creatures", head); GUILayout.FlexibleSpace(); if (GUILayout.Button("Cancel", GUILayout.Width(80))) next = () => choosing = false; GUILayout.EndHorizontal();
				scroll2 = GUILayout.BeginScrollView(scroll2);
				foreach (ConfigNode n in Made())
				{
					string id = n.GetValue("name");
					GUILayout.BeginHorizontal();
					if (GUILayout.Button(Called(n))) next = () => { choosing = false; Leave(() => Edit(n)); };
					if (GUILayout.Button(new GUIContent("x", "Delete this creature."), GUILayout.Width(26))) next = () => sure = sure == id ? null : id;
					GUILayout.EndHorizontal();
					if (sure != id) continue;
					GUILayout.Label("Delete " + Called(n) + (n.GetNode("MODEL").GetValue("glb") != null ? " and its model" : "") + " from GameData/" + Home(n) + "? It is kept in GameData/KerbinFauna/PluginData/Deleted, where you can take it back from.", warn);
					if (GUILayout.Button("Delete it")) next = () => Delete(n);
				}
				if (Made().Count == 0) GUILayout.Label("None yet. Creatures you save here show up in this list, and so do animal packs you installed.", small);
				GUILayout.EndScrollView(); GUILayout.EndArea();
			}
		}
	}
}
