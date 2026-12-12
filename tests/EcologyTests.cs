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
        grazer.Stats.RunSpeed = 0.9 * pred.Stats.RunSpeed;   // the closest it hunts (Ecosystem.Hunts): the cfg's 13 against 14 m/s it leaves alone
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
        {
            // a predator whose meal is three prey's weight takes three before it eats and rests, attack after attack
            for (int seed = 1; seed <= 60; seed++)
            {
                var (e, prey, hunter) = World(seed, 0.05);
                hunter.Herd.S.Meal = 2.5 * prey.Species.Mass;
                int killed = 0; bool ateEarly = false; e.Killed = (m, i, by) => killed++;
                double t = 0;
                for (int k = 0; k < 60000 && killed < 3; k++) { e.Step(0.02, t += 0.02); if (killed < 3 && hunter.Herd.A[0].State == AnimalState.Eat) ateEarly = true; }
                if (killed < 3) continue;
                bool ate = false;
                for (int k = 0; k < 2000; k++) { e.Step(0.02, t += 0.02); if (hunter.Herd.A[0].State == AnimalState.Eat) ate = true; }
                P.Check("a predator hunts on until it has its meal (meal = 2.5 prey: 3 kills, then it eats)", !ateEarly && ate, "seed " + seed + ": " + killed + " kills, ate before the third " + ateEarly + ", ate after " + ate);
                break;
            }
        }
        {
            // a swimming predator chases in depth too: every kill with the fish within its body length in 3D, not only seen from above
            int swimKills = 0, deep = 0; double worst = 0;
            for (int seed = 1; seed <= 20; seed++)
            {
                var e = new Ecosystem();
                SpeciesDef fish = Def("lumenfin", CatalogueTests.Stats("lumenfin")), pred = Def("clapclap", CatalogueTests.Stats("clapclap"));
                pred.Prey.Add("lumenfin");
                var school = e.Add(new Herd(fish.Stats, 30, seed, 0) { Daylight = 1 }, fish, null, 0, 0);
                var hunter = e.Add(new Herd(pred.Stats, 1, seed + 500, 0) { Daylight = 1, Hunger = 0 }, pred, null, 0, 0);
                P.Centre(school.Herd, out double cx, out double cy);
                hunter.OffsetX = cx + 30 - hunter.Herd.A[0].X; hunter.OffsetY = cy - hunter.Herd.A[0].Y;
                hunter.Herd.A[0].Z = school.Herd.A[0].Z + 6;   // starts 6 m above the fish
                e.Killed = (m, i, by) => { swimKills++; double dz = System.Math.Abs(m.Herd.A[i].Z - hunter.Herd.A[0].Z); worst = System.Math.Max(worst, dz); if (dz > pred.Stats.BodyLength) deep++; };
                double t = 0;
                for (int k = 0; k < 15000; k++) e.Step(0.02, t += 0.02);
            }
            P.Check("a swimming predator catches in 3D (its prey's depth too)", swimKills > 0 && deep == 0, swimKills + " kills, " + deep + " with the fish over a body length above or below; worst " + worst.ToString("F2") + " m");
        }
        {
            // a clapclap after one school fish that dodges as the GPU school's do (Shaders/FishSchool.compute: it sees the predator from
            // 4 + 4 of its lengths, further ahead of its path; flees out of the path and a little away, bursting to 4 m/s, turning up to
            // 8 rad/s; each escape burst held 0.2 s): a catch counts only with the fish at the jaws (the game's check, FaunaWorld.ConfirmCatch). Chased flat out the
            // clapclap turned too wide and never got it (KSP 2026-12-05); closing in slower and lunging, it should, now and then.
            int caught = 0, strikes = 0; double fastest = 0;
            for (int seed = 1; seed <= 20; seed++)
            {
                var e = new Ecosystem();
                SpeciesDef fishDef = Def("lumenfin", CatalogueTests.Stats("lumenfin")), pred = Def("clapclap", CatalogueTests.Stats("clapclap"));
                pred.Prey.Add("lumenfin");
                var one = e.Add(new Herd(fishDef.Stats, 1, seed, 0) { Daylight = 1 }, fishDef, null, 0, 0);
                var hunter = e.Add(new Herd(pred.Stats, 1, seed + 500, 0) { Daylight = 1, Hunger = 0 }, pred, null, 0, 0);
                double L = pred.Stats.BodyLength, fx = one.Herd.A[0].X, fy = one.Herd.A[0].Y, fz = one.Herd.A[0].Z, vx = 0.8, vy = 0, kick = 0;
                var rng = new System.Random(seed);
                double ang = rng.NextDouble() * 6.283;
                hunter.OffsetX = fx + 15 * System.Math.Cos(ang) - hunter.Herd.A[0].X; hunter.OffsetY = fy + 15 * System.Math.Sin(ang) - hunter.Herd.A[0].Y;
                bool got = false;
                e.ConfirmCatch = (p, ci, q, qi) =>
                {
                    Animal h = p.Herd.A[ci];
                    double mx = h.X + p.OffsetX, my = h.Y + p.OffsetY, sx = System.Math.Cos(h.Heading) * 0.5 * L, sy = System.Math.Sin(h.Heading) * 0.5 * L;
                    double rx = fx - mx, ry = fy - my, along = System.Math.Max(0, System.Math.Min(1, (rx * sx + ry * sy) / (sx * sx + sy * sy)));
                    double ex = rx - sx * along, ey = ry - sy * along, ez = fz - h.Z;
                    return got = System.Math.Sqrt(ex * ex + ey * ey + ez * ez) < 0.33 * L;
                };
                double t = 0;
                bool wasLunging = false;
                for (int k = 0; k < 1500 && !got; k++)
                {
                    e.Step(0.02, t += 0.02);
                    Animal h = hunter.Herd.A[0];
                    if (h.Lunge > 0 && !wasLunging) strikes++;
                    wasLunging = h.Lunge > 0;
                    // the fish (the GPU rule, in the herd frame; the hunter's velocity from its heading and speed)
                    double px = h.X + hunter.OffsetX, py = h.Y + hunter.OffsetY, dx = fx - px, dy = fy - py, r = System.Math.Sqrt(dx * dx + dy * dy);
                    double hx = System.Math.Cos(h.Heading), hy = System.Math.Sin(h.Heading);
                    double reach = (4 + 4 * L) * (1 + 0.8 * System.Math.Max(0, (dx * hx + dy * hy) / System.Math.Max(r, 1e-6)));
                    double fear = r < reach ? 1 - r / reach : 0, heading = System.Math.Atan2(vy, vx), speed = System.Math.Sqrt(vx * vx + vy * vy);
                    bool kicks;   // as the GPU: calm, it reacts at once; an escape burst is held 0.2 s (kick counting up from -0.2)
                    if (kick < 0) { kick += 0.02; kicks = kick >= 0; } else { kick -= 0.02; kicks = kick <= 0 || fear > 0.3; }
                    double want = heading;
                    if (kicks)
                    {
                        kick = fear > 0.3 ? -0.2 : 0.6 + 0.8 * rng.NextDouble();
                        if (fear > 0)
                        {
                            double along = dx * hx + dy * hy, sx = dx - along * hx, sy = dy - along * hy, sl = System.Math.Sqrt(sx * sx + sy * sy);
                            if (sl < 1e-3) { sx = dx; sy = dy; sl = r; }
                            want = System.Math.Atan2(sy / sl + dy / r * 0.5, sx / sl + dx / r * 0.5);
                        }
                    }
                    double turn = System.Math.IEEERemainder(want - heading, 2 * System.Math.PI), max = 4 * (1 + fear) * 0.02;
                    heading += System.Math.Max(-max, System.Math.Min(max, turn));
                    double target = 0.8 + fear * (4 - 0.8);
                    speed += System.Math.Max(-6 * 0.02, System.Math.Min(6 * 0.02, target - speed));
                    vx = System.Math.Cos(heading) * speed; vy = System.Math.Sin(heading) * speed;
                    fx += vx * 0.02; fy += vy * 0.02;
                    fastest = System.Math.Max(fastest, speed);
                    ref Animal f = ref one.Herd.A[0];
                    f.X = fx; f.Y = fy; f.Z = fz; f.Heading = heading; f.Speed = speed; f.Alive = !got;
                }
                if (got) caught++;
            }
            // a lone fish is mostly caught (lab predators take most single prey; a school's confusion lowers it, not modelled here), but
            // not by a near-certain first strike: between 30 and 95 % of strikes
            P.Check("a lunging clapclap catches a dodging school fish at its jaws", caught >= 10 && caught <= 0.95 * strikes && caught >= 0.3 * strikes && fastest > 3.9,
                caught + " of 20 hunts (30 s each), " + strikes + " strikes; the fish fled at up to " + fastest.ToString("F1") + " m/s");
        }
        P.Check("hunts succeed about as often as real ones (15-85 %: wolves about 14 %, African wild dogs 60-85 %)", kills >= 9 && kills <= 51, kills + " kills, " + misses + " escapes in 60 hunts of 10 min");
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
