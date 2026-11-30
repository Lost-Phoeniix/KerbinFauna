using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using KerbinFauna.Logic;

// Times one frame of the fauna logic (Ecosystem.Step plus what FaunaWorld does every 0.5 s: craft sight and noise)
// for a few scenes. Each scene runs 5 times (3 simulated minutes each); medians are printed, since a busy machine adds noise.
// Game-side costs (terrain queries, drawing, model animation) are not in here.
static class Bench
{
    static void Main()
    {
        string gameData = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "..", "GameData");
        var cat = new Catalogue();
        cat.Load(Cfg.Files(gameData, "FAUNA_SPECIES"), Cfg.Files(gameData, "FAUNA_BIOMES"), null);
        Console.WriteLine("runtime " + Environment.Version + "; medians of 5 runs; ms per frame");
        Scene(cat, "typical scene (cap 400)", new[] { "strider:12:10", "cragbuck:6:5", "gloamer:3:2", "dunewing:4:25", "gyrewing:1:3", "lumenfin:3:40" });
        Scene(cat, "stress (2.5x the cap)", new[] { "strider:30:10", "cragbuck:15:5", "gloamer:8:2", "dunewing:10:25", "gyrewing:3:3", "lumenfin:8:40" });
        Scene(cat, "one school of 200", new[] { "lumenfin:1:200" });
    }

    static void Scene(Catalogue cat, string name, string[] mix)
    {
        var mean = new List<double>(); var p99 = new List<double>(); var tick = new List<double>();
        int animals = 0;
        for (int run = 0; run < 5; run++) Run(cat, mix, out animals, mean, p99, tick);
        mean.Sort(); p99.Sort(); tick.Sort();
        Console.WriteLine(name.PadRight(26) + animals.ToString().PadLeft(5) + " animals:  mean " + mean[2].ToString("F3") + "  p99 " + p99[2].ToString("F3")
            + "  0.5-s sight+noise tick " + tick[2].ToString("F3") + "  (" + (mean[2] * 1000 / animals).ToString("F2") + " us/animal)");
    }

    static void Run(Catalogue cat, string[] mix, out int animals, List<double> means, List<double> p99s, List<double> ticks)
    {
        var eco = new Ecosystem();
        var rng = new Random(1);
        int seed = 0; animals = 0;
        foreach (string m in mix)
        {
            string[] p = m.Split(':');
            SpeciesDef s = cat.Species.Find(x => x.Name == p[0]);
            for (int k = 0; k < int.Parse(p[1]); k++)
            {
                var h = new Herd(s.Stats, int.Parse(p[2]), ++seed, 0) { Daylight = 0.6 };
                animals += h.A.Length;
                eco.Add(h, s, null, (rng.NextDouble() - 0.5) * 5000, (rng.NextDouble() - 0.5) * 5000);   // herds over a 5 km square
            }
        }
        const double dt = 0.02;
        double t = 0, slow = 0, tickSum = 0; int tickN = 0;
        var times = new List<double>();
        var sw = new Stopwatch();
        for (int f = 0; f < 9000; f++)   // 3 min at 50 fps
        {
            sw.Reset(); sw.Start();
            slow -= dt;
            bool isTick = slow <= 0;
            if (isTick)
            {
                slow = 0.5;
                // a rover and a low jet moving through the scene, seen and heard, as FaunaWorld.VesselThreats does
                double rx = -2000 + t * 10, jx = 2500 - t * 120;
                eco.Threaten(rx, 0, 8); eco.Hear(rx, 0, Noise.Wheels(10), false);
                eco.Threaten(jx, 300, 8); eco.Hear(jx, 300, Noise.Jet(120), false);
            }
            double tickMs = sw.Elapsed.TotalMilliseconds;
            eco.Step(dt, t += dt);
            sw.Stop();
            if (f < 500) continue;   // skip JIT warm-up
            times.Add(sw.Elapsed.TotalMilliseconds);
            if (isTick) { tickSum += tickMs; tickN++; }
        }
        times.Sort();
        double mean = 0; foreach (double x in times) mean += x;
        means.Add(mean / times.Count); p99s.Add(times[(int)(times.Count * 0.99)]); ticks.Add(tickSum / Math.Max(tickN, 1));
    }
}
