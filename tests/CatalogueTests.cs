using System;
using System.IO;
using KerbinFauna.Logic;

// The species catalogue, read from the shipped GameData files exactly as a third party would write them.
static class CatalogueTests
{
    static readonly string GameData = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "GameData");

    internal static Catalogue Load(string extra = "", params string[] disabled)
    {
        var sp = Cfg.Files(GameData, "FAUNA_SPECIES");
        var bi = Cfg.Files(GameData, "FAUNA_BIOMES");
        foreach (var n in Cfg.Parse(extra, "extra.cfg")) (n.Name == "FAUNA_BIOMES" ? bi : sp).Add(n);
        var c = new Catalogue();
        c.Load(sp, bi, disabled);
        return c;
    }

    static SpeciesDef Get(Catalogue c, string name) => c.Species.Find(s => s.Name == name);
    /// <summary>A fresh copy of a shipped species' stats (tests may change it).</summary>
    public static SpeciesStats Stats(string name) => Get(Load(), name).Stats;
    public static SpeciesDef Shipped(string name) => Get(Load(), name);

    public static void Run()
    {
        var c = Load();
        int n = Directory.GetFiles(Path.Combine(GameData, "Species"), "*.cfg").Length;   // one species per shipped file
        P.Check("shipped cfgs: " + n + " species, no warnings", n >= 6 && c.Species.Count == n && c.Warnings.Count == 0, string.Join(" | ", c.Warnings));
        SpeciesDef strider = Get(c, "strider"), stalker = Get(c, "c04"), gloam = Get(c, "gloamer");
        P.Check("cfg values arrive", strider.Stats.RunSpeed == 13 && strider.Length == 1.9 && gloam.Stats.Diet == Diet.Predator && gloam.Stats.Activity == Activity.Night && strider.Model.Get("asset") == "strider",
            "run " + strider.Stats.RunSpeed + ", length " + strider.Length);
        P.Check("strider lives in Kerbin's grasslands", c.Density(strider, "Kerbin", "Grasslands", 100, 0) == 0.03);
        P.Check("biome names ignore case and spaces", c.Density(strider, "kerbin", "grass lands", 100, 0) == 0.03 && c.Density(strider, "Kerbin", "Tundra", 100, 60) > 0);
        P.Check("not on mountains, ice or sea", c.Density(strider, "Kerbin", "Mountains", 1500, 0) == 0 && c.Density(strider, "Kerbin", "Ice Caps", 100, 80) == 0 && c.Density(strider, "Kerbin", "Water", -50, 0) == 0);
        P.Check("altitude limits", c.Density(strider, "Kerbin", "Highlands", 3000, 0) == 0 && c.Density(stalker, "Kerbin", "Mountains", 1500, 0) == 0.02 && c.Density(stalker, "Kerbin", "Mountains", 1, 0) == 0);
        P.Check("nothing on a body without a biome map", c.Density(strider, "Duna", "Grasslands", 100, 0) == 0 && !c.CanLiveOn(strider, "Duna") && c.CanLiveOn(strider, "Kerbin"));
        P.Check("predator menu", Catalogue.Eats(gloam, strider) && Catalogue.Eats(gloam, Get(c, "bul")) && !Catalogue.Eats(gloam, gloam) && !Catalogue.Eats(strider, gloam));

        // a planet pack maps its biomes once; every tagged species moves in
        c = Load("FAUNA_BIOMES { body = Gael \n Grasslands = grassland \n Peaks = mountain }");
        P.Check("planet pack: tag map brings species to a new body", c.Density(Get(c, "strider"), "Gael", "Grasslands", 50, 0) > 0 && c.Density(Get(c, "c04"), "Gael", "Peaks", 900, 0) > 0 && c.CanLiveOn(Get(c, "gloamer"), "Gael"));

        // a third-party creature: one file, explicit body habitat, own model, eats a stock grazer
        const string lurker = @"
FAUNA_SPECIES
{
    name = lurker
    diet = predator
    prey = strider
    activity = always
    size = 0.5, 0.6, 1.2
    HABITAT { body = Mun
        biomes = Midlands, Canyons
        density = 0.2 }
    HABITAT { tags = desert
        density = 0.05 }
    MODEL { mu = OtherMod/Models/lurker }
}";
        c = Load(lurker);
        var l = Get(c, "lurker");
        P.Check("third-party species loads without warnings", l != null && c.Species.Count == n + 1 && c.Warnings.Count == 0, string.Join(" | ", c.Warnings));
        P.Check("explicit body habitat", c.Density(l, "Mun", "Midlands", 0, 0) == 0.2 && c.Density(l, "Mun", "Highlands", 0, 0) == 0 && c.CanLiveOn(l, "Mun"));
        P.Check("tag habitat on Kerbin too", c.Density(l, "Kerbin", "Deserts", 300, 10) == 0.05);
        P.Check("cross-species prey", Catalogue.Eats(l, Get(c, "strider")) && !Catalogue.Eats(l, Get(c, "bul")));

        // the README's creator example must load cleanly too (copied by creators)
        string readme = File.ReadAllText(Path.Combine(GameData, "..", "README.md"));
        int at = readme.IndexOf("```", readme.IndexOf("### Add a creature")) + 3;
        c = Load(readme.Substring(at, readme.IndexOf("```", at) - at));
        var ex = Get(c, "lurker");
        P.Check("README example loads without warnings", ex != null && c.Warnings.Count == 0 && ex.Stats.ChaseRadius == 25 && ex.Model.Nodes.Count == 1, string.Join(" | ", c.Warnings));

        c = Load("", "strider");
        P.Check("disabledSpecies removes a creature", Get(c, "strider") == null && c.Species.Count == n - 1);
        c = Load("FAUNA_SPECIES { name = strider \n runSpeed = 20 \n runspeeed = 3 \n HABITAT { tags = grassland\n } }");
        P.Check("a later definition replaces one, with a warning", Get(c, "strider").Stats.RunSpeed == 20 && c.Warnings.Exists(w => w.Contains("twice")));
        P.Check("typos are reported", c.Warnings.Exists(w => w.Contains("runspeeed")));
        c = Load("FAUNA_SPECIES { name = biter \n diet = predator \n prey = dragon \n HABITAT { tags = grassland\n } }");
        P.Check("missing prey is reported", c.Warnings.Exists(w => w.Contains("dragon")));
        c = Load("FAUNA_SPECIES { name = ghost \n diet = grazr \n }");
        P.Check("bad enum and no habitat are reported", c.Warnings.Exists(w => w.Contains("diet")) && c.Warnings.Exists(w => w.Contains("no HABITAT")), string.Join(" | ", c.Warnings));
        c = Load("FAUNA_SPECIES { name = blob \n HABITAT { tags = grassland\n }\n MODEL { bundel = x.bundle \n ANIMATION { wlak = Walk\n }\n }\n }");
        P.Check("model typos are reported", c.Warnings.Exists(w => w.Contains("bundel")) && c.Warnings.Exists(w => w.Contains("wlak")) && c.Warnings.Exists(w => w.Contains("needs mu")), string.Join(" | ", c.Warnings));
        P.Check("stable cell seeds", Catalogue.Seed("Kerbin/12/-4/strider") == Catalogue.Seed("Kerbin/12/" + (-4) + "/strider") && Catalogue.Seed("Kerbin/12/-4/strider") != Catalogue.Seed("Kerbin/12/-4/gloamer"));
    }
}
