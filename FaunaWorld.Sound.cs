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
		sealed class Voice { public AudioSource src; public LiveHerd h; public int i; public SoundDef d; public bool splash; }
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
			if (!FaunaParams.Sounds()) { Hush(); return; }
			Vector3d ear = cam.transform.position;
			for (int k = 0; k < voices.Length; k++)
			{
				Voice v = voices[k]; loud[k] = double.NegativeInfinity;
				if (v?.h == null) continue;
				if (!v.src.isPlaying || !herds.Contains(v.h)) { v.src.Stop(); v.h = null; continue; }
				v.src.transform.position = SoundSpot(v.h, v.i);
				loud[k] = AtEar(v.h, v.i, v.d, ear, v.splash);
				v.src.volume = (float)Sounds.Volume(loud[k]) * GameSettings.AMBIENCE_VOLUME;
			}
			foreach (LiveHerd h in herds)
			{
				Dictionary<string, SoundDef> s = h.sp.Sounds;
				if (s.Count == 0) continue;
				bool swarm = h.school != null || h.flock != null, scared = h.herd.ThreatTimer > 0 || h.flock != null && h.flockWas == BirdFlock.Mode.Landed && h.flock.Now == BirdFlock.Mode.Flying;
				if (h.flock != null) h.flockWas = h.flock.Now;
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
					// a step for each foot in a stride, a wingbeat a cycle.
					// shortcut: steps evenly through the clip, not at each foot's touch; GaitProbe.Contacts has those if it sounds off
					bool fly = m.clip == vis.fly;
					int n = fly ? 1 : a.Speed > 0.05 && !Herd.Airborne(a) ? Math.Max(2, vis.feet?.Length ?? 2) : 0, at = n == 0 ? 0 : Mathf.FloorToInt(m.anim[m.clip].normalizedTime * n);
					if (n > 0 && at != m.beat && m.beatClip == m.clip) Play(h, i, fly ? "wings" : "footstep", ear);
					m.beat = at; m.beatClip = m.clip;
				}
			}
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

		void Play(LiveHerd h, int i, string kind, Vector3d ear)
		{
			if (!h.sp.Sounds.TryGetValue(kind, out SoundDef d) || !h.herd.A[i].Alive && h.school == null && h.flock == null) return;
			double db = AtEar(h, i, d, ear, kind == "splash");
			int k = db < Sounds.Quiet ? -1 : Sounds.Pick(loud, db);
			AudioClip c = k < 0 ? null : Clip(d.File);
			if (c == null) return;
			Voice v = voices[k] ?? (voices[k] = new Voice { src = Speaker("KerbinFauna voice") });
			v.src.Stop(); v.h = h; v.i = i; v.d = d; v.splash = kind == "splash"; loud[k] = db;
			v.src.transform.position = SoundSpot(h, i); v.src.clip = c;
			v.src.pitch = (float)((d.PitchMin + soundRng.NextDouble() * (d.PitchMax - d.PitchMin)) / SizeOf(h, i));   // a bigger one sounds lower
			v.src.volume = (float)Sounds.Volume(db) * GameSettings.AMBIENCE_VOLUME;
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
