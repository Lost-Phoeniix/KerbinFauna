using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using KerbinFauna.Logic;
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
		public sealed class CreatureEditor : MonoBehaviour
		{
			const int Layer = 8;   // as the Bestiary's card pictures: the stage has its own camera and lights on it
			const string Lock = "KerbinFaunaCreatureEditor";
			const float Panel = 420f;
			static readonly string[] tabs = { "Model", "Animations", "Detail", "Behaviour", "Home", "Save & share" };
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
			string worlds = "";
			readonly List<ConfigNode> undo = new List<ConfigNode>(); ConfigNode last;
			// the stage
			GameObject stage, ground, kerbal; Camera cam; Light sun; Material soil, green, red; Texture2D soilTex;
			readonly List<Camera> camsOff = new List<Camera>(); readonly List<Light> lightsOff = new List<Light>();
			Color ambient; AmbientMode mode; bool fog;
			internal float slope;   // degrees, uphill ahead
			Quaternion Tilt => Quaternion.Euler(-slope, 0f, 0f);
			float Rise => Mathf.Tan(slope * Mathf.Deg2Rad);
			float yaw = 120f, pitch = 12f, zoom = 1f, way, light = 50f, square = 1f;
			// what plays
			internal string role = "walk";
			internal bool side;
			string solo; float soloAt; bool paused, herding, cutting, typing; double herdTime;
			LiveHerd one, many; readonly Ecosystem world = new Ecosystem();
			float share; int shown;
			sealed class Foot { public string Name; public float[] Pace; }   // per 1/32 of the cycle: how fast a planted foot moves back, as a share of the animal's speed (NaN: in the air)
			readonly Dictionary<string, List<Foot>> feet = new Dictionary<string, List<Foot>>();
			readonly List<GameObject> marks = new List<GameObject>();
			internal float slide = -1f;   // how far off the ground's speed the planted feet of the clip that plays are, on average
			// the window
			internal int tab; Vector2 scroll, scroll2; float ui = 1f; GUIStyle small, head, warn;
			string picking = "idle", cutName = "", folder = "MyAnimals", sure; float cutA, cutB = 1f;
			internal string packName = "My Animals", packVersion = "1.0.0", packAuthor = "";
			bool browsing, choosing; static string dir; string[] dirs = new string[0], files = new string[0];
			readonly HashSet<string> packed = new HashSet<string>();
			List<CfgNode> others; List<ConfigNode> mine;   // read again after a save

			void Awake() => Instance = this;
			void OnDestroy() { if (open) Close(); if (Instance == this) Instance = null; }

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
				green = Plain(new Color(0.1f, 0.8f, 0.2f)); red = Plain(new Color(0.95f, 0.15f, 0.1f));
				kerbal = new GameObject("kfKerbal"); kerbal.transform.SetParent(stage.transform, false);   // as tall as one: 1 m with the helmet
				Shape(PrimitiveType.Capsule, soil, new Vector3(0f, 0.3f, 0f), new Vector3(0.36f, 0.3f, 0.3f), kerbal).GetComponent<MeshRenderer>().material = Plain(new Color(0.9f, 0.9f, 0.88f));
				Shape(PrimitiveType.Sphere, soil, new Vector3(0f, 0.74f, 0f), new Vector3(0.48f, 0.5f, 0.46f), kerbal).GetComponent<MeshRenderer>().material = Plain(new Color(0.45f, 0.72f, 0.30f));
				if (visuals == null) visuals = new Dictionary<SpeciesDef, Visual>();
				mine = null; others = null;
				done = null; last = null;
			}

			internal void Close()
			{
				open = false;
				InputLockManager.RemoveControlLock(Lock);
				Drop(); FreeLods();
				if (model != null) { model.Dispose(); model = null; modelKey = null; }
				if (catalogue == null) visuals = null;
				if (stage != null) Destroy(stage);
				marks.Clear();
				foreach (UnityEngine.Object o in new UnityEngine.Object[] { soilTex, soil, green, red }) if (o != null) Destroy(o);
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
					model = g; modelKey = null; file = path; lift = 0f; undo.Clear(); solo = null; herding = side = false;
					string title = Plain(g.Title.Trim().Length > 0 ? g.Title : Path.GetFileNameWithoutExtension(path)), id = Creator.Id(title);
					node = new ConfigNode("FAUNA_SPECIES");
					foreach (string kv in new[] { "name=" + (id.Length > 0 ? id : "Creature"), "title=" + title, "diet=grazer", "activity=day", "medium=land", "size=1, 1, 1", "mass=50", "herdMin=3", "herdMax=8", "fleeRadius=60",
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
					Measure();
					if (guess.TryGetValue("walk", out string walk))
					{
						// made facing another way, it would walk sideways
						GameObject probe = Instantiate(model.Prefab);
						float off = GaitProbe.Measure(probe, probe.GetComponent<Animation>(), walk).Off;
						DestroyImmediate(probe);
						if (off != 0f) Turn(0f, -off, 0f);
					}
					float made = natural.size.z;
					Size(made > 0.05f && made < 30f ? made : 1.5f);   // the size it was made in, if that is an animal's; else (centimetres, inches) a deer's
					double[] s = Catalogue.Vec(node.GetValue("size"));
					node.SetValue("mass", N(Mathf.Max(0.02f, (float)(100 * s[0] * s[1] * s[2]))));   // a deer's box, 0.5 x 1.3 x 1.6 m, holds about 100 kg
					role = guess.ContainsKey("walk") ? "walk" : water ? "swim" : guess.ContainsKey("fly") ? "fly" : "idle"; picking = "idle";
					zoom = 1f; tab = 0; done = null; last = null; status = string.Join(" ", g.Notes.ToArray());
					Rebuild();
				}
				catch (Exception e) { Failed(e); }
			}

			const string Levels = "0.5, 0.2, 0.05";

			internal void Edit(ConfigNode n)
			{
				ConfigNode was = node; string wasFile = file; float wasLift = lift;
				try
				{
					node = n.CreateCopy(); string glb = node.GetNode("MODEL").GetValue("glb"); file = Path.Combine(GameData, glb);
					Load(); Measure(); ReadLift();
					folder = Creator.Id(glb.Split('/')[0]); undo.Clear(); done = null; last = null; solo = null; herding = side = false; status = "";
					role = node.GetNode("MODEL").GetNode("ANIMATION")?.HasValue("walk") == true ? "walk" : "idle";
					Rebuild();
				}
				catch (Exception e) { node = was; file = wasFile; lift = wasLift; done = null; Failed(e); }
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
				if (model != null && modelKey == key) return;
				GlbModel g = Glb(Copy(m, ""), file, true);
				Drop(); FreeLods();
				if (model != null) model.Dispose();
				model = g; modelKey = key;
			}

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

			// so long from nose to tail, feet on the ground, middle over its place
			void Size(float length)
			{
				float s = length / Mathf.Max(natural.size.z, 1e-5f);
				var at = new Vector3(-natural.center.x * s, -natural.min.y * s + lift, -natural.center.z * s);
				ConfigNode m = node.GetNode("MODEL");
				node.SetValue("size", N(natural.size.x * s) + ", " + N(natural.size.y * s) + ", " + N(length), true);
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
					ConfigNode m = node.GetNode("MODEL"), h = node.GetNode("HABITAT");
					if (node.GetValue("medium") == "water") h?.SetValue("maxAltitude", N(-F(node, "swimDepth", 6f) - 6f), true);   // water deep enough for it
					else if (h != null && F(h, "maxAltitude", 0f) < 0f) h.RemoveValue("maxAltitude");
					Drop();
					string key = modelKey + "|" + m.GetValue("lods");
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
					def = c.Species[0];
					worlds = string.Join(", ", Nodes("FAUNA_BIOMES").Select(n => n.Get("body")).Where(b => !string.IsNullOrEmpty(b) && c.CanLiveOn(def, b)).Distinct().ToArray());
					vis = LoadVisual(def, model.Prefab, lod);
					visuals[def] = vis;
					foreach (string n in new[] { vis.walk, vis.run, vis.stalk }) if (n != null && !feet.ContainsKey(n)) { List<Foot> f = Feet(n); if (f != null) feet[n] = f; }
					one = Band(1);
					if (herding) Gather();
				}
				catch (Exception e) { Failed(e); }
				last = node.CreateCopy(); done = node.ToString();
			}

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
				Disband(one); Disband(many); one = many = null; world.Members.Clear(); feet.Clear();
				if (vis != null && model != null) foreach (Level l in vis.levels) { Free(l.parts, l == vis.levels[0]); foreach (Flip f in l.flips.Values) foreach (List<DrawPart> frame in f.frames) Free(frame, false); }
				if (def != null && visuals != null) visuals.Remove(def);
				vis = null; def = null;
			}

			static void Disband(LiveHerd h) { if (h != null) foreach (NearModel m in h.near) if (m.go != null) Destroy(m.go); }

			void FreeLods()
			{
				if (lod != null) foreach (Mesh[] l in lod.Skip(1)) foreach (Mesh m in l) if (m != null) Destroy(m);
				lod = null; lodKey = null;
			}

			LiveHerd Band(int n)
			{
				var h = new LiveHerd { sp = def, member = new Ecosystem.Member { Herd = new Herd(def.Stats, n, 1, 0), Species = def }, near = new NearModel[n], phase = new float[n] };
				for (int i = 0; i < n; i++)
				{
					NearModel m = h.near[i] = MakeNear(vis);
					m.go.transform.SetParent(stage.transform, false); m.go.SetActive(true);
					foreach (Transform t in m.go.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = Layer;
				}
				return h;
			}

			internal void Gather()
			{
				Disband(many); world.Members.Clear();
				many = Band(Mathf.Clamp(def.HerdMax, 1, 12)); world.Members.Add(many.member);
				herdTime = 0; herding = true; solo = null; side = false;
			}

			internal void Show(string what) { role = what; solo = null; herding = false; Disband(many); many = null; world.Members.Clear(); }

			void Scare()
			{
				if (many == null) return;
				double x = 0, y = 0; Animal[] a = many.member.Herd.A;
				foreach (Animal b in a) { x += b.X / a.Length; y += b.Y / a.Length; }
				world.Threaten(x + def.Stats.FleeRadius * 0.3, y, 6);
			}

			// does each foot stay put on the ground while it carries weight? Over one cycle, the lowest bone of each leg, in metres
			List<Foot> Feet(string clip)
			{
				GameObject probe = Instantiate(vis.prefab);
				try
				{
					Animation pa = probe.GetComponentInChildren<Animation>();
					LegRig rig = pa == null || pa[clip] == null ? null : LegRig.Detect(probe, pa, clip, node.GetNode("MODEL").GetValue("feet")?.Split(','));
					if (rig == null) return null;
					const int n = 32; AnimationState st = pa[clip]; float step = st.length / n, speed = (float)(clip == vis.run ? vis.runClipSpeed : vis.walkClipSpeed);
					Transform[] all = probe.GetComponentsInChildren<Transform>(true), legs = rig.Feet.Select(f => all.First(t => t.name == f)).ToArray();
					Transform carrier = null; Vector3 travel = Vector3.zero;
					if (vis.rootMotion.TryGetValue(clip, out var rm)) { carrier = all.First(t => t.name == rm.Key); travel = rm.Value; }
					var at = new Vector3[legs.Length, n + 1]; float[] low = legs.Select(_ => float.MaxValue).ToArray();
					foreach (AnimationState o in pa) { o.enabled = false; o.weight = 0f; }
					st.enabled = true; st.weight = 1f;
					for (int k = 0; k <= n; k++)
					{
						st.normalizedTime = Mathf.Min((float)k / n, 0.9999f); pa.Sample();
						if (carrier != null) carrier.localPosition -= travel * ((float)k / n);
						for (int f = 0; f < legs.Length; f++)
						{
							at[f, k] = vis.fix.MultiplyPoint3x4(probe.transform.InverseTransformPoint(Lowest(legs[f], Vector3.up)));
							low[f] = Mathf.Min(low[f], at[f, k].y);
						}
					}
					float band = 0.03f * (float)def.Height; var r = new List<Foot>();
					for (int f = 0; f < legs.Length; f++)
					{
						var foot = new Foot { Name = legs[f].name, Pace = new float[n] }; r.Add(foot);
						for (int k = 0; k < n; k++)
							foot.Pace[k] = Mathf.Max(at[f, k].y, at[f, k + 1].y) > low[f] + band ? float.NaN : (at[f, k].z - at[f, k + 1].z) / step / Mathf.Max(speed, 0.01f);
					}
					return r;
				}
				finally { DestroyImmediate(probe); }
			}

			static Vector3 Lowest(Transform leg, Vector3 up) { Vector3 p = leg.position; foreach (Transform t in leg.GetComponentsInChildren<Transform>(true)) if (Vector3.Dot(t.position - p, up) < 0f) p = t.position; return p; }

			// on the ground the body lies in the ground's plane, as in flight (FaunaWorld.Rotation)
			Quaternion Lie(Animal a) => def.Stats.Medium == Medium.Water || Herd.Airborne(a) ? Quaternion.identity : Tilt;

			// ---- every frame ----

			void Update()
			{
				Action now = next; next = null; now?.Invoke();
				if (!open) return;
				if (node != null && GUIUtility.hotControl == 0 && !typing) Rebuild();
				Look();
				RenderSettings.ambientLight = Color.white * Mathf.Lerp(0.08f, 0.36f, Mathf.InverseLerp(-5f, 30f, light));
				sun.intensity = Mathf.Lerp(0f, 0.95f, Mathf.InverseLerp(-5f, 12f, light)); sun.transform.rotation = Quaternion.Euler(Mathf.Max(light, 3f), 200f, 0f);
				kerbal.SetActive(one != null && !herding);
				if (one == null) return;
				kerbal.transform.localPosition = new Vector3((float)def.Width * 0.5f + 0.6f, 0f, 0f);
				one.near[0].go.SetActive(!herding);
				float dt = paused ? 0f : Time.deltaTime;
				if (herding && many != null) Roam(dt); else Act(dt);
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
				else if (vis.levels.Count > 1) Detail(vis, m, share);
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

			// the real herd logic on flat ground
			void Roam(float dt)
			{
				herdTime += dt; if (dt > 0f) world.Step(Math.Min(dt, 0.1), herdTime);
				Animal[] a = many.member.Herd.A; Vector3 mid = Vector3.zero;
				Vector3 At(Animal b) => new Vector3((float)b.X, (float)b.Z, (float)b.Y);
				foreach (Animal b in a) mid += At(b) / a.Length;
				for (int i = 0; i < a.Length; i++)
				{
					Vector3 up = Lie(a[i]) * Vector3.up, p = At(a[i]) - mid; p.y += p.z * Rise;
					Quaternion q = Quaternion.LookRotation(Vector3.ProjectOnPlane(new Vector3((float)Math.Cos(a[i].Heading), 0f, (float)Math.Sin(a[i].Heading)), up), up) * Quaternion.Euler(0f, 0f, -(float)Bank(def, a[i]));
					NearModel m = many.near[i];
					Pose(many, i, p, q, vis);
					if (paused && m.anim != null && m.clip != null && m.anim[m.clip] != null) m.anim[m.clip].speed = 0f;
				}
				Ground(mid.x, mid.z); ground.transform.localPosition = Vector3.down * mid.y;
			}

			void Ground(float x, float z)
			{
				z /= Mathf.Cos(slope * Mathf.Deg2Rad);   // speeds and places count level, as in flight: the way along a slope is longer
				ground.transform.localRotation = Tilt * Quaternion.Euler(90f, 0f, 0f);
				square = Mathf.Pow(10f, Mathf.Round(Mathf.Log10(Mathf.Max(herding ? 1f : (float)def.Length, 0.01f)))) * 0.5f;
				float tile = 10f * square, size = Mathf.Max(40f, 400f * square); ground.transform.localPosition = Vector3.zero; ground.transform.localScale = new Vector3(size, size, 1f);
				soil.mainTextureScale = Vector2.one * (size / tile); soil.mainTextureOffset = new Vector2(Mathf.Repeat((x - size * 0.5f) / tile, 1f), Mathf.Repeat((z - size * 0.5f) / tile, 1f));
			}

			void LateUpdate()
			{
				if (!open || one == null) return;
				if (solo == null) StayPut(one.near[0], vis);
				if (many != null) foreach (NearModel m in many.near) StayPut(m, vis);
				Marks();
			}

			// a disc under each foot that carries weight: green while it stays put on the ground, red while it slides
			void Marks()
			{
				int used = 0; NearModel m = one.near[0]; slide = -1f;
				if (!herding && solo == null && Speed(role) > 0 && m.anim != null && m.clip != null && feet.TryGetValue(m.clip, out List<Foot> f))
				{
					float need = 1f / Mathf.Cos(slope * Mathf.Deg2Rad); float[] down = f.SelectMany(x => x.Pace).Where(s => !float.IsNaN(s)).ToArray();
					if (down.Length > 0) slide = down.Average(s => Mathf.Min(Mathf.Abs(s - need), 1f));
					int k = (int)(Mathf.Repeat(m.anim[m.clip].normalizedTime, 1f) * 32f) % 32;
					Transform[] all = m.go.GetComponentsInChildren<Transform>(); float r = 0.09f * (float)Math.Max(def.Height, 0.3 * def.Length);
					foreach (Foot x in f)
					{
						Transform t = float.IsNaN(x.Pace[k]) ? null : all.FirstOrDefault(b => b.name == x.Name); if (t == null) continue;
						if (marks.Count <= used) marks.Add(Shape(PrimitiveType.Cylinder, green, Vector3.zero, new Vector3(r, 0.01f * r, r), stage));
						GameObject g = marks[used++]; Vector3 p = Quaternion.Inverse(Tilt) * Lowest(t, Tilt * Vector3.up);
						g.SetActive(true); g.transform.localPosition = Tilt * new Vector3(p.x, 0.01f * r, p.z); g.transform.localRotation = Tilt; g.transform.localScale = new Vector3(r, 0.01f * r, r);
						g.GetComponent<MeshRenderer>().sharedMaterial = Mathf.Abs(x.Pace[k] - need) < 0.35f ? green : red;
					}
				}
				for (int i = used; i < marks.Count; i++) marks[i].SetActive(false);
			}

			// is the mouse over the picture, not over the panel, the bar or a list?
			bool OnPicture() => Input.mousePosition.x / ui > Panel && Input.mousePosition.y / ui > 92f && !browsing && !choosing;

			void Look()
			{
				if (OnPicture() && GUIUtility.hotControl == 0)
				{
					if (Input.GetMouseButton(0) || Input.GetMouseButton(1)) { yaw += Input.GetAxis("Mouse X") * 6f; pitch = Mathf.Clamp(pitch - Input.GetAxis("Mouse Y") * 4f, -5f, 85f); }
					zoom = Mathf.Clamp(zoom * Mathf.Pow(0.3f, Input.GetAxis("Mouse ScrollWheel")), 0.25f, 400f);
				}
				float size = 1f; Vector3 at = Vector3.up * 0.5f;
				if (def != null)
				{
					size = herding ? Mathf.Max(8f, (float)def.Stats.Spread * 1.5f) : (float)Math.Max(def.Length, Math.Max(def.Height, def.Width)); at = Vector3.up * (float)def.Height * 0.5f;
					if (side) { at += Beside(vis.levels.Count - 1) * 0.5f; size *= 0.75f * vis.levels.Count; }
				}
				float over = Mathf.Max(pitch, Mathf.Atan(Rise * Mathf.Cos(yaw * Mathf.Deg2Rad)) * Mathf.Rad2Deg - 5f);   // not inside the hill
				Quaternion q = Quaternion.Euler(over, yaw + 180f, 0f); float d = size * 1.9f * zoom, x = Panel * ui / Screen.width;
				cam.rect = new Rect(x, 0f, 1f - x, 1f);
				cam.transform.position = at - q * Vector3.forward * d; cam.transform.rotation = q;
				cam.nearClipPlane = d * 0.02f; cam.farClipPlane = d * 4f + 400f;
			}

			// ---- numbers and words in the node ----

			static string N(float v) => v.ToString(Mathf.Abs(v) < 1f ? "0.####" : "0.###", CultureInfo.InvariantCulture);
			static float F(ConfigNode n, string k, float other) => float.TryParse(n.GetValue(k), NumberStyles.Float, CultureInfo.InvariantCulture, out float v) ? v : other;

			// a slider; log: for a wide range. True when moved
			static bool Slide(string label, ref float v, float lo, float hi, string unit = "", bool log = false, bool whole = false)
			{
				GUILayout.BeginHorizontal();
				GUILayout.Label(label, GUILayout.Width(135));
				bool was = GUI.changed; GUI.changed = false; float at = Mathf.Clamp(v, lo, hi);
				float s = log ? Mathf.Exp(GUILayout.HorizontalSlider(Mathf.Log(at), Mathf.Log(lo), Mathf.Log(hi), GUILayout.Width(150))) : GUILayout.HorizontalSlider(at, lo, hi, GUILayout.Width(150));
				bool moved = GUI.changed; GUI.changed |= was;
				if (moved) v = whole ? Mathf.Round(s) : float.Parse(s.ToString("G3", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
				GUILayout.Label((whole ? v.ToString("0") : Mathf.Abs(v) >= 100f ? v.ToString("#,0") : v.ToString("G3")) + unit);
				GUILayout.EndHorizontal();
				return moved;
			}

			static bool Slide(string label, ConfigNode n, string k, float other, float lo, float hi, string unit = "", bool log = false, bool whole = false)
			{
				float v = F(n, k, other);
				if (!Slide(label, ref v, lo, hi, unit, log, whole)) return false;
				n.SetValue(k, N(v), true); return true;
			}

			static void Choice(string label, ConfigNode n, string k, string other, params string[] options)
			{
				string v = n.GetValue(k) ?? other;
				GUILayout.BeginHorizontal(); GUILayout.Label(label, GUILayout.Width(80));
				foreach (string o in options) if (GUILayout.Toggle(v == o, o, GUI.skin.button) && v != o) n.SetValue(k, o, true);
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
					if (!InputLockManager.IsLocked(ControlTypes.MAIN_MENU) && GUI.Button(new Rect(w - 190f, h * 0.45f, 180f, 44f), "Creature editor")) next = Open;
					return;
				}
				if (small == null) { small = new GUIStyle(GUI.skin.label) { fontSize = 12, wordWrap = true }; head = new GUIStyle(GUI.skin.label) { fontStyle = FontStyle.Bold, fontSize = 16 }; warn = new GUIStyle(small); warn.normal.textColor = new Color(1f, 0.75f, 0.3f); }
				Event e = Event.current; typing = GUIUtility.keyboardControl != 0;
				if (typing && (e.type == EventType.KeyDown && (e.keyCode == KeyCode.Return || e.keyCode == KeyCode.Escape) || e.type == EventType.MouseDown && OnPicture())) GUIUtility.keyboardControl = 0;
				try
				{
					Side(h);
					if (one != null) { Bar(new Rect(Panel + 10f, h - 88f, w - Panel - 20f, 82f)); Caption(w); }
					if (browsing) Browser(h); else if (choosing) Mine(h);
				}
				catch (ArgumentException) when (e.type != EventType.Layout && e.type != EventType.Repaint) { GUIUtility.ExitGUI(); }   // a click added a control in the middle of drawing: it is laid out from the next pass on
			}

			void Side(float h)
			{
				GUILayout.BeginArea(new Rect(0f, 0f, Panel, h), GUI.skin.box);
				GUILayout.BeginHorizontal();
				GUILayout.Label("Creature editor", head); GUILayout.FlexibleSpace();
				GUI.enabled = undo.Count > 0; if (GUILayout.Button("Undo")) next = Undo; GUI.enabled = true;
				if (GUILayout.Button("Close")) next = Close;
				GUILayout.EndHorizontal();
				GUILayout.BeginHorizontal();
				if (GUILayout.Button("Open a model file...")) next = () => { List(dir ?? Downloads()); browsing = true; choosing = false; };
				if (GUILayout.Button("My creatures...")) next = () => { choosing = true; browsing = false; };
				GUILayout.EndHorizontal();
				if (node != null) { int t = GUILayout.SelectionGrid(tab, tabs, 3); if (t != tab) next = () => { tab = t; cutting = false; scroll = Vector2.zero; }; }
				scroll = GUILayout.BeginScrollView(scroll);
				if (node == null)
				{
					GUILayout.Label("Open a .glb file, the format Sketchfab and Blender export (glTF Binary). Take an animated model, with a walk if it is to walk.\n\nThe rest is done here: which animation is which, its size, its levels of detail, how it behaves and where it lives.");
					GUILayout.Space(12); PackPart();
				}
				else switch (tab) { case 0: ModelTab(); break; case 1: ClipsTab(); break; case 2: DetailTab(); break; case 3: BehaviourTab(); break; case 4: HomeTab(); break; default: SaveTab(); break; }
				GUILayout.EndScrollView();
				if (node != null) foreach (string w in warnings) GUILayout.Label(w, warn);
				if (status.Length > 0) GUILayout.Label(status, warn);
				GUILayout.EndArea();
			}

			void ModelTab()
			{
				ConfigNode m = node.GetNode("MODEL"); float length = Length;
				Field("Name", "title");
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
				GUILayout.Space(6); GUILayout.Label("Tint");
				double[] t3 = Catalogue.Vec(m.GetValue("tint")); if (t3 == null || t3.Length != 3) t3 = new[] { 1.0, 1.0, 1.0 };
				for (int i = 0; i < 3; i++) { float v = (float)t3[i]; if (Slide(new[] { "Red", "Green", "Blue" }[i], ref v, 0f, 1.5f)) { t3[i] = v; m.SetValue("tint", string.Join(", ", t3.Select(x => N((float)x)).ToArray()), true); } }
				if (model == null || model.Parts.Count < 2) return;
				GUILayout.Space(6); GUILayout.Label("Parts shown (switch off a backdrop or a stand)");
				foreach (string p in model.Parts) Tick(m, "hide", p, p, false);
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
				GUILayout.Label("Pick what the animal does, then press the button beside the clip that shows it.", small);
				foreach (string r in Acts())
				{
					string c = a.GetValue(r);
					GUILayout.BeginHorizontal();
					if (GUILayout.Toggle(picking == r, means[r], GUI.skin.button, GUILayout.Width(120)) && picking != r) next = () => { picking = r; Show(r); };
					GUILayout.Label(c ?? (without.TryGetValue(r, out string x) ? x : "none: it stands"), c == null && (r == "walk" && node.GetValue("flight") != "always" || r == "swim" || r == "fly") ? warn : small);
					GUILayout.FlexibleSpace(); if (c != null && GUILayout.Button("x", GUILayout.Width(26))) next = () => a.RemoveValue(r);
					GUILayout.EndHorizontal();
				}
				GUILayout.Space(6); GUILayout.Label("The model's clips (press one to see it)");
				if (model == null) return;
				ConfigNode[] cuts = m.GetNodes("CLIP");
				foreach (string c in model.Clips)
				{
					GUILayout.BeginHorizontal();
					if (GUILayout.Toggle(solo == c, c, GUI.skin.button, GUILayout.Width(215)) && solo != c) next = () => { Show("idle"); solo = c; soloAt = 0f; side = cutting = false; };
					GUILayout.Label(Long(c).ToString("0.0") + " s", small, GUILayout.Width(40));
					if (GUILayout.Button(means[picking])) next = () => { a.SetValue(picking, c, true); Show(picking); };
					ConfigNode made = cuts.FirstOrDefault(q => q.GetValue("name") == c);
					if (made != null && GUILayout.Button("x", GUILayout.Width(26))) next = () => { m.RemoveNode(made); foreach (string r in Creator.Roles) if (a.GetValue(r) == c) a.RemoveValue(r); Show("idle"); };
					GUILayout.EndHorizontal();
				}
				if (solo != null && !cutting && Slide("Moment", ref soloAt, 0f, Long(solo), " s")) paused = true;
				if (solo != null && !cuts.Any(q => q.GetValue("name") == solo))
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

			void DetailTab()
			{
				ConfigNode m = node.GetNode("MODEL"); double[] s = Catalogue.Vec(m.GetValue("lods"));
				GUILayout.Label("The further away the animal is, the fewer triangles and animation frames it is drawn with. That keeps herds cheap.", small);
				if (GUILayout.Button("Make the levels automatically", GUILayout.Height(34))) next = () => { m.SetValue("lods", Levels, true); Show(role); side = true; };
				if (s != null)
				{
					for (int i = 0; i < s.Length; i++)
					{
						float v = (float)s[i] * 100f;
						if (!Slide("Level " + (i + 1), ref v, 1f, 95f, " %", true)) continue;
						s[i] = v / 100.0; for (int k = i - 1; k >= 0; k--) s[k] = Math.Max(s[k], s[k + 1]); for (int k = i + 1; k < s.Length; k++) s[k] = Math.Min(s[k], s[k - 1]);
						m.SetValue("lods", string.Join(", ", s.Select(x => N((float)x)).ToArray()), true);
					}
					if (GUILayout.Button("No levels: always the full model")) next = () => { m.RemoveValue("lods"); side = false; };
				}
				if (vis == null) return;
				GUILayout.Space(6);
				string[] when = { "close up", "below 25 % of the picture's height", "below 8 %", "below 2.5 %" };
				for (int l = 0; l < vis.levels.Count; l++)
				{
					int frames = vis.walk != null && vis.levels[l].flips.TryGetValue(vis.walk, out Flip f) ? f.frames.Length : 0;
					GUILayout.Label(Level(l) + ": " + Triangles(l) + ", " + (l == 0 ? "every frame" : frames > 0 ? frames + " frames a step" : "still") + "; " + when[l], small);
				}
				if (model.Triangles > 60000) GUILayout.Label("A heavy model: it adds a few seconds to loading the first flight.", warn);
				if (vis.levels.Count > 1) { bool row = GUILayout.Toggle(side, " Show the levels side by side"); if (row != side) next = () => { Show(role); side = row; }; }
				GUILayout.Label("Or zoom out with the mouse wheel: the level changes as it will in flight.", small);
			}

			static string Level(int l) => l == 0 ? "Full model" : "Level " + l;
			string Triangles(int l) => (lod != null ? Lods.Triangles(lod[l]) : model.Triangles).ToString("#,0") + " triangles";
			List<CfgNode> Others() => others ?? (others = Nodes("FAUNA_SPECIES"));

			void BehaviourTab()
			{
				Choice("Eats", node, "diet", "grazer", "grazer", "predator");
				bool hunts = node.GetValue("diet") == "predator", air = node.GetValue("medium") == "air", water = node.GetValue("medium") == "water";
				if (hunts)
				{
					GUILayout.Label("Hunts (none ticked: every grazer it can outrun)", small);
					scroll2 = GUILayout.BeginScrollView(scroll2, GUILayout.Height(130));
					foreach (CfgNode n in Others()) if (n.Get("name") != null && n.Get("name") != node.GetValue("name") && n.Get("diet") != "predator") Tick(node, "prey", n.Get("name"), n.Get("title") ?? n.Get("name"), true);
					GUILayout.EndScrollView();
				}
				Choice("Moves", node, "medium", "land", "land", "air", "water");
				if (air) { Choice("Flies", node, "flight", "sometimes", "sometimes", "always"); Slide("Flying speed", node, "flySpeed", 12f, 2f, 60f, " m/s", true); Slide("Slowest", node, "minFlySpeed", 6f, 1f, 60f, " m/s", true); Slide("Flying height", node, "flyHeight", 40f, 5f, 2000f, " m", true); }
				if (water) { Slide("Swimming speed", node, "walkSpeed", 1.4f, 0.1f, 10f, " m/s", true); Slide("Fleeing speed", node, "runSpeed", 10f, 0.2f, 25f, " m/s", true); Slide("Depth", node, "swimDepth", 6f, 1f, 200f, " m", true); }
				Choice("Awake", node, "activity", "day", "day", "night", "always");
				if (Slide("Smallest herd", node, "herdMin", 4f, 1f, 60f, "", true, true)) node.SetValue("herdMax", N(Mathf.Max(F(node, "herdMax", 10f), F(node, "herdMin", 4f))), true);
				if (Slide("Biggest herd", node, "herdMax", 10f, 1f, 60f, "", true, true)) node.SetValue("herdMin", N(Mathf.Min(F(node, "herdMin", 4f), F(node, "herdMax", 10f))), true);
				Slide("Weight", node, "mass", 100f, 0.02f, 50000f, " kg", true);
				Slide("Runs away at", node, "fleeRadius", 120f, 2f, 500f, " m", true);
				Slide("Watchfulness", node, "vigilance", 0.3f, 0f, 1f);
				Slide("Keeps together", node, "cohesion", 0.5f, 0f, 1f);
				Slide("Can sprint for", node, "endurance", 40f, 2f, 300f, " s", true);
				if (hunts) { Slide("Looks for prey in", node, "huntRadius", 250f, 20f, 1000f, " m", true); Slide("Charges from", node, "chaseRadius", 40f, 3f, 200f, " m", true); }
				bool own = node.HasValue("science"), set = GUILayout.Toggle(own, " Set the photo science by hand");
				if (set != own) next = () => { if (set) node.SetValue("science", "6", true); else node.RemoveValue("science"); };
				if (own) Slide("Science", node, "science", 6f, 1f, 60f, "", false, true);
				GUILayout.Space(6); GUILayout.Label("Press \"Herd\" below the picture to watch a group of them live by these settings.", small);
			}

			void HomeTab()
			{
				ConfigNode h = node.GetNode("HABITAT") ?? node.AddNode("HABITAT"); bool water = node.GetValue("medium") == "water";
				GUILayout.Label("Lives in");
				for (int i = 0; i < tags.Length; i += 3)
				{
					GUILayout.BeginHorizontal();
					for (int k = i; k < i + 3 && k < tags.Length; k++) Tick(h, "tags", tags[k], tags[k], true, GUILayout.Width(120));
					GUILayout.EndHorizontal();
				}
				List<string> on = Listed(h, "tags");
				if (water != on.Contains("ocean") && (water || on.Count == 1)) GUILayout.Label(water ? "A swimmer needs ocean." : "Only swimmers live in the ocean.", warn);
				GUILayout.Label(worlds.Length > 0 ? "Found on: " + worlds : "No world here has such a place.", worlds.Length > 0 ? small : warn);
				Slide("Herds per km²", h, "density", 0.1f, 0.005f, 2f, "", true);
				if (!water) { Slide("Not below", h, "minAltitude", 0f, 0f, 6000f, " m"); Slide("Not above", h, "maxAltitude", 6000f, 10f, 6000f, " m"); }
				Slide("Nearest the equator", h, "minLatitude", 0f, 0f, 90f, "°"); Slide("Nearest the poles", h, "maxLatitude", 90f, 0f, 90f, "°");
			}

			void SaveTab()
			{
				Field("Name", "title"); Field("Model by", "author"); Field("Licence", "licence"); Field("From", "source");
				GUILayout.Label("Who made the model, and under which licence? Sketchfab writes both into its files. You can save and share without them; the credits then say \"not given\". Whether you may share a model is up to its licence.", small);
				folder = Creator.Id(Words("Folder", folder, 200f));
				string id = Creator.Id(node.GetValue("title") ?? ""), target = folder + "/" + id + "/" + id + ".glb", to = Path.Combine(GameData, target);
				bool own = string.Equals(node.GetNode("MODEL").GetValue("glb"), target, StringComparison.OrdinalIgnoreCase), there = !own && File.Exists(to), taken = !own && !there && Others().Any(n => string.Equals(n.Get("name"), id, StringComparison.OrdinalIgnoreCase));
				if (taken) GUILayout.Label("There is already a creature called " + id + " in another folder. Give this one another name.", warn);
				if (there && sure != target) { GUILayout.Label("There is already a creature called " + id + " in that folder.", warn); if (GUILayout.Button("Replace it")) next = () => sure = target; }
				GUI.enabled = id.Length > 0 && folder.Length > 0 && !taken && (!there || sure == target);
				if (GUILayout.Button("Save the creature", GUILayout.Height(34))) next = () => Save(target);
				GUI.enabled = true;
				GUILayout.Space(14); PackPart();
			}

			internal bool Save(string target)
			{
				try
				{
					string to = Path.Combine(GameData, target), id = Path.GetFileNameWithoutExtension(target);
					Directory.CreateDirectory(Path.GetDirectoryName(to));
					if (!string.Equals(Path.GetFullPath(file), Path.GetFullPath(to), StringComparison.OrdinalIgnoreCase)) File.Copy(file, to, true);
					node.SetValue("name", id, true); node.GetNode("MODEL").SetValue("glb", target, true);
					var root = new ConfigNode(); root.AddNode(node.CreateCopy());
					if (!root.Save(Path.ChangeExtension(to, ".cfg"), "Made with Kerbin Fauna's creature editor")) throw new IOException("The .cfg file could not be written in GameData/" + folder + ".");
					file = to; edited[id] = node.CreateCopy(); packed.Add(id); others = null; mine = null; done = null; last = null; sure = null;
					// shortcut: the flight after a save loads every creature anew and the old models stay in memory, until someone edits dozens in one sitting
					catalogue = null;
					status = "Saved in GameData/" + folder + "/" + id + ". It lives in your next flight; no restart needed.";
					return true;
				}
				catch (Exception e) { Failed(e); return false; }
			}

			// every creature with a .glb of its own: saved now or installed
			internal List<ConfigNode> Made() => mine ?? (mine = edited.Values.Concat(GameDatabase.Instance.GetConfigNodes("FAUNA_SPECIES").Where(n => !edited.ContainsKey(n.GetValue("name") ?? ""))).Where(n => n.GetNode("MODEL")?.GetValue("glb") != null && File.Exists(Path.Combine(GameData, n.GetNode("MODEL").GetValue("glb")))).ToList());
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
							c.GetNode("MODEL").SetValue("glb", id + "/" + path + ".glb", true);
							z.AddEntry(at + path + ".glb", File.ReadAllBytes(Path.Combine(GameData, n.GetNode("MODEL").GetValue("glb"))));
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
				if (GUILayout.Toggle(herding, "Herd", GUI.skin.button) != herding) next = herding ? (Action)(() => Show(role)) : Gather;
				if (herding && GUILayout.Button("Scare them")) next = Scare;
				GUILayout.EndHorizontal();
				GUILayout.BeginHorizontal();
				if (GUILayout.Button(paused ? "Play" : "Pause", GUILayout.Width(70))) paused = !paused;
				GUILayout.Label("Sun", GUILayout.Width(34)); light = GUILayout.HorizontalSlider(light, -10f, 80f, GUILayout.Width(150));
				if (node.GetValue("medium") != "water") { GUILayout.Label("Slope " + slope.ToString("0") + "°", GUILayout.Width(80)); slope = Mathf.Round(GUILayout.HorizontalSlider(slope, -35f, 35f, GUILayout.Width(150))); }
				if (GUILayout.Button("Centre", GUILayout.Width(70))) { zoom = 1f; yaw = 120f; pitch = 12f; slope = 0f; }
				GUILayout.Label("Drag to look round, wheel to go nearer or further.", small);
				GUILayout.EndHorizontal();
				GUILayout.EndArea();
			}

			// over the picture: how fast, whether the feet hold, which level
			void Caption(float w)
			{
				string s = "Clip \"" + solo + "\"  " + soloAt.ToString("0.0") + " s";
				if (herding) s = "A herd of " + (many?.near.Length ?? 0) + " on flat ground";
				else if (solo == null)
				{
					double v = Speed(role);
					s = means[role] + (v > 0 ? " at " + v.ToString("0.00") + " m/s (" + (v * 3.6).ToString("0.0") + " km/h)" : "");
					if (slide >= 0f) s += "    " + (slide < 0.15f ? "Feet hold" : "Feet slip") + " (" + (slide * 100f).ToString("0") + " % off)" + (slide > 0.4f ? ": wrong clip, or set the speed by hand" : "");
				}
				GUI.Label(new Rect(Panel + 16f, 8f, w - Panel - 30f, 26f), s, head);
				s = "One square: " + square.ToString("0.###") + " m";
				if (!herding && !side) s += ".  " + Level(shown) + ", " + Triangles(shown) + "; it fills " + (share * 100f).ToString("0") + " % of the picture's height";
				GUI.Label(new Rect(Panel + 16f, 34f, w - Panel - 30f, 22f), s, small);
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
				foreach (string f in files) if (GUILayout.Button(Path.GetFileName(f))) next = () => { browsing = false; Import(f); };
				if (files.Length == 0) GUILayout.Label("No .glb file in this folder. On Sketchfab, choose \"glb\" when you download.", small);
				foreach (string d in dirs) if (GUILayout.Button("> " + Path.GetFileName(d), GUI.skin.label)) next = () => List(d);
				GUILayout.EndScrollView(); GUILayout.EndArea();
			}

			void Mine(float h)
			{
				GUILayout.BeginArea(new Rect(Panel + 20f, 60f, 400f, h - 170f), GUI.skin.box);
				GUILayout.BeginHorizontal(); GUILayout.Label("My creatures", head); GUILayout.FlexibleSpace(); if (GUILayout.Button("Cancel", GUILayout.Width(80))) next = () => choosing = false; GUILayout.EndHorizontal();
				scroll2 = GUILayout.BeginScrollView(scroll2);
				foreach (ConfigNode n in Made()) if (GUILayout.Button(Called(n))) next = () => { choosing = false; Edit(n); };
				if (Made().Count == 0) GUILayout.Label("None yet. Creatures you save here show up in this list, and so do animal packs you installed.", small);
				GUILayout.EndScrollView(); GUILayout.EndArea();
			}
		}
	}
}
