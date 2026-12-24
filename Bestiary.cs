using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using KerbinFauna.Logic;
using UnityEngine;
using UnityEngine.UI;

namespace KerbinFauna
{
	// The Bestiary: every species, as "?" until one of the player's craft came near it, then a silhouette, then the full picture
	// once photographed. Opened from a button while the R&D building is open; what was met and photographed is saved per game
	// (FaunaScenario). Card pictures are rendered from each species' own model in its idle pose, so modders' species get one too.
	internal sealed class BestiaryEntry
	{
		public readonly SortedSet<string> Met = new SortedSet<string>(StringComparer.Ordinal);   // biome display names
		public bool Camera, InPerson;
		public string Note;
		public double Shot;   // how good the kept photo is (Photo.DataAmount), 0: none kept
		public bool Rare;     // its rare colouring photographed
	}

	[KSPAddon(KSPAddon.Startup.SpaceCentre, false)]
	public sealed class Bestiary : MonoBehaviour
	{
		internal static readonly Dictionary<string, BestiaryEntry> Entries = new Dictionary<string, BestiaryEntry>(StringComparer.Ordinal);
		internal static readonly SortedSet<string> Moments = new SortedSet<string>(StringComparer.Ordinal);   // "Kerbin:Hunt": moments photographed per world
		const float MetRange = 500;   // m: how close a craft must come to an animal to have met its species
		static readonly Dictionary<string, Texture2D> pictures = new Dictionary<string, Texture2D>(), silhouettes = new Dictionary<string, Texture2D>(), photos = new Dictionary<string, Texture2D>();
		static Bestiary instance;
		PopupDialog button; static PopupDialog book;

		// another save is loaded: its own notes and photos
		internal static void Forget()
		{
			Entries.Clear(); Moments.Clear();
			foreach (Texture2D t in photos.Values) Destroy(t);
			photos.Clear();
		}

		internal static BestiaryEntry Get(string species)
		{
			if (!Entries.TryGetValue(species, out BestiaryEntry e)) Entries[species] = e = new BestiaryEntry();
			return e;
		}

		internal static void Met(SpeciesDef sp, string biome)
		{
			if (Entries.Count == 0 && FaunaParams.Photography() && (HighLogic.CurrentGame.Mode == Game.Modes.CAREER || HighLogic.CurrentGame.Mode == Game.Modes.SCIENCE_SANDBOX))
				ScreenMessages.PostScreenMessage("First animal met. Photograph it for science. What you have found is in the Bestiary, in the R&D building.", 10f, ScreenMessageStyle.UPPER_CENTER);
			Get(sp.Name).Met.Add(biome);
		}

		internal static void Photographed(SpeciesDef sp, string half, string biome, string note)
		{
			BestiaryEntry e = Get(sp.Name);
			if (half == "Camera") e.Camera = true; else e.InPerson = true;
			e.Met.Add(biome);
			e.Note = note;
		}

		// the player's photo of a species for its card, in this game's save folder: the best one kept, cut to the card's shape
		static string PhotoFile(string species) => Path.Combine(KSPUtil.ApplicationRootPath, "saves/" + HighLogic.SaveFolder + "/KerbinFauna/" + string.Concat(species.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c)) + ".jpg");
		internal static bool TestHasPhoto(string species) => File.Exists(PhotoFile(species));
		internal static void Keep(SpeciesDef sp, Texture2D picture, double quality)
		{
			BestiaryEntry e = Get(sp.Name);
			if (picture == null || quality <= e.Shot) return;
			try
			{
				int w = picture.width, h = Mathf.Min(picture.height, Mathf.RoundToInt(w * 220f / 320f)); if (h == picture.height) w = Mathf.RoundToInt(h * 320f / 220f);
				var cut = new Texture2D(w, h, TextureFormat.RGB24, false);
				cut.SetPixels(picture.GetPixels((picture.width - w) / 2, (picture.height - h) / 2, w, h)); cut.Apply();
				string file = PhotoFile(sp.Name); Directory.CreateDirectory(Path.GetDirectoryName(file));
				File.WriteAllBytes(file, cut.EncodeToJPG(85)); Destroy(cut);
				e.Shot = quality;
				if (photos.TryGetValue(sp.Name, out Texture2D old)) { Destroy(old); photos.Remove(sp.Name); }
			}
			catch (Exception x) { Debug.LogWarning("[KerbinFauna] the photo for the Bestiary wasn't kept: " + x.Message); }
		}

		internal static void Caught(CelestialBody b, Moment m) => Moments.Add(b.bodyName + ":" + m);
		internal static void CaughtRare(SpeciesDef sp) => Get(sp.Name).Rare = true;

		internal static string BiomeAt(CelestialBody b, double lat, double lon) => ScienceUtil.GetBiomedisplayName(b, ScienceUtil.GetExperimentBiome(b, lat, lon));

		void Start()
		{
			instance = this;
			GameEvents.onGUIRnDComplexSpawn.Add(ShowButton);
			GameEvents.onGUIRnDComplexDespawn.Add(HideButton);
		}

		void OnDestroy()
		{
			GameEvents.onGUIRnDComplexSpawn.Remove(ShowButton);
			GameEvents.onGUIRnDComplexDespawn.Remove(HideButton);
			HideButton();
			if (instance == this) instance = null;
		}

		void ShowButton()
		{
			if (button != null || !FaunaParams.Photography()) return;
			button = PopupDialog.SpawnPopupDialog(new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
				new MultiOptionDialog("kfBestiaryButton", "", "", HighLogic.UISkin, new Rect(0.07f, 0.06f, 150f, 40f),
					new DialogGUIButton("Bestiary", Open, 130f, 30f, false)), false, HighLogic.UISkin, false);
		}
		void HideButton() { if (button != null) button.Dismiss(); button = null; Close(); }

		internal static bool TestOpen() { if (instance == null || instance.button == null) return false; Open(); return true; }
		internal static ScrollRect TestScroll() => book?.GetComponentInChildren<ScrollRect>();
		internal static void TestPage(string body) { page = body; Show(); }

		/// <summary>The book itself: any button or key can open it, it needs nothing of R&D.</summary>
		internal static void Open() { if (book == null && FaunaParams.Photography()) Show(); }
		internal static void Close() { if (book != null) book.Dismiss(); book = null; }

		static bool Shot(SpeciesDef s) => Entries.TryGetValue(s.Name, out BestiaryEntry e) && (e.Camera || e.InPerson);
		static bool HasMet(SpeciesDef s) => Entries.TryGetValue(s.Name, out BestiaryEntry e) && e.Met.Count > 0;
		static string White(string t) => "<color=#ffffff>" + t + "</color>";
		static string Grey(string t) => "<color=#b4b4b4>" + t + "</color>";

		// one world a page: what was photographed, what was met, how many are left, the moments. Choosing another world makes the window anew
		static string page;
		static void Show()
		{
			Close();
			List<CelestialBody> worlds = FlightGlobals.Bodies.Where(b => FaunaWorld.SpeciesOn(b).Count > 0).ToList();
			var items = new List<DialogGUIBase>();
			if (worlds.Count == 0) items.Add(new DialogGUILabel(White("No world has animals: none are installed, or they are switched off in KSP's Difficulty Options."), 860f, 580f));
			else
			{
				CelestialBody b = worlds.Find(w => w.bodyName == page) ?? worlds.Find(w => w.isHomeWorld) ?? worlds[0];
				float wide = Mathf.Clamp(850f / worlds.Count - 4f, 80f, 150f);
				if (worlds.Count > 1) items.Add(new DialogGUIHorizontalLayout(-1f, 30f, 4f, new RectOffset(), TextAnchor.MiddleLeft, worlds.Select(w =>
				{
					List<SpeciesDef> all = FaunaWorld.SpeciesOn(w); string name = w.bodyName;
					return (DialogGUIBase)new DialogGUIToggleButton(w == b, w.displayName.LocalizeRemoveGender() + "  " + all.Count(HasMet) + "/" + all.Count, on => { if (on && name != page) instance.StartCoroutine(Turn(name)); }, wide, 28f);
				}).ToArray()));
				List<SpeciesDef> here = FaunaWorld.SpeciesOn(b).OrderBy(s => s.Title).ToList(), shot = here.Where(Shot).ToList(), met = here.Where(s => !Shot(s) && HasMet(s)).ToList(), left = here.Where(s => !Shot(s) && !HasMet(s)).ToList();
				items.Add(new DialogGUILabel(White(here.Count + " species, " + (here.Count - left.Count) + " met, " + shot.Count + " photographed.") + (shot.Count == 0 ? Grey("  Come within 500 m of an animal to meet it, then photograph it.") : ""), true));
				var rows = new List<DialogGUIBase> { new DialogGUIContentSizer(ContentSizeFitter.FitMode.Unconstrained, ContentSizeFitter.FitMode.PreferredSize, true) };
				void Part(string title, params DialogGUIBase[] what) { rows.Add(new DialogGUIBox(title, 826f, 20f)); rows.AddRange(what); }
				DialogGUIBase Grid(List<SpeciesDef> of, float height) => new DialogGUIGridLayout(new RectOffset(0, 0, 2, 8), new Vector2(158f, height), new Vector2(8f, 8f), GridLayoutGroup.Corner.UpperLeft,
					GridLayoutGroup.Axis.Horizontal, TextAnchor.UpperLeft, GridLayoutGroup.Constraint.FixedColumnCount, 5, of.Select(s => Card(s, b, height)).ToArray());
				if (shot.Count > 0) Part("Photographed", Grid(shot, 268f));
				if (met.Count > 0) Part("Met, not photographed yet", Grid(met, 146f));
				if (left.Count > 0)
				{
					var kinds = new[] { left.Count(s => !s.Plant && s.Stats.Medium == Medium.Land) + " on land", left.Count(s => !s.Plant && s.Stats.Medium == Medium.Air) + " in the air", left.Count(s => !s.Plant && s.Stats.Medium == Medium.Water) + " in the water", left.Count(s => s.Plant) + " plants" };
					Part("Not met yet", new DialogGUILabel(White(left.Count + " species: " + string.Join(", ", kinds.Where(k => !k.StartsWith("0 ")).ToArray()) + ". The paw button in flight shows the way to them."), 826f));
				}
				// a creator's 0 science switches a moment off
				List<Moment> moments = Enumerable.Range(1, Photo.MomentTitle.Length - 1).Select(m => (Moment)m).Where(m => Photo.MomentScience[(int)m] > 0 && Can(m, here)).ToList();
				bool Caught(Moment m) => Moments.Contains(b.bodyName + ":" + m);
				if (moments.Count > 0) Part("Moments to photograph: " + moments.Count(Caught) + " of " + moments.Count, new DialogGUIGridLayout(new RectOffset(0, 0, 2, 8), new Vector2(200f, 20f), new Vector2(6f, 2f), GridLayoutGroup.Corner.UpperLeft,
					GridLayoutGroup.Axis.Horizontal, TextAnchor.UpperLeft, GridLayoutGroup.Constraint.FixedColumnCount, 4, moments.Select(m => (DialogGUIBase)new DialogGUILabel(Caught(m) ? "<b>" + Photo.MomentBadge[(int)m] + "</b>" : Grey(Photo.MomentBadge[(int)m]), 200f)).ToArray()));
				items.Add(new DialogGUIScrollList(new Vector2(860f, 520f), false, true, new DialogGUIVerticalLayout(10f, 100f, 6f, new RectOffset(6, 24, 6, 6), TextAnchor.UpperLeft, rows.ToArray())));
			}
			items.Add(new DialogGUIHorizontalLayout(new DialogGUIFlexibleSpace(), new DialogGUIButton("Close", () => book = null, 100f, 30f, true)));
			book = PopupDialog.SpawnPopupDialog(new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
				new MultiOptionDialog("kfBestiary", "", "Bestiary", HighLogic.UISkin, new Rect(0.5f, 0.5f, 880f, 660f), items.ToArray()), false, HighLogic.UISkin, false);
			Solid(book);
		}
		static System.Collections.IEnumerator Turn(string to) { yield return null; page = to; Show(); }   // not while the button that was clicked is still at work

		/// <summary>The stock window sprite is see-through (the tech tree showed behind the cards): a solid panel under the content.</summary>
		internal static void Solid(PopupDialog of)
		{
			var back = new GameObject("kfOpaque", typeof(RectTransform), typeof(Image), typeof(LayoutElement));
			back.GetComponent<LayoutElement>().ignoreLayout = true;
			var r = (RectTransform)back.transform;
			r.SetParent(of.transform, false); r.SetAsFirstSibling();
			r.anchorMin = Vector2.zero; r.anchorMax = Vector2.one; r.offsetMin = new Vector2(5f, 5f); r.offsetMax = new Vector2(-5f, -5f);
			Image img = back.GetComponent<Image>();
			img.color = new Color(0.12f, 0.13f, 0.14f, 1f); img.raycastTarget = false;
		}

		// can this moment happen among the species of a world?
		static bool Can(Moment m, List<SpeciesDef> here)
		{
			switch (m)
			{
				case Moment.Hunt: case Moment.Kill: return here.Any(s => s.Stats.Diet == Diet.Predator);
				case Moment.RoostLifting: return here.Any(s => s.Model?.Get("flock") != null);
				case Moment.Stampede: return here.Any(s => !s.Plant && s.Stats.Medium == Medium.Land && s.HerdMax >= Photo.StampedeMin);
				case Moment.Migration: return here.Any(s => FaunaWorld.Migrations(s) != null);
				case Moment.Rare: return FaunaParams.Rares();
				case Moment.OnlyOne: return here.Any(s => s.Unique);
				case Moment.Duel: return here.Any(s => s.Stats.Duels);
				case Moment.Mobbing: return here.Any(s => s.Stats.Medium == Medium.Air && s.Stats.Diet == Diet.Predator);
			}
			return true;
		}

		static DialogGUIBase Card(SpeciesDef s, CelestialBody b, float height)
		{
			BestiaryEntry e = Entries[s.Name]; bool shot = Shot(s);
			string text = White("<b>" + s.Title + "</b>") + "\n<size=12>" + Grey("Met in: " + string.Join(", ", e.Met.Take(3).ToArray()) + (e.Met.Count > 3 ? " and " + (e.Met.Count - 3) + " more" : ""));
			if (shot)
			{
				text += "\n" + Grey("Photos: " + (e.Camera && e.InPerson ? "from a craft, in person" : e.Camera ? "from a craft, none in person" : "in person, none from a craft"));
				double earned = Earned(s, b);
				if (earned >= 0) text += "\n" + Grey(earned > 0 ? "Science: " + earned.ToString("0.#") : "No science yet: send the photo or bring it home.");
				if (e.Rare) text += "\nRare colour photographed (" + Variety.RareNames[Variety.RareKind(s.Name)] + ")";
				string about = s.About.Length > 0 ? s.About : e.Note; if (!string.IsNullOrEmpty(about)) text += "\n" + White(about);
			}
			// glow algae have no body to show: a question mark until the player's own picture of their light
			Texture2D picture = FaunaWorld.BloomSize(s) > 0f && !(shot && HasPhoto(s)) ? null : Picture(s, !shot);
			return new DialogGUIVerticalLayout(158f, height, 2f, new RectOffset(), TextAnchor.UpperLeft,
				picture == null ? (DialogGUIBase)new DialogGUILabel("<align=center><size=64><color=#777777>?</color></size></align>", 158f, 108f) : new DialogGUIImage(new Vector2(158f, 108f), Vector2.zero, Color.white, picture),
				new DialogGUILabel(text + "</size>", 158f, height - 112f));
		}

		// both halves' science from this world so far; -1 without R&D (sandbox)
		static double Earned(SpeciesDef s, CelestialBody b)
		{
			if (ResearchAndDevelopment.Instance == null) return -1;
			double sum = 0;
			foreach (string half in new[] { "Camera", "InPerson" })
				sum += ResearchAndDevelopment.GetSubjectByID(ModuleFaunaCamera.ExperimentId + "@" + b.name + ExperimentSituations.SrfLanded + s.Name + half)?.science ?? 0;
			return sum * HighLogic.CurrentGame.Parameters.Career.ScienceGainMultiplier;
		}

		static bool HasPhoto(SpeciesDef s) => photos.ContainsKey(s.Name) || File.Exists(PhotoFile(s.Name));

		static Texture2D Picture(SpeciesDef s, bool silhouette)
		{
			if (!silhouette && HasPhoto(s))   // the player's own shot
			{
				if (!photos.TryGetValue(s.Name, out Texture2D mine)) { mine = new Texture2D(2, 2, TextureFormat.RGB24, false); if (mine.LoadImage(File.ReadAllBytes(PhotoFile(s.Name)))) photos[s.Name] = mine; else { Destroy(mine); mine = null; } }
				if (mine != null) return mine;
			}
			if (!pictures.ContainsKey(s.Name))
			{
				FaunaWorld.CardPicture(s, 320, 220, out Texture2D full, out Texture2D sil);
				pictures[s.Name] = full; silhouettes[s.Name] = sil;
			}
			return silhouette ? silhouettes[s.Name] : pictures[s.Name];
		}
	}

	public sealed partial class FaunaWorld
	{
		internal static List<SpeciesDef> SpeciesOn(CelestialBody b)
		{
			if (catalogue == null) LoadAll();
			return Off(b) ? new List<SpeciesDef>() : catalogue.Species.Where(s => catalogue.CanLiveOn(s, b.bodyName)).ToList();
		}

		// the Bestiary: a species is met once one of the player's craft is within MetRange of one of its animals (schools and flocks:
		// of the herd's centre, a shortcut). Runs with the once-a-second cell pass.
		void Meet()
		{
			foreach (LiveHerd h in herds.Concat(Passing()))
			{
				if (Put(h)) continue;
				Vector3d o = h.school != null || h.flock != null ? (Vector3d)SchoolFrame(h).MultiplyPoint3x4(h.school?.Centre ?? h.flock.Centre) : HerdWorld(h, 0, 0);   // a herd's is at sea level
				Vector3d up = (o - h.body.position).normalized;
				foreach (Vessel v in FlightGlobals.VesselsLoaded)
				{
					if (v == null || v.mainBody != h.body || v.vesselType == VesselType.Debris || v.vesselType == VesselType.Flag) continue;
					Vector3d vp = v.GetWorldPos3D(), d = o - vp;
					if ((d - up * Vector3d.Dot(d, up)).magnitude > 500 + h.sp.Stats.Range + 500) continue;
					int seen = -1;
					if (h.school != null || h.flock != null) { if ((o - vp).magnitude <= 500) seen = 0; }
					else for (int i = 0; i < h.herd.A.Length && seen < 0; i++) if (h.herd.A[i].Alive && (AnimalWorld(h, i) - vp).magnitude <= 500) seen = i;
					if (seen < 0) continue;
					Vector3d at = seen == 0 && (h.school != null || h.flock != null) ? o : AnimalWorld(h, seen);
					Bestiary.Met(h.sp, Bestiary.BiomeAt(h.body, h.body.GetLatitude(at), h.body.GetLongitude(at)));
					break;
				}
			}
		}

		// the species in its idle pose (the far tier's baked meshes), side on, three-quarters from the front, lit by its own lights on
		// the editor's icon layer; rendered over a black and a white background, so where they differ is the background (alpha)
		internal static void CardPicture(SpeciesDef s, int w, int h, out Texture2D full, out Texture2D sil)
		{
			if (catalogue == null) LoadAll();
			const int layer = 8;   // PartsList_Icons: nothing else draws on it outside the editor
			Visual v = Vis(s);
			var root = new GameObject("kfCard");
			root.transform.position = new Vector3(0f, 20000f, 0f);
			var bounds = new Bounds();
			bool any = false;
			var whole = new MaterialPropertyBlock(); whole.SetVector("_Pose", new Vector4(0, 0, 0, 1e9f));   // a plant is shown uneaten
			foreach (DrawPart p in v.parts)
			{
				Matrix4x4 m = v.fix * p.local;
				var go = new GameObject("part", typeof(MeshFilter), typeof(MeshRenderer));
				go.layer = layer;
				go.transform.SetParent(root.transform, false);
				go.transform.localPosition = m.GetColumn(3);
				go.transform.localRotation = m.rotation;
				go.transform.localScale = m.lossyScale;
				go.GetComponent<MeshFilter>().sharedMesh = p.mesh;
				MeshRenderer mr = go.GetComponent<MeshRenderer>();
				mr.sharedMaterials = p.mats; mr.SetPropertyBlock(whole);
				mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; mr.receiveShadows = false;
				if (any) bounds.Encapsulate(mr.bounds); else { bounds = mr.bounds; any = true; }
			}
			var camGo = new GameObject("kfCardCamera");
			Camera cam = camGo.AddComponent<Camera>();
			cam.enabled = false;
			cam.cullingMask = 1 << layer;
			cam.clearFlags = CameraClearFlags.SolidColor;
			cam.fieldOfView = 24f;
			cam.allowHDR = false;
			// the model faces +Z: seen from its side (head to the right), a little from the front and above; moved back until every
			// corner of its bounds is inside the frame with a margin
			cam.transform.rotation = Quaternion.LookRotation(-new Vector3(1f, 0.22f, 0.2f).normalized);
			float tv = Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad) * 0.9f, th = tv * w / h, dist = 0.1f;
			Vector3 e = bounds.extents;
			for (int k = 0; k < 8; k++)
			{
				Vector3 c = Quaternion.Inverse(cam.transform.rotation) * new Vector3((k & 1) != 0 ? e.x : -e.x, (k & 2) != 0 ? e.y : -e.y, (k & 4) != 0 ? e.z : -e.z);
				dist = Mathf.Max(dist, Mathf.Abs(c.x) / th - c.z, Mathf.Abs(c.y) / tv - c.z);   // depth of the corner = dist + c.z
			}
			cam.transform.position = bounds.center - cam.transform.forward * dist;
			cam.nearClipPlane = dist * 0.02f; cam.farClipPlane = dist + 4f * e.magnitude;
			var lights = new List<Light>();
			foreach (var l in new[] { new { d = new Vector3(-50f, -130f, 0f), i = 1.1f }, new { d = new Vector3(-20f, 60f, 0f), i = 0.35f } })
			{
				Light li = new GameObject("kfCardLight").AddComponent<Light>();
				li.type = LightType.Directional; li.intensity = l.i; li.cullingMask = 1 << layer; li.shadows = LightShadows.None;
				li.transform.rotation = Quaternion.Euler(l.d);
				lights.Add(li);
			}
			// the scene's own lights (the sun) and ambient would make a card drawn at night dark: off and set for the two renders
			var off = UnityEngine.Object.FindObjectsOfType<Light>().Where(l => l.enabled && !lights.Contains(l) && (l.cullingMask & (1 << layer)) != 0).ToList();
			Color ambient = RenderSettings.ambientLight; bool fog = RenderSettings.fog;
			var rt = new RenderTexture(w, h, 24) { antiAliasing = 4 };
			var black = new Texture2D(w, h, TextureFormat.RGB24, false);
			var white = new Texture2D(w, h, TextureFormat.RGB24, false);
			RenderTexture prev = RenderTexture.active;
			try
			{
				foreach (Light l in off) l.enabled = false;
				RenderSettings.ambientLight = new Color(0.42f, 0.42f, 0.45f); RenderSettings.fog = false; SkyLight(false);
				cam.targetTexture = rt;
				foreach (var pass in new[] { new { bg = Color.black, into = black }, new { bg = Color.white, into = white } })
				{
					cam.backgroundColor = pass.bg;
					cam.Render();
					RenderTexture.active = rt;
					pass.into.ReadPixels(new Rect(0, 0, w, h), 0, 0);
					pass.into.Apply();
				}
			}
			finally
			{
				foreach (Light l in off) if (l != null) l.enabled = true;
				RenderSettings.ambientLight = ambient; RenderSettings.fog = fog;
				RenderTexture.active = prev;
				cam.targetTexture = null;
				rt.Release();
				// now, not at the end of the frame: all cards render in one frame, and each would show every model before it
				DestroyImmediate(rt); DestroyImmediate(camGo); DestroyImmediate(root);
				foreach (Light l in lights) DestroyImmediate(l.gameObject);
			}
			Color[] a = black.GetPixels(), b = white.GetPixels();
			var fp = new Color[a.Length]; var sp = new Color[a.Length];
			Color backdrop = new Color(0.36f, 0.40f, 0.38f), dark = new Color(0.20f, 0.22f, 0.21f), shape = new Color(0.52f, 0.55f, 0.51f); int seen = 0;
			for (int i = 0; i < a.Length; i++)
			{
				float alpha = Mathf.Clamp01(1f - ((b[i].r - a[i].r) + (b[i].g - a[i].g) + (b[i].b - a[i].b)) / 3f);
				Color c = alpha > 0.004f ? a[i] / alpha : Color.black;   // over black: colour times alpha
				fp[i] = Color.Lerp(backdrop, new Color(c.r, c.g, c.b), alpha); fp[i].a = 1f;
				sp[i] = Color.Lerp(dark, shape, alpha); sp[i].a = 1f; if (alpha > 0.5f) seen++;
			}
			Destroy(black); Destroy(white); full = sil = null;
			if (seen < 50) { Debug.LogWarning("[KerbinFauna] no picture of " + s.Name + " for its card"); return; }   // a question mark, not an empty frame
			full = new Texture2D(w, h, TextureFormat.RGB24, false); full.SetPixels(fp); full.Apply();
			sil = new Texture2D(w, h, TextureFormat.RGB24, false); sil.SetPixels(sp); sil.Apply();
		}
	}
}
