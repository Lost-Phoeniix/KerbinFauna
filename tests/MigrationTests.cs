using System;
using KerbinFauna.Logic;

// Migrations: the season window, the bearing to the equator, a point stepped along it, the shipped flitter's MIGRATION values.
static class MigrationTests
{
    public static void Run()
    {
        const double year = 9201600;   // a Kerbin year (426 days of 6 h)
        P.Check("migration: in season inside the window", Migration.InSeason(0.05 * year + 3 * year, year, 0, 0.1) && !Migration.InSeason(0.5 * year, year, 0, 0.1));
        P.Check("migration: a window over the year's end", Migration.InSeason(0.95 * year, year, 0.9, 0.05) && Migration.InSeason(0.02 * year, year, 0.9, 0.05) && !Migration.InSeason(0.5 * year, year, 0.9, 0.05));
        P.Check("migration: north of the equator they fly south, south of it north, none at it",
            Math.Abs(Migration.Bearing(20, 0) - Math.PI) < 1e-9 && Migration.Bearing(-20, 0) == 0 && double.IsNaN(Migration.Bearing(1, 0)));

        // a swarm from 20 N flying 10 km on a wobbled bearing: nearer the equator by about cos(wobble) x 10 km, and 10 km covered
        double R = 600000, lat = 20, lon = 0, b = Migration.Bearing(lat, 0.3);
        for (int k = 0; k < 1000; k++) Migration.Step(ref lat, ref lon, b, 10, R);
        double south = (20 - lat) * Math.PI / 180 * R, east = lon * Math.PI / 180 * R * Math.Cos((20 + lat) / 2 * Math.PI / 180), d = Math.Sqrt(south * south + east * east);
        P.Check("migration: a point stepped 10 km goes 10 km towards the equator's side", Math.Abs(d - 10000) < 20 && Math.Abs(south - 10000 * Math.Cos(0.3)) < 30 && east < 0,
            south.ToString("F0") + " m south, " + east.ToString("F0") + " m east, " + d.ToString("F0") + " m");

        var flitter = CatalogueTests.Shipped("flitter");
        MigrationDef m = MigrationDef.From(flitter.Model);
        P.Check("migration: flitter migrates (shipped cfg)", m != null && m.Birds >= 1000 && m.Flocks >= 2 && m.SeasonTo > m.SeasonFrom && m.Height > 20,
            m == null ? "no migrationFlock" : m.Flocks + " flocks of " + m.Birds + ", season " + m.SeasonFrom + ".." + m.SeasonTo + ", " + m.Height + " m up, " + m.Spacing + " m apart, every " + m.Every + " s");
        P.Check("migration: a species without migrationFlock does not migrate", MigrationDef.From(CatalogueTests.Shipped("strider").Model) == null);
    }
}
