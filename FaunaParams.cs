using System;
using UnityEngine;
using KSP.UI.Screens;

namespace KerbinFauna
{
	// The player's settings, per save: KSP's Difficulty Options, page "Kerbin Fauna" (new game, or the pause menu in flight), in three
	// columns (KSP makes one of each class). settings.cfg is the install's (a mod pack's) word; these only narrow it: off here or there
	// is off, the densities multiply.
	public abstract class FaunaPage : GameParameters.CustomParameterNode
	{
		public override string DisplaySection => "Kerbin Fauna";
		public override string Section => "Kerbin Fauna";
		public override GameParameters.GameMode GameMode => GameParameters.GameMode.ANY;
		public override bool HasPresets => false;
		protected static T Of<T>() where T : GameParameters.CustomParameterNode => HighLogic.CurrentGame?.Parameters?.CustomParams<T>();
	}

	public class FaunaParams : FaunaPage
	{
		public override string Title => "Animals";
		public override int SectionOrder => 1;

		[GameParameters.CustomParameterUI("Animals", toolTip = "Off: no animals and no plants of this mod anywhere.")]
		public bool enabled = true;
		[GameParameters.CustomFloatParameterUI("Number of herds", minValue = 0.2f, maxValue = 2f, stepCount = 10, displayFormat = "F1", toolTip = "1.0 is the usual number of herds, 2.0 twice as many. Herds already round you stay as they are.")]
		public float density = 1;
		[GameParameters.CustomParameterUI("Detail", toolTip = "Low is for slower computers: half as many animals at once, and fewer of them close up in full detail. High: half as many again.")]
		public FaunaDetail detail = FaunaDetail.Medium;
		[GameParameters.CustomParameterUI("Animals on Duna", toolTip = "Off: Duna is empty, animals from packs too.")]
		public bool duna = true;
		[GameParameters.CustomParameterUI("Animals on Eve", toolTip = "Off: Eve is empty, animals from packs too.")]
		public bool eve = true;
		[GameParameters.CustomParameterUI("Animals on Laythe", toolTip = "Off: Laythe is empty, animals from packs too.")]
		public bool laythe = true;
		[GameParameters.CustomParameterUI("Animals hear engines", toolTip = "Off: only what they see scares them, so you can fly in much closer.")]
		public bool hearing = true;
		[GameParameters.CustomFloatParameterUI("Herds with a rare colour", minValue = 0f, maxValue = 0.5f, stepCount = 26, displayFormat = "P0", toolTip = "So many herds have one animal in a rare colour. A photo of it brings extra science. 0: none.")]
		public float rareChance = 0.1f;
		[GameParameters.CustomParameterUI("Herds eat the grass down", toolTip = "Only with Parallax Continued: big herds bite its grass off where they feed. It grows back.")]
		public bool lawns = true;

		public static bool World(string body)
		{
			FaunaParams p = Of<FaunaParams>();
			return p == null || (body == "Laythe" ? p.laythe : body == "Duna" ? p.duna : body != "Eve" || p.eve);
		}
		public static bool Photography() => Of<FaunaParamsShow>()?.photography ?? true;
		public static bool Sounds() => Of<FaunaParamsShow>()?.sounds ?? true;
		public static bool Shadows() => Of<FaunaParamsShow>()?.shadows ?? true;
		public static bool FragileHD() => Of<FaunaParamsShow>()?.fragileHD ?? true;
		public static bool Rares() => RareChance() > 0;
		public static double RareChance() => Of<FaunaParams>()?.rareChance ?? 0.1;
		public static bool Lawns() => Of<FaunaParams>()?.lawns ?? true;
		public static bool Strikes() => Of<FaunaParamsCraft>()?.birdStrikes ?? true;
		public static bool CraftHit() => Of<FaunaParamsCraft>()?.craftHit ?? true;
		public static bool PacksAttack() => Of<FaunaParamsCraft>()?.packsAttack ?? true;
		public static bool DebugPut() => Of<FaunaParamsCraft>()?.debugPut ?? false;

		/// <summary>The key chosen for leaving the camera view (Tab without a game).</summary>
		public static KeyCode CameraExitKey()
		{
			FaunaParamsShow p = Of<FaunaParamsShow>();
			return (KeyCode)Enum.Parse(typeof(KeyCode), (p != null ? p.cameraExit : CameraKey.Tab).ToString());
		}
	}

	public class FaunaParamsShow : FaunaPage
	{
		public override string Title => "Sound, shadows, cameras";
		public override int SectionOrder => 2;

		[GameParameters.CustomParameterUI("Animal sounds", toolTip = "Calls, steps, wingbeats and splashes. KSP's Ambience volume sets how loud they are.")]
		public bool sounds = true;
		[GameParameters.CustomParameterUI("Animal shadows", toolTip = "Off: animals, birds and flocks cast no shadow. Helps slower computers.")]
		public bool shadows = true;
		[GameParameters.CustomParameterUI("Wildlife photography", toolTip = "Off: only the animals. No cameras in the parts list, no photo science, no Bestiary.")]
		public bool photography = true;
		[GameParameters.CustomParameterUI("HD camera can crack", toolTip = "Its lens cracks in open airstream over 1 kPa and above 8 g. Fly it in a fairing or a cargo bay.")]
		public bool fragileHD = true;
		[GameParameters.CustomParameterUI("Key to leave the camera", toolTip = "Leaves the camera view. The button \"Leave camera\" does the same.")]
		public CameraKey cameraExit = CameraKey.Tab;
	}

	public class FaunaParamsCraft : FaunaPage
	{
		public override string Title => "Craft";
		public override int SectionOrder => 3;

		[GameParameters.CustomParameterUI("Bird strikes", toolTip = "A craft that flies into birds takes the hit and can lose a part. The bird dies.")]
		public bool birdStrikes = true;
		[GameParameters.CustomParameterUI("Craft hit animals", toolTip = "A rover or a landing craft pushes animals aside. Over 10 m/s it kills them, and can lose a part. Off: it drives through them.")]
		public bool craftHit = true;
		[GameParameters.CustomParameterUI("Add-on animals attack craft", toolTip = "Only animals from packs that are made to: they shove craft or ram boats, and can break a part. Kerbin Fauna's own never do.")]
		public bool packsAttack = true;
		[GameParameters.CustomParameterUI("Test button: put some here", toolTip = "Adds \"Put some here\" to the paw button's window: a herd appears ahead of you, to look at. Photos of it bring no science.")]
		public bool debugPut = false;
	}

	/// <summary>Ambient only (photography off): the camera parts leave the editor's part list and inventory picker.</summary>
	[KSPAddon(KSPAddon.Startup.EditorAny, false)]
	public sealed class PhotographyFilter : MonoBehaviour
	{
		// shortcut: checked when the editor opens, so switching photography off from the editor's pause menu shows after leaving it; hook onGameSettingsApplied if players mind
		void Start()
		{
			if (FaunaParams.Photography() || EditorPartList.Instance == null) return;
			EditorPartList.Instance.ExcludeFilters.AddFilter(new EditorPartListFilter<AvailablePart>("kfPhotography",
				p => p.name != "kfDigitalCamera" && p.partPrefab?.FindModuleImplementing<ModuleFaunaCamera>() == null));   // the Kerbal's camera is an inventory item
			EditorPartList.Instance.Refresh();
		}
	}

	public enum FaunaDetail { Low, Medium, High }

	/// <summary>Keys for the settings page, named as Unity's KeyCode. KSP's page sets an enum by its position, so this one counts
	/// 0, 1, 2...; Space (staging) and Escape (pause) are left out.</summary>
	public enum CameraKey
	{
		Tab, Return, Backspace, Delete, Insert, Home, End, PageUp, PageDown, Backslash,
		A, B, C, D, E, F, G, H, I, J, K, L, M, N, O, P, Q, R, S, T, U, V, W, X, Y, Z,
		F1, F2, F3, F4, F5, F6, F7, F8, F9, F10, F11, F12
	}
}
