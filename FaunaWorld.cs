// Game side of Kerbin Fauna: spawns herds in deterministic cells round the active craft, steps their brains (Logic/Herd.cs),
// keeps them on the ground and draws each species in instanced batches. Animals are never Parts or Vessels.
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

		sealed class Species
		{
			public string name;
			public HashSet<string> bodies, biomes;
			public readonly SpeciesStats stats = new SpeciesStats();
			public int herdMin = 4, herdMax = 10;
			public double herdsPerKm2 = 0.1, minAlt = 2, maxAlt = 3000, mass = 100;
			public Mesh mesh;
			public Material mat;
			public Matrix4x4 meshFix = Matrix4x4.identity;   // model space -> animal space (feet at 0, +Z forward)
			public readonly List<Matrix4x4> draw = new List<Matrix4x4>();
		}

		sealed class LiveHerd
		{
			public Species sp;
			public CelestialBody body;
			public long key;
			public double lat0, lon0;
			public Herd herd;
			public double[] ground, sampledX, sampledY;
			public float[] shownAlt;
		}

		// settings (GameData/KerbinFauna/settings.cfg, node KERBIN_FAUNA_SETTINGS)
		static bool faunaOn = true, shadows = true;
		static double cellSize = 1000, spawnRadius = 2500, despawnRadius = 3500, raycastRange = 300, vesselFleeSpeed = 3;
		static int maxAnimals = 400, groundSamplesPerFrame = 24, drawLayer = 15;

		static List<Species> species;   // loaded once per game; bundles can't be loaded twice
		static AssetBundle bundle;

		readonly List<LiveHerd> herds = new List<LiveHerd>();
		readonly Dictionary<long, LiveHerd> live = new Dictionary<long, LiveHerd>();
		readonly HashSet<long> empty = new HashSet<long>();
		// shortcut: eaten animals are remembered for this flight scene only, not saved; save per cell if players notice
		static readonly Dictionary<long, HashSet<int>> eaten = new Dictionary<long, HashSet<int>>();
		readonly Matrix4x4[] batch = new Matrix4x4[1023];
		CelestialBody emptyBody;
		float cellTimer, threatTimer;
		int cursorHerd, cursorAnimal;

		void Start()
		{
			Instance = this;
			if (species == null) LoadAll();
		}

		void OnDestroy()
		{
			if (Instance == this) Instance = null;
		}

		static void LoadAll()
		{
			species = new List<Species>();
			foreach (ConfigNode n in GameDatabase.Instance.GetConfigNodes("KERBIN_FAUNA_SETTINGS"))
			{
				B(n, "enabled", ref faunaOn); B(n, "shadows", ref shadows);
				D(n, "cellSize", ref cellSize); D(n, "spawnRadius", ref spawnRadius); D(n, "despawnRadius", ref despawnRadius);
				D(n, "raycastRange", ref raycastRange); D(n, "vesselFleeSpeed", ref vesselFleeSpeed);
				I(n, "maxAnimals", ref maxAnimals); I(n, "groundSamplesPerFrame", ref groundSamplesPerFrame); I(n, "drawLayer", ref drawLayer);
			}
			string path = Path.Combine(KSPUtil.ApplicationRootPath, "GameData/KerbinFauna/fauna.bundle");
			if (File.Exists(path)) bundle = AssetBundle.LoadFromFile(path);
			foreach (ConfigNode n in GameDatabase.Instance.GetConfigNodes("KERBIN_FAUNA_SPECIES"))
			{
				Species s = LoadSpecies(n);
				if (s != null) species.Add(s);
			}
			Debug.Log("[KerbinFauna] " + species.Count + " species, bundle " + (bundle != null ? "loaded" : "absent (placeholder bodies)"));
		}

		static Species LoadSpecies(ConfigNode n)
		{
			var s = new Species { name = n.GetValue("name") };
			if (string.IsNullOrEmpty(s.name)) return null;
			s.bodies = Set(n.GetValue("bodies"));
			s.biomes = Set(n.GetValue("biomes"));
			SpeciesStats t = s.stats;
			D(n, "walkSpeed", ref t.WalkSpeed); D(n, "runSpeed", ref t.RunSpeed); D(n, "accel", ref t.Accel);
			D(n, "lateralAccel", ref t.LateralAccel); D(n, "pivotRate", ref t.PivotRate); D(n, "fleeRadius", ref t.FleeRadius);
			D(n, "spread", ref t.Spread); D(n, "calmAfter", ref t.CalmAfter);
			I(n, "herdMin", ref s.herdMin); I(n, "herdMax", ref s.herdMax);
			D(n, "herdsPerKm2", ref s.herdsPerKm2); D(n, "minAltitude", ref s.minAlt); D(n, "maxAltitude", ref s.maxAlt); D(n, "mass", ref s.mass);
			Vector3 size = n.HasValue("size") ? ConfigNode.ParseVector3(n.GetValue("size")) : new Vector3(0.8f, 1.2f, 2f);   // width, height, length
			t.BodyLength = size.z;

			string model = n.GetValue("model");
			GameObject prefab = bundle != null && !string.IsNullOrEmpty(model) ? bundle.LoadAsset<GameObject>(model) : null;
			MeshFilter mf = prefab != null ? prefab.GetComponentInChildren<MeshFilter>() : null;
			MeshRenderer mr = prefab != null ? prefab.GetComponentInChildren<MeshRenderer>() : null;
			if (mf != null && mr != null)
			{
				s.mesh = mf.sharedMesh;   // authored at real size, feet at the pivot, facing +Z
				s.mat = new Material(mr.sharedMaterial);
			}
			else
			{
				// shortcut: placeholder capsule with no animation until the models are exported (fauna-study.md section 11)
				GameObject cap = GameObject.CreatePrimitive(PrimitiveType.Capsule);
				s.mesh = cap.GetComponent<MeshFilter>().sharedMesh;
				Destroy(cap);
				Shader sh = Shader.Find("Standard");
				s.mat = new Material(sh != null ? sh : Shader.Find("KSP/Diffuse"));
				s.mat.enableInstancing = sh != null && SystemInfo.supportsInstancing;
				s.mat.color = n.HasValue("colour") ? ConfigNode.ParseColor(n.GetValue("colour")) : Color.gray;
				s.meshFix = Matrix4x4.TRS(Vector3.up * size.y * 0.5f, Quaternion.Euler(90f, 0f, 0f), new Vector3(size.x, size.z * 0.5f, size.y));
			}
			return s;
		}

		void Update()
		{
			Vessel v = FlightGlobals.ActiveVessel;
			if (!faunaOn || v == null || v.mainBody == null || FlightDriver.Pause) return;
			cellTimer -= Time.deltaTime;
			if (cellTimer <= 0) { cellTimer = 1; UpdateCells(v); }
			// on-rails warp: frozen and hidden, so nothing moves, pops or gets eaten while time skips
			if (TimeWarp.CurrentRate > 1 && TimeWarp.WarpMode == TimeWarp.Modes.HIGH) return;
			float dt = Mathf.Min(TimeWarp.deltaTime, 0.1f);
			threatTimer -= dt;
			if (threatTimer <= 0) { threatTimer = 0.5f; VesselThreats(); }
			foreach (LiveHerd h in herds) h.herd.Step(dt);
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
				if (h.body != b || (HerdWorld(h, 0, 0) - vp).magnitude > despawnRadius) { herds.RemoveAt(i); live.Remove(h.key); }
			}
			if (emptyBody != b) { empty.Clear(); emptyBody = b; }
			bool any = false;
			foreach (Species s in species) if (s.bodies.Contains(b.bodyName)) any = true;
			if (!any || v.altitude > spawnRadius + MaxAltitude()) return;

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
					for (int si = 0; si < species.Count; si++)
					{
						if (!species[si].bodies.Contains(b.bodyName)) continue;
						long key = ((long)b.flightGlobalsIndex << 56) ^ ((long)(la & 0xFFFFFF) << 32) ^ ((long)(lo & 0xFFFFFF) << 8) ^ si;
						if (!live.ContainsKey(key) && !empty.Contains(key)) TrySpawn(b, species[si], key, la, lo, cellDeg);
					}
				}
		}

		static double MaxAltitude() { double m = 0; foreach (Species s in species) m = Math.Max(m, s.maxAlt); return m; }

		void TrySpawn(CelestialBody b, Species s, long key, int la, int lo, double cellDeg)
		{
			int seed = unchecked((int)(((ulong)key * 0x9E3779B97F4A7C15UL) >> 32));
			var rng = new System.Random(seed);
			double lat = (la + rng.NextDouble()) * cellDeg, lon = (lo + rng.NextDouble()) * cellDeg;
			double areaKm2 = cellSize * cellSize * Math.Cos(lat * Math.PI / 180) / 1e6;
			int count = rng.Next(s.herdMin, s.herdMax + 1);
			double alt = b.TerrainAltitude(lat, lon, true);
			bool fits = rng.NextDouble() < s.herdsPerKm2 * areaKm2 && alt >= s.minAlt && alt <= s.maxAlt
				&& (s.biomes.Count == 0 || s.biomes.Contains(ScienceUtil.GetExperimentBiome(b, lat, lon)));
			if (!fits) { empty.Add(key); return; }
			int alive = 0;
			foreach (LiveHerd o in herds) alive += o.herd.AliveCount;
			if (alive + count > maxAnimals) return;   // full: try again next second

			var h = new LiveHerd { sp = s, body = b, key = key, lat0 = lat, lon0 = lon, herd = new Herd(s.stats, count, seed) };
			h.ground = new double[count]; h.sampledX = new double[count]; h.sampledY = new double[count]; h.shownAlt = new float[count];
			if (eaten.TryGetValue(key, out HashSet<int> gone)) foreach (int i in gone) if (i < count) h.herd.A[i].Alive = false;
			h.herd.Habitable = (x, y) =>
			{
				ToLatLon(h, x, y, out double a, out double o);
				double g = b.TerrainAltitude(a, o, true);
				return g >= s.minAlt && g <= s.maxAlt;
			};
			for (int i = 0; i < count; i++) Sample(h, i, false);
			for (int i = 0; i < count; i++) h.shownAlt[i] = (float)h.ground[i];
			herds.Add(h); live[key] = h;
		}

		// ---- frames: herd metres <-> planet ----

		static void ToLatLon(LiveHerd h, double x, double y, out double lat, out double lon)
		{
			double R = h.body.Radius;
			lat = h.lat0 + y / R * (180 / Math.PI);
			lon = h.lon0 + x / (R * Math.Max(Math.Cos(h.lat0 * Math.PI / 180), 1e-3)) * (180 / Math.PI);
		}

		static void FromWorld(LiveHerd h, Vector3d world, out double x, out double y)
		{
			double R = h.body.Radius;
			double dlon = h.body.GetLongitude(world) - h.lon0;
			while (dlon > 180) dlon -= 360;
			while (dlon < -180) dlon += 360;
			x = dlon * (Math.PI / 180) * R * Math.Cos(h.lat0 * Math.PI / 180);
			y = (h.body.GetLatitude(world) - h.lat0) * (Math.PI / 180) * R;
		}

		static Vector3d HerdWorld(LiveHerd h, double x, double y)
		{
			ToLatLon(h, x, y, out double lat, out double lon);
			return h.body.GetWorldSurfacePosition(lat, lon, 0);
		}

		Vector3d AnimalWorld(LiveHerd h, int i)
		{
			ToLatLon(h, h.herd.A[i].X, h.herd.A[i].Y, out double lat, out double lon);
			return h.body.GetWorldSurfacePosition(lat, lon, h.shownAlt[i]);
		}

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
				if (!a.Alive || Herd.Dist(a.X - h.sampledX[i], a.Y - h.sampledY[i]) < 0.5) continue;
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
			if (allowRay && cam != null && (p - (Vector3d)cam.transform.position).sqrMagnitude < raycastRange * raycastRange)
			{
				Vector3 up = (Vector3)(p - b.position).normalized;
				if (Physics.Raycast((Vector3)p + up * 30f, -up, out RaycastHit hit, 60f, 1 << 15)) { h.ground[i] = b.GetAltitude(hit.point); return; }
			}
			double g = b.TerrainAltitude(lat, lon, true);
			h.ground[i] = b.ocean ? Math.Max(g, 0) : g;
		}

		// ---- threats and the cross-mod API ----

		void VesselThreats()
		{
			foreach (Vessel v in FlightGlobals.VesselsLoaded)
			{
				if (v == null) continue;
				bool moving = v.srfSpeed > vesselFleeSpeed || !(v.Landed || v.Splashed);
				if (!moving) continue;   // a still craft (or a sneaking kerbal) does not scare them
				Threaten(v.mainBody, v.GetWorldPos3D(), 0, 8);
			}
		}

		internal void Threaten(CelestialBody body, Vector3d at, double radius, double seconds)
		{
			foreach (LiveHerd h in herds)
			{
				if (h.body != body) continue;
				FromWorld(h, at, out double x, out double y);
				h.herd.Threaten(x, y, seconds, radius);
			}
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
					double dz = altAt - h.shownAlt[i];
					if (Math.Sqrt((a.X - x) * (a.X - x) + (a.Y - y) * (a.Y - y) + dz * dz) > radius) continue;
					h.herd.A[i].Alive = false;
					if (!eaten.TryGetValue(h.key, out HashSet<int> gone)) eaten[h.key] = gone = new HashSet<int>();
					gone.Add(i);
					mass += h.sp.mass;
					took = true;
					FaunaApi.RaiseEaten(h.sp.name, predator, AnimalWorld(h, i));
				}
				if (took) h.herd.Threaten(x, y, 30, radius + h.sp.stats.FleeRadius);   // the rest of the herd bolts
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
					if (d <= best) { best = d; where = p; massKg = h.sp.mass; }
				}
			}
			return massKg > 0;
		}

		// ---- drawing ----

		void Draw(float dt)
		{
			foreach (Species s in species) s.draw.Clear();
			foreach (LiveHerd h in herds)
			{
				CelestialBody b = h.body;
				Vector3d o = HerdWorld(h, 0, 0);
				Vector3 east = ((Vector3)(HerdWorld(h, 1, 0) - o)).normalized, north = ((Vector3)(HerdWorld(h, 0, 1) - o)).normalized;
				for (int i = 0; i < h.herd.A.Length; i++)
				{
					Animal a = h.herd.A[i];
					if (!a.Alive) continue;
					h.shownAlt[i] += (float)(h.ground[i] - h.shownAlt[i]) * Mathf.Min(1f, dt * 8f);   // eases out the 0.5 m sampling steps
					Vector3d p = AnimalWorld(h, i);
					Vector3 up = (Vector3)(p - b.position).normalized;
					Vector3 fwd = east * (float)Math.Cos(a.Heading) + north * (float)Math.Sin(a.Heading);
					h.sp.draw.Add(Matrix4x4.TRS((Vector3)p, Quaternion.LookRotation(fwd, up), Vector3.one) * h.sp.meshFix);
				}
			}
			ShadowCastingMode sc = shadows ? ShadowCastingMode.On : ShadowCastingMode.Off;
			foreach (Species s in species)
			{
				if (s.draw.Count == 0) continue;
				if (!s.mat.enableInstancing) { foreach (Matrix4x4 m in s.draw) Graphics.DrawMesh(s.mesh, m, s.mat, drawLayer, null, 0, null, sc, true); continue; }
				for (int start = 0; start < s.draw.Count; start += batch.Length)
				{
					int n = Math.Min(batch.Length, s.draw.Count - start);
					s.draw.CopyTo(start, batch, 0, n);
					Graphics.DrawMeshInstanced(s.mesh, 0, s.mat, batch, n, null, sc, true, drawLayer);
				}
			}
		}

		// ---- config helpers ----

		static HashSet<string> Set(string list)
		{
			var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			if (!string.IsNullOrEmpty(list)) foreach (string p in list.Split(',')) if (p.Trim().Length > 0) set.Add(p.Trim());
			return set;
		}

		// a bad value keeps the default (TryParse alone would zero it)
		static void D(ConfigNode n, string k, ref double v) { if (n.HasValue(k) && double.TryParse(n.GetValue(k), NumberStyles.Float, CultureInfo.InvariantCulture, out double r)) v = r; }
		static void I(ConfigNode n, string k, ref int v) { if (n.HasValue(k) && int.TryParse(n.GetValue(k), NumberStyles.Integer, CultureInfo.InvariantCulture, out int r)) v = r; }
		static void B(ConfigNode n, string k, ref bool v) { if (n.HasValue(k) && bool.TryParse(n.GetValue(k), out bool r)) v = r; }
	}
}
