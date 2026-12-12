using System;
using KerbinFauna.Logic;

// Offline checks of everything in Logic/: herd motion and behaviour, the species catalogue with the shipped cfg files, the ecosystem, the camera.
static class P
{
    static int fails;
    public static void Check(string name, bool ok, string info = "")
    {
        Console.WriteLine((ok ? "PASS " : "FAIL ") + name + "  " + info);
        if (!ok) fails++;
    }

    static void Main()
    {
        if (Environment.GetEnvironmentVariable("TRACE") == "1") { Trace.Hunt(); return; }
        if (Environment.GetEnvironmentVariable("HUNT") is string hp) { if (hp == "all") HuntTests.Report(); else HuntTests.Trace(hp.Split(',')[0], hp.Split(',')[1]); return; }
        HerdTests();
        CatalogueTests.Run();
        BehaviourTests.Run();
        FlightTests.Run();
        EcologyTests.Run();
        HuntTests.Run(); HuntTests.Ends();
        BigHerdTests.Run();
        MigrationTests.Run();
        PhotoTests.Run();
        Console.WriteLine(fails == 0 ? "ALL PASS" : fails + " FAILED");
        Environment.Exit(fails == 0 ? 0 : 1);
    }

    public static SpeciesStats Strider() => CatalogueTests.Stats("strider");   // the shipped cfg values, so tests and game agree
    const double dt = 0.02;

    static void HerdTests()
    {
        var s = Strider();
        double t = 1000;

        // motion limits over 10 min with a threat every 90 s
        var h = new Herd(s, 12, 1, t);
        double maxLat = 0, maxAcc = 0, maxStep = 0;
        var prev = (Animal[])h.A.Clone();
        for (int k = 0; k < 30000; k++)
        {
            if (k % 4500 == 100) h.Threaten(h.A[0].X + 30, h.A[0].Y, 6);
            h.Step(dt, t += dt);
            for (int i = 0; i < h.A.Length; i++)
            {
                Animal a = h.A[i], b = prev[i];
                double dh = Math.Abs(Math.IEEERemainder(a.Heading - b.Heading, 2 * Math.PI)) / dt;
                maxLat = Math.Max(maxLat, dh * Math.Max(a.Speed, b.Speed));
                maxAcc = Math.Max(maxAcc, Math.Abs(a.Speed - b.Speed) / dt);
                maxStep = Math.Max(maxStep, Herd.Dist(a.X - b.X, a.Y - b.Y));
            }
            Array.Copy(h.A, prev, h.A.Length);
        }
        Check("turns stay within lateral acceleration", maxLat <= s.LateralAccel * 1.10, maxLat.ToString("F2") + " m/s^2 (limit 7, 10% for the step's speed change)");
        Check("speed changes within forward acceleration", maxAcc <= s.Accel + 1e-9, maxAcc.ToString("F2") + " m/s^2");
        Check("no jumps", maxStep <= s.RunSpeed * dt + 1e-9, maxStep.ToString("F3") + " m per step");

        // a calm herd stays together and spaced over 10 min
        h = new Herd(s, 12, 2, t);
        for (int k = 0; k < 30000; k++) h.Step(dt, t += dt);
        Centre(h, out double cx, out double cy);
        double far = 0, minGap = 1e9;
        for (int i = 0; i < 12; i++) { far = Math.Max(far, Herd.Dist(h.A[i].X - cx, h.A[i].Y - cy)); for (int j = i + 1; j < 12; j++) minGap = Math.Min(minGap, Herd.Dist(h.A[i].X - h.A[j].X, h.A[i].Y - h.A[j].Y)); }
        Check("calm herd stays together", far < s.Spread * 1.6, "farthest " + far.ToString("F0") + " m from centre");
        Check("animals keep apart", minGap > s.BodyLength * 0.4, "closest pair " + minGap.ToString("F2") + " m");
        Check("calm herd walks slowly", MaxSpeed(h) <= s.WalkSpeed + 0.8, "max " + MaxSpeed(h).ToString("F2") + " m/s");

        // flee, then calm down again
        h = new Herd(s, 10, 3, t);
        for (int k = 0; k < 500; k++) h.Step(dt, t += dt);
        Centre(h, out cx, out cy);
        double before = MinDist(h, cx + 60, cy);
        h.Threaten(cx + 60, cy, 5);
        for (int k = 0; k < 500; k++) h.Step(dt, t += dt);
        Check("herd flees from the threat", MinDist(h, cx + 60, cy) > before + 50, before.ToString("F0") + " -> " + MinDist(h, cx + 60, cy).ToString("F0") + " m");
        for (int k = 0; k < 6000; k++) h.Step(dt, t += dt);
        Check("herd grazes again after the threat", All(h, a => a.State != AnimalState.Flee));

        // alert: between the flee and alert distances they stop and face it
        h = new Herd(s, 8, 4, t);
        for (int k = 0; k < 300; k++) h.Step(dt, t += dt);
        Centre(h, out cx, out cy);
        double tx = cx + 220, ty = cy;
        for (int k = 0; k < 400; k++) { if (k % 25 == 0) h.Threaten(tx, ty, 5); h.Step(dt, t += dt); }
        double worst = 0;
        foreach (var a in h.A) worst = Math.Max(worst, Math.Abs(Math.IEEERemainder(Math.Atan2(ty - a.Y, tx - a.X) - a.Heading, 2 * Math.PI)));
        Check("alert herd stands and faces the threat", All(h, a => a.State == AnimalState.Alert) && MaxSpeed(h) < 0.3 && worst < 0.35, "max speed " + MaxSpeed(h).ToString("F2") + ", worst facing error " + worst.ToString("F2") + " rad");
        h.Threaten(cx + 500, cy, 5, 600);
        Check("a wide threat (API radius) is felt", All(h, a => a.State == AnimalState.Flee));

        // day and night
        h = new Herd(s, 8, 5, t) { Daylight = 0 };
        for (int k = 0; k < 30000; k++) h.Step(dt, t += dt);
        Check("day animals rest at night", All(h, a => a.State == AnimalState.Rest) && MaxSpeed(h) < 0.05, "max speed " + MaxSpeed(h).ToString("F2"));
        h.Daylight = 1;
        double moved = 0; var start = (Animal[])h.A.Clone();
        for (int k = 0; k < 30000; k++) h.Step(dt, t += dt);
        for (int i = 0; i < 8; i++) moved = Math.Max(moved, Herd.Dist(h.A[i].X - start[i].X, h.A[i].Y - start[i].Y));
        Check("and wake up by day", moved > 5, "moved up to " + moved.ToString("F0") + " m");
        var nocturnal = Strider(); nocturnal.Activity = Activity.Night;
        h = new Herd(nocturnal, 8, 6, t) { Daylight = 1 };
        for (int k = 0; k < 30000; k++) h.Step(dt, t += dt);
        Check("night animals rest by day", All(h, a => a.State == AnimalState.Rest));

        // stamina: a long chase tires them down to a trot
        h = new Herd(s, 6, 7, t);
        double early = 0, late = 0;
        for (int k = 0; k < 9000; k++)
        {
            var a0 = h.A[0];
            if (k % 25 == 0) h.Threaten(a0.X - 50 * Math.Cos(a0.Heading), a0.Y - 50 * Math.Sin(a0.Heading), 5);   // a pursuer 50 m behind animal 0
            h.Step(dt, t += dt);
            if (k == 1000) early = h.A[0].Speed;
            if (k == 8999) late = h.A[0].Speed;
        }
        Check("sprint then tire to a trot", early > s.RunSpeed * 0.95 && late <= s.TrotSpeed * 1.05 + 0.1, early.ToString("F1") + " -> " + late.ToString("F1") + " m/s after 3 min");

        // the grazing area wanders smoothly, bounded, the same for the same seed
        h = new Herd(s, 1, 8, 0);
        var h2 = new Herd(s, 1, 8, 0);
        double top = 0, maxR = 0; bool same = true;
        h.AnchorAt(0, out double px, out double py);
        for (double u = 60; u < 3e6; u += 60)
        {
            h.AnchorAt(u, out double x, out double y); h2.AnchorAt(u, out double x2, out double y2);
            top = Math.Max(top, Herd.Dist(x - px, y - py) / 60); maxR = Math.Max(maxR, Herd.Dist(x, y));
            same &= x == x2 && y == y2; px = x; py = y;
        }
        Check("grazing area drifts no faster than rangeSpeed", top <= s.RangeSpeed * 1.001, top.ToString("F4") + " m/s (limit " + s.RangeSpeed + ")");
        Check("grazing area stays within range", maxR <= s.Range * 1.001, maxR.ToString("F0") + " m");
        Check("same seed, same place (consistent across visits)", same);

        // a time jump (warp) moves the herd with its area, unseen
        h = new Herd(s, 8, 9, t);
        for (int k = 0; k < 100; k++) h.Step(dt, t += dt);
        t += 5 * 21600;
        h.Step(dt, t);
        h.AnchorAt(t, out double ax, out double ay);
        Centre(h, out cx, out cy);
        Check("after a warp the herd is at its grazing area", Herd.Dist(cx - ax, cy - ay) < s.Spread * 1.5, Herd.Dist(cx - ax, cy - ay).ToString("F0") + " m from it");

        // same seed and inputs give the same animals (no hidden randomness)
        h = new Herd(s, 6, 10, 0); h2 = new Herd(s, 6, 10, 0);
        for (int k = 0; k < 5000; k++) { if (k == 1000) { h.Threaten(30, 0, 5); h2.Threaten(30, 0, 5); } h.Step(dt, k * dt); h2.Step(dt, k * dt); }
        Check("deterministic", h.A[3].X == h2.A[3].X && h.A[3].Heading == h2.A[3].Heading);

        // sea at x > 80: grazing never goes there, a herd fleeing towards it turns along the shore
        var calm = Strider(); calm.RangeSpeed = 0;
        h = new Herd(calm, 10, 5, t) { Habitable = (x, y) => x < 80 };
        double maxX = -1e9;
        for (int k = 0; k < 30000; k++) { if (k == 1000) h.Threaten(-100, 0, 20); h.Step(dt, t += dt); foreach (var a in h.A) maxX = Math.Max(maxX, a.X); }
        Check("stays out of the sea", maxX < 95, "max x " + maxX.ToString("F1") + " m (shore at 80; momentum)");

        // a clearing (the space centre) over where the herd starts grazing, its own spot (0, 0) just outside: nobody stays in it, nobody grazes into it
        double qx = 0, qy = 0, qr = 0;
        Func<double, double, bool> clear = (x, y) => (x - qx) * (x - qx) + (y - qy) * (y - qy) > qr * qr;
        h = new Herd(Strider(), 30, 9, t) { Habitable = clear };
        qx = h.GroupX; qy = h.GroupY; qr = Math.Min(Math.Sqrt(qx * qx + qy * qy) - 5, 40);
        int rawIn = 0, startIn = 0, laterIn = 0;
        foreach (var a in h.A) if (!clear(a.X, a.Y)) rawIn++;
        h.Settle();
        foreach (var a in h.A) if (!clear(a.X, a.Y)) startIn++;
        for (int k = 0; k < 30000; k++) { h.Step(dt, t += dt); foreach (var a in h.A) if ((a.X - qx) * (a.X - qx) + (a.Y - qy) * (a.Y - qy) < (qr - 5) * (qr - 5)) laterIn++; }
        Check("clearing stays clear", rawIn > 0 && startIn == 0 && laterIn == 0, rawIn + " placed inside, " + startIn + " left after Settle, " + laterIn + " steps 5 m deep inside later");

        // eaten animals stay out
        h = new Herd(s, 5, 6, t);
        h.A[2].Alive = false;
        double x2b = h.A[2].X;
        for (int k = 0; k < 3000; k++) h.Step(dt, t += dt);
        Check("eaten animal does not move or count", h.A[2].X == x2b && h.AliveCount == 4);
    }

    public static bool All(Herd h, Func<Animal, bool> f) { foreach (var a in h.A) if (a.Alive && !f(a)) return false; return true; }
    public static void Centre(Herd h, out double x, out double y) { x = y = 0; int n = 0; foreach (var a in h.A) if (a.Alive) { x += a.X; y += a.Y; n++; } x /= Math.Max(n, 1); y /= Math.Max(n, 1); }
    public static double MinDist(Herd h, double x, double y) { double m = 1e9; foreach (var a in h.A) if (a.Alive) m = Math.Min(m, Herd.Dist(a.X - x, a.Y - y)); return m; }
    public static double MaxSpeed(Herd h) { double m = 0; foreach (var a in h.A) if (a.Alive) m = Math.Max(m, a.Speed); return m; }
}
