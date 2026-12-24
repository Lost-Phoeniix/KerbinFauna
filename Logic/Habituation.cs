// Pure C#: animals get used to a craft that stays put and quiet (a base). Real animals habituate to a harmless fixture in days to
// weeks: its scare distances down to a quarter after 10 Kerbin days, half of that lost after each scare.
// A craft that settles more than 500 m from where it got used to is new to the animals there.
using System;
using System.Collections.Generic;
using System.Globalization;

namespace KerbinFauna.Logic
{
	public sealed class Habituation
	{
		public const double Days = 10, Day = 21600, Floor = 0.25, Near = 500;
		sealed class Craft { public double H, Time, Lat, Lon; public bool Calm; public string Body; }
		readonly Dictionary<Guid, Craft> crafts = new Dictionary<Guid, Craft>();

		/// <summary>The craft seen at universal time `time`, calm (down, still and quiet) or not, at lat/lon (degrees) on a world of
		/// `radius` m. Calm since the last look: it grows by the time between (also while unloaded); calm again after a scare: half gone.</summary>
		public void See(Guid id, bool calm, double time, string body, double lat, double lon, double radius)
		{
			if (!crafts.TryGetValue(id, out Craft c)) crafts[id] = c = new Craft { Time = time, Body = body, Lat = lat, Lon = lon };
			if (calm && (c.Body != body || Apart(c.Lat, c.Lon, lat, lon, radius) > Near)) { c.H = 0; c.Body = body; c.Lat = lat; c.Lon = lon; }
			else if (calm && c.Calm) c.H = Math.Min(1, c.H + Math.Max(0, time - c.Time) / (Days * Day));
			else if (calm) c.H *= 0.5;
			c.Time = time; c.Calm = calm;
		}

		public double Of(Guid id) => crafts.TryGetValue(id, out Craft c) ? c.H : 0;
		/// <summary>Seconds of quiet until they are used to it.</summary>
		public double Left(Guid id) => (1 - Of(id)) * Days * Day;
		/// <summary>What the craft's scare distances are multiplied by.</summary>
		public double Scale(Guid id) => 1 - (1 - Floor) * Of(id);
		/// <summary>dB off its noise: heard as from 1/Scale as far (spherical spreading), the same shrink for the ears as for the eyes.</summary>
		public double Quieter(Guid id) => 20 * Math.Log10(Scale(id));

		static double Apart(double la0, double lo0, double la1, double lo1, double r)
		{
			double d = Math.PI / 180, a = Math.Pow(Math.Sin((la1 - la0) * d / 2), 2) + Math.Cos(la0 * d) * Math.Cos(la1 * d) * Math.Pow(Math.Sin((lo1 - lo0) * d / 2), 2);
			return 2 * r * Math.Asin(Math.Min(1, Math.Sqrt(a)));
		}

		public void Clear() => crafts.Clear();

		/// <summary>One line per craft still there (`exists`) that the animals know or that is settling.</summary>
		public IEnumerable<string> Save(Func<Guid, bool> exists)
		{
			foreach (var kv in crafts)
				if ((kv.Value.H > 0.001 || kv.Value.Calm) && exists(kv.Key))
					yield return string.Join(",", kv.Key.ToString(), R(kv.Value.H), R(kv.Value.Time), kv.Value.Calm.ToString(), kv.Value.Body, R(kv.Value.Lat), R(kv.Value.Lon));
		}

		public void Load(string line)
		{
			string[] p = line.Split(',');
			if (p.Length != 7 || !Guid.TryParse(p[0], out Guid id) || !D(p[1], out double h) || !D(p[2], out double t) || !bool.TryParse(p[3], out bool calm) || !D(p[5], out double la) || !D(p[6], out double lo)) return;
			crafts[id] = new Craft { H = Math.Max(0, Math.Min(1, h)), Time = t, Calm = calm, Body = p[4], Lat = la, Lon = lo };
		}

		static string R(double v) => v.ToString("R", CultureInfo.InvariantCulture);
		static bool D(string s, out double v) => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v);
	}
}
