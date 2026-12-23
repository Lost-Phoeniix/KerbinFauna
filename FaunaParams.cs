using System;
using UnityEngine;
using KSP.UI.Screens;

namespace KerbinFauna
{
	// The player's settings, per save: KSP's Difficulty Settings, tab "Kerbin Fauna" (new game, or the pause menu in flight).
	// settings.cfg is the install's (a mod pack's) word; these only narrow it: off here or there is off, the densities multiply.
	public class FaunaParams : GameParameters.CustomParameterNode
	{
		public override string Title => "Wildlife";
		public override string DisplaySection => "Kerbin Fauna";
		public override string Section => "Kerbin Fauna";
		public override int SectionOrder => 1;
		public override GameParameters.GameMode GameMode => GameParameters.GameMode.ANY;
		public override bool HasPresets => false;

		[GameParameters.CustomParameterUI("Animals", toolTip = "Wild animals, birds and fish near your craft")]
		public bool enabled = true;
		[GameParameters.CustomFloatParameterUI("Density", minValue = 0.2f, maxValue = 2f, stepCount = 10, displayFormat = "F1", toolTip = "How many herds and flocks (new areas only)")]
		public float density = 1;
		[GameParameters.CustomParameterUI("Detail", toolTip = "Low: half as many animals, and fewer close up in full detail, for slower computers. High: half as many again")]
		public FaunaDetail detail = FaunaDetail.Medium;
		[GameParameters.CustomParameterUI("Animals on Laythe", toolTip = "Off: nothing lives there, a planet pack's animals neither")]
		public bool laythe = true;
		[GameParameters.CustomParameterUI("Animals on Duna", toolTip = "Off: nothing lives there, a planet pack's animals neither")]
		public bool duna = true;
		[GameParameters.CustomParameterUI("Animals on Eve", toolTip = "Off: nothing lives there, a planet pack's animals neither")]
		public bool eve = true;
		[GameParameters.CustomParameterUI("Animals hear engines", toolTip = "Off: they react to what they see only")]
		public bool hearing = true;
		[GameParameters.CustomParameterUI("Animal shadows")]
		public bool shadows = true;
		[GameParameters.CustomParameterUI("Bird shadows", toolTip = "Small birds' own sharp shadows, low over the ground")]
		public bool birdShadows = true;
		[GameParameters.CustomParameterUI("Swarm shadows", toolTip = "One soft shadow under a flock")]
		public bool swarmShadows = true;
		[GameParameters.CustomParameterUI("Animal sounds", toolTip = "Calls, steps, wingbeats and splashes. Their volume follows KSP's Ambience setting")]
		public bool sounds = true;
		[GameParameters.CustomParameterUI("Wildlife photography", toolTip = "Off: ambient wildlife only (no camera parts, photo science or Bestiary)")]
		public bool photography = true;
		[GameParameters.CustomParameterUI("Leave camera view key", toolTip = "Leaves a wildlife camera's view (the button on screen does too)")]
		public CameraKey cameraExit = CameraKey.Tab;
		[GameParameters.CustomParameterUI("Fragile HD camera", toolTip = "The HD camera's lens cracks in the open airstream (over 1 kPa) or over 8 g: fly it in a fairing or bay")]
		public bool fragileHD = true;
		[GameParameters.CustomParameterUI("Debug: put animals here", toolTip = "The \"Why don't I see it?\" window gets a button that puts a herd next to you, for looking at one")]
		public bool debugPut = false;
		[GameParameters.CustomParameterUI("Rare colourings", toolTip = "Now and then a herd has one animal in its species' rare colouring: photograph it for extra science")]
		public bool rares = true;
		[GameParameters.CustomFloatParameterUI("Chance of a rare one", minValue = 0.02f, maxValue = 0.5f, stepCount = 25, displayFormat = "P0", toolTip = "Share of herds with a rare one, for creatures without their own (rareChance)")]
		public float rareChance = 0.1f;
		[GameParameters.CustomParameterUI("Bird strikes", toolTip = "A craft flying into birds is pushed and can lose a part (by the hit's energy against what the part survives); the bird dies")]
		public bool birdStrikes = true;
		[GameParameters.CustomParameterUI("Craft hit animals", toolTip = "A rover or a landing craft pushes the land animals it touches aside; a hard hit (over 10 m/s) kills them. The craft feels it, and can lose a part")]
		public bool craftHit = true;
		[GameParameters.CustomParameterUI("Herds crop the grass", toolTip = "With Parallax Continued: big herds eat the grass short where they feed. Off: Parallax's grass stays as it is (what is short already until you come back)")]
		public bool lawns = true;
		[GameParameters.CustomParameterUI("Pack animals push craft", toolTip = "Planet-pack animals made to (pushesCraft) shove a landed craft they walk into; a charging one can break a part. None of Kerbin Fauna's own do")]
		public bool animalsPush = true;
		[GameParameters.CustomParameterUI("Pack swimmers ram boats", toolTip = "Planet-pack swimmers made to (ramsBoats) sometimes ram a boat that comes too close. None of Kerbin Fauna's own do")]
		public bool swimmersRam = true;

		public static bool World(string body)
		{
			FaunaParams p = HighLogic.CurrentGame?.Parameters?.CustomParams<FaunaParams>();
			return p == null || (body == "Laythe" ? p.laythe : body == "Duna" ? p.duna : body != "Eve" || p.eve);
		}
		public static bool Photography() => HighLogic.CurrentGame?.Parameters?.CustomParams<FaunaParams>()?.photography ?? true;
		public static bool Sounds() => HighLogic.CurrentGame?.Parameters?.CustomParams<FaunaParams>()?.sounds ?? true;
		public static bool Rares() => HighLogic.CurrentGame?.Parameters?.CustomParams<FaunaParams>()?.rares ?? true;
		public static double RareChance() => HighLogic.CurrentGame?.Parameters?.CustomParams<FaunaParams>()?.rareChance ?? 0.1;
		public static bool DebugPut() => HighLogic.CurrentGame?.Parameters?.CustomParams<FaunaParams>()?.debugPut ?? false;
		public static bool Strikes() => HighLogic.CurrentGame?.Parameters?.CustomParams<FaunaParams>()?.birdStrikes ?? true;
		public static bool CraftHit() => HighLogic.CurrentGame?.Parameters?.CustomParams<FaunaParams>()?.craftHit ?? true;
		public static bool Lawns() => HighLogic.CurrentGame?.Parameters?.CustomParams<FaunaParams>()?.lawns ?? true;
		public static bool Pushes() => HighLogic.CurrentGame?.Parameters?.CustomParams<FaunaParams>()?.animalsPush ?? true;
		public static bool Rams() => HighLogic.CurrentGame?.Parameters?.CustomParams<FaunaParams>()?.swimmersRam ?? true;
		public static bool FragileHD() => HighLogic.CurrentGame?.Parameters?.CustomParams<FaunaParams>()?.fragileHD ?? true;

		/// <summary>The key chosen for leaving the camera view (Tab without a game).</summary>
		public static KeyCode CameraExitKey()
		{
			FaunaParams p = HighLogic.CurrentGame?.Parameters?.CustomParams<FaunaParams>();
			return (KeyCode)Enum.Parse(typeof(KeyCode), (p != null ? p.cameraExit : CameraKey.Tab).ToString());
		}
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
		Tab, Return, Backspace, Delete, Insert, Home, End, PageUp, PageDown, BackQuote, Backslash,
		A, B, C, D, E, F, G, H, I, J, K, L, M, N, O, P, Q, R, S, T, U, V, W, X, Y, Z,
		Alpha0, Alpha1, Alpha2, Alpha3, Alpha4, Alpha5, Alpha6, Alpha7, Alpha8, Alpha9,
		F1, F2, F3, F4, F5, F6, F7, F8, F9, F10, F11, F12
	}
}
