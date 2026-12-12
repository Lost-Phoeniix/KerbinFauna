using System;
using System.Collections.Generic;
using KerbinFauna.Logic;

// Hunts with the speeds the game measures from each model's clips (FaunaWorld.Legs, KSP log 2026-12-11), not the cfg's: in KSP
// no film_hunt killed (2026-12-10), most predators' run clips being slower than their prey's.
static class HuntTests
{
    // walk, trot, run (m/s) as measured in KSP; NaN: the cfg's walk stays
    static readonly Dictionary<string, double[]> Game = new Dictionary<string, double[]>
    {
        ["blight_bug"] = new[] { double.NaN, 1.18, 1.96 }, ["pincerling"] = new[] { double.NaN, 1.09, 2.48 }, ["spinecrawler"] = new[] { double.NaN, 1.13, 1.88 },
        ["bul"] = new[] { 0.17, 0.72, 1.12 }, ["c04"] = new[] { 0.24, 0.27, 0.30 }, ["cococlaw"] = new[] { 0.31, 0.66, 1.03 },
        ["diranak"] = new[] { 0.20, 0.40, 0.63 }, ["ditch_dog"] = new[] { 0.17, 0.19, 0.21 }, ["estrasson"] = new[] { 0.32, 0.56, 0.87 },
        ["filin"] = new[] { 1.08, 2.56, 4.00 }, ["gloamer"] = new[] { 0.89, 5.95, 9.29 }, ["h01"] = new[] { 1.14, 2.44, 3.81 },
        ["h02"] = new[] { 0.29, 0.59, 0.91 }, ["h04"] = new[] { 1.31, 2.99, 4.68 }, ["h06"] = new[] { 0.13, 0.27, 0.42 },
        ["h08"] = new[] { 0.11, 1.06, 1.66 }, ["h09"] = new[] { 0.18, 0.38, 0.59 }, ["hachtaha"] = new[] { 0.35, 0.72, 1.13 },
        ["kakty"] = new[] { 0.32, 0.62, 0.96 }, ["lurcher"] = new[] { 1.20, 3.26, 5.10 }, ["needletail"] = new[] { 0.17, 0.20, 0.21 },
        ["strider"] = new[] { 1.21, 7.81, 12.20 }, ["zerx"] = new[] { 0.32, 0.60, 0.93 },
    };

    static SpeciesDef Measured(Catalogue c, string name)
    {
        SpeciesDef d = c.Species.Find(s => s.Name == name);
        if (Game.TryGetValue(name, out double[] v))
        {
            if (!double.IsNaN(v[0])) d.Stats.WalkSpeed = v[0];
            d.Stats.TrotSpeed = v[1]; d.Stats.RunSpeed = v[2];
            d.Stats.StalkSpeed = Math.Min(d.Stats.StalkSpeed, d.Stats.WalkSpeed * 0.7);   // as Legs does
        }
        return d;
    }

    // one hungry predator pair 40 m from a herd of 8 (as film_hunt places them), up at its hour, 10 min: kills
    static int Hunts(string predName, string preyName, int seeds, Action<string> trace = null)
    {
        int kills = 0;
        for (int seed = 1; seed <= seeds; seed++)
        {
            var c = CatalogueTests.Load();
            SpeciesDef pred = Measured(c, predName), prey = Measured(c, preyName);
            double day = pred.Stats.Activity == Activity.Night ? 0.05 : 1;
            var e = new Ecosystem();
            var q = e.Add(new Herd(prey.Stats, 8, seed, 0) { Daylight = day }, prey, null, 0, 0);
            var p = e.Add(new Herd(pred.Stats, 2, seed + 1000, 0) { Daylight = day, Hunger = 0 }, pred, null, 0, 0);
            P.Centre(q.Herd, out double cx, out double cy);
            p.OffsetX = cx + 40 - p.Herd.A[0].X; p.OffsetY = cy - p.Herd.A[0].Y;
            int killed = 0; e.Killed = (m, i, by) => killed++;
            double t = 0;
            for (int k = 0; k < 30000 && killed == 0; k++)
            {
                e.Step(0.02, t += 0.02);
                if (trace != null && seed == 1 && k % 50 == 0)
                {
                    var a = p.Herd.A[0]; double best = 1e9; string ps = "";
                    foreach (var b in q.Herd.A) { if (!b.Alive) continue; double d = Herd.Dist(b.X + q.OffsetX - a.X - p.OffsetX, b.Y + q.OffsetY - a.Y - p.OffsetY); if (d < best) { best = d; ps = b.State + " " + b.Speed.ToString("F2"); } }
                    trace($"  t={t:F0} {predName} {a.State} v={a.Speed:F2} st={a.Stamina:F2}  nearest {preyName} {best:F1} m ({ps})");
                }
            }
            if (killed > 0) kills++;
        }
        return kills;
    }

    public static void Trace(string pred, string prey) => Hunts(pred, prey, 1, Console.WriteLine);

    // every land predator's pairs with the game's speeds: it hunts only prey it can outrun, and those it does catch
    public static void Run()
    {
        var c0 = CatalogueTests.Load();
        string skipped = "", hunted = ""; int pairs = 0, caught = 0, idle = 0;
        foreach (SpeciesDef pred0 in c0.Species)
        {
            if (pred0.Stats.Diet != Diet.Predator || pred0.Stats.Medium != Medium.Land || !Game.ContainsKey(pred0.Name)) continue;
            SpeciesDef pred = Measured(c0, pred0.Name);
            int has = 0;
            foreach (SpeciesDef prey0 in c0.Species)
            {
                if (!Catalogue.Eats(pred, prey0) || !Game.ContainsKey(prey0.Name)) continue;
                SpeciesDef prey = Measured(c0, prey0.Name);
                if (!Ecosystem.Hunts(pred, prey)) { skipped += " " + pred.Name + ">" + prey.Name; continue; }
                has++; pairs++;
                int k = Hunts(pred.Name, prey.Name, 10);
                if (k > 0) caught++;
                hunted += " " + pred.Name + ">" + prey.Name + " " + k + "/10";
            }
            if (has == 0) idle++;
        }
        P.Check("game speeds: a land predator hunts only prey it can outrun (1.1x)", skipped.Contains("c04>kakty") && skipped.Contains("gloamer>strider") && skipped.Contains("lurcher>h04") && !skipped.Contains("gloamer>bul"), "left alone:" + skipped);
        P.Check("game speeds: the prey it hunts it catches (each pair at least once in 10 hunts, most pairs)", caught >= pairs - 1 && pairs >= 6, caught + " of " + pairs + " pairs kill;" + hunted + "; " + idle + " predators can't outrun any of their prey (they prowl)");
    }

    public static void Report()
    {
        var c = CatalogueTests.Load();
        foreach (SpeciesDef pred in c.Species)
        {
            if (pred.Stats.Diet != Diet.Predator || pred.Stats.Medium != Medium.Land) continue;
            foreach (SpeciesDef prey in c.Species)
            {
                if (!Catalogue.Eats(pred, prey) || !Game.ContainsKey(prey.Name) || !Game.ContainsKey(pred.Name)) continue;
                int k = Hunts(pred.Name, prey.Name, 10);
                Console.WriteLine($"  {pred.Name} ({Game[pred.Name][2]:F2} m/s) on {prey.Name} ({Game[prey.Name][2]:F2} m/s): {k} of 10 hunts kill");
            }
        }
    }
}
