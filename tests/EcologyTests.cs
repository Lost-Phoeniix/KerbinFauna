using KerbinFauna.Logic;

// Predators and prey in one shared frame (Logic/Ecosystem.cs).
static class EcologyTests
{
    static SpeciesStats Gloamer() => CatalogueTests.Stats("gloamer");

    static void Copy(SpeciesStats f, SpeciesStats t) { foreach (var fi in typeof(SpeciesStats).GetFields()) fi.SetValue(t, fi.GetValue(f)); }

    static SpeciesDef Def(string name, SpeciesStats s) { var d = new SpeciesDef { Name = name, Title = name }; Copy(s, d.Stats); return d; }

    // a herd of 8 grazers and one hungry predator 250 m away; offsets as the game side uses them for herds in different cells
    static (Ecosystem, Ecosystem.Member, Ecosystem.Member) World(int seed, double daylight)
    {
        var e = new Ecosystem();
        SpeciesDef grazer = Def("strider", P.Strider()), pred = Def("gloamer", Gloamer());
        var prey = e.Add(new Herd(grazer.Stats, 8, seed, 0) { Daylight = daylight }, grazer, null, 0, 0);
        var hunter = e.Add(new Herd(pred.Stats, 1, seed + 1000, 0) { Daylight = daylight, Hunger = 0 }, pred, null, 0, 0);
        P.Centre(prey.Herd, out double cx, out double cy);
        hunter.OffsetX = cx + 250 - hunter.Herd.A[0].X; hunter.OffsetY = cy - hunter.Herd.A[0].Y;
        return (e, prey, hunter);
    }

    public static void Run()
    {
        int kills = 0, misses = 0, fled = 0;
        bool checkedAfter = false;
        for (int seed = 1; seed <= 60; seed++)
        {
            var (e, prey, hunter) = World(seed, 0.05);   // dusk: the predator is up, the grazers are settling down
            int killed = 0; e.Killed = (m, i, by) => killed++;
            bool sawFlee = false; double t = 0;
            for (int k = 0; k < 30000 && killed == 0; k++) { e.Step(0.02, t += 0.02); foreach (var a in prey.Herd.A) if (a.State == AnimalState.Flee) sawFlee = true; }
            if (killed > 0) kills++; else misses++;
            if (sawFlee) fled++;
            if (killed > 0 && !checkedAfter)
            {
                // after a kill: the predator eats at the carcass, then rests, and does not hunt again before it is hungry
                checkedAfter = true;
                bool ate = false;
                for (int k = 0; k < 30000; k++) { e.Step(0.02, t += 0.02); if (hunter.Herd.A[0].State == AnimalState.Eat) ate = true; }
                P.Check("a fed predator eats, then rests, and doesn't kill again soon", killed == 1 && ate && hunter.Herd.Hunger > 0 && hunter.Herd.A[0].State != AnimalState.Stalk && hunter.Herd.A[0].State != AnimalState.Chase,
                    "seed " + seed + ", state " + hunter.Herd.A[0].State + ", hunger " + hunter.Herd.Hunger.ToString("F0") + " s");
            }
        }
        P.Check("hunts succeed about as often as real ones (15-50 %)", kills >= 9 && kills <= 30, kills + " kills, " + misses + " escapes in 60 hunts of 10 min");
        P.Check("prey run from a hunting predator", fled >= 50, fled + " of 60 herds fled");

        {
            var (e, prey, hunter) = World(3, 1);
            int killed = 0; e.Killed = (m, i, by) => killed++;
            double t = 0;
            for (int k = 0; k < 30000; k++) e.Step(0.02, t += 0.02);
            P.Check("a night predator sleeps by day", killed == 0 && hunter.Herd.A[0].State == AnimalState.Rest, hunter.Herd.A[0].State.ToString());
        }

        {
            var e = new Ecosystem();
            SpeciesDef other = Def("cragbuck", P.Strider()), pred = Def("gloamer", Gloamer());
            pred.Prey.Add("strider");
            var q = e.Add(new Herd(other.Stats, 6, 5, 0) { Daylight = 0 }, other, null, 0, 0);
            e.Add(new Herd(pred.Stats, 1, 6, 0) { Daylight = 0, Hunger = 0 }, pred, null, 0, 0);
            int killed = 0; e.Killed = (m, i, by) => killed++;
            double t = 0;
            for (int k = 0; k < 30000; k++) e.Step(0.02, t += 0.02);
            P.Check("prey list is respected", killed == 0 && q.Herd.AliveCount == 6);
        }

        {
            var e = new Ecosystem();
            var s = P.Strider(); s.RangeSpeed = 0;
            SpeciesDef g = Def("strider", s);
            var far = e.Add(new Herd(g.Stats, 5, 7, 0), g, null, 1000, 0);
            var near = e.Add(new Herd(g.Stats, 5, 8, 0), g, null, 0, 0);
            P.Centre(far.Herd, out double fx, out double fy);
            e.Threaten(1000 + fx + 10, fy, 5);
            P.Check("shared-frame threat hits only the herd there", P.All(far.Herd, a => a.State == AnimalState.Flee) && P.All(near.Herd, a => a.State != AnimalState.Flee));
        }
    }
}
static class Trace
{
    public static void Hunt()
    {
        var m = typeof(EcologyTests).GetMethod("World", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
        var w = ((KerbinFauna.Logic.Ecosystem, KerbinFauna.Logic.Ecosystem.Member, KerbinFauna.Logic.Ecosystem.Member))m.Invoke(null, new object[] { 1, 0.05 });
        var (e, prey, hunter) = w; double t = 0;
        for (int k = 0; k < 30000; k++)
        {
            e.Step(0.02, t += 0.02);
            if (k % 250 == 0)
            {
                var a = hunter.Herd.A[0]; double best = 1e9; string ps = "";
                foreach (var b in prey.Herd.A) { double d = KerbinFauna.Logic.Herd.Dist(b.X + prey.OffsetX - a.X - hunter.OffsetX, b.Y + prey.OffsetY - a.Y - hunter.OffsetY); if (d < best) { best = d; ps = b.State + " " + b.Speed.ToString("F1"); } }
                System.Console.WriteLine($"t={t:F0} pred {a.State} v={a.Speed:F1} st={a.Stamina:F2} hunger={hunter.Herd.Hunger:F0}  nearest prey {best:F0} m ({ps})");
            }
        }
    }
}
