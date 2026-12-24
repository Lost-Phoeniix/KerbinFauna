// Glow algae: a bloom in the sea (MODEL bloom = its radius, m) lights up at night where the water is stirred. Each cell flashes once, for a
// moment, and stays where it was: what swims through draws a streak of hundreds of short flashes behind it. Still water stays dark.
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

		// how thickly they float at p: patches some 60 m across, thinning out to the bloom's rim; none by day
		float Bloom(Vector3d p)
		{
			float most = 0f;
			foreach (LiveHerd h in herds)
			{
				if (h.bloom <= 0f || h.body != frameBody) continue;
				float dark = Mathf.Clamp01((float)(1 - 4 * h.herd.Daylight)); if (dark <= 0f) continue;
				FromWorld(h, p, out double x, out double y); float r = (float)Herd.Dist(x, y) / h.bloom; if (r >= 1f) continue;
				most = Mathf.Max(most, dark * Mathf.Clamp01(3f * (1f - r)) * Mathf.Clamp01(3f * Mathf.PerlinNoise((float)(x / 60) + 500f, (float)(y / 60) + 500f) - 0.7f));
			}
			return most;
		}

		void Glow(float dt)
		{
			Camera cam = FlightCamera.fetch != null ? FlightCamera.fetch.mainCamera : null; CelestialBody b = frameBody;
			if (cam == null || b == null || dt <= 0f || !b.ocean || MapView.MapIsEnabled) return;
			bool any = false; foreach (LiveHerd h in herds) any |= h.bloom > 0f && h.herd.Daylight < 0.25;
			if (!any || !MakeGlow()) return;
			Vector3d eye = cam.transform.position; if (b.GetAltitude(eye) > 1500) return;
			Vector3d sea(Vector3d q) => b.position + (q - b.position).normalized * b.Radius;
			// craft and kerbals: along the edge of what is in the water, at the surface
			foreach (Vessel v in FlightGlobals.VesselsLoaded)
			{
				float speed = (float)VelocityOf(v).magnitude; Vector3d at = v.GetWorldPos3D();
				if (v.mainBody != b || speed < 0.4f || (at - eye).magnitude > 8 * GlowReach || !v.Splashed && b.GetAltitude(at) > 0) continue;
				float thick = Bloom(at); if (thick <= 0f) continue;
				int wet = Math.Max(1, v.parts.Count(q => q != null && q.WaterContact));
				foreach (Part part in v.parts)
				{
					if (part == null || !part.WaterContact && b.GetAltitude(part.transform.position) > 0) continue;
					Collider hull = part.collider; Bounds box = hull != null ? hull.bounds : new Bounds(part.transform.position, Vector3.one);
					float wide = Mathf.Max(box.extents.x, Mathf.Max(box.extents.y, box.extents.z)); int n = Count(Mathf.Min(speed * 18f * wide, 500f, 2000f / wet) * thick * dt);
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
					Vector3d p = AnimalWorld(h, i); if ((p - eye).magnitude > GlowReach) continue;
					float thick = Bloom(p); int n = Count((float)a.Speed * 22f * Mathf.Clamp(len, 0.3f, 2f) * thick * dt); if (n == 0) continue;
					Quaternion rot = Rotation(h, i, p);
					for (int k = 0; k < n; k++)
						Flash(p + (Vector3d)(rot * new Vector3((UnityEngine.Random.value < 0.5f ? -1 : 1) * half * (0.7f + 0.4f * UnityEngine.Random.value), (float)h.sp.Height * UnityEngine.Random.value, -len * (0.5f * UnityEngine.Random.value + (float)a.Speed * dt / len * UnityEngine.Random.value))), 0.14f + 0.16f * UnityEngine.Random.value * Mathf.Min(len, 2f), thick, 0.06f);
				}
			}
		}

		// a school: from where its fish were last seen, moved on by their speed; only the fast ones (a slow fish stirs too little)
		void Glow(LiveHerd h, Vector3d eye, float dt)
		{
			Vector4[] at = h.school.Last, v = h.school.LastVel; float age = Time.time - h.school.LastTime; if (at == null || v == null || age > 1.5f || at.Length == 0) return;
			Matrix4x4 m = SchoolFrame(h); Vector3 e = m.inverse.MultiplyPoint3x4((Vector3)eye); float len = (float)h.sp.Length; float thick = Bloom(m.MultiplyPoint3x4(h.school.Centre)); if (thick <= 0f) return;
			// shortcut: 600 fish a frame, chosen by chance, stand for all; look near the camera first if schools ever look patchy
			int tries = Math.Min(600, at.Length); float each = (float)at.Length / tries;
			for (int k = 0; k < tries; k++)
			{
				int i = UnityEngine.Random.Range(0, at.Length); if (at[i].w < 0.5f) continue;
				Vector3 vel = v[i]; float speed = vel.magnitude; if (speed < 0.9f) continue;
				Vector3 p = (Vector3)at[i] + vel * age; if ((p - e).sqrMagnitude > 0.25f * GlowReach * GlowReach) continue;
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
