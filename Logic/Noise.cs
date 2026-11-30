// Pure C#: how loud a craft is and how loud it is where an animal stands. Levels in dB at 1 m from the source.
// Spreading loss 20·log10(r), plus absorption per metre (air ~0.005 dB/m broadband, water ~0.0005 dB/m). No air, no sound.
// shortcut: broadband levels picked to give believable reach (a small rocket is heard for kilometres, a rover for ~100 m),
// not acoustics of real engines; refine per engine type if players find the reach wrong.
using System;

namespace KerbinFauna.Logic
{
	public static class Noise
	{
		public const double AirAbsorb = 0.005, WaterAbsorb = 0.0005;
		public const double VacuumAtm = 0.005;   // below this static pressure nothing carries

		public static double Rocket(double thrustKN) => thrustKN > 0 ? 135 + 10 * Math.Log10(thrustKN) : 0;
		public static double Jet(double thrustKN) => thrustKN > 0 ? 125 + 10 * Math.Log10(thrustKN) : 0;
		public static double Propeller(double thrustKN) => thrustKN > 0 ? 110 + 10 * Math.Log10(thrustKN) : 0;   // piston, electric
		public static double Rotor(double rpm) => rpm > 10 ? 100 + 20 * Math.Log10(rpm / 200) : 0;
		public static double Wheels(double speed) => speed > 1 ? 85 + 20 * Math.Log10(speed / 10) : 0;

		/// <summary>Sum of incoherent sources (energies add).</summary>
		public static double Add(double a, double b)
		{
			if (a <= 0) return b; if (b <= 0) return a;
			return 10 * Math.Log10(Math.Pow(10, a / 10) + Math.Pow(10, b / 10));
		}

		/// <summary>Level at distance r (m) from a source of `level` dB at 1 m.</summary>
		public static double At(double level, double r, double absorb)
		{
			if (level <= 0) return double.NegativeInfinity;
			r = Math.Max(r, 1);
			return level - 20 * Math.Log10(r) - absorb * r;
		}

		/// <summary>Distance at which the level has fallen to `threshold` (0 if never above it).</summary>
		public static double Reach(double level, double threshold, double absorb)
		{
			if (At(level, 1, absorb) <= threshold) return 0;
			double lo = 1, hi = 1;
			while (At(level, hi, absorb) > threshold && hi < 1e7) hi *= 2;
			for (int i = 0; i < 40; i++) { double m = 0.5 * (lo + hi); if (At(level, m, absorb) > threshold) lo = m; else hi = m; }
			return lo;
		}
	}
}
