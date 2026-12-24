// Pure C#: what the creature editor works out from names and text: which clip plays which part, and the files of an animal pack.
using System;
using System.Collections.Generic;
using System.Text;

namespace KerbinFauna.Logic
{
	public static class Creator
	{
		/// <summary>How many triangles a model may have to cost `target`, from speed tests of it (triangles and ms, the newest last).
		/// One test: the cost goes by the triangles alone; more: what doesn't depend on them is known too.</summary>
		public static int Fit(IList<int> triangles, IList<double> ms, double target, int most)
		{
			int n = triangles.Count - 1, o = -1;
			for (int k = 0; k < n; k++) if (Math.Abs(triangles[k] - triangles[n]) > 0.1 * triangles[n]) o = k;   // the newest with another count
			double each = o < 0 ? 0 : (ms[n] - ms[o]) / (triangles[n] - triangles[o]);
			if (each <= 0) each = Math.Max(ms[n], 1e-3) / triangles[n];
			double t = triangles[n] + (target - ms[n]) / each;
			return (int)Math.Round(Math.Max(Math.Min(50, most), Math.Min(most, t)));
		}

		/// <summary>Whether two speed tests can't both hold: the finer model was much cheaper, or the same one cost much more or less.
		/// The computer changed its speed in between (a hot laptop, battery).</summary>
		public static bool Disagree(int triangles, double ms, int other, double otherMs)
		{
			if (Math.Abs(ms - otherMs) < 0.2 || Math.Max(ms, otherMs) < 1.3 * Math.Min(ms, otherMs)) return false;   // the tests' own noise
			return Math.Abs(triangles - other) <= 0.1 * other || triangles > other == ms < otherMs;
		}

		static readonly HashSet<string> dry = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "grassland", "upland", "mountain", "desert", "badland", "tundra", "ice", "forest" };

		/// <summary>Whether an animal finds a home in one of these landscapes: one that lives in water (wet) needs one with water in it (ocean,
		/// shore, swamp, or a word of a planet maker's own), any other needs more than ocean, unless it lives in a layer of air.</summary>
		public static bool HomeFits(IEnumerable<string> tags, bool wet, bool layer)
		{
			foreach (string t in tags) if (wet ? !dry.Contains(t) : layer || !string.Equals(t, "ocean", StringComparison.OrdinalIgnoreCase)) return true;
			return false;
		}

		// words in a biome's name and the kind of place they mean (the first that fits wins each kind)
		static readonly string[][] placeWords = {
			new[] { "ocean", "ocean", "sea", "water", "bay", "gulf", "lake" }, new[] { "shore", "shore", "beach", "coast" },
			new[] { "ice", "ice", "polar", "pole", "glacier", "frozen", "snow" }, new[] { "tundra", "tundra" },
			new[] { "mountain", "mountain", "peak", "range", "summit", "crater rim" }, new[] { "upland", "highland", "upland", "plateau", "mesa" },
			new[] { "desert", "desert", "dune", "sand" }, new[] { "badland", "badland", "canyon", "crag", "rock" },
			new[] { "forest", "forest", "jungle", "wood" }, new[] { "swamp", "swamp", "marsh", "bog", "fen" },
			new[] { "grassland", "grass", "plain", "meadow", "steppe", "lowland", "prairie", "savanna", "field" } };

		/// <summary>The kinds of place (tags) a biome probably is: from its name, else from its land. meanAlt, maxAlt: m above sea level;
		/// slope: degrees, its mean; lat: its mean distance from the equator (degrees); wet: the share of it under the sea.</summary>
		public static List<string> SuggestTags(string name, double meanAlt, double maxAlt, double slope, double lat, double wet)
		{
			var r = new List<string>(); string n = (name ?? "").ToLowerInvariant();
			foreach (string[] w in placeWords)
				for (int k = 1; k < w.Length; k++) if (n.Contains(w[k])) { if (!r.Contains(w[0])) r.Add(w[0]); break; }
			if (r.Count > 0) return r;
			if (wet > 0.5) r.Add("ocean");
			else if (lat > 70) r.Add("ice");
			else if (meanAlt > 3000 || slope > 25) r.Add("mountain");
			else if (meanAlt > 1200 || maxAlt > 2500) r.Add("upland");
			else if (lat > 55) r.Add("tundra");
			else r.Add("grassland");
			if (wet > 0.1 && wet <= 0.5) r.Add("shore");
			return r;
		}

		static readonly HashSet<string> packFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".cfg", ".glb", ".png", ".jpg", ".jpeg", ".dds", ".bundle", ".txt", ".md", ".version", ".dll", ".netkan", ".ogg", ".wav" };
		static readonly HashSet<string> notPacks = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "KerbinFauna", "Squad", "SquadExpansion" };

		/// <summary>Where a zip entry of an animal pack goes: its path under GameData (e.g. "MyPack/Beast/Beast.glb"), "" for a folder or
		/// something outside GameData that is left out (credits beside it, a readme), or null when the zip must not be installed at all
		/// (why: a path climbing out, a file type that isn't a pack's, a folder that isn't a pack's own).</summary>
		public static string PackEntry(string entry, out string why)
		{
			why = null;
			string e = (entry ?? "").Replace('\\', '/');
			if (e.StartsWith("/", StringComparison.Ordinal) || e.Contains(":") || Array.IndexOf(e.Split('/'), "..") >= 0) { why = "a path that leads out of GameData: " + entry; return null; }
			if (!e.StartsWith("GameData/", StringComparison.OrdinalIgnoreCase)) return "";   // beside GameData: not installed
			string rest = e.Substring("GameData/".Length);
			if (rest.Length == 0 || e.EndsWith("/", StringComparison.Ordinal)) return "";
			int slash = rest.IndexOf('/');
			if (slash <= 0) { why = "a file straight in GameData (a pack keeps everything in its own folder): " + rest; return null; }
			if (notPacks.Contains(rest.Substring(0, slash))) { why = "files for " + rest.Substring(0, slash) + ", which isn't an animal pack's folder"; return null; }
			if (!packFiles.Contains(System.IO.Path.GetExtension(rest))) { why = "a file no animal pack needs: " + rest; return null; }
			return rest;
		}

		public static readonly string[] Roles = { "idle", "walk", "run", "graze", "eat", "rest", "alert", "stalk", "die", "fly", "glide", "takeoff", "land", "swim" };

		// words artists use, best first
		static readonly Dictionary<string, string[]> words = new Dictionary<string, string[]>
		{
			{ "idle", new[] { "idle", "iddle", "breath", "stand", "rest pose", "wait" } }, { "walk", new[] { "walk", "wander", "crawl", "slither" } },
			{ "run", new[] { "run", "gallop", "sprint", "trot", "charge" } }, { "graze", new[] { "graz", "eat", "feed", "forag", "peck" } },
			{ "eat", new[] { "eat", "feed", "bite", "graz", "chew" } }, { "rest", new[] { "sleep", "lying", "lie", "lay", "sit", "rest" } },
			{ "alert", new[] { "alert", "look", "aware", "watch", "listen", "roar", "howl" } }, { "stalk", new[] { "stalk", "sneak", "creep", "crouch", "prowl" } },
			{ "die", new[] { "die", "death", "dead", "dying" } }, { "fly", new[] { "fly", "flap", "flight" } }, { "glide", new[] { "glid", "soar" } },
			{ "takeoff", new[] { "takeoff", "take off", "take_off", "take-off", "launch", "lift" } }, { "land", new[] { "landing", "land" } }, { "swim", new[] { "swim" } }
		};

		// a way from one pose to the next, sideways, or something it doesn't do every day
		static readonly string[] odd = { " to ", "_to_", "start", "end", "left", "right", "back", "turn", "stop", "attack", "jump", "hit", "damage", "egg", "angry", "aggress", "combat" };

		/// <summary>The clip for each role, guessed from the names; a role nothing fits is left out.</summary>
		public static Dictionary<string, string> Guess(ICollection<string> clips)
		{
			var r = new Dictionary<string, string>();
			foreach (string role in Roles)
			{
				double best = 50;   // a worse fit than that is left for the creator
				foreach (string c in clips)
				{
					string n = c.ToLowerInvariant();
					for (int w = 0; w < words[role].Length; w++)
					{
						int at = n.IndexOf(words[role][w], StringComparison.Ordinal);
						if (at < 0) continue;
						// another animal part's word inside ("believe" holds "lie"): a word starts at the name's start or after a non-letter, or a capital
						if (at > 0 && char.IsLetter(n[at - 1]) && !char.IsUpper(c[at])) continue;
						double score = 100 - 5 * w - 0.2 * n.Length;
						foreach (string other in odd) if (n.Contains(other)) score -= 40;
						if (role != "die" && (n.Contains("death") || n.Contains("dead"))) score -= 60;
						if (role != "idle" && n.Contains("idle") || role == "idle" && (n.Contains("lying") || n.Contains("sit") || n.Contains("look") || n.Contains("shake") || n.Contains("swim") || n.Contains("fly") || n.Contains("flight"))) score -= 30;
						if (score > best) { best = score; r[role] = c; }
						break;
					}
				}
			}
			if (!r.ContainsKey("eat") && r.ContainsKey("graze")) r["eat"] = r["graze"];
			return r;
		}

		/// <summary>A name for files, folders and CKAN: letters, digits and dashes.</summary>
		public static string Id(string name)
		{
			var b = new StringBuilder();
			bool up = false;
			foreach (char c in name.Normalize(NormalizationForm.FormD))
			{
				if (c < 128 && char.IsLetterOrDigit(c) || c == '-' && b.Length > 0) { b.Append(up ? char.ToUpperInvariant(c) : c); up = false; }
				else if (c < 128) up = b.Length > 0;
			}
			return b.ToString().TrimEnd('-');
		}

		public sealed class Animal { public string Title, Author, Licence, Source; }

		static string Or(string s, string other) => string.IsNullOrEmpty(s == null ? null : s.Trim()) ? other : s.Trim();

		/// <summary>The first word of a licence as Sketchfab writes it: "CC-BY-4.0 (http://...)".</summary>
		public static string Licence(string s) { s = Or(s, "unknown"); int at = s.IndexOf(" (", StringComparison.Ordinal); return (at > 0 ? s.Substring(0, at) : s).Trim(); }

		static readonly HashSet<string> ckan = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
		{
			"public-domain", "CC0", "CC0-1.0", "WTFPL", "Unlicense", "MIT", "Apache-2.0", "GPL-2.0", "GPL-3.0", "LGPL-3.0", "MPL-2.0", "CC-BY", "CC-BY-3.0", "CC-BY-4.0", "CC-BY-SA", "CC-BY-SA-3.0", "CC-BY-SA-4.0",
			"CC-BY-NC", "CC-BY-NC-3.0", "CC-BY-NC-4.0", "CC-BY-NC-SA", "CC-BY-NC-SA-3.0", "CC-BY-NC-SA-4.0", "CC-BY-ND", "CC-BY-ND-3.0", "CC-BY-ND-4.0", "CC-BY-NC-ND", "CC-BY-NC-ND-3.0", "CC-BY-NC-ND-4.0", "restricted", "open-source"
		};

		public static string Credits(string pack, IEnumerable<Animal> animals)
		{
			var b = new StringBuilder("# Credits: " + pack + "\n\n");
			foreach (Animal a in animals) b.Append("- **" + a.Title + "**: model by " + Or(a.Author, "(not given)") + ", licence " + Or(a.Licence, "(not given)") + (Or(a.Source, "").Length > 0 ? ", " + a.Source.Trim() : "") + ". Changed: levels of detail, size.\n");
			return b.ToString();
		}

		public static string VersionFile(string pack, int[] v) =>
			"{\n\t\"NAME\": " + Quote(pack) + ",\n\t\"VERSION\": { \"MAJOR\": " + v[0] + ", \"MINOR\": " + v[1] + ", \"PATCH\": " + v[2] + " },\n\t\"KSP_VERSION_MIN\": { \"MAJOR\": 1, \"MINOR\": 12, \"PATCH\": 0 },\n\t\"KSP_VERSION_MAX\": { \"MAJOR\": 1, \"MINOR\": 12, \"PATCH\": 99 }\n}\n";

		/// <summary>CKAN's recipe for the pack; the download's place is filled in by its maker.</summary>
		public static string Netkan(string id, string pack, string author, IList<Animal> animals)
		{
			var licences = new List<string>();
			foreach (Animal a in animals) { string l = Licence(a.Licence).Replace(' ', '-'); if (!ckan.Contains(l)) l = "unknown"; if (!licences.Contains(l)) licences.Add(l); }
			var names = new List<string>(); foreach (Animal a in animals) names.Add(a.Title);
			return "identifier: " + id + "\nname: " + Quote(pack) + "\nabstract: " + Quote(animals.Count + (animals.Count == 1 ? " animal" : " animals") + " for Kerbin Fauna: " + string.Join(", ", names.ToArray())) + "\nauthor: " + Quote(Or(author, "unknown"))
				+ "\n# Replace 0000 with your mod's number on SpaceDock (the number in its web address)\n$kref: '#/ckan/spacedock/0000'\n$vref: '#/ckan/ksp-avc'\nlicense:\n  - " + string.Join("\n  - ", licences.ToArray())
				+ "\ntags:\n  - config\n  - graphics\ndepends:\n  - name: KerbinFauna\n    min_version: 1.2.0\ninstall:\n  - find: " + id + "\n    install_to: GameData\n";
		}

		static string Quote(string s) => "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", " ").Replace("\r", "") + "\"";
	}
}
