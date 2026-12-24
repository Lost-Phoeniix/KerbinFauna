// Dust behind land animals that trot or run over dry, loose ground, where there is air for it to hang in: one particle system for the
// whole mod, a puff at the feet close up, fewer and larger ones further off.
using KerbinFauna.Logic;
using UnityEngine;

namespace KerbinFauna
{
	public sealed partial class FaunaWorld
	{
		const int DustMax = 600;
		static readonly System.Collections.Generic.Dictionary<string, Color> dustColour = new System.Collections.Generic.Dictionary<string, Color>();   // settings: DUST { Kerbin = r, g, b }
		ParticleSystem dust; bool dustTried;
		internal static int Puffs;   // since the scene started (the in-game test reads it)

		void Dust(LiveHerd h, int i, in Animal a, Vector3 at, Quaternion rot, float d, float dt)
		{
			if (!h.dusty || a.Speed < 0.8 * h.herd.S.TrotSpeed || a.Z > 0 || d > 3000) return;
			// eight puffs a second beside the camera, two in five seconds and four times the size at 2 km
			float far = 1f + d / 100f, k = (float)h.sp.Length * SizeOf(h, i);
			if (Random.value > dt * 8f / far) return;
			if (!MakeDust()) return;
			float light = 0.12f + 0.88f * (float)h.herd.Daylight, thick = Mathf.Clamp01((float)(a.Speed / h.herd.S.RunSpeed)) * Mathf.Clamp01(k / 1.5f);
			Color c = dustColour[h.body.bodyName];
			Vector3 up = rot * Vector3.up, on = rot * Vector3.forward;
			dust.Emit(new ParticleSystem.EmitParams
			{
				position = at + up * 0.15f * k - on * 0.3f * k + Random.insideUnitSphere * 0.2f * k,
				velocity = on * (float)a.Speed * 0.15f + up * (0.3f + 0.4f * Random.value) + Random.insideUnitSphere * 0.4f,
				startSize = k * Mathf.Min(0.8f * Mathf.Sqrt(far), 4f), startLifetime = 1.5f + Random.value, rotation = 360f * Random.value,
				startColor = new Color(c.r * light, c.g * light, c.b * light, 0.4f * thick)
			}, 1);
			Puffs++;
		}

		bool MakeDust()
		{
			if (dust != null || dustTried) return dust != null;
			dustTried = true;
			Shader sh = Shader.Find("KSP/Particles/Alpha Blended") ?? Shader.Find("Legacy Shaders/Particles/Alpha Blended");
			if (sh == null) { Debug.LogWarning("[KerbinFauna] no particle shader: animals raise no dust"); return false; }
			var go = new GameObject("KerbinFauna dust") { layer = drawLayer }; go.transform.SetParent(transform, false);
			dust = go.AddComponent<ParticleSystem>();
			ParticleSystem.MainModule main = dust.main; main.simulationSpace = ParticleSystemSimulationSpace.World; main.maxParticles = DustMax; main.playOnAwake = false; main.startSpeed = 0f;
			ParticleSystem.EmissionModule e = dust.emission; e.enabled = false;
			ParticleSystem.ShapeModule s = dust.shape; s.enabled = false;
			ParticleSystem.SizeOverLifetimeModule size = dust.sizeOverLifetime; size.enabled = true; size.size = new ParticleSystem.MinMaxCurve(3f, new AnimationCurve(new Keyframe(0f, 0.25f), new Keyframe(1f, 1f)));
			ParticleSystem.ColorOverLifetimeModule col = dust.colorOverLifetime; col.enabled = true;
			var g = new Gradient(); g.SetKeys(new[] { new GradientColorKey(Color.white, 0f) }, new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.02f), new GradientAlphaKey(0.35f, 0.4f), new GradientAlphaKey(0f, 1f) }); col.color = g;
			ParticleSystem.LimitVelocityOverLifetimeModule drag = dust.limitVelocityOverLifetime; drag.enabled = true; drag.limit = 0.3f; drag.dampen = 0.1f;
			const int N = 64; var tex = new Texture2D(N, N, TextureFormat.ARGB32, true) { wrapMode = TextureWrapMode.Clamp };
			for (int x = 0; x < N; x++) for (int y = 0; y < N; y++)
			{
				float r = new Vector2(x + 0.5f - N / 2, y + 0.5f - N / 2).magnitude / (N / 2), soft = Mathf.Clamp01(1f - r);
				tex.SetPixel(x, y, new Color(1f, 1f, 1f, soft * soft * (0.55f + 0.45f * Mathf.PerlinNoise(x * 0.13f, y * 0.13f))));
			}
			tex.Apply(true, true);
			var m = new Material(sh) { mainTexture = tex }; if (m.HasProperty("_TintColor")) m.SetColor("_TintColor", new Color(0.5f, 0.5f, 0.5f, 0.5f));
			ParticleSystemRenderer pr = go.GetComponent<ParticleSystemRenderer>(); pr.sharedMaterial = m; pr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
			dust.Play();
			FloatingOrigin.RegisterParticleSystem(dust);
			return true;
		}
	}
}
