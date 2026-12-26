// Animals of land and water in the game (Logic/Shore.cs): their feet's height, the waterline a herd starts at, the spray as they go in and out.
using System;
using KerbinFauna.Logic;
using UnityEngine;

namespace KerbinFauna
{
	public sealed partial class FaunaWorld
	{
		static double Feet(LiveHerd h, int i) => h.herd.S.Sinks ? h.shownAlt[i] : Math.Max(h.shownAlt[i], h.herd.A[i].Z - h.herd.S.Draft * SizeOf(h, i));

		// the nearest waterline within 1 km: eight ways, every 125 m, then halved to 2 m. False: no beach there
		internal static bool Waterline(CelestialBody b, ref double lat, ref double lon)
		{
			if (!b.ocean) return false;
			double la = lat, lo = lon, deg = 180 / Math.PI / b.Radius, cos = Math.Max(Math.Cos(lat * Math.PI / 180), 1e-3); bool dry = b.TerrainAltitude(lat, lon, true) > 0;
			bool Dry(double m, int k) => b.TerrainAltitude(la + m * deg * Math.Sin(k * Math.PI / 4), lo + m * deg * Math.Cos(k * Math.PI / 4) / cos, true) > 0;
			for (double r = 125; r <= 1000; r += 125)
				for (int k = 0; k < 8; k++)
				{
					if (Dry(r, k) == dry) continue;
					double from = r - 125, to = r; for (int n = 0; n < 6; n++) { double m = (from + to) / 2; if (Dry(m, k) == dry) from = m; else to = m; }
					lat = la + to * deg * Math.Sin(k * Math.PI / 4); lon = lo + to * deg * Math.Cos(k * Math.PI / 4) / cos;
					return true;
				}
			return false;
		}

		internal static int Splashes;   // since the scene started (the in-game test reads it)

		// spray where one goes through the surface at a run, and the sound of it
		void Splash(LiveHerd h, int i, in Animal a, Vector3d eye)
		{
			bool under = a.Bed < -0.3 * h.herd.S.Draft;
			if (h.wet == null) { h.wet = new bool[h.herd.A.Length]; for (int k = 0; k < h.wet.Length; k++) h.wet[k] = h.herd.A[k].Bed < -0.3 * h.herd.S.Draft; }
			double out0 = h.herd.S.Draft * SizeOf(h, i);
			if (under && a.Speed > 0.6 && a.Bed > -out0 && a.Z <= 0 && Time.deltaTime > 0f && UnityEngine.Random.value < 6f * Time.deltaTime && MakeDust()) Foam(h, AnimalWorld(h, i), eye, 1);   // wading
			if (under == h.wet[i]) return;
			h.wet[i] = under;
			if (a.Speed < 0.6 || !MakeDust()) return;
			if (!Foam(h, AnimalWorld(h, i), eye, 10)) return;
			Splashes++; Play(h, i, "splash", eye);
		}

		// a swimmer comes up for air: foam round it, and its breath stands over it for a moment
		void Blow(LiveHerd h, int i, in Animal a, Vector3d eye)
		{
			if (h.wet == null) { h.wet = new bool[h.herd.A.Length]; for (int k = 0; k < h.wet.Length; k++) h.wet[k] = true; }
			double top = h.herd.S.Breach + 0.15; if (h.wet[i] ? a.Z < -top : a.Z > -1.5 * top) return;   // no change
			h.wet[i] = !h.wet[i]; if (h.wet[i] || !MakeDust()) return;
			Vector3d p = AnimalWorld(h, i); if (!Foam(h, p, eye, 24)) return;
			Splashes++; Play(h, i, "splash", eye);
			Vector3 up = (Vector3)(p - h.body.position).normalized, nose = (Vector3)(h.body.position + (p - h.body.position).normalized * h.body.Radius) + Rotation(h, i, p) * Vector3.forward * 0.35f * (float)h.sp.Length;
			float k0 = (float)h.sp.Length, light = 0.15f + 0.85f * (float)h.herd.Daylight;
			for (int n = 0; n < 16; n++)
				dust.Emit(new ParticleSystem.EmitParams { position = nose, velocity = up * (0.5f + 0.9f * UnityEngine.Random.value) * Mathf.Sqrt(9.81f * k0) * 0.45f + UnityEngine.Random.insideUnitSphere * 0.08f * k0, startSize = (0.05f + 0.07f * UnityEngine.Random.value) * k0, startLifetime = 1f + UnityEngine.Random.value, rotation = 360f * UnityEngine.Random.value, startColor = new Color(light, light, light, 0.35f) }, 1);
			if (stirred != null && h.herd.Daylight < 0.25) for (int n = 0; n < 12; n++) { float g = n * Mathf.PI / 6; Vector3d away = SpotWorld(h, a.X + 0.5 * k0 * Math.Cos(g), a.Y + 0.5 * k0 * Math.Sin(g), 0); Stir(away, (away - p) , 0.25f * k0, 0.9f, 1f, 2f); }   // a ring of light where it broke through
		}

		bool Foam(LiveHerd h, Vector3d p, Vector3d eye, int puffs)
		{
			Vector3d up = (p - h.body.position).normalized, at = h.body.position + up * h.body.Radius;
			if ((p - eye).magnitude > 600) return false;
			float k0 = (float)h.sp.Length, light = 0.15f + 0.85f * (float)h.herd.Daylight; Vector3 on = (Vector3)up;
			for (int n = 0; n < puffs; n++)
				dust.Emit(new ParticleSystem.EmitParams
				{
					position = (Vector3)at + Vector3.ProjectOnPlane(UnityEngine.Random.insideUnitSphere, on) * 0.4f * k0, velocity = on * (0.6f + 1.2f * UnityEngine.Random.value) * Mathf.Sqrt(k0) + UnityEngine.Random.insideUnitSphere * 0.6f,
					startSize = 0.18f * k0, startLifetime = 0.6f + 0.5f * UnityEngine.Random.value, rotation = 360f * UnityEngine.Random.value, startColor = new Color(light, light, light, 0.5f)
				}, 1);
			return true;
		}
	}
}
