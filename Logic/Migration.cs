// Pure C#: migrations. In its season a flier crosses the country in swarms on their way to the equator, each swarm a few flocks one
// behind the other. Far off a flock is only a point moving at cruise along the swarm's bearing; the game side makes it a GPU flock
// when it comes near the camera and a point again once it has passed (FaunaWorld.Migration.cs).
using System;
using System.Globalization;

namespace KerbinFauna.Logic
{
	public sealed class MigrationDef
	{
		public int Birds = 4000, Flocks = 3;
		public double SeasonFrom, SeasonTo = 0.1;   // fractions of the year
		public double Height = 50, Every = 300, Spacing = 2.8, Gap = 300;   // m over the ground or treetops; s between swarms passing a place; m between birds; m between flocks

		// from a MODEL node: migrationFlock = birds, flocks; migrationSeason = from, to; migrationHeight; migrationEvery; migrationSpacing.
		// Null: the species does not migrate. Without a migrationSpacing: four of its wingspans
		public static MigrationDef From(CfgNode model, double wingspan)
		{
			string flock = model?.Get("migrationFlock");
			if (flock == null) return null;
			var d = new MigrationDef { Spacing = Math.Max(0.5, 4 * wingspan) };
			double[] f = Numbers(flock), s = Numbers(model.Get("migrationSeason"));
			if (f.Length > 0) d.Birds = Math.Max(1, Math.Min(65536, (int)f[0]));
			if (f.Length > 1) d.Flocks = Math.Max(1, (int)f[1]);
			if (s.Length > 1) { d.SeasonFrom = s[0]; d.SeasonTo = s[1]; }
			double[] h = Numbers(model.Get("migrationHeight")), e = Numbers(model.Get("migrationEvery")), sp = Numbers(model.Get("migrationSpacing"));
			if (h.Length > 0) d.Height = h[0];
			if (e.Length > 0) d.Every = Math.Max(10, e[0]);
			if (sp.Length > 0) d.Spacing = sp[0];
			return d;
		}

		static double[] Numbers(string list)
		{
			if (string.IsNullOrEmpty(list)) return new double[0];
			string[] p = list.Split(',');
			var r = new double[p.Length];
			for (int i = 0; i < p.Length; i++) if (!double.TryParse(p[i].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out r[i])) return new double[0];
			return r;
		}
	}

	public static class Migration
	{
		public const double MakeAt = 1500, DropAt = 2500, ForgetAt = 6000;   // m from the camera: a flock made, back to a point, the swarm gone
		public const double Arrived = 3;   // degrees of latitude: within this of the equator they are there, no swarms pass

		// the season: from..to as fractions of the year (to < from: over the year's end)
		public static bool InSeason(double ut, double year, double from, double to)
		{
			double f = (ut % year + year) % year / year;
			return from <= to ? f >= from && f < to : f >= from || f < to;
		}

		// the way to the equator (rad from north, clockwise) give or take `wobble`; NaN where they have arrived
		public static double Bearing(double lat, double wobble) => Math.Abs(lat) < Arrived ? double.NaN : (lat > 0 ? Math.PI : 0) + wobble;

		// a point `metres` along a bearing over a sphere of `radius` (short steps: flat enough)
		public static void Step(ref double lat, ref double lon, double bearing, double metres, double radius)
		{
			lat += metres * Math.Cos(bearing) / radius * (180 / Math.PI);
			lon += metres * Math.Sin(bearing) / (radius * Math.Max(Math.Cos(lat * Math.PI / 180), 1e-3)) * (180 / Math.PI);
		}
	}
}
