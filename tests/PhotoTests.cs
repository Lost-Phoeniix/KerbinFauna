using System;
using System.Collections.Generic;
using KerbinFauna.Logic;

// The wildlife camera: what makes a shot count (Logic/Photo.cs), the head's stops and the zoom's travel.
static class PhotoTests
{
    static PhotoCandidate C(double x, double y, double dist, double frac, bool blocked = false, bool alert = false, string sp = "strider")
        => new PhotoCandidate { Species = sp, X = x, Y = y, Distance = dist, HeightFrac = frac, Blocked = blocked, Alert = alert };

    public static void Run()
    {
        string why;
        P.Check("photo: centred, big enough, in sight counts", Photo.Best(new[] { C(0.5, 0.5, 50, 0.3) }, 400, out why) == 0 && why == "strider: good", why);
        P.Check("photo: an alert animal still counts, and says so", Photo.Best(new[] { C(0.5, 0.5, 50, 0.3, alert: true) }, 400, out why) == 0 && why.Contains("seen you"), why);
        P.Check("photo: too small asks for zoom", Photo.Best(new[] { C(0.5, 0.5, 300, 0.05) }, 400, out why) == -1 && why.Contains("zoom in"), why);
        P.Check("photo: behind a hill doesn't count", Photo.Best(new[] { C(0.5, 0.5, 50, 0.3, blocked: true) }, 400, out why) == -1 && why.Contains("out of sight"), why);
        P.Check("photo: outside the central frame doesn't count", Photo.Best(new[] { C(0.85, 0.5, 50, 0.3), C(0.5, 0.15, 50, 0.3) }, 400, out why) == -1 && why == "nothing in the frame", why);
        P.Check("photo: behind the camera doesn't count", Photo.Best(new[] { C(0.5, 0.5, -20, 0.3) }, 400, out why) == -1, why);
        P.Check("photo: beyond the camera's reach doesn't count", Photo.Best(new[] { C(0.5, 0.5, 450, 0.3) }, 400, out why) == -1, why);
        var two = new List<PhotoCandidate> { C(0.45, 0.5, 80, 0.2, sp: "small"), C(0.6, 0.55, 40, 0.4, sp: "big"), C(0.5, 0.5, 30, 0.6, blocked: true, sp: "hidden") };
        P.Check("photo: the biggest animal in sight is the subject", Photo.Best(two, 400, out why) == 1 && why.StartsWith("big"), why);

        var pan = new GimbalAxis(-150, 150, 40);
        pan.Push(200); for (int i = 0; i < 500; i++) pan.Step(0.02f);
        P.Check("camera head: stops at its limit, at its rate", pan.Value == 150 && pan.Target == 150, pan.Value.ToString("F1"));
        var zoom = new ZoomSteps(new[] { 50f, 20f, 8f, 4f }, 0.8f);
        zoom.In(); bool busy = !zoom.In();   // a second step waits for the first
        for (int i = 0; i < 50; i++) zoom.Step(0.02f);
        P.Check("zoom: one step at a time, lands on its field of view", busy && zoom.Fov == 20f && Math.Abs(zoom.Power - 2.5f) < 1e-4, zoom.Fov + " deg, " + zoom.Power + "x");

        var all = CatalogueTests.Load().Species;
        double total = 0; foreach (var sp in all) total += 2 * Photo.HalfValue(sp);
        P.Check("photo science: Kerbin's species come to about 350 for both halves", total > 300 && total < 400, total.ToString("F0"));
        double V(string n) => Photo.HalfValue(all.Find(x => x.Name == n));
        P.Check("photo science: the rare giant pays most (capped), the common small bird least", V("colossus") == 15 && V("flitter") == 1 && V("lurcher") > V("cragbuck"), V("colossus") + " / " + V("flitter") + " / " + V("lurcher") + " vs " + V("cragbuck"));
        var own = CatalogueTests.Load("FAUNA_SPECIES { name = mothbeast \n science = 12 \n HABITAT { tags = grassland\n } }\nFAUNA_SPECIES { name = sulker \n science = -3 \n HABITAT { tags = grassland\n } }");
        P.Check("photo science: a creator's own figure (species key science) splits into two halves; a bad one warns and is worked out",
            Photo.HalfValue(own.Species.Find(x => x.Name == "mothbeast")) == 6 && Photo.HalfValue(own.Species.Find(x => x.Name == "sulker")) >= 1 && own.Warnings.Exists(w => w.Contains("sulker: science")),
            Photo.HalfValue(own.Species.Find(x => x.Name == "mothbeast")) + ", " + string.Join("; ", own.Warnings));
        P.Check("HD camera: cracks in the open airstream or over its g, not in a fairing or within limits",
            Photo.Crack(false, 3, 1, 1, 8) != null && Photo.Crack(true, 30, 1, 1, 8) == null && Photo.Crack(true, 0, 9, 1, 8) != null && Photo.Crack(false, 0.5, 7, 1, 8) == null && Photo.Crack(false, 50, 50, 0, 0) == null, "");
        P.Check("photo science: a field shot is 60 %, an HD shot whole, a startled animal half", Photo.DataAmount(0.6, false) == 0.6 && Photo.DataAmount(1, true) == 0.5, "");
        P.Check("moments: stalking or chasing is a hunt, eating a kill, a herd of 5 fleeing a stampede (4 not), grazing nothing",
            Photo.MomentOf(AnimalState.Stalk, 0) == Moment.Hunt && Photo.MomentOf(AnimalState.Chase, 0) == Moment.Hunt && Photo.MomentOf(AnimalState.Eat, 0) == Moment.Kill
            && Photo.MomentOf(AnimalState.Flee, 5) == Moment.Stampede && Photo.MomentOf(AnimalState.Flee, 4) == Moment.None && Photo.MomentOf(AnimalState.Graze, 9) == Moment.None, "");
        PhotoCandidate hunt = C(0.5, 0.5, 50, 0.3), kill = C(0.55, 0.5, 50, 0.3), tiny = C(0.5, 0.5, 50, 0.05), hidden = C(0.5, 0.5, 50, 0.3, blocked: true);
        hunt.Moment = Moment.Hunt; kill.Moment = Moment.Kill; tiny.Moment = Moment.Kill; hidden.Moment = Moment.Kill;
        P.Check("moments: the most valuable good one counts; too small or hidden ones don't",
            Photo.BestMoment(new[] { hunt, kill }, 400) == Moment.Kill && Photo.BestMoment(new[] { hunt, tiny, hidden }, 400) == Moment.Hunt && Photo.BestMoment(new[] { tiny, hidden }, 400) == Moment.None, "");
        double was = Photo.MomentScience[2]; Photo.MomentScience[2] = 0;
        P.Check("moments: a creator's 0 switches one off", Photo.BestMoment(new[] { kill }, 400) == Moment.None, "");
        Photo.MomentScience[2] = was;
    }
}
