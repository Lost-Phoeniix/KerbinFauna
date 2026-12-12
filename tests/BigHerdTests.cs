using System;
using System.Diagnostics;
using KerbinFauna.Logic;

// Big herds and schools: spacing holds, a fleeing herd runs as one aligned body and closes up (selfish herd), and the cost grows
// with the herd's size, not its square (the neighbour grid).
static class BigHerdTests
{
    const double dt = 0.02;

    public static void Run()
    {
        var s = CatalogueTests.Stats("strider"); s.RangeSpeed = 0;
        var h = new Herd(s, 500, 31, 0) { Daylight = 1 };
        double t = 0;
        for (int k = 0; k < 6000; k++) h.Step(dt, t += dt);   // 120 s grazing: settled into its area
        double close = ClosestPair(h);
        P.Check("500 striders: nobody stands inside another", close > s.BodyLength * 0.25,   // side by side a strider is 0.4 m wide
            "closest pair " + close.ToString("F2") + " m (body " + s.BodyLength + " m)");

        P.Centre(h, out double cx, out double cy);
        double before = Spread(h, cx, cy);
        h.Threaten(cx + 60, cy, 10);
        string plot = Environment.GetEnvironmentVariable("KF_PLOT");   // a folder: top-down pictures of the herd (grazing, bolt, regrouped)
        var svg = new System.Text.StringBuilder();
        if (plot != null) Panel(svg, h, 0, "grazing (threat appears)", cx + 60, cy);
        // the bolt strings the herd out (the alarm takes seconds to cross it, the front is already running); clear of the threat the
        // leaders ease off and it closes up again
        double pol = 0, widest = 0, last = 0;
        string track = "";
        for (int k = 1; k <= 2000; k++)   // 40 s
        {
            h.Step(dt, t += dt);
            if (plot != null && (k == 200 || k == 600 || k == 2000)) Panel(svg, h, k == 200 ? 1 : k == 600 ? 2 : 3, (k * dt).ToString("F0") + " s after the threat", cx + 60, cy);
            if (k % 100 != 0) continue;
            P.Centre(h, out double fx, out double fy);
            double sp = Spread(h, fx, fy);
            track += sp.ToString("F0") + " ";
            widest = Math.Max(widest, sp); last = sp;
            if (k == 600) pol = Polarisation(h);
        }
        if (plot != null) System.IO.File.WriteAllText(System.IO.Path.Combine(plot, "herd-500-striders.svg"), "<svg xmlns='http://www.w3.org/2000/svg' width='1600' height='430' font-family='sans-serif'><rect width='1600' height='430' fill='#e9efe4'/>" + svg + "</svg>");
        P.Check("500 striders flee as one body, all one way", pol > 0.8, "polarisation " + pol.ToString("F2") + " at 12 s (1 = all the same heading)");
        P.Check("a fleeing herd stays together (selfish herd), it does not scatter", last < before * 1.3 && widest < before * 1.6, "mean distance to the centre every 2 s: " + track + "m (grazing " + before.ToString("F0") + " m)");

        // cost per animal at 250 and 2000 fish: about the same with the grid (it would be 8x with every pair checked)
        var f = CatalogueTests.Stats("lumenfin");
        double small = PerAnimal(f, 250), big = PerAnimal(f, 2000);
        P.Check("cost per animal stays flat from 250 to 2000 (neighbour grid)", big < small * 3, (small * 1000).ToString("F2") + " vs " + (big * 1000).ToString("F2") + " µs per animal and step");
    }

    // one 400 px panel, 160 m across, centred on the herd: a dot and a heading tick per animal (red when fleeing), the threat as a red ring
    static void Panel(System.Text.StringBuilder svg, Herd h, int slot, string title, double tx, double ty)
    {
        P.Centre(h, out double cx, out double cy);
        double ox = slot * 400 + 200, oy = 220, k = 400 / 160.0;
        svg.Append($"<g><rect x='{slot * 400 + 4}' y='24' width='392' height='392' fill='#f7f9f3' stroke='#aab'/><text x='{slot * 400 + 10}' y='17' font-size='14'>{title}</text>");
        string X(double v) => (ox + (v - cx) * k).ToString("F1", System.Globalization.CultureInfo.InvariantCulture);
        string Y(double v) => (oy - (v - cy) * k).ToString("F1", System.Globalization.CultureInfo.InvariantCulture);
        foreach (var a in h.A)
        {
            if (!a.Alive) continue;
            string c = a.State == AnimalState.Flee ? "#c0392b" : "#2c5d3f";
            svg.Append($"<circle cx='{X(a.X)}' cy='{Y(a.Y)}' r='1.6' fill='{c}'/><line x1='{X(a.X)}' y1='{Y(a.Y)}' x2='{X(a.X + 1.8 * Math.Cos(a.Heading))}' y2='{Y(a.Y + 1.8 * Math.Sin(a.Heading))}' stroke='{c}' stroke-width='0.8'/>");
        }
        if (Math.Abs(tx - cx) < 80 && Math.Abs(ty - cy) < 80) svg.Append($"<circle cx='{X(tx)}' cy='{Y(ty)}' r='8' fill='none' stroke='#e74c3c' stroke-width='2'/>");
        svg.Append($"<line x1='{slot * 400 + 300}' y1='405' x2='{slot * 400 + 300 + 20 * k}' y2='405' stroke='#333' stroke-width='2'/><text x='{slot * 400 + 300}' y='400' font-size='11'>20 m</text></g>");
    }

    static double PerAnimal(SpeciesStats s, int n)
    {
        var h = new Herd(s, n, 41, 0);
        double t = 0;
        for (int k = 0; k < 100; k++) h.Step(dt, t += dt);
        P.Centre(h, out double cx, out double cy);
        h.Threaten(cx + 10, cy, 5);   // fleeing: the herding code runs too
        var w = Stopwatch.StartNew();
        for (int k = 0; k < 200; k++) h.Step(dt, t += dt);
        return w.Elapsed.TotalMilliseconds / 200 / n;
    }

    static double ClosestPair(Herd h)
    {
        double m = 1e9;
        for (int i = 0; i < h.A.Length; i++)
            for (int j = i + 1; j < h.A.Length; j++)
                if (h.A[i].Alive && h.A[j].Alive) m = Math.Min(m, Herd.Dist(h.A[i].X - h.A[j].X, h.A[i].Y - h.A[j].Y));
        return m;
    }

    static double Spread(Herd h, double cx, double cy)
    {
        double sum = 0; int n = 0;
        foreach (var a in h.A) if (a.Alive) { sum += Herd.Dist(a.X - cx, a.Y - cy); n++; }
        return sum / Math.Max(n, 1);
    }

    static double Polarisation(Herd h)
    {
        double x = 0, y = 0; int n = 0;
        foreach (var a in h.A) if (a.Alive) { x += Math.Cos(a.Heading); y += Math.Sin(a.Heading); n++; }
        return Herd.Dist(x, y) / Math.Max(n, 1);
    }
}
