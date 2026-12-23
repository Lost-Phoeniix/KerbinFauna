using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using KerbinFauna.Logic;
using UnityEngine;

namespace KerbinFauna
{
	// Grass kept short where the herds feed (Logic/Patches.cs). Parallax keeps the plants of each terrain quad in one GPU buffer per kind, filled
	// when it plants the quad and read every frame it draws them. Our compute shader (Shaders/Graze.compute) makes the plants in a patch
	// lower in that buffer, once when it is new and again when the grass there has changed. Its files and settings stay as they are; without
	// Parallax, or if its fields change, there is no short grass, that is all.
	public partial class FaunaWorld
	{
		static readonly HashSet<string> Eaten = new HashSet<string> { "Kerbin-KerbinGrass", "Kerbin-KerbinGrassTall", "Kerbin-KerbinDryGrass", "Kerbin-KerbinFern", "Kerbin-Daisy" };
		const float GrassFar = 700f;   // m from the eye: beyond, Parallax draws no grass
		const int MostMarks = 32;      // as in the shader
		internal static int Mown;      // buffers written, for the tests

		struct Mark { public string id; public Vector3 at; public float radius, height; }
		sealed class Plants { public readonly List<Mark> marks = new List<Mark>(); }
		static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ComputeBuffer, Plants> mown = new System.Runtime.CompilerServices.ConditionalWeakTable<ComputeBuffer, Plants>();
		static FieldInfo gQuads, gScatters, gScatter, gName, gBuffer, gCleaned; static ComputeShader mower;

		static bool FindGrass()
		{
			try
			{
				Assembly pa = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetType("Parallax.ScatterComponent", false) != null);
				if (pa == null) return false;
				Type sys = pa.GetType("Parallax.ScatterSystemQuadData"), data = pa.GetType("Parallax.ScatterData"), pos = pa.GetType("Parallax.PositionData");
				int Offset(string f) => (int)System.Runtime.InteropServices.Marshal.OffsetOf(pos, f);
				gQuads = pa.GetType("Parallax.ScatterComponent").GetField("scatterQuadData"); gScatters = sys.GetField("quadScatters"); gScatter = data.GetField("scatter");
				gName = pa.GetType("Parallax.Scatter").GetField("scatterName"); gBuffer = data.GetField("outputScatterDataBuffer"); gCleaned = data.GetField("cleaned");
				// the shader knows this layout only
				bool ok = gQuads != null && gScatters != null && gScatter != null && gName != null && gBuffer?.FieldType == typeof(ComputeBuffer) && gCleaned != null
					&& System.Runtime.InteropServices.Marshal.SizeOf(pos) == 32 && Offset("localPos") == 0 && Offset("localScale") == 12;
				if (ok) return true;
			}
			catch (Exception e) { Debug.LogWarning("[KerbinFauna] Parallax's grass not readable: " + e.Message); return false; }
			Debug.LogWarning("[KerbinFauna] another Parallax than the one known: its grass stays as it is");
			return false;
		}

		// once a second, a buffer a frame
		IEnumerator Graze()
		{
			if (!SystemInfo.supportsComputeShaders || !FindGrass()) yield break;
			var here = new List<Mark>(); var near = new List<Mark>();
			while (true)
			{
				yield return new WaitForSeconds(1f);
				if (!FaunaParams.Lawns() || herds.Count == 0 || FlightCamera.fetch == null) continue;
				if (mower == null && (mower = Bundle("KerbinFauna/fauna.bundle")?.LoadAsset<ComputeShader>("GrazeCompute")) == null) yield break;
				if (!(gQuads.GetValue(null) is IDictionary quads) || quads.Count == 0) continue;
				Vector3 eye = FlightCamera.fetch.mainCamera.transform.position; double ut = Planetarium.GetUniversalTime();
				Marks(here, eye, ut);
				if (here.Count == 0) continue;
				foreach (object key in quads.Keys.Cast<object>().ToArray())
				{
					var quad = key as PQ;
					if (quad == null || quad.gameObject == null || !quads.Contains(key)) continue;   // gone since: this goes on over many frames
					Transform qt = quad.gameObject.transform; Bounds box = quad.mesh != null ? quad.mesh.bounds : new Bounds();
					Vector3 shift = FlightCamera.fetch.mainCamera.transform.position - eye;   // the world moves under a flying craft while this goes on
					if (shift.sqrMagnitude > 2500) break;
					near.Clear();
					foreach (Mark m in here) { Mark l = m; l.at = qt.InverseTransformPoint(m.at); if (box.SqrDistance(l.at) < 1.3f * 1.3f * m.radius * m.radius) near.Add(l); }
					if (near.Count == 0) continue;
					foreach (object s in ((IEnumerable)gScatters.GetValue(quads[key])).Cast<object>().ToArray())
					{
						if (!Eaten.Contains((string)gName.GetValue(gScatter.GetValue(s))) || (bool)gCleaned.GetValue(s)) continue;
						if (gBuffer.GetValue(s) is ComputeBuffer b && b.IsValid() && Mow(b, near)) yield return null;
						if (quad == null) break;
					}
				}
			}
		}

		// the herds' patches within reach of the eye
		void Marks(List<Mark> list, Vector3 eye, double ut)
		{
			list.Clear();
			foreach (LiveHerd h in herds)
				for (int k = 0; k < h.herd.Lawns; k++)
				{
					h.herd.Lawn(k, ut, out double x, out double y, out double cover);
					Vector3 at = HerdWorld(h, x, y); at += (Vector3)((at - h.body.position).normalized * (h.body.TerrainAltitude(h.body.GetLatitude(at), h.body.GetLongitude(at), true) - h.body.GetAltitude(at)));
					float r = (float)h.herd.LawnRadius;
					if ((at - eye).magnitude < GrassFar + r) list.Add(new Mark { id = h.key + k, at = at, radius = r, height = 0.15f + 0.85f * Mathf.Pow((float)cover, 1.5f) });
				}
		}

		// what the buffer carries already is remembered with it: Parallax makes a new one each time it plants the quad
		static readonly Vector4[] mNew = new Vector4[MostMarks], mOld = new Vector4[MostMarks], hNew = new Vector4[MostMarks], hOld = new Vector4[MostMarks];
		static bool Mow(ComputeBuffer b, List<Mark> near)
		{
			Plants was = mown.GetValue(b, _ => new Plants());
			var now = new List<Mark>(was.marks); bool changed = false;   // a patch whose herd is out of range stays as it is
			foreach (Mark m in near)
			{
				int k = now.FindIndex(o => o.id == m.id);
				if (k < 0) { if (now.Count == MostMarks) continue; now.Add(m); changed = true; }
				else if (Mathf.Abs(now[k].height - m.height) > 0.03f) { now[k] = m; changed = true; }
			}
			if (!changed) return false;
			void Fill(List<Mark> from, Vector4[] at, Vector4[] height) { for (int i = 0; i < from.Count; i++) { Mark m = from[i]; at[i] = new Vector4(m.at.x, m.at.y, m.at.z, m.radius); height[i] = new Vector4(m.height, 0, 0, 0); } }
			Fill(now, mNew, hNew); Fill(was.marks, mOld, hOld);
			mower.SetVectorArray("_New", mNew); mower.SetVectorArray("_NewCover", hNew); mower.SetVectorArray("_Old", mOld); mower.SetVectorArray("_OldCover", hOld);
			mower.SetInt("_NewCount", now.Count); mower.SetInt("_OldCount", was.marks.Count); mower.SetInt("_Count", b.count);
			mower.SetBuffer(0, "_Plants", b);
			mower.Dispatch(0, (b.count + 63) / 64, 1, 1);
			was.marks.Clear(); was.marks.AddRange(now); Mown++;
			return true;
		}
	}
}
