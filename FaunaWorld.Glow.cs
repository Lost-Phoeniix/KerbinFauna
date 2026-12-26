// Glow algae: a bloom in the sea (MODEL bloom = its radius, m) lights up at night where the water is stirred: the breakers at the shore and
// the wakes in it are drawn by GlowSea.cs; on top of that each cell flashes once, for a moment, and stays where it was: what swims through
// draws a streak of hundreds of short flashes behind it. Still water stays dark. By day the bloom is a rusty patch in the sea.
using System;
using System.Linq;
using System.Collections.Generic;
using System.Globalization;
using KerbinFauna.Logic;
using UnityEngine;

namespace KerbinFauna
{
	public sealed partial class FaunaWorld
	{
		const int GlowMax = 4000; const float GlowReach = 120f;   // flashes at once; m from the camera
		static readonly Color glowColour = new Color(0.12f, 0.62f, 1f);
		ParticleSystem glow; bool glowTried; Vector3d glowAt; float glowSeen = float.NegativeInfinity;   // where the last ones flashed (photos)
		internal static int Flashes;   // since the scene started (the in-game test reads it)

		internal static float BloomSize(SpeciesDef s) => float.TryParse(s.Model?.Get("bloom") ?? "", NumberStyles.Float, CultureInfo.InvariantCulture, out float r) ? r : 0f;

		// Blooms come and go (Logic/Blooms.cs), and are there from further off than their light can be made out: they come up out of the distance
		const double BloomFar = 20000;   // m
		static readonly Gathering bloomBlocks = new Gathering { Every = Blooms.Every };
		static double BloomLasts => Blooms.Days * KSPUtil.dateTimeFormatter.Day;

		// the bloom a block has now: where, null for none; key: its own for each, so the next one is another
		double[] BloomAt(CelestialBody b, SpeciesDef s, int la, int lo, out string key, out double over)
		{
			string block = string.Format(CultureInfo.InvariantCulture, "{0}/bloom/{1}/{2}/{3}", b.bodyName, la, lo, s.Name);
			int n = Blooms.Now(Catalogue.Seed(block), Planetarium.GetUniversalTime(), BloomLasts, out over); key = block + "/" + n; if (n < 0) return null;
			if (!gatherings.TryGetValue(key, out double[] at)) gatherings[key] = at = bloomBlocks.Site(Catalogue.Seed(key), la, lo, b.Radius, (a, o) => Density(b, s, a, o) > 0 && Province(b, s, a, o) > 0);
			return at;
		}

		void BloomsRound(CelestialBody b, SpeciesDef s, Vector3d vp)
		{
			double deg = bloomBlocks.BlockDeg(b.Radius); int la0 = (int)Math.Floor(refLat / deg), lo0 = (int)Math.Floor(refLon / deg), w = (int)Math.Ceiling(BloomFar / 1000 / Blooms.Every / Math.Max(Math.Cos(refLat * Math.PI / 180), 0.1));
			for (int la = la0 - 1; la <= la0 + 1; la++)
				for (int lo = lo0 - w; lo <= lo0 + w; lo++)
				{
					double[] at = BloomAt(b, s, la, lo, out string key, out double over);
					if (at == null || live.ContainsKey(key) || (b.GetWorldSurfacePosition(at[0], at[1], 0) - vp).magnitude > BloomFar) continue;
					Spawn(b, s, key, at[0], at[1], 1, Catalogue.Seed(key)); live[key].over = over;
				}
		}
		static bool Faded(LiveHerd h) => h.grow <= 0f && Planetarium.GetUniversalTime() > h.over;

		// how much of it is seen from there: comes and goes within seconds, fades out over the last 8 km
		internal static float Shown(LiveHerd h, Vector3d eye) => h.grow * Mathf.SmoothStep(0f, 1f, (float)((BloomFar - (HerdWorld(h, 0, 0) - eye).magnitude) / 8000));

		// how thickly they float at p: in patches, thinning out to the bloom's rim; none by day
		float Bloom(Vector3d p)
		{
			float most = 0f;
			foreach (LiveHerd h in herds)
			{
				if (h.bloom <= 0f || h.body != frameBody) continue;
				float dark = Mathf.Clamp01((float)(1 - 4 * h.herd.Daylight)); if (dark <= 0f) continue;
				FromWorld(h, p, out double x, out double y); most = Mathf.Max(most, h.grow * dark * GlowSea.Thick((float)x, (float)y, h.bloom));
			}
			return most;
		}

		void Glow(float dt)
		{
			Camera cam = FlightCamera.fetch != null ? FlightCamera.fetch.mainCamera : null; CelestialBody b = frameBody;
			if (cam == null || b == null || !b.ocean || MapView.MapIsEnabled) return;
			Vector3d eye = cam.transform.position; Vessel mine = FlightGlobals.ActiveVessel; Vector3d me = mine != null ? mine.GetWorldPos3D() : eye;
			bool any = false; LiveHerd near = null; Vector2 at = Vector2.zero;
			foreach (LiveHerd h in herds)
			{
				if (h.bloom <= 0f || h.body != b) continue;
				if (dt > 0f && (h.sea == null || h.sea.HasShore)) h.grow = Mathf.MoveTowards(h.grow, Planetarium.GetUniversalTime() > h.over ? 0f : 1f, dt / 4);
				if (Shaders == null) { any |= h.herd.Daylight < 0.25; continue; }
				if (h.sea == null) { if (!seaTried) { seaTried = true; seaShader = Shaders.LoadAsset<Shader>("GlowSea"); } if (seaShader == null || !seaShader.isSupported) continue; h.sea = new GlowSea(seaShader, h.bloom, 0.5f / (float)b.Radius, Detailed < 1); }
				Vector2 off = In(h, me); any |= h.herd.Daylight < 0.25 && off.magnitude < h.bloom + spawnRadius;
				if (near == null || off.sqrMagnitude < at.sqrMagnitude) { near = h; at = off; }   // shortcut: only the craft's own bloom can be stirred; one map each if two are ever met at once
			}
			stirred = near != null && at.magnitude < near.bloom + spawnRadius ? near : null;
			// what is stirred is shown round the craft when that is near or in the water (however far the camera is), else round the camera
			stirMiddle = mine != null && (mine.Splashed || (me - eye).magnitude < 0.4 * GlowSea.Window) ? me : eye;
			if (mine != null && mine.Splashed) { Vector3d v = VelocityOf(mine); stirMiddle -= v * Math.Min(5, 0.3 * GlowSea.Window / Math.Max(1, v.magnitude)); }   // more of its wake than of what lies ahead
			if (any && dt > 0f && MakeGlow()) Flashing(b, eye, dt);
			if (near == null) return;
			// one shore is read at a time, the craft's own first
			LiveHerd read = near.sea.HasShore ? herds.Find(h => h.sea != null && !h.sea.HasShore && h.body == b) ?? near : near; Shore(read, In(read, me));
			Light sun = Sun.Instance != null ? Sun.Instance.sunLight : null; bool one = SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Direct3D11;   // KSP looks through one camera with Direct3D 11, else through one for near and one for far
			foreach (LiveHerd h in herds)
			{
				if (h.sea == null || h.body != b) continue;
				float shown = Shown(h, eye); if (shown <= 0f) continue;
				float day = (float)h.herd.Daylight; Color lit = (sun != null ? sun.color * sun.intensity : Color.white) * day;
				if (dt > 0f) h.sea.Step(dt, h == stirred ? In(h, stirMiddle) : (Vector2?)null, shown * Mathf.Clamp01(1 - 4 * day), new Vector4(0.30f * lit.r, 0.11f * lit.g, 0.05f * lit.b, shown * 0.45f * Mathf.Clamp01(3 * day)));
				Matrix4x4 f = SchoolFrame(h); f = new Matrix4x4(f.GetColumn(0), f.GetColumn(2), f.GetColumn(1), f.GetColumn(3));   // x east, y north, z up; the drawn sea: y up, z north
				if (one) h.sea.Draw(f, In(h, eye), cam, drawLayer); else foreach (Camera to in FlightCamera.fetch.cameras) h.sea.Draw(f, In(h, eye), to, drawLayer);
			}
		}
		Vector2 In(LiveHerd h, Vector3d at) { FromWorld(h, at, out double x, out double y); return new Vector2((float)x, (float)y); }
		bool Stirs(Vector3d at) => (at - stirMiddle).magnitude < 0.5 * GlowSea.Window;

		static Shader seaShader; static bool seaTried;
		LiveHerd stirred; Vector3d stirMiddle;   // the bloom whose water is stirred, and round where
		// push: how much of that speed the water takes on
		void Stir(Vector3d at, Vector3d velocity, float wide, float how, float dt, float push)
		{
			if (stirred == null || how <= 0f) return;
			FromWorld(stirred, at, out double x, out double y); FromWorld(stirred, at - velocity * dt, out double x0, out double y0);
			Vector2 way = new Vector2((float)(x - x0), (float)(y - y0)); stirred.sea.Stir(new Vector2((float)x0, (float)y0), new Vector2((float)x, (float)y), wide, how, dt > 0f ? way * (push / dt) : Vector2.zero, push > 0f ? 0.7f : 0f);
		}

		// the ground under and beside the bloom as it is drawn, a few points a frame; anew every 20 s while finer ground gets loaded near by,
		// and when the camera has moved on
		const int ShoreN = 192;
		void Shore(LiveHerd h, Vector2 eye)
		{
			if (h.shoreJob != null) { if (h.shoreJob.IsCompleted) { if (h.shoreJob.Status == System.Threading.Tasks.TaskStatus.RanToCompletion) h.sea.Shore(h.shoreBed, h.shoreJob.Result, ShoreN, 2 * h.bloom); h.shoreJob = null; h.shoreAt = 0; h.shoreNext = Time.time + 20; } return; }
			if (h.shoreNext == float.PositiveInfinity && (eye - h.shoreEye).magnitude > 200f && eye.magnitude < h.bloom + spawnRadius) h.shoreNext = 0;
			if (Time.time < h.shoreNext) return;
			if (h.shoreAt == 0) { float[] last = h.shoreLast; h.shoreLast = h.shoreBed; h.shoreBed = last ?? new float[ShoreN * ShoreN]; h.shoreEye = eye; }
			float cell = 2 * h.bloom / ShoreN;
			for (int k = 0; k < (h.sea.HasShore ? 200 : 300) && h.shoreAt < h.shoreBed.Length; k++, h.shoreAt++)
			{
				ToLatLon(h, (h.shoreAt % ShoreN + 0.5f) * cell - h.bloom, (h.shoreAt / ShoreN + 0.5f) * cell - h.bloom, out double lat, out double lon);
				h.shoreBed[h.shoreAt] = (float)(DrawnGround.Sample(h.body, lat, lon, out double g, out _) ? g : h.body.TerrainAltitude(lat, lon, true));
			}
			if (h.shoreAt < h.shoreBed.Length) return;
			h.surf = Surf.Line(h.shoreBed, ShoreN, cell, 40, (x, y) => GlowSea.Thick(x, y, h.bloom) > 0.2f);
			if (h.shoreLast != null && h.shoreBed.SequenceEqual(h.shoreLast)) { h.shoreAt = 0; h.shoreNext = float.PositiveInfinity; return; }
			float[] bed = h.shoreBed; h.shoreJob = System.Threading.Tasks.Task.Factory.StartNew(() => Surf.Travel(bed, ShoreN, cell));
		}

		// KSP's own word for it is only there while the part's physics run
		static bool InWater(CelestialBody b, Part q) => q != null && (q.WaterContact || b.GetAltitude(q.transform.position) < 0 || q.collider != null && b.GetAltitude(q.collider.ClosestPointOnBounds(b.position)) < 0);

		void Flashing(CelestialBody b, Vector3d eye, float dt)
		{
			Vector3d sea(Vector3d q) => b.position + (q - b.position).normalized * b.Radius;
			// craft and kerbals: along the edge of what is in the water, at the surface
			foreach (Vessel v in FlightGlobals.VesselsLoaded)
			{
				float speed = (float)VelocityOf(v).magnitude; Vector3d at = v.GetWorldPos3D();
				if (v.mainBody != b || speed < 0.4f || !v.Splashed && b.GetAltitude(at) > 0) continue;
				float thick = Bloom(at); if (thick <= 0f) continue; Vector3d going = VelocityOf(v);
				int wet = Math.Max(1, v.parts.Count(q => InWater(b, q)));
				if (stirred != null && speed > 1.5f && v.Splashed)
				{
					FromWorld(stirred, at, out double x, out double y); FromWorld(stirred, at + going, out double x1, out double y1); Vector2 way = new Vector2((float)(x1 - x), (float)(y1 - y)).normalized;
					// from the bow of what is in the water, as wide as that is
					float left = 1e9f, right = -1e9f, bow = -1e9f, stern = 1e9f; Vector3 on = ((Vector3)going).normalized, across = Vector3.Cross((at - b.position).normalized, on);
					foreach (Part q in v.parts)
					{
						if (!InWater(b, q) || q.collider == null) continue;
						Bounds s = q.collider.bounds; Vector3 c = s.center - (Vector3)at, e = s.extents; float half = Mathf.Abs(e.x * across.x) + Mathf.Abs(e.y * across.y) + Mathf.Abs(e.z * across.z), mid = Vector3.Dot(c, across);
						left = Mathf.Min(left, mid - half); right = Mathf.Max(right, mid + half); float ahead = Vector3.Dot(c, on), deep = Mathf.Abs(e.x * on.x) + Mathf.Abs(e.y * on.y) + Mathf.Abs(e.z * on.z); bow = Mathf.Max(bow, ahead + deep); stern = Mathf.Min(stern, ahead - deep);
					}
					float wide = Mathf.Clamp(right - left, 0.5f, 12f);
					if (right > left) stirred.sea.Wake(new Vector2((float)x, (float)y) + way * bow + new Vector2(way.y, -way.x) * (0.5f * (left + right)), way, speed, wide, bow - stern);
				}
				foreach (Part part in v.parts)
				{
					if (!InWater(b, part)) continue;
					Collider hull = part.collider; Bounds box = hull != null ? hull.bounds : new Bounds(part.transform.position, Vector3.one);
					float wide = Mathf.Max(box.extents.x, Mathf.Max(box.extents.y, box.extents.z)); int n = (at - eye).magnitude > 8 * GlowReach ? 0 : Count(Mathf.Min(speed * 18f * wide, 500f, 2000f / wet) * thick * dt);
					if (b.GetAltitude(box.center) < wide) Stir(box.center, going, Mathf.Clamp(0.7f * wide, 0.3f, 4f), 0.02f * Mathf.Min(speed, 12f), dt, v.Splashed ? 0f : 0.5f);   // afloat: Wake drags the water along
					for (int k = 0; k < n; k++)
					{
						Vector3 q = box.center + UnityEngine.Random.onUnitSphere * wide * 1.1f; if (hull != null && !(hull is MeshCollider mc && !mc.convex)) q = hull.ClosestPoint(q);
						Vector3d w = b.GetAltitude(q) > -0.1 ? sea(q) : (Vector3d)q;
						Flash(w - (Vector3d)(Vector3)VelocityOf(v) * dt * UnityEngine.Random.value, 0.25f + 0.45f * UnityEngine.Random.value * Mathf.Min(wide, 2f), thick, 0.35f);
					}
				}
			}
			// what swims near the camera: from its flanks and its tail
			foreach (LiveHerd h in herds)
			{
				if (h.body != b || h.sp.Stats.Medium != Medium.Water && h.sp.Stats.WaterDepth <= 0 || h.bloom > 0f) continue;
				if (h.school != null) { Glow(h, eye, dt); continue; }
				float half = 0.5f * (float)h.sp.Width, len = (float)h.sp.Length;
				for (int i = 0; i < h.herd.A.Length; i++)
				{
					Animal a = h.herd.A[i]; if (!a.Alive || a.Speed < 0.4 || h.sp.Stats.WaterDepth > 0 && a.Bed > -0.2) continue;
					Vector3d p = AnimalWorld(h, i); bool close = (p - eye).magnitude < GlowReach; if (!close && !Stirs(p)) continue;
					Vector3d mid = p + (p - b.position).normalized * (0.5 * h.sp.Height);   // its place is at its belly
					float under = Mathf.Max(0f, (float)-b.GetAltitude(mid)); Quaternion rot = Rotation(h, i, p);   // from deeper down: a wider, fainter halo, sharp only when it comes up
					// all along its body, and where the eye sees it through the surface: straight above it, the light lay beside a deep one
					Vector3d seen = mid; double over = b.GetAltitude(eye); if (under > 0.5f && over > 0.5) { Vector3d to = (eye - mid) * (under / (under + over)); if (to.magnitude < 4 * under) seen = mid + to; }
					Vector3 fore = rot * Vector3.forward; float broad = half + 0.05f * len + 0.15f * under;
					if (stirred != null) { Vector2 on = In(stirred, seen); stirred.sea.Swim(on, (In(stirred, seen + (Vector3d)fore) - on).normalized, (float)a.Speed, (float)h.sp.Stats.WalkSpeed, len, broad, 0.8f * Mathf.Min((float)a.Speed, 6f) * Mathf.Exp(-under / 7f), Mathf.Exp(-under / 4f), i); }
					if (!close) continue; float thick = Bloom(p); int n = Count((float)a.Speed * 22f * Mathf.Clamp(len, 0.3f, 2f) * thick * dt); if (n == 0) continue;
					for (int k = 0; k < n; k++)
						Flash(p + (Vector3d)(rot * new Vector3((UnityEngine.Random.value < 0.5f ? -1 : 1) * half * (0.7f + 0.4f * UnityEngine.Random.value), (float)h.sp.Height * UnityEngine.Random.value, -len * (0.5f * UnityEngine.Random.value + (float)a.Speed * dt / len * UnityEngine.Random.value))), 0.14f + 0.16f * UnityEngine.Random.value * Mathf.Min(len, 2f), thick, 0.06f);
				}
			}
		}

		// a school: from where its fish were last seen, moved on by their speed; only the fast ones (a slow fish stirs too little)
		void Glow(LiveHerd h, Vector3d eye, float dt)
		{
			Vector4[] at = h.school.Last, v = h.school.LastVel; float age = Time.time - h.school.LastTime; if (at == null || v == null || age > 1.5f || at.Length == 0) return;
			Matrix4x4 m = SchoolFrame(h); Vector3 e = m.inverse.MultiplyPoint3x4((Vector3)eye), mid = m.inverse.MultiplyPoint3x4((Vector3)stirMiddle); float len = (float)h.sp.Length; float thick = Bloom(m.MultiplyPoint3x4(h.school.Centre)); if (thick <= 0f) return;
			// shortcut: 600 fish a frame, chosen by chance, stand for all; look near the camera first if schools ever look patchy
			int tries = Math.Min(600, at.Length); float each = (float)at.Length / tries;
			for (int k = 0; k < tries; k++)
			{
				int i = UnityEngine.Random.Range(0, at.Length); if (at[i].w < 0.5f) continue;
				Vector3 vel = v[i]; float speed = vel.magnitude; if (speed < 0.9f) continue;
				Vector3 p = (Vector3)at[i] + vel * age; if (p.z > -3f && (p - mid).sqrMagnitude < 0.25f * GlowSea.Window * GlowSea.Window) Stir(m.MultiplyPoint3x4(p), m.MultiplyVector(vel), 0.5f * len, 0.12f * speed, dt, 0.3f);
				if ((p - e).sqrMagnitude > 0.25f * GlowReach * GlowReach) continue;
				for (int n = Count(speed * 5f * each * thick * dt); n > 0; n--) Flash(m.MultiplyPoint3x4(p - vel * (0.5f * len / speed + dt * UnityEngine.Random.value)), 0.10f + 0.10f * UnityEngine.Random.value, thick, 0.02f);
			}
		}

		static int Count(float mean) { int n = (int)mean; return UnityEngine.Random.value < mean - n ? n + 1 : n; }

		void Flash(Vector3d p, float size, float thick, float spread)
		{
			// seen from above, the waves would cover it: put on the line of sight just over them, smaller by as much, fainter from deeper down
			Vector3d eye = FlightCamera.fetch.mainCamera.transform.position; double high = frameBody.GetAltitude(eye), at = frameBody.GetAltitude(p);
			if (high > 1 && at < 0.4)
			{
				if (Physics.Linecast((Vector3)eye, (Vector3)(p + (eye - p) * 0.05), 1)) return;   // behind the hull
				float t = (float)((Math.Min(3, 0.5 * high) - at) / (high - at)); p += (eye - p) * t; size *= 1 - t; spread *= 1 - t; thick *= Mathf.Exp((float)Math.Min(at, 0) / 6f);
			}
			glow.Emit(new ParticleSystem.EmitParams
			{
				position = (Vector3)p + UnityEngine.Random.insideUnitSphere * spread, velocity = Vector3.zero, startSize = size, startLifetime = 0.5f + UnityEngine.Random.value,
				startColor = glowColour * (0.35f + 0.65f * UnityEngine.Random.value) * (0.4f + 0.6f * thick)
			}, 1);
			Flashes++; glowAt = p; glowSeen = Time.time;
		}

		bool MakeGlow()
		{
			if (glow != null || glowTried) return glow != null;
			glowTried = true;
			Shader sh = Shader.Find("KSP/Particles/Additive") ?? Shader.Find("Legacy Shaders/Particles/Additive");
			if (sh == null) { Debug.LogWarning("[KerbinFauna] no particle shader: the algae don't glow"); return false; }
			var go = new GameObject("KerbinFauna glow") { layer = drawLayer }; go.transform.SetParent(transform, false);
			glow = go.AddComponent<ParticleSystem>();
			ParticleSystem.MainModule main = glow.main; main.simulationSpace = ParticleSystemSimulationSpace.World; main.maxParticles = GlowMax; main.playOnAwake = false; main.startSpeed = 0f;
			ParticleSystem.EmissionModule e = glow.emission; e.enabled = false;
			ParticleSystem.ShapeModule s = glow.shape; s.enabled = false;
			// a flash is bright for a tenth of a second and dies away
			ParticleSystem.ColorOverLifetimeModule col = glow.colorOverLifetime; col.enabled = true;
			var g = new Gradient(); g.SetKeys(new[] { new GradientColorKey(Color.white, 0f) }, new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.02f), new GradientAlphaKey(1f, 0.1f), new GradientAlphaKey(0.35f, 0.3f), new GradientAlphaKey(0.1f, 0.6f), new GradientAlphaKey(0f, 1f) }); col.color = g;
			const int N = 32; var tex = new Texture2D(N, N, TextureFormat.ARGB32, true) { wrapMode = TextureWrapMode.Clamp };
			for (int x = 0; x < N; x++) for (int y = 0; y < N; y++) { float r = Mathf.Clamp01(1f - new Vector2(x + 0.5f - N / 2, y + 0.5f - N / 2).magnitude / (N / 2)); float a = 0.4f * r * r + 0.6f * Mathf.Pow(r, 4f); tex.SetPixel(x, y, new Color(a, a, a, a)); }
			tex.Apply(true, true);
			var m = new Material(sh) { mainTexture = tex }; if (m.HasProperty("_TintColor")) m.SetColor("_TintColor", new Color(0.5f, 0.5f, 0.5f, 0.5f));
			ParticleSystemRenderer pr = go.GetComponent<ParticleSystemRenderer>(); pr.sharedMaterial = m; pr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; pr.minParticleSize = 0f;
			glow.Play();
			FloatingOrigin.RegisterParticleSystem(glow);
			return true;
		}
	}
}
