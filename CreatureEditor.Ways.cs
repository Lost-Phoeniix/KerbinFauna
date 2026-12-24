using System;
using System.Collections.Generic;
using System.Linq;
using KerbinFauna.Logic;
using UnityEngine;

namespace KerbinFauna
{
	public sealed partial class FaunaWorld
	{
		public sealed partial class CreatureEditor
		{
			// ---- plants: made, eaten and lived at; and the ways of life only some animals have ----

			bool Clash => FileName((node.GetValue("title") ?? "").Trim()) is string id && id.Length > 0 && (Home(node) ?? "").IndexOf('/') < 0 && Others().Any(n => string.Equals(n.Get("name"), id, StringComparison.OrdinalIgnoreCase));
			string Taken => "There is already a creature called " + Called(node) + ". Give this one another name.";
			string Eaters => string.Join(", ", Others().Where(n => Feeds(n) && (Habitat.Names(n.Get("eats")).Contains(Catalogue.Norm(node.GetValue("name"))) || Listed(node, "eatenBy").Contains(n.Get("name")))).Select(Named).ToArray());
			string Crowd => Rooted ? "stand" : node.GetValue("medium") == "air" ? "flock" : node.GetValue("medium") == "water" ? "school" : "herd";
			bool Rooted => node.GetValue("diet") == "plant";
			bool Nesting => !string.IsNullOrEmpty(node.GetValue("livesAt"));
			IEnumerable<CfgNode> Plants() => Others().Where(n => n.Get("diet") == "plant" && n.Get("name") != null);
			static string Named(CfgNode n) => n.Get("title") ?? n.Get("name");
			// an animal's name on screen, not its file's
			string TitleOf(string id) => Others().Concat(Plants()).FirstOrDefault(n => Catalogue.Norm(n.Get("name")) == Catalogue.Norm(id)) is CfgNode n1 ? Named(n1) : id;
			string Titles(string key) => string.Join(", ", Listed(node, key).Select(TitleOf).ToArray());
			// land herds that feed on patches: only they eat a plant down
			static bool Feeds(CfgNode n) => (n.Get("diet") ?? "grazer") == "grazer" && (n.Get("medium") ?? "land") == "land" && n.Get("seaFloor") != "true" && n.Get("waterDepth") == null && n.Get("livesAt") == null && int.TryParse(n.Get("herdMax"), out int most) && most >= 20;

			// what a plant has no use for goes, what an animal needs comes back
			internal void TakeRoot(bool plant)
			{
				ConfigNode m = node.GetNode("MODEL");
				if (plant)
				{
					foreach (string k in new[] { "prey", "eats", "livesAt", "trails", "gathering", "groups", "provinces", "duels", "lookout", "young", "waterDepth", "swimSpeed", "draft", "sinks", "flight", "scavenger", "unique", "pushesCraft", "ramsBoats", "rareChance", "follows", "breathes", "SOUND" }) { node.RemoveValue(k); node.RemoveNode(k); }
					m.RemoveValue("flock"); m.RemoveValue("school"); NoMigration(m);
					node.SetValue("diet", "plant", true); node.SetValue("medium", "land", true); node.SetValue("activity", "always", true); node.SetValue("herdMin", "4", true); node.SetValue("herdMax", "10", true); node.SetValue("spread", "20", true);
					Rehome(); Show("idle");
				}
				else node.RemoveValue("eatenBy");
			}

			// the Behaviour page of a plant
			void PlantPart()
			{
				Range("Smallest stand", "Biggest stand", node, "herdMin", "herdMax", 4f, 10f, 1f, 60f, "", true);
				Slide("Width of a stand", node, "spread", 20f, 2f, 200f, " m", true);
				GUILayout.Space(8);
				string id = Catalogue.Norm(node.GetValue("name")); List<CfgNode> herds = Others().Where(n => Feeds(n) && n.Get("name") != null).ToList(); bool Theirs(CfgNode n) => Habitat.Names(n.Get("eats")).Contains(id);
				int eaters = herds.Count(n => Theirs(n) || Listed(node, "eatenBy").Contains(n.Get("name")));
				if (Fold("eaters", "Who eats it (" + (eaters > 0 ? eaters.ToString() : "nobody") + ")"))
				{
					GUILayout.Label("Big herds feed from patch to patch. This plant then grows on their patches, is eaten down while they are there, and grows back when they have moved on.", small);
					foreach (CfgNode n in herds.Where(Theirs)) GUILayout.Label(Named(n) + " eats it already.", small);
					scroll2 = GUILayout.BeginScrollView(scroll2, GUILayout.Height(150));
					foreach (CfgNode n in herds.Where(n => !Theirs(n))) Tick(node, "eatenBy", n.Get("name"), Named(n), true);
					GUILayout.EndScrollView();
				}
				string at = string.Join(", ", Others().Where(n => Catalogue.Norm(n.Get("livesAt")) == id && id.Length > 0).Select(Named).ToArray());
				if (at.Length > 0) GUILayout.Label("Live at it: " + at + ".", small);
			}

			// a grazer's food, and whether it lives at a plant
			void FoodPart()
			{
				if (!Nesting)
				{
					int n = Listed(node, "eats").Count;
					if (Fold("food", "Plants it feeds on (" + (n > 0 ? n + " chosen" : "only grass") + ")"))
					{
						GUILayout.Label("They grow where the herd feeds, if the plant can live there. The herd eats them down, moves on, and they grow back.", small);
						if (F(node, "herdMax", 10f) < 20f) GUILayout.Label("Only herds of 20 and more feed from patch to patch. Raise \"Biggest herd\".", warn);
						foreach (CfgNode p in Plants()) Tick(node, "eats", p.Get("name"), Named(p), true);
					}
				}
				if (!Fold("nest", "Lives at a plant" + (Nesting ? ": " + Named(Plants().FirstOrDefault(p => Catalogue.Norm(p.Get("name")) == Catalogue.Norm(node.GetValue("livesAt"))) ?? Copy(node, "")) : " (no)"))) return;
				GUILayout.Label("For very small animals, like ants: a colony lives in the foot of a plant, walks its trails from there and back, and stays in at night.", small);
				foreach (CfgNode p in Plants())
				{
					bool on = Catalogue.Norm(node.GetValue("livesAt")) == Catalogue.Norm(p.Get("name"));
					if (GUILayout.Toggle(on, Named(p), chip) == on) continue;
					string name = p.Get("name");
					next = () =>
					{
						if (on) { node.RemoveValue("livesAt"); node.RemoveValue("trails"); if (node.GetNode("HABITAT") == null) node.AddNode("HABITAT").AddValue("tags", "grassland"); return; }
						if (!Nesting) { node.SetValue("trails", "3", true); node.SetValue("range", N(Mathf.Clamp(90f * Length, 5f, 60f)), true); foreach (string k in new[] { "eats", "follows", "gathering", "groups", "provinces", "duels", "lookout", "young", "waterDepth", "swimSpeed", "draft", "sinks", "unique", "seaFloor" }) node.RemoveValue(k); }
						node.SetValue("livesAt", name, true);
					};
				}
				if (!Nesting) return;
				Slide("Trails", node, "trails", 3f, 1f, 8f, "", false, true); Slide("Length of a trail", node, "range", 14f, 2f, 100f, " m", true);
			}

			Vector2 scroll3;
			// another kind it goes about with
			void CompanyPart()
			{
				if (Nesting || Rooted) return;
				string with = Catalogue.Norm(node.GetValue("follows")); if (!Fold("company", "Goes about with: " + (with.Length > 0 ? TitleOf(with) : "nobody"))) return;
				GUILayout.Label("About half of the other animal's herds have some of this one with them. What scares one of the two makes the other look up.", small);
				if (GUILayout.Toggle(with.Length == 0, "Nobody", chip) && with.Length > 0) next = () => node.RemoveValue("follows");
				scroll3 = GUILayout.BeginScrollView(scroll3, GUILayout.Height(150));
				foreach (CfgNode n in Others().Where(n => n.Get("name") != null && n.Get("diet") != "plant" && n.Get("diet") != "predator" && n.Get("livesAt") == null && n.Get("name") != node.GetValue("name") && (n.Get("medium") == "water") == (node.GetValue("medium") == "water")).OrderBy(Named))
				{
					string name = n.Get("name"); bool on = Catalogue.Norm(name) == with;
					if (GUILayout.Toggle(on, Named(n), chip) != on) next = () => { if (on) node.RemoveValue("follows"); else node.SetValue("follows", name, true); };
				}
				GUILayout.EndScrollView();
			}

			// ways of life under Special
			void SpecialWays(bool hunts, bool air, bool water)
			{
				if (air) { Flag("Eats dead animals", node, "scavenger"); return; }
				if (water || Nesting || node.GetValue("seaFloor") == "true" || node.GetValue("unique") == "true") return;
				bool both = node.HasValue("waterDepth");
				if (Switch("Lives on land and in water", both) != both) next = () => { if (both) foreach (string k in new[] { "waterDepth", "swimSpeed", "sinks", "draft" }) node.RemoveValue(k); else { node.SetValue("waterDepth", "4", true); node.SetValue("swimSpeed", "1", true); node.RemoveValue("gathering"); } };
				if (both)
				{
					Slide("Down to a depth of", node, "waterDepth", 4f, 0.5f, 40f, " m", true); Slide("Speed in the water", node, "swimSpeed", 1f, 0.1f, 8f, " m/s", true); Flag("Walks on the bottom", node, "sinks");
					if (node.GetValue("sinks") != "true") Slide("Feet below the surface", node, "draft", 0.8f * (float)def.Height, 0.05f, 2f * (float)def.Height, " m");
				}
				GUILayout.Label("You see these only in flight, not in the preview:", small);
				Slide("Small groups nearby", node, "groups", 0f, 0f, 6f, "", false, true);
				Flag("Lives only in some regions", node, "provinces");
				if (hunts || both) return;
				Flag("Two of a herd fight now and then", node, "duels"); Flag("One keeps a lookout", node, "lookout");
				Slide("Share of young ones", node, "young", 0f, 0f, 0.4f);
				Gathering g = Gathering.Parse(node.GetValue("gathering"));
				if (Switch("Great gatherings", g != null) != (g != null)) next = () => { if (g != null) node.RemoveValue("gathering"); else node.SetValue("gathering", "1000, 1600, 40", true); };
				if (g == null) return;
				float least = g.Min, most = g.Max, every = (float)g.Every;
				if (Slide("Animals from", ref least, 100f, 5000f, "", true, true, 1000f) | Slide("Animals to", ref most, 100f, 5000f, "", true, true, 1600f) | Slide("One in every", ref every, 10f, 200f, " km", true, true, 40f)) node.SetValue("gathering", N(Mathf.Min(least, most)) + ", " + N(Mathf.Max(least, most)) + ", " + N(every), true);
			}

			// the plant it lives at, on the stage (its model is read when it is first shown)
			readonly Dictionary<string, Visual> nestLook = new Dictionary<string, Visual>(); readonly List<Drawn> nestAt = new List<Drawn>();
			void Nest(Vector3 at)
			{
				if (def.LivesAt == null) return;
				if (!nestLook.TryGetValue(def.LivesAt, out Visual v))
				{
					SpeciesDef p = known.Species.Find(s => s.Plant && Catalogue.Norm(s.Name) == def.LivesAt);
					nestLook[def.LivesAt] = v = p != null ? LoadVisual(p) : null;
				}
				if (v == null) return;
				nestAt.Clear(); nestAt.Add(new Drawn { at = Matrix4x4.TRS(at, Tilt, Vector3.one) * v.fix, tint = new Vector4(1, 1, 1, 0) });
				DrawAll(v.levels[0].parts, nestAt, UnityEngine.Rendering.ShadowCastingMode.On, Layer, true, v.levels[0], cam);
			}
		}
	}
}
