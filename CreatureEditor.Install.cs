// The creature editor's pack installer: an animal pack's zip (from AnimalPacks in the KSP folder, the Downloads folder, or a path)
// looked at first, then unpacked into GameData. Every entry is checked (Logic/Creator.PackEntry: nothing outside the pack's own folder,
// only a pack's kinds of file); code (a .dll) only with the player's explicit word. A replaced or removed pack goes to PluginData/Deleted.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using KerbinFauna.Logic;
using UnityEngine;

namespace KerbinFauna
{
	public sealed partial class FaunaWorld
	{
		public sealed partial class CreatureEditor
		{
			// what a looked-at zip would install
			internal sealed class Offer
			{
				public string zip, refused;   // refused: why it can't be installed (null: it can)
				public readonly List<KeyValuePair<string, string>> files = new List<KeyValuePair<string, string>>();   // entry -> path under GameData
				public readonly HashSet<string> folders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
				public readonly List<ConfigNode> animals = new List<ConfigNode>(), places = new List<ConfigNode>();
				public bool code;
			}
			internal Offer offer; internal bool trusted, replacing; string zipPath = "";

			static string Installed => PluginFile("installed.cfg");   // the packs put in here: folder = its animals' names

			// the zips to offer: all in AnimalPacks, and of the newest in Downloads those that hold animals. Each is looked into once, one a
			// frame; those of Downloads only up to 300 MB (another mod with thousands of files would hold the window up)
			readonly Dictionary<string, Offer> looked = new Dictionary<string, Offer>(); readonly List<Offer> packs = new List<Offer>(); float packsAt = -9f; int notPacks; bool looking2;
			void FindPacks()
			{
				if (looking2 || Time.unscaledTime - packsAt < 3f || Event.current.type != EventType.Layout) return;
				looking2 = true; StartCoroutine(Finding());
			}
			System.Collections.IEnumerator Finding()
			{
				var found = new List<Offer>(); int others = 0;
				foreach (string d in new[] { Path.Combine(KSPUtil.ApplicationRootPath, "AnimalPacks"), Downloads() })
				{
					if (!Directory.Exists(d)) continue;
					bool mine = !string.Equals(d, Downloads(), StringComparison.OrdinalIgnoreCase);
					foreach (FileInfo f in new DirectoryInfo(d).GetFiles("*.zip").OrderByDescending(x => x.LastWriteTimeUtc).Take(12))
					{
						string key = f.FullName + "|" + f.LastWriteTimeUtc.Ticks;
						if (!looked.TryGetValue(key, out Offer o)) { looked[key] = o = mine || f.Length < 300000000 ? Look(f.FullName) : new Offer { zip = f.FullName }; yield return null; }
						if (mine || o.animals.Count + o.places.Count > 0) found.Add(o); else others++;
					}
				}
				packs.Clear(); packs.AddRange(found); notPacks = others; packsAt = Time.unscaledTime; looking2 = false;
			}

			internal Offer Look(string zip)
			{
				var o = new Offer { zip = zip };
				try
				{
					using (Ionic.Zip.ZipFile z = Ionic.Zip.ZipFile.Read(zip))
						foreach (Ionic.Zip.ZipEntry e in z)
						{
							if (e.IsDirectory) continue;
							string to = Creator.PackEntry(e.FileName, out string why);
							if (to == null) { o.refused = "It can't be installed: it holds " + why + "."; return o; }
							if (to.Length == 0) continue;
							o.files.Add(new KeyValuePair<string, string>(e.FileName, to)); o.folders.Add(to.Split('/')[0]);
							if (to.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)) o.code = true;
							if (!to.EndsWith(".cfg", StringComparison.OrdinalIgnoreCase)) continue;
							using (var s = new MemoryStream()) { e.Extract(s); ConfigNode c = ConfigNode.Parse(System.Text.Encoding.UTF8.GetString(s.ToArray()));
								if (c != null) { o.animals.AddRange(c.GetNodes("FAUNA_SPECIES")); o.places.AddRange(c.GetNodes("FAUNA_BIOMES")); } }
						}
					if (o.animals.Count == 0 && o.places.Count == 0) o.refused = "There are no animals in it, so it isn't an animal pack.";
				}
				catch (Exception e) { o.refused = "This zip can't be read: " + e.Message; }
				return o;
			}

			internal string Install(Offer o)
			{
				try
				{
					if (o.refused != null || o.code && !trusted) return status = o.refused ?? "Tick that you trust its maker first: it holds code.";
					var there = o.folders.Where(f => Directory.Exists(Path.Combine(GameData, f))).ToList();
					if (there.Count > 0 && !replacing) return status = "Tick \"Replace\" first: " + string.Join(", ", there.ToArray()) + " is there already.";
					foreach (string f in there) Put(f);
					using (Ionic.Zip.ZipFile z = Ionic.Zip.ZipFile.Read(o.zip))
						foreach (var kv in o.files)
						{
							string to = Path.GetFullPath(Path.Combine(GameData, kv.Value));
							if (!to.StartsWith(Path.GetFullPath(GameData) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) throw new IOException("refused: " + kv.Key);   // checked above; twice for safety
							Directory.CreateDirectory(Path.GetDirectoryName(to));
							using (var s = File.Create(to)) z[kv.Key].Extract(s);
						}
					// in the next flight without a restart: as if saved here
					foreach (ConfigNode n in o.animals) if (n.GetValue("name") is string id) { edited[id] = n.CreateCopy(); gone.Remove(id); }
					foreach (ConfigNode n in o.places) if (n.GetValue("body") is string body) places[body] = n.CreateCopy();
					ConfigNode list = File.Exists(Installed) ? ConfigNode.Load(Installed) ?? new ConfigNode() : new ConfigNode();
					foreach (string f in o.folders) list.SetValue(f, string.Join(", ", o.animals.Select(n => n.GetValue("name")).ToArray()), true);
					Directory.CreateDirectory(PluginFile("")); list.Save(Installed);
					mine = null; others = null; zoo = null; catalogue = null; offer = null; trusted = replacing = false;
					string done = "Installed " + string.Join(", ", o.folders.ToArray()) + ": " + o.animals.Count + (o.animals.Count == 1 ? " animal" : " animals") + (o.code ? ". It has code: restart KSP before you fly." : ". They are in your next flight.");
					Say(done, Tone.Good); return done;
				}
				catch (Exception e) { Failed(e); return status; }
			}

			// a pack's folder out of GameData, kept in PluginData/Deleted (KSP never loads that)
			void Put(string folder)
			{
				string bin = PluginFile("Deleted/" + folder + "-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture));
				Directory.CreateDirectory(Path.GetDirectoryName(bin));
				Directory.Move(Path.Combine(GameData, folder), bin);
			}

			internal void Uninstall(string folder)
			{
				try
				{
					ConfigNode list = ConfigNode.Load(Installed) ?? new ConfigNode();
					foreach (string id in (list.GetValue(folder) ?? "").Split(',').Select(x => x.Trim()).Where(x => x.Length > 0)) { edited.Remove(id); gone.Add(id); }
					if (Directory.Exists(Path.Combine(GameData, folder))) Put(folder);
					list.RemoveValue(folder); list.Save(Installed);
					mine = null; others = null; zoo = null; catalogue = null;
					Say(folder + " is removed. A copy is in GameData/KerbinFauna/PluginData/Deleted: move it back to have it again.", Tone.Good);
				}
				catch (Exception e) { Failed(e); }
			}

			// what the chosen zip would add, and what has to be agreed to first
			void Offered()
			{
				GUILayout.Label(Path.GetFileName(offer.zip), head);
				if (offer.refused != null) { GUILayout.Label(offer.refused, bad); return; }
				GUILayout.Label("It adds " + (offer.animals.Count > 0 ? string.Join(", ", offer.animals.Select(Called).ToArray()) : "no animals") + (offer.places.Count > 0 ? "; the landscapes of " + string.Join(", ", offer.places.Select(n => n.GetValue("body")).ToArray()) : "") + " in GameData/" + string.Join(", GameData/", offer.folders.ToArray()) + ".");
				if (offer.code)
				{
					GUILayout.Label("It holds code (a .dll). Code runs with your computer's full rights, like any mod: install it only if you trust whoever made it.", warn);
					trusted = GUILayout.Toggle(trusted, " I trust its maker: install the code too");
				}
				var there = offer.folders.Where(f => Directory.Exists(Path.Combine(GameData, f))).ToList();
				if (there.Count > 0) { GUILayout.Label(string.Join(", ", there.ToArray()) + " is installed already.", warn); replacing = GUILayout.Toggle(replacing, " Replace it (a copy of the old one is kept)"); }
				GUI.enabled = (!offer.code || trusted) && (there.Count == 0 || replacing);
				if (GUILayout.Button("Install it", GUILayout.Height(30))) { Offer o = offer; next = () => Install(o); }
				GUI.enabled = true;
			}

			void InstallPart()
			{
				FindPacks();
				GUILayout.Label(packs.Count > 0 ? "Found in your Downloads and in AnimalPacks (your KSP folder). Press one to see what is in it." : looking2 && packsAt < 0f ? "Looking for packs..." : "No animal pack found in your Downloads or in AnimalPacks (your KSP folder).", small);
				foreach (Offer p in packs)
				{
					bool open = offer != null && offer.zip == p.zip;
					if (GUILayout.Toggle(open, Path.GetFileName(p.zip), chip) != open) next = () => { offer = open ? null : Look(p.zip); trusted = replacing = false; };
					if (open) Offered();
				}
				if (packs.Count == 0 && notPacks > 0) GUILayout.Label(notPacks + (notPacks == 1 ? " other zip" : " other zips") + " in your Downloads held no animals.", small);
				GUILayout.Label("Somewhere else? Type or paste where it is:", small);
				GUILayout.BeginHorizontal(); zipPath = GUILayout.TextField(zipPath, GUILayout.Width(300));
				GUI.enabled = File.Exists(zipPath.Trim().Trim('"')); if (GUILayout.Button("Look inside")) next = () => { offer = Look(zipPath.Trim().Trim('"')); trusted = replacing = false; }; GUI.enabled = true;
				GUILayout.EndHorizontal();
				if (offer != null && !packs.Exists(p => p.zip == offer.zip)) Offered();
				ConfigNode list = File.Exists(Installed) ? ConfigNode.Load(Installed) : null;
				if (list == null || list.CountValues == 0) return;
				GUILayout.Label("Installed:", small);
				foreach (ConfigNode.Value v in list.values)
				{
					GUILayout.BeginHorizontal(); GUILayout.Label(v.name + ": " + v.value, small);
					string f = v.name; if (GUILayout.Button("Remove", GUILayout.Width(80))) next = () => sure = sure == "pack " + f ? null : "pack " + f;
					GUILayout.EndHorizontal();
					if (sure != "pack " + f) continue;
					GUILayout.Label("Remove " + f + " and all its animals from GameData? A copy stays in GameData/KerbinFauna/PluginData/Deleted.", warn);
					if (GUILayout.Button("Remove it")) next = () => { sure = null; Uninstall(f); };
				}
			}
		}
	}
}
