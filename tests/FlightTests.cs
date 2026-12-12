using System;
using KerbinFauna.Logic;

// Fliers, swimmers, the noise model and hearing (shipped cfg values).
static class FlightTests
{
    const double dt = 0.02;

    public static void Run()
    {
        NoiseModel();
        Hearing();
        SometimesFlier("dunewing", 20);
        SometimesFlier("plumebeak", 5);
        SometimesFlier("flitter", 15);
        SometimesFlier("sailcrest", 5);
        SometimesFlier("duskvane", 8);
        SometimesFlier("emberkite", 10);
        AlwaysFlier();
        Swimmers();
        NoCatchInTheAir();
        Wingbeats();
    }

    // Pennycuick's wingbeat law against measured birds: herring gull (0.8 kg, 1.3 m) about 3 Hz, rock dove (0.35 kg, 0.65 m) 6-8 Hz
    static void Wingbeats()
    {
        double gull = Herd.Wingbeat(0.8, 1.3), dove = Herd.Wingbeat(0.35, 0.65);
        P.Check("wingbeat: gull about 3 Hz, pigeon 6-8 Hz (Pennycuick)", gull > 2.5 && gull < 4 && dove > 6 && dove < 8.5, "gull " + gull.ToString("F1") + " Hz, pigeon " + dove.ToString("F1") + " Hz");
    }

    static void NoiseModel()
    {
        double l = Noise.Rocket(200);
        P.Check("noise: two equal sources are 3 dB louder", Math.Abs(Noise.Add(l, l) - l - 3.01) < 0.01);
        P.Check("noise: fades with distance, and Reach inverts it", Noise.At(l, 100, Noise.AirAbsorb) > Noise.At(l, 1000, Noise.AirAbsorb) && Math.Abs(Noise.At(l, Noise.Reach(l, 80, Noise.AirAbsorb), Noise.AirAbsorb) - 80) < 0.01);
        double rocket = Noise.Reach(Noise.Rocket(200), 80, Noise.AirAbsorb), jet = Noise.Reach(Noise.Jet(100), 80, Noise.AirAbsorb),
            prop = Noise.Reach(Noise.Propeller(10), 80, Noise.AirAbsorb), rover = Noise.Reach(Noise.Wheels(10), 80, Noise.AirAbsorb);
        P.Check("noise: a rocket carries furthest, a rover least", rocket > jet && jet > prop && prop > rover && rover < 5,
            "80 dB (strider flees) out to: 200 kN rocket " + rocket.ToString("F0") + " m, 100 kN jet " + jet.ToString("F0") + " m, 10 kN prop " + prop.ToString("F0") + " m, rover at 10 m/s " + rover.ToString("F1") + " m");
        P.Check("noise: carries further under water", Noise.Reach(Noise.Propeller(10), 95, Noise.WaterAbsorb) > Noise.Reach(Noise.Propeller(10), 95, Noise.AirAbsorb));
    }

    // a herd that hears a jet: far away they look up, closer they bolt; a quiet rover nearby is ignored
    static void Hearing()
    {
        var s = CatalogueTests.Stats("strider"); s.RangeSpeed = 0;
        string Hear(double level, double dist)
        {
            var h = new Herd(s, 6, 21, 0);
            double t = 0;
            for (int k = 0; k < 100; k++) h.Step(dt, t += dt);
            P.Centre(h, out double cx, out double cy);
            h.Hear(cx + dist, cy, level, Noise.AirAbsorb);
            h.Step(dt, t += dt);
            bool flee = false, alert = false;
            foreach (var a in h.A) { flee |= a.State == AnimalState.Flee; alert |= a.State == AnimalState.Alert; }
            return flee ? "flee" : alert ? "alert" : "calm";
        }
        string jetFar = Hear(Noise.Jet(100), 2000), jetNear = Hear(Noise.Jet(100), 500), rover = Hear(Noise.Wheels(10), 100);
        P.Check("hearing: jet at 2 km = alert, at 500 m = flee, rover at 100 m = calm", jetFar == "alert" && jetNear == "flee" && rover == "calm", jetFar + ", " + jetNear + ", " + rover);

        var e = new Ecosystem();
        var fish = new SpeciesDef { Name = "lumenfin" }; Copy(CatalogueTests.Stats("lumenfin"), fish.Stats);
        var m = e.Add(new Herd(fish.Stats, 20, 22, 0), fish, null, 0, 0);
        P.Centre(m.Herd, out double fx, out double fy);
        e.Hear(fx + 10, fy, Noise.Propeller(10), false);
        bool afterAir = P.All(m.Herd, a => a.State != AnimalState.Flee && a.State != AnimalState.Alert);
        e.Hear(fx + 10, fy, Noise.Propeller(10), true);
        P.Check("fish don't hear airborne noise, do hear a splashed craft", afterAir && P.All(m.Herd, a => a.State == AnimalState.Flee));
    }

    // dunewing: walks and pecks, now and then the flock flies to a new spot and lands; physics limits hold throughout
    static void SometimesFlier(string id, int count)
    {
        var s = CatalogueTests.Stats(id);
        var h = new Herd(s, count, 23, 0) { Daylight = s.Activity == Activity.Night ? 0 : 1 };   // awake: a night flier is tested by night
        double t = 0, stall = 1e9, climb = 0, vAcc = 0, yawJerk = 0, grip = 0, touchdown = 0, maxZ = 0;
        int flights = 0, landings = 0; bool wasUp = false;
        int airSteps = 0, zig = 0; var lastFlip = new int[h.A.Length];   // steps aloft; of them, turn reversals (bank swing over 1 deg) right after another: the body rolled side to side every frame in game
        var prev = (Animal[])h.A.Clone();
        for (int k = 0; k < 90000; k++)   // 30 min
        {
            if (k == 60000) { P.Centre(h, out double cx, out double cy); h.Threaten(cx + 30, cy, 10); }
            h.Step(dt, t += dt);
            bool up = false;
            for (int i = 0; i < h.A.Length; i++)
            {
                Animal a = h.A[i], b = prev[i];
                if (a.Z > 1.5) { stall = Math.Min(stall, a.Speed); up = true; }
                climb = Math.Max(climb, Math.Abs(a.VZ)); maxZ = Math.Max(maxZ, a.Z);
                vAcc = Math.Max(vAcc, Math.Abs(a.VZ - b.VZ) / dt);
                yawJerk = Math.Max(yawJerk, Math.Abs(a.YawRate - b.YawRate) / dt);
                if (a.Z > 1.5) grip = Math.Max(grip, a.Speed * Math.Abs(a.YawRate));
                if (a.Z > 1.5 && b.Z > 1.5) { airSteps++; if (a.YawRate * b.YawRate < 0 && Math.Abs(Math.Atan(a.Speed * a.YawRate / 9.81) - Math.Atan(b.Speed * b.YawRate / 9.81)) > Math.PI / 180) { if (lastFlip[i] == k - 1) zig++; lastFlip[i] = k; } }
                if (b.Z > 0 && a.Z == 0) { touchdown = Math.Max(touchdown, b.Speed); landings++; }
            }
            if (up && !wasUp) flights++;
            wasUp = up;
            Array.Copy(h.A, prev, h.A.Length);
        }
        P.Check(id + ": flies to new spots and lands again", flights >= 3 && landings >= count && P.All(h, a => a.Z == 0), flights + " flights, " + landings + " touchdowns in 30 min, top height " + maxZ.ToString("F0") + " m");
        P.Check(id + ": never slower than its stall speed while up", stall >= s.MinFlySpeed - 1e-9, "slowest " + stall.ToString("F2") + " m/s (min " + s.MinFlySpeed + ")");
        P.Check(id + ": climb and vertical acceleration limits", climb <= s.ClimbRate + 1e-9 && vAcc <= s.Accel + 1e-9, "climb " + climb.ToString("F2") + " m/s, vertical accel " + vAcc.ToString("F2") + " m/s²");
        P.Check(id + ": turns within yawAccel and bank grip", yawJerk <= s.YawAccel + 1e-6 && grip <= s.LateralAccel * 1.01, "yaw accel " + yawJerk.ToString("F2") + ", sideways " + grip.ToString("F2") + " m/s²");
        P.Check(id + ": lands slowly (flare)", touchdown <= s.WalkSpeed * 2.1 + 1e-9, "fastest touchdown " + touchdown.ToString("F2") + " m/s");
        P.Check(id + ": no bank chatter (the turn does not flip side step after step)", zig <= airSteps * 0.001, zig + " back-to-back reversals in " + airSteps + " steps aloft");
    }

    static void AlwaysFlier()
    {
        var s = CatalogueTests.Stats("gyrewing");
        var h = new Herd(s, 3, 24, 0);
        double t = 0, lowest = 1e9, sum = 0; int n = 0;
        for (int k = 0; k < 90000; k++)
        {
            h.Step(dt, t += dt);
            if (k > 15000) foreach (var a in h.A) { lowest = Math.Min(lowest, a.Z); sum += a.Z; n++; }
        }
        P.Check("gyrewing: stays up all day near its soaring height", lowest > 1.5 && Math.Abs(sum / n - s.FlyHeight) < s.FlyHeight * 0.4, "lowest " + lowest.ToString("F0") + " m, mean " + (sum / n).ToString("F0") + " m (flyHeight " + s.FlyHeight + ")");
        h.Daylight = 0;
        for (int k = 0; k < 90000; k++) h.Step(dt, t += dt);
        P.Check("gyrewing: comes down to roost at night", P.All(h, a => a.Z == 0 && a.State == AnimalState.Rest), string.Join("; ", Array.ConvertAll(h.A, a => a.State + " " + a.Z.ToString("F1") + " m " + a.Speed.ToString("F1") + " m/s")));
    }

    static void Swimmers()
    {
        var s = CatalogueTests.Stats("lumenfin");
        var h = new Herd(s, 30, 25, 0);
        double t = 0, shallow = -1e9, deep = 1e9;
        for (int k = 0; k < 30000; k++) { h.Step(dt, t += dt); foreach (var a in h.A) { shallow = Math.Max(shallow, a.Z); deep = Math.Min(deep, a.Z); } }
        P.Check("lumenfin: cruises in its depth band, never at the surface", shallow <= -0.5 && deep >= -(s.SwimDepth + s.DepthRange + 1), "depth " + (-shallow).ToString("F1") + " to " + (-deep).ToString("F1") + " m");
        double before = 0; foreach (var a in h.A) before += a.Z; before /= 30;
        P.Centre(h, out double cx, out double cy);
        h.Threaten(cx + 10, cy, 8);
        for (int k = 0; k < 400; k++) h.Step(dt, t += dt);
        double after = 0; foreach (var a in h.A) after += a.Z; after /= 30;
        P.Check("lumenfin: a scared school bolts and dives", after < before - s.DepthRange * 0.5 && P.MinDist(h, cx + 10, cy) > 20, "mean depth " + (-before).ToString("F1") + " -> " + (-after).ToString("F1") + " m");
    }

    // a land predator never takes a bird that is in the air
    static void NoCatchInTheAir()
    {
        int kills = 0, airKills = 0;
        for (int seed = 1; seed <= 10; seed++)
        {
            var e = new Ecosystem();
            var bird = new SpeciesDef { Name = "dunewing" }; Copy(CatalogueTests.Stats("dunewing"), bird.Stats);
            var pred = new SpeciesDef { Name = "gloamer" }; Copy(CatalogueTests.Stats("gloamer"), pred.Stats);   // empty prey list: every grazer
            var q = e.Add(new Herd(bird.Stats, 15, seed, 0) { Daylight = 0.2 }, bird, null, 0, 0);
            var p = e.Add(new Herd(pred.Stats, 1, seed + 50, 0) { Daylight = 0.1, Hunger = 0 }, pred, null, 0, 0);
            P.Centre(q.Herd, out double cx, out double cy); p.OffsetX = cx + 150 - p.Herd.A[0].X; p.OffsetY = cy - p.Herd.A[0].Y;
            e.Killed = (m, i, by) => { kills++; if (m.Herd.A[i].Z > 0.3) airKills++; };
            double t = 0;
            for (int k = 0; k < 30000; k++) e.Step(dt, t += dt);
        }
        P.Check("a land predator never takes a bird in the air", airKills == 0, kills + " kills on the ground, " + airKills + " in the air (10 hunts)");
    }

    static void Copy(SpeciesStats f, SpeciesStats t) { foreach (var fi in typeof(SpeciesStats).GetFields()) fi.SetValue(t, fi.GetValue(f)); }
}
