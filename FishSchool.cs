using System;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Rendering;

namespace KerbinFauna
{
	// A school of thousands of fish simulated on the GPU (Shaders/FishSchool.compute) and drawn with DrawMeshInstancedIndirect
	// (FishSchool.shader): each frame a cull pass picks the fish a camera can see (view, distance, size on screen), near ones get the
	// full fish (26 triangles), far ones a 4-triangle one; the tail wave is done in the vertex shader. Frame: x east, y north, z up (negative under water), metres
	// from the school's home point. Unity only (no KSP), so work/kk/unity's KFFishRig tests the same file offline.
	public sealed class FishSchool : IDisposable
	{
		public readonly int Count;
		public float Cruise = 0.8f, Burst = 4f, Accel = 6f, TurnRate = 4f, Depth = 6f, DepthRange = 3f, HomeRadius = 60f;
		public float Sep = 1.2f, Align = 2.2f, Coh = 1f, Wave = 0.12f, Sight = 6f;   // Sight: how far a fish sees its neighbours, body lengths
		public Vector3 Centre, Heading;   // the school's centre and mean heading (unit), from the last readback
		public readonly float Body, Radius;   // fish length; radius of the school packed at about a body length apart (m)

		readonly ComputeShader cs;
		readonly int kClear, kCount, kScanBlocks, kScanSums, kAddSums, kScatter, kStep, kCull;
		ComputeBuffer pos, vel, posNext, velNext;
		readonly ComputeBuffer cellCount, cellStart, blockSum, hashOf, rank, sortPos, sortVel, pred, order;
		readonly uint table;
		readonly Mesh mesh, meshFar; Mesh[] models = new Mesh[0];
		public readonly Material Material;
		// the drawn levels, finest first (the species' model levels, then the 26- and 4-triangle fish): the cull pass puts each fish in the
		// first level it is big enough on screen for; level k's fish fill vis from k * Count on, its draw arguments args[5k..5k+4]
		const int MaxLevels = 12;
		readonly ComputeBuffer vis, args, levelMin;
		readonly uint[] argsData = new uint[5 * MaxLevels];
		readonly float[] levelMinData = new float[MaxLevels];
		readonly Mesh[] levelMesh = new Mesh[MaxLevels];
		readonly MaterialPropertyBlock[] levelProps = new MaterialPropertyBlock[MaxLevels];
		MaterialPropertyBlock[] modelProps = new MaterialPropertyBlock[0];
		readonly MaterialPropertyBlock propsNear = new MaterialPropertyBlock(), propsFar = new MaterialPropertyBlock();
		int levels;
		readonly Plane[] planes = new Plane[6];
		readonly Vector4[] planeVecs = new Vector4[6];
		public float MinPixels = 1f, LodPixels = 16f;   // fish shorter than this on screen: not drawn / drawn as the 4-triangle fish
		public float[] ModelPixels = new float[0];   // UseModel: model level k for fish at least this long on screen (px), finest first
		readonly Vector4[] predScratch = new Vector4[2 * MaxPredators];   // per predator: position + scare radius, then its velocity
		const int MaxPredators = 16;
		float time, ahead;
		const int FineFrom = 8000;   // fish: from here on the grid's cells are half the sight wide (StepFine; rig 2026-12-15: 1.1 -> 0.8 ms a step at 20000, 50 % slower at 3000)
		public const float Spacing = 1.5f;   // body lengths each fish keeps from the next
		public float SimHz = 25;   // Advance steps the school this often; the shader moves each fish along its velocity in between

		public FishSchool(ComputeShader compute, Shader shader, int count, float body, int seed)
		{
			Count = count; Body = body;
			cs = UnityEngine.Object.Instantiate(compute);   // a copy of its own: buffers bound to a shared one would be the last school's
			kClear = cs.FindKernel("Clear"); kCount = cs.FindKernel("Count"); kScanBlocks = cs.FindKernel("ScanBlocks"); kScanSums = cs.FindKernel("ScanSums");
			kAddSums = cs.FindKernel("AddSums"); kScatter = cs.FindKernel("Scatter"); kStep = cs.FindKernel(count >= FineFrom ? "StepFine" : "Step"); kCull = cs.FindKernel("Cull");
			pos = new ComputeBuffer(count, 16); vel = new ComputeBuffer(count, 16);
			posNext = new ComputeBuffer(count, 16); velNext = new ComputeBuffer(count, 16);
			table = 1024; while (table < count * 2) table *= 2;
			cellCount = new ComputeBuffer((int)table, 4);
			cellStart = new ComputeBuffer((int)table, 4);
			if (table / 1024 > 1024) throw new ArgumentException("FishSchool: at most 512k fish (the prefix sum scans 1024 blocks)");
			blockSum = new ComputeBuffer((int)table / 1024, 4);   // table is a power of two >= 1024
			hashOf = new ComputeBuffer(count, 4); rank = new ComputeBuffer(count, 4);
			sortPos = new ComputeBuffer(count, 16); sortVel = new ComputeBuffer(count, 16); order = new ComputeBuffer(count, 4);
			pred = new ComputeBuffer(2 * MaxPredators, 16);
			groupBuf = new ComputeBuffer(MaxGroups, 16);
			state = new ComputeBuffer(count, 16);
			roll = new ComputeBuffer(count, 4); roll.SetData(new float[count]);   // level
			cs.SetBuffer(kClear, "_CellCount", cellCount);
			cs.SetBuffer(kCount, "_CellCount", cellCount); cs.SetBuffer(kCount, "_HashOf", hashOf); cs.SetBuffer(kCount, "_Rank", rank);
			cs.SetBuffer(kScanBlocks, "_CellCount", cellCount); cs.SetBuffer(kScanBlocks, "_CellStart", cellStart); cs.SetBuffer(kScanBlocks, "_BlockSum", blockSum);
			cs.SetBuffer(kScanSums, "_BlockSum", blockSum);
			cs.SetBuffer(kAddSums, "_CellStart", cellStart); cs.SetBuffer(kAddSums, "_BlockSum", blockSum);
			cs.SetBuffer(kScatter, "_CellStart", cellStart); cs.SetBuffer(kScatter, "_HashOf", hashOf); cs.SetBuffer(kScatter, "_Rank", rank); cs.SetBuffer(kScatter, "_SortPos", sortPos); cs.SetBuffer(kScatter, "_SortVel", sortVel);
			cs.SetBuffer(kScatter, "_Order", order); cs.SetBuffer(kStep, "_OrderR", order);
			cs.SetBuffer(kStep, "_CellCountR", cellCount); cs.SetBuffer(kStep, "_CellStartR", cellStart); cs.SetBuffer(kStep, "_SortPosR", sortPos); cs.SetBuffer(kStep, "_SortVelR", sortVel); cs.SetBuffer(kStep, "_Pred", pred); cs.SetBuffer(kStep, "_Groups", groupBuf); cs.SetBuffer(kStep, "_State", state); cs.SetBuffer(kStep, "_Roll", roll);
			var rng = new System.Random(seed);
			var p = new Vector4[count]; var v = new Vector4[count];
			Radius = body * Spacing * 0.62f * Mathf.Pow(count, 1f / 3f);   // spheres of body*Spacing packed loosely (0.62 = cbrt of a 0.24 packing)
			float r0 = Mathf.Min(HomeRadius * 0.5f, Radius);
			Vector3 heading = new Vector3((float)rng.NextDouble() - 0.5f, (float)rng.NextDouble() - 0.5f, 0).normalized;
			for (int i = 0; i < count; i++)
			{
				Vector3 q;
				do q = new Vector3((float)rng.NextDouble() * 2 - 1, (float)rng.NextDouble() * 2 - 1, (float)rng.NextDouble() * 2 - 1); while (q.sqrMagnitude > 1);
				p[i] = new Vector4(q.x * r0, q.y * r0, -Depth + q.z * Mathf.Min(r0, DepthRange), 1);
				Vector3 d = (heading + 0.3f * new Vector3((float)rng.NextDouble() - 0.5f, (float)rng.NextDouble() - 0.5f, 0)).normalized * Cruise;
				v[i] = new Vector4(d.x, d.y, 0, (float)rng.NextDouble());
			}
			pos.SetData(p); vel.SetData(v); posNext.SetData(p); velNext.SetData(v);
			// each fish's own rhythm and speed: next kick within 1.4 s, gliding at cruise, heading as it starts, speed factor 0.85-1.15
			var st = new Vector4[count];
			for (int i = 0; i < count; i++) st[i] = new Vector4((float)rng.NextDouble() * 1.4f, Cruise, Mathf.Atan2(v[i].y, v[i].x), 0.85f + 0.3f * (float)rng.NextDouble());
			state.SetData(st);
			mesh = BuildMesh(false); meshFar = BuildMesh(true);
			Material = new Material(shader);
			vis = new ComputeBuffer(count * MaxLevels, 4);
			args = new ComputeBuffer(5 * MaxLevels, 4, ComputeBufferType.IndirectArguments);
			levelMin = new ComputeBuffer(MaxLevels, 4);
			propsNear.SetBuffer("_Visible", vis); propsFar.SetBuffer("_Visible", vis);
			cs.SetBuffer(kCull, "_Vis", vis); cs.SetBuffer(kCull, "_Args", args); cs.SetBuffer(kCull, "_LevelMin", levelMin);
		}

		// the nearer fish drawn as the species' own model, in levels of detail, finest first (fish frame: x forward, y left, z up, length 1
		// centred; uv (-1, -1): the eyes), level k for fish at least minPixels[k] long on screen, with its colour and glow textures; the
		// tail wave bends it as it does the simple fish. Smaller fish: the 4-triangle one, down to MinPixels.
		public void UseModel(Mesh[] lods, float[] minPixels, Texture colour, Texture glow)
		{
			if (lods.Length != minPixels.Length || lods.Length > MaxLevels - 2) throw new ArgumentException("FishSchool.UseModel: one size per level, at most " + (MaxLevels - 2));
			models = lods; ModelPixels = minPixels;
			if (lods.Length > 0) LodPixels = minPixels[lods.Length - 1];   // below the last model level the 4-triangle fish (the 26-triangle one is further off the model)
			modelProps = new MaterialPropertyBlock[lods.Length];
			for (int k = 0; k < lods.Length; k++)
			{
				var p = modelProps[k] = new MaterialPropertyBlock();
				p.SetBuffer("_Visible", vis); p.SetFloat("_Model", 1); p.SetFloat("_GlowGain", glow != null ? 1 : 0);
				if (colour != null) p.SetTexture("_MainTex", colour);
				if (glow != null) p.SetTexture("_EmissionMap", glow);
			}
		}

		void Level(Mesh m, float minPixels, MaterialPropertyBlock props, float pixel)
		{
			if (levels > 0 && minPixels * pixel >= levelMinData[levels - 1]) return;   // a level no fish can reach (sizes must fall)
			argsData[5 * levels] = m.GetIndexCount(0); argsData[5 * levels + 1] = 0;
			levelMinData[levels] = minPixels * pixel; levelMesh[levels] = m; levelProps[levels] = props;
			props.SetFloat("_VisBase", levels * Count);
			levels++;
		}

		// call once a frame: steps the school at SimHz (at most 3 steps a frame; a longer frame is dropped, not caught up)
		public void Advance(float frameDt, Vector4[] predators, int predatorCount, Vector4[] predatorVel = null)
		{
			float h = 1f / SimHz;
			ahead += frameDt; since = frameDt;
			for (int k = 0; k < 3 && ahead >= h; k++) { Step(h, predators, predatorCount, predatorVel); ahead -= h; }
			if (ahead >= h) ahead = 0;
		}

		// one step: grid (counting sort by cell), then every fish (reads pos/vel, writes the next pair, which then becomes current)
		// predators: xyz and how far each scares (w); predatorVel: their velocities (school frame), for the escape out of their path
		public void Step(float dt, Vector4[] predators, int predatorCount, Vector4[] predatorVel = null)
		{
			time += dt;
			int n = Mathf.Min(predatorCount, MaxPredators);
			for (int i = 0; i < n; i++) { predScratch[2 * i] = predators[i]; predScratch[2 * i + 1] = predatorVel != null ? predatorVel[i] : Vector4.zero; }
			pred.SetData(predScratch, 0, 0, 2 * MaxPredators);
			cs.SetInt("_Count", Count); cs.SetInt("_Split", Count >= FineFrom ? 2 : 1); cs.SetInt("_Table", (int)table); cs.SetInt("_PredCount", n); cs.SetInt("_Blocks", (int)table / 1024);
			cs.SetFloat("_Dt", dt); cs.SetFloat("_Cell", Mathf.Max(Body * Sight, 0.15f)); cs.SetFloat("_Spacing", Spacing); cs.SetFloat("_Radius", Radius); cs.SetFloat("_Time", time);   // _Cell: how far a fish sees (the search reads the 27 cells round it)
			cs.SetFloat("_Cruise", Cruise); cs.SetFloat("_Burst", Burst); cs.SetFloat("_Accel", Accel); cs.SetFloat("_TurnRate", TurnRate); cs.SetFloat("_Body", Body);
			cs.SetFloat("_Depth", Depth); cs.SetFloat("_DepthRange", DepthRange); cs.SetFloat("_HomeRadius", HomeRadius); cs.SetFloat("_Fear", 0);
			cs.SetFloat("_Sep", Sep); cs.SetFloat("_Align", Align); cs.SetFloat("_Coh", Coh);
			cs.SetVector("_Centre", Centre); cs.SetVector("_Heading", Heading);
			cs.SetInt("_GroupCount", GroupCount); cs.SetFloat("_SeeGroups", SeeGroups);
			if (work != null && work.IsCompleted) Take();
			sinceSummary += dt;
			// a request whose answer never came (KSP 2026-12-05: positions 43 s old while hunted) must not stop the readbacks for good
			if (summaryPending && Time.realtimeSinceStartup - requestedAt > 2f) { summaryPending = false; ReadbacksLost++; }
			if (sinceSummary >= SummaryEvery && !summaryPending && work == null)
			{
				sinceSummary = 0; summaryPending = true; requestedAt = Time.realtimeSinceStartup;
				AsyncGPUReadback.Request(vel, r => { if (!r.hasError) Copy(r, ref velBack); });
				AsyncGPUReadback.Request(pos, r => { summaryPending = false; if (!pos.IsValid()) return; if (r.hasError) ReadbackErrors++; else { Readbacks++; Copy(r, ref posBack); work = Task.Factory.StartNew(() => Tally(posBack, velBack)); } });
			}
			cs.SetBuffer(kCount, "_Pos", pos);
			cs.SetBuffer(kScatter, "_PosR", pos); cs.SetBuffer(kScatter, "_VelR", vel); cs.SetBuffer(kScatter, "_PosNext", posNext); cs.SetBuffer(kScatter, "_VelNext", velNext);
			cs.SetBuffer(kStep, "_PosR", pos); cs.SetBuffer(kStep, "_VelR", vel); cs.SetBuffer(kStep, "_PosNext", posNext); cs.SetBuffer(kStep, "_VelNext", velNext);
			int fishGroups = (Count + 255) / 256, cellGroups = ((int)table + 255) / 256;
			cs.Dispatch(kClear, cellGroups, 1, 1);
			cs.Dispatch(kCount, fishGroups, 1, 1);
			cs.Dispatch(kScanBlocks, (int)table / 1024, 1, 1);
			cs.Dispatch(kScanSums, 1, 1, 1);
			cs.Dispatch(kAddSums, cellGroups, 1, 1);
			cs.Dispatch(kScatter, fishGroups, 1, 1);
			cs.Dispatch(kStep, fishGroups, 1, 1);
			ComputeBuffer t = pos; pos = posNext; posNext = t;
			t = vel; vel = velNext; velNext = t;
		}

		Matrix4x4 drawn, drawnWas; int drawnFrame = -9; float since;   // the school frame of this picture and the last; s between them

		// the fish of this frame's Draw into the camera's motion texture (FaunaWorld.Motion.cs, which sets the target)
		public bool Moving => drawnFrame == Time.frameCount && levels > 0;
		public void Motion(CommandBuffer to)
		{
			int pass = Material.FindPass("KFMOTION"); if (pass < 0) return;
			Material.SetMatrix("_ToWorldWas", drawnWas); Material.SetFloat("_Since", since);
			for (int k = 0; k < levels; k++) to.DrawMeshInstancedIndirect(levelMesh[k], 0, Material, pass, args, k * 20, levelProps[k]);
		}

		// once a frame per camera. toWorld: the school frame to world (rebuilt each frame by the caller: the floating origin moves the
		// world). maxDistance: nothing farther is drawn (under water: FaunaWorld.FogFar, where the fog is complete).
		public void Draw(Matrix4x4 toWorld, Camera camera, float maxDistance, int layer, ShadowCastingMode shadows)
		{
			if (camera == null) return;
			if (drawnFrame != Time.frameCount) { drawnWas = drawnFrame == Time.frameCount - 1 ? drawn : toWorld; drawn = toWorld; drawnFrame = Time.frameCount; }
			GeometryUtility.CalculateFrustumPlanes(camera, planes);
			for (int k = 0; k < 6; k++) planeVecs[k] = new Vector4(planes[k].normal.x, planes[k].normal.y, planes[k].normal.z, planes[k].distance);
			float pixel = camera.fieldOfView * Mathf.Deg2Rad / Mathf.Max(camera.pixelHeight, 1);   // radians a pixel covers
			levels = 0;
			for (int k = 0; k < models.Length; k++) Level(models[k], ModelPixels[k], modelProps[k], pixel);
			Level(mesh, LodPixels, propsNear, pixel); Level(meshFar, MinPixels, propsFar, pixel);
			args.SetData(argsData); levelMin.SetData(levelMinData);   // fish counts back to 0
			cs.SetInt("_Levels", levels);
			cs.SetBuffer(kCull, "_Pos", pos); cs.SetBuffer(kCull, "_Vel", vel);
			cs.SetInt("_Count", Count); cs.SetFloat("_Body", Body); cs.SetMatrix("_ToWorld", toWorld); cs.SetVectorArray("_Planes", planeVecs);
			cs.SetVector("_CamPos", camera.transform.position); cs.SetFloat("_MaxDist", maxDistance); cs.SetFloat("_Ahead", ahead);
			cs.Dispatch(kCull, (Count + 255) / 256, 1, 1);
			Material.SetBuffer("_Pos", pos); Material.SetBuffer("_Vel", vel); Material.SetBuffer("_Roll", roll);
			Material.SetMatrix("_ToWorld", toWorld);
			Material.SetFloat("_Scale", Body); Material.SetFloat("_Wave", Wave); Material.SetFloat("_Ahead", ahead);
			float r = HomeRadius * 1.6f + Depth + DepthRange * 2;
			var bounds = new Bounds(toWorld.MultiplyPoint3x4(new Vector3(0, 0, -Depth)), Vector3.one * (2 * r));   // the whole school
			for (int k = 0; k < levels; k++) Graphics.DrawMeshInstancedIndirect(levelMesh[k], 0, Material, bounds, args, k * 20, levelProps[k], shadows, false, layer, camera);
		}

		// how many fish the last Draw drew per level, finest first (waits for the GPU: tests only)
		public int[] DrawnNow()
		{
			var a = new uint[5 * MaxLevels]; args.GetData(a);
			var n = new int[levels];
			for (int k = 0; k < levels; k++) n[k] = (int)a[5 * k + 1];
			return n;
		}
		public void DrawnNow(out int near, out int far) { int[] n = DrawnNow(); near = far = 0; if (n.Length == 0) return; far = n[n.Length - 1]; near = 0; for (int k = 0; k < n.Length - 1; k++) near += n[k]; }

		float sinceSummary, requestedAt; bool summaryPending;
		// 20,000 fish take 2.6 ms to count and twice 320 KB: counted beside the frame, in two pairs of arrays that swap (Last keeps the finished one)
		Vector4[] posBack, velBack; Task<Counted> work;
		struct Counted { public Vector3 centre, heading; public bool any, moving; }
		static void Copy(AsyncGPUReadbackRequest r, ref Vector4[] to) { var d = r.GetData<Vector4>(); if (to == null || to.Length != d.Length) to = new Vector4[d.Length]; d.CopyTo(to); }
		void Take()
		{
			Task<Counted> done = work; work = null;
			if (done.IsFaulted) { ReadbackErrors++; Debug.LogException(done.Exception); return; }
			Vector4[] p = Last, v = LastVel; Set(posBack, velBack, done.Result); posBack = p; velBack = v;
		}
		public int Readbacks, ReadbackErrors, ReadbacksLost;   // for the tests

		// the school's centre and mean heading from positions (and velocities), for the fish to keep sight of it
		public const int MaxGroups = 16;
		public float SeeGroups = 40f;   // how far a fish sees another group (m)
		public int GroupCount { get; private set; }
		public readonly Vector4[] Groups = new Vector4[MaxGroups];   // centre xyz, w fish; biggest first (from the last Summarise)
		readonly ComputeBuffer groupBuf, state, roll;   // state: per fish kick timer, glide speed, heading it turns to, speed factor
		readonly System.Collections.Generic.Dictionary<long, int> cellFill = new System.Collections.Generic.Dictionary<long, int>();
		readonly System.Collections.Generic.Dictionary<long, Vector4> cellSum = new System.Collections.Generic.Dictionary<long, Vector4>();
		readonly System.Collections.Generic.List<Vector4> found = new System.Collections.Generic.List<Vector4>();
		static long CellKey(int x, int y, int z) => ((long)(x & 0xfffff) << 40) | ((long)(y & 0xfffff) << 20) | (long)(z & 0xfffff);

		// the groups: fish counted on a coarse grid (4 m, or 8 body lengths), cells with 3 or more fish joined to their 26 neighbours,
		// each joined set a group (centre, size). Cheap enough for twice a second: one pass over the fish, then only the cells.
		void FindGroups(Vector4[] p)
		{
			float cell = Mathf.Max(4f, 8f * Body);
			cellFill.Clear(); cellSum.Clear(); found.Clear();
			foreach (Vector4 q in p)
			{
				if (q.w < 0.5f) continue;
				long k = CellKey(Mathf.FloorToInt(q.x / cell), Mathf.FloorToInt(q.y / cell), Mathf.FloorToInt(q.z / cell));
				cellFill.TryGetValue(k, out int c); cellFill[k] = c + 1;
				cellSum.TryGetValue(k, out Vector4 sum); cellSum[k] = sum + new Vector4(q.x, q.y, q.z, 1);
			}
			var seen = new System.Collections.Generic.HashSet<long>();
			var stack = new System.Collections.Generic.Stack<long>();
			foreach (var kv in cellFill)
			{
				if (kv.Value < 3 || seen.Contains(kv.Key)) continue;
				Vector4 total = Vector4.zero;
				seen.Add(kv.Key); stack.Push(kv.Key);
				while (stack.Count > 0)
				{
					long k = stack.Pop();
					total += cellSum[k];
					int x = (int)((k >> 40) & 0xfffff), y = (int)((k >> 20) & 0xfffff), z = (int)(k & 0xfffff);
					x = (x << 12) >> 12; y = (y << 12) >> 12; z = (z << 12) >> 12;   // back to signed
					for (int dx = -1; dx <= 1; dx++) for (int dy = -1; dy <= 1; dy++) for (int dz = -1; dz <= 1; dz++)
					{
						long nk = CellKey(x + dx, y + dy, z + dz);
						if (!seen.Contains(nk) && cellFill.TryGetValue(nk, out int c) && c >= 3) { seen.Add(nk); stack.Push(nk); }
					}
				}
				found.Add(new Vector4(total.x / total.w, total.y / total.w, total.z / total.w, total.w));
			}
			found.Sort((a, b) => b.w.CompareTo(a.w));
		}

		void SetGroups()
		{
			GroupCount = Mathf.Min(found.Count, MaxGroups);
			for (int g = 0; g < GroupCount; g++) Groups[g] = found[g];
			groupBuf.SetData(Groups, 0, 0, MaxGroups);
		}

		public Vector4[] Last { get; private set; }   // every fish's position at the last Summarise (SummaryEvery)
		public Vector4[] LastVel { get; private set; }   // and velocity
		public float LastTime { get; private set; }   // Time.time of that readback
		public float SummaryEvery = 0.5f;   // s between position readbacks (FaunaWorld: 0.1 while predators are near)

		public void Summarise(Vector4[] p, Vector4[] v)
		{
			if (work != null) { work.Wait(); work = null; }
			Set(p, v, Tally(p, v));
		}

		void Set(Vector4[] p, Vector4[] v, Counted c)
		{
			Last = p; LastVel = v; LastTime = Time.time;
			SetGroups();
			if (c.any) Centre = c.centre;
			if (c.moving) Heading = c.heading;
		}

		Counted Tally(Vector4[] p, Vector4[] v)   // on any thread: touches nothing of Unity's
		{
			FindGroups(p);
			Vector3 c = Vector3.zero; int n = 0;
			foreach (Vector4 q in p) if (q.w > 0.5f) { c += (Vector3)q; n++; }
			var r = new Counted { any = n > 0, centre = n > 0 ? c / n : c, moving = v != null };
			if (v == null) return r;
			Vector3 h = Vector3.zero;
			for (int i = 0; i < v.Length; i++) if (p[i].w > 0.5f && ((Vector3)v[i]).sqrMagnitude > 1e-8f) h += ((Vector3)v[i]).normalized;
			r.heading = h.sqrMagnitude > 1e-8f ? h.normalized : Vector3.zero;
			return r;
		}

		public void Kill(int i) { pos.SetData(new[] { new Vector4(0, 0, -1e6f, 0) }, 0, i, 1); }

		// positions on the CPU (a frame or two late): for predators that hunt the school and for tests
		public void ReadBack(Action<Vector4[]> done)
		{
			AsyncGPUReadback.Request(pos, r => { if (!r.hasError) done(r.GetData<Vector4>().ToArray()); });
		}

		public Vector4[] ReadNow() { var a = new Vector4[Count]; pos.GetData(a); return a; }
		public Vector4[] ReadVelNow() { var a = new Vector4[Count]; vel.GetData(a); return a; }
		public float[] ReadRollNow() { var a = new float[Count]; roll.GetData(a); return a; }

		public void Dispose()
		{
			foreach (ComputeBuffer b in new[] { pos, vel, posNext, velNext, cellCount, cellStart, blockSum, hashOf, rank, sortPos, sortVel, pred, order, groupBuf, state, roll, vis, args, levelMin }) b?.Release();
			Gone(mesh); Gone(meshFar); Gone(Material); Gone(cs);
		}

		static void Gone(UnityEngine.Object o) { if (Application.isPlaying) UnityEngine.Object.Destroy(o); else UnityEngine.Object.DestroyImmediate(o); }   // the rig runs in the editor

		// one fish of length 1, nose at +x (x forward, y left, z up): uv.x = place along the body (0 tail .. 1 nose), uv.y = height
		// (0 belly .. 1 back). far: 4 triangles, a vertical and a flat diamond (Cull Off shows both sides)
		static Mesh BuildMesh(bool far)
		{
			var v = new System.Collections.Generic.List<Vector3>();
			var t = new System.Collections.Generic.List<int>();
			var nv = new System.Collections.Generic.List<Vector3>();
			if (far)
			{
				v.AddRange(new[] { new Vector3(0.5f, 0, 0), new Vector3(-0.5f, 0, 0), new Vector3(0, 0, 0.17f), new Vector3(0, 0, -0.17f), new Vector3(0, 0.12f, 0), new Vector3(0, -0.12f, 0) });
				t.AddRange(new[] { 0, 2, 1, 0, 1, 3, 0, 4, 1, 0, 1, 5 });
				Vector3 mid = new Vector3(0, 0.7071f, 0.7071f);
				nv.AddRange(new[] { mid, mid, Vector3.up, Vector3.up, Vector3.forward, Vector3.forward });   // mesh y = fish left, z = fish up
			}
			else
			{
				// rings along the body: (x, half width, half height); a point nose; a tail fin of two triangles
				float[][] rings = { new[] { 0.28f, 0.10f, 0.15f }, new[] { 0.0f, 0.12f, 0.19f }, new[] { -0.28f, 0.05f, 0.08f } };
				v.Add(new Vector3(0.5f, 0, 0));   // 0: nose
				foreach (float[] r in rings) { v.Add(new Vector3(r[0], 0, r[2])); v.Add(new Vector3(r[0], r[1], 0)); v.Add(new Vector3(r[0], 0, -r[2])); v.Add(new Vector3(r[0], -r[1], 0)); }
				int tailBase = v.Count; v.Add(new Vector3(-0.36f, 0, 0));
				int finTop = v.Count; v.Add(new Vector3(-0.5f, 0, 0.16f));
				int finBot = v.Count; v.Add(new Vector3(-0.5f, 0, -0.16f));
				for (int k = 0; k < 4; k++) t.AddRange(new[] { 0, 1 + (k + 1) % 4, 1 + k });   // nose cone
				for (int r = 0; r < 2; r++)
					for (int k = 0; k < 4; k++)
					{
						int a = 1 + r * 4 + k, b = 1 + r * 4 + (k + 1) % 4, c = a + 4, d = b + 4;
						t.AddRange(new[] { a, b, d, a, d, c });
					}
				for (int k = 0; k < 4; k++) t.AddRange(new[] { 9 + k, 9 + (k + 1) % 4, tailBase });   // closes the rear
				t.AddRange(new[] { tailBase, finTop, finBot, tailBase, finBot, finTop });   // the fin, both sides
				var tmp = new Mesh { vertices = v.ToArray(), triangles = t.ToArray() };
				tmp.RecalculateNormals();
				nv.AddRange(tmp.normals);
				Gone(tmp);
				// the fin's two faces share vertices, so their normals cancel to zero (lit as black): the fin tips face sideways
				nv[finTop] = nv[finBot] = Vector3.up;
			}
			for (int k = 0; k < nv.Count; k++) Debug.Assert(nv[k].sqrMagnitude > 0.5f, "fish mesh: zero normal at vertex " + k);
			var uv = new System.Collections.Generic.List<Vector2>();
			foreach (Vector3 p in v) uv.Add(new Vector2(p.x + 0.5f, Mathf.Clamp01(0.5f + p.z * 2.5f)));
			var m = new Mesh { vertices = v.ToArray(), normals = nv.ToArray(), triangles = t.ToArray() };
			m.SetUVs(0, uv);
			return m;
		}
	}
}
