// Game side of Kerbin Fauna: reads the catalogue (Logic/Catalogue.cs), spawns herds in deterministic cells round the active craft
// by biome, runs the ecosystem (Logic/Ecosystem.cs), keeps animals on the ground and draws them: animated models near the
// camera, instanced static meshes further out. Animals are never Parts or Vessels and have no colliders.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using KerbinFauna.Logic;
using UnityEngine;
using UnityEngine.Rendering;

namespace KerbinFauna
{
	[KSPAddon(KSPAddon.Startup.Flight, false)]
	public sealed class FaunaWorld : MonoBehaviour
	{
		internal static FaunaWorld Instance;

		// ---- settings (FAUNA_SETTINGS) ----
		static bool faunaOn = true, shadows = true, hearing = true;
		static double cellSize = 1000, spawnRadius = 2500, despawnRadius = 3500, raycastRange = 300, nearRange = 150, vesselFleeSpeed = 3, densityScale = 1;
		static int maxAnimals = 400, groundSamplesPerFrame = 24, drawLayer = 15, nearMax = 30;
		static HashSet<string> disabledBodies = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

		// ---- loaded once per game ----
		static Catalogue catalogue;
		static Dictionary<SpeciesDef, Visual> visuals;
		static readonly Dictionary<string, AssetBundle> bundles = new Dictionary<string, AssetBundle>(StringComparer.OrdinalIgnoreCase);

		sealed class DrawPart { public Mesh mesh; public Material[] mats; public Matrix4x4 local; public bool instanced; }

		sealed class Visual
		{
			public GameObject prefab;   // null: no animated near tier
			public readonly List<DrawPart> parts = new List<DrawPart>();
			public Matrix4x4 fix = Matrix4x4.identity;   // model space -> animal space (feet at 0, +Z forward), incl. scale/rotation
			public string idle, walk, run, graze, rest, alert, eat, fly, glide, takeoff, land, swim;
			public double walkClipSpeed = 1.3, runClipSpeed = 10;
			public readonly List<Matrix4x4> draw = new List<Matrix4x4>();
			public readonly Stack<NearModel> pool = new Stack<NearModel>();
		}

		sealed class NearModel { public GameObject go; public Animation anim; public string clip; }

		sealed class LiveHerd
		{
			public SpeciesDef sp;
			public CelestialBody body;
			public string key;
			public double lat0, lon0;
			public Ecosystem.Member member;
			public double[] ground, sampledX, sampledY;
			public float[] shownAlt;
			public NearModel[] near;
			public Herd herd => member.Herd;
		}

		readonly Ecosystem eco = new Ecosystem();
		readonly List<LiveHerd> herds = new List<LiveHerd>();
		readonly Dictionary<string, LiveHerd> live = new Dictionary<string, LiveHerd>();
		readonly HashSet<string> empty = new HashSet<string>();
		readonly Matrix4x4[] batch = new Matrix4x4[1023];
		readonly List<KeyValuePair<double, KeyValuePair<LiveHerd, int>>> nearCandidates = new List<KeyValuePair<double, KeyValuePair<LiveHerd, int>>>();
		CelestialBody frameBody;
		double refLat, refLon;
		float cellTimer, slowTimer;
		int cursorHerd, cursorAnimal;

		void Start()
		{
			Instance = this;
			if (catalogue == null) LoadAll();
			eco.Killed = OnKilled;
		}

		void OnDestroy()
		{
			if (Instance == this) Instance = null;
			foreach (LiveHerd h in herds) ReleaseNear(h);
			foreach (Visual v in visuals.Values) while (v.pool.Count > 0) { NearModel m = v.pool.Pop(); if (m.go != null) Destroy(m.go); }
		}

		// ---- loading: settings, catalogue, models ----

		static void LoadAll()
		{
			var disabledSpecies = new List<string>();
			foreach (ConfigNode n in GameDatabase.Instance.GetConfigNodes("FAUNA_SETTINGS"))
			{
				B(n, "enabled", ref faunaOn); B(n, "shadows", ref shadows); B(n, "hearing", ref hearing);
				D(n, "cellSize", ref cellSize); D(n, "spawnRadius", ref spawnRadius); D(n, "despawnRadius", ref despawnRadius);
				D(n, "raycastRange", ref raycastRange); D(n, "nearRange", ref nearRange); D(n, "vesselFleeSpeed", ref vesselFleeSpeed); D(n, "densityScale", ref densityScale);
				I(n, "maxAnimals", ref maxAnimals); I(n, "groundSamplesPerFrame", ref groundSamplesPerFrame); I(n, "drawLayer", ref drawLayer); I(n, "nearMax", ref nearMax);
				foreach (string s in (n.GetValue("disabledSpecies") ?? "").Split(',')) if (s.Trim().Length > 0) disabledSpecies.Add(s.Trim());
				foreach (string s in (n.GetValue("disabledBodies") ?? "").Split(',')) if (s.Trim().Length > 0) disabledBodies.Add(s.Trim());
			}
			catalogue = new Catalogue();
			catalogue.Load(Nodes("FAUNA_SPECIES"), Nodes("FAUNA_BIOMES"), disabledSpecies);
			foreach (string w in catalogue.Warnings) Debug.LogWarning("[KerbinFauna] " + w);
			visuals = new Dictionary<SpeciesDef, Visual>();
			foreach (SpeciesDef s in catalogue.Species) visuals[s] = LoadVisual(s);
			var lines = new List<string>();
			foreach (CelestialBody b in FlightGlobals.Bodies)
			{
				var here = new List<string>();
				foreach (SpeciesDef s in catalogue.Species) if (catalogue.CanLiveOn(s, b.bodyName)) here.Add(s.Name);
				if (here.Count > 0) lines.Add(b.bodyName + ": " + string.Join(", ", here.ToArray()));
			}
			Debug.Log("[KerbinFauna] " + catalogue.Species.Count + " species. " + (lines.Count > 0 ? string.Join("; ", lines.ToArray()) : "No body has fauna (no FAUNA_BIOMES map or explicit HABITAT body matches)."));
		}

		static List<CfgNode> Nodes(string name)
		{
			var r = new List<CfgNode>();
			foreach (UrlDir.UrlConfig u in GameDatabase.Instance.GetConfigs(name)) r.Add(Copy(u.config, u.url));
			return r;
		}

		static CfgNode Copy(ConfigNode n, string source)
		{
			var c = new CfgNode { Name = n.name, Source = source };
			foreach (ConfigNode.Value v in n.values) c.Values.Add(new KeyValuePair<string, string>(v.name, v.value));
			foreach (ConfigNode sub in n.nodes) c.Nodes.Add(Copy(sub, source));
			return c;
		}

		static Visual LoadVisual(SpeciesDef s)
		{
			var v = new Visual();
			CfgNode m = s.Model;
			GameObject prefab = null;
			if (m != null)
			{
				try
				{
					string mu = m.Get("mu"), bundlePath = m.Get("bundle"), asset = m.Get("asset");
					if (!string.IsNullOrEmpty(mu)) prefab = GameDatabase.Instance.GetModelPrefab(mu);
					else if (!string.IsNullOrEmpty(bundlePath) && !string.IsNullOrEmpty(asset))
					{
						if (!bundles.TryGetValue(bundlePath, out AssetBundle ab))
						{
							string file = Path.Combine(KSPUtil.ApplicationRootPath, "GameData/" + bundlePath);
							ab = File.Exists(file) ? AssetBundle.LoadFromFile(file) : null;
							bundles[bundlePath] = ab;   // remember misses too: bundles can't be loaded twice
						}
						if (ab != null) prefab = ab.LoadAsset<GameObject>(asset);
					}
					if (prefab == null && (mu != null || asset != null)) Debug.LogWarning("[KerbinFauna] " + s.Name + ": model not found (" + (mu ?? bundlePath + ":" + asset) + "), using a placeholder");
				}
				catch (Exception e) { Debug.LogWarning("[KerbinFauna] " + s.Name + ": model failed to load: " + e.Message); prefab = null; }
			}
			if (prefab != null)
			{
				float scale = 1f;
				if (m.Get("scale") != null) float.TryParse(m.Get("scale"), NumberStyles.Float, CultureInfo.InvariantCulture, out scale);
				double[] rot = Catalogue.Vec(m.Get("rotation"));
				Quaternion q = rot != null && rot.Length == 3 ? Quaternion.Euler((float)rot[0], (float)rot[1], (float)rot[2]) : Quaternion.identity;
				v.fix = Matrix4x4.TRS(Vector3.zero, q, Vector3.one * scale);
				v.prefab = prefab;
				Matrix4x4 toRoot = prefab.transform.worldToLocalMatrix;
				foreach (MeshFilter mf in prefab.GetComponentsInChildren<MeshFilter>(true))
				{
					MeshRenderer mr = mf.GetComponent<MeshRenderer>();
					if (mr != null && mf.sharedMesh != null) v.parts.Add(Part(mf.sharedMesh, mr.sharedMaterials, toRoot * mf.transform.localToWorldMatrix));
				}
				foreach (SkinnedMeshRenderer sr in prefab.GetComponentsInChildren<SkinnedMeshRenderer>(true))
					if (sr.sharedMesh != null) v.parts.Add(Part(sr.sharedMesh, sr.sharedMaterials, toRoot * sr.transform.localToWorldMatrix));
				CfgNode a = m.Nodes.Find(n => n.Name == "ANIMATION");
				if (a != null)
				{
					v.idle = a.Get("idle"); v.walk = a.Get("walk"); v.run = a.Get("run"); v.graze = a.Get("graze"); v.rest = a.Get("rest"); v.alert = a.Get("alert"); v.eat = a.Get("eat");
					v.fly = a.Get("fly"); v.glide = a.Get("glide"); v.takeoff = a.Get("takeoff"); v.land = a.Get("land"); v.swim = a.Get("swim");
					double.TryParse(a.Get("walkSpeed") ?? "1.3", NumberStyles.Float, CultureInfo.InvariantCulture, out v.walkClipSpeed);
					double.TryParse(a.Get("runSpeed") ?? "10", NumberStyles.Float, CultureInfo.InvariantCulture, out v.runClipSpeed);
				}
				if (v.parts.Count > 0) return v;
				Debug.LogWarning("[KerbinFauna] " + s.Name + ": model has no meshes, using a placeholder");
				v.prefab = null;
			}
			// shortcut: placeholder capsule (no animation) until the species has a model
			GameObject cap = GameObject.CreatePrimitive(PrimitiveType.Capsule);
			Mesh mesh = cap.GetComponent<MeshFilter>().sharedMesh;
			Destroy(cap);
			Shader sh = Shader.Find("Standard");
			var mat = new Material(sh != null ? sh : Shader.Find("KSP/Diffuse"));
			mat.color = ConfigNode.ParseColor(s.Colour);
			v.parts.Add(new DrawPart { mesh = mesh, mats = new[] { mat }, local = Matrix4x4.identity, instanced = sh != null && SystemInfo.supportsInstancing });
			mat.enableInstancing = v.parts[0].instanced;
			v.fix = Matrix4x4.TRS(Vector3.up * (float)s.Height * 0.5f, Quaternion.Euler(90f, 0f, 0f), new Vector3((float)s.Width, (float)s.Length * 0.5f, (float)s.Height));
			return v;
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

		void Update()
		{
			Vessel v = FlightGlobals.ActiveVessel;
			if (!faunaOn || v == null || v.mainBody == null || FlightDriver.Pause) return;
			cellTimer -= Time.deltaTime;
			if (cellTimer <= 0) { cellTimer = 1; UpdateCells(v); }
			// on-rails warp: frozen and hidden; when it ends each herd jumps to where its grazing area has wandered (unseen)
			if (TimeWarp.CurrentRate > 1 && TimeWarp.WarpMode == TimeWarp.Modes.HIGH) { foreach (LiveHerd h in herds) ReleaseNear(h); return; }
			float dt = Mathf.Min(TimeWarp.deltaTime, 0.1f);
			slowTimer -= dt;
			if (slowTimer <= 0) { slowTimer = 0.5f; Daylight(); VesselThreats(); }
			eco.Step(dt, Planetarium.GetUniversalTime());
			SampleGround();
			Draw(dt);
		}

		// ---- populations ----

		void UpdateCells(Vessel v)
		{
			CelestialBody b = v.mainBody;
			Vector3d vp = v.GetWorldPos3D();
			for (int i = herds.Count - 1; i >= 0; i--)
			{
				LiveHerd h = herds[i];
				if (h.body != b || (HerdWorld(h, 0, 0) - vp).magnitude > despawnRadius) Despawn(i);
			}
			if (frameBody != b) { empty.Clear(); frameBody = b; }
			// the shared frame follows the craft; herd offsets are recomputed so interactions stay accurate nearby
			refLat = v.latitude; refLon = v.longitude;
			foreach (LiveHerd h in herds) Project(b, h.lat0, h.lon0, out h.member.OffsetX, out h.member.OffsetY);
			if (disabledBodies.Contains(b.bodyName)) return;
			var here = new List<SpeciesDef>();
			foreach (SpeciesDef s in catalogue.Species) if (catalogue.CanLiveOn(s, b.bodyName)) here.Add(s);
			if (here.Count == 0 || v.heightFromTerrain > spawnRadius) return;

			double R = b.Radius, cellDeg = cellSize / R * (180 / Math.PI);
			double cos = Math.Max(Math.Cos(v.latitude * Math.PI / 180), 0.1);
			int nLat = (int)Math.Ceiling(spawnRadius / cellSize), nLon = (int)Math.Ceiling(spawnRadius / (cellSize * cos));
			int la0 = (int)Math.Floor(v.latitude / cellDeg), lo0 = (int)Math.Floor(v.longitude / cellDeg);
			for (int dla = -nLat; dla <= nLat; dla++)
				for (int dlo = -nLon; dlo <= nLon; dlo++)
				{
					int la = la0 + dla, lo = lo0 + dlo;
					Vector3d c = b.GetWorldSurfacePosition((la + 0.5) * cellDeg, (lo + 0.5) * cellDeg, 0);
					if ((c - vp).magnitude > spawnRadius + cellSize) continue;
					foreach (SpeciesDef s in here)
					{
						string key = b.bodyName + "/" + la.ToString(CultureInfo.InvariantCulture) + "/" + lo.ToString(CultureInfo.InvariantCulture) + "/" + s.Name;
						if (!live.ContainsKey(key) && !empty.Contains(key)) TrySpawn(b, s, key, la, lo, cellDeg);
					}
				}
		}

		void TrySpawn(CelestialBody b, SpeciesDef s, string key, int la, int lo, double cellDeg)
		{
			int seed = Catalogue.Seed(key);
			var rng = new System.Random(seed);
			double lat = (la + rng.NextDouble()) * cellDeg, lon = (lo + rng.NextDouble()) * cellDeg;
			double areaKm2 = cellSize * cellSize * Math.Cos(lat * Math.PI / 180) / 1e6;
			int count = rng.Next(s.HerdMin, s.HerdMax + 1);
			double roll = rng.NextDouble();
			if (roll >= Density(b, s, lat, lon) * densityScale * areaKm2) { empty.Add(key); return; }
			int alive = 0;
			foreach (LiveHerd o in herds) alive += o.herd.AliveCount;
			if (alive + count > maxAnimals) return;   // full: try again next second

			double ut = Planetarium.GetUniversalTime();
			var h = new LiveHerd { sp = s, body = b, key = key, lat0 = lat, lon0 = lon };
			var herd = new Herd(s.Stats, count, seed, ut)
			{
				Habitable = (x, y) => { ToLatLon(h, x, y, out double a, out double o); return Density(b, s, a, o) > 0; },
				Height = s.Stats.EscapeUphill > 0 ? (x, y) => { ToLatLon(h, x, y, out double a, out double o); return b.TerrainAltitude(a, o, true); } : (Func<double, double, double>)null
			};
			for (int i = 0; i < count; i++)
				if (FaunaScenario.Deaths.TryGetValue(key + "#" + i, out double died) && ut - died < s.RegrowTime) herd.A[i].Alive = false;
			Project(b, lat, lon, out double ox, out double oy);
			h.member = eco.Add(herd, s, h, ox, oy);
			h.ground = new double[count]; h.sampledX = new double[count]; h.sampledY = new double[count]; h.shownAlt = new float[count]; h.near = new NearModel[count];
			for (int i = 0; i < count; i++) Sample(h, i, false);
			for (int i = 0; i < count; i++) h.shownAlt[i] = (float)h.ground[i];
			herds.Add(h); live[key] = h;
		}

		void Despawn(int i)
		{
			LiveHerd h = herds[i];
			ReleaseNear(h);
			eco.Remove(h.member);
			herds.RemoveAt(i); live.Remove(h.key);
		}

		// herds per km² at a spot (0 = can't live there): swimmers need water deep enough for their dive, the rest dry ground
		double Density(CelestialBody b, SpeciesDef s, double lat, double lon)
		{
			double alt = b.TerrainAltitude(lat, lon, true);
			if (s.Stats.Medium == Medium.Water) { if (!b.ocean || alt > -(s.Stats.SwimDepth + s.Stats.DepthRange + 2)) return 0; }
			else if (b.ocean && alt < 0) return 0;
			return catalogue.Density(s, b.bodyName, ScienceUtil.GetExperimentBiome(b, lat, lon), alt, lat);
		}

		void OnKilled(Ecosystem.Member prey, int i, SpeciesDef by)
		{
			var h = (LiveHerd)prey.Tag;
			RecordDeath(h, i);
			FaunaApi.RaiseEaten(h.sp.Name, by.Title, AnimalWorld(h, i));
		}

		void RecordDeath(LiveHerd h, int i)
		{
			FaunaScenario.Deaths[h.key + "#" + i] = Planetarium.GetUniversalTime();
			if (h.near[i] != null) { Release(h, i); }
		}

		// ---- frames: herd metres <-> planet <-> shared frame ----

		static void ToLatLon(LiveHerd h, double x, double y, out double lat, out double lon)
		{
			double R = h.body.Radius;
			lat = h.lat0 + y / R * (180 / Math.PI);
			lon = h.lon0 + x / (R * Math.Max(Math.Cos(h.lat0 * Math.PI / 180), 1e-3)) * (180 / Math.PI);
		}

		static void FromWorld(LiveHerd h, Vector3d world, out double x, out double y)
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

		static Vector3d HerdWorld(LiveHerd h, double x, double y)
		{
			ToLatLon(h, x, y, out double lat, out double lon);
			return h.body.GetWorldSurfacePosition(lat, lon, 0);
		}

		static Vector3d AnimalWorld(LiveHerd h, int i)
		{
			ToLatLon(h, h.herd.A[i].X, h.herd.A[i].Y, out double lat, out double lon);
			return h.body.GetWorldSurfacePosition(lat, lon, Altitude(h, i));
		}

		// land and air: ground + height above it; water: depth below the surface, kept off the sea floor
		static double Altitude(LiveHerd h, int i) =>
			h.sp.Stats.Medium == Medium.Water ? Math.Max(h.herd.A[i].Z, h.shownAlt[i] + 0.3) : h.shownAlt[i] + h.herd.A[i].Z;

		// ---- ground ----

		void SampleGround()
		{
			int budget = groundSamplesPerFrame, guard = 0;
			foreach (LiveHerd h in herds) guard += h.herd.A.Length;
			while (budget > 0 && guard-- > 0 && herds.Count > 0)
			{
				if (cursorHerd >= herds.Count) { cursorHerd = 0; cursorAnimal = 0; }
				LiveHerd h = herds[cursorHerd];
				if (cursorAnimal >= h.herd.A.Length) { cursorHerd++; cursorAnimal = 0; continue; }
				int i = cursorAnimal++;
				Animal a = h.herd.A[i];
				if (!a.Alive || Herd.Dist(a.X - h.sampledX[i], a.Y - h.sampledY[i]) < (Herd.Airborne(a) || h.sp.Stats.Medium == Medium.Water ? 5 : 0.5)) continue;   // the ground matters less under a flier or a fish
				Sample(h, i, true);
				budget--;
			}
		}

		void Sample(LiveHerd h, int i, bool allowRay)
		{
			Animal a = h.herd.A[i];
			h.sampledX[i] = a.X; h.sampledY[i] = a.Y;
			ToLatLon(h, a.X, a.Y, out double lat, out double lon);
			CelestialBody b = h.body;
			Camera cam = FlightCamera.fetch != null ? FlightCamera.fetch.mainCamera : null;
			Vector3d p = b.GetWorldSurfacePosition(lat, lon, h.ground[i]);
			// near the camera the drawn ground is the collider, which can sit a metre or more off the PQS height
			if (allowRay && cam != null && h.sp.Stats.Medium != Medium.Water && !Herd.Airborne(a) && (p - (Vector3d)cam.transform.position).sqrMagnitude < raycastRange * raycastRange)
			{
				Vector3 up = (Vector3)(p - b.position).normalized;
				if (Physics.Raycast((Vector3)p + up * 30f, -up, out RaycastHit hit, 60f, 1 << 15)) { h.ground[i] = b.GetAltitude(hit.point); return; }
			}
			double g = b.TerrainAltitude(lat, lon, true);
			h.ground[i] = b.ocean && h.sp.Stats.Medium != Medium.Water ? Math.Max(g, 0) : g;   // swimmers keep the sea floor
		}

		// ---- daylight, threats and the cross-mod API ----

		void Daylight()
		{
			if (Planetarium.fetch == null || Planetarium.fetch.Sun == null) return;
			Vector3d sun = Planetarium.fetch.Sun.position;
			foreach (LiveHerd h in herds)
			{
				Vector3d p = HerdWorld(h, 0, 0);
				double el = Vector3d.Dot((p - h.body.position).normalized, (sun - p).normalized);   // sine of the sun's elevation
				h.herd.Daylight = Math.Max(0, Math.Min(1, (el + 0.1) / 0.2));   // night below -6°, full day above +6°
			}
		}

		void VesselThreats()
		{
			foreach (Vessel v in FlightGlobals.VesselsLoaded)
			{
				if (v == null || v.mainBody != frameBody) continue;
				Project(v.mainBody, v.latitude, v.longitude, out double x, out double y);
				// heard: engines, rotors and wheels, in air (not in vacuum) or, from a splashed craft, under water
				if (hearing)
				{
					double level = VesselNoise(v);
					if (level > 0 && v.staticPressurekPa / 101.325 > Noise.VacuumAtm) eco.Hear(x, y, level, false);
					if (level > 0 && (v.Splashed || v.altitude < 0)) eco.Hear(x, y, level, true);
				}
				// seen: a moving craft (a still one, or a sneaking kerbal, does not scare them)
				bool moving = v.srfSpeed > vesselFleeSpeed || !(v.Landed || v.Splashed);
				if (moving && v.altitude > -2) eco.Threaten(x, y, 8);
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
				if (h.body != body) continue;
				FromWorld(h, at, out double x, out double y);
				bool took = false;
				for (int i = 0; i < h.herd.A.Length; i++)
				{
					Animal a = h.herd.A[i];
					if (!a.Alive) continue;
					double dz = altAt - Altitude(h, i);
					if (Math.Sqrt((a.X - x) * (a.X - x) + (a.Y - y) * (a.Y - y) + dz * dz) > radius) continue;
					h.herd.A[i].Alive = false;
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
				if (h.body != body) continue;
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

		void Draw(float dt)
		{
			foreach (Visual v in visuals.Values) v.draw.Clear();
			Camera cam = FlightCamera.fetch != null ? FlightCamera.fetch.mainCamera : null;
			Vector3d camPos = cam != null ? (Vector3d)cam.transform.position : Vector3d.zero;
			nearCandidates.Clear();
			foreach (LiveHerd h in herds)
			{
				CelestialBody b = h.body;
				Vector3d o = HerdWorld(h, 0, 0);
				Vector3 east = ((Vector3)(HerdWorld(h, 1, 0) - o)).normalized, north = ((Vector3)(HerdWorld(h, 0, 1) - o)).normalized;
				Visual vis = visuals[h.sp];
				for (int i = 0; i < h.herd.A.Length; i++)
				{
					Animal a = h.herd.A[i];
					if (!a.Alive) { if (h.near[i] != null) Release(h, i); continue; }
					h.shownAlt[i] += (float)(h.ground[i] - h.shownAlt[i]) * Mathf.Min(1f, dt * 8f);   // eases out the 0.5 m sampling steps
					Vector3d p = AnimalWorld(h, i);
					Vector3 up = (Vector3)(p - b.position).normalized;
					Vector3 fwd = east * (float)Math.Cos(a.Heading) + north * (float)Math.Sin(a.Heading);
					// pitch with the climb, bank into the turn (tan bank = sideways acceleration / g)
					double pitch = h.sp.Stats.Medium == Medium.Land ? 0 : Math.Atan2(a.VZ, Math.Max(a.Speed, 0.5)) * Mathf.Rad2Deg;
					double bank = Herd.Airborne(a) ? Math.Atan(a.Speed * a.YawRate / 9.81) * Mathf.Rad2Deg : 0;
					Quaternion rot = Quaternion.LookRotation(fwd, up) * Quaternion.Euler((float)-pitch, 0f, (float)-bank);
					double d = (p - camPos).magnitude;
					if (vis.prefab != null && d < nearRange) nearCandidates.Add(new KeyValuePair<double, KeyValuePair<LiveHerd, int>>(d, new KeyValuePair<LiveHerd, int>(h, i)));
					if (h.near[i] != null) { Pose(h, i, (Vector3)p, rot); continue; }
					vis.draw.Add(Matrix4x4.TRS((Vector3)p, rot, Vector3.one) * vis.fix);
				}
			}
			UpdateNear();
			ShadowCastingMode sc = shadows ? ShadowCastingMode.On : ShadowCastingMode.Off;
			foreach (Visual v in visuals.Values)
			{
				if (v.draw.Count == 0) continue;
				foreach (DrawPart part in v.parts)
					for (int sub = 0; sub < part.mats.Length && sub < part.mesh.subMeshCount; sub++)
					{
						Material mat = part.mats[sub];
						if (mat == null) continue;
						if (part.instanced)
						{
							try
							{
								for (int start = 0; start < v.draw.Count; start += batch.Length)
								{
									int n = Math.Min(batch.Length, v.draw.Count - start);
									for (int k = 0; k < n; k++) batch[k] = v.draw[start + k] * part.local;
									Graphics.DrawMeshInstanced(part.mesh, sub, mat, batch, n, null, sc, true, drawLayer);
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
						foreach (Matrix4x4 m in v.draw) Graphics.DrawMesh(part.mesh, m * part.local, mat, drawLayer, null, sub, null, sc, true);
					}
			}
		}

		// the nearest animals (up to nearMax, within nearRange) get a full animated model; the rest stay instanced
		void UpdateNear()
		{
			nearCandidates.Sort((p, q) => p.Key.CompareTo(q.Key));
			var keep = new HashSet<KeyValuePair<LiveHerd, int>>();
			for (int k = 0; k < nearCandidates.Count && k < nearMax; k++) keep.Add(nearCandidates[k].Value);
			foreach (LiveHerd h in herds)
				for (int i = 0; i < h.near.Length; i++)
					if (h.near[i] != null && !keep.Contains(new KeyValuePair<LiveHerd, int>(h, i))) Release(h, i);
			foreach (var hi in keep)
			{
				LiveHerd h = hi.Key; int i = hi.Value;
				if (h.near[i] != null) continue;
				Visual vis = visuals[h.sp];
				NearModel m = vis.pool.Count > 0 ? vis.pool.Pop() : MakeNear(vis);
				m.go.SetActive(true); m.clip = null;
				h.near[i] = m;   // posed from the next frame on; drawn instanced this frame
			}
		}

		static NearModel MakeNear(Visual vis)
		{
			GameObject go = Instantiate(vis.prefab);
			foreach (Collider c in go.GetComponentsInChildren<Collider>(true)) Destroy(c);   // animals never collide with craft
			foreach (Rigidbody r in go.GetComponentsInChildren<Rigidbody>(true)) Destroy(r);
			foreach (Transform t in go.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = drawLayer;
			return new NearModel { go = go, anim = go.GetComponentInChildren<Animation>() };
		}

		void Release(LiveHerd h, int i)
		{
			NearModel m = h.near[i];
			h.near[i] = null;
			if (m == null || m.go == null) return;
			m.go.SetActive(false);
			visuals[h.sp].pool.Push(m);
		}

		void ReleaseNear(LiveHerd h) { for (int i = 0; i < h.near.Length; i++) if (h.near[i] != null) Release(h, i); }

		void Pose(LiveHerd h, int i, Vector3 p, Quaternion rot)
		{
			NearModel m = h.near[i];
			Visual vis = visuals[h.sp];
			Matrix4x4 w = Matrix4x4.TRS(p, rot, Vector3.one) * vis.fix;
			m.go.transform.SetPositionAndRotation(w.MultiplyPoint3x4(Vector3.zero), w.rotation);
			m.go.transform.localScale = w.lossyScale;
			if (m.anim == null) return;
			Animal a = h.herd.A[i];
			string clip; float speed = 1f;
			if (Herd.Airborne(a) && vis.fly != null)
			{
				// near the ground going up or down: take-off / landing; descending: glide; otherwise flap
				if (a.Z < 3 && a.VZ > 0.3 && vis.takeoff != null) clip = vis.takeoff;
				else if (a.Z < 3 && a.State == AnimalState.Land && vis.land != null) clip = vis.land;
				else clip = a.VZ < -0.3 && vis.glide != null ? vis.glide : vis.fly;
			}
			else if (h.sp.Stats.Medium == Medium.Water && vis.swim != null)
			{
				clip = vis.swim;
				speed = Mathf.Clamp((float)(Math.Max(a.Speed, 0.2) / vis.walkClipSpeed), 0.3f, 4f);   // tail beat from swimming speed
			}
			else if (a.Speed > 0.2)
			{
				bool running = a.Speed > (vis.walkClipSpeed + vis.runClipSpeed) * 0.5 && vis.run != null;
				clip = running ? vis.run : vis.walk;
				speed = Mathf.Clamp((float)(a.Speed / (running ? vis.runClipSpeed : vis.walkClipSpeed)), 0.3f, 3f);   // feet match the ground speed
			}
			else
				switch (a.State)
				{
					case AnimalState.Rest: clip = vis.rest ?? vis.idle; break;
					case AnimalState.Alert: clip = vis.alert ?? vis.idle; break;
					case AnimalState.Eat: clip = vis.eat ?? vis.graze ?? vis.idle; break;
					case AnimalState.Graze: clip = vis.graze ?? vis.idle; break;
					default: clip = vis.idle; break;
				}
			if (clip == null || m.anim[clip] == null) return;
			if (m.clip != clip) { m.anim.CrossFade(clip, 0.3f); m.clip = clip; }
			m.anim[clip].speed = speed;
		}

		// ---- config helpers (a bad value keeps the default) ----

		static void D(ConfigNode n, string k, ref double v) { if (n.HasValue(k) && double.TryParse(n.GetValue(k), NumberStyles.Float, CultureInfo.InvariantCulture, out double r)) v = r; }
		static void I(ConfigNode n, string k, ref int v) { if (n.HasValue(k) && int.TryParse(n.GetValue(k), NumberStyles.Integer, CultureInfo.InvariantCulture, out int r)) v = r; }
		static void B(ConfigNode n, string k, ref bool v) { if (n.HasValue(k) && bool.TryParse(n.GetValue(k), out bool r)) v = r; }
	}

	/// <summary>Saves which animals were eaten (cell key # index -> universal time), so the same herd is short until it regrows.</summary>
	[KSPScenario(ScenarioCreationOptions.AddToAllGames, GameScenes.FLIGHT, GameScenes.SPACECENTER, GameScenes.TRACKSTATION)]
	public sealed class FaunaScenario : ScenarioModule
	{
		internal static readonly Dictionary<string, double> Deaths = new Dictionary<string, double>();

		public override void OnLoad(ConfigNode node)
		{
			Deaths.Clear();
			foreach (ConfigNode d in node.GetNodes("DEATH"))
				if (double.TryParse(d.GetValue("ut"), NumberStyles.Float, CultureInfo.InvariantCulture, out double ut) && d.GetValue("animal") != null) Deaths[d.GetValue("animal")] = ut;
		}

		public override void OnSave(ConfigNode node)
		{
			double now = Planetarium.GetUniversalTime();
			foreach (var kv in Deaths)
			{
				if (now - kv.Value > 1e7) continue;   // long regrown: forget (any regrowTime under ~460 Kerbin days)
				ConfigNode d = node.AddNode("DEATH");
				d.AddValue("animal", kv.Key);
				d.AddValue("ut", kv.Value.ToString("R", CultureInfo.InvariantCulture));
			}
		}
	}
}
