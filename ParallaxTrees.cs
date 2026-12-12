using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace KerbinFauna
{
	// Where Parallax Continued stands its trees, read at runtime by reflection (no dependency: without Parallax, or if its fields
	// change, there are simply none). For every collideable scatter on the finest terrain quads Parallax keeps its objects'
	// quad-local positions on the CPU (CollisionManager.collisionData, read back for its colliders, which it builds only for objects
	// touching a craft). Each object: the scatter's collision mesh (meshLOD1: an oak's trunk with its branches) and its world matrix,
	// stood upright on the quad (radial up), turned by its rotation about up, scaled.
	// shortcut: scatters aligned to the terrain normal are skipped (Parallax's Kerbin trees are all upright), until one needs them.
	static class ParallaxTrees
	{
		static bool tried, ok;
		public static string Seen = "";   // the last Near: quads with data, objects on them, the nearest one's distance
		static FieldInfo fData, fQuadSystem, fQuad, fLocal, fDisposed, fIndex, fScatters, fRenderer, fMesh, fDist, fAlign, fPos, fScale, fRot;

		static bool Init()
		{
			if (tried) return ok;
			tried = true;
			try
			{
				Type cm = null;
				foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies()) if ((cm = a.GetType("Parallax.CollisionManager", false)) != null) break;
				if (cm == null) return false;
				Assembly pa = cm.Assembly;
				Type data = pa.GetType("Parallax.ScatterColliderData"), sys = pa.GetType("Parallax.ScatterSystemQuadData"), sc = pa.GetType("Parallax.Scatter"),
					rend = pa.GetType("Parallax.ScatterRenderer"), dist = pa.GetType("Parallax.DistributionParams"), pos = pa.GetType("Parallax.PositionData");
				fData = cm.GetField("collisionData"); fScatters = cm.GetField("collideableScatters");
				fQuadSystem = data.GetField("scatterSystemQuad"); fLocal = data.GetField("quadLocalData"); fDisposed = data.GetField("disposed"); fIndex = data.GetField("collideableScattersIndex");
				fQuad = sys.GetField("quad"); fRenderer = sc.GetField("renderer"); fMesh = rend.GetField("meshLOD1"); fDist = sc.GetField("distributionParams"); fAlign = dist.GetField("alignToTerrainNormal");
				fPos = pos.GetField("localPos"); fScale = pos.GetField("localScale"); fRot = pos.GetField("rotation");
				ok = fData != null && fScatters != null && fQuadSystem != null && fLocal != null && fDisposed != null && fIndex != null && fQuad != null && fRenderer != null && fMesh != null && fDist != null && fAlign != null && fPos != null && fScale != null && fRot != null;
			}
			catch (Exception e) { Debug.LogWarning("[KerbinFauna] Parallax trees not readable: " + e.Message); ok = false; }
			Debug.Log("[KerbinFauna] Parallax trees " + (ok ? "readable: flocks can land in them" : "not found: flocks land on the ground"));
			return ok;
		}

		// the objects within radius of centre (world), nearest first: their collision mesh and world matrix
		public static List<KeyValuePair<Mesh, Matrix4x4>> Near(Vector3 centre, float radius)
		{
			var found = new List<KeyValuePair<Mesh, Matrix4x4>>(); var dist = new List<float>();
			if (!Init()) return found;
			try
			{
				var scatters = (Array)fScatters.GetValue(null);
				if (!(fData.GetValue(null) is IEnumerable all) || scatters == null) return found;
				int quads = 0, objects = 0; float nearest = float.MaxValue;
				foreach (object d in all)
				{
					quads++;
					if ((bool)fDisposed.GetValue(d)) continue;
					object scatter = scatters.GetValue((int)fIndex.GetValue(d));
					if ((int)fAlign.GetValue(fDist.GetValue(scatter)) == 1) continue;
					var mesh = fMesh.GetValue(fRenderer.GetValue(scatter)) as Mesh;
					var quad = fQuad.GetValue(fQuadSystem.GetValue(d)) as PQ;
					if (mesh == null || quad == null) continue;
					Transform qt = quad.gameObject.transform;
					Quaternion upright = Quaternion.FromToRotation(Vector3.up, qt.InverseTransformDirection((qt.position - quad.sphereRoot.transform.position).normalized));
					bool first = true;
					foreach (object p in (IEnumerable)fLocal.GetValue(d))
					{
						// a finest quad is under a kilometre across (Kerbin): one object further off than that and the reach, none of its are near
						if (first && (qt.TransformPoint((Vector3)fPos.GetValue(p)) - centre).magnitude > radius + 1500) break;
						if (first) { first = false; quads += 1000; }
						Vector3 lp = (Vector3)fPos.GetValue(p);
						Vector3 w = qt.TransformPoint(lp);
						float r = (w - centre).magnitude;
						objects++; nearest = Mathf.Min(nearest, r);
						if (r > radius) continue;
						Matrix4x4 m = qt.localToWorldMatrix * Matrix4x4.TRS(lp, upright * Quaternion.AngleAxis((float)fRot.GetValue(p), Vector3.up), (Vector3)fScale.GetValue(p));
						int k = dist.BinarySearch(r); if (k < 0) k = ~k;
						dist.Insert(k, r); found.Insert(k, new KeyValuePair<Mesh, Matrix4x4>(mesh, m));
					}
				}
				Seen = (quads % 1000) + " quads with collideable data, " + quads / 1000 + " in reach, " + objects + " objects on those, nearest " + nearest.ToString("F0", System.Globalization.CultureInfo.InvariantCulture) + " m";
			}
			catch (Exception e) { Debug.LogWarning("[KerbinFauna] Parallax trees: " + e.Message); found.Clear(); }
			return found;
		}
	}
}
