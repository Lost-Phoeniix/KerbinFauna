// Game side of Kerbin Fauna: reads the catalogue (Logic/Catalogue.cs), spawns herds in deterministic cells round the active craft
// by biome, runs the ecosystem (Logic/Ecosystem.cs), keeps animals on the ground and draws them: animated models near the
// camera, instanced static meshes further out. Animals are never Parts or Vessels and have no colliders.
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
	[KSPAddon(KSPAddon.Startup.FlightAndKSC, false)]
	public sealed partial class FaunaWorld : MonoBehaviour
	{
		internal static double TestRareChance = -1;   // >= 0: the chance of a rare one in new herds (the test driver, not in releases)
		internal static FaunaWorld Instance;

		// ---- settings (FAUNA_SETTINGS) ----
		internal static double PhotoScience = 1.3;   // settings.cfg: multiplies every species' photo science
		static bool faunaOn = true, shadows = true, hearing = true, birdShadows = true, swarmShadows = true;
		static bool Shadows => shadows && FaunaParams.Shadows();
		// the save's own (FaunaParams.cs); null outside a game. Looked up each time: closing the Difficulty Options in flight swaps in a new set
		static double Detailed => player == null ? 1 : player.detail == FaunaDetail.Low ? 0.5 : player.detail == FaunaDetail.High ? 1.5 : 1;   // the settings page: how many animals, and how many in full detail
		static FaunaParams player { get { try { return HighLogic.CurrentGame?.Parameters?.CustomParams<FaunaParams>(); } catch (ArgumentException) { return null; } } }
		static double cellSize = 1000, spawnRadius = 2500, despawnRadius = 3500, spawnHeight = 5000, highRadius = 4000, nearRange = 150, vesselFleeSpeed = 3, densityScale = 1;
		const double TurnStepRate = 0.15;   // rad/s: a standing animal turning faster than this steps round (walk clip) instead of pivoting still
		static int maxAnimals = 1200, groundSamplesPerFrame = 24, drawLayer = 15, nearMax = 30;
		// no animals there: the install's word (settings.cfg), or this game's switches for the other worlds
		internal static bool Off(CelestialBody b) => disabledBodies.Contains(b.bodyName) || !FaunaParams.World(b.bodyName);
		static HashSet<string> disabledBodies = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

		// ---- loaded once per game ----
		static Catalogue catalogue;
		static Dictionary<SpeciesDef, Visual> visuals;
		static readonly Dictionary<string, AssetBundle> bundles = new Dictionary<string, AssetBundle>(StringComparer.OrdinalIgnoreCase);

		internal sealed class DrawPart { public Mesh mesh; public Material[] mats; public Matrix4x4 local; public bool instanced; }

		sealed class Visual
		{
			public GameObject prefab;   // null: no animated near tier
			public bool bitten;   // a plant whose materials can show it bitten off (FaunaWorld.Plants.cs)
			public readonly List<Level> levels = new List<Level> { new Level() };   // of detail: the model itself, then MODEL lods
			public List<DrawPart> parts => levels[0].parts;
			public List<Drawn> draw => levels[0].draw;
			public Dictionary<string, Flip> flips => levels[0].flips;   // far tier: gait clips baked into frames
			// the level of detail for this size on screen that has the clip: a coarser one if it must, else a finer
			public Level Far(int level, string clip)
			{
				for (int k = level; k < levels.Count; k++) if (levels[k].flips.ContainsKey(clip)) return levels[k];
				for (int k = level - 1; k >= 0; k--) if (levels[k].flips.ContainsKey(clip)) return levels[k];
				return null;
			}
			public Matrix4x4 fix = Matrix4x4.identity;   // model space -> animal space (feet at 0, +Z forward), incl. scale/rotation
			public string idle, walk, run, graze, rest, alert, eat, fly, glide, takeoff, land, swim, stalk, die;
			public double walkClipSpeed = 1.3, runClipSpeed = 10, runPlay = 1;   // runPlay: how much faster (under 1: slower) than made the run clip plays at a full run
			public float flapPlay = 1f;   // the fly clip's playback speed: its cycle at the species' own wingbeat (Herd.Wingbeat)
			public float standPhase;   // no idle clip: where in the walk cycle a standing animal holds still (StandPhase)
			public float restHold = -1f;   // a rest clip that lies down: where (normalized) it is lowest; played to there and held. -1: a calm loop
			public readonly Dictionary<string, KeyValuePair<string, Vector3>> rootMotion = new Dictionary<string, KeyValuePair<string, Vector3>>();   // clip -> (bone, travel per cycle)
			public readonly Dictionary<string, float[]> steps = new Dictionary<string, float[]>();   // clip -> when its feet come down (FaunaWorld.Sound.cs)
			public readonly Stack<NearModel> pool = new Stack<NearModel>();
			public GlbModel glb;   // read for this one alone
			public string[] look;   // neck and head bones (FaunaWorld.Look.cs), or null
			public string[] feet;   // the foot bones, found or named (MODEL feet)
			public readonly Dictionary<string, Vector2> lift = new Dictionary<string, Vector2>();   // clip -> how far the animal is raised (or lowered, m) and tilted (degrees, nose down) in it so that its feet are on the ground
			public SwarmModel swarm; public string noSwarm;   // made for it at load (MODEL flock or school without meshes in a bundle); why it has none
		}

		internal struct Drawn { public Matrix4x4 at, was; public Vector4 tint, pose, poseWas; public bool moved; }   // a far animal this frame, with its colour (Logic/Variety.cs)

		internal sealed class Level
		{
			public Mesh[] meshes;   // for an animated model (Lods.Apply); null: the prefab's own
			public List<DrawPart> parts = new List<DrawPart>();   // the idle pose
			public readonly List<Drawn> draw = new List<Drawn>();
			public readonly Dictionary<string, Flip> flips = new Dictionary<string, Flip>();
			public Texture2D poses; public Vector4 poseSize;   // all its clips (FaunaWorld.Poses.cs); null: a model of another shader, with meshes for them (flips)
		}

		// a looping clip baked into a few meshes over its cycle: far animals walk and run too, drawn instanced like the idle pose
		internal sealed class Flip
		{
			public float length;
			public List<DrawPart>[] frames;
			public List<Drawn>[] draw;
			public int row, count;   // in Level.poses instead
		}

		internal sealed class NearModel { public GameObject go; public Animation anim; public string clip, beatClip; public float beat; public Dictionary<string, Transform> rootBones; public Transform[] look; public Quaternion[] lookWas, lookSet; public float turn, turnPace; public Vector3 headWas; public bool seen = true; public int level; public Vector2 lift; public float liftPace; }

		internal sealed class LiveHerd
		{
			public SpeciesDef sp;
			public CelestialBody body;
			public string key;
			public double lat0, lon0;
			public Ecosystem.Member member;
			public double[] ground, sampledX, sampledY, slopeX, slopeY, sampledT;   // drawn ground height at the sampled spot, and its slope (m/m east, north)
			public bool scared;   // for its sounds
			public float[] shownAlt, lift;   // lift: m it stands up on low rocks
			public NearModel[] near;
			public float[] phase;   // where each far animal is in its gait cycle (0..1)
			public Doing[] doing;
			public LiveHerd eater; public int patch;   // a stand of plants (FaunaWorld.Plants.cs): the herd that feeds on it, and on which of its patches
			public Trails trails;       // it walks trails from its nest
			public double[] trackAlt; public int trackNext;   // the ground under them
			public Vector4[] tint;      // each animal's colour (Logic/Variety.cs)
			public float[] size;        // and its size against its kind's (1: none, GPU swarms)
			public int rare = -1;       // the one in its species' rare colouring, or -1
			public float grow = 1;      // 0..1: a herd made far off grows in over a few seconds (no pop at the spawn radius)
			public FishSchool school;   // a swimmer with MODEL school = N: drawn as this GPU school; the herd stays for the ecology
			public BirdFlock flock;     // a flier with MODEL flock = N: drawn as this GPU flock; the herd stays for the ecology
			public FaunaBehaviour behaviour; public FaunaHerd view;   // its own behaviour (a pack's code, FaunaWorld.Craft.cs), or null
			public double floor = double.NaN;   // in a layer of air: the height (m above sea level) it flies over, as if that were its ground
			public IEnumerator<Post> postsComing; public List<Post> posts;   // the look-up's first half, some of it each frame
			public System.Threading.Tasks.Task<Obstacles> postsSorting;   // the look-up's second half, off the main thread
			public float postsTime = float.NegativeInfinity; public double postsX, postsY;   // when and where its trees and rocks were last looked up (Obstruct)
			public Herd herd => member?.Herd;   // null: a migrating flock, which is no herd
			public float beat = 1;      // its wingbeat against that on Kerbin (Herd.Wingbeat: with the root of g, against the air's density)
			public Nest[] nests;        // MODEL nest = N: each of the herd is a nest of tiny animals (FaunaWorld.Nest.cs)
			public bool Rooted => colony != null || bloom > 0f || nests != null || sp.Plant;   // it stays where it is; what is seen of it isn't the herd's animals
			public Colony colony;       // worms on the sea floor with MODEL colony = N (FaunaWorld.Colony.cs)
			public float bloom;         // glow algae: the bloom's radius (m, FaunaWorld.Glow.cs)
			public double over = double.PositiveInfinity;   // and when it ends (ut)
			public List<float[]> surf = new List<float[]>();   // places along its shore where the breakers glow (m), for photos
			public GlowSea sea; public float[] shoreBed, shoreLast; public int shoreAt; public float shoreNext; public Vector2 shoreEye; public System.Threading.Tasks.Task<float[]> shoreJob;   // its drawn water, and the shore being read for it
			public bool[] wet;          // an animal of land and water: in it
			public bool dusty;          // runners raise dust here (FaunaWorld.Dust.cs)
			public string with;         // a side group: the herd it belongs to (it goes when that goes)
			public int[] keep;          // the last frame each was among the nearest (UpdateNear)
		}

		// where a herd's animals stand in the world, without a sine for each: the body's middle, up, east and north at the herd's spot.
		// Right to r³/R² (3 mm 1 km out on Kerbin); further out than a centimetre's worth: the exact way
		struct Axes
		{
			Vector3d o, up, east, north; double R, tan, far;
			public Axes(LiveHerd h)
			{
				o = h.body.position; R = h.body.Radius; up = (HerdWorld(h, 0, 0) - o).normalized; tan = Math.Tan(h.lat0 * Math.PI / 180);
				east = (HerdWorld(h, 10, 0) - HerdWorld(h, -10, 0)).normalized; north = Vector3d.Cross(up, east); if (Vector3d.Dot(north, HerdWorld(h, 0, 10) - HerdWorld(h, 0, -10)) < 0) north = -north;
				far = Math.Pow(0.01 * R * R / (1 + tan * tan), 1 / 3.0);
			}
			public Vector3d At(LiveHerd h, int i)
			{
				double x = h.herd.A[i].X, y = h.herd.A[i].Y;
				if (x * x + y * y > far * far) return AnimalWorld(h, i);
				x /= R; y /= R;
				return o + (R + Altitude(h, i)) * (up * (1 - (x * x + y * y) / 2) + east * (x * (1 - y * tan)) + north * (y + x * x * tan / 2));
			}
			internal static double Check(LiveHerd h) { var a = new Axes(h); double w = 0; for (int i = 0; i < h.herd.A.Length; i++) w = Math.Max(w, (a.At(h, i) - AnimalWorld(h, i)).magnitude); return w; }   // for the in-game test: m off the exact way
		}

		readonly Ecosystem eco = new Ecosystem();
		readonly List<LiveHerd> herds = new List<LiveHerd>();
		readonly Dictionary<string, LiveHerd> live = new Dictionary<string, LiveHerd>();
		readonly HashSet<string> empty = new HashSet<string>();
		readonly Dictionary<string, int> waiting = new Dictionary<string, int>();   // cells with a herd (this many) but no room for it: biome, slope and sea worked out again each second cost 9 ms
		static readonly Matrix4x4[] batch = new Matrix4x4[1023];
		readonly Plane[] frustum = new Plane[6];
		readonly List<KeyValuePair<double, KeyValuePair<LiveHerd, int>>> nearCandidates = new List<KeyValuePair<double, KeyValuePair<LiveHerd, int>>>();
		CelestialBody frameBody;
		float bodySince, unloadedAt;   // when the craft came into this world's sphere, when models were last freed
		readonly HashSet<string> ahead = new HashSet<string>();
		double refLat, refLon;
		float cellTimer, slowTimer;
		int cursorHerd, cursorAnimal;

		void Start()
		{
			Instance = this;
			if (catalogue == null) LoadAll();
			// not measured yet (a new creature, a changed model): seconds each, so now, behind KSP's loading screen; the rest in the background
			foreach (SpeciesDef s in catalogue.Species) if (!visuals.ContainsKey(s) && !Warm(s)) Vis(s);
			StartCoroutine(Loader());
			StartCoroutine(Graze());
			KerbNetMarks();
			eco.Killed = OnKilled;
			eco.ConfirmCatch = ConfirmCatch;
		}

		// a one of a kind is an anomaly on KerbNet, as KSP's easter eggs: a "?" at its spot, seen by the same chance per part and day
		static readonly List<PQSSurfaceObject> marks = new List<PQSSurfaceObject>();
		void KerbNetMarks()
		{
			foreach (CelestialBody b in FlightGlobals.Bodies) if (b.pqsSurfaceObjects != null) b.pqsSurfaceObjects = b.pqsSurfaceObjects.Where(o => !marks.Contains(o)).ToArray();
			foreach (PQSSurfaceObject o in marks) if (o != null) Destroy(o.gameObject);
			marks.Clear();
			if (!faunaOn || player != null && !player.enabled) return;
			foreach (SpeciesDef s in catalogue.Species.Where(s => s.Unique))
				foreach (Habitat h in s.Habitats)
				{
					CelestialBody b = FlightGlobals.Bodies.Find(o => string.Equals(o.bodyName, h.Body, StringComparison.OrdinalIgnoreCase));
					if (b == null || Off(b)) continue;
					double alt = b.TerrainAltitude(h.Spot[0], h.Spot[1], true);
					if (!Stands(b, s, alt)) continue;   // it can't live there: no false trail
					var go = new GameObject("KerbinFauna " + s.Name);   // KerbNet's dice go by the name
					go.transform.parent = b.bodyTransform;   // not under its PQS, which would run it as a terrain mod
					go.transform.position = b.GetWorldSurfacePosition(h.Spot[0], h.Spot[1], Math.Max(alt, 0));
					marks.Add(go.AddComponent<PQSSurfaceObject>());
					b.pqsSurfaceObjects = (b.pqsSurfaceObjects ?? new PQSSurfaceObject[0]).Concat(new[] { marks[marks.Count - 1] }).ToArray();
				}
		}

		void OnDestroy()
		{
			if (Instance == this) Instance = null;
			Motion(null); EndGrass(); SkyLight(false);
			foreach (LiveHerd h in herds) { EndBehaviour(h); ReleaseNear(h); DropNests(h); h.school?.Dispose(); h.flock?.Dispose(); h.sea?.Dispose(); }
			ForgetSwarms();
			foreach (Voice v in voices) if (v != null && v.src != null) Destroy(v.src.gameObject);
			foreach (Visual v in visuals.Values) while (v.pool.Count > 0) { NearModel m = v.pool.Pop(); if (m.go != null) Destroy(m.go); }
		}

		// ---- loading: settings, catalogue, models ----

		static FaunaWorld() { Habitat.HeightOf = AirHeight; }

		// where a body's air has this pressure (kPa): pressure only falls with height, so halving the air's depth 40 times finds it to the millimetre
		internal static double AirHeight(string body, double kPa)
		{
			CelestialBody b = FlightGlobals.GetBodyByName(body);
			if (b == null || !b.atmosphere) return double.NaN;
			double lo = 0, hi = b.atmosphereDepth;
			if (kPa >= b.GetPressure(0)) return 0;
			if (kPa <= b.GetPressure(hi)) return hi;
			for (int k = 0; k < 40; k++) { double mid = (lo + hi) / 2; if (b.GetPressure(mid) > kPa) lo = mid; else hi = mid; }
			return (lo + hi) / 2;
		}

		static void LoadAll()
		{
			var disabledSpecies = new List<string>();
			foreach (ConfigNode n in GameDatabase.Instance.GetConfigNodes("FAUNA_SETTINGS"))
			{
				B(n, "enabled", ref faunaOn); B(n, "shadows", ref shadows); B(n, "hearing", ref hearing);
				B(n, "birdShadows", ref birdShadows); B(n, "swarmShadows", ref swarmShadows);
				D(n, "cellSize", ref cellSize); D(n, "spawnRadius", ref spawnRadius); D(n, "despawnRadius", ref despawnRadius); D(n, "spawnHeight", ref spawnHeight); D(n, "highRadius", ref highRadius);
				D(n, "nearRange", ref nearRange); D(n, "vesselFleeSpeed", ref vesselFleeSpeed); D(n, "densityScale", ref densityScale); D(n, "photoScience", ref PhotoScience);
				D(n, "huntScience", ref Photo.MomentScience[1]); D(n, "killScience", ref Photo.MomentScience[2]); D(n, "roostScience", ref Photo.MomentScience[3]);
				D(n, "stampedeScience", ref Photo.MomentScience[4]); D(n, "migrationScience", ref Photo.MomentScience[5]); D(n, "rareScience", ref Photo.MomentScience[6]); D(n, "onlyOneScience", ref Photo.MomentScience[7]); D(n, "duelScience", ref Photo.MomentScience[8]); D(n, "mobbingScience", ref Photo.MomentScience[9]);
				I(n, "maxAnimals", ref maxAnimals); I(n, "groundSamplesPerFrame", ref groundSamplesPerFrame); I(n, "drawLayer", ref drawLayer); I(n, "nearMax", ref nearMax);
				if (n.GetNode("DUST") is ConfigNode du) foreach (ConfigNode.Value c in du.values) if (Catalogue.Vec(c.value) is double[] rgb && rgb.Length == 3) dustColour[c.name] = new Color((float)rgb[0], (float)rgb[1], (float)rgb[2]);
				foreach (string s in (n.GetValue("disabledSpecies") ?? "").Split(',')) if (s.Trim().Length > 0) disabledSpecies.Add(s.Trim());
				foreach (string s in (n.GetValue("disabledBodies") ?? "").Split(',')) if (s.Trim().Length > 0) disabledBodies.Add(s.Trim());
			}
			catalogue = new Catalogue();
			catalogue.Load(Nodes("FAUNA_SPECIES"), Nodes("FAUNA_BIOMES"), disabledSpecies);
			foreach (string w in catalogue.Warnings) Debug.LogWarning("[KerbinFauna] " + w);
			if (visuals != null) foreach (Visual v in visuals.Values) Free(v);
			visuals = new Dictionary<SpeciesDef, Visual>(); queue.Clear(); loadClock = null;
			MeasuredStart();   // the models: loaded when needed (Vis), in flight a few a frame in the background (Loader)
			var lines = new List<string>();
			foreach (CelestialBody b in FlightGlobals.Bodies)
			{
				var here = new List<string>();
				foreach (SpeciesDef s in catalogue.Species) if (catalogue.CanLiveOn(s, b.bodyName)) here.Add(s.Name);
				if (here.Count == 0) continue;
				lines.Add(b.bodyName + ": " + string.Join(", ", here.ToArray()));
				foreach (string p in catalogue.HuntersWithoutPrey(b.bodyName)) Debug.LogWarning("[KerbinFauna] " + p + " hunts on " + b.bodyName + ", but nothing it eats lives there");
				if (b.BiomeMap != null && b.hasSolidSurface)
				{
					List<string> none = catalogue.EmptyBiomes(b.bodyName, b.BiomeMap.Attributes.Select(a => a.name).Distinct());
					if (none.Count > 0) Debug.Log("[KerbinFauna] no animals live in these biomes of " + b.bodyName + ": " + string.Join(", ", none.ToArray()));
				}
			}
			Debug.Log("[KerbinFauna] " + catalogue.Species.Count + " species. " + (lines.Count > 0 ? string.Join("; ", lines.ToArray()) : "No body has fauna (no FAUNA_BIOMES map or explicit HABITAT body matches)."));
		}

		// what was made for a model at load goes when all are loaded anew (over 200 MB each time); what its bundle or part model owns stays
		static void Free(Visual v)
		{
			while (v.pool.Count > 0) { NearModel m = v.pool.Pop(); if (m.go != null) Destroy(m.go); }
			foreach (DrawPart p in v.parts) foreach (Material mt in p.mats) Destroy(mt);
			if (v.prefab == null) return;   // the capsule is Unity's
			var made = new HashSet<Mesh>();
			foreach (Level l in v.levels)
			{
				foreach (DrawPart p in l.parts) made.Add(p.mesh);
				foreach (Flip f in l.flips.Values) if (f.frames != null) foreach (List<DrawPart> frame in f.frames) foreach (DrawPart p in frame) made.Add(p.mesh);
				if (l.poses != null) Destroy(l.poses);
				if (l != v.levels[0] && l.meshes != null) made.UnionWith(l.meshes);
			}
			foreach (MeshFilter f in v.prefab.GetComponentsInChildren<MeshFilter>(true)) made.Remove(f.sharedMesh);
			foreach (Mesh m in made) if (m != null) Destroy(m);
			v.swarm?.Dispose(); v.glb?.Dispose();
		}

		internal static readonly Dictionary<string, ConfigNode> edited = new Dictionary<string, ConfigNode>(StringComparer.OrdinalIgnoreCase);   // saved in the creature editor since KSP read its files
		internal static readonly HashSet<string> gone = new HashSet<string>(StringComparer.OrdinalIgnoreCase);   // deleted in the editor since then
		internal static readonly Dictionary<string, ConfigNode> places = new Dictionary<string, ConfigNode>();   // FAUNA_BIOMES by body, saved in the editor since KSP read its files
		static List<CfgNode> Nodes(string name)
		{
			var r = new List<CfgNode>();
			foreach (UrlDir.UrlConfig u in GameDatabase.Instance.GetConfigs(name)) if (name != "FAUNA_SPECIES" || !edited.ContainsKey(u.config.GetValue("name") ?? "") && !gone.Contains(u.config.GetValue("name") ?? "")) r.Add(Copy(u.config, u.url));
			foreach (ConfigNode n in (name == "FAUNA_SPECIES" ? edited : name == "FAUNA_BIOMES" ? places : new Dictionary<string, ConfigNode>()).Values) r.Add(Copy(n, "creature editor"));   // later ones win
			return r;
		}

		static CfgNode Copy(ConfigNode n, string source)
		{
			var c = new CfgNode { Name = n.name, Source = source };
			foreach (ConfigNode.Value v in n.values) c.Values.Add(new KeyValuePair<string, string>(v.name, v.value));
			foreach (ConfigNode sub in n.nodes) c.Nodes.Add(Copy(sub, source));
			return c;
		}

		// given, lod: the creature editor's own copy of the model and its levels of detail
		static Visual LoadVisual(SpeciesDef s, GameObject given = null, Mesh[][] lod = null)
		{
			var v = new Visual();
			CfgNode m = s.Model;
			GameObject prefab = given;
			var clock = System.Diagnostics.Stopwatch.StartNew(); var took = new List<string>();
			void Lap(string what) { took.Add(what + " " + clock.ElapsedMilliseconds); clock.Reset(); clock.Start(); }   // the load's parts in ms, logged when it is slow
			if (m != null && prefab == null)
			{
				try
				{
					string mu = m.Get("mu"), bundlePath = m.Get("bundle"), asset = m.Get("asset"), glb = m.Get("glb");
					if (!string.IsNullOrEmpty(glb)) 
					{
						GlbModel g = Glb(m, Path.Combine(KSPUtil.ApplicationRootPath, "GameData/" + glb), false);
						foreach (string n in g.Notes) Debug.Log("[KerbinFauna] " + s.Name + ": " + n);
						prefab = g.Prefab; v.glb = g;
					}
					else if (!string.IsNullOrEmpty(mu)) prefab = GameDatabase.Instance.GetModelPrefab(mu);
					else if (!string.IsNullOrEmpty(bundlePath) && !string.IsNullOrEmpty(asset))
					{
						AssetBundle ab = Bundle(bundlePath);
						if (ab != null) prefab = ab.LoadAsset<GameObject>(asset);
					}
					if (prefab == null && (mu != null || asset != null)) Debug.LogWarning("[KerbinFauna] " + s.Name + ": model not found (" + (mu ?? bundlePath + ":" + asset) + "), using a placeholder");
				}
				catch (Exception e) { Debug.LogWarning("[KerbinFauna] " + s.Name + ": model failed to load: " + e.Message); prefab = null; }
			}
			if (prefab != null)
			{
				// Unity's Standard ignores KSP's underwater fog: other creators' Standard materials get the creature shader (same
				// lighting and property names; a normal map is not used)
				Shader cs = Creature();
				if (cs != null)
					foreach (Renderer r in prefab.GetComponentsInChildren<Renderer>(true))
						foreach (Material mt in r.sharedMaterials)
							if (mt != null && mt.shader != null && (mt.shader.name == "Standard" || Unity6 && mt.shader.name == cs.name)) mt.shader = cs;
				float scale = 1f;
				if (m.Get("scale") != null) float.TryParse(m.Get("scale"), NumberStyles.Float, CultureInfo.InvariantCulture, out scale);
				double[] rot = Catalogue.Vec(m.Get("rotation"));
				Quaternion q = rot != null && rot.Length == 3 ? Quaternion.Euler((float)rot[0], (float)rot[1], (float)rot[2]) : Quaternion.identity;
				double[] off = Catalogue.Vec(m.Get("offset"));
				Vector3 stand = off != null && off.Length == 3 ? new Vector3((float)off[0], (float)off[1], (float)off[2]) : Vector3.zero;
				v.fix = Matrix4x4.TRS(stand, q, Vector3.one * scale);
				v.prefab = prefab; v.look = LookBones(prefab, m.Get("headBone"));
				CfgNode a = m.Nodes.Find(n => n.Name == "ANIMATION");
				// the looping parts loop whatever their clips are called and however they were imported (a creator's "Walk" or
				// "IddleBreathing" came in as play-once and froze after one cycle: import test 2026-12-08)
				Animation pfa = prefab.GetComponentInChildren<Animation>(true);
				if (pfa != null)
					foreach (string role in new[] { "idle", "walk", "run", "graze", "eat", "rest", "alert", "stalk", "swim", "fly", "glide" })
					{
						AnimationClip c = pfa.GetClip(a?.Get(role) ?? role);
						if (c != null) c.wrapMode = WrapMode.Loop;
					}
				Lap("model");
				GameObject probe = Instantiate(prefab);
				Animation pa = probe.GetComponentInChildren<Animation>();
				AnimationState idleSt = pa == null ? null : pa[a?.Get("idle") ?? "idle"], walkSt = pa == null ? null : pa[a?.Get("walk") ?? "walk"];
				AnimationState st = idleSt ?? walkSt ?? (pa == null ? null : pa[a?.Get("swim") ?? "swim"]);
				// no idle: a standing animal holds the walk where its feet are most level (not mid-stride with a hoof up)
				if (idleSt == null && walkSt != null && s.Stats.Medium == Medium.Land) v.standPhase = LegRig.StandPhase(probe, pa, walkSt.name, m.Get("feet"));
				if (st != null) { st.enabled = true; st.weight = 1f; st.normalizedTime = st == walkSt ? v.standPhase : 0f; pa.Sample(); st.enabled = false; }
				v.levels[0].parts = Snapshot(probe, null);
				double[] lods = Catalogue.Vec(m.Get("lods"));
				Mesh[][] meshes = lods == null ? null : lod ?? Lods.Build(prefab, lods);
				if (lods != null && meshes == null) Debug.LogWarning("[KerbinFauna] " + s.Name + ": its meshes can't be read, no levels of detail");
				Lap("lods");
				if (meshes != null)
				{
					v.levels[0].meshes = meshes[0];
					for (int l = 1; l < meshes.Length; l++) { Lods.Apply(probe, meshes[l]); v.levels.Add(new Level { meshes = meshes[l], parts = Snapshot(probe, v.parts) }); }
					Lods.Apply(probe, meshes[0]);
				}
				// no scale given: the model is sized to the config's size (downloads come in centimetres, inches, anything; a hound
				// 2.5 km long in the import test). Within 5x it is left as made: a bird's size is its span, its idle pose folded (2.4x)
				Vector3 ext = Extent(v.parts);
				float made = Mathf.Max(ext.x, ext.y, ext.z), want = (float)Math.Max(s.Width, Math.Max(s.Height, s.Length));
				if (m.Get("scale") == null && made > 0 && want > 0 && (want / made > 5f || made / want > 5f))
				{
					scale = want / made; v.fix = Matrix4x4.TRS(stand, q, Vector3.one * scale);
					Debug.Log("[KerbinFauna] " + s.Name + ": model is " + made.ToString("G3", CultureInfo.InvariantCulture) + " across, size says " + want.ToString("G3", CultureInfo.InvariantCulture) + " m: drawn at scale " + scale.ToString("G3", CultureInfo.InvariantCulture) + " (MODEL scale = ... sets it yourself)");
				}
				if (a != null)
				{
					v.idle = a.Get("idle"); v.walk = a.Get("walk"); v.run = a.Get("run"); v.graze = a.Get("graze"); v.rest = a.Get("rest"); v.alert = a.Get("alert"); v.eat = a.Get("eat");
					v.fly = a.Get("fly"); v.glide = a.Get("glide"); v.takeoff = a.Get("takeoff"); v.land = a.Get("land"); v.swim = a.Get("swim"); v.stalk = a.Get("stalk"); v.die = a.Get("die");
					double.TryParse(a.Get("walkSpeed") ?? "1.3", NumberStyles.Float, CultureInfo.InvariantCulture, out v.walkClipSpeed);
					double.TryParse(a.Get("runSpeed") ?? "10", NumberStyles.Float, CultureInfo.InvariantCulture, out v.runClipSpeed);
				}
				// a flap clip made for another animal plays at this one's wingbeat (size = span, height, length); a .glb's own clip as it was made
				if (m.Get("glb") == null && v.fly != null && pa != null && pa[v.fly] != null && pa[v.fly].length > 0f) v.flapPlay = (float)(Herd.Wingbeat(s.Mass, s.Width) * pa[v.fly].length);
				if (pa != null && v.rest != null && pa[v.rest] != null) { v.restHold = RestHold(probe, pa, v.rest); Debug.Log("[KerbinFauna] " + s.Name + " rest: " + (v.restHold >= 0f ? "lies down, held at " + v.restHold.ToString("F2", CultureInfo.InvariantCulture) : "a calm loop")); }
				Lap("rest");
				string key = given == null ? KeyOf(s, m) : null; gaitNew.Clear();
				if (s.Stats.Medium == Medium.Land && pa != null && ColonySize(s) == 0) Legs(s, v, probe, pa, scale, m, key);
				Lap("legs");
				if (pa != null && s.Stats.Medium != Medium.Water && ColonySize(s) == 0) Stand(v, probe, pa, m.Get("feet"), off != null, key, s.Name + ", " + (m.Get("glb") ?? m.Get("bundle") ?? m.Get("mu")));
				Lap("feet");
				bool posable = !s.Plant && ColonySize(s) == 0 && Posable(v);   // a plant's _Pose holds where it is bitten off
				if (pa != null)
					foreach (Level lv in v.levels) { if (lv.meshes != null) Lods.Apply(probe, lv.meshes); if (posable) BakePoses(s, v, lv, probe, pa); else Bake(s, v, lv, probe, pa); }
				DestroyImmediate(probe);
				Lap("far");
				// a GPU swarm of a model that brings no swarm meshes of its own (flockPixels, schoolPixels): they are made here
				if (SwarmSize(s) > 0 && m.Get("flockPixels") == null && m.Get("schoolPixels") == null)
					try
					{
						v.swarm = s.Stats.Medium == Medium.Water ? SwarmModel.Fish(prefab, v.fix, v.swim) : SwarmModel.Bird(prefab, v.fix, (float)s.Length, v.fly, v.glide, v.idle, v.eat ?? v.graze, v.walk);
						Debug.Log("[KerbinFauna] " + s.Name + ": swarm model of " + string.Join(", ", Array.ConvertAll(v.swarm.Triangles, x => x.ToString())) + " triangles, down to " + string.Join(", ", Array.ConvertAll(v.swarm.Pixels, x => x.ToString("F0", CultureInfo.InvariantCulture))) + " pixels");
					}
					catch (Exception e) { v.noSwarm = e.Message; Debug.LogWarning("[KerbinFauna] " + s.Name + ": drawn as a herd, not as a swarm: " + e.Message); }
				Lap("swarm");
				Debug.Log("[KerbinFauna] " + s.Name + " made in ms: " + string.Join(", ", took.ToArray()));
				if (v.parts.Count > 0) return v;
				Debug.LogWarning("[KerbinFauna] " + s.Name + ": model has no meshes, using a placeholder");
				v.prefab = null;
			}
			// shortcut: placeholder capsule (no animation) until the species has a model
			GameObject cap = GameObject.CreatePrimitive(PrimitiveType.Capsule);
			Mesh mesh = cap.GetComponent<MeshFilter>().sharedMesh;
			Destroy(cap);
			Shader sh = Creature() ?? Shader.Find("Standard");
			var mat = new Material(sh != null ? sh : Shader.Find("KSP/Diffuse"));
			mat.color = ConfigNode.ParseColor(s.Colour);
			v.parts.Add(new DrawPart { mesh = mesh, mats = new[] { mat }, local = Matrix4x4.identity, instanced = sh != null && SystemInfo.supportsInstancing });
			mat.enableInstancing = v.parts[0].instanced;
			v.fix = Matrix4x4.TRS(Vector3.up * (float)s.Height * 0.5f, Quaternion.Euler(90f, 0f, 0f), new Vector3((float)s.Width, (float)s.Length * 0.5f, (float)s.Height));
			return v;
		}

		// each clip stands on its own feet: artists leave them at different heights, and in some the tail or a trunk hangs lowest (the
		// Bloatback walked 3 cm above the ground, the lurcher 14). The ground: 0, or with an offset the lowest of the standing model
		// key: the model and its settings (KeyOf); measured once, then read from PluginData/measured.cfg (it took 40 s for all at the first flight)
		static void Stand(Visual v, GameObject probe, Animation pa, string named, bool placed, string key = null, string about = null)
		{
			if (key != null && Measured(v, key)) return;
			StandMeasured(v, probe, pa, named, placed);
			if (key != null) Measure(v, key, about);
		}

		// ---- what Stand measured, kept between starts: the feet and each clip's lift and tilt, by model ----
		const string MeasuredVersion = "2";   // raise when GaitProbe.Floor, GaitProbe.Measure or Stand measure differently (2: the gaits too)
		static readonly List<KeyValuePair<string, GaitProbe.Result>> gaitNew = new List<KeyValuePair<string, GaitProbe.Result>>();   // measured in this LoadVisual, kept by Measure

		// a clip's gait as measured.cfg has it (gait, gaitData, gaitRoot: one each per clip, in that order)
		// whether the species loads quickly: its measurements kept, or nothing to measure (no model, a swimmer)
		static bool Warm(SpeciesDef s)
		{
			if (s.Model == null || s.Stats.Medium == Medium.Water) return true;
			string key = KeyOf(s, s.Model);
			return key == null || measured != null && measured.ContainsKey(key);
		}

		static bool Gaited(string key, string clip, out GaitProbe.Result r)
		{
			r = default(GaitProbe.Result);
			if (key == null || clip == null || measured == null || !measured.TryGetValue(key, out ConfigNode n)) return false;
			string[] c = n.GetValues("gait"), d = n.GetValues("gaitData"), root = n.GetValues("gaitRoot");
			int i = Array.IndexOf(c, clip);
			if (i < 0 || i >= d.Length || i >= root.Length) return false;
			float[] x = Array.ConvertAll(d[i].Split(','), t => float.Parse(t, CultureInfo.InvariantCulture));
			r = new GaitProbe.Result { Speed = x[0], Contact = x[1], Samples = (int)x[2], Off = x[3], RootDelta = new Vector3(x[4], x[5], x[6]), RootBone = root[i] != "-" ? root[i] : null };
			return true;
		}
		static GaitProbe.Result Gaited(string clip, GaitProbe.Result r) { if (clip != null) gaitNew.Add(new KeyValuePair<string, GaitProbe.Result>(clip, r)); return r; }
		static string R(float x) => x.ToString("R", CultureInfo.InvariantCulture);
		static Dictionary<string, ConfigNode> measured;   // key -> MEASURED node, as read
		static ConfigNode measuredNow;   // those used in this load, saved when one was measured anew
		static readonly Dictionary<string, string> fileHash = new Dictionary<string, string>();   // path, size and time -> hash of its bytes
		static string MeasuredFile => Path.Combine(KSPUtil.ApplicationRootPath, "GameData/KerbinFauna/PluginData/measured.cfg");
		// shipped with the mod for its own animals (made from a test run's measured.cfg), so the first flight after an install is quick too; .txt: KSP doesn't read it as a config
		static string MeasuredShipped => Path.Combine(KSPUtil.ApplicationRootPath, "GameData/KerbinFauna/measured.txt");

		static void MeasuredStart()
		{
			measured = new Dictionary<string, ConfigNode>(); measuredNow = new ConfigNode();
			foreach (string file in new[] { MeasuredShipped, MeasuredFile })   // the player's own last: it wins
			{
				ConfigNode all = File.Exists(file) ? ConfigNode.Load(file) : null;
				if (all != null) foreach (ConfigNode n in all.GetNodes("MEASURED")) { string k = n.GetValue("key"); if (k == null) continue; measured[k] = n; if (file == MeasuredFile) measuredNow.AddNode(n); }   // the player's file keeps all it had
			}
		}

		// ---- models when needed: at once (Vis), or in flight one a frame in the background (Want, Loader) ----

		static readonly List<SpeciesDef> queue = new List<SpeciesDef>();   // to load, first first
		static System.Diagnostics.Stopwatch loadClock;   // since the queue last started filling
		internal static double LoadSeconds, LoadWorstMs;   // the last batch's time, the longest frame of loading (the in-game test reads them)
		internal static bool Loading => queue.Count > 0;
		internal static float UnloadAfter = 300;   // s in another world's sphere before the models of the last one go (the test shortens it)

		/// <summary>The species' model, loaded now if it isn't yet (a bad model: a capsule stands in).</summary>
		static Visual Vis(SpeciesDef s)
		{
			if (visuals.TryGetValue(s, out Visual v)) return v;
			try { v = LoadVisual(s); }
			catch (Exception e) { Debug.LogError("[KerbinFauna] " + s.Name + ": its model can't be used, a capsule stands in: " + e); s.Model = null; v = LoadVisual(s); }   // one bad model must not take the others along
			return visuals[s] = v;
		}

		// queue the species of body b not loaded yet; first: ahead of the rest (the world the craft is on), the commonest round v first
		static void Want(CelestialBody b, Place v, bool first)
		{
			var add = catalogue.Species.Where(s => catalogue.CanLiveOn(s, b.bodyName) && !visuals.ContainsKey(s)).ToList();
			if (v != null && v.mainBody == b) { double lat = v.latitude, lon = v.longitude; add = add.OrderByDescending(s => Instance != null ? Instance.Density(b, s, lat, lon) : 0).ToList(); }
			if (add.Count == 0) return;
			queue.RemoveAll(add.Contains);
			if (first) queue.InsertRange(0, add); else queue.AddRange(add);
			if (loadClock == null) loadClock = System.Diagnostics.Stopwatch.StartNew();
		}

		// one model a frame: with the measurements kept (measured.cfg) each is a few tens of ms, so the game doesn't stutter
		System.Collections.IEnumerator Loader()
		{
			while (true)
			{
				yield return null;
				if (queue.Count == 0) continue;
				SpeciesDef s = queue[0]; queue.RemoveAt(0);
				var t = System.Diagnostics.Stopwatch.StartNew(); Vis(s); LoadWorstMs = Math.Max(LoadWorstMs, t.Elapsed.TotalMilliseconds);
				if (queue.Count > 0) continue;
				LoadSeconds = loadClock?.Elapsed.TotalSeconds ?? 0; loadClock = null;
				Debug.Log("[KerbinFauna] " + visuals.Count + " kinds of animals loaded (this batch " + LoadSeconds.ToString("F1", CultureInfo.InvariantCulture) + " s, the longest frame " + LoadWorstMs.ToString("F0", CultureInfo.InvariantCulture) + " ms)");
				Speeds();
			}
		}

		// for the creature editor: what a hunter can outrun (measured legs only once loaded: the file keeps the others' last)
		static void Speeds()
		{
			try
			{
				string to = Path.Combine(KSPUtil.ApplicationRootPath, "GameData/KerbinFauna/PluginData/speeds.cfg");
				ConfigNode speeds = File.Exists(to) ? ConfigNode.Load(to) ?? new ConfigNode() : new ConfigNode();
				foreach (SpeciesDef s in visuals.Keys) speeds.SetValue(s.Name, s.Stats.RunSpeed.ToString("0.##", CultureInfo.InvariantCulture), true);
				Directory.CreateDirectory(Path.GetDirectoryName(to)); speeds.Save(to);
			}
			catch (Exception e) { Debug.LogWarning("[KerbinFauna] speeds.cfg not written: " + e.Message); }
		}

		// species of worlds left behind go after a while (their meshes are much of the mod's memory), unless they live here or ahead
		static void Unload(CelestialBody here, HashSet<string> ahead, IEnumerable<LiveHerd> live)
		{
			var keep = new HashSet<SpeciesDef>(live.Select(h => h.sp));
			foreach (SpeciesDef s in visuals.Keys.ToList())
			{
				if (keep.Contains(s) || catalogue.CanLiveOn(s, here.bodyName) || ahead.Any(b => catalogue.CanLiveOn(s, b))) continue;
				Free(visuals[s]); visuals.Remove(s);
			}
		}

		static string Sha(Stream s) { using (var h = System.Security.Cryptography.SHA1.Create()) return BitConverter.ToString(h.ComputeHash(s)).Replace("-", ""); }
		static void Text(CfgNode n, System.Text.StringBuilder b) { b.Append(n.Name).Append('{'); foreach (var kv in n.Values) b.Append(kv.Key).Append('=').Append(kv.Value).Append(';'); foreach (CfgNode c in n.Nodes) Text(c, b); b.Append('}'); }

		// the model file's bytes, its MODEL settings and the size (the scale): null when there is no file to go by
		internal static string KeyOf(SpeciesDef s, CfgNode m)
		{
			if (m == null) return null;
			string rel = m.Get("glb") ?? m.Get("bundle") ?? (m.Get("mu") != null ? m.Get("mu") + ".mu" : null);
			string path = rel == null ? null : Path.Combine(KSPUtil.ApplicationRootPath, "GameData/" + rel);
			if (path == null || !File.Exists(path)) return null;
			var fi = new FileInfo(path); string fk = path + "|" + fi.Length + "|" + fi.LastWriteTimeUtc.Ticks;
			if (!fileHash.TryGetValue(fk, out string f)) using (FileStream fs = File.OpenRead(path)) fileHash[fk] = f = Sha(fs);
			var b = new System.Text.StringBuilder(MeasuredVersion).Append('|').Append(f).Append('|');
			Text(m, b); b.Append('|').Append(s.Width.ToString("R", CultureInfo.InvariantCulture)).Append(',').Append(s.Height.ToString("R", CultureInfo.InvariantCulture)).Append(',').Append(s.Length.ToString("R", CultureInfo.InvariantCulture));
			using (var ms = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(b.ToString()))) return Sha(ms);
		}

		static bool Measured(Visual v, string key)
		{
			if (measured == null || !measured.TryGetValue(key, out ConfigNode n)) return false;
			string feet = n.GetValue("feet"); v.feet = string.IsNullOrEmpty(feet) ? null : feet.Split(',');
			foreach (string x in n.GetValues("lift"))
			{
				string[] p = x.Split(new[] { ',' }, 3);   // lift, tilt, clip (a clip's name may hold a comma)
				v.lift[p[2]] = new Vector2(float.Parse(p[0], CultureInfo.InvariantCulture), float.Parse(p[1], CultureInfo.InvariantCulture));
			}
			Raised(v);
			return true;
		}

		static void Measure(Visual v, string key, string about)
		{
			bool Odd(string t) => t.IndexOfAny(new[] { '{', '}', '=', '\n' }) >= 0 || t.Contains("//") || t.Trim() != t;   // a .cfg can't keep it: measured each time
			if (measuredNow == null || v.feet != null && Array.Exists(v.feet, f => Odd(f) || f.Contains(",")) || v.lift.Keys.Any(Odd) || gaitNew.Any(g => Odd(g.Key) || g.Value.RootBone != null && Odd(g.Value.RootBone))) return;
			ConfigNode n = measuredNow.AddNode("MEASURED"); n.AddValue("key", key); if (about != null && !Odd(about)) n.AddValue("of", about); n.AddValue("feet", v.feet == null ? "" : string.Join(",", v.feet));
			foreach (var g in gaitNew)
			{
				GaitProbe.Result x = g.Value;
				n.AddValue("gait", g.Key); n.AddValue("gaitData", string.Join(",", new[] { R(x.Speed), R(x.Contact), x.Samples.ToString(CultureInfo.InvariantCulture), R(x.Off), R(x.RootDelta.x), R(x.RootDelta.y), R(x.RootDelta.z) })); n.AddValue("gaitRoot", x.RootBone ?? "-");   // "-": none (an empty value might not come back)
			}
			foreach (var kv in v.lift) n.AddValue("lift", kv.Value.x.ToString("R", CultureInfo.InvariantCulture) + "," + kv.Value.y.ToString("R", CultureInfo.InvariantCulture) + "," + kv.Key);
			measured[key] = n;
			try { Directory.CreateDirectory(Path.GetDirectoryName(MeasuredFile)); measuredNow.Save(MeasuredFile); }   // at once: models load one by one now
			catch (Exception e) { Debug.LogWarning("[KerbinFauna] measured.cfg not written: " + e.Message); }
		}

		static void StandMeasured(Visual v, GameObject probe, Animation pa, string named, bool placed)
		{
			v.feet = LegRig.Detect(probe, pa, v.walk ?? v.run ?? v.idle, Names(named))?.Feet; int[][] who = GaitProbe.Feet(probe, v.feet);
			float ground = 0f;
			if (placed)
			{
				ground = float.MaxValue;
				foreach (DrawPart p in v.parts) if (p.mesh.isReadable) { Matrix4x4 w = v.fix * p.local; foreach (Vector3 x in p.mesh.vertices) ground = Mathf.Min(ground, w.MultiplyPoint3x4(x).y); }
				if (ground == float.MaxValue) ground = 0f;
			}
			float stand = float.NaN;
			void Add(string c, GaitProbe.Stance how, float at = -1f)
			{
				if (c == null || pa[c] == null || v.lift.ContainsKey(c)) return;
				v.rootMotion.TryGetValue(c, out var rm);
				float floor = GaitProbe.Floor(probe, pa, c, v.fix, who, how, ref stand, out float tilt, at, rm.Key, rm.Value); v.lift[c] = new Vector2(ground - floor, tilt);
			}
			Add(v.idle, GaitProbe.Stance.Stand);   // first: the others lean or not compared with it
			Add(v.walk, GaitProbe.Stance.Walk); Add(v.run, GaitProbe.Stance.Run); Add(v.stalk, GaitProbe.Stance.Walk);
			foreach (string c in new[] { v.alert, v.graze, v.eat }) Add(c, GaitProbe.Stance.Stand);
			Add(v.rest, GaitProbe.Stance.Lie, v.restHold); Add(v.die, GaitProbe.Stance.Lie, 0.999f);
			Raised(v);
		}

		// the drawn levels stand on the standing clip's lift
		// for the in-game test: each species' feet, lift and tilt per clip, exactly
		internal static Dictionary<string, string> TestStands() => visuals.ToDictionary(kv => kv.Key.Name, kv => string.Join(",", kv.Value.feet ?? new string[0]) + " | " + string.Join("; ", kv.Value.lift.OrderBy(x => x.Key, StringComparer.Ordinal).Select(x => x.Key + " " + x.Value.x.ToString("R", CultureInfo.InvariantCulture) + " " + x.Value.y.ToString("R", CultureInfo.InvariantCulture)).ToArray()));

		static void Raised(Visual v)
		{
			string still = v.idle ?? v.walk;
			if (still != null && v.lift.TryGetValue(still, out Vector2 up)) foreach (Level l in v.levels) Raise(v, l.parts, up);
		}

		static string[] Names(string feet) => string.IsNullOrEmpty(feet) ? null : feet.Split(',');
		static void Raise(Visual v, List<DrawPart> parts, Vector2 up) { Matrix4x4 m = v.fix.inverse * Matrix4x4.TRS(Vector3.up * up.x, Quaternion.Euler(up.y, 0f, 0f), Vector3.one) * v.fix; foreach (DrawPart p in parts) p.local = m * p.local; }

		// the legs decide the speeds: each gait clip's ground speed is measured (GaitProbe); the species walks at its walk clip's speed,
		// trots and runs within 0.8-1.25x of its run clip's, so the clips never have to play much faster or slower than made.
		// The config's ANIMATION walkSpeed/runSpeed are only used where a clip can't be measured.
		static void Legs(SpeciesDef s, Visual v, GameObject probe, Animation pa, float scale, CfgNode m, string key = null)
		{
			SpeciesStats t = s.Stats;
			var log = new List<string>();
			// measured in the animal's frame, the config's rotation applied: a model turned by it walks along its new front
			var frame = new GameObject("KerbinFauna probe frame");
			probe.transform.SetParent(frame.transform, false); probe.transform.localRotation = v.fix.rotation;
			string[] only = Names(m.Get("feet")); if (only != null) only = Array.ConvertAll(only, x => x.Trim());
			GaitProbe.Result Gait(string clip) => Gaited(key, clip, out GaitProbe.Result had) ? had : Gaited(clip, GaitProbe.Measure(frame, pa, clip, 40, only));   // measured once (measured.cfg)
			GaitProbe.Result w = Gait(v.walk), r = v.run != null && v.run != v.walk ? Gait(v.run) : default(GaitProbe.Result);
			foreach (string c in new[] { v.walk, v.run, v.stalk })
			{
				if (c == null || v.rootMotion.ContainsKey(c)) continue;
				GaitProbe.Result g = c == v.walk ? w : c == v.run ? r : Gait(c);
				if (g.RootBone != null) { v.rootMotion[c] = new KeyValuePair<string, Vector3>(g.RootBone, g.RootDelta); log.Add(c + " has root motion (stripped)"); }
			}
			probe.transform.SetParent(null, false); probe.transform.localRotation = Quaternion.identity; DestroyImmediate(frame);
			if (string.Equals(m.Nodes.Find(n => n.Name == "ANIMATION")?.Get("measure"), "false", StringComparison.OrdinalIgnoreCase)) { w.Speed = (float)v.walkClipSpeed / scale; w.Off = 0; if (v.run != null) r.Speed = (float)v.runClipSpeed / scale; }   // the creator knows better
			// planted feet slide backwards; sliding any other way the model faces sideways or back: say what to write (import test
			// 2026-12-08: a Sketchfab hound came in facing +X)
			float off = w.Off;
			if (off != 0)
			{
				Vector3 e = v.fix.rotation.eulerAngles;
				Debug.LogWarning("[KerbinFauna] " + s.Name + ": its walk heads " + off.ToString("F0", CultureInfo.InvariantCulture) + " degrees off its front; set MODEL { rotation = " + Vec(e.x, Mathf.Repeat(e.y - Mathf.Round(off / 90f) * 90f + 180f, 360f) - 180f, e.z) + " }");
			}
			if (w.Speed > 0.05f)
			{
				v.walkClipSpeed = w.Speed * scale;
				t.WalkSpeed = v.walkClipSpeed;
				log.Add("walk " + t.WalkSpeed.ToString("F2", CultureInfo.InvariantCulture));
			}
			// a run measured slower than the walk is a misread (c04: 0.16 against 0.24 m/s, its leaps hardly touch the ground): the cfg's
			// runSpeed stands in, as for one that can't be measured at all; a species with runPlay
			// but no faster gait runs on its walk clip, played that much faster
			CfgNode a = m.Nodes.Find(n => n.Name == "ANIMATION");
			double run = v.run == null || v.run == v.walk ? 0 : r.Speed > 0.05f && r.Speed > w.Speed ? r.Speed * scale : a?.Get("runSpeed") != null ? v.runClipSpeed : 0;
			if (a?.Get("runPlay") != null && double.TryParse(a.Get("runPlay"), NumberStyles.Float, CultureInfo.InvariantCulture, out double play) && play > 0) v.runPlay = play;
			if (run <= v.walkClipSpeed * 1.2 && v.runPlay > 1) { run = v.walkClipSpeed; v.run = v.walk; }
			if (run > v.walkClipSpeed * 1.2 || v.run == v.walk && v.runPlay > 1)
			{
				v.runClipSpeed = run;
				t.RunSpeed = run * 1.25 * v.runPlay;
				t.TrotSpeed = Math.Max(v.walkClipSpeed * 1.25, run * 0.8 * v.runPlay);
			}
			else if (w.Speed > 0.05f) { v.run = null; t.TrotSpeed = t.WalkSpeed * 1.15; t.RunSpeed = t.WalkSpeed * 1.25; }   // no faster gait: it can't sprint
			t.StalkSpeed = Math.Min(t.StalkSpeed, t.WalkSpeed * 0.7);
			log.Add("trot " + t.TrotSpeed.ToString("F2", CultureInfo.InvariantCulture) + ", run " + t.RunSpeed.ToString("F2", CultureInfo.InvariantCulture) + " m/s");
			Debug.Log("[KerbinFauna] " + s.Name + " legs: " + string.Join("; ", log.ToArray()));
		}

		// A rest clip that moves the body (its bones' mean height changes by over a tenth of the model's size) is a lying-down motion:
		// the frame where the body is lowest, else -1. Looped, the strider lay down and got up again over and over (2026-12-10).
		static float RestHold(GameObject probe, Animation pa, string clip)
		{
			AnimationState st = pa[clip];
			foreach (AnimationState o in pa) { o.enabled = false; o.weight = 0f; }
			st.enabled = true; st.weight = 1f;
			Transform[] bones = probe.GetComponentsInChildren<Transform>(true);
			const int n = 24;
			float low = float.MaxValue, high = float.MinValue, size = 0f, at = 0f;
			for (int k = 0; k <= n; k++)
			{
				st.normalizedTime = Mathf.Min((float)k / n, 0.999f);   // the last frame, not wrapped to the first
				pa.Sample();
				float mean = 0f;
				foreach (Transform b in bones) { Vector3 p = probe.transform.InverseTransformPoint(b.position); mean += p.y; size = Mathf.Max(size, p.magnitude); }
				mean /= bones.Length;
				if (mean < low) { low = mean; at = st.normalizedTime; }
				high = Mathf.Max(high, mean);
			}
			st.enabled = false;
			return high - low > 0.1f * size ? at : -1f;
		}

		// every part in the pose the probe is in; a skinned mesh's own vertices are its bind pose. BakeMesh keeps the renderer's scale, so
		// it is placed with position and rotation only (same as work/kk/unity KFFaunaBuild's check render). like: parts whose materials it shares
		static List<DrawPart> Snapshot(GameObject probe, List<DrawPart> like)
		{
			Matrix4x4 toRoot = probe.transform.worldToLocalMatrix;
			var parts = new List<DrawPart>();
			void Add(Mesh mesh, Renderer r, Matrix4x4 local)
			{
				int i = parts.Count;
				parts.Add(like == null ? Part(mesh, r.sharedMaterials, local) : new DrawPart { mesh = mesh, mats = like[i].mats, local = local, instanced = like[i].instanced });
			}
			foreach (MeshFilter mf in probe.GetComponentsInChildren<MeshFilter>(true))
			{
				MeshRenderer mr = mf.GetComponent<MeshRenderer>();
				if (mr != null && mf.sharedMesh != null) Add(mf.sharedMesh, mr, toRoot * mf.transform.localToWorldMatrix);
			}
			foreach (SkinnedMeshRenderer sr in probe.GetComponentsInChildren<SkinnedMeshRenderer>(true))
			{
				if (sr.sharedMesh == null) continue;
				var baked = new Mesh();
				sr.BakeMesh(baked);
				Add(baked, sr, toRoot * Matrix4x4.TRS(sr.transform.position, sr.transform.rotation, Vector3.one));
			}
			return parts;
		}

		// the gait and flight clips baked into 8 frames each, 4 for heavy models, 400k vertices a species at most (heavier: see below)
		static void Bake(SpeciesDef s, Visual v, Level lv, GameObject probe, Animation pa)
		{
			if (ColonySize(s) > 0) { if (lv == v.levels[0]) BakeColony(s, v, probe, pa); return; }
			var clips = new List<string>();
			foreach (string c in new[] { v.walk, v.run, v.stalk, v.swim, v.fly, v.glide }) if (c != null && pa[c] != null && !clips.Contains(c)) clips.Add(c);
			// resting far animals lie as the near ones do (they kept the standing idle: half a sleeping herd stood, 2026-12-10)
			if (v.restHold >= 0f && pa[v.rest] != null && !clips.Contains(v.rest)) clips.Add(v.rest);
			if (v.die != null && pa[v.die] != null && !clips.Contains(v.die)) clips.Add(v.die);   // a carcass: the clip's last frame
			if (clips.Count == 0) return;
			int verts = 0;
			foreach (SkinnedMeshRenderer sr in probe.GetComponentsInChildren<SkinnedMeshRenderer>(true)) if (sr.sharedMesh != null) verts += sr.sharedMesh.vertexCount;
			int most = v.levels.Count > 2 && lv == v.levels[v.levels.Count - 1] ? 4 : 8;   // the coarsest level is a few pixels tall
			int all = verts * most * clips.Count <= 400000 ? most : verts * 4 * clips.Count <= 400000 ? 4 : 0, budget = 400000;
			// too heavy for every clip: flight first (a far flier kept its standing pose and popped at the near range, pteranodon
			// 2026-12-06), the glide held in one frame (its wings barely move); what doesn't fit keeps the idle pose
			int Rank(string c) => c == v.fly ? 0 : c == v.glide ? 1 : c == v.walk ? 2 : c == v.rest || c == v.die ? 4 : 3;
			if (all == 0) clips.Sort((x, y) => Rank(x).CompareTo(Rank(y)));
			var skipped = new List<string>();
			foreach (string c in clips.ToArray())
			{
				int k = c == v.rest && v.restHold >= 0f || c == v.die ? 1 : all > 0 ? all : c == v.glide ? 1 : 4;
				if (verts * k > budget) { clips.Remove(c); skipped.Add(c); } else budget -= verts * k;
			}
			if (skipped.Count > 0) Debug.Log("[KerbinFauna] " + s.Name + ": too heavy for far-tier animation of " + string.Join(", ", skipped.ToArray()) + " (" + verts + " vertices); far animals keep the idle pose there");
			// feeding on the spot, from what is left: never at the cost of a gait
			int feed = v.graze != null && pa[v.graze] != null && !clips.Contains(v.graze) && verts > 0 ? Math.Min(most, budget / verts) : 0;
			if (feed > 0) clips.Add(v.graze);
			var bones = new Dictionary<string, Transform>();
			foreach (Transform t in probe.GetComponentsInChildren<Transform>(true)) if (!bones.ContainsKey(t.name)) bones[t.name] = t;
			foreach (string c in clips)
			{
				AnimationState st = pa[c];
				bool held = c == v.rest && v.restHold >= 0f || c == v.die;   // one frame: the lying pose
				int n = held ? 1 : c == v.graze && feed > 0 ? feed : all > 0 ? all : c == v.glide ? 1 : 4;
				var f = new Flip { length = st.length, frames = new List<DrawPart>[n], draw = new List<Drawn>[n] };
				foreach (AnimationState o in pa) { o.enabled = false; o.weight = 0f; }
				st.enabled = true; st.weight = 1f;
				for (int k = 0; k < n; k++)
				{
					st.normalizedTime = c == v.die ? 0.999f : held ? v.restHold : (float)k / n;
					pa.Sample();
					if (v.rootMotion.TryGetValue(c, out var rm) && bones.TryGetValue(rm.Key, out Transform rb)) rb.localPosition -= rm.Value * ((float)k / n);   // walked in place
					f.frames[k] = Snapshot(probe, v.parts); if (v.lift.TryGetValue(c, out Vector2 up)) Raise(v, f.frames[k], up);
					f.draw[k] = new List<Drawn>();
				}
				st.enabled = false;
				lv.flips[c] = f;
			}
		}

		// the model of MODEL { glb }, its parts hidden, clips cut and colours tinted as the node says; with all its clips, or those the creature uses
		static GlbModel Glb(CfgNode m, string file, bool all)
		{
			string[] Split(string v) => Array.ConvertAll((v ?? "").Split(','), x => x.Trim());
			CfgNode a = m.Nodes.Find(n => n.Name == "ANIMATION");
			var only = new HashSet<string>(); if (a != null) foreach (var kv in a.Values) only.Add(kv.Value);
			var cuts = new List<GlbModel.Cut>();
			foreach (CfgNode c in m.Nodes)
			{
				if (c.Name != "CLIP") continue;
				double[] t = Catalogue.Vec((c.Get("start") ?? "0") + "," + (c.Get("end") ?? "1e9")) ?? new[] { 0.0, 1e9 };
				cuts.Add(new GlbModel.Cut { Name = c.Get("name"), From = c.Get("from"), Start = (float)t[0], End = (float)t[1] });
			}
			GlbModel g = GlbModel.Load(file, Creature() ?? Shader.Find("Standard"), all || a == null || m.Get("colony") != null ? null : only, cuts, Split(m.Get("hide")));
			if (int.TryParse(m.Get("triangles") ?? "", NumberStyles.Integer, CultureInfo.InvariantCulture, out int most) && most > 0) g.Reduce(most);
			double[] tint = Catalogue.Vec(m.Get("tint"));
			var done = new HashSet<Material>();
			if (tint != null && tint.Length == 3)
				foreach (Renderer r in g.Prefab.GetComponentsInChildren<Renderer>(true)) foreach (Material mt in r.sharedMaterials) if (done.Add(mt)) mt.color *= new Color((float)tint[0], (float)tint[1], (float)tint[2]);
			return g;
		}

		static AssetBundle Bundle(string path)
		{
			if (!bundles.TryGetValue(path, out AssetBundle ab))
			{
				string file = Path.Combine(KSPUtil.ApplicationRootPath, "GameData/" + path); if (path != "KerbinFauna/fauna.bundle") file = ForThisUnity(file);   // ours: up to 1.1 it had such builds, they may still lie there
				ab = File.Exists(file) ? AssetBundle.LoadFromFile(file) : null;
				bundles[path] = ab;   // remember misses too: bundles can't be loaded twice
			}
			return ab;
		}

		static bool Unity6 => !Application.unityVersion.StartsWith("2019");   // KSP Retooled
		static string Os => Application.platform == RuntimePlatform.OSXPlayer ? "macosx" : Application.platform == RuntimePlatform.LinuxPlayer ? "linux" : "windows";

		/// <summary>A pack may bring its own build of a bundle for KSP Retooled: <name>-unity6-<windows|linux|macosx>.bundle next to
		/// the stock one (Parallax names its bundles the same way). Stock KSP, or no such file: the path as given.</summary>
		internal static string ForThisUnity(string file)
		{
			string six = Path.ChangeExtension(file, null) + "-unity6-" + Os + Path.GetExtension(file);
			return Unity6 && File.Exists(six) ? six : file;
		}

		// our shaders: in fauna.bundle for stock KSP. Unity 6 reads its models, but needs shaders of its own: fauna-shaders-<os>.bundle
		static AssetBundle Shaders => Bundle(Unity6 ? "KerbinFauna/fauna-shaders-" + Os + ".bundle" : "KerbinFauna/fauna.bundle");

		// the swarm shaders: stock KSP's fauna.bundle has them for DirectX 11 only; those of KSP Retooled (fauna-shaders-*) also
		// for DirectX 12 and Vulkan. shortcut: they are compiled for Metal and OpenGL Core too, but untested (no Mac here): herds there until a run shows swarms work
		static bool SwarmsRun
		{
			get
			{
				GraphicsDeviceType g = SystemInfo.graphicsDeviceType;
				bool six = Unity6 && Shaders != null;
				return SystemInfo.supportsComputeShaders && (g == GraphicsDeviceType.Direct3D11 || six && (g == GraphicsDeviceType.Direct3D12 || g == GraphicsDeviceType.Vulkan || g == GraphicsDeviceType.OpenGLCore));
			}
		}

		static Shader creature;
		static bool creatureTried;
		// KerbinFauna/Creature (Shaders/Creature.shader: Standard + KSP's underwater fog), shipped in fauna.bundle
		static Shader Creature()
		{
			if (creatureTried) return creature;
			creatureTried = true;
			if (!Unity6) creature = Shader.Find("KerbinFauna/Creature");
			if (creature == null) creature = Shaders?.LoadAsset<Shader>("Creature");
			if (creature == null) Debug.LogWarning("[KerbinFauna] creature shader not found in KerbinFauna's bundle: Standard models get no underwater fog");
			return creature;
		}

		static string Vec(params float[] x) => string.Join(", ", Array.ConvertAll(x, f => f.ToString("F0", CultureInfo.InvariantCulture)));

		// the size of the parts together (model space)
		static Vector3 Extent(List<DrawPart> parts)
		{
			Vector3 lo = Vector3.one * float.MaxValue, hi = -lo;
			foreach (DrawPart p in parts)
			{
				Bounds b = p.mesh.bounds;
				for (int k = 0; k < 8; k++)
				{
					Vector3 c = p.local.MultiplyPoint3x4(b.center + Vector3.Scale(b.extents, new Vector3(k % 2 * 2 - 1, k / 2 % 2 * 2 - 1, k / 4 * 2 - 1)));
					lo = Vector3.Min(lo, c); hi = Vector3.Max(hi, c);
				}
			}
			return parts.Count > 0 ? hi - lo : Vector3.zero;
		}

		static DrawPart Part(Mesh mesh, Material[] src, Matrix4x4 local)
		{
			var p = new DrawPart { mesh = mesh, mats = new Material[src.Length], local = local, instanced = SystemInfo.supportsInstancing };
			for (int i = 0; i < src.Length; i++)
			{
				p.mats[i] = src[i] != null ? new Material(src[i]) : null;
				if (p.mats[i] != null) p.mats[i].enableInstancing = p.instanced;
			}
			return p;
		}

		// ---- frame ----

		internal static readonly System.Diagnostics.Stopwatch UpdateClock = new System.Diagnostics.Stopwatch();   // read by the in-game test
		// cells, logic, ground, drawing (incl. near models): read by the in-game test
		internal static readonly System.Diagnostics.Stopwatch[] Clock = { new System.Diagnostics.Stopwatch(), new System.Diagnostics.Stopwatch(), new System.Diagnostics.Stopwatch(), new System.Diagnostics.Stopwatch() };

		void Update() { UpdateClock.Start(); Tick(); UpdateClock.Stop(); }

		// what the animals live round: the craft, in the Space Center view its camera
		sealed class Place
		{
			public CelestialBody mainBody; public Orbit orbit; public double latitude, longitude, altitude, heightFromTerrain; public Vector3d At => mainBody.GetWorldSurfacePosition(latitude, longitude, altitude);
			public static Place Now()
			{
				Vessel v = FlightGlobals.ActiveVessel;
				if (v != null) return v.mainBody == null ? null : new Place { mainBody = v.mainBody, orbit = v.orbit, latitude = v.latitude, longitude = v.longitude, altitude = v.altitude, heightFromTerrain = v.heightFromTerrain };
				CelestialBody b = SpaceCenter.Instance != null ? SpaceCenter.Instance.cb : null;
				if (!AtSpaceCenter || b == null || FlightCamera.fetch == null || FlightCamera.fetch.mainCamera == null) return null;
				Vector3d eye = FlightCamera.fetch.mainCamera.transform.position;
				var p = new Place { mainBody = b, latitude = b.GetLatitude(eye), longitude = b.GetLongitude(eye), altitude = b.GetAltitude(eye) };
				p.heightFromTerrain = p.altitude - Math.Max(0, b.TerrainAltitude(p.latitude, p.longitude));
				return p;
			}
		}
		Place place;
		static bool AtSpaceCenter => HighLogic.LoadedScene == GameScenes.SPACECENTER;

		static bool OnRails => TimeWarp.CurrentRate > 1 && TimeWarp.WarpMode == TimeWarp.Modes.HIGH;

		void Tick()
		{
			Place v = place = Place.Now() ?? (HighLogic.LoadedSceneIsFlight ? place : null); motion.Clear();   // the craft destroyed: life goes on where it was
			if (player != null && !player.enabled && herds.Count + swarms.Count > 0) { for (int i = herds.Count - 1; i >= 0; i--) Despawn(i); ForgetSwarms(); }   // switched off in game: gone
			if (!faunaOn || (player != null && !player.enabled) || v == null) { Hush(); return; }
			BirdFlock.SharpShadows = birdShadows && FaunaParams.Shadows(); BirdFlock.SoftShadows = swarmShadows && FaunaParams.Shadows();
			cellTimer -= Time.deltaTime;
			Clock[0].Start();
			if (cellTimer <= 0) { cellTimer = 1; UpdateCells(v); if (FaunaParams.Photography()) Meet(); }
			Clock[0].Stop();
			// on-rails warp: frozen and hidden, all but the plants; when it ends each herd jumps to where its grazing area has wandered (unseen)
			if (OnRails) { foreach (LiveHerd h in herds) if (!h.sp.Plant) { ReleaseNear(h); h.flock?.HideShade(); if (h.nests != null) foreach (Nest q in h.nests) Unsolid(q); } ForgetSwarms(); Hush(); Draw(0, true); return; }
			if (FlightDriver.Pause) { Hush(); Draw(0); Migrate(0); Motion(FlightCamera.fetch != null ? FlightCamera.fetch.mainCamera : null); return; }   // the picture stays, all stand still
			float dt = Mathf.Min(TimeWarp.deltaTime, 0.1f);
			slowTimer -= dt;
			Clock[1].Start();
			if (slowTimer <= 0) { slowTimer = 0.5f; Daylight(); VesselThreats(); }
			Obstruct();
			eco.Step(dt, Planetarium.GetUniversalTime());
			Walk(dt); Behave(dt); RamSteer(dt); Contacts(dt);
			Clock[1].Stop(); Clock[2].Start();
			SampleGround();
			Clock[2].Stop(); Clock[3].Start();
			Draw(dt);
			Migrate(dt);
			Motion(FlightCamera.fetch != null ? FlightCamera.fetch.mainCamera : null);
			Sound(dt);
			Clock[3].Stop();
		}

		// ---- populations ----

		void UpdateCells(Place v)
		{
			CelestialBody b = v.mainBody;
			Vector3d vp = v.At;
			double ground = b.TerrainAltitude(v.latitude, v.longitude);   // distances at the height of the land here: measured to sea level, land over 2.8 km stayed empty
			for (int i = herds.Count - 1; i >= 0; i--)
			{
				LiveHerd h = herds[i];
				if (h.body == b && h.with != null) { if (!live.ContainsKey(h.with)) Despawn(i); continue; }
				if (h.body != b || (b.GetWorldSurfacePosition(h.lat0, h.lon0, FromAbove(h.sp) ? Math.Max(ground, v.altitude) : double.IsNaN(h.floor) && !h.herd.Aloft ? ground : v.altitude) - vp).magnitude > (h.key.Contains("/gather/") ? GatherFar : h.bloom > 0f ? BloomFar : Reach(h.sp, v)) + 1000 || Faded(h) || FromAbove(h.sp) && v.heightFromTerrain > spawnHeight + 500 || Math.Abs(v.altitude - h.floor) > despawnRadius) Despawn(i);   // in a layer: across at the craft's height, and up or down to its floor
			}
			if (frameBody != b) { empty.Clear(); waiting.Clear(); gatherings.Clear(); lairs.Clear(); frameBody = b; bodySince = Time.time; Want(b, v, true); }
			// the worlds ahead on the craft's path (an encounter on the map): their animals load long before arrival
			ahead.Clear();
			for (Orbit o = v.orbit?.nextPatch; o != null && o.activePatch; o = o.nextPatch) if (o.referenceBody != null && o.referenceBody != b && ahead.Add(o.referenceBody.bodyName)) Want(o.referenceBody, null, false);
			if (Time.time - bodySince > UnloadAfter && Time.time - unloadedAt > UnloadAfter / 5) { unloadedAt = Time.time; Unload(b, ahead, herds.Concat(swarms.SelectMany(w => w.flocks).Select(g => g.frame)).Where(h => h != null)); }
			// the shared frame follows the craft; herd offsets are recomputed so interactions stay accurate nearby
			refLat = v.latitude; refLon = v.longitude;
			foreach (LiveHerd h in herds) Project(b, h.lat0, h.lon0, out h.member.OffsetX, out h.member.OffsetY);
			if (Off(b)) { for (int i = herds.Count - 1; i >= 0; i--) Despawn(i); ForgetSwarms(); return; }
			foreach (LiveHerd h in herds.ToArray()) if (h.with == null && !h.key.Contains("/put/") && !h.key.Contains("/gather/") && (h.bloom <= 0f || (HerdWorld(h, 0, 0) - vp).magnitude < spawnRadius)) Company(b, h.sp, h.key);   // again and again: its model may still have been loading, or the world full
			var here = new List<SpeciesDef>();
			foreach (SpeciesDef s in catalogue.Species) if (catalogue.CanLiveOn(s, b.bodyName)) here.Add(s);
			foreach (SpeciesDef s in here) if (BloomSize(s) > 0f && visuals.ContainsKey(s)) BloomsRound(b, s, vp);
			if (here.Count == 0 || v.heightFromTerrain > spawnHeight && !here.Exists(s => Catalogue.LayerWithin(s, b.bodyName, v.altitude, spawnRadius))) return;   // high up: only those living in the air there

			double across = v.altitude - ground > spawnRadius ? v.altitude : ground;   // high up (in a layer of air, over Jool): cells measured across at the craft's height
			double R = b.Radius, cellDeg = cellSize / R * (180 / Math.PI);
			double cos = Math.Max(Math.Cos(v.latitude * Math.PI / 180), 0.1);
			double widest = here.Max(s => Reach(s, v)), drop = Math.Max(0, v.altitude - across);   // cells measured across; `drop`: how far below the craft those not seen from above are
			int nLat = (int)Math.Ceiling(widest / cellSize), nLon = (int)Math.Ceiling(widest / (cellSize * cos));
			int la0 = (int)Math.Floor(v.latitude / cellDeg), lo0 = (int)Math.Floor(v.longitude / cellDeg);
			// nearest cells first: near the cap (maxAnimals) the places go to the herds round the craft, not to the far corner
			// (KSP 2026-12-08: at thirty times the density every herd sat 1.6-2.1 km out, none nearer)
			var cells = new List<KeyValuePair<double, KeyValuePair<int, int>>>();
			for (int dla = -nLat; dla <= nLat; dla++)
				for (int dlo = -nLon; dlo <= nLon; dlo++)
				{
					int la = la0 + dla, lo = lo0 + dlo;
					double d = (b.GetWorldSurfacePosition((la + 0.5) * cellDeg, (lo + 0.5) * cellDeg, Math.Max(across, v.altitude)) - vp).magnitude;
					// a herd lies anywhere in its cell (up to 0.71 cell from the centre): made further out than despawnRadius it would be
					// dropped and made again every second (KSP 2026-12-05: a 20000-fish school re-made every 3 s)
					if (d <= widest + 0.29 * cellSize) cells.Add(new KeyValuePair<double, KeyValuePair<int, int>>(d, new KeyValuePair<int, int>(la, lo)));
				}
			cells.Sort((x, y) => x.Key.CompareTo(y.Key));
			// the spots chosen by a creature's maker: one herd each, always there (over the cap too)
			foreach (SpeciesDef s in here)
				foreach (Habitat spot in s.Habitats)
				{
					if (spot.Spot == null || !string.Equals(spot.Body, b.bodyName, StringComparison.OrdinalIgnoreCase)) continue;
					double lat = spot.Spot[0], lon = spot.Spot[1]; string key = b.bodyName + "/spot" + lat.ToString("F4", CultureInfo.InvariantCulture) + "," + lon.ToString("F4", CultureInfo.InvariantCulture) + "/" + s.Name;
					if (live.ContainsKey(key) || !visuals.ContainsKey(s) || !Stands(b, s, b.TerrainAltitude(lat, lon, true)) || (b.GetWorldSurfacePosition(lat, lon, ground) - vp).magnitude > (BloomSize(s) > 0f ? BloomFar : Math.Min(spawnRadius + cellSize, despawnRadius - 100))) continue;
					int seed = Catalogue.Seed(key); Spawn(b, s, key, lat, lon, new System.Random(seed).Next(s.HerdMin, s.HerdMax + 1), seed);
				}
			here.RemoveAll(s => BloomSize(s) > 0f);   // not by the cell: BloomsRound
			if (AtSpaceCenter) OverSpaceCenter(b, here);
			foreach (SpeciesDef s in here) if (s.Gathers != null && FromAbove(s) && visuals.ContainsKey(s) && v.heightFromTerrain <= spawnHeight) Gather(b, s, vp, Math.Max(across, v.altitude));
			Stands(b, vp);
			int tries = 0; double[] reach = here.Select(s => Reach(s, v) + 0.29 * cellSize).ToArray();
			foreach (var cell in cells)
				for (int k = 0; k < here.Count; k++)
				{
					SpeciesDef s = here[k];
					if ((FromAbove(s) ? cell.Key : Herd.Dist(cell.Key, drop)) > reach[k]) continue;
					int la = cell.Value.Key, lo = cell.Value.Value;
					string key = b.bodyName + "/" + la.ToString(CultureInfo.InvariantCulture) + "/" + lo.ToString(CultureInfo.InvariantCulture) + "/" + s.Name;
					if (live.ContainsKey(key) || empty.Contains(key)) continue;
					if (++tries > 1500) return;   // the rest next second: a climb brings in a hundred cells at once
					TrySpawn(b, s, key, la, lo, cellDeg);
				}
		}

		// the great gatherings within reach: their herds beyond the cap, two a second, the nearest of them first in line
		const double GatherFar = 8000;   // m
		readonly Dictionary<string, double[]> gatherings = new Dictionary<string, double[]>();   // by block; null: none there
		void Gather(CelestialBody b, SpeciesDef s, Vector3d eye, double height)
		{
			double deg = s.Gathers.BlockDeg(b.Radius); int la0 = (int)Math.Floor(refLat / deg), lo0 = (int)Math.Floor(refLon / deg), made = 0;
			for (int la = la0 - 1; la <= la0 + 1; la++)
				for (int lo = lo0 - 1; lo <= lo0 + 1; lo++)
				{
					string key = b.bodyName + "/gather/" + la.ToString(CultureInfo.InvariantCulture) + "/" + lo.ToString(CultureInfo.InvariantCulture) + "/" + s.Name; int seed = Catalogue.Seed(key);
					if (!gatherings.TryGetValue(key, out double[] at)) gatherings[key] = at = s.Gathers.Site(seed, la, lo, b.Radius, (a, o) => Density(b, s, a, o) > 0 && Province(b, s, a, o) > 0 && Slope(b, a, o) < 8);
					if (at == null || (b.GetWorldSurfacePosition(at[0], at[1], height) - eye).magnitude > GatherFar) continue;
					int k = 0;
					foreach (KeyValuePair<double[], int> g in s.Gathers.Herds(seed, s.Stats.Spread))
					{
						string one = key + "/" + k++; double m = 180 / Math.PI / b.Radius, a = at[0] + g.Key[1] * m, o = at[1] + g.Key[0] * m / Math.Cos(at[0] * Math.PI / 180);
						if (live.ContainsKey(one) || Density(b, s, a, o) <= 0) continue;
						Spawn(b, s, one, a, o, g.Value, Catalogue.Seed(one));
						if (++made == 2) return;
					}
				}
		}

		// Seen from the air: walkers are there up to spawnHeight over the ground, further out the higher one is (their nearest ones hide under the
		// craft, the far ones lie in view), the giants from far away. m across, not down. Birds and fish as before, in a ball round the craft
		static bool FromAbove(SpeciesDef s) => s.Stats.Medium == Medium.Land && !s.SeaFloor;
		static double Reach(SpeciesDef s, Place v)
		{
			if (!FromAbove(s)) return Math.Min(spawnRadius, despawnRadius - cellSize);
			double high = spawnRadius + (highRadius - spawnRadius) * Math.Max(0, Math.Min(1, (v.heightFromTerrain - 500) / 1000));
			return Math.Max(spawnRadius, s.HerdMax <= 3 && s.Length >= 20 ? 10000 : high);
		}

		// The Space Center view, 400 m up: what lives round the clearing is under 4 pixels tall there. So a flock and two groups of big birds, of kinds
		// at home there and awake, fly between it and the buildings, 250 m before the camera
		// and three quarters of its height up (KSC lies at the equator: no migration comes by).
		void OverSpaceCenter(CelestialBody b, List<SpeciesDef> living)
		{
			Transform eye = FlightCamera.fetch.mainCamera.transform;
			Vector3d up = (eye.position - b.position).normalized, spot = eye.position + Vector3d.Exclude(up, (Vector3d)eye.forward).normalized * 250;
			double lat = b.GetLatitude(spot), lon = b.GetLongitude(spot), alt = b.TerrainAltitude(lat, lon), sun = SunUp(b, b.GetWorldSurfacePosition(lat, lon, alt)), light = Daylight(sun);
			string biome = ScienceUtil.GetExperimentBiome(b, lat, lon);
			for (int i = herds.Count - 1; i >= 0; i--) if (herds[i].key.Contains("/ksc/") && !herds[i].herd.Awake) Despawn(i);
			List<SpeciesDef> birds = living.Where(s => s.Stats.Medium == Medium.Air && Herd.AwakeIn(s.Stats.Activity, light, sun > Herd.HighSun) && catalogue.Density(s, b.bodyName, biome, alt, lat) > 0).ToList();
			foreach (SpeciesDef s in birds.Where(s => SwarmSize(s) > 0).Take(1).Concat(birds.Where(s => SwarmSize(s) <= 0 && s.Width >= 2).OrderBy(s => s.Stats.Range).Take(2)))
			{
				string key = b.bodyName + "/ksc/" + s.Name;
				if (!live.ContainsKey(key) && visuals.ContainsKey(s)) Spawn(b, s, key, lat, lon, SwarmSize(s) > 0 ? 1200 : s.HerdMax, Catalogue.Seed(key), null, Math.Max(1, Math.Max(150, place.heightFromTerrain * 0.75) - s.Stats.FlyHeight));
			}
		}

		void TrySpawn(CelestialBody b, SpeciesDef s, string key, int la, int lo, double cellDeg)
		{
			if (!visuals.ContainsKey(s) || s.LivesAt != null) return;   // its model is still in the queue: later (not empty); one that lives at a plant comes with it (Stands)
			int alive = Counted(), most = (int)(maxAnimals * Detailed);
			bool Full(int n) => !s.Plant && (n > most ? alive >= most : alive + n > most);   // a herd made bigger than that (the editor) comes whole
			if (waiting.TryGetValue(key, out int waits)) { if (Full(waits)) return; waiting.Remove(key); }
			int seed = Catalogue.Seed(key);
			if (!Rolled(b, s, key, la, lo, cellDeg, out double lat, out double lon, out int count, out Habitat layer, out System.Random rng)) { empty.Add(key); return; }
			if (Lies(s))
			{
				double[] lair = LairOf(b, s, key, la, lo, cellDeg, rng, lat, lon);
				lat = lair[0]; lon = lair[1];
				if (place != null && (b.GetWorldSurfacePosition(lat, lon, Math.Max(b.TerrainAltitude(lat, lon, true), place.altitude)) - place.At).magnitude > Reach(s, place) + 900) return;   // its prey, and so it, still too far off
			}
			Place v = place;
			double bot = 0, top = 0;
			bool outOfLayer = layer != null && layer.Heights(b.bodyName, out bot, out top) && (v?.altitude < bot - spawnRadius || v?.altitude > top + spawnRadius);
			if (v != null && (layer != null && !b.hasSolidSurface ? outOfLayer : (layer == null || outOfLayer) && v.heightFromTerrain > (FromAbove(s) ? spawnHeight : spawnRadius))) return;   // over ground a layer flier also rests below   // out of reach of where it lives: maybe later (not empty)
			if (Full(count)) { waiting[key] = count; return; }   // try again next second
			Spawn(b, s, key, lat, lon, count, seed, layer);
			// a few small groups of the kind some way off, as animals part and meet again: the land between the herds is not empty
			for (int k = 0; k < s.Groups; k++)
			{
				alive += count; count = rng.Next(2, 9);
				double m = (200 + 500 * rng.NextDouble()) / b.Radius * (180 / Math.PI), t = 2 * Math.PI * rng.NextDouble(), la1 = lat + m * Math.Sin(t), lo1 = lon + m * Math.Cos(t) / Math.Max(Math.Cos(lat * Math.PI / 180), 1e-3);
				if (Full(count) || Density(b, s, la1, lo1) <= 0) { count = 0; continue; }
				Spawn(b, s, key + "/g" + k, la1, lo1, count, Catalogue.Seed(key + "/g" + k)); herds[herds.Count - 1].with = key;
			}
		}

		// half of the herds have another kind with them (`follows`): at their edge, wandering as they do
		void Company(CelestialBody b, SpeciesDef s, string key)
		{
			if (!live.TryGetValue(key, out LiveHerd lead)) return;
			foreach (SpeciesDef f in catalogue.Species.Where(f => f.Follows != null))
			{
				if (f.Follows != Catalogue.Norm(s.Name) || !visuals.ContainsKey(f)) continue;
				string mine = key + "/with/" + f.Name; var rng = new System.Random(Catalogue.Seed(mine)); int count = rng.Next(f.HerdMin, f.HerdMax + 1);
				if (rng.NextDouble() < 0.5 && !key.Contains("/put/") || live.ContainsKey(mine) || Counted() + count > (int)(maxAnimals * Detailed)) continue;
				for (int k = 0; k < 8; k++)
				{
					double t = 2 * Math.PI * rng.NextDouble(), m = lead.bloom > 0f ? 0.5 * lead.bloom : 0.8 * s.Stats.Spread; ToLatLon(lead, m * Math.Cos(t), m * Math.Sin(t), out double lat, out double lon);
					if (!Stands(b, f, b.TerrainAltitude(lat, lon, true))) continue;
					Spawn(b, f, mine, lat, lon, count, Catalogue.Seed(mine), lead: lead.herd); LiveHerd h = herds[herds.Count - 1]; h.with = key; h.member.With = lead.member; break;
				}
			}
		}

		// is there a herd of this kind in the cell, how big and where: from the cell's own seed, the same whichever way you come
		bool Rolled(CelestialBody b, SpeciesDef s, string key, int la, int lo, double cellDeg, out double lat, out double lon, out int count, out Habitat layer, out System.Random rng)
		{
			rng = new System.Random(Catalogue.Seed(key)); layer = null;
			lat = (la + rng.NextDouble()) * cellDeg; lon = (lo + rng.NextDouble()) * cellDeg;
			double areaKm2 = cellSize * cellSize * Math.Cos(lat * Math.PI / 180) / 1e6;
			count = rng.Next(s.HerdMin, s.HerdMax + 1);
			double roll = rng.NextDouble();
			if (s.Stats.WaterDepth > 0 && !Waterline(b, ref lat, ref lon)) return false;
			double part = Province(b, s, lat, lon);
			return part > 0 && roll < Density(b, s, lat, lon, out layer) * part * densityScale * (player?.density ?? 1) * areaKm2;
		}

		// a hunter lies up beside a herd it can hunt, if its own cell or one next to it has any: a little beyond where they'd notice it
		readonly Dictionary<string, double[]> lairs = new Dictionary<string, double[]>();
		static bool Lies(SpeciesDef s) => s.Stats.Diet == Diet.Predator && s.Stats.Medium == Medium.Land && !s.SeaFloor && s.Stats.WaterDepth <= 0;
		double[] LairOf(CelestialBody b, SpeciesDef s, string key, int la, int lo, double cellDeg, System.Random rng, double lat, double lon)
		{
			if (!lairs.TryGetValue(key, out double[] lair)) lairs[key] = lair = Lair(b, s, la, lo, cellDeg, rng, lat, lon);
			return lair;
		}
		double[] Lair(CelestialBody b, SpeciesDef s, int la, int lo, double cellDeg, System.Random rng, double lat, double lon)
		{
			foreach (SpeciesDef q in catalogue.Species.Where(q => (Ecosystem.Hunts(s, q) || Ecosystem.HuntsWeak(s, q)) && q.Stats.WaterDepth <= 0).OrderBy(q => rng.Next()).ToArray())
				for (int k = 0; k < 9; k++)
				{
					int a = la + (k + 4) % 9 / 3 - 1, o = lo + (k + 4) % 9 % 3 - 1;   // its own cell first
					if (!Rolled(b, q, b.bodyName + "/" + a.ToString(CultureInfo.InvariantCulture) + "/" + o.ToString(CultureInfo.InvariantCulture) + "/" + q.Name, a, o, cellDeg, out double la0, out double lo0, out _, out _, out _)) continue;
					for (int i = 0; i < 8; i++)
					{
						double m = q.Stats.AlertRadius * (1.2 + 0.8 * rng.NextDouble()) / b.Radius * (180 / Math.PI), t = 2 * Math.PI * rng.NextDouble();
						double la1 = la0 + m * Math.Sin(t), lo1 = lo0 + m * Math.Cos(t) / Math.Max(Math.Cos(la0 * Math.PI / 180), 1e-3);
						if (Density(b, s, la1, lo1) > 0) return new[] { la1, lo1 };
					}
				}
			return new[] { lat, lon };
		}

		// round the Space Center every kind of the biome is there: a new game's first drive meets animals
		double Province(CelestialBody b, SpeciesDef s, double lat, double lon)
		{
			double p = Catalogue.Province(s, lat, lon, b.Radius); SpaceCenter sc = SpaceCenter.Instance;
			if (sc == null || sc.cb != b) return p;
			double km = Vector3d.Angle(b.GetRelSurfaceNVector(lat, lon), b.GetRelSurfaceNVector(sc.Latitude, sc.Longitude)) * Math.PI / 180 * b.Radius / 1000;
			return km > 70 ? p : 1 + (p - 1) * Math.Max(0, (km - 60) / 10);
		}

		// a herd of count at lat/lon (key: its cell, for saved deaths)
		// layer: a layer of air it lives in (its herd at a height in it, the flight height over that its top)
		void Spawn(CelestialBody b, SpeciesDef s, string key, double lat, double lon, int count, int seed, Habitat layer = null, double over = 0, Herd lead = null)
		{
			Vis(s);   // put here, a test: its model now
			foreach (SoundDef d in s.Sounds.Values) foreach (string f in d.Files) Clip(f);   // read by the time it is heard
			double ut = Planetarium.GetUniversalTime();
			if (s.Stats.WaterDepth > 0 || BloomSize(s) > 0f) Waterline(b, ref lat, ref lon);   // a bloom near a shore reaches it: most of its light is in the surf
			var h = new LiveHerd { sp = s, body = b, key = key, lat0 = lat, lon0 = lon };
			double floor = double.NaN;
			if (over > 0) h.floor = b.TerrainAltitude(lat, lon) + over;
			if (layer != null && layer.Heights(b.bodyName, out double lo, out double hi))   // near the craft's height (birds are drawn within 1 km of the eye; a layer is km thick), in the layer
			{
				double near = (place?.altitude ?? lo) - s.Stats.FlyHeight + (new System.Random(seed ^ 0x5f3).NextDouble() - 0.5) * 400;
				floor = Math.Max(lo, Math.Min(near, hi - s.Stats.FlyHeight));
				if (!b.hasSolidSurface) h.floor = floor;   // no ground: the layer is its ground, it never comes down
			}
			if (place != null && (b.GetWorldSurfacePosition(lat, lon, b.TerrainAltitude(lat, lon, true)) - place.At).magnitude > 1500) h.grow = 0;   // at a scene start herds are just there
			SpeciesStats stats = s.Stats;
			if (!b.isHomeWorld)
			{
				double at = double.IsNaN(floor) ? Math.Max(0, b.TerrainAltitude(lat, lon)) : floor, air = b.atmosphere ? b.GetDensity(b.GetPressure(at), b.GetTemperature(at)) / 1.225 : 0;
				stats = stats.On(b.GeeASL, air);
				if (air > 0) h.beat = Mathf.Clamp((float)(Math.Sqrt(b.GeeASL) * Math.Pow(air, -0.375)), 0.4f, 2.5f);
			}
			var herd = new Herd(over > 0 ? stats.Within(200) : key.Contains("/gather/") ? stats.Within(0) : stats, count, seed, ut, lead)
			{
				Gravity = b.GeeASL * 9.81, Neck = Vis(s).look == null ? 0 : (Vis(s).look.Length > 1 ? NeckLimit : HeadLimit) * Math.PI / 180,
				Aloft = layer != null || over > 0, Lands = layer != null && b.hasSolidSurface,
				Lift = layer != null && b.hasSolidSurface ? Math.Max(0, floor - Math.Max(b.TerrainAltitude(lat, lon, true), 0)) : 0,   // shortcut: the layer over the ground at the herd's middle; upgrade if herds roam over steep mountains
				Habitable = (x, y) => { ToLatLon(h, x, y, out double a, out double o); return over > 0 || (s.Stats.WaterDepth > 0 ? Stands(b, s, b.TerrainAltitude(a, o, true)) && b.TerrainAltitude(a, o, true) < 15 : Put(h) || lead != null ? Stands(b, s, b.TerrainAltitude(a, o, true)) : Lives(b, s, a, o)); },
				Height = s.Stats.EscapeUphill > 0 || s.Stats.Lookout ? (x, y) => { ToLatLon(h, x, y, out double a, out double o); return b.TerrainAltitude(a, o, true); } : (Func<double, double, double>)null
			};
			if (s.Stats.WaterDepth > 0) { herd.Bed = (x, y) => { ToLatLon(h, x, y, out double a, out double o); return b.TerrainAltitude(a, o, true); }; herd.BedOf = i => h.ground == null ? herd.Bed(herd.A[i].X, herd.A[i].Y) : GroundNow(h, i); }
			herd.Settle();
			for (int i = 0; i < count; i++)
				if (FaunaScenario.Deaths.TryGetValue(key + "#" + i, out double died) && ut - died < s.RegrowTime)
				{
					ref Animal a = ref herd.A[i]; a.Alive = false;
					if (ut - died > Herd.Lies || !FaunaScenario.Bodies.TryGetValue(key + "#" + i, out double[] at)) continue;
					a.Carcass = true; a.Timer = ut - died; a.X = at[0]; a.Y = at[1]; a.Heading = at[2]; a.Left = a.Goal = at[3]; a.Speed = 0;   // its body, where it lay
				}
			// one in ten bigger herds has lost one lately, whether anyone was there or not: which day and when from its seed
			var fate = new System.Random(unchecked(seed + 7919 * (int)(ut / Herd.Lies))); double age = ut % Herd.Lies - fate.NextDouble() * Herd.Lies;
			if (s.Stats.Medium == Medium.Land && s.Stats.Diet == Diet.Grazer && s.Stats.WaterDepth <= 0 && !s.SeaFloor && count >= 10 && fate.NextDouble() < 0.1 && age > 0)
			{
				ref Animal a = ref herd.A[fate.Next(count)];
				if (a.Alive) { a.Alive = false; a.Carcass = true; a.Timer = age; a.Left = a.Goal = 1 - 0.7 * age / Herd.Lies; a.Speed = 0; }
			}
			h.dusty = dustColour.ContainsKey(b.bodyName) && b.atmosphere && b.GetPressure(Math.Max(0, b.TerrainAltitude(lat, lon))) > 0.1 && catalogue.Dusty(b.bodyName, ScienceUtil.GetExperimentBiome(b, lat, lon));
			Project(b, lat, lon, out double ox, out double oy);
			h.member = eco.Add(herd, s, h, ox, oy);
			h.ground = new double[count]; h.sampledX = new double[count]; h.sampledY = new double[count]; h.slopeX = new double[count]; h.slopeY = new double[count]; h.sampledT = new double[count]; h.shownAlt = new float[count]; h.near = new NearModel[count]; h.phase = new float[count];
			h.nests = NewNests(h, seed); Plant(h, seed);
			if (s.Trails > 0) { h.trails = new Trails(h.herd.S, herd.A, s.Trails, seed, herd.Habitable); h.member.OwnsMotion = true; }
			for (int i = 0; i < count; i++) { Sample(h, i); h.phase[i] = Mathf.Repeat(i * 0.618f, 1f); } h.doing = new Doing[count];
			h.lift = new float[count];
			for (int i = 0; i < count; i++) h.shownAlt[i] = (float)h.ground[i];
			if (Planetarium.fetch != null && Planetarium.fetch.Sun != null) Daylight(h);   // a herd met at night starts asleep, not awake for half a second
			if (herd.Lands && herd.Awake) for (int i = 0; i < count; i++) if (herd.A[i].Alive) { herd.A[i].State = AnimalState.Fly; herd.A[i].Z = herd.Lift + s.Stats.FlyHeight; }   // met while awake: up in its layer
			h.school = NewSchool(b, s, lat, lon, seed);
			h.flock = NewFlock(h, seed, over > 0 ? count : 0); herd.Swarm = h.flock != null;
			h.colony = NewColony(h, seed); h.bloom = BloomSize(s); if (h.Rooted) h.member.OwnsMotion = true;
			// colours and sizes: every one a little different (a GPU swarm's on the GPU, Shaders/Variety.cginc); now and then a rare one (not in swarms)
			h.tint = new Vector4[count]; h.size = new float[count];
			for (int i = 0; i < count; i++) h.size[i] = h.school != null || h.flock != null ? 1f : h.sp.Plant ? Variety.PlantSize(Catalogue.Seed(key + "#" + i), i == 0) : herd.Young(i) ? Variety.YoungSize(Catalogue.Seed(key + "#" + i)) : Variety.Size(Catalogue.Seed(key + "#" + i));
			herd.Size = i => h.size[i];
			for (int i = 0; i < count; i++) { float[] t = Variety.Tint(Catalogue.Seed(key + "#" + i), s.ColourVariation); h.tint[i] = h.school != null || h.flock != null ? new Vector4(1, 1, 1, 0) : new Vector4(t[0], t[1], t[2], t[3]); }
			if (h.school == null && h.flock == null && !h.Rooted && (FaunaParams.Rares() || TestRareChance >= 0) && (h.rare = Variety.Rare(seed, count, TestRareChance >= 0 ? TestRareChance : s.RareChance >= 0 ? s.RareChance : FaunaParams.RareChance())) >= 0)
			{ float[] t = Variety.RareTint(s.Name); h.tint[h.rare] = new Vector4(t[0], t[1], t[2], t[3]); }
			// MODEL tint of a model not read by us (a bundle's or a .mu, shared with other species: a variant of ours): on each animal
			// instead of the shared materials; a .glb's is in its own materials already. A swarm's is on its material (SwarmLook)
			double[] mt = SharedTint(s);
			if (mt != null && h.school == null && h.flock == null) for (int i = 0; i < count; i++) h.tint[i] = Vector4.Scale(h.tint[i], new Vector4((float)mt[0], (float)mt[1], (float)mt[2], 1f));
			herds.Add(h); live[key] = h;
			StartBehaviour(h);
		}

		// the bodies lying there, for the save and for when its animals are back in range
		static void KeepBodies(LiveHerd h)
		{
			for (int i = 0; i < h.herd.A.Length; i++) if (h.herd.A[i].Carcass) { Animal a = h.herd.A[i]; FaunaScenario.Bodies[h.key + "#" + i] = new[] { a.X, a.Y, a.Heading, a.Goal }; } else FaunaScenario.Bodies.Remove(h.key + "#" + i);
		}
		internal static void KeepBodies() { if (Instance != null) foreach (LiveHerd h in Instance.herds) KeepBodies(h); }

		void Despawn(int i)
		{
			LiveHerd h = herds[i];
			KeepBodies(h); EndBehaviour(h); ramming.Remove(h); ramRest.Remove(h);
			ReleaseNear(h);
			h.school?.Dispose();
			h.flock?.Dispose(); h.sea?.Dispose();
			DropNests(h);
			eco.Remove(h.member);
			herds.RemoveAt(i); live.Remove(h.key);
		}

		// herds per km² at a spot (0 = can't live there): swimmers need water deep enough for their dive, the rest dry ground
		double Density(CelestialBody b, SpeciesDef s, double lat, double lon) => Density(b, s, lat, lon, out _);
		// layer: the layer of air it lives in there, if that won (then over water or land alike)
		double Density(CelestialBody b, SpeciesDef s, double lat, double lon, out Habitat layer)
		{
			double alt = b.TerrainAltitude(lat, lon, true);
			double d = catalogue.Density(s, b.bodyName, ScienceUtil.GetExperimentBiome(b, lat, lon), alt, lat, s.Stats.Medium != Medium.Water && InClearing(b, lat, lon), () => Slope(b, lat, lon), out Habitat won, d => SeaWithin(b, lat, lon, d));
			layer = won != null && won.Layer && s.Stats.Medium == Medium.Air ? won : null;
			return layer != null || Stands(b, s, alt) ? d : 0;
		}

		static bool Stands(CelestialBody b, SpeciesDef s, double alt) => s.Stats.Medium == Medium.Water ? b.ocean && alt <= -(s.Stats.SwimDepth + s.Stats.DepthRange + 2) : s.SeaFloor ? b.ocean && alt <= -2 : s.Stats.WaterDepth > 0 ? b.ocean && alt >= -s.Stats.WaterDepth : !b.ocean || alt >= 0;

		// degrees, over 30 m
		internal static double Slope(CelestialBody b, double lat, double lon)
		{
			double d = 15 / b.Radius * (180 / Math.PI), o = d / Math.Max(Math.Cos(lat * Math.PI / 180), 1e-3);
			double n = b.TerrainAltitude(lat + d, lon, true) - b.TerrainAltitude(lat - d, lon, true), e = b.TerrainAltitude(lat, lon + o, true) - b.TerrainAltitude(lat, lon - o, true);
			return Math.Atan(Math.Sqrt(n * n + e * e) / 30) * (180 / Math.PI);
		}

		// is there sea within d m of here? Rings at a quarter, half, three quarters and all of d, 16 points each, cached on a 250 m grid.
		// shortcut: an inlet narrower than about 0.4 d between two points of the outer ring is missed, sample finer if creators need it
		static readonly Dictionary<string, bool> seaNear = new Dictionary<string, bool>();
		internal static bool SeaWithin(CelestialBody b, double lat, double lon, double d)
		{
			if (!b.ocean) return false;
			double g = 250 / b.Radius * (180 / Math.PI);
			string key = b.bodyName + " " + Math.Round(lat / g) + " " + Math.Round(lon / g) + " " + d;
			if (seaNear.TryGetValue(key, out bool near)) return near;
			if (seaNear.Count > 100000) seaNear.Clear();
			near = b.TerrainAltitude(lat, lon, true) < 0;
			double cos = Math.Max(Math.Cos(lat * Math.PI / 180), 1e-3);
			for (int r = 1; r <= 4 && !near; r++)
				for (int k = 0; k < 16 && !near; k++)
				{
					double a = k * Math.PI / 8, m = d * r / 4 / b.Radius * (180 / Math.PI);
					near = b.TerrainAltitude(lat + m * Math.Cos(a), lon + m * Math.Sin(a) / cos, true) < 0;
				}
			return seaNear[key] = near;
		}

		// by density, or within a spot chosen for it
		bool Lives(CelestialBody b, SpeciesDef s, double lat, double lon)
		{
			foreach (Habitat h in s.Habitats)
				if (h.Spot != null && string.Equals(h.Body, b.bodyName, StringComparison.OrdinalIgnoreCase) && h.Near(lat, lon, b.Radius) && Stands(b, s, b.TerrainAltitude(lat, lon, true))) return true;
			return Density(b, s, lat, lon) > 0;
		}

		// the space centre and the launch sites (pads, runways, buildings): no land animals there, none walk in.
		// Each a disc: unit vector x, y, z and the cosine of its radius (doubles: a float cosine is ~200 m off at this size).
		readonly Dictionary<CelestialBody, List<double[]>> clearings = new Dictionary<CelestialBody, List<double[]>>();
		bool InClearing(CelestialBody b, double lat, double lon)
		{
			if (!clearings.TryGetValue(b, out List<double[]> l))
			{
				l = new List<double[]>();
				void Add(double a, double o, double r) { a *= Math.PI / 180; o *= Math.PI / 180; l.Add(new[] { Math.Cos(a) * Math.Cos(o), Math.Cos(a) * Math.Sin(o), Math.Sin(a), Math.Cos(r / b.Radius) }); }
				SpaceCenter sc = SpaceCenter.Instance;
				if (sc != null && sc.cb == b) Add(sc.Latitude, sc.Longitude, sc.AreaRadius);   // KSP's own size of it, 1.5 km: buildings and runway
				if (PSystemSetup.Instance != null)
					foreach (LaunchSite s in PSystemSetup.Instance.LaunchSites)
						if (s.Body == b && s.spawnPoints != null)
							foreach (LaunchSite.SpawnPoint p in s.spawnPoints) if (p.latlonaltSet) Add(p.latitude, p.longitude, 800);
				if (sc == null && PSystemSetup.Instance == null) return false;   // not set up yet: ask again later
				clearings[b] = l;
			}
			double la = lat * Math.PI / 180, lo = lon * Math.PI / 180, x = Math.Cos(la) * Math.Cos(lo), y = Math.Cos(la) * Math.Sin(lo), z = Math.Sin(la);
			foreach (double[] c in l) if (x * c[0] + y * c[1] + z * c[2] > c[3]) return true;
			return false;
		}

		void OnKilled(Ecosystem.Member prey, int i, SpeciesDef by)
		{
			var h = (LiveHerd)prey.Tag;
			RecordDeath(h, i);
			h.school?.Kill(i);   // the fish the herd's animal i stands for
			h.flock?.Kill(i);    // or the bird
			FaunaApi.RaiseEaten(h.sp.Name, by.Title, AnimalWorld(h, i));
		}

		void RecordDeath(LiveHerd h, int i)
		{
			FaunaScenario.Deaths[h.key + "#" + i] = Planetarium.GetUniversalTime();
			if (h.near[i] != null && !h.herd.A[i].Carcass) Release(h, i);
		}

		// ---- frames: herd metres <-> planet <-> shared frame ----

		static void ToLatLon(LiveHerd h, double x, double y, out double lat, out double lon)
		{
			double R = h.body.Radius;
			lat = h.lat0 + y / R * (180 / Math.PI);
			lon = h.lon0 + x / (R * Math.Max(Math.Cos(h.lat0 * Math.PI / 180), 1e-3)) * (180 / Math.PI);
		}

		internal static void FromWorld(LiveHerd h, Vector3d world, out double x, out double y)
		{
			double R = h.body.Radius;
			double dlon = Wrap180(h.body.GetLongitude(world) - h.lon0);
			x = dlon * (Math.PI / 180) * R * Math.Cos(h.lat0 * Math.PI / 180);
			y = (h.body.GetLatitude(world) - h.lat0) * (Math.PI / 180) * R;
		}

		void Project(CelestialBody b, double lat, double lon, out double x, out double y)
		{
			x = Wrap180(lon - refLon) * (Math.PI / 180) * b.Radius * Math.Cos(refLat * Math.PI / 180);
			y = (lat - refLat) * (Math.PI / 180) * b.Radius;
		}

		static double Wrap180(double d) { while (d > 180) d -= 360; while (d < -180) d += 360; return d; }

		internal static Vector3d HerdWorld(LiveHerd h, double x, double y)
		{
			ToLatLon(h, x, y, out double lat, out double lon);
			return h.body.GetWorldSurfacePosition(lat, lon, 0);
		}

		internal static Vector3d AnimalWorld(LiveHerd h, int i)
		{
			ToLatLon(h, h.herd.A[i].X, h.herd.A[i].Y, out double lat, out double lon);
			return h.body.GetWorldSurfacePosition(lat, lon, Altitude(h, i));
		}

		// land and air: ground + height above it; water: depth below the surface, kept off the sea floor
		static double Altitude(LiveHerd h, int i) =>
			h.sp.Stats.Medium == Medium.Water ? Math.Max(h.herd.A[i].Z, h.shownAlt[i] + 0.3) : h.sp.Stats.WaterDepth > 0 ? Feet(h, i) : h.shownAlt[i] + h.herd.A[i].Z;

		// ---- ground ----

		// every animal in turn, moving or not: the drawn terrain changes its detail as the camera moves. Between samples the height
		// follows the sampled triangle's slope (exact while the animal stays on it).
		void SampleGround()
		{
			int guard = 0;
			foreach (LiveHerd h in herds) guard += h.herd.A.Length;
			int budget = Math.Max(groundSamplesPerFrame, guard / 100);   // a herd of 10,000 left all others waiting 10 s and more
			while (budget > 0 && guard-- > 0 && herds.Count > 0)
			{
				if (cursorHerd >= herds.Count) { cursorHerd = 0; cursorAnimal = 0; }
				LiveHerd h = herds[cursorHerd];
				if (cursorAnimal >= h.herd.A.Length) { cursorHerd++; cursorAnimal = 0; continue; }
				int i = cursorAnimal++;
				Animal a = h.herd.A[i];
				// moved animals first; one standing still only every 2 s (the terrain's detail changes slowly)
				if (!a.Alive && !a.Carcass || Herd.Dist(a.X - h.sampledX[i], a.Y - h.sampledY[i]) < 0.3 && Time.time - h.sampledT[i] < 2) continue;
				Sample(h, i);
				budget--;
			}
		}

		// land animals and birds stand on the water surface at most; swimmers and sea-floor walkers keep the sea floor
		static bool OnWater(LiveHerd h) => h.body.ocean && h.sp.Stats.Medium != Medium.Water && !h.sp.SeaFloor && h.sp.Stats.WaterDepth <= 0;

		void Sample(LiveHerd h, int i)
		{
			Animal a = h.herd.A[i];
			h.sampledX[i] = a.X; h.sampledY[i] = a.Y; h.sampledT[i] = Time.time;
			ToLatLon(h, a.X, a.Y, out double lat, out double lon);
			CelestialBody b = h.body;
			h.slopeX[i] = h.slopeY[i] = 0;
			if (DrawnGround.Sample(b, lat, lon, out double g, out Vector3d n))
			{
				Vector3d o = HerdWorld(h, 0, 0), up = (b.GetWorldSurfacePosition(lat, lon, 0) - b.position).normalized;
				double nu = Vector3d.Dot(n, up);
				if (nu > 0.2) { h.slopeX[i] = -Vector3d.Dot(n, (HerdWorld(h, 1, 0) - o).normalized) / nu; h.slopeY[i] = -Vector3d.Dot(n, (HerdWorld(h, 0, 1) - o).normalized) / nu; }
			}
			else g = b.TerrainAltitude(lat, lon, true);   // no drawn quad there (yet)
			if (g < 0 && OnWater(h)) { g = 0; h.slopeX[i] = h.slopeY[i] = 0; }
			if (g < h.floor) { g = h.floor; h.slopeX[i] = h.slopeY[i] = 0; }   // in a layer of air: its floor (NaN: never)
			h.ground[i] = g;
		}

		// a near land animal's body on the ground's lie (GroundPlane), every frame: the triangle under it tilted the body by each bump
		// of the mesh whenever it was sampled again, and the legs swung with it (the bear, seen in game 2026-12-10)
		static void SamplePlane(LiveHerd h, int i)
		{
			Animal a = h.herd.A[i];
			GroundPlane(h, i, out Vector3 p0, out Vector3 n);   // p0: the plane over the animal's spot (the mean of four points round it)
			CelestialBody b = h.body;
			Vector3d o = HerdWorld(h, 0, 0), up = ((Vector3d)p0 - b.position).normalized;
			double nu = Vector3d.Dot((Vector3d)n, up);
			if (nu <= 0.2) return;   // a cliff: keep the triangle's
			h.sampledX[i] = a.X; h.sampledY[i] = a.Y; h.sampledT[i] = Time.time;
			h.ground[i] = b.GetAltitude(p0);
			h.slopeX[i] = -Vector3d.Dot((Vector3d)n, (HerdWorld(h, 1, 0) - o).normalized) / nu;
			h.slopeY[i] = -Vector3d.Dot((Vector3d)n, (HerdWorld(h, 0, 1) - o).normalized) / nu;
		}

		// the drawn ground under animal i now, from its last sample and that triangle's slope
		static double GroundNow(LiveHerd h, int i) =>
			h.ground[i] + h.slopeX[i] * (h.herd.A[i].X - h.sampledX[i]) + h.slopeY[i] * (h.herd.A[i].Y - h.sampledY[i]);

		// ---- daylight, threats and the cross-mod API ----

		void Daylight()
		{
			if (Planetarium.fetch == null || Planetarium.fetch.Sun == null) return;
			foreach (LiveHerd h in herds) Daylight(h);
		}

		static void Daylight(LiveHerd h) { double sun = SunUp(h.body, HerdWorld(h, 0, 0)); h.herd.Daylight = Daylight(sun); h.herd.High = sun > Herd.HighSun; }
		static double Daylight(double sun) => Math.Max(0, Math.Min(1, (sun + 0.1) / 0.2));   // night below -6°, full day above +6°
		// the sine of the sun's elevation
		static double SunUp(CelestialBody b, Vector3d p)
		{
			if (Planetarium.fetch == null || Planetarium.fetch.Sun == null) return 1;
			Vector3d sun = Planetarium.fetch.Sun.position;
			return Vector3d.Dot((p - b.position).normalized, (sun - p).normalized);
		}

		// a craft that moves, or hovers, is a threat; a parked one and a Kerbal standing still are not
		static bool Moves(Vessel v)
		{
			double speed = VelocityOf(v).magnitude;
			if (v.isEVA && v.evaController != null && !v.evaController.JetpackDeployed && (v.LandedOrSplashed || v.radarAltitude < 5)) return speed > 0.3;
			return speed > vesselFleeSpeed || !(v.Landed || v.Splashed);
		}

		void VesselThreats()
		{
			foreach (Ecosystem.Member m in eco.Members) m.Herd.ThingKnown = 0;
			foreach (Vessel v in FlightGlobals.VesselsLoaded)   // a quiet craft they know; the kerbal who stands still beside it rather than the craft
			{
				if (v == null || v.mainBody != frameBody || !v.Landed || Moves(v)) continue;
				double known = FaunaScenario.Tame.Of(v.id), wide = v.isEVA ? 0.4 : 0.5 * v.vesselSize.magnitude;
				if (v.isEVA) foreach (Vessel o in FlightGlobals.VesselsLoaded) if (o != null && !o.isEVA && (o.CoMD - v.CoMD).magnitude < 100 + 0.5 * o.vesselSize.magnitude) known = Math.Max(known, FaunaScenario.Tame.Of(o.id) - 0.4);
				if (known < 0.1) continue;
				Project(v.mainBody, v.latitude, v.longitude, out double x, out double y);
				foreach (Ecosystem.Member m in eco.Members)
				{
					Herd h = m.Herd; if (h.S.Medium != Medium.Land || v.isEVA && h.S.Diet == Diet.Predator || h.ThingKnown > 0 && !v.isEVA) continue;
					double hx = x - m.OffsetX, hy = y - m.OffsetY; if (Herd.Dist(hx - h.CentreX, hy - h.CentreY) > Herd.ThingReach + wide + h.S.Spread) continue;
					h.ThingX = hx; h.ThingY = hy; h.ThingWide = wide; h.ThingKnown = known;
				}
			}
			foreach (Vessel v in FlightGlobals.VesselsLoaded)
			{
				if (v == null || v.mainBody != frameBody) continue;
				Project(v.mainBody, v.latitude, v.longitude, out double x, out double y);
				double level = VesselNoise(v), used = FaunaScenario.Tame.Scale(v.id);   // a base they are used to scares them from nearer only
				double up = v.LandedOrSplashed ? 0 : Math.Max(0, v.radarAltitude);
				// heard: engines, rotors and wheels, in air (not in vacuum) or, from a splashed craft, under water
				if (hearing && (player == null || player.hearing))
				{
					if (level > 0 && v.staticPressurekPa / 101.325 > Noise.VacuumAtm) eco.Hear(x, y, level + FaunaScenario.Tame.Quieter(v.id), false, up);
					if (level > 0 && (v.Splashed || v.altitude < 0)) eco.Hear(x, y, level + FaunaScenario.Tame.Quieter(v.id), true);
				}
				// seen: a moving craft (a still one does not scare them)
				double speed = VelocityOf(v).magnitude; bool moving = Moves(v);
				if (v.isEVA && v.evaController != null && !v.evaController.JetpackDeployed && up < 5)
				{
					// a kerbal on foot, jumping or not: walking they look up from a quarter of the alert distance and run from an eighth of
					// the flee distance, running from twice that; one standing still they let be
					double foot = speed > 1.5 ? 2 : 1;
					if (moving && v.altitude > -2) { eco.Threaten(x, y, 8, 0, 0.12 * foot * used); eco.Threaten(x, y, 5, 0, 0.25 * foot * used, true); }
				}
				else if (moving && v.altitude > -2) eco.Threaten(x, y, 8, 0, used, false, up);
				else if (moving) foreach (Ecosystem.Member m in eco.Members)   // under water: only swimmers see it, from nearer the deeper it is over or under them
					if (m.Herd.S.Medium == Medium.Water) m.Herd.Threaten(x - m.OffsetX, y - m.OffsetY, 8, 0, used * Math.Max(0.1, 1 - Math.Abs(-v.altitude - m.Herd.S.SwimDepth) / Math.Max(1, m.Herd.S.FleeRadius)));
				FaunaScenario.Tame.See(v.id, !moving && level <= 0, Planetarium.GetUniversalTime(), v.mainBody.bodyName, v.latitude, v.longitude, v.mainBody.Radius);
			}
		}

		// dB at 1 m: every running engine by kind and thrust, spinning rotors, rolling wheels
		static double VesselNoise(Vessel v)
		{
			double level = 0;
			bool wheels = false;
			foreach (Part p in v.parts)
			{
				if (p == null) continue;
				foreach (PartModule m in p.Modules)
				{
					if (m is ModuleEngines e && e.EngineIgnited && e.finalThrust > 0)
						level = Noise.Add(level, e.engineType == EngineType.Turbine || e.engineType == EngineType.ScramJet ? Noise.Jet(e.finalThrust)
							: e.engineType == EngineType.Piston || e.engineType == EngineType.Electric ? Noise.Propeller(e.finalThrust) : Noise.Rocket(e.finalThrust));
					else if (m is Expansions.Serenity.ModuleRoboticServoRotor r) level = Noise.Add(level, Noise.Rotor(Math.Abs(r.currentRPM)));
					else if (m is ModuleWheelBase) wheels = true;
				}
			}
			if (wheels && v.Landed) level = Noise.Add(level, Noise.Wheels(v.srfSpeed));
			return level;
		}

		internal void Threaten(CelestialBody body, Vector3d at, double radius, double seconds)
		{
			if (body != frameBody || body == null) return;
			Project(body, body.GetLatitude(at), body.GetLongitude(at), out double x, out double y);
			eco.Threaten(x, y, seconds, radius);
		}

		internal double EatWithin(CelestialBody body, Vector3d at, double radius, string predator)
		{
			double mass = 0, altAt = body != null ? body.GetAltitude(at) : 0;
			foreach (LiveHerd h in herds)
			{
				if (h.body != body || h.Rooted) continue;
				FromWorld(h, at, out double x, out double y);
				bool took = false;
				for (int i = 0; i < h.herd.A.Length; i++)
				{
					Animal a = h.herd.A[i];
					if (!a.Alive) continue;
					double dz = altAt - Altitude(h, i);
					if (Math.Sqrt((a.X - x) * (a.X - x) + (a.Y - y) * (a.Y - y) + dz * dz) > radius) continue;
					h.herd.A[i].Alive = false; h.school?.Kill(i); h.flock?.Kill(i);
					RecordDeath(h, i);
					mass += h.sp.Mass;
					took = true;
					FaunaApi.RaiseEaten(h.sp.Name, predator, AnimalWorld(h, i));
				}
				if (took) h.herd.Threaten(x, y, 30, radius + h.sp.Stats.FleeRadius);   // the rest of the herd bolts
			}
			return mass;
		}

		internal bool FindNearest(CelestialBody body, Vector3d at, double radius, out Vector3d where, out double massKg)
		{
			where = Vector3d.zero; massKg = 0;
			double best = radius;
			foreach (LiveHerd h in herds)
			{
				if (h.body != body || h.Rooted) continue;
				for (int i = 0; i < h.herd.A.Length; i++)
				{
					if (!h.herd.A[i].Alive) continue;
					Vector3d p = AnimalWorld(h, i);
					double d = (p - at).magnitude;
					if (d <= best) { best = d; where = p; massKg = h.sp.Mass; }
				}
			}
			return massKg > 0;
		}

		// ---- drawing ----

		// The Deferred mod lights the ground by KSP's picture of the sky: the animals by the same one (KFAmbient in UnderwaterFog.cginc)
		// and what glows by itself does so in the dark: by day a glow map on pale skin shone like neon (_KFDay, 0: night)
		static void SkyLight(bool on)
		{
			Shader.SetGlobalFloat("_KFDay", on && Instance?.place != null && FlightCamera.fetch != null ? (float)Daylight(SunUp(Instance.place.mainBody, FlightCamera.fetch.mainCamera.transform.position)) : 0f);
			float bright = on ? Shader.GetGlobalFloat("deferredAmbientBrightness") : 0f;
			Texture sky = bright > 0f && FlightCamera.fetch != null && FlightCamera.fetch.reflectionProbe != null && FlightCamera.fetch.reflectionProbe.probeComponent != null ? FlightCamera.fetch.reflectionProbe.probeComponent.texture : null;
			if (sky != null) Shader.SetGlobalTexture("_KFSky", sky);
			Shader.SetGlobalVector("_KFSkyHow", sky != null ? new Vector4(bright, Shader.GetGlobalFloat("deferredAmbientTint"), Mathf.Max(0f, Mathf.Log(sky.width, 2f) - 1f), 0f) : Vector4.zero);
		}

		internal static bool TestHidden, TestFar;   // the in-game test: what the far animals cost; all of them drawn as far ones
		void Draw(float dt, bool plantsOnly = false)
		{
			foreach (Visual v in visuals.Values) ClearFar(v);
			SkyLight(true);
			Camera cam = FlightCamera.fetch != null ? FlightCamera.fetch.mainCamera : null;
			Vector3d camPos = cam != null ? (Vector3d)cam.transform.position : Vector3d.zero;
			if (cam != null) GeometryUtility.CalculateFrustumPlanes(cam, frustum);
			// an animal under about 1.5 pixels is not drawn: size / distance below this angle
			float minAngle = cam != null ? 1.5f * cam.fieldOfView * Mathf.Deg2Rad / Mathf.Max(Screen.height, 1) : 0f;
			float tall = cam != null ? 0.5f / Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad) : 0f;   // size / distance -> share of the picture's height
			double fogFar = FogFar();
			nearCandidates.Clear(); double close = nearRange * Detailed;
			foreach (LiveHerd h in herds)
			{
				if (plantsOnly && !h.sp.Plant) continue;
				if (h.school != null) { DrawSchool(h, dt, cam); continue; }
				if (h.flock != null) { DrawFlock(h, dt, cam); continue; }
				if (h.colony != null) { DrawColony(h, dt, cam); continue; }
				if (h.nests != null) { DrawNests(h, dt, cam); continue; }
				if (h.trails != null) Tracks(h, camPos);
				if (h.bloom > 0f) continue;   // seen by its glow alone (Glow)
				CelestialBody b = h.body;
				Vector3d o = HerdWorld(h, 0, 0);
				Vector3 east = ((Vector3)(HerdWorld(h, 1, 0) - o)).normalized, north = ((Vector3)(HerdWorld(h, 0, 1) - o)).normalized;
				Visual vis = visuals[h.sp]; var axes = new Axes(h); double nearest = double.MaxValue;
				h.grow = Mathf.Min(1, h.grow + dt / 4);
				float size = (float)Math.Max(h.sp.Length, h.sp.Height), reach = size * 0.6f + (Shadows ? (float)h.sp.Height * 3f : 0f);   // + its shadow
				for (int i = 0; i < h.herd.A.Length; i++)
				{
					Animal a = h.herd.A[i];
					if (!a.Alive && !a.Carcass) { if (h.near[i] != null) Release(h, i); continue; }
					// a flier's ground reference eases (1 s from 10 m up, none at touchdown): the ground is sampled in turns, and a bird
					// 20 m past its last sample had its height snapped by up to 2 m when the next came (KSP 2026-12-06)
					if (h.near[i] != null && h.near[i].seen && h.sp.Stats.Medium == Medium.Land) SamplePlane(h, i);
					// eased: rocks are looked up again as the herd moves on
					if (h.herd.Posts != null || h.lift[i] > 0) h.lift[i] = Mathf.MoveTowards(h.lift[i], (float)(h.herd.Posts?.Lift(a) ?? 0), 4 * dt);
					double g = GroundNow(h, i) + h.lift[i], lag = h.sp.Stats.Medium == Medium.Air ? Math.Min(1, a.Z / 10) : 0;
					h.shownAlt[i] = lag > 0 ? (float)(h.shownAlt[i] + (g - h.shownAlt[i]) * Math.Min(1, dt / lag)) : (float)g;
					Vector3d p = axes.At(h, i);
					double d = (p - camPos).magnitude; nearest = Math.Min(nearest, d);
					// culling: out of the view (with its shadow) or too small to see, nothing more is worked out for it this frame
					bool seen = cam == null || (d - reach < fogFar && size / Math.Max(d, 1e-3) >= 0.1f * minAngle && GeometryUtility.TestPlanesAABB(frustum, new Bounds((Vector3)p, Vector3.one * (2f * reach))));
					if (h.near[i] != null)
					{
						NearModel m = h.near[i];
						if (m.seen != seen) { m.seen = seen; if (m.anim != null) m.anim.enabled = seen; }   // unseen: the pose freezes, no animation cost
					}
					if (a.Carcass) h.herd.A[i].Watched = seen && d < 500;
					if (!seen) continue;
					Quaternion rot = Rotation(h, i, p, east, north), flat = rot;   // flat: in the ground's plane
					if (h.sp.Plant)
					{
						// it stands upright, sunk as far as its foot would hang out of the slope
						Vector3 up = (Vector3)(p - b.position).normalized, tilt = east * (float)h.slopeX[i] + north * (float)h.slopeY[i];
						flat = Quaternion.FromToRotation(up, up - tilt) * rot; p -= up * (float)Math.Min(0.3 * h.sp.Height, tilt.magnitude * 0.2 * Math.Min(h.sp.Width, h.sp.Length)) * SizeOf(h, i);
					}
					if (a.Carcass && (vis.die == null || vis.prefab == null))
					{
						// no death clip: it keels over onto its side (0.7 s), its flank on the ground
						float down = Mathf.Clamp01((float)a.Timer / 0.7f), roll = 90f * down * down * Mathf.Deg2Rad;
						p += rot * new Vector3(Mathf.Sin(roll) * (float)h.sp.Height * -0.5f, Mathf.Sin(roll) * (float)h.sp.Width * 0.5f, 0f) * SizeOf(h, i);
						rot *= Quaternion.Euler(0f, 0f, -roll * Mathf.Rad2Deg);
					}
					Dust(h, i, a, (Vector3)p, rot, (float)d, dt); if (h.sp.Stats.WaterDepth > 0) Splash(h, i, a, camPos); else if (h.sp.Stats.Breathes > 0) Blow(h, i, a, camPos);
					if (vis.prefab != null && !h.sp.Plant && d < close) nearCandidates.Add(new KeyValuePair<double, KeyValuePair<LiveHerd, int>>(d, new KeyValuePair<LiveHerd, int>(h, i)));
					float share = tall * size / Mathf.Max((float)d, 1e-3f);
					if (d < 150 && a.Z < 0.5 * h.sp.Height && (h.sp.Stats.WaterDepth <= 0 || Feet(h, i) < h.shownAlt[i] + 0.05)) Shade(h, i, (Vector3)axes.At(h, i), flat, h.sp.Stats.WaterDepth > 0 ? 0f : (float)a.Z, (float)d);
					float loom = FromAbove(h.sp) && !h.sp.Plant && minAngle > 0f ? (float)Variety.Loom(1.5 * size / Math.Max(minAngle * d, 1e-6), d) : 1f;
					if (size * loom < minAngle * d) { if (h.near[i] != null) Release(h, i); if (!a.Carcass) Dot(h, i, vis, (Vector3)p, rot, loom); continue; }
					if (h.near[i] != null) { Detail(vis, h.near[i], share); Pose(h, i, (Vector3)p, rot); h.doing[i] = new Doing { clip = h.near[i].clip }; continue; }
					FarOne(h, i, vis, Lods.Pick(share * loom, vis.levels.Count - 1), Matrix4x4.TRS((Vector3)p, rot, Shape(h, i, vis) * (loom * Mathf.Max(h.grow, 0.01f))) * vis.fix, dt, h.sp.Plant ? BittenAt(h, i, vis, (Vector3)p) : default(Vector4));
				}
				// a calm herd beyond 500 m is stepped 20 times a second, beyond 1200 m 10 times: at a walk that is under a third of a pixel a step.
				// Through a long lens it is near
				nearest *= cam != null ? Math.Tan(cam.fieldOfView * Math.PI / 360) / 0.577 : 0;
				h.member.Every = h.behaviour != null || nearest < 500 ? 0 : nearest < 1200 ? 0.05 : 0.1;
			}
			Glow(dt);
			UpdateNear();
			if (!TestHidden) foreach (Visual v in visuals.Values) DrawFar(v, Shadows ? ShadowCastingMode.On : ShadowCastingMode.Off, drawLayer);
			DrawDots(place?.mainBody);
			if (contact != null) { DrawAll(contact, shades, ShadowCastingMode.Off, drawLayer, false); shades.Clear(); }
		}

		// the dim patch on the ground under a body (Contact.shader): fainter the higher it is, and from 100 m to 150 m
		static List<DrawPart> contact; static bool contactTried;
		static readonly List<Drawn> shades = new List<Drawn>();
		static bool Patches()
		{
			if (!contactTried)
			{
				contactTried = true;
				Material m = Shaders?.LoadAsset<Material>("Contact");   // null (an older bundle): none
				if (m != null) contact = new List<DrawPart> { Part(new Mesh { vertices = new[] { new Vector3(-0.5f, 0, -0.5f), new Vector3(-0.5f, 0, 0.5f), new Vector3(0.5f, 0, 0.5f), new Vector3(0.5f, 0, -0.5f) }, triangles = new[] { 0, 1, 2, 0, 2, 3 }, bounds = new Bounds(Vector3.zero, Vector3.one) }, new[] { m }, Matrix4x4.identity) };
			}
			return contact != null;
		}
		static void Shade(LiveHerd h, int i, Vector3 p, Quaternion rot, float z, float d)
		{
			if (!Patches()) return;
			float k = SizeOf(h, i) * h.grow * (h.sp.Plant ? Grown(h, i) : 1f), dark = 0.5f * (1 - z / (0.5f * (float)h.sp.Height)) * Mathf.Clamp01(3 - d / 50);
			shades.Add(new Drawn { at = Matrix4x4.TRS(p - rot * Vector3.up * z, rot, new Vector3((h.sp.Stats.Medium == Medium.Air ? 0.3f * (float)h.sp.Length : Mathf.Max((float)h.sp.Width, 0.3f * (float)h.sp.Length)) * 1.7f, 1, (float)h.sp.Length * 1.15f) * k), tint = new Vector4(dark, 0, 0, 0) });
		}

		// one far animal, put with those in the same pose and level of detail
		static void FarOne(LiveHerd h, int i, Visual vis, int level, Matrix4x4 m, float dt, Vector4 cut = default(Vector4))
		{
			var at = new Drawn { at = m, pose = cut, tint = h.tint != null ? h.tint[i] : new Vector4(1, 1, 1, 0) };
			float speed = 0f;
			string clip = vis.flips.Count > 0 || vis.levels.Count > 1 ? Clip(h, i, vis, null, level, out speed) : null;
			Level now = vis.levels[level];
			if (now.poses != null)
			{
				if (h.herd.A[i].Carcass && vis.die != null && now.flips.ContainsKey(vis.die)) { clip = vis.die; speed = 0f; }
				if (clip == null) { clip = vis.idle != null && now.flips.ContainsKey(vis.idle) ? vis.idle : now.flips.First().Key; speed = 0f; }
				if (clip == vis.graze || clip == vis.idle) speed *= 0.9f + 0.2f * Mathf.Repeat(i * 0.618f, 1f);   // each at its own pace, as close up
				at.pose = PoseOf(ref h.doing[i], now, clip, clip == vis.walk && speed == 0f ? vis.standPhase : h.phase[i], dt, clip == vis.rest || clip == vis.die ? 0.8f : 0.35f);
				h.phase[i] = Mathf.Repeat(h.phase[i] + dt * speed / SizeOf(h, i) / Mathf.Max(now.flips[clip].length, 0.05f), 1f);   // a bigger one's longer strides: fewer a second
				ref Doing d = ref h.doing[i]; at.moved = d.frame == Time.frameCount - 1 && d.level == now;
				at.was = d.at; at.poseWas = d.pose; d.at = at.at; d.pose = at.pose; d.level = now; d.frame = Time.frameCount;
				now.draw.Add(at); return;
			}
			if (h.herd.A[i].Carcass && vis.die != null && vis.Far(level, vis.die) is Level dead) dead.flips[vis.die].draw[0].Add(at);
			else if (clip != null && speed > 0f && vis.Far(level, clip) is Level lv)   // standing: the idle pose
			{
				Flip flip = lv.flips[clip];
				if (clip == vis.graze) speed *= 0.9f + 0.2f * Mathf.Repeat(i * 0.618f, 1f);   // each at its own pace, as close up
				h.phase[i] = Mathf.Repeat(h.phase[i] + dt * speed / SizeOf(h, i) / Mathf.Max(flip.length, 0.05f), 1f);   // a bigger one's longer strides: fewer a second
				flip.draw[(int)(h.phase[i] * flip.frames.Length) % flip.frames.Length].Add(at);
			}
			else vis.levels[level].draw.Add(at);
		}

		static void DrawFar(Visual v, ShadowCastingMode sc, int layer)
		{
			foreach (Level lv in v.levels)
			{
				DrawAll(lv.parts, lv.draw, sc, layer, true, lv);
				if (lv.poses == null) foreach (Flip f in lv.flips.Values)
					for (int k = 0; k < f.frames.Length; k++) DrawAll(f.frames[k], f.draw[k], sc, layer);
			}
		}

		static void ClearFar(Visual v)
		{
			foreach (Level lv in v.levels)
			{
				lv.draw.Clear();
				foreach (Flip f in lv.flips.Values) if (f.draw != null) foreach (List<Drawn> l in f.draw) l.Clear();
			}
		}

		// ---- GPU fish schools ----

		static ComputeShader schoolCompute;
		static Shader schoolShader;
		static bool schoolTried;
		readonly Vector4[] schoolThreats = new Vector4[16], schoolThreatVel = new Vector4[16];

		// a catch from a GPU school counts only if that fish really is at the predator's jaws now (its last read position moved on
		// by its velocity): the logic's copy of the fish can be a moment old, and a fish that dodged is not eaten
		// the same for a stooping bird and a GPU flock: within its reach (its own length) of where that bird is now. A flock not stepped: the logic decides
		bool ConfirmStrike(LiveHerd o, int ci, LiveHerd q, int qi)
		{
			Vector4[] last = q.flock.Last, vel = q.flock.LastVel; float age = Time.time - q.flock.LastTime;
			if (last == null || age > 2f) return true;
			if (qi >= last.Length || last[qi].w < 0.5f) return false;
			Vector3 bird = (Vector3)last[qi] + (last[qi].w < 1.5f && vel != null && qi < vel.Length ? (Vector3)vel[qi] * age : Vector3.zero);
			return (SchoolFrame(q).MultiplyPoint3x4(bird) - (Vector3)AnimalWorld(o, ci)).magnitude < 1.2f * (float)o.sp.Length;
		}

		bool ConfirmCatch(Ecosystem.Member predator, int ci, Ecosystem.Member prey, int qi)
		{
			var q = (LiveHerd)prey.Tag; var o = (LiveHerd)predator.Tag;
			if (q != null && q.flock != null) return ConfirmStrike(o, ci, q, qi);
			if (q == null || q.school == null) return true;
			if (q.school.Last == null || Time.time - q.school.LastTime > 2f) {
				SchoolUnseen++;
				Camera view = FlightCamera.fetch != null ? FlightCamera.fetch.mainCamera : null;
				if (MissInfo.Count < 12 && view != null) MissInfo.Add("taken unseen: readback " + (q.school.Last == null ? "never" : (Time.time - q.school.LastTime).ToString("F1") + " s old") + ", that school's centre " + (SchoolFrame(q).MultiplyPoint3x4(q.school.Centre) - view.transform.position).magnitude.ToString("F0") + " m from the camera, its herd's spot " + (HerdWorld(q, 0, 0) - (Vector3d)view.transform.position).magnitude.ToString("F0") + " m");
				return true;
			}   // a school out of sight isn't stepped: nobody sees it, the logic decides
			Vector4[] last = q.school.Last, vel = q.school.LastVel;
			if (o == null || last == null || qi >= last.Length || last[qi].w < 0.5f) return false;
			Vector3 fish = (Vector3)last[qi] + (vel != null && qi < vel.Length ? (Vector3)vel[qi] * (Time.time - q.school.LastTime) : Vector3.zero);
			Vector3 fishWorld = SchoolFrame(q).MultiplyPoint3x4(fish);
			Animal a = o.herd.A[ci];
			Vector3d c = AnimalWorld(o, ci), e = HerdWorld(o, 1, 0) - HerdWorld(o, 0, 0), nn = HerdWorld(o, 0, 1) - HerdWorld(o, 0, 0);
			Vector3 jaws = (Vector3)(c + (e.normalized * Math.Cos(a.Heading) + nn.normalized * Math.Sin(a.Heading)) * (0.5 * o.sp.Length));
			// the fish within a third of its length of its snout or the front of its body (from the middle to the snout)
			Vector3 mid = (Vector3)c, seg = jaws - mid;
			float along = Mathf.Clamp01(Vector3.Dot(fishWorld - mid, seg) / Mathf.Max(seg.sqrMagnitude, 1e-4f));
			bool got = (fishWorld - (mid + seg * along)).magnitude < 0.33f * (float)o.sp.Length;
			if (got) SchoolCatches++; else SchoolMisses++;
			if (!got && MissInfo.Count < 8 && SchoolMisses % 20 == 1)   // a few of the misses, spread out: why it missed
			{
				Vector3d logicFish = q.body.GetWorldSurfacePosition(0, 0, 0);
				ToLatLon(q, q.herd.A[qi].X, q.herd.A[qi].Y, out double la, out double lo);
				logicFish = q.body.GetWorldSurfacePosition(la, lo, q.herd.A[qi].Z);
				MissInfo.Add("fish-to-snout " + (fishWorld - jaws).magnitude.ToString("F2") + " m, fish-to-middle " + (fishWorld - mid).magnitude.ToString("F2") + " m, depth fish " + (-q.body.GetAltitude(fishWorld)).ToString("F1") + " / predator " + (-q.body.GetAltitude(mid)).ToString("F1") + " m, logic fish vs real " + ((Vector3)logicFish - fishWorld).magnitude.ToString("F2") + " m, readback age " + (Time.time - q.school.LastTime).ToString("F2") + " s, predator speed " + a.Speed.ToString("F1"));
			}
			return got;
		}
		internal static int SchoolCatches, SchoolMisses, SchoolUnseen;   // read by the in-game test
		internal static readonly List<string> MissInfo = new List<string>();

		// a GPU school for a swimmer whose MODEL has school = N (and a graphics card with compute shaders): N fish of the species' length
		// at its swimming depth, around the herd's spot; its dive kept a metre off the sea floor there. Null: drawn as a plain herd.
		// how many of it the graphics card draws as one swarm (MODEL flock, school); 0: herds
		static int SwarmSize(SpeciesDef s) => s.Stats.Medium != Medium.Land && int.TryParse(s.Model?.Get(s.Stats.Medium == Medium.Water ? "school" : "flock") ?? "", NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) ? Math.Min(n, s.Stats.Medium == Medium.Air ? 65536 : 524288) : 0;

		static bool SchoolReady()
		{
			if (!schoolTried)
			{
				schoolTried = true;
				AssetBundle ab = SwarmsRun ? Shaders : null;
				schoolCompute = ab?.LoadAsset<ComputeShader>("FishSchoolCompute");
				schoolShader = ab?.LoadAsset<Shader>("FishSchoolShader");
				if (schoolShader != null && !schoolShader.isSupported) schoolShader = null;   // stock bundle is d3d11 only: OpenGL and Metal (stock Linux, Mac) get herds
				if (schoolCompute == null || schoolShader == null) Debug.LogWarning("[KerbinFauna] fish schools off (compute shaders " + SystemInfo.supportsComputeShaders + ", school shaders in fauna.bundle " + (schoolCompute != null && schoolShader != null) + "): those swimmers are drawn as herds");
			}
			return schoolCompute != null && schoolShader != null;
		}

		static void SeeThrough(Material m, SwarmModel s) { if (s.Cutoff > 0f) { m.EnableKeyword("_ALPHATEST_ON"); m.SetFloat("_Cutoff", s.Cutoff); } }

		static FishSchool MakeSchool(SpeciesDef s, Visual v, int count, int seed, float depth, float range)
		{
			var fs = new FishSchool(schoolCompute, schoolShader, count, (float)s.Length, seed) { Depth = depth, DepthRange = range };
			SwarmLook(fs.Material, s);
			if (v.swarm == null) return fs;
			fs.Cruise = (float)s.Stats.WalkSpeed; fs.Burst = Mathf.Max((float)s.Stats.RunSpeed, fs.Cruise); fs.HomeRadius = Mathf.Max(fs.HomeRadius, 1.5f * fs.Radius);
			fs.UseModel(v.swarm.Levels, v.swarm.Pixels, v.swarm.Colour, null); SeeThrough(fs.Material, v.swarm);
			fs.Material.SetColor("_Color", v.swarm.Mean); fs.Material.SetColor("_Belly", v.swarm.Mean); fs.Material.SetColor("_Glow", Color.black);
			return fs;
		}

		FishSchool NewSchool(CelestialBody b, SpeciesDef s, double lat, double lon, int seed)
		{
			int count = SwarmSize(s); Visual v = visuals[s];
			if (s.Stats.Medium != Medium.Water || count <= 0 || v.noSwarm != null || !SchoolReady()) return null;
			double floor = -b.TerrainAltitude(lat, lon, true);
			float depth = (float)s.Stats.SwimDepth, range = Mathf.Clamp((float)(floor - 1 - s.Stats.SwimDepth) / 2f, 0.5f, (float)s.Stats.DepthRange);
			FishSchool fs = MakeSchool(s, v, count, seed, depth, range);
			// the nearer fish: the species' own model in levels of detail (<asset>_school_<k> in its bundle, finest first), each used down to
			// the size on screen in MODEL schoolPixels (measured: work/kk KFFishRig), with its body's textures
			string bundlePath = s.Model.Get("bundle"), asset = s.Model.Get("asset"), px = s.Model.Get("schoolPixels");
			AssetBundle mb = bundlePath != null && asset != null && px != null ? Bundle(bundlePath) : null;
			var lods = new List<Mesh>(); var sizes = new List<float>();
			if (mb != null)
				foreach (string p in px.Split(','))
				{
					Mesh m = mb.LoadAsset<Mesh>(asset + "_school_" + lods.Count);
					if (m == null) break;
					lods.Add(m); sizes.Add(float.Parse(p.Trim(), CultureInfo.InvariantCulture));
				}
			if (lods.Count > 0)
			{
				Material body = null; int most = -1;
				foreach (SkinnedMeshRenderer r in mb.LoadAsset<GameObject>(asset).GetComponentsInChildren<SkinnedMeshRenderer>(true))
					if (r.sharedMesh != null && r.sharedMesh.vertexCount > most) { most = r.sharedMesh.vertexCount; body = r.sharedMaterial; }
				fs.UseModel(lods.ToArray(), sizes.ToArray(), body?.mainTexture, body != null && body.HasProperty("_EmissionMap") ? body.GetTexture("_EmissionMap") : null);
			}
			Debug.Log("[KerbinFauna] " + s.Name + ": school of " + count + " fish, " + s.Length.ToString("F2", CultureInfo.InvariantCulture) + " m, depth " + depth.ToString("F0", CultureInfo.InvariantCulture) + " +- " + range.ToString("F1", CultureInfo.InvariantCulture) + " m (sea floor " + floor.ToString("F0", CultureInfo.InvariantCulture) + " m)");
			return fs;
		}

		// the school frame (x east, y north, z up, metres from the herd's spot at sea level) to world, rebuilt every frame (floating
		// origin); what scares it: craft and Kerbals in the water within reach. Steps at its own rate, culled and drawn on the GPU.
		void DrawSchool(LiveHerd h, float dt, Camera cam)
		{
			Matrix4x4 toWorld = SchoolFrame(h);
			// the herd's logic animals stand where the first of its fish really are (refreshed twice a second): predators hunting the
			// herd go for the school, and a kill takes that fish (OnKilled)
			// and swim as they do: hunters aim ahead of a fish and close in on it by its speed (with the position alone every fish
			// looked still: KSP 2026-12-05, the pack closed at 1.5 m/s on fish fleeing at 4)
			Vector4[] last = h.school.Last, lastVel = h.school.LastVel;
			float age = Time.time - h.school.LastTime;
			if (last != null)
				for (int i = 0; i < h.herd.A.Length && i < last.Length; i++)
				{
					ref Animal a = ref h.herd.A[i];
					if (!a.Alive) continue;
					if (last[i].w < 0.5f) { a.Alive = false; continue; }
					Vector4 v = lastVel != null && i < lastVel.Length ? lastVel[i] : Vector4.zero;
					a.X = last[i].x + v.x * age; a.Y = last[i].y + v.y * age; a.Z = last[i].z + v.z * age;
					a.Heading = Math.Atan2(v.y, v.x); a.Speed = Math.Sqrt(v.x * v.x + v.y * v.y); a.VZ = v.z;
				}
			// only a school the camera could see is stepped and drawn: within the fog under water, a kilometre above it
			float far = (float)Math.Min(FogFar(), 1000.0);
			if (cam == null || (toWorld.MultiplyPoint3x4(h.school.Centre) - cam.transform.position).magnitude > far + 2f * h.school.HomeRadius) return;
			int n = 0;
			float reach = h.school.HomeRadius + 60f;
			foreach (Vessel v in FlightGlobals.VesselsLoaded)
			{
				if (n >= schoolThreats.Length || v.mainBody != h.body || v.altitude > 0.5) continue;
				Vector3 local = toWorld.inverse.MultiplyPoint3x4((Vector3)v.GetWorldPos3D());
				if (local.magnitude > reach) continue;
				float size = v.isEVA ? 1f : Mathf.Max(2f, v.vesselSize.magnitude * 0.5f);
				schoolThreatVel[n] = toWorld.inverse.MultiplyVector((Vector3)VelocityOf(v));
				schoolThreats[n++] = new Vector4(local.x, local.y, local.z, Moves(v) ? (8f + 2f * size) * (float)FaunaScenario.Tame.Scale(v.id) : 1f + size);   // scared from 10 m (a Kerbal) to more for big craft; a still one they swim round
			}
			bool predatorsNear = false;
			// water predators near it: each a threat, scaring from about four of its lengths (a 1.6 m clapclap: 10 m)
			foreach (LiveHerd o in herds)
			{
				if (o.body != h.body || o.sp.Stats.Medium != Medium.Water || o.sp.Stats.Diet != Diet.Predator) continue;
				for (int i = 0; i < o.herd.A.Length && n < schoolThreats.Length; i++)
				{
					if (!o.herd.A[i].Alive) continue;
					Vector3 local = toWorld.inverse.MultiplyPoint3x4((Vector3)AnimalWorld(o, i));
					if (local.magnitude > reach) continue;
					Animal a = o.herd.A[i];
					schoolThreatVel[n] = new Vector4((float)(Math.Cos(a.Heading) * a.Speed), (float)(Math.Sin(a.Heading) * a.Speed), (float)a.VZ, 0);   // herd and school frames both east/north
					schoolThreats[n++] = new Vector4(local.x, local.y, local.z, 4f + 4f * (float)o.sp.Length);
					predatorsNear = true;
				}
			}
			h.school.SummaryEvery = predatorsNear ? 0.1f : 0.5f;   // hunted: the predators see where the fish really are, ten times a second
			h.school.Advance(dt, schoolThreats, n, schoolThreatVel);
			h.school.Draw(toWorld, cam, far, drawLayer, ShadowCastingMode.Off);   // fish shadows: barely seen under water, double the cost
		}

		internal Matrix4x4 TestFrame(LiveHerd h) => SchoolFrame(h);
		static Matrix4x4 SchoolFrame(LiveHerd h)
		{
			Vector3d o = HerdWorld(h, 0, 0);
			Vector3 east = ((Vector3)(HerdWorld(h, 1, 0) - o)).normalized, north = ((Vector3)(HerdWorld(h, 0, 1) - o)).normalized;
			Vector3 up = ((Vector3)(o - h.body.position)).normalized;
			return new Matrix4x4(east, north, up, new Vector4((float)o.x, (float)o.y, (float)o.z, 1f));
		}

		// ---- GPU bird flocks ----

		static ComputeShader flockCompute;
		static Shader flockShader;
		static bool flockTried;
		static readonly Dictionary<Mesh, Vector3[]> bakedPerches = new Dictionary<Mesh, Vector3[]>();   // a tree model's perch spots, its own space
		readonly Vector4[] flockThreats = new Vector4[16];

		static bool FlockReady()
		{
			if (!flockTried)
			{
				flockTried = true;
				AssetBundle ab = SwarmsRun ? Shaders : null;
				flockCompute = ab?.LoadAsset<ComputeShader>("BirdFlockCompute");
				flockShader = ab?.LoadAsset<Shader>("BirdFlockShader");
				if (flockShader != null && !flockShader.isSupported) flockShader = null;   // stock bundle is d3d11 only: OpenGL and Metal (stock Linux, Mac) get herds
				BirdFlock.ShadowShader = ab?.LoadAsset<Shader>("BirdShadowShader");   // null (an older bundle): no soft shadows
				if (flockCompute == null || flockShader == null) Debug.LogWarning("[KerbinFauna] bird flocks off (compute shaders " + SystemInfo.supportsComputeShaders + ", flock shaders in fauna.bundle " + (flockCompute != null && flockShader != null) + "): those fliers are drawn as herds");
			}
			return flockCompute != null && flockShader != null;
		}

		// a variant's colour on a model shared with other species (a bundle's or a .mu): r, g, b, or null
		static double[] SharedTint(SpeciesDef s) { double[] t = s.Model?.Get("glb") == null ? Catalogue.Vec(s.Model?.Get("tint")) : null; return t != null && t.Length == 3 ? t : null; }

		// a swarm's colour variation and a variant's colour (Shaders/Variety.cginc)
		static void SwarmLook(Material m, SpeciesDef s)
		{
			m.SetFloat("_Vary", (float)s.ColourVariation);
			double[] t = SharedTint(s);
			if (t != null) m.SetColor("_Tint", new Color((float)t[0], (float)t[1], (float)t[2], 1f));
		}

		static BirdFlock MakeFlock(SpeciesDef s, Visual v, int count, int seed, BirdFlock.GroundFn ground, BirdFlock.PerchFn perches, bool airborne, float startHeight = float.NaN)
		{
			SpeciesStats st = s.Stats; bool lands = v.swarm == null || v.swarm.Lands && st.Flight != Flight.Always;
			var f = new BirdFlock(flockCompute, flockShader, count, (float)s.Length, seed, ground, perches, airborne || !lands, startHeight)
			{
				Cruise = (float)st.FlySpeed, MinSpeed = (float)st.MinFlySpeed, MaxSpeed = (float)Math.Max(st.RunSpeed, 1.3 * st.FlySpeed), Accel = (float)st.Accel, Climb = (float)st.ClimbRate,
				FlyHeight = (float)st.FlyHeight, HomeRadius = (float)Math.Min(st.Range * 0.4, 200), WalkSpeed = (float)st.WalkSpeed, Wingbeat = v.swarm != null ? (float)Herd.Wingbeat(s.Mass, v.swarm.Span) / v.swarm.Beats : (float)Herd.Wingbeat(s.Mass, s.Width)
			};
			SwarmLook(f.Material, s);
			if (v.swarm == null) return f;
			f.Lands = lands; f.UseModel(v.swarm.Levels[0], v.swarm.Vat, v.swarm.Colour); f.ModelPixels = v.swarm.Pixels; f.ClipSeconds = v.swarm.Seconds; f.WalkSpeed = v.swarm.Walk;
			f.Material.SetColor("_Color", v.swarm.Mean); SeeThrough(f.Material, v.swarm);
			return f;
		}

		// a GPU flock for a flier whose MODEL has flock = N (and a graphics card with compute shaders): N birds of the species' size and
		// flight round the herd's spot, on the ground as KSP draws it. Null: drawn as a plain herd.
		// birds > 0: a migrating flock of that many, in the air (FaunaWorld.Migration.cs)
		BirdFlock NewFlock(LiveHerd h, int seed, int birds = 0)
		{
			SpeciesDef s = h.sp;
			int count = birds;
			if (s.Stats.Medium != Medium.Air || count <= 0 && (count = SwarmSize(s)) <= 0 || !visuals.ContainsKey(s) || visuals[s].noSwarm != null || !FlockReady()) return null;   // not loaded yet: no swarm this time
			CelestialBody b = h.body;
			// the ground in the flock frame (SchoolFrame): the drawn terrain's height over the home point's tangent plane; water: its
			// surface, and no landing there
			BirdFlock.GroundFn ground = (float x, float y, out float z) =>
			{
				ToLatLon(h, x, y, out double lat, out double lon);
				if (!DrawnGround.Sample(b, lat, lon, out double g, out _)) g = b.TerrainAltitude(lat, lon, true);
				bool dry = !(b.ocean && g < 0), aloft = !double.IsNaN(h.floor);   // a layer of air: its floor, never a landing
				if (aloft) { g = Math.Max(g, h.floor); dry = false; }
				Vector3d o = HerdWorld(h, 0, 0);
				z = (float)Vector3d.Dot(b.GetWorldSurfacePosition(lat, lon, dry || aloft ? g : 0) - o, (o - b.position).normalized);
				return dry;
			};
			// branches to land on: Parallax's trees round the spot (ParallaxTrees), nearest first. Each tree model's spots a bird can
			// stand on are baked once (BirdFlock.BakePerches, a 0.25 m grid in the model's space) and moved with each tree; the ones at
			// least 1.5 m over the ground count. A few birds to each tree (BirdFlock.SpreadPerches), a bird and a half apart.
			float step = Mathf.Max((float)s.Length * 1.5f, 0.25f);
			var perchRng = new System.Random(seed);
			BirdFlock.PerchFn perches = (Vector2 c, float radius, Vector3[] into) =>
			{
				Matrix4x4 toWorld = SchoolFrame(h), toLocal = toWorld.inverse;
				ground(c.x, c.y, out float cz);
				var trees = ParallaxTrees.Near(toWorld.MultiplyPoint3x4(new Vector3(c.x, c.y, cz)), radius);
				int most = Math.Max(60, into.Length / 30);   // 60 trees for a small flock, about 15 birds to a tree for a big one
				if (trees.Count > most) trees.RemoveRange(most, trees.Count - most);
				var spots = new List<Vector3[]>();
				foreach (var t in trees)
				{
					if (!bakedPerches.TryGetValue(t.Key, out Vector3[] local)) bakedPerches[t.Key] = local = BirdFlock.BakePerches(t.Key, 0.25f);
					Vector3 foot = toLocal.MultiplyPoint3x4(t.Value.MultiplyPoint3x4(Vector3.zero));
					if (!ground(foot.x, foot.y, out float gz)) continue;   // the ground once a tree, not under each spot: hundreds of trees for a big flock
					var mine = new List<Vector3>();
					foreach (Vector3 l in local)
					{
						Vector3 q = toLocal.MultiplyPoint3x4(t.Value.MultiplyPoint3x4(l));
						if (q.z - gz >= 1.5f) mine.Add(q);
					}
					if (mine.Count > 0) spots.Add(mine.ToArray());
				}
				int n = BirdFlock.SpreadPerches(spots, step, into, perchRng);
				Debug.Log("[KerbinFauna] " + s.Name + " flock looks for branches within " + radius.ToString("F0", CultureInfo.InvariantCulture) + " m: " + spots.Count + " trees with perches (Parallax " + ParallaxTrees.Seen + "), " + n + " branches (up to twice the birds: the rest free to hop to)");
				return n;
			};
			bool up = !double.IsNaN(h.floor);
			// a migrating swarm's or a test roost's frame has no herd (KSP 2026-12-16: every migration flock failed here)
			bool high = h.member != null && h.herd.Lands && h.herd.Awake;   // a layer flock met while awake: up there already
			double lift = h.member != null ? h.herd.Lift : 0;
			BirdFlock f = MakeFlock(s, visuals[s], count, seed, ground, up ? null : perches, birds > 0 || up || high, high ? (float)(lift + s.Stats.FlyHeight) : float.NaN);   // in the air: no branches 10 km down
			if (up) f.Lands = false;
			f.FlyHeight += (float)lift;   // a layer over ground: it cruises up there
			// the near birds: the species' model and its clips as vertex animation (<asset>_flock, <asset>_flock_vat), its body's colour
			// the treetops it cruises over: the tallest Parallax tree round it, its model's top over the ground at its foot
			f.CanopyAt = (Vector2 c, float radius) =>
			{
				Matrix4x4 toLocal = SchoolFrame(h).inverse;
				ground(c.x, c.y, out float cz);
				float top = 0;
				foreach (var t in ParallaxTrees.Near(SchoolFrame(h).MultiplyPoint3x4(new Vector3(c.x, c.y, cz)), radius))
				{
					Vector3 foot = toLocal.MultiplyPoint3x4(t.Value.MultiplyPoint3x4(Vector3.zero));
					if (!ground(foot.x, foot.y, out float gz)) continue;
					Bounds bb = t.Key.bounds;
					for (int k = 0; k < 8; k++)
						top = Mathf.Max(top, toLocal.MultiplyPoint3x4(t.Value.MultiplyPoint3x4(bb.center + Vector3.Scale(bb.extents, new Vector3(k % 2 * 2 - 1, k / 2 % 2 * 2 - 1, k / 4 * 2 - 1)))).z - gz);
				}
				return top;
			};
			string bundlePath = s.Model.Get("bundle"), asset = s.Model.Get("asset");
			AssetBundle mb = bundlePath != null && asset != null ? Bundle(bundlePath) : null;
			Mesh mesh = mb?.LoadAsset<Mesh>(asset + "_flock");
			Texture2D vat = mb?.LoadAsset<Texture2D>(asset + "_flock_vat");
			GameObject prefab = mb?.LoadAsset<GameObject>(asset);
			SkinnedMeshRenderer body = prefab != null ? prefab.GetComponentInChildren<SkinnedMeshRenderer>(true) : null;
			if (mesh != null && vat != null) f.UseModel(mesh, vat, body != null && body.sharedMaterial != null ? body.sharedMaterial.mainTexture : null);
			string px = s.Model.Get("flockPixels");   // the model's levels of detail (its submeshes), each from this wingspan on screen
			if (px != null) f.ModelPixels = Array.ConvertAll(px.Split(','), p => float.Parse(p.Trim(), CultureInfo.InvariantCulture));
			else if (visuals[s].swarm == null && s.Model.Get("flock") != null) Debug.LogWarning("[KerbinFauna] " + s.Name + ": no flock model in its bundle (" + asset + "_flock): the far birds only");
			Debug.Log("[KerbinFauna] " + s.Name + ": flock of " + count + " birds, " + s.Length.ToString("F2", CultureInfo.InvariantCulture) + " m, wingbeat " + f.Wingbeat.ToString("F1", CultureInfo.InvariantCulture) + " Hz, " + (f.Now != BirdFlock.Mode.Landed ? "in the air" : f.Perched > 0 ? "landed, " + f.Perched + " on branches" : "on the ground"));
			return f;
		}

		// what scares the flock: craft and Kerbals within its reach (a Kerbal from 15 m, craft from further the bigger they are), and
		// predators on land or in the air; then it steps, and is drawn. Out of sight it isn't stepped: the logic decides.
		void DrawFlock(LiveHerd h, float dt, Camera cam)
		{
			BirdFlock f = h.flock;
			Matrix4x4 toWorld = SchoolFrame(h);
			// the herd's logic animals stand where the first of its birds really are (predators hunt those; a kill takes that bird)
			Vector4[] last = f.Last, lastVel = f.LastVel;
			float age = Time.time - f.LastTime;
			// what only the logic knows (a noise heard, a threat from another mod): its animals bolting sends the flock up
			foreach (Animal a in h.herd.A) if (a.Alive && a.State == AnimalState.Flee) { f.ScareUp(); break; }
			if (h.herd.Lands) f.Lands = !h.herd.Awake;   // a layer flock: up while awake, down while asleep
			if (f.Lands && !h.herd.Awake && f.Now == BirdFlock.Mode.Landed) f.ModeLeft = Mathf.Max(f.ModeLeft, 30f);   // asleep they stay down
			if (last != null)
				for (int i = 0; i < h.herd.A.Length && i < last.Length; i++)
				{
					ref Animal a = ref h.herd.A[i];
					if (!a.Alive) continue;
					if (last[i].w < 0.5f) { a.Alive = false; continue; }
					Vector4 v = last[i].w < 1.5f && lastVel != null && i < lastVel.Length ? lastVel[i] : Vector4.zero;
					a.X = last[i].x + v.x * age; a.Y = last[i].y + v.y * age;
					a.Z = Math.Max(last[i].z + v.z * age - f.GroundHeight((float)a.X, (float)a.Y), 0);
					if (v.x != 0 || v.y != 0) a.Heading = Math.Atan2(v.y, v.x);
					a.Speed = Math.Sqrt(v.x * v.x + v.y * v.y); a.VZ = v.z;
				}
			float far = (float)Math.Min(FogFar(), 1000.0);   // a 0.7 m wingspan is under a pixel past 800 m
			if (cam == null || (toWorld.MultiplyPoint3x4(f.Centre) - cam.transform.position).magnitude > far + 2f * f.HomeRadius) { f.HideShade(); return; }
			float reach = f.HomeRadius + 100f;
			Matrix4x4 toLocal = toWorld.inverse;
			int n = CraftThreats(f, h.body, toLocal, reach, false); bool stooped = false;
			foreach (LiveHerd o in herds)
			{
				if (o.body != h.body || o.sp.Stats.Medium == Medium.Water || o.sp.Stats.Diet != Diet.Predator) continue;
				for (int i = 0; i < o.herd.A.Length && n < flockThreats.Length; i++)
				{
					if (!o.herd.A[i].Alive || o.herd.A[i].State == AnimalState.Rest) continue;   // a sleeping hunter scares nobody
					Vector3 local = toLocal.MultiplyPoint3x4((Vector3)AnimalWorld(o, i));
					float scare = 6f + 6f * (float)o.sp.Length;
					if (Ecosystem.Hunts(o.sp, h.sp) && o.herd.A[i].State == AnimalState.Chase && o.sp.Stats.Medium == Medium.Air) stooped = true;
					// a bird of prey soaring high over a flock on its patch is no threat yet; in the air the flock parts round it
					if (new Vector2(local.x, local.y).magnitude <= reach && (f.Now == BirdFlock.Mode.Flying || local.z - f.GroundHeight(local.x, local.y) < scare)) flockThreats[n++] = new Vector4(local.x, local.y, local.z, scare);
				}
			}
			f.SummaryEvery = stooped ? 0.1f : 0.5f;   // stooped on: the hunter sees where the birds really are
			f.Advance(dt, flockThreats, n);
			SunFor(f, toWorld);
			f.Draw(toWorld, cam, far, drawLayer);
		}

		// the sun for a flock's soft shadow (BirdFlock.Shade): its direction in the flock frame, its size seen from the flock
		static void SunFor(BirdFlock f, Matrix4x4 toWorld)
		{
			if (Planetarium.fetch == null || Planetarium.fetch.Sun == null) { f.SunDir = Vector3.zero; return; }
			CelestialBody sun = Planetarium.fetch.Sun;
			Vector3d d = sun.position - (Vector3d)toWorld.MultiplyPoint3x4(f.Centre);
			f.SunDir = toWorld.inverse.MultiplyVector((Vector3)d.normalized);
			f.SunSize = (float)(2 * sun.Radius / d.magnitude);
		}

		// craft and Kerbals near the flock into flockThreats (from 0): how many. A faster craft is on them sooner, about 2 s of warning more,
		// up to 30 m/s: past that they see it no sooner, so a fast plane gets into a flock before it is up (bird strikes);
		// one high over a flock on its patch is no threat (inAir: a flock up there, as a migrating one, fears one at its own height)
		int CraftThreats(BirdFlock f, CelestialBody body, Matrix4x4 toLocal, float reach, bool inAir)
		{
			int n = 0;
			foreach (Vessel v in FlightGlobals.VesselsLoaded)
			{
				if (n >= flockThreats.Length || v.mainBody != body) continue;
				Vector3 local = toLocal.MultiplyPoint3x4((Vector3)v.GetWorldPos3D());
				float scare = (v.isEVA ? 15f : 20f + 3f * v.vesselSize.magnitude + Math.Min(2f * (float)VelocityOf(v).magnitude, 60f)) * (float)FaunaScenario.Tame.Scale(v.id);
				if (!Moves(v)) { if (f.Now != BirdFlock.Mode.Flying) continue; scare = v.isEVA ? 2f : 2f + 0.5f * v.vesselSize.magnitude; }   // still: they only fly round it
				if (new Vector2(local.x, local.y).magnitude > reach + scare || !inAir && local.z - f.GroundHeight(local.x, local.y) > scare) continue;   // across the ground: the frame's z is height over sea level
				flockThreats[n++] = new Vector4(local.x, local.y, local.z, scare);
			}
			return n;
		}

		// With the camera under water, KSP's shaders blend every pixel toward the ocean's fog colour by distance (UnderwaterFog sets
		// the body's values as shader globals): the blend reaches its full oceanMaxAlbedoFog (stock 95 %) at 1 / oceanAlbedoDistanceScalar
		// (stock 100 m). Past that an animal is fog colour: not drawn. Above water: no limit.
		public static double FogFar()
		{
			FlightCamera fc = FlightCamera.fetch;
			CelestialBody b = FlightGlobals.currentMainBody;
			if (fc == null || b == null || !b.ocean || fc.cameraAlt >= 0 || MapView.MapIsEnabled || b.oceanAlbedoDistanceScalar <= 0) return double.PositiveInfinity;
			return 1.0 / b.oceanAlbedoDistanceScalar;
		}

		static readonly Vector4[] tintBatch = new Vector4[1023], poseBatch = new Vector4[1023];
		static readonly MaterialPropertyBlock nearProps = new MaterialPropertyBlock();
		static readonly MaterialPropertyBlock tintsProps = new MaterialPropertyBlock(), tintProps = new MaterialPropertyBlock();   // instanced (an array), one by one
		static void DrawAll(List<DrawPart> parts, List<Drawn> draw, ShadowCastingMode sc, int layer, bool lit = true, Level lv = null, Camera only = null)
		{
			if (draw.Count == 0) return;
			foreach (MaterialPropertyBlock b in new[] { tintsProps, tintProps }) { b.SetVector("_PoseSize", lv?.poses != null ? lv.poseSize : Vector4.zero); if (lv?.poses != null) b.SetTexture("_Poses", lv.poses); }
			foreach (DrawPart part in parts)
				for (int sub = 0; sub < part.mats.Length && sub < part.mesh.subMeshCount; sub++)
				{
					Material mat = part.mats[sub];
					if (mat == null) continue;
					if (part.instanced)
					{
						try
						{
							for (int start = 0; start < draw.Count; start += batch.Length)
							{
								int n = Math.Min(batch.Length, draw.Count - start);
								for (int k = 0; k < n; k++) { batch[k] = draw[start + k].at * part.local; tintBatch[k] = draw[start + k].tint; poseBatch[k] = draw[start + k].pose; }
								tintsProps.SetVectorArray("_Tint", tintBatch); tintsProps.SetVectorArray("_Pose", poseBatch);
								Graphics.DrawMeshInstanced(part.mesh, sub, mat, batch, n, tintsProps, sc, lit, layer, only);
							}
							continue;
						}
						catch (Exception e)
						{
							// a shader without an instancing variant: draw one by one from now on
							Debug.LogWarning("[KerbinFauna] instanced drawing failed (" + e.Message + "), drawing singly");
							part.instanced = false;
						}
					}
					foreach (Drawn d in draw) { tintProps.SetVector("_Tint", d.tint); tintProps.SetVector("_Pose", d.pose); Graphics.DrawMesh(part.mesh, d.at * part.local, mat, layer, only, sub, tintProps, sc, lit); }
				}
		}

		static Quaternion Rotation(LiveHerd h, int i, Vector3d p)
		{
			Vector3d o = HerdWorld(h, 0, 0);
			return Rotation(h, i, p, ((Vector3)(HerdWorld(h, 1, 0) - o)).normalized, ((Vector3)(HerdWorld(h, 0, 1) - o)).normalized);
		}

		static Quaternion Rotation(LiveHerd h, int i, Vector3d p, Vector3 east, Vector3 north)
		{
			Animal a = h.herd.A[i];
			Vector3 up = (Vector3)(p - h.body.position).normalized;
			// on the ground the body lies in the ground's plane, so every foot touches it, uphill and down; a flier levels out over its first
			// half wingspan of height (switched at once, it snapped by the whole slope lifting off a hillside: 41 deg, 2026-12-23)
			float lean = h.sp.Stats.WaterDepth > 0 ? Mathf.Clamp01(1 - (float)((Feet(h, i) - h.shownAlt[i]) / (0.5 * h.sp.Length))) : h.sp.Plant ? 0 : h.sp.Stats.Medium == Medium.Land ? 1 : h.sp.Stats.Medium == Medium.Air ? Mathf.Clamp01(1 - 2 * (float)a.Z / Mathf.Max((float)h.sp.Width, 0.1f)) : 0;
			up = (up - (east * (float)h.slopeX[i] + north * (float)h.slopeY[i]) * lean).normalized;
			Vector3 fwd = Vector3.ProjectOnPlane(east * (float)Math.Cos(a.Heading) + north * (float)Math.Sin(a.Heading), up).normalized;
			// pitch with the climb, bank into the turn (tan bank = sideways acceleration / g)
			double pitch = h.sp.Stats.Medium == Medium.Land ? 0 : Math.Max(a.State == AnimalState.Chase ? -60 : -35, Math.Min(35, Math.Atan2(a.VZ, Math.Max(a.Speed, Math.Max(0.5, h.sp.Stats.MinFlySpeed))) * Mathf.Rad2Deg));   // at most 35 deg, as the flock; speed floored at stall: lifting off slow, each small change of climb swung the body up to 22 deg in a frame
			double bank = Bank(h.sp, a);
			return Quaternion.LookRotation(fwd, up) * Quaternion.Euler((float)-pitch, 0f, (float)-bank);
		}

		// a flier's bank, as far as the lower wingtip clears the ground (sin bank * half span <= height): it was switched on whole at
		// 0.3 m and the body snapped up to 12 deg in a frame lifting off in a turn
		internal static double Bank(SpeciesDef sp, Animal a)
		{
			if (sp.Stats.Medium != Medium.Air || a.Z <= 0) return 0;
			double tip = Math.Asin(Math.Min(1, 2 * a.Z / Math.Max(sp.Width, 0.1))) * Mathf.Rad2Deg;
			return Math.Max(-tip, Math.Min(tip, Math.Atan(a.Speed * a.YawRate / 9.81) * Mathf.Rad2Deg));
		}

		// after the animations: root motion taken back out
		void LateUpdate()
		{
			if (!faunaOn || nearCandidates.Count == 0) return;
			Clock[3].Start();
			// clips with root motion: take the travel back out, weighted as the clips are blended (the animal itself moves the model)
			foreach (LiveHerd h in herds)
				for (int i = 0; i < h.near.Length; i++)
				{
					NearModel m = h.near[i];
					if (m != null) { StayPut(m, visuals[h.sp]); if (m.seen && !FlightDriver.Pause) Look(h, i, m, visuals[h.sp], Mathf.Min(Time.deltaTime, 0.1f)); }
				}
			Clock[3].Stop();
		}

		static void StayPut(NearModel m, Visual vis)
		{
			if (m.rootBones == null || m.anim == null) return;
			foreach (var kv in m.rootBones)
			{
				AnimationState st = m.anim[kv.Key];
				if (st == null || !st.enabled || st.weight <= 0f) continue;
				float frac = st.length > 0f ? Mathf.Repeat(st.time / st.length, 1f) : 0f;
				kv.Value.localPosition -= vis.rootMotion[kv.Key].Value * (frac * st.weight);
			}
		}

		// the ground a near animal stands on: one plane through the drawn ground half a body length ahead, behind and to each side.
		// The drawn triangles jump in height and tilt at every edge (Parallax's bumps); the plane keeps only the ground's lie.
		static void GroundPlane(LiveHerd h, int i, out Vector3 p0, out Vector3 n)
		{
			Animal a = h.herd.A[i];
			CelestialBody b = h.body;
			// at least the strider's span (about 1 m each way): under a small animal half its length is a few dozen cm, and the plane
			// tilted with every bump of the terrain mesh there
			double r = Math.Max(0.5 * h.sp.Length, 1.0), c = Math.Cos(a.Heading), s = Math.Sin(a.Heading);
			var p = new Vector3[4];
			for (int k = 0; k < 4; k++)
			{
				double f = k == 0 ? r : k == 1 ? -r : 0, side = k == 2 ? r : k == 3 ? -r : 0;   // ahead, behind, left, right
				ToLatLon(h, a.X + f * c - side * s, a.Y + f * s + side * c, out double lat, out double lon);
				if (!DrawnGround.Sample(b, lat, lon, out double g, out _)) g = b.TerrainAltitude(lat, lon, true);
				if (g < 0 && OnWater(h)) g = 0;
				p[k] = (Vector3)b.GetWorldSurfacePosition(lat, lon, g);
			}
			p0 = (p[0] + p[1] + p[2] + p[3]) * 0.25f;
			n = Vector3.Cross(p[0] - p[1], p[2] - p[3]).normalized;
			if (Vector3.Dot(n, p0 - (Vector3)b.position) < 0) n = -n;
		}

		// the nearest animals (up to nearMax, within nearRange) get a full animated model; the rest stay instanced
		void UpdateNear()
		{
			nearCandidates.Sort((p, q) => p.Key.CompareTo(q.Key));
			int keep = TestFar ? 0 : Math.Min(nearCandidates.Count, (int)Math.Ceiling(nearMax * Detailed));
			for (int k = 0; k < keep; k++) { LiveHerd h = nearCandidates[k].Value.Key; (h.keep ?? (h.keep = new int[h.near.Length]))[nearCandidates[k].Value.Value] = Time.frameCount; }
			foreach (LiveHerd h in herds)
				for (int i = 0; i < h.near.Length; i++)
					if (h.near[i] != null && (h.keep == null || h.keep[i] != Time.frameCount)) Release(h, i);
			for (int k = 0; k < keep; k++)
			{
				LiveHerd h = nearCandidates[k].Value.Key; int i = nearCandidates[k].Value.Value;
				if (h.near[i] != null) continue;
				Visual vis = visuals[h.sp];
				NearModel m = vis.pool.Count > 0 ? vis.pool.Pop() : MakeNear(vis);
				m.go.SetActive(true); m.clip = null; m.seen = true;
				if (m.anim != null) m.anim.enabled = true;   // it may have been paused out of view before it went back to the pool
				h.near[i] = m;   // posed from the next frame on; drawn instanced this frame
				nearProps.SetVector("_Tint", h.tint[i]); foreach (Renderer r in m.go.GetComponentsInChildren<Renderer>()) r.SetPropertyBlock(nearProps);   // its colour close up too
			}
		}

		static NearModel MakeNear(Visual vis)
		{
			GameObject go = Instantiate(vis.prefab);
			foreach (Collider c in go.GetComponentsInChildren<Collider>(true)) Destroy(c);   // animals never collide with craft
			foreach (Rigidbody r in go.GetComponentsInChildren<Rigidbody>(true)) Destroy(r);
			foreach (Transform t in go.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = drawLayer;
			// KSP's reflection probe (500 m round the craft, full of sky) lights only these, never the instanced far tier: an animal turned
			// 27-44 % darker and lost a blue film where it changed tiers (work/kk/fauna-tools/lod-light.ps1)
			foreach (Renderer r in go.GetComponentsInChildren<Renderer>(true)) r.reflectionProbeUsage = ReflectionProbeUsage.Off;
			var nm = new NearModel { go = go, anim = go.GetComponentInChildren<Animation>() };
			// the bundle's renderer-based culling stops a model whose bounds look off screen (cm-scaled rigs): near models always animate
			if (nm.anim != null) nm.anim.cullingType = AnimationCullingType.AlwaysAnimate;
			if (vis.rootMotion.Count > 0)
			{
				nm.rootBones = new Dictionary<string, Transform>();
				foreach (Transform t in go.GetComponentsInChildren<Transform>(true))
					foreach (var kv in vis.rootMotion) if (t.name == kv.Value.Key) nm.rootBones[kv.Key] = t;
			}
			return nm;
		}

		// an animated model's level of detail; a fifth smaller before it goes coarser, so it doesn't flicker at the border
		static void Detail(Visual vis, NearModel m, float share)
		{
			int n = vis.levels.Count - 1, level = Math.Min(Lods.Pick(share, n), Math.Max(m.level, Lods.Pick(share * 1.2f, n)));
			if (level == m.level) return;
			Lods.Apply(m.go, vis.levels[level].meshes); m.level = level;
		}

		static void Release(LiveHerd h, int i)
		{
			NearModel m = h.near[i];
			h.near[i] = null;
			if (m == null || m.go == null) return;
			m.go.SetActive(false);
			visuals[h.sp].pool.Push(m);
		}

		void ReleaseNear(LiveHerd h) { for (int i = 0; i < h.near.Length; i++) if (h.near[i] != null) Release(h, i); }

		static void Pose(LiveHerd h, int i, Vector3 p, Quaternion rot) => Pose(h, i, p, rot, visuals[h.sp]);
		static void Pose(LiveHerd h, int i, Vector3 p, Quaternion rot, Visual vis)
		{
			NearModel m = h.near[i];
			float k = SizeOf(h, i);
			Matrix4x4 w = Matrix4x4.TRS(p, rot, Shape(h, i, vis)) * vis.fix;
			m.go.transform.SetPositionAndRotation(w.MultiplyPoint3x4(Vector3.zero), w.rotation);
			m.go.transform.localScale = w.lossyScale;
			if (m.anim == null) return;
			Animal dead = h.herd.A[i];
			if (dead.Carcass)
			{
				// the death clip by the time since the kill, held at its end; without one the pose freezes and the body keels over (Draw)
				string last = vis.die != null && m.anim[vis.die] != null ? vis.die : vis.idle ?? vis.walk;
				if (last == null || m.anim[last] == null) return;
				Ground(m, vis, p, rot, last, m.clip == null, k);
				if (m.clip != last) { m.anim.CrossFade(last, m.clip == null ? 0f : 0.15f); m.clip = last; }
				m.anim[last].speed = 0f;
				m.anim[last].time = last == vis.die ? Mathf.Min((float)dead.Timer, m.anim[last].length * 0.999f) : 0f;
				return;
			}
			string clip = Clip(h, i, vis, m.anim, 0, out float speed);
			if (clip == null) return;
			// a take-off is played once, from the ground; still low when it ends, or in the air already: it flaps
			if (clip == vis.takeoff && (m.clip == vis.fly || m.clip == vis.glide || m.clip == vis.land || m.clip == clip && m.anim[clip].normalizedTime > 0.98f)) { clip = vis.fly; speed = vis.flapPlay * h.beat; }
			Ground(m, vis, p, rot, clip, m.clip == null, k);
			// standing about, each keeps its own time: its own start in the clip and 0.9 to 1.1 of its pace (a herd dipped its heads in step)
			bool lies = clip == vis.rest && vis.restHold >= 0f, own = !lies && clip != vis.walk && (clip == vis.idle || clip == vis.graze || clip == vis.eat || clip == vis.rest);
			float beat = own ? Mathf.Repeat(k * 97f + i * 0.618f, 1f) : 0f;
			// come near it goes on where the far one was in the clip, and the other way round
			if (m.clip != clip) { if (lies || clip == vis.takeoff || clip == vis.land || m.clip != null && m.clip == vis.takeoff) m.anim[clip].normalizedTime = 0f; else if (m.clip == null) m.anim[clip].normalizedTime = h.phase[i]; else m.anim[clip].normalizedTime = own ? beat : h.phase[i]; m.anim.CrossFade(clip, m.clip != null && m.clip == vis.land ? 0.6f : 0.3f); m.clip = clip; }   // down: the wings take longer to fold
			else h.phase[i] = Mathf.Repeat(m.anim[clip].normalizedTime, 1f);
			m.anim[clip].speed = own ? speed * (0.9f + 0.2f * beat) : speed / k;   // a bigger one's longer strides: fewer a second for the same speed
			if (clip == vis.rest && vis.restHold >= 0f && m.anim[clip].normalizedTime >= vis.restHold) { m.anim[clip].speed = 0f; m.anim[clip].normalizedTime = vis.restHold; }   // lain down: stays down
			if (speed == 0f && clip == vis.walk) m.anim[clip].normalizedTime = vis.standPhase;   // standing on the walk clip: its level-feet pose
		}

		// the clip's own height (Visual.lift), reached over the 0.3 s in which the clips blend
		// its size; a body that has been eaten from falls in, down to six tenths of its height (one that keeled over lies on its side)
		static Vector3 Shape(LiveHerd h, int i, Visual vis)
		{
			float k = SizeOf(h, i); Animal a = h.herd.A[i];
			if (!a.Carcass) return Vector3.one * k;
			float low = 0.6f + 0.4f * (float)a.Left;
			return vis.die == null ? new Vector3(low, 1f, 1f) * k : new Vector3(1f, low, 1f) * k;
		}

		internal static float SizeOf(LiveHerd h, int i) => h.size != null ? h.size[i] : 1f;

		static void Ground(NearModel m, Visual vis, Vector3 at, Quaternion rot, string clip, bool first, float k = 1f)
		{
			vis.lift.TryGetValue(clip, out Vector2 to);
			if (first) { m.lift = to; m.liftPace = 0f; }
			else if (m.clip != clip) m.liftPace = (to - m.lift).magnitude / 0.3f;
			m.lift = Vector2.MoveTowards(m.lift, to, m.liftPace * Time.deltaTime);
			Transform t = m.go.transform; Quaternion tilt = rot * Quaternion.Euler(m.lift.y, 0f, 0f) * Quaternion.Inverse(rot);
			t.SetPositionAndRotation(at + tilt * (t.position - at) + rot * Vector3.up * m.lift.x * k, tilt * t.rotation);
		}

		// which clip an animal plays and how fast: a near model's, of those it has, or (null) of those the far tier has at that level
		static string Clip(LiveHerd h, int i, Visual vis, Animation near, int level, out float speed)
		{
			bool has(string c) => near != null ? near[c] != null : vis.Far(level, c) != null;
			Animal a = h.herd.A[i];
			string clip; speed = 1f;
			if ((Herd.Airborne(a) || a.Z > 0 && a.VZ > 0.1) && vis.fly != null)   // leaving the ground it flaps from the first centimetre (it floated up standing)
			{
				// near the ground going up or down: take-off / landing; descending: glide; otherwise flap
				if (a.Z < 3 && a.VZ > 0.3 && vis.takeoff != null && has(vis.takeoff)) clip = vis.takeoff;   // the far tier has neither: it flaps
				else if (a.Z < 3 && a.State == AnimalState.Land && vis.land != null && has(vis.land)) clip = vis.land;
				else
				{
					// a big flier (span 2 m or more) soars: it glides while it isn't climbing and has speed in hand, and flaps to climb
					// or when slow; a small one flaps all the time
					bool soar = h.sp.Width >= 2 && a.VZ < 0.5 && a.Speed >= h.herd.S.MinFlySpeed * 1.1;
					clip = (a.VZ < -0.3 || soar) && vis.glide != null ? vis.glide : vis.fly;
				}
				if (clip == vis.fly) speed = vis.flapPlay * h.beat;
			}
			else if (h.sp.Stats.Medium == Medium.Water && vis.swim != null)
			{
				clip = vis.swim;
				speed = Mathf.Clamp((float)(Math.Max(a.Speed, 0.2) / vis.walkClipSpeed), 0.3f, 4f);   // tail beat from swimming speed
			}
			else if (Herd.Afloat(h.herd.S, a) && !h.herd.S.Sinks && (a.Speed > 0.1 || a.State != AnimalState.Graze))
			{
				clip = vis.swim ?? vis.walk;   // it paddles: the feet slip in the water; afloat on the spot it treads slowly
				speed = Mathf.Clamp((float)(a.Speed / 0.6 / vis.walkClipSpeed), 0.4f, 2f);
			}
			else if (a.Speed > Math.Min(0.2, 0.5 * h.herd.S.WalkSpeed))   // slow walkers (bul 0.17 m/s) slid along in their idle under a flat 0.2
			{
				bool running = vis.run != null && a.Speed > (h.herd.S.WalkSpeed + h.herd.S.TrotSpeed) * (h.herd.Playing(i) ? 0.33 : 0.5);   // the species' own gaits, not the clips'
				clip = a.State == AnimalState.Stalk && vis.stalk != null ? vis.stalk : running ? vis.run : vis.walk;
				speed = Mathf.Clamp((float)(a.Speed / (running ? vis.runClipSpeed : vis.walkClipSpeed)), 0.3f, Mathf.Max(3f, (float)vis.runPlay * 1.25f));   // feet match the ground speed (the gaits keep it near 1; planted feet cover the rest)
			}
			else if (Math.Abs(a.YawRate) > TurnStepRate && a.State != AnimalState.Rest && h.sp.Stats.Medium == Medium.Land && vis.walk != null)
			{
				// turning on the spot: it steps round (walk clip), the feet travelling at the turn rate times half its length
				clip = vis.walk;
				speed = Mathf.Clamp((float)(Math.Abs(a.YawRate) * h.sp.Length * 0.5 / vis.walkClipSpeed), 0.3f, 1.5f);
			}
			else
				switch (a.State)
				{
					case AnimalState.Rest: clip = vis.rest ?? vis.idle; break;
					case AnimalState.Alert: clip = vis.alert ?? vis.idle; break;
					case AnimalState.Eat: clip = vis.eat ?? vis.graze ?? vis.idle; break;
					case AnimalState.Graze: clip = a.Scan > 0 ? vis.idle ?? vis.graze : vis.graze ?? vis.idle; break;   // its look round, head up
					default: clip = h.herd.Duelling(i) ? vis.alert ?? vis.idle : vis.idle; break;   // rivals stand up to each other
				}
			// a clip the model lacks: idle, else the walk held still while standing (a few models have only a walk)
			if (clip == null || !has(clip))
			{
				bool standing = a.Speed <= 0.2;
				clip = vis.idle != null && has(vis.idle) ? vis.idle : vis.walk;
				if (clip == null || !has(clip)) return null;
				if (standing && clip == vis.walk) speed = 0f;
			}
			return clip;
		}


		// ---- config helpers (a bad value keeps the default) ----

		static void D(ConfigNode n, string k, ref double v) { if (n.HasValue(k) && double.TryParse(n.GetValue(k), NumberStyles.Float, CultureInfo.InvariantCulture, out double r)) v = r; }
		static void I(ConfigNode n, string k, ref int v) { if (n.HasValue(k) && int.TryParse(n.GetValue(k), NumberStyles.Integer, CultureInfo.InvariantCulture, out int r)) v = r; }
		static void B(ConfigNode n, string k, ref bool v) { if (n.HasValue(k) && bool.TryParse(n.GetValue(k), out bool r)) v = r; }
	}

	/// <summary>Saves which animals were eaten (cell key # index -> universal time), so the same herd is short until it regrows; and the Bestiary.</summary>
	[KSPScenario(ScenarioCreationOptions.AddToAllGames, GameScenes.FLIGHT, GameScenes.SPACECENTER, GameScenes.TRACKSTATION)]
	public sealed class FaunaScenario : ScenarioModule
	{
		internal static readonly Dictionary<string, double> Deaths = new Dictionary<string, double>();
		internal static readonly Dictionary<string, double[]> Bodies = new Dictionary<string, double[]>();   // of those: where it lies in its herd's frame (x, y, heading) and the share of it left
		internal static readonly Habituation Tame = new Habituation();   // how used the animals are to each craft

		public override void OnLoad(ConfigNode node)
		{
			Deaths.Clear(); Bodies.Clear(); Tame.Clear();
			foreach (string t in node.GetValues("tame")) Tame.Load(t);
			foreach (ConfigNode d in node.GetNodes("DEATH"))
				if (double.TryParse(d.GetValue("ut"), NumberStyles.Float, CultureInfo.InvariantCulture, out double ut) && d.GetValue("animal") != null)
				{
					Deaths[d.GetValue("animal")] = ut;
					if (Catalogue.Vec(d.GetValue("body")) is double[] at && at.Length == 4) Bodies[d.GetValue("animal")] = at;
				}
			Bestiary.Forget();
			foreach (string m in node.GetValues("moment")) Bestiary.Moments.Add(m);
			foreach (ConfigNode n in node.GetNodes("BESTIARY"))
			{
				if (string.IsNullOrEmpty(n.GetValue("species"))) continue;
				BestiaryEntry e = Bestiary.Get(n.GetValue("species"));
				foreach (string m in n.GetValues("met")) e.Met.Add(m);
				bool.TryParse(n.GetValue("camera"), out e.Camera); bool.TryParse(n.GetValue("inPerson"), out e.InPerson);
				e.Note = n.GetValue("note");
				double.TryParse(n.GetValue("shot"), NumberStyles.Float, CultureInfo.InvariantCulture, out e.Shot);
				bool.TryParse(n.GetValue("rare"), out e.Rare);
			}
		}

		public override void OnSave(ConfigNode node)
		{
			double now = Planetarium.GetUniversalTime(); FaunaWorld.KeepBodies();
			foreach (var kv in Deaths)
			{
				if (now - kv.Value > 1e7) continue;   // long regrown: forget (any regrowTime under ~460 Kerbin days)
				ConfigNode d = node.AddNode("DEATH");
				d.AddValue("animal", kv.Key);
				d.AddValue("ut", kv.Value.ToString("R", CultureInfo.InvariantCulture));
				if (now - kv.Value < Herd.Lies && Bodies.TryGetValue(kv.Key, out double[] at)) d.AddValue("body", string.Join(", ", Array.ConvertAll(at, x => x.ToString("R", CultureInfo.InvariantCulture))));
			}
			foreach (string t in Tame.Save(id => FlightGlobals.FindVessel(id) != null)) node.AddValue("tame", t);
			foreach (string m in Bestiary.Moments) node.AddValue("moment", m);
			foreach (var kv in Bestiary.Entries)
			{
				ConfigNode n = node.AddNode("BESTIARY");
				n.AddValue("species", kv.Key);
				foreach (string m in kv.Value.Met) n.AddValue("met", m);
				n.AddValue("camera", kv.Value.Camera); n.AddValue("inPerson", kv.Value.InPerson);
				if (kv.Value.Note != null) n.AddValue("note", kv.Value.Note);
				if (kv.Value.Rare) n.AddValue("rare", true);
				if (kv.Value.Shot > 0) n.AddValue("shot", kv.Value.Shot.ToString("R", CultureInfo.InvariantCulture));
			}
		}
	}
}
