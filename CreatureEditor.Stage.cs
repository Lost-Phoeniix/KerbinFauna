using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

namespace KerbinFauna
{
	public sealed partial class FaunaWorld
	{
		public sealed partial class CreatureEditor
		{
			// ---- the wood: Parallax's oaks round a flock on the stage, to roost in as in game (only with Parallax's stock scatters) ----
			const string OakModels = "Parallax_StockScatterTextures/Models/Kerbin/", OakTextures = "parallax_stockscattertextures/textures/kerbin/plugindata/";
			static string OakBundle => Path.Combine(GameData, "Parallax_StockScatterTextures/parallax-stock-scatter-textures.unity3d");
			static bool? canWood;   // asked every frame by the window: once
			internal static bool CanWood => canWood ?? (canWood = File.Exists(OakBundle) && GameDatabase.Instance.ExistsModel(OakModels + "oakTrunkLOD0") && GameDatabase.Instance.ExistsModel(OakModels + "oakLeavesLOD1")).Value;
			internal BirdFlock TestBirds => birds;
			internal int TestTrees => treeAt.Count;
			internal bool trees;
			GameObject wood; Mesh trunk; float treeTop;
			readonly List<Matrix4x4> treeAt = new List<Matrix4x4>();   // each oak's model space to the flock frame (x east, y north, z up)
			readonly List<Object> woodOwn = new List<Object>();         // materials and textures made here
			static readonly Matrix4x4 Upright = new Matrix4x4(new Vector4(1f, 0f, 0f, 0f), new Vector4(0f, 0f, 1f, 0f), new Vector4(0f, 1f, 0f, 0f), new Vector4(0f, 0f, 0f, 1f));   // stage (y up) <-> flock frame (z up)

			// Parallax's oak on the stage layer: its trunk and leaves models, its textures from its bundle, drawn with our creature shader
			GameObject Oak()
			{
				AssetBundle ab = AssetBundle.GetAllLoadedAssetBundles().FirstOrDefault(b => b.Contains(OakTextures + "oaktrunk.dds")); bool ours = ab == null;
				if (ours) ab = AssetBundle.LoadFromFile(OakBundle);
				if (ab == null) return null;
				Material Mat(string tex, Color c, float cut)
				{
					Texture2D t = ab.LoadAsset<Texture2D>(OakTextures + tex + ".dds"); if (ours && t != null) woodOwn.Add(t);
					var m = new Material(Creature() ?? Shader.Find("Standard")) { mainTexture = t, color = c }; m.SetFloat("_Glossiness", 0f);
					if (cut > 0f) { m.EnableKeyword("_ALPHATEST_ON"); m.SetFloat("_Cutoff", cut); m.SetFloat("_Cull", 0f); }   // leaves: cut out, both sides
					woodOwn.Add(m); return m;
				}
				Material bark = Mat("oaktrunk", Color.white, 0f), leaves = Mat("oakleaves", new Color(0.875f, 0.9f, 0.75f), 0.18f);   // Parallax's Kerbin.cfg values
				if (ours) ab.Unload(false);   // the textures stay; Parallax loads its bundle again when it needs it
				var oak = new GameObject("kfOak");
				foreach (var part in new[] { new KeyValuePair<string, Material>("oakTrunkLOD0", bark), new KeyValuePair<string, Material>("oakLeavesLOD1", leaves) })
				{
					GameObject g = GameDatabase.Instance.GetModel(OakModels + part.Key); g.SetActive(true); g.transform.SetParent(oak.transform, false);
					foreach (Collider c in g.GetComponentsInChildren<Collider>(true)) DestroyImmediate(c);
					foreach (Transform t in g.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = Layer;
					foreach (MeshFilter mf in g.GetComponentsInChildren<MeshFilter>(true)) { MeshRenderer r = mf.GetComponent<MeshRenderer>() ?? mf.gameObject.AddComponent<MeshRenderer>(); r.enabled = true; r.sharedMaterial = part.Value; }   // Parallax draws its models itself: they may come without a renderer
					MeshFilter f = g.GetComponentInChildren<MeshFilter>();
					if (part.Value == bark) trunk = f.sharedMesh; else treeTop = f.sharedMesh.bounds.max.y;
				}
				return oak;
			}

			// a wood of oaks 17 m apart round the flock's home, 1.1 to 1.95 times the model as Parallax stands them
			void Wood(bool on)
			{
				if (!on) { if (wood != null) wood.SetActive(false); return; }
				if (wood == null)
				{
					GameObject oak = Oak();
					if (oak == null) { trees = false; status = "Parallax's trees could not be read."; return; }
					wood = new GameObject("kfWood"); wood.transform.SetParent(stage.transform, false);
					var rnd = new System.Random(3);
					for (float x = -150f; x <= 150f; x += 17f)
						for (float y = -150f; y <= 150f; y += 17f)
						{
							Vector3 at = new Vector3(x + 10f * (float)rnd.NextDouble() - 5f, 0f, y + 10f * (float)rnd.NextDouble() - 5f);
							Quaternion turn = Quaternion.Euler(0f, 360f * (float)rnd.NextDouble(), 0f); float s = 1.1f + 0.85f * (float)rnd.NextDouble();
							if (new Vector2(at.x, at.z).magnitude > 150f) continue;
							GameObject t = Instantiate(oak, wood.transform, false); t.transform.localPosition = at; t.transform.localRotation = turn; t.transform.localScale = Vector3.one * s;
							treeAt.Add(Upright * Matrix4x4.TRS(at, turn, Vector3.one * s));
						}
					Debug.Log("[KerbinFauna] editor wood: " + treeAt.Count + " oaks of " + oak.GetComponentsInChildren<MeshRenderer>(true).Length + " parts, " + (trunk != null ? trunk.vertexCount : 0) + " trunk vertices, " + treeTop.ToString("F1") + " m tall at scale 1");
					Destroy(oak);
				}
				wood.SetActive(true);
				wood.transform.localPosition = new Vector3(-mid.x, Lifted, -mid.y);   // as the swarm is drawn (Swarm)
			}

			// branches to land on, as FaunaWorld.NewFlock finds them in Parallax's trees: the nearest trees' perch spots 1.5 m up or more
			int Perch(Vector2 c, float radius, Vector3[] into)
			{
				if (!trees || trunk == null) return 0;
				if (!bakedPerches.TryGetValue(trunk, out Vector3[] local)) bakedPerches[trunk] = local = BirdFlock.BakePerches(trunk, 0.25f);
				var spots = treeAt.Where(m => ((Vector2)m.GetColumn(3) - c).magnitude < radius).OrderBy(m => ((Vector2)m.GetColumn(3) - c).sqrMagnitude).Take(Mathf.Max(60, into.Length / 30))
					.Select(m => local.Select(l => m.MultiplyPoint3x4(l)).Where(q => q.z >= 1.5f).ToArray()).Where(a => a.Length > 0).ToList();
				return BirdFlock.SpreadPerches(spots, Mathf.Max((float)def.Length * 1.5f, 0.25f), into, new System.Random(7));
			}
			float Canopy(Vector2 c, float radius) => trees ? treeAt.Where(m => ((Vector2)m.GetColumn(3) - c).magnitude < radius).Select(m => m.MultiplyPoint3x4(new Vector3(0f, treeTop, 0f)).z).DefaultIfEmpty(0f).Max() : 0f;

			// ---- under water: a swimmer is shown as KSP draws the sea (UnderwaterFog.cginc's fog, from the ocean world it lives on), the surface overhead ----
			GameObject surface;
			void Water(bool under)
			{
				Shader.SetGlobalVector("_LocalCameraDir", new Vector4(0f, 1f, 0f, under ? 1f : 0f));
				if (surface != null) surface.SetActive(under);
				if (!under) return;
				CelestialBody b = Worlds().FirstOrDefault(x => x.bodyName == looking && x.ocean) ?? Planetarium.fetch.Home;
				Fog(b); Shader.SetGlobalFloat("_UnderwaterMaxAlphaFog", 0f);   // not the dark KSP adds far away: seabed and surface end in it, a black band between them
				Shader.SetGlobalVector("_LocalCameraPos", cam.transform.position);
				cam.backgroundColor = b.oceanFogColorStart;   // what the fog turns everything far into
				if (surface == null)
				{
					var m = new Material(Creature() ?? Shader.Find("Standard")) { color = new Color(0.75f, 0.92f, 1f) }; m.SetFloat("_Glossiness", 0f); woodOwn.Add(m);
					surface = Shape(PrimitiveType.Quad, m, Vector3.zero, new Vector3(4000f, 4000f, 1f), stage); surface.transform.localRotation = Quaternion.Euler(-90f, 0f, 0f);   // facing down
				}
				surface.transform.localPosition = Vector3.up * (fishes != null ? Lifted : (float)def.Stats.SwimDepth);   // the school's sea level; a single swimmer its depth under it
			}

			static void Fog(CelestialBody b)   // as KSP's UnderwaterFog sets it for a world
			{
				Shader.SetGlobalColor("_UnderwaterFogColor", b.oceanFogColorStart); Shader.SetGlobalFloat("_UnderwaterMinAlphaFogDistance", b.oceanMinAlphaFogDistance);
				Shader.SetGlobalFloat("_UnderwaterMaxAlbedoFog", b.oceanMaxAlbedoFog); Shader.SetGlobalFloat("_UnderwaterMaxAlphaFog", b.oceanMaxAlphaFog);
				Shader.SetGlobalFloat("_UnderwaterAlbedoDistanceScalar", b.oceanAlbedoDistanceScalar); Shader.SetGlobalFloat("_UnderwaterAlphaDistanceScalar", b.oceanAlphaDistanceScalar);
			}

			void ClearStage()
			{
				Water(false); if (Planetarium.fetch?.Home != null) Fog(Planetarium.fetch.Home);   // KSP's own, as at the menu
				foreach (Object o in woodOwn) if (o != null) Destroy(o);
				woodOwn.Clear(); treeAt.Clear(); wood = surface = null; trunk = null; trees = false;
			}
		}
	}
}
