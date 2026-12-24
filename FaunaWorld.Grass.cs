using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using KerbinFauna.Logic;
using UnityEngine;
using UnityEngine.Rendering;

namespace KerbinFauna
{
	// Grass bitten off where the herds feed (Logic/Patches.cs). Each picture Parallax lists the plants in view, one list a kind and distance, and
	// asks Unity to draw them. Right after that our compute shader (Shaders/Graze.compute) takes the plants in a patch off the list, and we draw those
	// with the same mesh and material, the top cut off. Its files and settings stay as they are; without Parallax, or if its fields change, no
	// grass is bitten, that is all.
	public partial class FaunaWorld
	{
		static readonly HashSet<string> Eaten = new HashSet<string> { "Kerbin-KerbinGrass", "Kerbin-KerbinGrassTall", "Kerbin-KerbinDryGrass", "Kerbin-KerbinFern", "Kerbin-Daisy" };
		const float GrassFar = 700f;   // m from the eye: beyond, Parallax draws no grass
		const int MostMarks = 32;      // as in the shader
		static readonly float[] Cuts = { 0.25f, 0.42f, 0.65f };   // what is left of a plant's height, one mesh each

		// one of Parallax's lists: a kind of plant at one distance
		sealed class Bitten
		{
			public object from; public ComputeBuffer list, had; public ComputeBuffer[] cut = new ComputeBuffer[3], args = new ComputeBuffer[3];
			public Mesh[] mesh = new Mesh[3]; public MaterialPropertyBlock[] props = new MaterialPropertyBlock[3];
			public void Drop() { had.Release(); for (int c = 0; c < 3; c++) { cut[c].Release(); args[c].Release(); UnityEngine.Object.Destroy(mesh[c]); } }
		}
		readonly Dictionary<string, Bitten> bitten = new Dictionary<string, Bitten>();
		readonly List<Vector4> markAt = new List<Vector4>(); readonly List<float> markLeft = new List<float>();   // on the body, which turns and is moved about
		CelestialBody markBody; int grazedFrame = -1;
		static readonly Vector4[] atNow = new Vector4[MostMarks], leftNow = new Vector4[MostMarks];
		static FieldInfo gManager, gActive, gScatter, gName; static readonly FieldInfo[] gList = new FieldInfo[3], gMesh = new FieldInfo[3], gMaterial = new FieldInfo[3]; static ComputeShader grazer;

		static bool FindGrass()
		{
			try
			{
				Assembly pa = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetType("Parallax.ScatterRenderer", false) != null);
				if (pa == null) return false;
				Type renderer = pa.GetType("Parallax.ScatterRenderer"), manager = pa.GetType("Parallax.ScatterManager"), row = pa.GetType("Parallax.TransformData");
				gManager = manager.GetField("Instance"); gActive = manager.GetField("activeScatterRenderers"); gScatter = renderer.GetField("scatter"); gName = pa.GetType("Parallax.Scatter").GetField("scatterName");
				for (int d = 0; d < 3; d++) { gList[d] = renderer.GetField("outputLOD" + d); gMesh[d] = renderer.GetField("meshLOD" + d); gMaterial[d] = renderer.GetField("instancedMaterialLOD" + d); }
				// the shader knows this layout only
				if (gManager != null && gActive != null && gScatter != null && gName != null && gList.All(f => f?.FieldType == typeof(ComputeBuffer)) && gMesh.All(f => f != null) && gMaterial.All(f => f != null)
					&& System.Runtime.InteropServices.Marshal.SizeOf(row) == 64) return true;
			}
			catch (Exception e) { Debug.LogWarning("[KerbinFauna] Parallax's grass not readable: " + e.Message); return false; }
			Debug.LogWarning("[KerbinFauna] another Parallax than the one known: its grass stays as it is");
			return false;
		}

		// once a second: which patches are in reach
		IEnumerator Graze()
		{
			if (!SystemInfo.supportsComputeShaders || !FindGrass()) yield break;
			while (true)
			{
				yield return new WaitForSeconds(1f);
				Camera.onPreCull -= Bite; markAt.Clear(); markLeft.Clear();
				if (!FaunaParams.Lawns() || herds.Count == 0 || FlightCamera.fetch == null) continue;
				if (grazer == null && (grazer = Bundle("KerbinFauna/fauna.bundle")?.LoadAsset<ComputeShader>("GrazeCompute")) == null) yield break;
				Marks(FlightCamera.fetch.mainCamera.transform.position, Planetarium.GetUniversalTime());
				if (markAt.Count > 0) Camera.onPreCull += Bite;   // put in anew each time: it has to come after Parallax's own
			}
		}

		// the herds' patches within reach of the eye
		void Marks(Vector3 eye, double ut)
		{
			foreach (LiveHerd h in herds)
				for (int k = 0; k < h.herd.Lawns && markAt.Count < MostMarks; k++)
				{
					h.herd.Lawn(k, ut, out double x, out double y, out double cover);
					Vector3 at = HerdWorld(h, x, y); at += (Vector3)((at - h.body.position).normalized * (h.body.TerrainAltitude(h.body.GetLatitude(at), h.body.GetLongitude(at), true) - h.body.GetAltitude(at)));
					float r = (float)h.herd.LawnRadius; if (cover > 0.95 || (at - eye).magnitude > GrassFar + r) continue;
					Vector3 on = h.body.bodyTransform.InverseTransformPoint(at); markAt.Add(new Vector4(on.x, on.y, on.z, r)); markLeft.Add(0.15f + 0.85f * Mathf.Pow((float)cover, 1.5f)); markBody = h.body;
				}
		}

		// just before a picture, after Parallax has made its lists for it
		void Bite(Camera cam)
		{
			FlightCamera eye = FlightCamera.fetch;
			if (grazedFrame == Time.frameCount || eye == null || Array.IndexOf(eye.cameras, cam) < 0 || !(gManager.GetValue(null) is UnityEngine.Object manager) || manager == null) return;
			grazedFrame = Time.frameCount;
			for (int k = 0; k < markAt.Count; k++) { Vector3 p = markBody.bodyTransform.TransformPoint(markAt[k]); atNow[k] = new Vector4(p.x, p.y, p.z, markAt[k].w); leftNow[k] = new Vector4(markLeft[k], 0, 0, 0); }
			grazer.SetVectorArray("_At", atNow); grazer.SetVectorArray("_Left", leftNow); grazer.SetInt("_Count", markAt.Count); grazer.SetVector("_Cuts", new Vector4(Cuts[0], Cuts[1], Cuts[2], 0));
			foreach (object r in (IEnumerable)gActive.GetValue(manager))
			{
				string name = (string)gName.GetValue(gScatter.GetValue(r)); if (!Eaten.Contains(name)) continue;
				for (int d = 0; d < 3; d++)
				{
					var list = (ComputeBuffer)gList[d].GetValue(r); var mesh = (Mesh)gMesh[d].GetValue(r); var mat = (Material)gMaterial[d].GetValue(r);
					if (list == null || !list.IsValid() || mesh == null || mat == null) continue;
					Bitten b = Bits(name + d, list, mesh); if (b == null) continue;
					ComputeBuffer.CopyCount(list, b.had, 0);
					grazer.SetBuffer(0, "_Plants", list); grazer.SetBuffer(0, "_Had", b.had);
					for (int c = 0; c < 3; c++) { b.cut[c].SetCounterValue(0); grazer.SetBuffer(0, "_Bitten" + c, b.cut[c]); }
					grazer.Dispatch(0, (list.count + 63) / 64, 1, 1);
					for (int c = 0; c < 3; c++)
					{
						ComputeBuffer.CopyCount(b.cut[c], b.args[c], 4);
						// to the cameras Parallax draws in: one with Direct3D 11, else each
						foreach (Camera to in SystemInfo.graphicsDeviceType == GraphicsDeviceType.Direct3D11 ? new[] { eye.mainCamera } : eye.cameras)
							Graphics.DrawMeshInstancedIndirect(b.mesh[c], 0, mat, new Bounds(Vector3.zero, Vector3.one * 50000f), b.args[c], 0, b.props[c], ShadowCastingMode.On, true, 15, to);
					}
				}
			}
		}

		// our lists and cut meshes for one of Parallax's lists; anew when that is another one (it plants anew on another world)
		Bitten Bits(string key, ComputeBuffer list, Mesh whole)
		{
			if (bitten.TryGetValue(key, out Bitten b)) { if (b == null || b.list == list && ReferenceEquals(b.from, whole)) return b; b.Drop(); }
			bitten[key] = null;   // a mesh that can't be read: these stay whole
			if (!whole.isReadable) return null;
			b = new Bitten { from = whole, list = list, had = new ComputeBuffer(1, 4, ComputeBufferType.Raw) };
			for (int c = 0; c < 3; c++)
			{
				Mesh m = b.mesh[c] = Cropped(whole, Cuts[c]); b.cut[c] = new ComputeBuffer(list.count, 64, ComputeBufferType.Append);
				b.args[c] = new ComputeBuffer(1, 20, ComputeBufferType.IndirectArguments); b.args[c].SetData(new uint[] { m.GetIndexCount(0), 0, 0, 0, 0 });
				b.props[c] = new MaterialPropertyBlock(); b.props[c].SetBuffer("_InstanceData", b.cut[c]);
			}
			return bitten[key] = b;
		}

		// a plant's mesh without its top: bitten off at about that part of its height, uneven from one blade to the next
		static Mesh Cropped(Mesh whole, float left)
		{
			Vector3[] v = whole.vertices, n = whole.normals; Vector4[] t = whole.tangents; Vector2[] uv = whole.uv; float top = Mathf.Max(whole.bounds.max.y, 1e-4f);
			float size = Mathf.Max(whole.bounds.size.x, whole.bounds.size.z, 1e-4f);
			var high = new float[v.Length]; for (int i = 0; i < v.Length; i++) high[i] = v[i].y - top * left * (0.75f + 0.5f * Mathf.PerlinNoise(v[i].x / size * 9f + 20f, v[i].z / size * 9f + 20f) + 0.25f * Mathf.Sin(v[i].x / size * 40f + v[i].z / size * 27f));   // slanting across each blade
			List<Crop.Corner> to = Crop.Below(whole.triangles, high); var m = new Mesh { name = whole.name + " bitten", indexFormat = IndexFormat.UInt32 };
			m.vertices = to.Select(k => v[k.A] + (v[k.B] - v[k.A]) * k.OnB + (v[k.C] - v[k.A]) * k.OnC).ToArray();
			if (n.Length == v.Length) m.normals = to.Select(k => (n[k.A] + (n[k.B] - n[k.A]) * k.OnB + (n[k.C] - n[k.A]) * k.OnC).normalized).ToArray();
			if (t.Length == v.Length) m.tangents = to.Select(k => t[k.A]).ToArray();
			if (uv.Length == v.Length) m.uv = to.Select(k => uv[k.A] + (uv[k.B] - uv[k.A]) * k.OnB + (uv[k.C] - uv[k.A]) * k.OnC).ToArray();
			m.triangles = Enumerable.Range(0, to.Count).ToArray();
			return m;
		}

		void EndGrass() { Camera.onPreCull -= Bite; foreach (Bitten b in bitten.Values) b?.Drop(); bitten.Clear(); }

		/// <summary>For the tests: plants bitten in the last picture, lowest first.</summary>
		internal int[] TestBitten()
		{
			var sum = new int[3]; var a = new uint[5];
			foreach (Bitten b in bitten.Values) if (b != null) for (int c = 0; c < 3; c++) { b.args[c].GetData(a); sum[c] += (int)a[1]; }
			return sum;
		}
	}
}
