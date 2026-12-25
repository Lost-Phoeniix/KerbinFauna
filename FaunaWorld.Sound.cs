using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using KerbinFauna.Logic;
using UnityEngine;
using UnityEngine.Networking;

namespace KerbinFauna
{
	// Sounds of the animals (a species' SOUND node, Logic/Sounds.cs): calls while calm, an alarm when a herd starts to flee, steps and wingbeats
	// of the near ones with their clips, splashes at the surface. Volume by distance, air and water, as the animals themselves hear.
	public sealed partial class FaunaWorld
	{
		sealed class Voice { public AudioSource src; public AudioLowPassFilter far; public LiveHerd h; public int i; public SoundDef d; public bool splash; }
		readonly Voice[] voices = new Voice[Sounds.Voices]; readonly double[] loud = new double[Sounds.Voices];
		readonly System.Random soundRng = new System.Random();
		static readonly Dictionary<string, AudioClip> clips = new Dictionary<string, AudioClip>(StringComparer.OrdinalIgnoreCase);   // null: on its way, or not to be had
		internal static readonly Dictionary<string, int> Played = new Dictionary<string, int>();   // read by the in-game test
		internal static double TestCalls = 1;   // so many times as often
		internal static int TestVoices => Instance == null ? 0 : Array.FindAll(Instance.voices, v => v?.h != null).Length;

		void Sound(float dt)
		{
			Camera cam = FlightCamera.fetch != null ? FlightCamera.fetch.mainCamera : null;
			if (cam == null) return;
			if (!FaunaParams.Sounds() || MapView.MapIsEnabled) { Hush(); return; }
			Vector3d ear = cam.transform.position;
			for (int k = 0; k < voices.Length; k++)
			{
				Voice v = voices[k]; loud[k] = double.NegativeInfinity;
				if (v?.h == null) continue;
				if (!v.src.isPlaying || !herds.Contains(v.h)) { v.src.Stop(); v.h = null; continue; }
				v.src.transform.position = SoundSpot(v.h, v.i);
				loud[k] = AtEar(v.h, v.i, v.d, ear, v.splash);
				v.src.volume = (float)Sounds.Volume(loud[k]) * GameSettings.AMBIENCE_VOLUME; v.far.cutoffFrequency = Highs(v, ear);
			}
			foreach (LiveHerd h in herds)
			{
				Dictionary<string, SoundDef> s = h.sp.Sounds;
				if (s.Count == 0) continue;
				bool swarm = h.school != null || h.flock != null, scared = h.herd.ThreatTimer > 0 || h.flock != null && h.flock.Scared;
				if (scared && !h.scared) Play(h, One(h), "alarm", ear);
				else if (!scared && h.herd.Awake && soundRng.NextDouble() < dt * Sounds.CallRate(h.herd.Daylight) * (swarm ? 10 : 1) * TestCalls) Play(h, One(h), "call", ear);
				h.scared = scared;
				if (swarm) continue;
				bool water = h.sp.Stats.Medium == Medium.Water; Visual vis = visuals[h.sp];
				for (int i = 0; i < h.near.Length; i++)
				{
					Animal a = h.herd.A[i]; NearModel m = h.near[i];
					if (!a.Alive || m == null) continue;
					if (water)
					{
						if (s.ContainsKey("splash") && a.Speed > 0.2 && soundRng.NextDouble() < dt / 4 && h.body.GetAltitude(AnimalWorld(h, i)) > -0.6 - 0.5 * h.sp.Height) Play(h, i, "splash", ear);
						continue;
					}
					if (m.anim == null || m.clip == null || m.anim[m.clip] == null) continue;
					// a step as each foot comes down, a wingbeat a cycle
					bool fly = m.clip == vis.fly;
					float at = m.anim[m.clip].normalizedTime;
					if (m.beatClip == m.clip && (fly || a.Speed > 0.05 && !Herd.Airborne(a)) && s.ContainsKey(fly ? "wings" : "footstep") && Sounds.Passed(fly ? once : Steps(vis, m, h.sp.Height), m.beat, at)) Play(h, i, fly ? "wings" : "footstep", ear);
					m.beat = at; m.beatClip = m.clip;
				}
			}
		}

		static readonly float[] once = { 0f };
		// when in the clip its feet come down: read off its foot bones once (Animation puts the model back into its pose in the same frame)
		static float[] Steps(Visual vis, NearModel m, double height)
		{
			if (vis.steps.TryGetValue(m.clip, out float[] at)) return at;
			const int n = 32; AnimationClip c = m.anim[m.clip].clip; Transform root = m.go.transform;
			Transform[] feet = vis.feet == null ? new Transform[0] : Array.FindAll(root.GetComponentsInChildren<Transform>(true), t => Array.IndexOf(vis.feet, t.name) >= 0);
			var y = Array.ConvertAll(feet, t => new float[n]);
			for (int f = 0; f < n; f++)
			{
				c.SampleAnimation(m.anim.gameObject, c.length * f / n);
				for (int k = 0; k < feet.Length; k++) y[k][f] = (vis.fix * root.worldToLocalMatrix).MultiplyPoint3x4(feet[k].position).y;
			}
			m.anim.Sample();
			at = Sounds.Touches(y, (float)height);
			if (at.Length == 0) { at = new float[Math.Max(2, Mathf.RoundToInt(c.length * 2f))]; for (int k = 0; k < at.Length; k++) at[k] = (float)k / at.Length; }   // no feet found: a crawler, two steps a second
			return vis.steps[m.clip] = at;
		}

		// for the test and the sound picker: each species' walk and run: clip length (s), the speed it plays at, when feet come down
		internal static string TestSteps()
		{
			var o = new System.Text.StringBuilder();
			foreach (SpeciesDef s in catalogue.Species)
			{
				Visual v; try { v = Vis(s); } catch (Exception) { continue; }
				if (v?.prefab == null || !s.Sounds.ContainsKey("footstep") && !s.Sounds.ContainsKey("wings")) continue;
				NearModel m = MakeNear(v);
				foreach (string clip in new HashSet<string> { v.walk, v.run, v.fly }) if (clip != null && m.anim != null && m.anim[clip] != null)
				{
					m.clip = clip; bool run = clip == v.run && clip != v.walk;
					double speed = clip == v.fly ? v.flapPlay : run ? v.runPlay : s.Stats.WalkSpeed / v.walkClipSpeed;
					o.AppendLine(s.Name + " " + (clip == v.fly ? "wings" : run ? "run" : "walk") + " " + m.anim[clip].length.ToString("F3", System.Globalization.CultureInfo.InvariantCulture) + " " + speed.ToString("F3", System.Globalization.CultureInfo.InvariantCulture) + " "
						+ string.Join(" ", Array.ConvertAll(clip == v.fly ? once : Steps(v, m, s.Height), t => t.ToString("F3", System.Globalization.CultureInfo.InvariantCulture))));
				}
				Destroy(m.go);
			}
			return o.ToString();
		}

		// one of the living, any
		int One(LiveHerd h)
		{
			if (h.school != null || h.flock != null) return 0;
			int from = soundRng.Next(h.herd.A.Length);
			for (int k = 0; k < h.herd.A.Length; k++) if (h.herd.A[(from + k) % h.herd.A.Length].Alive) return (from + k) % h.herd.A.Length;
			return 0;
		}

		static Vector3 SoundSpot(LiveHerd h, int i) => h.school != null || h.flock != null ? SchoolFrame(h).MultiplyPoint3x4(h.school?.Centre ?? h.flock.Centre) : (Vector3)AnimalWorld(h, i);

		static double AtEar(LiveHerd h, int i, SoundDef d, Vector3d ear, bool splash)
		{
			CelestialBody b = h.body; Vector3d p = SoundSpot(h, i); double alt = b.GetAltitude(p);
			return Sounds.AtEar(d.Level, (p - ear).magnitude, b.atmosphere ? b.GetPressure(Math.Max(0, alt)) / 101.325 : 0, b.ocean && b.GetAltitude(ear) < 0, b.ocean && alt < 0, splash);
		}

		static float Highs(Voice v, Vector3d ear) => (float)Sounds.Highs((v.src.transform.position - ear).magnitude, v.h.body.ocean && v.h.body.GetAltitude(ear) < 0);

		void Play(LiveHerd h, int i, string kind, Vector3d ear)
		{
			if (!h.sp.Sounds.TryGetValue(kind, out SoundDef d) || !h.herd.A[i].Alive && h.school == null && h.flock == null) return;
			double db = AtEar(h, i, d, ear, kind == "splash");
			int k = db < Sounds.Quiet ? -1 : Sounds.Pick(loud, db);
			if (k < 0) return;
			AudioClip c = Clip(d.Take(soundRng, out double pitch));
			if (c == null) return;
			Voice v = voices[k] ?? (voices[k] = new Voice { src = Speaker("KerbinFauna voice") });
			if (v.far == null) { v.far = v.src.gameObject.AddComponent<AudioLowPassFilter>(); v.far.lowpassResonanceQ = 0.7f; }
			v.src.Stop(); v.h = h; v.i = i; v.d = d; v.splash = kind == "splash"; loud[k] = db;
			v.src.transform.position = SoundSpot(h, i); v.src.clip = c;
			v.src.pitch = (float)(pitch / SizeOf(h, i));   // a bigger one sounds lower
			v.src.volume = (float)Sounds.Volume(db) * GameSettings.AMBIENCE_VOLUME; v.far.cutoffFrequency = Highs(v, ear);
			v.src.Play();
			Played.TryGetValue(kind, out int n); Played[kind] = n + 1;
		}

		void Hush() { foreach (Voice v in voices) if (v?.h != null) { v.src.Stop(); v.h = null; } }

		// from its place all round, no falloff of Unity's: the volume is set by our own rule
		internal static AudioSource Speaker(string name)
		{
			var s = new GameObject(name).AddComponent<AudioSource>();
			s.playOnAwake = false; s.spatialBlend = 1f; s.dopplerLevel = 0f; s.rolloffMode = AudioRolloffMode.Linear; s.minDistance = 1e6f; s.maxDistance = 2e6f;
			return s;
		}

		/// <summary>The sound file: read by KSP at its start, or now, when it came since (the editor). Null: not here yet, or none.</summary>
		internal static AudioClip Clip(string file)
		{
			if (clips.TryGetValue(file, out AudioClip c)) return c;
			clips[file] = c = GameDatabase.Instance.GetAudioClip(file);
			if (c == null) GameDatabase.Instance.StartCoroutine(Read(file));
			return c;
		}
		internal static void ForgetClip(string file) => clips.Remove(file);

		static IEnumerator Read(string file)
		{
			string path = SoundFile(file);
			if (path == null) { Debug.LogWarning("[KerbinFauna] no sound file GameData/" + file + ".ogg or .wav"); yield break; }
			using (UnityWebRequest www = UnityWebRequestMultimedia.GetAudioClip(new Uri(path).AbsoluteUri, path.EndsWith(".wav", StringComparison.OrdinalIgnoreCase) ? AudioType.WAV : AudioType.OGGVORBIS))
			{
				yield return www.SendWebRequest();
				AudioClip c = null; try { if (string.IsNullOrEmpty(www.error)) c = DownloadHandlerAudioClip.GetContent(www); } catch (Exception e) { Debug.LogWarning("[KerbinFauna] " + e.Message); }
				if (c == null || c.length <= 0) Debug.LogWarning("[KerbinFauna] the sound GameData/" + file + " can't be read" + (www.error != null ? ": " + www.error : "")); else { c.name = file; clips[file] = c; }
			}
		}

		internal static string SoundFile(string file)   // under GameData; a full path stays one (the editor's list of files)
		{
			foreach (string end in new[] { ".ogg", ".wav" }) { string p = Path.Combine(KSPUtil.ApplicationRootPath, "GameData", file + end); if (File.Exists(p)) return Path.GetFullPath(p); }
			return null;
		}
	}
}
