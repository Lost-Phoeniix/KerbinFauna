using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using KerbinFauna.Logic;
using UnityEngine;
using UnityEngine.EventSystems;

namespace KerbinFauna
{
	/// <summary>A wildlife camera's pan-tilt head and lens (parts kfFieldCamera, kfHDCamera; models from fauna_camera_build.py with the
	/// meshes "pan" and "tilt"). Looking through it: FieldCameraView. The head after the Unkerbal Things Swarm Imager (ImagerFeedPart.cs).</summary>
	public class ModuleFaunaCamera : PartModule, IScienceDataContainer
	{
		[KSPField] public float panLimit = 150f, elevationMin = -45f, elevationMax = 45f, panRate = 40f, tiltRate = 30f, zoomSeconds = 0.8f;
		[KSPField] public float mouseDegrees = 3f;   // head degrees per mouse unit at the widest zoom (finer when zoomed in)
		[KSPField] public float range = 400f;        // m: farther animals don't count
		[KSPField] public string fovSteps = "50, 25, 12";
		[KSPField] public Vector3 eyeOffset = new Vector3(0f, 0f, 0.115f);   // tilt-local, at the front lens (the build script prints it)
		[KSPField] public float dataQuality = 0.6f;  // share of a species' camera half one calm shot gives (Photo.DataAmount)
		[KSPField] public float crackPressure, crackG;   // fragile (HD): the lens cracks in more airstream (kPa, not in a fairing or bay) or g; 0: never
		[KSPField(isPersistant = true, guiActive = false, guiName = "Lens")] public string lens = "";   // "cracked: why", kept until the part is recovered
		double unpackedAt;

		internal const string ExperimentId = "kfWildlifePhoto";
		readonly List<ScienceData> photos = new List<ScienceData>();
		// shortcut: the pictures and field notes are kept only for this game session (the science data itself is saved); keep them as files if players miss them
		internal static readonly Dictionary<string, Texture2D> Pictures = new Dictionary<string, Texture2D>();
		internal static readonly Dictionary<string, string> Notes = new Dictionary<string, string>();

		public GimbalAxis Pan, Tilt;
		public ZoomSteps Zoom;
		Transform panT, tiltT;
		Quaternion panRest, tiltRest;

		public virtual bool Ready => panT != null && tiltT != null && lens == "";
		/// <summary>Which half of a species' science its photos fill: "Camera" (craft cameras) or "InPerson" (a Kerbal's own camera).</summary>
		internal virtual string Half => "Camera";
		internal virtual string CameraName => part.partInfo.title;
		internal virtual float Fov => Zoom.Fov;

		public override void OnStart(StartState state)
		{
			Pan = new GimbalAxis(-panLimit, panLimit, panRate);
			Tilt = new GimbalAxis(elevationMin, elevationMax, tiltRate);
			var fovs = new List<float>();
			foreach (string s in fovSteps.Split(','))
				if (float.TryParse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float f) && f > 0.5f && f < 120f) fovs.Add(f);
			Zoom = new ZoomSteps(fovs.ToArray(), zoomSeconds);
			panT = part.FindModelTransform("pan");
			tiltT = part.FindModelTransform("tilt");
			if (panT != null) panRest = panT.localRotation;
			if (tiltT != null) tiltRest = tiltT.localRotation;
			Fields["lens"].guiActive = lens != "";
			Events["View"].active = FaunaParams.Photography();
			Refresh();
		}

		public override void OnSave(ConfigNode node) { foreach (ScienceData d in photos) d.Save(node.AddNode("ScienceData")); }   // the node name vessel recovery looks for
		public override void OnLoad(ConfigNode node)
		{
			photos.Clear();
			foreach (ConfigNode n in node.GetNodes("ScienceData")) photos.Add(new ScienceData(n));
		}

		/// <summary>The camera half of a species' science on this world: its value from the species, more on other worlds.</summary>
		internal static ScienceSubject Subject(ScienceExperiment exp, SpeciesDef sp, CelestialBody body, string half)
		{
			string how = half == "Camera" ? "camera" : "in person";
			ScienceSubject s = ResearchAndDevelopment.GetExperimentSubject(exp, ExperimentSituations.SrfLanded, body, sp.Name + half, sp.Title + " (" + how + ")");
			s.subjectValue = s.scienceCap = (float)(Photo.HalfValue(sp) * FaunaWorld.PhotoScience) * Scale(body);   // R&D resets both on every lookup: set each time
			s.title = "Wildlife photograph: " + sp.Title + " (" + how + "), " + body.bodyName;
			return s;
		}

		/// <summary>A moment (a hunt, a kill...) on this world: one subject, whatever species, worth Photo.MomentScience.</summary>
		internal static ScienceSubject MomentSubject(ScienceExperiment exp, Moment m, CelestialBody body)
		{
			string t = Photo.MomentTitle[(int)m];
			ScienceSubject s = ResearchAndDevelopment.GetExperimentSubject(exp, ExperimentSituations.SrfLanded, body, m.ToString(), t);
			s.subjectValue = s.scienceCap = (float)(Photo.MomentScience[(int)m] * FaunaWorld.PhotoScience) * Scale(body);
			s.title = "Wildlife photograph: " + t + ", " + body.bodyName;
			return s;
		}

		// more on other worlds, by the root of KSP's landed science over the home world's (Duna 5, Laythe 7): at the full 27 to 47 times one landing
		// with a camera brought half the tech tree, as their few animals are rare ones already. So a photo pays about what a thermometer does there
		static float Scale(CelestialBody body) => Mathf.Sqrt(body.scienceValues.LandedDataValue / Mathf.Max(0.01f, FlightGlobals.GetHomeBody().scienceValues.LandedDataValue));

		/// <summary>A good shot becomes data on this camera (a better shot of the same animal replaces a worse one), then the results.</summary>
		internal void Record(SpeciesDef sp, bool alert, Moment moment, Texture2D picture, string note)
		{
			CelestialBody b = vessel.mainBody;
			Bestiary.Photographed(sp, Half, Bestiary.BiomeAt(b, vessel.latitude, vessel.longitude), note);
			Bestiary.Keep(sp, picture, Photo.DataAmount(dataQuality, alert));   // its card shows the best shot
			if (moment != Moment.None) Bestiary.Caught(b, moment);
			if (moment == Moment.Rare) Bestiary.CaughtRare(sp);
			ScienceExperiment exp = ResearchAndDevelopment.Instance != null ? ResearchAndDevelopment.GetExperiment(ExperimentId) : null;
			if (exp == null)   // sandbox: no science, the Bestiary keeps it
			{
				ScreenMessages.PostScreenMessage("Photographed: " + sp.Title + (moment != Moment.None ? ", " + Photo.MomentTitle[(int)moment] : "") + ".", 4f, ScreenMessageStyle.UPPER_CENTER);
				Destroy(picture);
				return;
			}
			Store(Subject(exp, sp, b, Half), (float)Photo.DataAmount(dataQuality, alert), picture, note, "a photo of the " + sp.Title, 0.8f);
			// a moment: one more subject of its own with the same picture, its dialog left of the frame; not halved (a stampede is alarm)
			if (moment != Moment.None) Store(MomentSubject(exp, moment, b), dataQuality, Instantiate(picture), note, "a photo of " + Photo.MomentTitle[(int)moment], 0.2f);
		}

		// keeps the shot as this subject's data unless the camera holds as good a one (then the picture goes); the results dialog at x
		protected virtual void Store(ScienceSubject subject, float amount, Texture2D picture, string note, string what, float x)
		{
			ScienceData had = photos.Find(d => d.subjectID == subject.id);
			if (had != null && had.dataAmount >= amount)
			{
				ScreenMessages.PostScreenMessage("This shot is no better than the one in the camera (" + what + ").", 4f, ScreenMessageStyle.UPPER_CENTER);
				Destroy(picture);
				return;
			}
			if (had != null) photos.Remove(had);
			var data = new ScienceData(amount, 1f, 0f, subject.id, subject.title, false, part.flightID);
			photos.Add(data);
			if (Pictures.TryGetValue(subject.id, out Texture2D old) && old != null) Destroy(old);
			Pictures[subject.id] = picture; Notes[subject.id] = note;
			Refresh();
			PhotoResults.Show(this, data, x);
		}

		internal void Transmit(ScienceData d)
		{
			IScienceDataTransmitter tx = ScienceUtil.GetBestTransmitter(vessel);
			if (tx == null) { ScreenMessages.PostScreenMessage("No antenna on this craft can send it.", 3f, ScreenMessageStyle.UPPER_CENTER); return; }
			tx.TransmitData(new List<ScienceData> { d });
			DumpData(d);
		}

		void Refresh()
		{
			Events["Review"].active = photos.Count > 0;
			Events["Review"].guiName = "Review photos (" + photos.Count + ")";
			Events["TakePhotos"].active = photos.Count > 0;
		}

		[KSPEvent(guiActive = true, guiName = "Review photos", active = false)]
		public void Review() => ReviewData();

		[KSPEvent(guiActive = false, guiActiveUnfocused = true, externalToEVAOnly = true, unfocusedRange = 1.5f, guiName = "Collect photos", active = false)]
		public void TakePhotos()
		{
			ModuleScienceContainer box = FlightGlobals.ActiveVessel.FindPartModuleImplementing<ModuleScienceContainer>();
			if (box != null && box.StoreData(new List<IScienceDataContainer> { this }, false)) ScreenMessages.PostScreenMessage("Photos collected.", 3f, ScreenMessageStyle.UPPER_LEFT);
			Refresh();
		}

		public ScienceData[] GetData() => photos.ToArray();
		public int GetScienceCount() => photos.Count;
		public bool IsRerunnable() => true;
		public void ReturnData(ScienceData data) { if (data != null && !photos.Contains(data)) photos.Add(data); Refresh(); }
		public virtual void DumpData(ScienceData data) { photos.Remove(data); Refresh(); }
		public void ReviewData() { foreach (ScienceData d in photos.ToArray()) PhotoResults.Show(this, d, 0.8f); }
		public void ReviewDataItem(ScienceData data) => PhotoResults.Show(this, data, 0.8f);

		[KSPEvent(guiActive = true, guiName = "Camera view")]
		public void View()
		{
			if (lens != "") { ScreenMessages.PostScreenMessage("The lens is cracked (" + lens + "). Recover the camera to have it replaced.", 4f, ScreenMessageStyle.UPPER_CENTER); return; }
			Entering();
			FieldCameraView.Toggle(this);
		}

		protected virtual void Entering() { }

		/// <summary>The fragile rule (settings: "Fragile HD camera"): checked while the craft flies under physics, not in the first
		/// seconds after it comes off rails (KSP's g reading jumps then).</summary>
		public void FixedUpdate()
		{
			if (!HighLogic.LoadedSceneIsFlight || lens != "" || crackPressure <= 0 && crackG <= 0 || vessel == null) return;
			if (vessel.packed || unpackedAt == 0) { unpackedAt = vessel.packed ? 0 : Time.time; return; }
			if (Time.time - unpackedAt < 3 || !FaunaParams.FragileHD()) return;
			string why = Photo.Crack(part.ShieldedFromAirstream, vessel.dynamicPressurekPa, vessel.geeForce, crackPressure, crackG);
			if (why != null) Crack(why);
		}

		internal void Crack(string why)
		{
			lens = "cracked: " + why;
			Fields["lens"].guiActive = true;
			ScreenMessages.PostScreenMessage(part.partInfo.title + ": the lens cracked (" + why + ").", 5f, ScreenMessageStyle.UPPER_CENTER);
		}

		[KSPAction("Camera view")]
		public void ViewAction(KSPActionParam p) => View();

		/// <summary>Right mouse drag aims the head, the wheel steps the zoom.</summary>
		public void Steer(float mouseX, float mouseY, float wheel)
		{
			float s = mouseDegrees * Zoom.Fov / Zoom.Fovs[0];
			Pan.Push(mouseX * s);
			Tilt.Push(mouseY * s);
			if (wheel > 0f) Zoom.In(); else if (wheel < 0f) Zoom.Out();
		}

		public virtual void Update()
		{
			if (!HighLogic.LoadedSceneIsFlight || !Ready || Pan == null) return;
			float dt = Time.deltaTime;   // 0 while paused: the head stops
			Pan.Step(dt); Tilt.Step(dt); Zoom.Step(dt);
			// pan about the part's up; the camera turns with it and tilts about its bearing (its pivot is on the pan axis). Unity: a +X
			// rotation pitches the view down, so looking up is a negative angle
			Quaternion panQ = Quaternion.AngleAxis(Pan.Value, Vector3.up);
			panT.localRotation = panQ * panRest;
			tiltT.localRotation = panQ * Quaternion.AngleAxis(-Tilt.Value, Vector3.right) * tiltRest;
		}

		/// <summary>Where the picture is taken from: the front lens, along the optical axis (tilt-local +Z), the part's up as the picture's top.</summary>
		public virtual bool Eye(out Vector3 position, out Quaternion rotation)
		{
			position = Vector3.zero; rotation = Quaternion.identity;
			if (!Ready) return false;
			position = tiltT.TransformPoint(eyeOffset);
			Vector3 fwd = tiltT.TransformDirection(tiltRest * Vector3.forward), up = part.transform.up;
			if (Vector3.Cross(fwd, up).sqrMagnitude < 1e-6f) up = tiltT.up;
			rotation = Quaternion.LookRotation(fwd, up);
			return true;
		}
	}

	/// <summary>The Kerbal's handheld digital camera: on every EVA Kerbal (kfKerbalCamera.cfg), usable while its inventory holds the item.
	/// Looks from the Kerbal's eyes, mouse-look in the surface frame (the Unkerbal Things EVA eye view); its photos are the in-person half.</summary>
	public class ModuleFaunaEyeCamera : ModuleFaunaCamera
	{
		[KSPField] public string item = "kfDigitalCamera";
		bool carried;
		float nextCheck;

		public override bool Ready => carried && vessel != null && vessel.evaController != null && vessel.mainBody != null;
		internal override string Half => "InPerson";
		internal override string CameraName => (PartLoader.getPartInfoByName(item)?.title ?? "Camera") + ", " + vessel.vesselName;

		public override void OnStart(StartState state)
		{
			base.OnStart(state);
			Events["View"].active = false;
		}

		// the view starts where the Kerbal faces, level; the head turns freely, the eyes 75 degrees down, 70 up
		protected override void Entering()
		{
			Vector3 up = Up(), f = Vector3.ProjectOnPlane(vessel.evaController.transform.forward, up);
			Pan = new GimbalAxis(-1e5f, 1e5f, 720f, f.sqrMagnitude > 1e-6f ? Vector3.SignedAngle(North(up), f, up) : 0f);
			Tilt = new GimbalAxis(-75f, 70f, 360f, -5f);
		}

		Vector3 Up() => (vessel.transform.position - vessel.mainBody.position).normalized;
		Vector3 North(Vector3 up)
		{
			Vector3 n = Vector3.ProjectOnPlane(vessel.mainBody.transform.up, up);
			return n.sqrMagnitude > 1e-6f ? n.normalized : Vector3.ProjectOnPlane(vessel.evaController.transform.forward, up).normalized;
		}

		public override void Update()
		{
			if (!HighLogic.LoadedSceneIsFlight || Pan == null) return;
			if (Time.unscaledTime > nextCheck)   // the inventory once a second
			{
				nextCheck = Time.unscaledTime + 1f;
				ModuleInventoryPart inv = part.FindModuleImplementing<ModuleInventoryPart>();
				carried = inv != null && inv.ContainsPart(item);
				Events["View"].active = carried && FaunaParams.Photography();
			}
			float dt = Time.deltaTime;
			Pan.Step(dt); Tilt.Step(dt); Zoom.Step(dt);
		}

		public override bool Eye(out Vector3 position, out Quaternion rotation)
		{
			position = Vector3.zero; rotation = Quaternion.identity;
			if (!Ready) return false;
			KerbalEVA eva = vessel.evaController;
			Transform head = eva.helmetTransform != null ? eva.helmetTransform : eva.transform;
			Vector3 up = Up();
			rotation = Quaternion.LookRotation(North(up), up) * Quaternion.Euler(-Tilt.Value, Pan.Value, 0f);
			position = head.position + up * 0.05f + rotation * Vector3.forward * 0.22f;   // in front of the visor
			return true;
		}
	}

	/// <summary>The same digital camera for a Kerbal inside a craft, through its window: the picture is what the inside view shows. Put on the
	/// part only while in use, never in its module list (so nothing of it is saved); the photos go straight into the part's science store.</summary>
	public class ModuleFaunaWindowCamera : ModuleFaunaCamera
	{
		internal ModuleScienceContainer box;
		internal Kerbal who;
		public override bool Ready => who != null && box != null && CameraManager.Instance != null && CameraManager.Instance.IVACameraActiveKerbal == who;
		internal override string Half => "InPerson";
		internal override string CameraName => (PartLoader.getPartInfoByName("kfDigitalCamera")?.title ?? "Camera") + ", " + who.protoCrewMember.name;
		internal override float Fov => FlightCamera.fetch.mainCamera.fieldOfView;
		public override void Update() { }

		protected override void Store(ScienceSubject subject, float amount, Texture2D picture, string note, string what, float x)
		{
			ScienceData had = Array.Find(box.GetData(), d => d.subjectID == subject.id);
			if (had != null && GetData().All(d => d.subjectID != subject.id)) ReturnData(had);   // from an earlier look out: only a better shot replaces it
			base.Store(subject, amount, picture, note, what, x);
			ScienceData now = Array.Find(GetData(), d => d.subjectID == subject.id);
			if (now == had) return;
			if (had != null) box.RemoveData(had);
			box.AddData(now);
		}
		public override void DumpData(ScienceData data) { base.DumpData(data); if (box != null) box.RemoveData(data); }

		// where the inside view's camera looks from, out in the world (InternalCamera moves the flight camera there each frame)
		public override bool Eye(out Vector3 position, out Quaternion rotation)
		{
			Transform t = FlightCamera.fetch.mainCamera.transform;
			position = t.position; rotation = t.rotation;
			return Ready;
		}

		internal static bool Inside => CameraManager.Instance != null && (CameraManager.Instance.currentCameraMode == CameraManager.CameraMode.IVA || CameraManager.Instance.currentCameraMode == CameraManager.CameraMode.Internal);

		/// <summary>The camera of the Kerbal whose eyes the inside view uses; null: none carried, or no science store in the part.</summary>
		internal static ModuleFaunaWindowCamera For(Kerbal k)
		{
			if (k == null || k.InPart == null || k.protoCrewMember == null || !FaunaParams.Photography()) return null;
			ModuleInventoryPart inv = k.protoCrewMember.KerbalInventoryModule;
			ModuleScienceContainer store = k.InPart.FindModuleImplementing<ModuleScienceContainer>();
			if (inv == null || store == null || !inv.ContainsPart("kfDigitalCamera")) return null;
			ModuleFaunaWindowCamera c = k.InPart.gameObject.GetComponent<ModuleFaunaWindowCamera>();
			if (c == null)
			{
				c = k.InPart.gameObject.AddComponent<ModuleFaunaWindowCamera>();
				c.part = k.InPart; c.range = 400f; c.dataQuality = 0.6f;
				c.OnStart(StartState.None);
			}
			c.who = k; c.box = store;
			return c;
		}
	}

	// "Camera view" on screen in the inside view, where there is no part menu
	[KSPAddon(KSPAddon.Startup.Flight, false)]
	public sealed class WindowCameraButton : MonoBehaviour
	{
		ModuleFaunaWindowCamera cam; float next;
		void Update()
		{
			if (Time.unscaledTime < next) return;
			next = Time.unscaledTime + 0.5f;
			cam = ModuleFaunaWindowCamera.Inside ? ModuleFaunaWindowCamera.For(CameraManager.Instance.IVACameraActiveKerbal) : null;
		}
		void OnGUI()
		{
			if (cam != null && cam.Ready && FieldCameraView.Active == null && FieldCameraView.Button("Camera view")) FieldCameraView.Toggle(cam);
		}
	}

	/// <summary>Looking through a wildlife camera: the flight camera itself is moved to the lens each frame (FlightCamera.DeactivateUpdate,
	/// as the Unkerbal Things imager feed does), so Scatterer, EVE and Parallax draw as usual and nothing is rendered twice. Viewfinder
	/// with the central frame, a hint on the subject, left click takes the picture. Runs early so the pose is set before ScaledCamera
	/// copies it (no one-frame lag of sky and planets).</summary>
	[DefaultExecutionOrder(-500)]
	public sealed class FieldCameraView : MonoBehaviour
	{
		static FieldCameraView view;
		ModuleFaunaCamera cam;
		InternalCamera seat; float seatPitch;
		bool taken, inside;   // inside: through a window, KSP's inside view keeps the camera
		Vector3 savedPos; Quaternion savedRot; float savedFov;
		Vector3 eye; Quaternion look;
		readonly List<FaunaWorld.Subject> subjects = new List<FaunaWorld.Subject>();
		readonly List<PhotoCandidate> cands = new List<PhotoCandidate>();
		int best = -1;
		string hint = "";
		float flash;
		GUIStyle style;
		bool capturing;   // this frame is drawn without the viewfinder and KSP's UI: the picture
		KeyCode exitKey = KeyCode.Tab;

		void Start() => exitKey = FaunaParams.CameraExitKey();

		/// <summary>The last picture taken: its subject (null: none counted) and the line shown. For the science step and the tests.</summary>
		internal static SpeciesDef LastSpecies;
		internal static PhotoCandidate LastShot;
		internal static Moment LastMoment;
		internal static string LastLine;
		internal static ModuleFaunaCamera Active => view != null ? view.cam : null;

		public static void Toggle(ModuleFaunaCamera m)
		{
			if (view != null && view.cam == m) { Destroy(view.gameObject); return; }
			if (!m.Ready) { ScreenMessages.PostScreenMessage("This camera can't be used here.", 3f, ScreenMessageStyle.UPPER_CENTER); return; }
			if (view == null) view = new GameObject("KerbinFauna camera view").AddComponent<FieldCameraView>();
			view.cam = m; view.inside = m is ModuleFaunaWindowCamera;
			if (view.inside && view.seat == null) { view.seat = InternalCamera.Instance; view.seatPitch = view.seat.minPitch; view.seat.minPitch = Mathf.Min(view.seatPitch, -60f); }   // up to the window over the instruments (the seat's own limit is 30 degrees)
			view.exitKey = FaunaParams.CameraExitKey();
		}

		void LateUpdate()
		{
			FlightCamera fc = FlightCamera.fetch;
			if (cam == null || !cam.Ready || cam.vessel != FlightGlobals.ActiveVessel || fc == null || MapView.MapIsEnabled
				|| CameraManager.Instance == null || (inside ? !ModuleFaunaWindowCamera.Inside : CameraManager.Instance.currentCameraMode != CameraManager.CameraMode.Flight)) { Destroy(gameObject); return; }
			if (EventSystem.current == null || !EventSystem.current.IsPointerOverGameObject())
			{
				bool drag = Input.GetMouseButton(1);
				if (!inside) cam.Steer(drag ? Input.GetAxis("Mouse X") : 0f, drag ? Input.GetAxis("Mouse Y") : 0f, GameSettings.AXIS_MOUSEWHEEL.GetAxis());
				if (Input.GetMouseButtonDown(0) && !FlightDriver.Pause && !GUIArea().Contains(new Vector2(Input.mousePosition.x, Screen.height - Input.mousePosition.y))) Shoot();   // not the click on "Leave camera"
			}
			if (Input.GetKeyDown(exitKey)) { Destroy(gameObject); return; }
			if (!cam.Eye(out eye, out look)) return;
			if (inside) { Judge(); flash = Mathf.Max(0f, flash - Time.unscaledDeltaTime); return; }   // the head and its zoom are KSP's
			if (!taken)
			{
				savedPos = fc.transform.localPosition; savedRot = fc.transform.localRotation; savedFov = fc.FieldOfView;
				fc.DeactivateUpdate();
				taken = true;
			}
			fc.transform.SetPositionAndRotation(eye, look);
			if (Mathf.Abs(fc.FieldOfView - cam.Zoom.Fov) > 0.01f) fc.SetFoV(cam.Zoom.Fov);
			Judge();
			flash = Mathf.Max(0f, flash - Time.unscaledDeltaTime);
		}

		/// <summary>Every animal within reach, placed in the picture (vertical field of view = the zoom's, Unity's convention).</summary>
		void Judge()
		{
			cands.Clear();
			FaunaWorld w = FaunaWorld.Instance;
			if (w != null) w.Subjects(eye, cam.range, subjects); else subjects.Clear();
			if (inside) Openings();
			float tanH = Mathf.Tan(cam.Fov * 0.5f * Mathf.Deg2Rad), aspect = (float)Screen.width / Mathf.Max(1, Screen.height);
			Quaternion inv = Quaternion.Inverse(look);
			foreach (FaunaWorld.Subject s in subjects)
			{
				Vector3 at = s.at, local = inv * (at - eye);
				var c = new PhotoCandidate { Species = s.sp.Title, Distance = local.z, Alert = s.alert, Moment = s.moment, Many = s.many };
				if (local.z > 0.1f)
				{
					c.X = 0.5 + local.x / (2 * local.z * tanH * aspect);
					c.Y = 0.5 + local.y / (2 * local.z * tanH);
					c.HeightFrac = s.size / (2 * local.z * tanH);
					c.WidthFrac = c.HeightFrac / aspect;
					if (Photo.InFrame(c) && c.Distance <= cam.range) c.Blocked = Physics.Linecast(eye, at, 1 << 15);   // terrain (local scenery) in the way
					if (inside && Photo.InFrame(c) && !Open(c.X, c.Y)) c.Blocked = true;   // the wall beside the window
						// Parallax grass and leaves have no colliders: a picture through tall grass still counts (accepted as a known limit)
				}
				cands.Add(c);
			}
			best = Photo.Best(cands, cam.range, out hint);
		}

		// Where the inside view lets the outside through: the interior alone drawn small on black, then on white; where the two differ there is an
		// opening or glass. Three times a second.
		const int OpenW = 96, OpenH = 54;
		Camera probe; readonly bool[] open = new bool[OpenW * OpenH]; float nextOpen;
		bool Open(double x, double y) => open[Mathf.Clamp((int)(y * OpenH), 0, OpenH - 1) * OpenW + Mathf.Clamp((int)(x * OpenW), 0, OpenW - 1)];
		void Openings()
		{
			Camera src = InternalCamera.Instance != null ? InternalCamera.Instance.GetComponent<Camera>() : null;
			if (src == null || Time.unscaledTime < nextOpen) return;
			nextOpen = Time.unscaledTime + 0.33f;
			if (probe == null) { probe = new GameObject("KerbinFauna window probe").AddComponent<Camera>(); probe.transform.SetParent(transform); probe.enabled = false; }
			probe.CopyFrom(src); probe.enabled = false; probe.clearFlags = CameraClearFlags.SolidColor;
			RenderTexture rt = RenderTexture.GetTemporary(OpenW, OpenH, 24), was = RenderTexture.active;
			probe.targetTexture = rt; probe.aspect = (float)Screen.width / Mathf.Max(1, Screen.height);
			var tex = new Texture2D(OpenW, OpenH, TextureFormat.RGB24, false);
			Color32[] Draw(Color back) { probe.backgroundColor = back; probe.Render(); RenderTexture.active = rt; tex.ReadPixels(new Rect(0, 0, OpenW, OpenH), 0, 0); return tex.GetPixels32(); }
			Color32[] dark = Draw(Color.black); Dump("dark"); Color32[] bright = Draw(Color.white); Dump("bright");
			void Dump(string what) { if (TestDump != null) System.IO.File.WriteAllBytes(TestDump + what + ".png", ImageConversion.EncodeToPNG(tex)); }
			for (int i = 0; i < open.Length; i++) open[i] = bright[i].g - dark[i].g > 80;
			RenderTexture.active = was; probe.targetTexture = null; RenderTexture.ReleaseTemporary(rt); Destroy(tex);
		}
		internal static string TestDump;   // where the two pictures go
		internal static Vector2 TestWindow(out float share)   // its middle on the screen (0..1), and its share of it
		{
			Vector2 m = Vector2.zero; int n = 0; share = 0;
			if (view != null) for (int i = 0; i < view.open.Length; i++) if (view.open[i]) { m += new Vector2(i % OpenW + 0.5f, i / OpenW + 0.5f); n++; }
			share = (float)n / (OpenW * OpenH);
			return n == 0 ? Vector2.one * 0.5f : new Vector2(m.x / n / OpenW, m.y / n / OpenH);
		}
		internal static string TestCounted(out int seen, out int hidden)
		{
			seen = hidden = 0; if (view == null) return "no view";
			foreach (PhotoCandidate c in view.cands) if (Photo.InFrame(c)) if (c.Blocked) hidden++; else seen++;
			return seen + " in the window, " + hidden + " behind the wall or the ground";
		}

		/// <summary>Takes the picture: what it shows, said on screen and kept for the science step.</summary>
		internal void Shoot()
		{
			if (capturing) return;
			Moment moment = best >= 0 ? Photo.BestMoment(cands, cam.range) : Moment.None;
			if (best >= 0) StartCoroutine(Take(subjects[best], cands[best], moment));
			else flash = 0.25f;
			LastSpecies = best >= 0 ? subjects[best].sp : null;
			LastShot = best >= 0 ? cands[best] : default;
			LastMoment = moment;
			LastLine = best >= 0 ? "Photographed: " + cands[best].Species + (cands[best].Alert ? " (it had seen you)" : "") + (moment != Moment.None ? ", and " + Photo.MomentTitle[(int)moment] + "!" : "") : "No photo: " + hint;
			// said on screen by the hint, the results window or, in Sandbox, by Record
			Debug.Log("[KerbinFauna] photo: " + LastLine + (best >= 0 ? ", " + (LastShot.HeightFrac * 100).ToString("F0", CultureInfo.InvariantCulture) + " % of the frame at " + LastShot.Distance.ToString("F0", CultureInfo.InvariantCulture) + " m" : ""));
		}

		/// <summary>The picture: this frame drawn without the viewfinder and KSP's UI, 512 px wide; then the flash and the data.</summary>
		System.Collections.IEnumerator Take(FaunaWorld.Subject s, PhotoCandidate c, Moment moment)
		{
			capturing = true;
			Camera ui = KSP.UI.UIMasterController.Instance != null ? KSP.UI.UIMasterController.Instance.uiCamera : null;
			bool uiWas = ui != null && ui.enabled;
			if (ui != null) ui.enabled = false;
			yield return new WaitForEndOfFrame();
			Texture2D full = ScreenCapture.CaptureScreenshotAsTexture();
			if (ui != null) ui.enabled = uiWas;
			capturing = false;
			flash = 0.25f;
			if (full == null) yield break;
			int pw = 512, ph = Mathf.Max(1, 512 * full.height / full.width);
			var rt = RenderTexture.GetTemporary(pw, ph);
			RenderTexture prev = RenderTexture.active;   // before the Blit: it makes rt the active target
			Graphics.Blit(full, rt);
			RenderTexture.active = rt;
			var pic = new Texture2D(pw, ph, TextureFormat.RGB24, false);
			pic.ReadPixels(new Rect(0, 0, pw, ph), 0, 0);
			Color32[] seen = pic.GetPixels32(); double gain = Photo.Exposure(seen.Select(p => Math.Max(p.r, Math.Max(p.g, p.b))));   // by night it exposes longer: half the animals are up then, and their pictures were black
			if (gain > 1) { for (int i = 0; i < seen.Length; i++) seen[i] = new Color32((byte)Math.Min(255, seen[i].r * gain), (byte)Math.Min(255, seen[i].g * gain), (byte)Math.Min(255, seen[i].b * gain), 255); pic.SetPixels32(seen); }
			pic.Apply();
			RenderTexture.active = prev;
			RenderTexture.ReleaseTemporary(rt);
			Destroy(full);
			if (cam != null) cam.Record(s.sp, s.alert, moment, pic, Note(s, c, moment));
			else Destroy(pic);
		}

		// the field note under the picture: what, where, how far, and whether it knew
		string Note(FaunaWorld.Subject s, PhotoCandidate c, Moment moment)
		{
			CelestialBody b = cam.vessel.mainBody;
			string biome = ScienceUtil.GetExperimentBiome(b, b.GetLatitude(s.at), b.GetLongitude(s.at));
			CultureInfo ci = CultureInfo.InvariantCulture;
			return s.sp.Title + ", " + b.bodyName + " " + biome + ", " + c.Distance.ToString("F0", ci) + " m, " + cam.Zoom.Power.ToString("0.0", ci) + "x zoom."
				+ (s.sp.Plant || FaunaWorld.BloomSize(s.sp) > 0f || moment != Moment.None && moment != Moment.Rare && moment != Moment.OnlyOne ? "" : s.alert ? " It had already seen us. A calm one would tell more." : " Calm: it never knew we were there.")
				+ (moment != Moment.None ? " In the picture: " + Photo.MomentTitle[(int)moment] + "." : "");
		}

		internal static string TestAim() => view == null ? "no view" : view.subjects.Count + " animals in reach, " + view.cands.Count(c => Photo.InFrame(c)) + " in the frame"
			+ (view.subjects.Count > 0 ? ", the nearest " + Vector3.Angle(view.look * Vector3.forward, (Vector3)view.subjects.OrderBy(s => (s.at - (Vector3d)view.eye).sqrMagnitude).First().at - view.eye).ToString("F1", CultureInfo.InvariantCulture) + " deg off the axis" : "") + Diag();

		// the camera that draws the picture against the lens the frame is judged from, and the nearest animal both ways
		static string Diag()
		{
			Camera mc = FlightCamera.fetch != null ? FlightCamera.fetch.mainCamera : null;
			if (view == null || mc == null) return "";
			CultureInfo ci = CultureInfo.InvariantCulture;
			string s = "; drawn by " + mc.name + " " + Vector3.Angle(mc.transform.forward, view.look * Vector3.forward).ToString("F2", ci) + " deg, " + (mc.transform.position - view.eye).magnitude.ToString("F2", ci)
				+ " m off the lens, fov " + mc.fieldOfView.ToString("F2", ci) + " (lens " + view.cam.Zoom.Fov.ToString("F2", ci) + "), " + mc.pixelWidth + "x" + mc.pixelHeight + " of " + Screen.width + "x" + Screen.height;
			int k = -1;
			for (int i = 0; i < view.subjects.Count; i++) if (k < 0 || (view.subjects[i].at - (Vector3d)view.eye).sqrMagnitude < (view.subjects[k].at - (Vector3d)view.eye).sqrMagnitude) k = i;
			if (k < 0 || k >= view.cands.Count) return s;
			Vector3 vp = mc.WorldToViewportPoint(view.subjects[k].at);
			return s + "; the nearest on screen at " + vp.x.ToString("F3", ci) + ", " + vp.y.ToString("F3", ci) + ", judged " + view.cands[k].X.ToString("F3", ci) + ", " + view.cands[k].Y.ToString("F3", ci)
;
		}

		internal static void TestShoot() { if (view != null) view.Shoot(); }

		// the viewfinder's text lines and button sit top left, clear of KSP's navball, staging, portraits and toolbar
		static int FontSize() => Mathf.RoundToInt(16f * Mathf.Clamp(GameSettings.UI_SCALE, 0.8f, 2f));   // as KSP scales its own
		static Rect Block() { float fs = FontSize(); return new Rect(fs, 3.2f * fs, 27f * fs, 5.4f * fs); }   // under KSP's clock
		internal static Rect GUIArea() { float fs = FontSize(); Rect b = Block(); return new Rect(b.x, view == null ? b.y : b.yMax + 0.4f * fs, 9f * fs, 2f * fs); }   // "Leave camera" (screen space, top left origin)

		void OnGUI()
		{
			if (!taken && !inside || cam == null || capturing) return;
			float w = Screen.width, h = Screen.height;
			GUI.skin = FaunaWorld.CreatureEditor.Shared;
			if (style == null) style = new GUIStyle(GUI.skin.label) { wordWrap = false };
			style.fontSize = FontSize();
			float lh = style.fontSize * 1.6f, pad = style.fontSize * 0.5f; Rect top = Block();
			if (GUI.Button(GUIArea(), "Leave camera", Key())) { Destroy(gameObject); return; }
			if (Event.current.type != EventType.Repaint) return;
			Color old = GUI.color;
			// the central frame: corner marks, and a small cross in the middle
			float fw = w * (float)Photo.Frame, fh = h * (float)Photo.Frame, x0 = (w - fw) / 2, y0 = (h - fh) / 2, len = h * 0.04f, t = Mathf.Max(2f, h / 540f);
			GUI.color = best >= 0 ? (cands[best].Alert ? new Color(1f, 0.8f, 0.3f, 0.9f) : new Color(0.5f, 1f, 0.5f, 0.9f)) : new Color(1f, 1f, 1f, 0.7f);
			foreach (var c in new[] { new Vector2(x0, y0), new Vector2(x0 + fw, y0), new Vector2(x0, y0 + fh), new Vector2(x0 + fw, y0 + fh) })
			{
				float sx = c.x > w / 2 ? -1 : 1, sy = c.y > h / 2 ? -1 : 1;
				GUI.DrawTexture(new Rect(sx > 0 ? c.x : c.x - len, sy > 0 ? c.y : c.y - t, len, t), Texture2D.whiteTexture);
				GUI.DrawTexture(new Rect(sx > 0 ? c.x : c.x - t, sy > 0 ? c.y : c.y - len, t, len), Texture2D.whiteTexture);
			}
			GUI.DrawTexture(new Rect(w / 2 - len / 4, h / 2 - t / 2, len / 2, t), Texture2D.whiteTexture);
			GUI.DrawTexture(new Rect(w / 2 - t / 2, h / 2 - len / 4, t, len / 2), Texture2D.whiteTexture);
			CultureInfo ci = CultureInfo.InvariantCulture;
			Color ink = GUI.color; GUI.color = Color.white;
			GUI.Box(top, GUIContent.none);
			float wide = style.CalcSize(new GUIContent(hint)).x + 4 * pad; var said = new Rect((w - wide) / 2, y0 + pad, wide, lh + pad);
			GUI.Box(said, GUIContent.none);
			Label(new Rect(top.x + pad, top.y + pad * 0.6f, top.width, lh), cam.CameraName);
			if (!inside) Label(new Rect(top.x + pad, top.y + pad * 0.6f + lh, top.width, lh), "Zoom " + cam.Zoom.Power.ToString("0.0", ci) + "x, turned " + cam.Pan.Value.ToString("+0;-0;0", ci) + "°, tilted " + cam.Tilt.Value.ToString("+0;-0;0", ci) + "°");
			Label(new Rect(top.x + pad, top.y + pad * 0.6f + 2 * lh, top.width, lh), (inside ? "Click: photo   Aim through the window   " : "Click: photo   Right drag: aim   Wheel: zoom   ") + exitKey + ": leave");
			GUI.color = ink; Label(said, hint, TextAnchor.MiddleCenter);
			if (flash > 0f) { GUI.color = new Color(1f, 1f, 1f, flash * 3f); GUI.DrawTexture(new Rect(0, 0, w, h), Texture2D.whiteTexture); }
			GUI.color = old;
		}

		static GUIStyle key;
		static GUIStyle Key() { key = key ?? new GUIStyle(FaunaWorld.CreatureEditor.Shared.button); key.fontSize = FontSize(); return key; }
		internal static bool Button(string text) => GUI.Button(GUIArea(), text, Key());

		void Label(Rect r, string text, TextAnchor a = TextAnchor.UpperLeft)
		{
			style.alignment = a;
			Color c = GUI.color;
			GUI.color = new Color(0f, 0f, 0f, 0.7f);
			GUI.Label(new Rect(r.x + 1, r.y + 1, r.width, r.height), text, style);
			GUI.color = c;
			GUI.Label(r, text, style);
		}

		/// <summary>Gives the flight camera back as it was (orbit distance, rotation, field of view).</summary>
		void OnDestroy()
		{
			if (view == this) view = null;
			if (seat != null) seat.minPitch = seatPitch;
			FlightCamera fc = FlightCamera.fetch;
			if (!taken || fc == null) return;
			fc.transform.localPosition = savedPos; fc.transform.localRotation = savedRot;
			fc.SetFoV(savedFov);
			fc.ActivateUpdate();
		}
	}

	/// <summary>The results of a wildlife photograph: the picture, the field note, its science; keep, send or throw away.</summary>
	static class PhotoResults
	{
		internal static void Show(ModuleFaunaCamera cam, ScienceData data, float x)
		{
			ModuleFaunaCamera.Pictures.TryGetValue(data.subjectID, out Texture2D pic);
			ModuleFaunaCamera.Notes.TryGetValue(data.subjectID, out string note);
			ScienceSubject subject = ResearchAndDevelopment.GetSubjectByID(data.subjectID);
			float mult = HighLogic.CurrentGame != null ? HighLogic.CurrentGame.Parameters.Career.ScienceGainMultiplier : 1f;
			string value = subject != null && HighLogic.CurrentGame != null && HighLogic.CurrentGame.Mode != Game.Modes.SANDBOX
				? "Science now: " + (ResearchAndDevelopment.GetScienceValue(data.dataAmount, subject) * mult).ToString("0.0", CultureInfo.InvariantCulture)
					+ "\nEarned with such photos so far: " + (subject.science * mult).ToString("0.0", CultureInfo.InvariantCulture) + " of " + (subject.scienceCap * mult).ToString("0.0", CultureInfo.InvariantCulture)
				: "";
			var items = new List<DialogGUIBase>();
			if (pic != null) items.Add(new DialogGUIImage(new Vector2(480f, 480f * pic.height / pic.width), Vector2.zero, Color.white, pic));
			bool carried = cam is ModuleFaunaEyeCamera;   // a Kerbal on foot has no antenna
			items.Add(new DialogGUILabel("<size=14><color=#ffffff>" + (note ?? data.title) + "</color></size>\n<color=#b4b4b4>" + value + (carried ? "\nTake it aboard a craft to send it, or bring it home." : "") + "</color>", true, true));
			var keys = new List<DialogGUIBase> { new DialogGUIFlexibleSpace(), new DialogGUIButton("Discard", () => cam.DumpData(data), 100f, 30f, true) };
			if (!carried) keys.Add(new DialogGUIButton("Transmit", () => cam.Transmit(data), 100f, 30f, true));
			keys.Add(new DialogGUIButton("Keep", () => { }, 100f, 30f, true));
			items.Add(new DialogGUIHorizontalLayout(keys.ToArray()));
			// one name per subject: KSP closes an open dialog of the same name (a moment's would close its species' one)
			// beside the viewfinder's frame (x, y: screen fractions; a species right, a moment left), so the animal stays in view; not modal: aiming goes on
			Bestiary.Solid(PopupDialog.SpawnPopupDialog(new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
				new MultiOptionDialog("kfPhotoResult " + data.subjectID, "", data.title, HighLogic.UISkin, new Rect(x, 0.5f, 500f, 100f), items.ToArray()), false, HighLogic.UISkin, false));
		}
	}
}
