// Pure C#: which sounds a species has (SOUND node), how loud one is at the ear, how often a herd calls, and which sounds get one of the few voices.
using System;
using System.Collections.Generic;
using System.Globalization;

namespace KerbinFauna.Logic
{
	/// <summary>One sound: "file" or "file, loudness, lowest pitch, highest pitch". File as KSP names it: under GameData, without its ending; loudness in dB at 1 m.</summary>
	public sealed class SoundDef
	{
		public string File; public double Level, PitchMin = 0.9, PitchMax = 1.1;

		public static SoundDef From(string kind, string value, out string wrong)
		{
			wrong = null;
			string[] p = (value ?? "").Split(',');
			var d = new SoundDef { File = p[0].Trim().Replace('\\', '/'), Level = Sounds.Usual[kind] };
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

		/// <summary>Calls a second of a calm herd: one in 40 s, three times as many at dawn and dusk.</summary>
		public static double CallRate(double daylight) => (daylight > 0.02 && daylight < 0.98 ? 3 : 1) / 40.0;

		/// <summary>The voice a new sound gets: a free one, or that of the quietest if it is louder; -1: none.</summary>
		public static int Pick(double[] loud, double db)
		{
			int q = 0;
			for (int i = 1; i < loud.Length; i++) if (loud[i] < loud[q]) q = i;
			return loud[q] < db ? q : -1;
		}
	}
}
