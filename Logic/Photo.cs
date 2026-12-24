using System;
using System.Collections.Generic;

namespace KerbinFauna.Logic
{
	/// <summary>One animal (or flock) as a camera sees it: where in the picture, how big, and whether the shot can count.</summary>
	public struct PhotoCandidate
	{
		public string Species;
		public double X, Y;          // viewport 0..1 (0, 0 bottom left)
		public double Distance;      // m from the lens; <= 0: behind the camera
		public double HeightFrac;    // its height over the picture's height
		public double WidthFrac;     // its width over the picture's width
		public bool Blocked;         // terrain between the lens and it
		public bool Alert;           // its herd has noticed something (alert or fleeing)
		public bool Many;            // a flock or a school as one
		public Moment Moment;        // special behaviour it is caught in
	}

	/// <summary>Special behaviour a photo can catch; each is a one-off subject per world, worth Photo.MomentScience.</summary>
	public enum Moment { None, Hunt, Kill, RoostLifting, Stampede, Migration, Rare, OnlyOne, Duel, Mobbing }

	/// <summary>The rules of a good wildlife photo: in the central frame, big enough, in sight, within the camera's reach.</summary>
	public static class Photo
	{
		public const double Frame = 0.6;        // the central frame: the middle 60 % of the picture each way
		public const double MinHeight = 0.15;   // the animal fills at least this much of the picture's height

		/// <summary>Science of each moment on the home world's landed scale, by Moment; settings.cfg huntScience, killScience,
		/// roostScience, stampedeScience, migrationScience, duelScience, mobbingScience (times photoScience, like the species).</summary>
		public static readonly double[] MomentScience = { 0, 15, 20, 10, 10, 15, 20, 25, 15, 20 };
		public static readonly string[] MomentTitle = { "", "a hunt", "a kill", "a flock leaving its roost", "a stampede", "a migration", "a rare colour", "the only one of its kind", "a duel", "a hunter driven off" };
		public static readonly string[] MomentBadge = { "", "Hunt", "Kill", "Flock leaving its roost", "Stampede", "Migration", "Rare colour", "The only one", "Duel", "Hunter driven off" };
		/// <summary>How to come by a moment, in the Bestiary under one not caught yet.</summary>
		public static readonly string[] MomentHint = { "", "Stay near a hunter. Many set out before dusk.", "Stay with a hunter until it has caught something.", "Come close to a small birds' flock at rest.", "Startle a herd of five or more.", "In the first tenth of the year, away from the equator.",
			"Look for the odd one out in a herd.", "KerbNet shows its place as a \"?\".", "Watch a calm herd for a while.", "Stay near a flying hunter. Small birds go for it." };
		public const int StampedeMin = 5;   // fleeing animals in one herd

		/// <summary>The moment a herd animal is caught in: a predator chasing, or stalking prey it has in sight (`onto`), a predator eating its kill (Eat is only
		/// reached through a kill), one of a land herd with at least StampedeMin animals fleeing (the caller counts land herds only).</summary>
		public static Moment MomentOf(AnimalState s, int herdFleeing, bool onto = true) =>
			s == AnimalState.Stalk && onto || s == AnimalState.Chase ? Moment.Hunt : s == AnimalState.Eat ? Moment.Kill
			: s == AnimalState.Flee && herdFleeing >= StampedeMin ? Moment.Stampede : Moment.None;

		/// <summary>The most valuable moment among the shot's good candidates (in the frame, in range, in sight, big enough).</summary>
		public static Moment BestMoment(IList<PhotoCandidate> cs, double range)
		{
			Moment m = Moment.None;
			foreach (PhotoCandidate c in cs)
				if (c.Moment != Moment.None && InFrame(c) && c.Distance <= range && !c.Blocked && c.HeightFrac >= MinHeight && MomentScience[(int)c.Moment] > MomentScience[(int)m]) m = c.Moment;
			return m;
		}

		/// <summary>In the central frame: at least half of it each way, or half the frame filled by one bigger than the frame. Zoomed in
		/// close, an animal taller than the picture had its middle off the frame while its head and neck filled it (KSP 2026-12-16:
		/// "nothing in the frame"). A point-sized one: its middle in the frame.</summary>
		public static bool InFrame(in PhotoCandidate c) => c.Distance > 0 && Half(c.X, c.WidthFrac) && Half(c.Y, c.HeightFrac);

		static bool Half(double at, double size) => Math.Min(at + size / 2, 0.5 + Frame / 2) - Math.Max(at - size / 2, 0.5 - Frame / 2) >= 0.5 * Math.Min(size, Frame);

		/// <summary>The subject of a shot: the biggest good candidate (-1: none), and a line for the viewfinder: what was hit, or why
		/// the most promising one does not count yet.</summary>
		public static int Best(IList<PhotoCandidate> cs, double range, out string why)
		{
			int best = -1, near = -1;
			for (int i = 0; i < cs.Count; i++)
			{
				PhotoCandidate c = cs[i];
				if (!InFrame(c) || c.Distance > range) continue;
				if (near < 0 || c.HeightFrac > cs[near].HeightFrac) near = i;
				if (!c.Blocked && c.HeightFrac >= MinHeight && (best < 0 || (c.Many == cs[best].Many ? c.HeightFrac > cs[best].HeightFrac : cs[best].Many))) best = i;   // an animal of its own before a flock behind it
			}
			if (best >= 0) { why = cs[best].Species + (cs[best].Alert ? ": it has seen you, half the science" : ": good"); return best; }
			if (near < 0) why = "nothing in the frame within " + range.ToString("F0") + " m";
			else if (cs[near].Blocked) why = cs[near].Species + ": out of sight";
			else why = cs[near].Species + ": too small, zoom in or go closer (" + (cs[near].HeightFrac * 100).ToString("F0") + " % of " + (MinHeight * 100).ToString("F0") + ")";
			return -1;
		}

		/// <summary>Science of one half of a species (by camera, or in person) on its home world's landed scale: rarer pays more
		/// (fewer herds per km², fewer kinds of ground) and so does bigger. 1 to 15; Kerbin's 55 species come to about 420 for both halves. The game side multiplies it by settings.cfg `photoScience`.</summary>
		public static double HalfValue(SpeciesDef s)
		{
			if (s.Science > 0) return s.Science / 2;   // the creator's own figure (species key `science`)
			double d = 0; var kinds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			foreach (Habitat h in s.Habitats) { d = Math.Max(d, h.Density); kinds.UnionWith(h.Tags); kinds.UnionWith(h.Biomes); }
			double v = 4 * Math.Sqrt(0.05 / Math.Max(d, 1e-4)) * Math.Sqrt(2.0 / Math.Max(1, kinds.Count)) * Math.Pow(Math.Max(s.Length, s.Height) / 1.2, 1 / 3.0);
			return Math.Min(15, Math.Max(1, Math.Round(v * 2) / 2));
		}

		/// <summary>Data in a shot: the camera's quality (field 0.6, HD 1), halved if the animal had seen you. A later better shot
		/// of the same subject pays only the rest (stock diminishing returns).</summary>
		public static double DataAmount(double quality, bool alert) => quality * (alert ? 0.5 : 1);

		/// <summary>How many times brighter a picture is made (1 to 5): until its brightest twentieth is at a good half of full. A daylight one stays as it is.</summary>
		public static double Exposure(IEnumerable<byte> brightness)
		{
			var many = new int[256]; int n = 0; foreach (byte b in brightness) { many[b]++; n++; }
			int at = 255; for (int above = many[255]; at > 1 && above < 0.05 * n; ) above += many[--at];
			return Math.Max(1, Math.Min(5, 140.0 / at));
		}

		/// <summary>Why a fragile camera's lens cracks now (null: it holds): the airstream on it above `crackPressure` kPa (not inside a
		/// fairing or bay), or more than `crackG` g. A limit of 0 never cracks.</summary>
		public static string Crack(bool shielded, double pressureKPa, double g, double crackPressure, double crackG)
		{
			if (crackPressure > 0 && !shielded && pressureKPa > crackPressure) return pressureKPa.ToString("F1") + " kPa of airstream on the lens";
			if (crackG > 0 && g > crackG) return g.ToString("F1") + " g";
			return null;
		}
	}

	// The camera head and zoom: copied from Unkerbal Things (Dread/ViewLock.cs, the Swarm Imager's head), same author, MIT.

	/// <summary>One axis of a camera head: follows its target at a fixed rate between hard stops.</summary>
	public sealed class GimbalAxis
	{
		public float Min, Max, Rate;
		public float Value { get; private set; }
		public float Target { get; private set; }

		public GimbalAxis(float min, float max, float rate, float start = 0f)
		{
			Min = Math.Min(min, max); Max = Math.Max(min, max); Rate = Math.Max(0.1f, rate);
			Value = Target = Clamp(start);
		}

		float Clamp(float v) => v < Min ? Min : v > Max ? Max : v;

		/// <summary>Push the target by delta degrees; the target never passes a stop.</summary>
		public void Push(float delta) { Target = Clamp(Target + delta); }

		public void Step(float dt)
		{
			float diff = Target - Value, step = Rate * Math.Max(0f, dt);
			Value = Math.Abs(diff) <= step ? Target : Value + Math.Sign(diff) * step;
		}
	}

	/// <summary>A few fixed fields of view; each change takes time.</summary>
	public sealed class ZoomSteps
	{
		public readonly float[] Fovs;
		public readonly float SecondsPerStep;
		public int Index { get; private set; }
		public float Fov { get; private set; }
		public bool Moving => t < 1f;
		float from, t = 1f;

		public ZoomSteps(float[] fovs, float secondsPerStep)
		{
			Fovs = fovs != null && fovs.Length > 0 ? fovs : new[] { 50f };
			SecondsPerStep = Math.Max(0.05f, secondsPerStep);
			Fov = from = Fovs[0];
		}

		public bool In() => Go(Index + 1);
		public bool Out() => Go(Index - 1);

		bool Go(int i)
		{
			if (i < 0 || i >= Fovs.Length || i == Index || t < 1f) return false;
			from = Fov; Index = i; t = 0f;
			return true;
		}

		public void Step(float dt)
		{
			t = Math.Min(1f, t + Math.Max(0f, dt) / SecondsPerStep);
			float e = t * t * (3f - 2f * t);
			Fov = from + (Fovs[Index] - from) * e;
		}

		/// <summary>Magnification against the widest step.</summary>
		public float Power => Fovs[0] / Math.Max(0.1f, Fov);
	}
}
