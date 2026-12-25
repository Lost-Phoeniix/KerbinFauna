// Pure C#: which sounds a species has (SOUND node), how loud one is at the ear, how often a herd calls, and which sounds get one of the few voices.
using System;
using System.Collections.Generic;
using System.Globalization;

namespace KerbinFauna.Logic
{
	/// <summary>One sound: "file" or "file, loudness, lowest pitch, highest pitch". File as KSP names it: under GameData, without its ending; loudness in dB at 1 m.
	/// Several files to choose from by chance: "file; file; file", each with a pitch of its own if need be: "file:0.8; file:1.1".</summary>
	public sealed class SoundDef
	{
		public string File; public double Level, PitchMin = 0.9, PitchMax = 1.1;

		// "file" or "file:pitch"
		static string Split(string one, out double own)
		{
			own = 1; one = one.Trim(); int c = one.LastIndexOf(':');
			return c > 0 && double.TryParse(one.Substring(c + 1), NumberStyles.Float, CultureInfo.InvariantCulture, out own) ? one.Substring(0, c).Trim() : one;
		}
		public string[] Files => Array.ConvertAll(File.Split(';'), f => Split(f, out _));
		int last = -1;
		/// <summary>One of its files by chance, never the same twice running, and the pitch to play it at.</summary>
		public string Take(Random rng, out double pitch)
		{
			string[] f = File.Split(';'); int k = 0;
			if (f.Length > 1) { k = rng.Next(last < 0 ? f.Length : f.Length - 1); if (last >= 0 && k >= last) k++; last = k; }
			string one = Split(f[k], out double own);
			pitch = own * (PitchMin + rng.NextDouble() * (PitchMax - PitchMin)); return one;
		}

		public static SoundDef From(string kind, string value, out string wrong)
		{
			wrong = null;
			string[] p = (value ?? "").Split(',');
			var d = new SoundDef { File = p[0].Trim().Replace('\\', '/'), Level = Sounds.Usual[kind] };
			foreach (string f in d.File.Split(';')) if (Split(f, out double own).Length == 0) d.File = ""; else if (!(own >= 0.1 && own <= 3)) wrong = "pitch is 0.1 to 3";
			if (d.File.Length == 0) { wrong = "needs a file"; return null; }
			bool Read(int i, double min, double max, ref double v)
			{
				if (p.Length <= i) return true;
				if (!double.TryParse(p[i].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double x) || !(x >= min && x <= max)) return false;
				v = x; return true;
			}
			if (!Read(1, 0, 140, ref d.Level)) wrong = "loudness is 0 to 140 dB";
			else if (!Read(2, 0.1, 3, ref d.PitchMin) || !Read(3, 0.1, 3, ref d.PitchMax) || d.PitchMin > d.PitchMax) { wrong = "pitch is 0.1 to 3, the lower one first"; d.PitchMin = 0.9; d.PitchMax = 1.1; }
			return d;
		}

		public override string ToString() => File + ", " + Level.ToString("0.#", CultureInfo.InvariantCulture) + ", " + PitchMin.ToString("0.##", CultureInfo.InvariantCulture) + ", " + PitchMax.ToString("0.##", CultureInfo.InvariantCulture);
	}

	public static class Sounds
	{
		// each kind, and how loud it is when the config doesn't say (dB at 1 m)
		public static readonly Dictionary<string, double> Usual = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase)
			{ { "call", 85 }, { "alarm", 95 }, { "footstep", 65 }, { "wings", 65 }, { "splash", 70 } };
		public const int Voices = 16;
		public const double Full = 70, Quiet = 30;   // dB at the ear: played at full volume; not played at all

		/// <summary>dB at the ear, r m away. atm: pressure where it sounds (thin air carries less, a vacuum nothing). The water's surface lets nothing through but a splash on it.</summary>
		public static double AtEar(double level, double r, double atm, bool earUnder, bool sourceUnder, bool onSurface = false)
		{
			if (!onSurface && earUnder != sourceUnder) return double.NegativeInfinity;
			if (earUnder) return Noise.At(level, r, Noise.WaterAbsorb);
			return atm <= Noise.VacuumAtm ? double.NegativeInfinity : Noise.At(level, r, Noise.AirAbsorb) + 10 * Math.Log10(Math.Min(atm, 10));
		}

		/// <summary>Volume 0..1 for a level at the ear: amplitude, so it halves with twice the distance.</summary>
		public static double Volume(double db) => db < Quiet ? 0 : Math.Min(1, Math.Pow(10, (db - Full) / 20));

		/// <summary>Highest pitch (Hz) that still carries r m: air swallows about 1.5 dB per km at 1 kHz, four times as much an octave higher, so far calls sound dull (3 dB down here).
		/// Water swallows next to nothing over these distances.</summary>
		public static double Highs(double r, bool under) => under ? 22000 : Math.Min(22000, 1000 * Math.Sqrt(3 / (0.0015 * Math.Max(r, 1))));

		/// <summary>Calls a second of a calm herd: one in 40 s, three times as many at dawn and dusk.</summary>
		public static double CallRate(double daylight) => (daylight > 0.02 && daylight < 0.98 ? 3 : 1) / 40.0;

		/// <summary>When in a gait cycle (0..1) feet come down. y: each foot bone's height at even times through the cycle. Bones that hardly move or
		/// never come near the ground (folded wings, control bones) are none; what lands within 0.06 of a cycle is one step (toes, a trot's pairs).</summary>
		public static float[] Touches(float[][] y, float height)
		{
			var at = new System.Collections.Generic.List<float>(); if (y.Length == 0) return new float[0];
			float floor = float.MaxValue; foreach (float[] b in y) floor = Math.Min(floor, Min(b));
			foreach (float[] b in y)
			{
				float low = Min(b), swing = -Min(Array.ConvertAll(b, v => -v)) - low; int n = b.Length;
				if (swing < 0.003f * height || low > floor + 0.15f * height) continue;
				bool up = false;
				for (int k = 0; k < 2 * n; k++)   // the first round only finds whether it is up as the second begins
				{
					float v = b[k % n]; if (v > low + 0.5f * swing) up = true;
					else if (up && v <= low + 0.25f * swing) { up = false; if (k >= n) at.Add((float)(k - n) / n); }
				}
			}
			at.Sort(); for (int k = at.Count - 1; k > 0; k--) if (at[k] - at[k - 1] < 0.06f) at.RemoveAt(k);
			if (at.Count > 1 && at[0] + 1 - at[at.Count - 1] < 0.06f) at.RemoveAt(at.Count - 1);
			return at.ToArray();
		}
		static float Min(float[] b) { float m = float.MaxValue; foreach (float v in b) m = Math.Min(m, v); return m; }

		/// <summary>Whether one of those moments was passed between two times of the clip (in cycles, going up).</summary>
		public static bool Passed(float[] at, float from, float to)
		{
			foreach (float t in at) if (Math.Floor(to - t) > Math.Floor(from - t)) return true;
			return false;
		}

		/// <summary>The voice a new sound gets: a free one, or that of the quietest if it is louder; -1: none.</summary>
		public static int Pick(double[] loud, double db)
		{
			int q = 0;
			for (int i = 1; i < loud.Length; i++) if (loud[i] < loud[q]) q = i;
			return loud[q] < db ? q : -1;
		}
	}
}
