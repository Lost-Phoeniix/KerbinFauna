using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace KerbinFauna
{
	// A flock of small birds simulated on the GPU (Shaders/BirdFlock.compute) and drawn with DrawMeshInstancedIndirect
	// (BirdFlock.shader): near birds as the species' own model animated from a vertex animation texture, far ones as four triangles.
	// The flock as a whole is told what to do here: roam (flying round its home), land on a patch of dry, even ground, stay a while,
	// take off again (on a timer, or at once when a threat comes near the patch). Each bird finds its own way (the compute shader).
	// The ground: heights of the drawn terrain on two grids (the home area, and finer the landing patch), sampled through Ground
	// a few nodes a frame (the terrain's detail changes as the camera moves). Frame: x east, y north, z up, metres from the home point
	// at sea level. Unity only (no KSP), so work/kk/unity's KFBirdRig tests the same file offline.
	public sealed class BirdFlock : IDisposable
	{
		public readonly int Count;
		public readonly float Body;   // bird length (m)
		public float Cruise = 9, MinSpeed = 5, MaxSpeed = 15, Accel = 5, Climb = 3, FlyHeight = 20, HomeRadius = 150, Wingbeat = 7, WalkSpeed = 0.17f;
		public float Sep = 1.5f, Align = 1f, Coh = 0.6f, Sight, Spacing;   // Sight: how far a bird sees its neighbours (m); Spacing: how far apart flying birds keep (m)
		public float SimHz = 30;
		public bool Lands = true;   // false: it never comes down (its model has no pose to stand in, or it lives in the air)
		public Vector2 Travel;   // not zero: the flock is on its way that way (frame xy) instead of roaming round its home
		// the tallest treetop over the ground within a radius of a point (frame xy, m; 0 none): the flock cruises FlyHeight over it.
		// shortcut: one height for the whole flock (asked every 5 s round its centre), so over a clearing next to a wood it stays high; per-cell canopy grid if that shows
		public Func<Vector2, float, float> CanopyAt;
		public float Canopy { get; private set; }
		public float Depth { get; private set; } = float.NaN;   // how deep the flock flies (m), from its width at the last readback
		float sinceCanopy = float.MaxValue;
		// the clips of the vertex animation texture (fauna-tools/bird_to_json.py) and their natural lengths (s) of idle, eat, walk
		public const int Frames = 57;
		public Vector4 ClipSeconds = new Vector4(3.96f, 1.46f, 0.96f, 0);

		// what the flock does: its mode, how long it has left of it, and where it lands
		public enum Mode { Flying, Landing, Landed }
		public Mode Now { get; private set; }
		public float ModeLeft;
		public Vector2 LandAt { get; private set; }
		public float LandRadius { get; private set; }
		public Vector3 Centre;   // of the birds alive, at the last readback
		public int Grounded, Alive;   // at the last readback

		// the ground: the frame z of the drawn ground at frame x, y, and false where it is water (no landing there)
		public delegate bool GroundFn(float x, float y, out float z);
		readonly GroundFn ground;
		// perches in trees: up to into.Length spots (frame xyz) a bird can stand on within radius of centre, at least a body length apart,
		// nearest first; how many it found. Null: the ground only.
		public delegate int PerchFn(Vector2 centre, float radius, Vector3[] into);
		readonly PerchFn perches;
		readonly Vector3[] perchFound;
		readonly Vector4[] perchData;
		readonly ComputeBuffer perchBuf;
		public int Perched { get; private set; }   // how many birds of the last landing have a branch (the rest: the ground under the trees)
		// now and then a perched bird flies to a free branch in another tree (3 to 40 m off), each about every HopEvery seconds
		public float HopEvery = 90;
		public int Hops { get; private set; }
		readonly int[] held;   // the spot (perchFound) bird i holds, for the birds 0..Perched-1
		readonly System.Collections.Generic.List<int> spare = new System.Collections.Generic.List<int>();   // spots no bird holds
		float hopsDue;
		public Vector4 PerchOf(int i) => perchData[i];   // its branch now (w 1), or none (tests)
		const int GridN = 24;
		readonly float[] heights = new float[2 * GridN * GridN];
		readonly bool[] dry = new bool[GridN * GridN];
		Vector4 coarse, fine;   // x0, y0, spacing, nodes per side (fine.w 0: none yet)
		int cursor;
		public int GroundSamplesPerFrame = 24;

		readonly ComputeShader cs;
		readonly int kStep, kCull, kClear, kBin, kScan, kScanTops, kScanAdd, kFill, kSummary, kShadeClear, kShadeSplat, kShadeBlurX, kShadeBlurY;
		readonly ComputeBuffer cellCount, cellStart, cellFill, sPos, sVel, cellOf, blockSum, order;   // the neighbour grid (BirdFlock.compute)
		readonly int cells;
		ComputeBuffer pos, vel, posNext, velNext;
		readonly ComputeBuffer anim, state, roll, groundBuf, pred, alarm;
		uint stepN; bool flushed;   // flushed: the flock went up with the alarm (no leaders: the alarm finishes the job)
		/// <summary>In the air because something scared it, not on its way to the next field.</summary>
		public bool Scared => flushed && Now == Mode.Flying;
		public void HideShade() { if (shadeGo != null) shadeGo.SetActive(false); }
		const int MaxThreats = 16;
		readonly Vector4[] predScratch = new Vector4[MaxThreats];
		readonly System.Random rng;
		Vector4[] threats = new Vector4[0]; int threatCount;   // this frame's, for PickLanding
		float time, ahead;

		// drawing: the levels, finest first (the model's submeshes, its finest first, then the far bird); level k's birds fill vis
		// from k * Count, args[5k..5k+4]
		public readonly Material Material;
		readonly Mesh far; Mesh model;
		readonly ComputeBuffer vis, args, levelMin, shown;
		const int MaxLevels = 7;
		readonly uint[] argsData = new uint[5 * (MaxLevels + 1)];   // a block per level, then one for the finest level's shadow
		readonly float[] levelMinData = new float[MaxLevels];
		readonly MaterialPropertyBlock[] propsModel = new MaterialPropertyBlock[MaxLevels - 1];
		readonly MaterialPropertyBlock propsFar = new MaterialPropertyBlock(), propsShadow = new MaterialPropertyBlock();
		readonly Plane[] planes = new Plane[6];
		readonly Vector4[] planeVecs = new Vector4[6];
		// wingspan on screen: model level k (submesh k, fewer triangles each) from ModelPixels[k] pixels, its last level used from
		// the last size (MODEL flockPixels, measured by bird_to_json.py); the far bird down to MinPixels
		public float[] ModelPixels = { 6f };
		public float MinPixels = 1f;
		int levels;

		public BirdFlock(ComputeShader compute, Shader shader, int count, float body, int seed, GroundFn groundAt, PerchFn perchesAt = null, bool airborne = false, float startHeight = float.NaN)
		{
			if (count > 65536) throw new ArgumentException("BirdFlock: at most 65536 birds");
			Count = count; Body = body; ground = groundAt; perches = perchesAt; Sight = Mathf.Max(8f, body * 25f); Spacing = body * 3;
			perchFound = new Vector3[2 * count]; held = new int[count]; perchData = new Vector4[count]; perchBuf = new ComputeBuffer(count, 16);   // twice the birds: free branches to hop to
			perchBuf.SetData(perchData);
			rng = new System.Random(seed);
			cs = UnityEngine.Object.Instantiate(compute);   // a copy of its own: buffers bound to a shared one would be the last flock's
			kStep = cs.FindKernel("Step"); kCull = cs.FindKernel("Cull");
			kClear = cs.FindKernel("Clear"); kBin = cs.FindKernel("Bin"); kScan = cs.FindKernel("Scan"); kScanTops = cs.FindKernel("ScanTops"); kScanAdd = cs.FindKernel("ScanAdd"); kFill = cs.FindKernel("Fill");
			kSummary = cs.FindKernel("Summary"); kShadeClear = cs.FindKernel("ShadeClear"); kShadeSplat = cs.FindKernel("ShadeSplat"); kShadeBlurX = cs.FindKernel("ShadeBlurX"); kShadeBlurY = cs.FindKernel("ShadeBlurY");
			partial = new ComputeBuffer(2 * ((count + 255) / 256), 16); partialData = new Vector4[partial.count]; hist = new ComputeBuffer(Bins, 4);
			cs.SetBuffer(kSummary, "_Partial", partial); cs.SetBuffer(kSummary, "_Hist", hist);
			binW = Mathf.Max(0.25f, body * 3 * Mathf.Sqrt(count) / 40);
			cells = Mathf.Max(1024, Mathf.NextPowerOfTwo(2 * count));
			cellCount = new ComputeBuffer(cells, 4); cellStart = new ComputeBuffer(cells, 4); cellFill = new ComputeBuffer(cells, 4); sPos = new ComputeBuffer(count, 16); sVel = new ComputeBuffer(count, 16); order = new ComputeBuffer(count, 4); cellOf = new ComputeBuffer(count, 4); blockSum = new ComputeBuffer(cells / 1024, 4);
			foreach (int k in new[] { kClear, kBin, kScan, kScanTops, kScanAdd, kFill })
			{
				cs.SetBuffer(k, "_CellCount", cellCount); cs.SetBuffer(k, "_CellStart", cellStart); cs.SetBuffer(k, "_CellFill", cellFill); cs.SetBuffer(k, "_SPos", sPos); cs.SetBuffer(k, "_SVel", sVel); cs.SetBuffer(k, "_CellOf", cellOf); cs.SetBuffer(k, "_BlockSum", blockSum);
			}
			pos = new ComputeBuffer(count, 16); vel = new ComputeBuffer(count, 16); posNext = new ComputeBuffer(count, 16); velNext = new ComputeBuffer(count, 16);
			anim = new ComputeBuffer(count, 16); state = new ComputeBuffer(count, 16); roll = new ComputeBuffer(count, 4);
			groundBuf = new ComputeBuffer(heights.Length, 4); pred = new ComputeBuffer(MaxThreats, 16);
			vis = new ComputeBuffer(count * (MaxLevels + 1), 4);   // the levels' lists, then the list of birds casting their own shadow
			args = new ComputeBuffer(5 * (MaxLevels + 1), 4, ComputeBufferType.IndirectArguments);
			levelMin = new ComputeBuffer(MaxLevels, 4); shown = new ComputeBuffer(count, 64);
			alarm = new ComputeBuffer(128 * 128, 4); alarm.SetData(new uint[128 * 128]); cs.SetBuffer(kStep, "_Alarm", alarm);   // BirdFlock.compute's ALARM squared
			cs.SetBuffer(kFill, "_Order", order); cs.SetBuffer(kStep, "_OrderR", order);
			cs.SetBuffer(kStep, "_CountR", cellCount); cs.SetBuffer(kStep, "_StartR", cellStart); cs.SetBuffer(kStep, "_SPosR", sPos); cs.SetBuffer(kStep, "_SVelR", sVel);
			cs.SetBuffer(kStep, "_Anim", anim); cs.SetBuffer(kStep, "_State", state); cs.SetBuffer(kStep, "_Roll", roll); cs.SetBuffer(kStep, "_Ground", groundBuf); cs.SetBuffer(kStep, "_Pred", pred); cs.SetBuffer(kStep, "_Perch", perchBuf);
			cs.SetBuffer(kCull, "_Shown", shown); cs.SetBuffer(kCull, "_Anim", anim); cs.SetBuffer(kCull, "_Roll", roll); cs.SetBuffer(kCull, "_Vis", vis); cs.SetBuffer(kCull, "_Args", args); cs.SetBuffer(kCull, "_LevelMin", levelMin); cs.SetBuffer(kCull, "_Ground", groundBuf); cs.SetBuffer(kShadeSplat, "_Ground", groundBuf);
			Material = new Material(shader);
			far = FarMesh();
			propsFar.SetBuffer("_Visible", vis); propsFar.SetFloat("_Model", 0);
			for (int k = 0; k < propsModel.Length; k++) { propsModel[k] = new MaterialPropertyBlock(); propsModel[k].SetBuffer("_Visible", vis); propsModel[k].SetFloat("_Model", 1); propsModel[k].SetFloat("_VisBase", k * count); }
			propsShadow.SetBuffer("_Visible", vis); propsShadow.SetFloat("_Model", 1); propsShadow.SetFloat("_VisBase", MaxLevels * count);
			// the home area's ground, then the flock in the air over its home, flying one way, spread over a few body lengths each
			coarse = new Vector4(-HomeRadius * 1.3f, -HomeRadius * 1.3f, 2.6f * HomeRadius / (GridN - 1), GridN);
			for (int k = 0; k < GridN * GridN; k++) SampleNode(k);
			// most flocks are met on the ground (if there is dry, even ground round the home): each bird on its own spot of the patch,
			// as the compute shader spreads them; the patch's ground sampled at once (the birds stand on it)
			bool down = !airborne && rng.NextDouble() < 0.6 && PickLanding();
			if (down) for (int k = GridN * GridN; k < heights.Length; k++) SampleNode(k);
			float spread = body * 3f * Mathf.Pow(count, 1f / 3f);
			float dir = (float)(rng.NextDouble() * 2 * Math.PI);
			var p = new Vector4[count]; var v = new Vector4[count]; var st = new Vector4[count]; var an = new Vector4[count];
			for (int i = 0; i < count; i++)
			{
				Vector3 q = new Vector3((float)rng.NextDouble() - 0.5f, (float)rng.NextDouble() - 0.5f, (float)rng.NextDouble() - 0.5f) * 2 * spread;
				q.z += GroundHeight(q.x, q.y) + (float.IsNaN(startHeight) ? FlyHeight : startHeight);   // startHeight: up in its layer of air
				float own = (float)rng.NextDouble();
				p[i] = new Vector4(q.x, q.y, q.z, 1);
				v[i] = new Vector4(Mathf.Cos(dir) * Cruise, Mathf.Sin(dir) * Cruise, 0, (float)rng.NextDouble());
				st[i] = new Vector4((float)rng.NextDouble(), 0, 1, own);
				an[i] = new Vector4(0, 0, 0, 1);
				if (down)
				{
					Vector2 s = LandAt + Spot(i, count, LandRadius);   // or its branch
					p[i] = perchData[i].w > 0.5f ? new Vector4(perchData[i].x, perchData[i].y, perchData[i].z, 2) : new Vector4(s.x, s.y, GroundHeight(s.x, s.y), 2);
					float a = (float)(rng.NextDouble() * 2 * Math.PI);
					v[i] = new Vector4(Mathf.Cos(a) * 1e-4f, Mathf.Sin(a) * 1e-4f, 0, (float)rng.NextDouble());
					st[i] = new Vector4((float)rng.NextDouble() * 3, -1, 0, own);
					an[i] = new Vector4(2, 2, 0, 1);
				}
			}
			pos.SetData(p); posNext.SetData(p); vel.SetData(v); velNext.SetData(v); state.SetData(st); anim.SetData(an); roll.SetData(new float[count]);
			Now = down ? Mode.Landed : Mode.Flying; ModeLeft = down ? 20 + 60 * (float)rng.NextDouble() : 20 + 30 * (float)rng.NextDouble();
			if (down) { Centre = new Vector3(LandAt.x, LandAt.y, GroundHeight(LandAt.x, LandAt.y)); Grounded = Alive = count; }
			else Centre = new Vector3(0, 0, GroundHeight(0, 0) + (float.IsNaN(startHeight) ? FlyHeight : startHeight));   // left at sea level, a flock over land above 1.4 km was too far off to ever be moved or drawn
		}

		// the home area's ground grid over a new radius round a centre (frame xy), sampled at once (a flock on its way covers kilometres)
		public void Regrid(float radius, Vector2 centre = default(Vector2))
		{
			coarse = new Vector4(centre.x - radius * 1.3f, centre.y - radius * 1.3f, 2.6f * radius / (GridN - 1), GridN);
			for (int k = 0; k < GridN * GridN; k++) SampleNode(k);
		}

		// the near birds as the species' model: its mesh (uv2.x: the vertex's column in vat; submeshes: levels of detail over the same
		// vertices, finest first), the texture of its clips, its colour
		public void UseModel(Mesh mesh, Texture2D vat, Texture colour)
		{
			if (vat.height != 2 * Frames || mesh.vertexCount < vat.width) throw new ArgumentException("BirdFlock.UseModel: the vertex animation texture must be at most " + mesh.vertexCount + " x " + 2 * Frames + ", not " + vat.width + " x " + vat.height);
			model = mesh;
			Material.SetTexture("_VAT", vat);
			if (colour != null) Material.SetTexture("_MainTex", colour);
		}

		// ---- perches in trees ----
		// where on a tree model a bird can stand, in the model's own space (+y up), baked once per model: rays straight down on a grid
		// `spacing` apart against the mesh; the first surface a ray meets that faces up (within 45 degrees) is open from above
		public static Vector3[] BakePerches(Mesh mesh, float spacing)
		{
			var go = new GameObject("KerbinFauna perch bake");
			var col = go.AddComponent<MeshCollider>(); col.sharedMesh = mesh;
			Physics.SyncTransforms();
			var spots = new System.Collections.Generic.List<Vector3>();
			Bounds b = mesh.bounds;
			for (float x = b.min.x; x <= b.max.x; x += spacing)
				for (float z = b.min.z; z <= b.max.z; z += spacing)
					if (col.Raycast(new Ray(new Vector3(x, b.max.y + 1, z), Vector3.down), out RaycastHit hit, b.size.y + 2) && hit.normal.y > 0.7f) spots.Add(hit.point);
			UnityEngine.Object.DestroyImmediate(go);   // gone before any physics step (in game the origin is at the craft)
			return spots.ToArray();
		}

		// a few birds to each tree, as roosting birds spread through a wood: trees' spots (frame xyz, nearest tree first), round robin
		// over the trees, each tree's spots taken from a random start, at least `step` apart on one tree; how many went into `into`
		public static int SpreadPerches(System.Collections.Generic.List<Vector3[]> trees, float step, Vector3[] into, System.Random rng)
		{
			if (trees.Count == 0) return 0;
			int quota = Math.Max(2, (into.Length + trees.Count - 1) / trees.Count);
			var each = new System.Collections.Generic.List<System.Collections.Generic.List<Vector3>>();
			foreach (Vector3[] spots in trees)
			{
				var mine = new System.Collections.Generic.List<Vector3>();
				int start = spots.Length > 0 ? rng.Next(spots.Length) : 0;
				for (int k = 0; k < spots.Length && mine.Count < quota; k++)
				{
					Vector3 q = spots[(int)((start + (long)k * 7919) % spots.Length)];   // a stride through the spots: spread over the crown, not one branch
					bool room = true;
					foreach (Vector3 o in mine) if ((o - q).magnitude < step) { room = false; break; }
					if (room) mine.Add(q);
				}
				each.Add(mine);
			}
			int n = 0;
			for (int k = 0; k < quota && n < into.Length; k++)
				foreach (var mine in each) if (k < mine.Count && n < into.Length) into[n++] = mine[k];
			return n;
		}

		// ---- the ground ----
		public float GroundHeight(float x, float y)
		{
			Vector2 u = new Vector2((x - fine.x) / fine.z, (y - fine.y) / fine.z);
			if (fine.w > 1 && u.x >= 0 && u.y >= 0 && u.x <= fine.w - 1 && u.y <= fine.w - 1) return Grid(x, y, fine, GridN * GridN);
			return Grid(x, y, coarse, 0);
		}
		float Grid(float x, float y, Vector4 g, int b)   // bilinear between the nodes, as the compute shader's GridAt
		{
			float ux = Mathf.Clamp((x - g.x) / g.z, 0, g.w - 1.001f), uy = Mathf.Clamp((y - g.y) / g.z, 0, g.w - 1.001f);
			int cx = (int)ux, cy = (int)uy, k = b + cy * GridN + cx;
			float fx = ux - cx, fy = uy - cy;
			return Mathf.Lerp(Mathf.Lerp(heights[k], heights[k + 1], fx), Mathf.Lerp(heights[k + GridN], heights[k + GridN + 1], fx), fy);
		}
		void SampleNode(int k)   // node k of both grids (coarse first)
		{
			bool isFine = k >= GridN * GridN;
			Vector4 g = isFine ? fine : coarse;
			if (isFine && g.w < 1) return;
			int j = k % (GridN * GridN);
			bool d = ground(g.x + (j % GridN) * g.z, g.y + (j / GridN) * g.z, out float z);
			heights[k] = z;
			if (!isFine) dry[j] = d;
		}

		// where to land: trees near the flock (then round its home) if there are any, a branch for each bird that finds one;
		// else a patch of dry, fairly even ground within reach of where the flock is (tries spots round the flock, then round its home)
		bool PickLanding()
		{
			float r = LandRadius = Body * 2.5f * Mathf.Sqrt(Count / Mathf.PI) * 1.3f;
			if (PickPerches(r)) return true;
			for (int t = 0; t < 40; t++)
			{
				Vector2 c = t < 20 ? new Vector2(Centre.x, Centre.y) : Vector2.zero;
				float a = (float)(rng.NextDouble() * 2 * Math.PI), d = (float)rng.NextDouble() * (t < 20 ? 80f : HomeRadius);
				Vector2 s = c + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * d;
				if (s.magnitude > HomeRadius) continue;
				bool ok = true; float lo = float.MaxValue, hi = float.MinValue;
				for (int k = 0; k < GridN * GridN && ok; k++)
				{
					Vector2 n = new Vector2(coarse.x + (k % GridN) * coarse.z, coarse.y + (k / GridN) * coarse.z);
					if ((n - s).magnitude > r + coarse.z) continue;
					ok = dry[k]; lo = Mathf.Min(lo, heights[k]); hi = Mathf.Max(hi, heights[k]);
				}
				for (int q = 0; q < 8 && ok; q++)   // and between the nodes, at the patch's rim
				{
					Vector2 e = s + new Vector2(Mathf.Cos(q * 0.785f), Mathf.Sin(q * 0.785f)) * r;
					ok = ground(e.x, e.y, out float z); lo = Mathf.Min(lo, z); hi = Mathf.Max(hi, z);
				}
				if (!ok || hi - lo > Mathf.Max(r, 2f)) continue;   // steeper than about 1 in 2 over the patch: not there
				for (int i = 0; i < threatCount && ok; i++) ok = new Vector2(threats[i].x - s.x, threats[i].y - s.y).magnitude > threats[i].w + r + 15;   // nor next to what scares it
				if (!ok) continue;
				Patch(s);
				return true;
			}
			return false;
		}
		void Patch(Vector2 s)   // the landing patch: its centre, and its own finer height grid
		{
			LandAt = s;
			float ext = LandRadius + 4;
			fine = new Vector4(s.x - ext, s.y - ext, 2 * ext / (GridN - 1), GridN);
			for (int k = 0; k < GridN * GridN; k++) heights[GridN * GridN + k] = Grid(fine.x + (k % GridN) * fine.z, fine.y + (k / GridN) * fine.z, coarse, 0);   // until sampled
			cursor = GridN * GridN;   // the patch's own nodes next
		}
		// branches to sit on, none near what scares the flock; the birds without one land on the ground round the trees
		bool PickPerches(float r)
		{
			int n = 0;
			if (perches != null)
				foreach (float reach in new[] { 80f, 200f, 500f })   // birds fly that far to a wood; a big flock looks further until a quarter of it has a branch
				{
					n = Filter(perches(new Vector2(Centre.x, Centre.y), reach, perchFound));
					if (n >= Mathf.Min(Count, 3) && n >= Count / 4) break;
				}
			if (n < Mathf.Min(Count, 3)) n = 0;
			// the first Count spots to the birds (bird i on spot i), the rest free for hops
			spare.Clear(); for (int k = Count; k < n; k++) spare.Add(k);
			n = Mathf.Min(n, Count);
			Perched = n;
			for (int i = 0; i < n; i++) held[i] = i;
			Vector2 mid = Vector2.zero;
			for (int i = 0; i < Count; i++)
			{
				perchData[i] = i < n ? new Vector4(perchFound[i].x, perchFound[i].y, perchFound[i].z, 1) : Vector4.zero;
				if (i < n) mid += new Vector2(perchFound[i].x, perchFound[i].y) / n;
			}
			perchBuf.SetData(perchData);
			if (n == 0) return false;
			float far = 0;
			for (int i = 0; i < n; i++) far = Mathf.Max(far, (new Vector2(perchFound[i].x, perchFound[i].y) - mid).magnitude);
			LandRadius = Mathf.Max(r, far);
			Patch(mid);
			return true;
		}
		int Filter(int found)   // drops the perches near a threat, keeping the order
		{
			int kept = 0;
			for (int i = 0; i < found; i++)
			{
				bool ok = true;
				for (int t = 0; t < threatCount && ok; t++) ok = new Vector2(threats[t].x - perchFound[i].x, threats[t].y - perchFound[i].y).magnitude > threats[t].w + 15;
				if (ok) perchFound[kept++] = perchFound[i];
			}
			return kept;
		}

		// something it heard or was warned of (the herd's logic bolted): up, if it isn't already
		public void ScareUp() { if (Now != Mode.Flying) { flushed = false; Now = Mode.Flying; ModeLeft = 25 + 35 * (float)rng.NextDouble(); } }

		// ---- stepping ----
		// once a frame: the flock's mode, a few ground nodes, then steps at SimHz (at most 3 a frame; a longer frame is dropped).
		// threats: xyz and how far each scares (w). One near the patch while the flock is down (or coming down) sends it all up.
		public void Advance(float frameDt, Vector4[] threats, int threatCount)
		{
			ModeLeft -= frameDt;
			int n = Mathf.Min(threatCount, MaxThreats);
			this.threats = threats; this.threatCount = n;
			// coming down near a threat: up again. Down, the birds in its reach go up on their own and the alarm runs through the rest
			// (BirdFlock.compute); once half are up, the flock is flushed
			bool scared = Now == Mode.Landed && Alive > 0 && Alive - Grounded > 0.5f * Alive;
			for (int i = 0; i < n && Now == Mode.Landing; i++)
				if (new Vector2(threats[i].x - LandAt.x, threats[i].y - LandAt.y).magnitude < threats[i].w + LandRadius + 10) scared = true;
			bool late = Now == Mode.Landing && ModeLeft <= -30;   // 30 s coming down: most down, it has landed (the last ones follow); else up again
			if (scared || (Now == Mode.Landed && ModeLeft <= 0) || (late && Grounded < 0.5f * Alive))
			{
				if (Application.isPlaying) Debug.Log("[KerbinFauna] flock of " + Count + ": " + Now + " -> Flying (" + (scared ? "scared" : Now == Mode.Landed ? "time to go" : "no room to land") + ", " + Grounded + " of " + Alive + " down)");
				flushed = scared; Now = Mode.Flying; ModeLeft = 25 + 35 * (float)rng.NextDouble();
			}
			else if (Now == Mode.Flying && ModeLeft <= 0) { if (Lands && PickLanding()) { Now = Mode.Landing; ModeLeft = 0; } else ModeLeft = 10; }
			else if (Now == Mode.Landing && Alive > 0 && (Grounded >= 0.9f * Alive || late)) { Now = Mode.Landed; ModeLeft = 30 + 60 * (float)rng.NextDouble(); }
			Hop(frameDt);
			int total = fine.w > 1 ? heights.Length : GridN * GridN;
			for (int s = 0; s < GroundSamplesPerFrame; s++) { SampleNode(cursor % total); cursor = (cursor + 1) % total; }
			groundBuf.SetData(heights);
			for (int i = 0; i < n; i++) predScratch[i] = threats[i];
			pred.SetData(predScratch);
			float h = 1f / SimHz;
			ahead += frameDt; since = frameDt;
			for (int k = 0; k < 3 && ahead >= h; k++) { Step(h, n); ahead -= h; }
			if (ahead >= h) ahead = 0;
		}

		// perched birds moving: a bird given a free branch 3 to 40 m off (another tree, not across the wood) flies there (BirdFlock.compute),
		// its old one freed. Only while the flock sits.
		void Hop(float dt)
		{
			if (Now != Mode.Landed || Perched == 0 || spare.Count == 0) return;
			for (hopsDue += dt * Perched / HopEvery; hopsDue >= 1; hopsDue--)
			{
				int i = rng.Next(Perched), s = rng.Next(spare.Count);
				Vector3 to = perchFound[spare[s]];
				float d = (to - (Vector3)perchData[i]).magnitude;
				if (d < 3 || d > 40) continue;
				int was = held[i]; held[i] = spare[s]; spare[s] = was;
				perchData[i] = new Vector4(to.x, to.y, to.z, 1);
				perchBuf.SetData(perchData, i, i, 1);
				Hops++;
			}
		}

		void Step(float dt, int threats)
		{
			time += dt;
			cs.SetInt("_Count", Count); cs.SetInt("_PredCount", threats);
			cs.SetFloat("_Dt", dt); cs.SetFloat("_Time", time); cs.SetFloat("_Body", Body);
			cs.SetFloat("_Cruise", Cruise); cs.SetFloat("_MinSpeed", MinSpeed); cs.SetFloat("_MaxSpeed", MaxSpeed); cs.SetFloat("_Accel", Accel); cs.SetFloat("_Climb", Climb);
			cs.SetFloat("_FlyHeight", FlyHeight); cs.SetFloat("_Canopy", Canopy); cs.SetFloat("_Depth", float.IsNaN(Depth) ? 0.5f * FlyHeight : Depth);
			cs.SetFloat("_HomeRadius", Travel != Vector2.zero ? 1e9f : HomeRadius); cs.SetFloat("_Wingbeat", Wingbeat);   // on its way: no home to stay round
			// a big flock: each bird looks among its near neighbours for its 7 nearest (1.5 spacings: the 8 grid cells round it hold
			// about the 32 it looks at), and only one outside the swarm's own size (its birds side by side in one layer) is pulled back
			float sight = Count <= 512 ? Sight : Mathf.Min(Sight, 1.5f * Spacing);
			cs.SetFloat("_Sight", sight); cs.SetFloat("_Spacing", Spacing); cs.SetFloat("_Reach", Mathf.Max(sight, Spacing * Mathf.Sqrt(Count / Mathf.PI))); cs.SetFloat("_WalkSpeed", WalkSpeed);
			cs.SetFloat("_Sep", Sep); cs.SetFloat("_Align", Align); cs.SetFloat("_Coh", Coh);
			cs.SetInt("_StepN", (int)++stepN); cs.SetFloat("_AlarmCell", 5f); cs.SetFloat("_Lead", flushed ? 0 : 0.06f);
			cs.SetFloat("_Mode", Now == Mode.Flying ? 0 : 1);
			cs.SetVector("_LandAt", new Vector4(LandAt.x, LandAt.y, LandRadius, 0));
			Vector2 goal = Travel != Vector2.zero ? new Vector2(Centre.x, Centre.y) + Travel.normalized * 1000f   // on its way: always ahead
				: new Vector2(Mathf.Cos(time * 0.031f) * HomeRadius * 0.55f, Mathf.Sin(time * 0.047f) * HomeRadius * 0.55f);   // a slow loop round the home
			cs.SetVector("_Goal", goal);
			cs.SetVector("_Flock", new Vector4(Centre.x, Centre.y, 0, 0));
			cs.SetVector("_Coarse", coarse); cs.SetVector("_Fine", fine); cs.SetVector("_ClipSecs", ClipSeconds);
			sinceSummary += dt;
			if (summaryPending && Time.realtimeSinceStartup - requestedAt > 2f) summaryPending = false;   // an answer that never came
			if (sinceSummary >= SummaryEvery && !summaryPending)
			{
				sinceSummary = 0; summaryPending = true; requestedAt = Time.realtimeSinceStartup;
				Vector3 around = SummaryOnGpu();
				// the first few hundred birds and the sums back, not every bird (the callbacks come in order, on the main thread, into the
				// same arrays every time: no garbage)
				int n = TrackAll ? Count : Mathf.Min(Count, Tracked);
				if (posCache == null || posCache.Length != n) { posCache = new Vector4[n]; velCache = new Vector4[n]; }
				// an answer asked for before TrackAll changed has the old length: dropped
				AsyncGPUReadback.Request(vel, n * 16, 0, r => { if (!r.hasError && r.GetData<Vector4>().Length == velCache.Length) r.GetData<Vector4>().CopyTo(velCache); });
				AsyncGPUReadback.Request(pos, n * 16, 0, r => { if (!r.hasError && r.GetData<Vector4>().Length == posCache.Length) { r.GetData<Vector4>().CopyTo(posCache); Last = posCache; LastVel = velCache; LastTime = Time.time; } });
				AsyncGPUReadback.Request(partial, r => { partialOk = !r.hasError; if (partialOk) r.GetData<Vector4>().CopyTo(partialData); });
				AsyncGPUReadback.Request(hist, r => { summaryPending = false; if (partialOk && !r.hasError) { r.GetData<uint>().CopyTo(histData); Fold(around); } });
			}
			// the grid of where the birds are now, then the step
			cs.SetInt("_Cells", cells); cs.SetInt("_MaxSeen", Count <= 512 ? Count : 32);   // a small flock heeds all in sight (as before the grid)
			cs.SetInt("_Topo", Count <= 512 ? 0 : 1);   // a swarm flies with its nearest few
			cs.Dispatch(kClear, cells / 64, 1, 1);
			cs.SetBuffer(kBin, "_PosR", pos); cs.Dispatch(kBin, (Count + 63) / 64, 1, 1);
			cs.Dispatch(kScan, cells / 1024, 1, 1);
			if (cells > 1024) { cs.Dispatch(kScanTops, 1, 1, 1); cs.Dispatch(kScanAdd, cells / 1024, 1, 1); }   // one block: its own starts are final
			cs.SetBuffer(kFill, "_PosR", pos); cs.SetBuffer(kFill, "_VelR", vel); cs.SetBuffer(kFill, "_PosNext", posNext); cs.SetBuffer(kFill, "_VelNext", velNext); cs.Dispatch(kFill, (Count + 63) / 64, 1, 1);
			cs.SetBuffer(kStep, "_PosR", pos); cs.SetBuffer(kStep, "_VelR", vel); cs.SetBuffer(kStep, "_PosNext", posNext); cs.SetBuffer(kStep, "_VelNext", velNext);
			cs.Dispatch(kStep, (Count + 63) / 64, 1, 1);
			ComputeBuffer t = pos; pos = posNext; posNext = t;
			t = vel; vel = velNext; velNext = t;
		}

		// ---- the summary, twice a second: its centre, how many alive and down, how wide it flies (BirdFlock.compute's Summary) ----
		float sinceSummary, requestedAt; bool summaryPending, partialOk;
		public float SummaryEvery = 0.5f;
		// shortcut: only the first Tracked birds come back, so a herd of more logic animals keeps its own for the rest; raise it if one ever has
		const int Tracked = 512;
		public bool TrackAll;   // every bird back (a fast craft near: bird strikes), not only the first Tracked
		Vector4[] posCache, velCache;
		public Vector4[] Last { get; private set; }   // the first Tracked birds' positions (w: 0 dead, 1 flying, 2 on the ground) at the last readback
		public Vector4[] LastVel { get; private set; }
		public float LastTime { get; private set; }
		const int Bins = 64;
		readonly ComputeBuffer partial, hist;
		readonly Vector4[] partialData;
		readonly uint[] histData = new uint[Bins], histZero = new uint[Bins];
		float binW;       // the width histogram's step (m): a fortieth of the last width, so the 90 % mark falls inside its 64 bins
		Vector3 drift;    // how fast the centre moved between the last two summaries (m/s)
		public float Width { get; private set; }   // the radius across the ground round the centre holding 90 % of the flying birds (m)

		// where bird i of a flock lands in the patch (BirdFlock.compute): loose clumps of nine
		public static Vector2 Spot(int i, int count, float radius)
		{
			int clump = i / 9;
			float ca = clump * 2.3999632f, cr = radius * Mathf.Sqrt((clump + 0.5f) / ((count + 8) / 9)), sa = (i % 9) * 2.3999632f + clump;
			float sr = radius * Mathf.Sqrt((i % 9 + 0.5f) / count) * Mathf.Lerp(0.5f, 0.9f, Mathf.Repeat(clump * 0.7548777f, 1f));
			return cr * new Vector2(Mathf.Cos(ca), Mathf.Sin(ca)) + sr * new Vector2(Mathf.Cos(sa), Mathf.Sin(sa));
		}

		Vector3 SummaryOnGpu()   // the sums are offsets from where the centre should be now: floats summed far from the origin lose their metres
		{
			Vector3 around = Centre + drift * SummaryEvery;
			hist.SetData(histZero);
			cs.SetInt("_Count", Count); cs.SetBuffer(kSummary, "_Pos", pos); cs.SetVector("_Flock3", around); cs.SetFloat("_BinW", binW);
			cs.Dispatch(kSummary, partialData.Length / 2, 1, 1);
			return around;
		}
		void Fold(Vector3 around)   // the groups' sums added up (in doubles: 65536 birds), the width from the histogram
		{
			double x = 0, y = 0, z = 0, alive = 0, down = 0;
			for (int g = 0; g < partialData.Length; g += 2) { Vector4 a = partialData[g]; x += a.x; y += a.y; z += a.z; alive += a.w; down += partialData[g + 1].x; }
			Alive = (int)alive; Grounded = (int)down;
			Vector3 was = Centre;
			if (alive > 0) Centre = around + new Vector3((float)(x / alive), (float)(y / alive), (float)(z / alive));
			drift = Vector3.ClampMagnitude((Centre - was) / SummaryEvery, 2 * MaxSpeed);   // a new flock's first summary jumps from its spawn point
			// round `around`, not the new centre: off by the centre's error in drift (a few metres on a width of tens to hundreds)
			long fly = 0, acc = 0;
			foreach (uint c in histData) fly += c;
			float r90 = 0;
			for (int k = 0; k < Bins && fly > 0; k++)
			{
				if (acc + histData[k] >= (fly * 9 + 9) / 10) { r90 = binW * (k + ((fly * 9 + 9) / 10 - acc) / (float)histData[k]); break; }
				acc += histData[k];
			}
			if (fly > 0) binW = Mathf.Max(r90 / 40, 0.25f);   // past the last bin (a flock spreading out): too small this time, the next right
			Width = r90;
			// how deep it flies: a third of its width, at least half its cruise height
			Depth = Mathf.Max(2 * r90 / 2.8f, 0.5f * FlyHeight);
			if (CanopyAt != null && (sinceCanopy += SummaryEvery) >= 5) { sinceCanopy = 0; Canopy = CanopyAt(Centre, HomeRadius); }
		}
		// the same at once, waiting for the GPU (tests: the async readback does not come back in batch mode)
		public void SummariseNow() { Vector3 around = SummaryOnGpu(); partial.GetData(partialData); hist.GetData(histData); Fold(around); }

		public void Kill(int i) { if (i < Count) pos.SetData(new[] { new Vector4(0, 0, -1e6f, 0) }, 0, i, 1); }

		// ---- drawing ----
		// once a frame per camera. toWorld: the flock frame to world (rebuilt each frame by the caller: the floating origin moves).
		Matrix4x4 drawn, drawnWas; int drawnFrame = -9; float since;   // the flock frame of this picture and the last; s between them

		// the birds of this frame's Draw into the camera's motion texture (FaunaWorld.Motion.cs, which sets the target)
		public bool Moving => drawnFrame == Time.frameCount && levels > 0;
		public void Motion(CommandBuffer to)
		{
			int pass = Material.FindPass("KFMOTION"); if (pass < 0) return;
			Material.SetMatrix("_ToWorldWas", drawnWas); Material.SetFloat("_Since", since);
			for (int k = 0; k < levels; k++) to.DrawMeshInstancedIndirect(k == levels - 1 ? far : model, k == levels - 1 ? 0 : k, Material, pass, args, k * 20, k == levels - 1 ? propsFar : propsModel[k]);
		}

		public bool TestHidden;   // tests: flown on, not drawn
		public void Draw(Matrix4x4 toWorld, Camera camera, float maxDistance, int layer)
		{
			if (camera == null || TestHidden) return;
			if (drawnFrame != Time.frameCount) { drawnWas = drawnFrame == Time.frameCount - 1 ? drawn : toWorld; drawn = toWorld; drawnFrame = Time.frameCount; }
			GeometryUtility.CalculateFrustumPlanes(camera, planes);
			for (int k = 0; k < 6; k++) planeVecs[k] = new Vector4(planes[k].normal.x, planes[k].normal.y, planes[k].normal.z, planes[k].distance);
			float pixel = camera.fieldOfView * Mathf.Deg2Rad / Mathf.Max(camera.pixelHeight, 1);
			levels = 0;
			int lods = model != null ? Mathf.Min(model.subMeshCount, ModelPixels.Length, propsModel.Length) : 0;
			for (int k = 0; k <= lods; k++)
			{
				Mesh m = k < lods ? model : far; int sub = k < lods ? k : 0;
				argsData[5 * k] = m.GetIndexCount(sub); argsData[5 * k + 1] = 0; argsData[5 * k + 2] = m.GetIndexStart(sub); argsData[5 * k + 3] = m.GetBaseVertex(sub);
				levelMinData[k] = (k == lods ? MinPixels : k == lods - 1 ? ModelPixels[ModelPixels.Length - 1] : ModelPixels[k]) * pixel;
				levels++;
			}
			propsFar.SetFloat("_VisBase", (levels - 1) * Count);
			// the sharp shadows: the model birds low enough for one (BirdFlock.compute's Low), from the first small level
			int shadowSlot = lods > 0 ? MaxLevels : 0, shadowSub = 0; while (shadowSub < lods - 1 && model.GetIndexCount(shadowSub) >= 3 * Logic.SwarmLevels.Small) shadowSub++;
			if (shadowSlot > 0) { argsData[5 * shadowSlot] = model.GetIndexCount(shadowSub); argsData[5 * shadowSlot + 1] = 0; argsData[5 * shadowSlot + 2] = model.GetIndexStart(shadowSub); argsData[5 * shadowSlot + 3] = model.GetBaseVertex(shadowSub); }
			args.SetData(argsData); levelMin.SetData(levelMinData);
			cs.SetInt("_Levels", levels); cs.SetInt("_ShadowSlot", shadowSlot); cs.SetInt("_Count", Count); cs.SetFloat("_Body", Body);
			cs.SetFloat("_Umbra", Umbra); cs.SetVector("_Coarse", coarse); cs.SetVector("_Fine", fine);
			cs.SetBuffer(kCull, "_Pos", pos); cs.SetBuffer(kCull, "_Vel", vel);
			cs.SetMatrix("_ToWorld", toWorld); cs.SetVectorArray("_Planes", planeVecs);
			cs.SetVector("_CamPos", camera.transform.position); cs.SetFloat("_Snap", 14 * pixel); cs.SetFloat("_MaxDist", maxDistance); cs.SetFloat("_Ahead", ahead);
			cs.Dispatch(kCull, (Count + 63) / 64, 1, 1);
			Material.SetBuffer("_Pos", pos); Material.SetBuffer("_Vel", vel); Material.SetBuffer("_Anim", anim); Material.SetBuffer("_Shown", shown);
			Material.SetMatrix("_ToWorld", toWorld);
			float r = HomeRadius * 1.6f + FlyHeight * 2;
			var bounds = new Bounds(toWorld.MultiplyPoint3x4(new Vector3(Centre.x, Centre.y, Centre.z)), Vector3.one * (2 * r));
			for (int k = 0; k < levels; k++)
			{
				bool isFar = k == levels - 1;
				Graphics.DrawMeshInstancedIndirect(isFar ? far : model, isFar ? 0 : k, Material, bounds, args, k * 20, isFar ? propsFar : propsModel[k],
					ShadowCastingMode.Off, false, layer, camera);   // receives none: a bird smaller than a shadow-map texel lies in its own shadow (black in game)
			}
			if (shadowSlot > 0 && SharpShadows) Graphics.DrawMeshInstancedIndirect(model, shadowSub, Material, bounds, args, shadowSlot * 20, propsShadow, ShadowCastingMode.ShadowsOnly, false, layer, camera);
			if (Time.frameCount != shadedFrame || !Application.isPlaying) { shadedFrame = Time.frameCount; Shade(toWorld); }   // once a frame, not per camera (tests draw many in one)
		}

		// ---- the swarm's soft shadow ----
		// The sun is a disc (Kerbol from Kerbin: 2.2 degrees), so a bird's sharp shadow ends Umbra metres behind it; a bird higher over
		// the ground only dims a blurred patch, and a flock's patches add up to a shadow of its shape: dense knots dark, thin parts faint.
		// Set by the caller each frame: the sun's direction in the flock frame (towards the sun; zero: none) and its angular size (rad).
		public Vector3 SunDir;
		public float SunSize = 0.0385f, ShadowStrength = 0.8f;   // how much of the light is the sun's own (KSP's shadows are dark)
		public static Shader ShadowShader;   // BirdShadow.shader: the projector's (null: no soft shadow)
		public static bool SharpShadows = true, SoftShadows = true;   // settings: each bird's own shadow near the ground; the swarm's soft one
		public float Umbra => 1.8f * Body / SunSize;   // a wingspan (about 1.8 body lengths) over the sun's angle
		const int ShadeN = 128;
		ComputeBuffer shadeN, shadeTmp; RenderTexture shadeTex; GameObject shadeGo; Projector projector; Material shadeMat;
		int shadedFrame = -1;
		public Projector ShadowProjector => projector;   // tests

		void Shade(Matrix4x4 toWorld)
		{
			Vector3 sun = SunDir.normalized;
			bool on = SoftShadows && ShadowShader != null && sun.z > 0.09f && Alive > Grounded;   // the sun at least 5 degrees up, birds in the air
			if (!on) { if (shadeGo != null) shadeGo.SetActive(false); return; }
			if (shadeGo == null)
			{
				shadeN = new ComputeBuffer(ShadeN * ShadeN, 4); shadeTmp = new ComputeBuffer(ShadeN * ShadeN, 4);
				shadeTex = new RenderTexture(ShadeN, ShadeN, 0, RenderTextureFormat.RFloat) { enableRandomWrite = true }; shadeTex.Create();
				cs.SetBuffer(kShadeClear, "_ShadeN", shadeN); cs.SetBuffer(kShadeSplat, "_ShadeN", shadeN); cs.SetBuffer(kShadeBlurX, "_ShadeN", shadeN);
				cs.SetBuffer(kShadeBlurX, "_ShadeTmp", shadeTmp); cs.SetBuffer(kShadeBlurY, "_ShadeTmp", shadeTmp); cs.SetTexture(kShadeBlurY, "_Shade", shadeTex);
				shadeMat = new Material(ShadowShader); shadeMat.SetTexture("_Shade", shadeTex);
				shadeGo = new GameObject("KerbinFauna flock shadow");
				projector = shadeGo.AddComponent<Projector>();
				projector.orthographic = true; projector.aspectRatio = 1; projector.nearClipPlane = 0.1f; projector.material = shadeMat;
				projector.ignoreLayers = ~((1 << 0) | (1 << 15));   // the ground (KSP's local scenery) and craft
			}
			shadeGo.SetActive(true);
			// the grid square to the sunlight round the centre, as wide as the flock's shadow and its blur
			float above = Mathf.Max(Centre.z - GroundHeight(Centre.x, Centre.y), 1f), down = above / sun.z;   // how far the light runs from the flock to the ground
			float blur = SunSize * down / 4;   // a disc of the sun's size through `down` metres, as a gaussian's sigma (m)
			float half = 1.6f * Width + Depth + 3 * blur + 2 * Body;
			Vector3 sunW = toWorld.MultiplyVector(sun).normalized;
			Transform t = shadeGo.transform;
			t.position = toWorld.MultiplyPoint3x4(Centre) + sunW * (Depth + 5);   // just over the flock: what is between it and the sun gets none
			t.rotation = Quaternion.LookRotation(-sunW, Mathf.Abs(sunW.y) < 0.99f ? Vector3.up : Vector3.forward);
			projector.orthographicSize = half;
			projector.farClipPlane = Depth + 5 + down + 300;   // past the ground under it, valleys too
			Matrix4x4 toLocal = toWorld.inverse;
			float cell = 2 * half / ShadeN;
			cs.SetInt("_Count", Count); cs.SetFloat("_Umbra", Umbra); cs.SetVector("_Coarse", coarse); cs.SetVector("_Fine", fine);
			cs.SetVector("_ShadeC", Centre); cs.SetVector("_ShadeR", toLocal.MultiplyVector(t.right)); cs.SetVector("_ShadeU", toLocal.MultiplyVector(t.up));
			cs.SetFloat("_ShadeCell", cell); cs.SetFloat("_ShadeArea", 0.9f * Body * Body); cs.SetFloat("_ShadeSigma", Mathf.Max(blur / cell, 0.5f));
			cs.SetBuffer(kShadeSplat, "_Pos", pos);
			cs.Dispatch(kShadeClear, ShadeN * ShadeN / 64, 1, 1);
			cs.Dispatch(kShadeSplat, (Count + 63) / 64, 1, 1);
			cs.Dispatch(kShadeBlurX, ShadeN * ShadeN / 64, 1, 1);
			cs.Dispatch(kShadeBlurY, ShadeN * ShadeN / 64, 1, 1);
			shadeMat.SetFloat("_Strength", ShadowStrength); shadeMat.SetVector("_SunW", sunW);
			shadeMat.SetVector("_ShadeO", t.position); shadeMat.SetFloat("_Near", Depth + 5); shadeMat.SetFloat("_Far", projector.farClipPlane);
		}

		// how many birds the last Draw drew: model, far (waits for the GPU: tests only)
		public int[] DrawnNow() { var a = new uint[5 * MaxLevels]; args.GetData(a); var n = new int[levels]; for (int k = 0; k < levels; k++) n[k] = (int)a[5 * k + 1]; return n; }
		public int ShadowCastersNow() { var a = new uint[5 * (MaxLevels + 1)]; args.GetData(a); return (int)a[5 * MaxLevels + 1]; }
		public void Place(Vector4[] p) { pos.SetData(p); }   // tests: birds put where a check wants them
		public Vector4[] ReadNow() { var a = new Vector4[Count]; pos.GetData(a); return a; }
		public Vector4[] ReadVelNow() { var a = new Vector4[Count]; vel.GetData(a); return a; }
		public Vector4[] ReadAnimNow() { var a = new Vector4[Count]; anim.GetData(a); return a; }

		public void Dispose()
		{
			foreach (ComputeBuffer b in new[] { pos, vel, posNext, velNext, anim, state, roll, groundBuf, pred, alarm, perchBuf, cellCount, cellStart, cellFill, sPos, sVel, cellOf, blockSum, order, vis, args, levelMin, shown, partial, hist, shadeN, shadeTmp }) b?.Release();
			Gone(far); Gone(Material); Gone(cs);
			if (shadeGo != null) { Gone(shadeGo); Gone(shadeMat); shadeTex.Release(); Gone(shadeTex); }
		}
		static void Gone(UnityEngine.Object o) { if (Application.isPlaying) UnityEngine.Object.Destroy(o); else UnityEngine.Object.DestroyImmediate(o); }

		// the far bird, length 1, nose at +x (x forward, y left, z up): a body line and two wings; uv.x 1 on the wing tips (they beat)
		static Mesh FarMesh()
		{
			var v = new[] { new Vector3(0.5f, 0, 0.1f), new Vector3(-0.5f, 0, 0.1f), new Vector3(-0.05f, 0.95f, 0.1f), new Vector3(-0.05f, -0.95f, 0.1f), new Vector3(0.15f, 0, 0.12f), new Vector3(0.05f, 0.08f, 0.1f), new Vector3(0.05f, -0.08f, 0.1f) };
			var uv = new[] { Vector2.zero, Vector2.zero, Vector2.right, Vector2.right, Vector2.zero, Vector2.zero, Vector2.zero };
			var m = new Mesh { vertices = v, uv = uv, normals = new[] { Vector3.forward, Vector3.forward, Vector3.forward, Vector3.forward, Vector3.forward, Vector3.forward, Vector3.forward }, triangles = new[] { 4, 2, 1, 4, 1, 3, 0, 5, 6 } };
			m.bounds = new Bounds(Vector3.zero, Vector3.one * 2);
			return m;
		}
	}
}
