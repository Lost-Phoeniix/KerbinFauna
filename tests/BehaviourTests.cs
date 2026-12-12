using System;
using KerbinFauna.Logic;

// Turning physics and the species behaviours, each checked with a measured quantity (shipped cfg values).
static class BehaviourTests
{
    const double dt = 0.02;

    public static void Run()
    {
        foreach (string name in new[] { "strider", "bul", "gloamer", "lumenfin" }) TurnLimits(name);
        NoOvershoot();
        AlarmWave();
        ManyEyes();
        Uphill();
        Cohesion();
        Bunching();
        HerdShape();
    }

    // a grazing herd is longer than wide (its spots along the grazing area's drift, in clumps), not an even disc: over 10 min of
    // grazing, the mean ratio of the herd's long to short axis (from the positions' covariance)
    static void HerdShape()
    {
        var s = CatalogueTests.Stats("strider");
        var h = new Herd(s, 20, 21, 0);
        double t = 0, ratio = 0; int n = 0;
        for (int k = 0; k < 30000; k++)
        {
            h.Step(dt, t += dt);
            if (k % 500 != 499) continue;
            double mx = 0, my = 0; foreach (var a in h.A) { mx += a.X; my += a.Y; } mx /= h.A.Length; my /= h.A.Length;
            double xx = 0, yy = 0, xy = 0; foreach (var a in h.A) { xx += (a.X - mx) * (a.X - mx); yy += (a.Y - my) * (a.Y - my); xy += (a.X - mx) * (a.Y - my); }
            double tr = xx + yy, det = xx * yy - xy * xy, l1 = tr / 2 + Math.Sqrt(Math.Max(0, tr * tr / 4 - det)), l2 = tr - l1;
            ratio += Math.Sqrt(l1 / Math.Max(l2, 1e-9)); n++;
        }
        ratio /= n;
        P.Check("strider: a grazing herd is longer than wide (not a disc)", ratio > 1.5, "long/short axis " + ratio.ToString("F2") + " (an even disc of 20: about 1.3)");
    }

    // over 10 min with scares: the turn rate never jumps, a turning animal never exceeds its grip, and it never spins faster than it can
    static void TurnLimits(string name)
    {
        var s = CatalogueTests.Stats(name);
        var h = new Herd(s, 8, 11, 0);
        double t = 0, yawJerk = 0, grip = 0, spin = 0;
        var prev = (Animal[])h.A.Clone();
        for (int k = 0; k < 30000; k++)
        {
            if (k % 3000 == 100) h.Threaten(h.A[k % 8].X + 30, h.A[k % 8].Y + 10, 6);
            h.Step(dt, t += dt);
            for (int i = 0; i < 8; i++)
            {
                yawJerk = Math.Max(yawJerk, Math.Abs(h.A[i].YawRate - prev[i].YawRate) / dt);
                grip = Math.Max(grip, h.A[i].Speed * Math.Abs(h.A[i].YawRate));
                spin = Math.Max(spin, Math.Abs(h.A[i].YawRate));
            }
            Array.Copy(h.A, prev, 8);
        }
        P.Check(name + ": turn rate changes no faster than yawAccel", yawJerk <= s.YawAccel + 1e-9, yawJerk.ToString("F2") + " rad/s² (limit " + s.YawAccel + ")");
        P.Check(name + ": speed x turn rate within lateralAccel", grip <= s.LateralAccel * 1.01, grip.ToString("F2") + " m/s² (limit " + s.LateralAccel + ")");
        P.Check(name + ": never spins faster than pivotRate", spin <= s.PivotRate + 1e-9, spin.ToString("F2") + " rad/s (limit " + s.PivotRate + ")");
    }

    // a standing animal turning to face something 90° to its left eases in and stops on it, without swinging past
    static void NoOvershoot()
    {
        var s = CatalogueTests.Stats("strider"); s.RangeSpeed = 0;
        var h = new Herd(s, 1, 12, 0);
        h.A[0].Heading = 0; h.A[0].State = AnimalState.Graze; h.A[0].Timer = 100;
        double t = 0, top = -1;
        for (int k = 0; k < 400; k++) { if (k % 25 == 0) h.Threaten(h.A[0].X, h.A[0].Y + 250, 5); h.Step(dt, t += dt); top = Math.Max(top, h.A[0].Heading); }
        double turnTime = 0; // time to reach 90° with the rate ramp: at least the pure-rate time
        P.Check("turning to face: no swing past the target", top <= Math.PI / 2 + 0.03 && Math.Abs(h.A[0].Heading - Math.PI / 2) < 0.02, "peak " + (top * 57.3).ToString("F1") + "°, settles at " + (h.A[0].Heading * 57.3).ToString("F1") + "°");
        // and it takes time: from standstill the rate must build up
        h = new Herd(s, 1, 12, 0); h.A[0].Heading = 0; h.A[0].State = AnimalState.Graze; h.A[0].Timer = 100; t = 0;
        for (int k = 0; k < 400 && h.A[0].Heading < Math.PI / 2 - 0.02; k++) { if (k % 25 == 0) h.Threaten(h.A[0].X, h.A[0].Y + 250, 5); h.Step(dt, t += dt); turnTime = t; }
        P.Check("a quarter turn takes time to build up", turnTime >= (Math.PI / 2) / s.PivotRate, turnTime.ToString("F2") + " s (instant rate would take " + (Math.PI / 2 / s.PivotRate).ToString("F2") + " s)");
    }

    // the bolt spreads: animals far from the first to see the threat start running later
    static void AlarmWave()
    {
        var s = CatalogueTests.Stats("strider"); s.RangeSpeed = 0; s.Spread = 80;
        var h = new Herd(s, 14, 13, 0);
        double t = 0;
        for (int k = 0; k < 200; k++) h.Step(dt, t += dt);
        int first = 0, last = 0; double tx = -1e9;
        for (int i = 0; i < 14; i++) if (h.A[i].X > tx) { tx = h.A[i].X; first = i; }
        double far = 0;
        for (int i = 0; i < 14; i++) { double d = Herd.Dist(h.A[i].X - h.A[first].X, h.A[i].Y - h.A[first].Y); if (d > far) { far = d; last = i; } }
        h.Threaten(h.A[first].X + 80, h.A[first].Y, 10);
        double startFirst = -1, startLast = -1, t0 = t;
        for (int k = 0; k < 1000 && (startFirst < 0 || startLast < 0); k++)
        {
            h.Step(dt, t += dt);
            if (startFirst < 0 && h.A[first].Speed > s.WalkSpeed * 1.5) startFirst = t - t0;
            if (startLast < 0 && h.A[last].Speed > s.WalkSpeed * 1.5) startLast = t - t0;
        }
        P.Check("alarm spreads through the herd", startLast - startFirst > far / 25 * 0.5, "first runs after " + startFirst.ToString("F1") + " s, the one " + far.ToString("F0") + " m away after " + startLast.ToString("F1") + " s");
    }

    // many eyes: each grazer looks up less in a big herd, yet someone is looking more often
    static void ManyEyes()
    {
        var s = CatalogueTests.Stats("strider"); s.RangeSpeed = 0;
        Measure(s, 1, out double lone, out double loneAny);
        Measure(s, 12, out double each, out double any);
        P.Check("a lone grazer looks up about `vigilance` of the time", Math.Abs(lone - s.Vigilance) < 0.1, (lone * 100).ToString("F0") + " %");
        P.Check("in a herd each looks up less, the herd watches more", each < lone * 0.5 && any > loneAny, "each " + (each * 100).ToString("F0") + " %, someone " + (any * 100).ToString("F0") + " % (alone " + (loneAny * 100).ToString("F0") + " %)");
    }

    static void Measure(SpeciesStats s, int n, out double each, out double any)
    {
        var h = new Herd(s, n, 14, 0);
        double t = 0, grazing = 0, scanning = 0, frames = 0, watched = 0;
        for (int k = 0; k < 60000; k++)
        {
            h.Step(dt, t += dt);
            bool someone = false;
            foreach (var a in h.A) { if (a.State == AnimalState.Graze) { grazing++; if (a.Scan > 0) { scanning++; someone = true; } } }
            frames++; if (someone) watched++;
        }
        each = scanning / Math.Max(grazing, 1); any = watched / frames;
    }

    // on a slope, a mountain animal flees uphill, a plains animal straight away
    static void Uphill()
    {
        double gain(double uphill)
        {
            var s = CatalogueTests.Stats("strider"); s.RangeSpeed = 0; s.EscapeUphill = uphill;
            var h = new Herd(s, 6, 15, 0) { Height = (x, y) => 0.4 * y };   // ground rises to the north
            double t = 0;
            for (int k = 0; k < 100; k++) h.Step(dt, t += dt);
            P.Centre(h, out double cx, out double cy);
            h.Threaten(cx + 60, cy, 20);   // from the east
            for (int k = 0; k < 1000; k++) h.Step(dt, t += dt);
            P.Centre(h, out _, out double cy2);
            return cy2 - cy;
        }
        double goat = gain(0.8), deer = gain(0);
        P.Check("escapeUphill 0.8 flees up the slope, 0 doesn't", goat > 40 && Math.Abs(deer) < 20, "northward gain in 20 s: 0.8 " + goat.ToString("F0") + " m, 0 " + deer.ToString("F0") + " m");
    }

    // a cohesive herd flees as one body: headings line up
    static void Cohesion()
    {
        double align(double cohesion)
        {
            var s = CatalogueTests.Stats("strider"); s.RangeSpeed = 0; s.Cohesion = cohesion;
            var h = new Herd(s, 12, 16, 0);
            double t = 0;
            for (int k = 0; k < 100; k++) h.Step(dt, t += dt);
            P.Centre(h, out double cx, out double cy);
            h.Threaten(cx + 20, cy + 10, 20);   // close: herd members see it from different sides
            for (int k = 0; k < 400; k++) h.Step(dt, t += dt);
            double sx = 0, sy = 0; foreach (var a in h.A) { sx += Math.Cos(a.Heading); sy += Math.Sin(a.Heading); }
            return Herd.Dist(sx, sy) / 12;   // 1 = all one way
        }
        double tight = align(0.8), loose = align(0);
        P.Check("a cohesive herd runs as one", tight > 0.95 && tight > loose, "heading alignment " + tight.ToString("F3") + " (cohesion 0.8) vs " + loose.ToString("F3") + " (0)");
    }

    // day animals bed down close together at night
    static void Bunching()
    {
        var s = CatalogueTests.Stats("strider"); s.RangeSpeed = 0;
        var h = new Herd(s, 10, 17, 0);
        double t = 0;
        for (int k = 0; k < 3000; k++) h.Step(dt, t += dt);
        double before = Farthest(h);
        h.Daylight = 0;
        for (int k = 0; k < 30000; k++) h.Step(dt, t += dt);
        double after = Farthest(h);
        P.Check("they bed down close together", P.All(h, a => a.State == AnimalState.Rest) && after < s.Spread * 0.5 && after < before, "farthest from the middle " + before.ToString("F0") + " m by day, " + after.ToString("F0") + " m at night");
    }

    static double Farthest(Herd h) { P.Centre(h, out double cx, out double cy); double m = 0; foreach (var a in h.A) m = Math.Max(m, Herd.Dist(a.X - cx, a.Y - cy)); return m; }
}
