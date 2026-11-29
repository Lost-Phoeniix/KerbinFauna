using System;
using KerbinFauna.Logic;

// Offline checks of Logic/Herd.cs: physical motion limits, grazing, fleeing, habitat edges, eaten animals.
static class P
{
    static int fails;
    static void Check(string name, bool ok, string info)
    {
        Console.WriteLine((ok ? "PASS " : "FAIL ") + name + "  " + info);
        if (!ok) fails++;
    }

    static void Main()
    {
        var s = new SpeciesStats { WalkSpeed = 1.3, RunSpeed = 13, Accel = 6, LateralAccel = 7, PivotRate = 1.2, BodyLength = 1.9, FleeRadius = 140, Spread = 45, CalmAfter = 25 };
        const double dt = 0.02;

        // 1. motion limits over 10 min with a threat every 90 s
        var h = new Herd(s, 12, 1);
        double maxLat = 0, maxAcc = 0, maxStep = 0;
        var prev = (Animal[])h.A.Clone();
        for (int k = 0; k < 30000; k++)
        {
            if (k % 4500 == 100) h.Threaten(h.A[0].X + 30, h.A[0].Y, 6);
            h.Step(dt);
            for (int i = 0; i < h.A.Length; i++)
            {
                Animal a = h.A[i], b = prev[i];
                double dh = Math.Abs(Math.IEEERemainder(a.Heading - b.Heading, 2 * Math.PI)) / dt;
                maxLat = Math.Max(maxLat, dh * Math.Max(a.Speed, b.Speed) );
                maxAcc = Math.Max(maxAcc, Math.Abs(a.Speed - b.Speed) / dt);
                maxStep = Math.Max(maxStep, Herd.Dist(a.X - b.X, a.Y - b.Y));
            }
            Array.Copy(h.A, prev, h.A.Length);
        }
        Check("turns stay within lateral acceleration", maxLat <= s.LateralAccel * 1.10, maxLat.ToString("F2") + " m/s^2 (limit 7, 10% for the step's speed change)");
        Check("speed changes within forward acceleration", maxAcc <= s.Accel + 1e-9, maxAcc.ToString("F2") + " m/s^2");
        Check("no jumps", maxStep <= s.RunSpeed * dt + 1e-9, maxStep.ToString("F3") + " m per step");

        // 2. a calm herd stays together and spaced over 10 min
        h = new Herd(s, 12, 2);
        for (int k = 0; k < 30000; k++) h.Step(dt);
        double cx = 0, cy = 0; foreach (var a in h.A) { cx += a.X; cy += a.Y; } cx /= 12; cy /= 12;
        double far = 0, minGap = 1e9;
        for (int i = 0; i < 12; i++) { far = Math.Max(far, Herd.Dist(h.A[i].X - cx, h.A[i].Y - cy)); for (int j = i + 1; j < 12; j++) minGap = Math.Min(minGap, Herd.Dist(h.A[i].X - h.A[j].X, h.A[i].Y - h.A[j].Y)); }
        Check("calm herd stays together", far < s.Spread * 1.6, "farthest " + far.ToString("F0") + " m from centre");
        Check("animals keep apart", minGap > s.BodyLength * 0.4, "closest pair " + minGap.ToString("F2") + " m");
        Check("calm herd walks slowly", Array.TrueForAll(h.A, a => a.Speed <= s.WalkSpeed * 1.01 + 0.8), "max " + MaxSpeed(h).ToString("F2") + " m/s");

        // 3. flee from a threat, then calm down again
        h = new Herd(s, 10, 3);
        for (int k = 0; k < 500; k++) h.Step(dt);
        double before = MinDist(h, 60, 0);
        h.Threaten(60, 0, 5);
        for (int k = 0; k < 500; k++) h.Step(dt);
        Check("herd flees from the threat", MinDist(h, 60, 0) > before + 50, before.ToString("F0") + " -> " + MinDist(h, 60, 0).ToString("F0") + " m, top speed " + MaxSpeed(h).ToString("F1"));
        for (int k = 0; k < 6000; k++) h.Step(dt);
        Check("herd grazes again after the threat", Array.TrueForAll(h.A, a => a.State != AnimalState.Flee), "");

        // 4. a threat beyond the flee radius is ignored, a wider API radius is not
        h = new Herd(s, 6, 4);
        h.Threaten(500, 0, 5);
        Check("far threat ignored", Array.TrueForAll(h.A, a => a.State != AnimalState.Flee), "");
        h.Threaten(500, 0, 5, 600);
        Check("wide threat felt", Array.TrueForAll(h.A, a => a.State == AnimalState.Flee), "");

        // 5. sea at x > 80: grazing never goes there, a herd fleeing towards it turns along the shore
        h = new Herd(s, 10, 5) { Habitable = (x, y) => x < 80 };
        double maxX = -1e9;
        for (int k = 0; k < 30000; k++) { if (k == 1000) h.Threaten(-100, 0, 20); h.Step(dt); foreach (var a in h.A) maxX = Math.Max(maxX, a.X); }
        Check("stays out of the sea", maxX < 95, "max x " + maxX.ToString("F1") + " m (shore at 80)");

        // 6. eaten animals stay out
        h = new Herd(s, 5, 6);
        h.A[2].Alive = false;
        double x2 = h.A[2].X;
        for (int k = 0; k < 3000; k++) h.Step(dt);
        Check("eaten animal does not move or count", h.A[2].X == x2 && h.AliveCount == 4, "");

        Console.WriteLine(fails == 0 ? "ALL PASS" : fails + " FAILED");
        Environment.Exit(fails == 0 ? 0 : 1);
    }

    static double MinDist(Herd h, double x, double y) { double m = 1e9; foreach (var a in h.A) m = Math.Min(m, Herd.Dist(a.X - x, a.Y - y)); return m; }
    static double MaxSpeed(Herd h) { double m = 0; foreach (var a in h.A) m = Math.Max(m, a.Speed); return m; }
}
