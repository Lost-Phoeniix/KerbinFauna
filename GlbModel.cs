using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using EdyCommonTools;
using KerbinFauna.Logic;
using UnityEngine;

namespace KerbinFauna
{
	// A .glb file (binary glTF 2.0: what Sketchfab and Blender export) read at run time into the same kind of prefab a bundle holds:
	// skinned meshes, colour textures, a legacy Animation with its clips. KSP brings the JSON reader. Unity only otherwise, so
	// work/kk/unity's KFGlbCheck runs the same file over every model there.
	// glTF is right-handed with the front on +Z, Unity left-handed: x is mirrored (positions, rotations, winding).
	public sealed class GlbModel
	{
		/// <summary>A clip cut out of a longer one: seconds of `From`.</summary>
		public struct Cut { public string Name, From; public float Start, End; }

		public GameObject Prefab;
		public string Title = "", Author = "", Licence = "", Source = "";   // what the file says about itself (Sketchfab writes all four)
		public readonly List<string> Clips = new List<string>(), Parts = new List<string>(), Notes = new List<string>();   // Notes: plain words for the creator
		public int Triangles, Shown;   // in the file, and drawn (Reduce)
		public int Asked = int.MaxValue;
		Mesh[] whole, fewer;

		static Transform shelf;   // inactive: what stands on it is a prefab, a copy of it wakes up

		Hashtable doc;
		byte[] file;
		int bin;
		GameObject[] nodes;
		Shader shader;
		readonly Dictionary<int, Texture2D> textures = new Dictionary<int, Texture2D>();
		readonly Dictionary<int, Material> materials = new Dictionary<int, Material>();

		/// <param name="only">clips to build (null: all); cuts are built from any clip</param>
		/// <param name="hide">parts left out (a backdrop, a ground plane)</param>
		/// <exception cref="Exception">the message says in plain words why the file can't be used</exception>
		public static GlbModel Load(string path, Shader shader, ICollection<string> only = null, IList<Cut> cuts = null, ICollection<string> hide = null)
		{
			var m = new GlbModel { file = File.ReadAllBytes(path), shader = shader };
			try { m.Read(Path.GetFileNameWithoutExtension(path), only, cuts, hide); }
			catch (Exception e)
			{
				m.Dispose();
				if (e is IndexOutOfRangeException || e is ArgumentException || e is NullReferenceException || e is InvalidCastException || e is OverflowException) throw new InvalidDataException("This file is damaged or not a valid .glb model.", e);
				throw;
			}
			m.file = null; m.doc = null;
			return m;
		}

		/// <summary>One of the mod's own models (a bundle's) for the editor's variants: a copy with its own materials (a tint changes only
		/// these), its meshes and clips borrowed from the bundle and never destroyed here.</summary>
		public static GlbModel FromPrefab(GameObject asset, string title)
		{
			var m = new GlbModel { Title = title, borrowed = true };
			m.Prefab = UnityEngine.Object.Instantiate(asset, Shelf(), false); m.Prefab.name = asset.name;
			foreach (Renderer r in m.Prefab.GetComponentsInChildren<Renderer>(true))
				r.sharedMaterials = Array.ConvertAll(r.sharedMaterials, x => { if (x == null) return null; var c = new Material(x); m.materials[m.materials.Count] = c; return c; });
			Animation a = m.Prefab.GetComponent<Animation>();
			if (a != null) foreach (AnimationState s in a) m.Clips.Add(s.name);
			foreach (SkinnedMeshRenderer r in m.Prefab.GetComponentsInChildren<SkinnedMeshRenderer>(true)) if (r.sharedMesh != null) m.Triangles += r.sharedMesh.triangles.Length / 3;
			foreach (MeshFilter f in m.Prefab.GetComponentsInChildren<MeshFilter>(true)) if (f.sharedMesh != null) m.Triangles += f.sharedMesh.triangles.Length / 3;
			m.Shown = m.Triangles;
			return m;
		}
		bool borrowed;

		static Transform Shelf()
		{
			if (shelf == null)
			{
				var s = new GameObject("KerbinFauna glb models");
				s.SetActive(false);
				if (Application.isPlaying) UnityEngine.Object.DontDestroyOnLoad(s);
				shelf = s.transform;
			}
			return shelf;
		}

		/// <summary>Draws the model with at most this many triangles (int.MaxValue: all of them); again from the whole model each time.</summary>
		public void Reduce(int triangles)
		{
			Drop(); Asked = triangles; Shown = Triangles;
			if (triangles >= Triangles || borrowed) return;   // ours are drawn as made
			Mesh[][] m = Lods.Build(Prefab, new[] { Math.Max(triangles, 1) / (double)Triangles }, true);
			if (m == null) return;
			whole = m[0]; fewer = m[1]; Lods.Apply(Prefab, fewer); Shown = Lods.Triangles(fewer);
		}
		void Drop()
		{
			if (fewer == null) return;
			Lods.Apply(Prefab, whole); foreach (Mesh m in fewer) if (m != null) UnityEngine.Object.DestroyImmediate(m);
			fewer = null;
		}

		public void Dispose()
		{
			if (Prefab != null && borrowed) UnityEngine.Object.DestroyImmediate(Prefab);   // the copy; its meshes and clips are the bundle's
			else if (Prefab != null)
			{
				Drop();
				foreach (SkinnedMeshRenderer r in Prefab.GetComponentsInChildren<SkinnedMeshRenderer>(true)) UnityEngine.Object.DestroyImmediate(r.sharedMesh);
				foreach (MeshFilter f in Prefab.GetComponentsInChildren<MeshFilter>(true)) UnityEngine.Object.DestroyImmediate(f.sharedMesh);
				Animation a = Prefab.GetComponent<Animation>();
				if (a != null) foreach (string c in Clips) { AnimationClip clip = a.GetClip(c); if (clip != null) UnityEngine.Object.DestroyImmediate(clip); }
				UnityEngine.Object.DestroyImmediate(Prefab);
			}
			foreach (Texture2D t in textures.Values) if (t != null) UnityEngine.Object.DestroyImmediate(t);
			foreach (Material t in materials.Values) UnityEngine.Object.DestroyImmediate(t);
		}

		void Read(string name, ICollection<string> only, IList<Cut> cuts, ICollection<string> hide)
		{
			if (file.Length < 20 || BitConverter.ToUInt32(file, 0) != 0x46546C67) throw new InvalidDataException("This is not a .glb file. Export it from Blender with File > Export > glTF 2.0, format \"glTF Binary (.glb)\".");
			if (BitConverter.ToUInt32(file, 4) != 2) throw new InvalidDataException("This .glb is an old version 1 file. Open it in Blender and export it again.");
			int len = BitConverter.ToInt32(file, 12);
			CultureInfo was = Thread.CurrentThread.CurrentCulture;
			try
			{
				Thread.CurrentThread.CurrentCulture = CultureInfo.InvariantCulture;   // MiniJSON parses numbers by the player's: "0.5" is 5 in German
				doc = MiniJSON.jsonDecode(Encoding.UTF8.GetString(file, 20, len)) as Hashtable;
			}
			finally { Thread.CurrentThread.CurrentCulture = was; }
			if (doc == null) throw new InvalidDataException("This file is damaged or not a valid .glb model.");
			bin = 20 + len + 8;
			foreach (object x in List(doc, "extensionsRequired"))
				if ((string)x == "KHR_draco_mesh_compression" || (string)x == "EXT_meshopt_compression") throw new InvalidDataException("This model is compressed (" + x + "), which can't be read here. Open it in Blender and export it again with compression off.");
			var about = Obj(Obj(doc, "asset"), "extras");
			Title = Str(about, "title"); Author = Str(about, "author"); Licence = Str(about, "license"); Source = Str(about, "source");

			Prefab = new GameObject(name);
			Prefab.transform.SetParent(Shelf(), false);

			// the node tree; names unique and free of slashes: clips find their bones by path
			ArrayList list = List(doc, "nodes");
			nodes = new GameObject[list.Count];
			var used = new HashSet<string>();
			for (int i = 0; i < list.Count; i++) nodes[i] = new GameObject(Unique(Clean(Str(list[i], "name"), "node"), used));
			for (int i = 0; i < list.Count; i++) foreach (object c in List(list[i], "children")) nodes[Int(c)].transform.SetParent(nodes[i].transform, false);
			for (int i = 0; i < list.Count; i++)
			{
				Transform t = nodes[i].transform;
				if (t.parent == null) t.SetParent(Prefab.transform, false);
				float[] f = Floats(list[i], "matrix");
				if (f != null)
				{
					var x = Mirror(f, 0);
					t.localPosition = x.GetColumn(3); t.localRotation = x.rotation; t.localScale = x.lossyScale;
					continue;
				}
				f = Floats(list[i], "translation"); if (f != null) t.localPosition = new Vector3(-f[0], f[1], f[2]);
				f = Floats(list[i], "rotation"); if (f != null) t.localRotation = new Quaternion(f[0], -f[1], -f[2], f[3]);
				f = Floats(list[i], "scale"); if (f != null) t.localScale = new Vector3(f[0], f[1], f[2]);
			}

			bool skinned = false, morphs = false;
			for (int i = 0; i < list.Count; i++)
			{
				if (!Has(list[i], "mesh")) continue;
				Parts.Add(nodes[i].name);
				if (hide != null && hide.Contains(nodes[i].name)) continue;
				object mesh = List(doc, "meshes")[Int(Get(list[i], "mesh"))];
				foreach (object p in List(mesh, "primitives")) morphs |= Has(p, "targets");
				object skin = Has(list[i], "skin") ? List(doc, "skins")[Int(Get(list[i], "skin"))] : null;
				skinned |= skin != null;
				Build(nodes[i], mesh, skin);
			}
			Finish();
			Shown = Triangles;
			if (Triangles == 0) throw new InvalidDataException("There is no visible mesh in this file.");
			if (!skinned) Notes.Add("This model has no skeleton: its parts can move, but nothing bends.");
			if (morphs) Notes.Add("Shape-key animation (faces, breathing) is not supported and was left out.");
			Animate(only, cuts);
			if (Clips.Count == 0 && only == null) Notes.Add("This model has no animations: it will stand and slide. Look for a version that says \"animated\".");
		}

		// ---- meshes ----

		void Build(GameObject node, object mesh, object skin)
		{
			var pos = new List<Vector3>(); var nor = new List<Vector3>(); var uv = new List<Vector2>(); var bw = new List<BoneWeight>();
			var subs = new List<int[]>(); var mats = new List<Material>();
			var from = new Dictionary<int, int>();   // POSITION accessor -> its first vertex here: parts of a mesh often share one vertex list
			bool normals = true;
			foreach (object p in List(mesh, "primitives"))
			{
				if (Has(p, "mode") && Int(Get(p, "mode")) != 4) continue;   // lines and points
				object at = Get(p, "attributes");
				int key = Int(Get(at, "POSITION"));
				if (!from.TryGetValue(key, out int first))
				{
					from[key] = first = pos.Count;
					float[] v = Accessor(key, 3);
					int n = v.Length / 3;
					for (int i = 0; i < n; i++) pos.Add(new Vector3(-v[3 * i], v[3 * i + 1], v[3 * i + 2]));
					float[] q = Has(at, "NORMAL") ? Accessor(Int(Get(at, "NORMAL")), 3) : null;
					normals &= q != null;
					for (int i = 0; i < n; i++) nor.Add(q == null ? Vector3.up : new Vector3(-q[3 * i], q[3 * i + 1], q[3 * i + 2]));
					float[] u = Has(at, "TEXCOORD_0") ? Accessor(Int(Get(at, "TEXCOORD_0")), 2) : null;
					for (int i = 0; i < n; i++) uv.Add(u == null ? Vector2.zero : new Vector2(u[2 * i], 1f - u[2 * i + 1]));
					float[] j = skin != null && Has(at, "JOINTS_0") ? Accessor(Int(Get(at, "JOINTS_0")), 4, true) : null, w = j != null ? Accessor(Int(Get(at, "WEIGHTS_0")), 4) : null;
					for (int i = 0; i < n; i++)
					{
						float sum = w == null ? 0f : w[4 * i] + w[4 * i + 1] + w[4 * i + 2] + w[4 * i + 3];
						bw.Add(sum < 0.01f ? new BoneWeight() : new BoneWeight
						{
							boneIndex0 = (int)j[4 * i], boneIndex1 = (int)j[4 * i + 1], boneIndex2 = (int)j[4 * i + 2], boneIndex3 = (int)j[4 * i + 3],
							weight0 = w[4 * i] / sum, weight1 = w[4 * i + 1] / sum, weight2 = w[4 * i + 2] / sum, weight3 = w[4 * i + 3] / sum
						});
					}
				}
				float[] ix = Has(p, "indices") ? Accessor(Int(Get(p, "indices")), 1, true) : null;
				int count = (ix != null ? ix.Length : pos.Count - first) / 3 * 3;
				var tri = new int[count];
				for (int i = 0; i < count; i += 3)
				{
					tri[i] = first + (ix == null ? i : (int)ix[i]); tri[i + 1] = first + (ix == null ? i + 2 : (int)ix[i + 2]); tri[i + 2] = first + (ix == null ? i + 1 : (int)ix[i + 1]);
				}
				subs.Add(tri); mats.Add(MaterialOf(p)); Triangles += count / 3;
			}
			if (subs.Count == 0) return;
			if (skin != null) AttachLoose(subs, bw, node.name);
			var m = new Mesh { name = node.name, indexFormat = pos.Count > 65535 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16 };
			m.SetVertices(pos); m.SetNormals(nor); m.SetUVs(0, uv);
			if (skin != null) m.boneWeights = bw.ToArray();
			m.subMeshCount = subs.Count;
			for (int i = 0; i < subs.Count; i++) m.SetTriangles(subs[i], i);
			if (!normals) m.RecalculateNormals();
			m.RecalculateBounds();
			if (skin == null)
			{
				node.AddComponent<MeshFilter>().sharedMesh = m;
				node.AddComponent<MeshRenderer>().sharedMaterials = mats.ToArray();
				return;
			}
			// glTF: a skinned mesh stands where its bones are, whatever its own node says: it goes straight under the root
			ArrayList joints = List(skin, "joints");
			var bones = new Transform[joints.Count]; var binds = new Matrix4x4[joints.Count];
			float[] inv = Has(skin, "inverseBindMatrices") ? Accessor(Int(Get(skin, "inverseBindMatrices")), 16) : null;
			for (int i = 0; i < bones.Length; i++) { bones[i] = nodes[Int(joints[i])].transform; binds[i] = inv != null ? Mirror(inv, 16 * i) : Matrix4x4.identity; }
			m.bindposes = binds;
			var go = new GameObject(node.name + " skin");
			go.transform.SetParent(Prefab.transform, false);
			var sr = go.AddComponent<SkinnedMeshRenderer>();
			sr.sharedMesh = m; sr.bones = bones; sr.sharedMaterials = mats.ToArray();
			sr.updateWhenOffscreen = true;   // its drawn bounds follow the pose
		}

		// vertices on no bone at all hang still while the body moves (five of the mod's own models had such jaws and claws): each takes
		// the bones of a neighbour that has some
		void AttachLoose(List<int[]> subs, List<BoneWeight> bw, string part)
		{
			bool more = true; int fixedUp = 0;
			while (more)
			{
				more = false;
				foreach (int[] t in subs)
					for (int i = 0; i < t.Length; i += 3)
						for (int k = 0; k < 3; k++)
						{
							int a = t[i + k], b = t[i + (k + 1) % 3];
							if ((bw[a].weight0 + bw[a].weight1 + bw[a].weight2 + bw[a].weight3 > 0f) == (bw[b].weight0 + bw[b].weight1 + bw[b].weight2 + bw[b].weight3 > 0f)) continue;
							if (bw[a].weight0 + bw[a].weight1 + bw[a].weight2 + bw[a].weight3 > 0f) bw[b] = bw[a]; else bw[a] = bw[b];
							fixedUp++; more = true;
						}
			}
			int left = 0;
			for (int i = 0; i < bw.Count; i++) if (bw[i].weight0 + bw[i].weight1 + bw[i].weight2 + bw[i].weight3 <= 0f) { bw[i] = new BoneWeight { weight0 = 1f }; left++; }
			if (fixedUp + left > 0) Notes.Add("\"" + part + "\": " + (fixedUp + left) + " points were on no bone and have been attached" + (left > 0 ? "; check that no piece stays behind when it moves." : "."));
		}

		Material MaterialOf(object primitive)
		{
			int i = Has(primitive, "material") ? Int(Get(primitive, "material")) : -1;
			if (materials.TryGetValue(i, out Material m)) return m;
			materials[i] = m = new Material(shader) { enableInstancing = true };
			m.SetFloat("_Glossiness", 0.15f); m.SetFloat("_Metallic", 0f);
			if (i < 0) return m;
			object def = List(doc, "materials")[i], pbr = Get(def, "pbrMetallicRoughness"), old = Get(Get(def, "extensions"), "KHR_materials_pbrSpecularGlossiness");
			m.name = Str(def, "name");
			float[] c = Floats(old, "diffuseFactor") ?? Floats(pbr, "baseColorFactor");
			string see = Has(def, "alphaMode") ? Str(def, "alphaMode") : "OPAQUE"; Color tint = c != null ? new Color(c[0], c[1], c[2], 1f).gamma : Color.white;
			if (see != "OPAQUE")   // shortcut: half see-through is drawn as a hole or solid, until a model needs real glass
			{
				m.EnableKeyword("_ALPHATEST_ON"); m.SetFloat("_Cutoff", see == "MASK" && Has(def, "alphaCutoff") ? Mathf.Clamp((float)(double)Get(def, "alphaCutoff"), 0.01f, 1f) : 0.5f);
				if (c != null) tint.a = c[3];
			}
			m.color = tint;
			if (Has(def, "doubleSided") && (bool)Get(def, "doubleSided")) m.SetFloat("_Cull", 0f);   // fins and wings are often single sheets
			Texture2D t = TextureOf(Get(old, "diffuseTexture") ?? Get(pbr, "baseColorTexture"));
			if (t != null) m.mainTexture = t;
			if (Has(pbr, "roughnessFactor")) m.SetFloat("_Glossiness", Mathf.Min(0.5f, 1f - (float)(double)Get(pbr, "roughnessFactor")));   // skin, not chrome
			float[] e = Floats(def, "emissiveFactor");
			if (e != null && e[0] + e[1] + e[2] > 0f)
			{
				m.EnableKeyword("_EMISSION"); m.SetColor("_EmissionColor", new Color(e[0], e[1], e[2]).gamma);
				Texture2D g = TextureOf(Get(def, "emissiveTexture"));
				if (g != null) m.SetTexture("_EmissionMap", g);
			}
			return m;
		}

		Texture2D TextureOf(object info)
		{
			if (!Has(info, "index")) return null;
			object def = List(doc, "textures")[Int(Get(info, "index"))];
			if (!Has(def, "source")) { Notes.Add("A texture has a format this reader doesn't know; export it as PNG or JPEG."); return null; }
			int i = Int(Get(def, "source"));
			if (textures.TryGetValue(i, out Texture2D t)) return t;
			object img = List(doc, "images")[i];
			t = new Texture2D(2, 2, TextureFormat.RGBA32, true);
			textures[i] = t;
			bool ok = false;
			if (Has(img, "bufferView"))
			{
				object view = List(doc, "bufferViews")[Int(Get(img, "bufferView"))];
				var data = new byte[Int(Get(view, "byteLength"))];
				Buffer.BlockCopy(file, bin + (Has(view, "byteOffset") ? Int(Get(view, "byteOffset")) : 0), data, 0, data.Length);
				ok = t.LoadImage(data);
			}
			if (!ok) { UnityEngine.Object.DestroyImmediate(t); textures[i] = null; Notes.Add("A texture could not be read; export it as PNG or JPEG inside the .glb."); return null; }
			return t;
		}

		// the ground between a texture's pieces takes their colours (Logic/Padding.cs), then it goes to the graphics card
		void Finish()
		{
			var uses = new List<KeyValuePair<Material, KeyValuePair<float[], int[]>>>();
			foreach (Renderer r in Prefab.GetComponentsInChildren<Renderer>(true))
			{
				Mesh m = r is SkinnedMeshRenderer s ? s.sharedMesh : r.GetComponent<MeshFilter>().sharedMesh; float[] uv = Lods.Flat(m.uv); Material[] mats = r.sharedMaterials;
				if (uv.Length > 0) for (int k = 0; k < mats.Length; k++) uses.Add(new KeyValuePair<Material, KeyValuePair<float[], int[]>>(mats[k], new KeyValuePair<float[], int[]>(uv, m.GetTriangles(k))));
			}
			foreach (Texture2D t in textures.Values)
			{
				if (t == null) continue;
				bool[] free = Padding.Unused(uses.FindAll(u => u.Key.mainTexture == t || u.Key.GetTexture("_EmissionMap") == t).ConvertAll(u => u.Value));
				if (free != null)
				{
					Color32[] c = t.GetPixels32(); var px = new byte[4 * c.Length];
					for (int i = 0, p = 0; i < c.Length; i++) { px[p++] = c[i].r; px[p++] = c[i].g; px[p++] = c[i].b; px[p++] = c[i].a; }
					Padding.Fill(px, t.width, t.height, free);
					for (int i = 0, p = 0; i < c.Length; i++, p += 4) c[i] = new Color32(px[p], px[p + 1], px[p + 2], px[p + 3]);
					t.SetPixels32(c); t.Apply(true);
				}
				if (t.width % 4 == 0 && t.height % 4 == 0) t.Compress(true);
				t.Apply(false, true);   // the copy in main memory goes
			}
		}

		// ---- animation ----

		sealed class Channel { public Transform Node; public string Path; public int Size; public float[] T, V; public bool Step; }

		void Animate(ICollection<string> only, IList<Cut> cuts)
		{
			ArrayList anims = List(doc, "animations");
			if (anims.Count == 0) return;
			var all = new List<KeyValuePair<string, List<Channel>>>();
			var used = new HashSet<string>(); var moved = new Dictionary<string, Channel>();   // every bone any clip moves: the others hold it still
			foreach (object a in anims)
			{
				string n = Str(a, "name"); n = n.Substring(n.LastIndexOf('|') + 1);   // Blender: "rig|walk"
				var ch = new List<Channel>();
				ArrayList samplers = List(a, "samplers");
				foreach (object c in List(a, "channels"))
				{
					object target = Get(c, "target"); string path = Str(target, "path");
					if (!Has(target, "node") || path == "weights") continue;
					object s = samplers[Int(Get(c, "sampler"))];
					int size = path == "rotation" ? 4 : 3;
					string how = Str(s, "interpolation");
					var x = new Channel { Node = nodes[Int(Get(target, "node"))].transform, Path = path, Size = size, Step = how == "STEP", T = Accessor(Int(Get(s, "input")), 1), V = Accessor(Int(Get(s, "output")), size) };
					if (x.T.Length == 0) continue;
					if (how == "CUBICSPLINE")   // shortcut: its keys joined by straight lines, read the tangents too if a smooth-keyed model looks jerky
					{
						var v = new float[x.T.Length * size];
						for (int k = 0; k < x.T.Length; k++) Array.Copy(x.V, (3 * k + 1) * size, v, k * size, size);
						x.V = v;
					}
					ch.Add(x); moved[x.Node.name + "/" + path] = x;
				}
				if (ch.Count > 0) all.Add(new KeyValuePair<string, List<Channel>>(Unique(Clean(n, "clip"), used), ch));
			}
			if (all.Count == 0) return;
			Animation anim = Prefab.AddComponent<Animation>();
			anim.playAutomatically = false;
			foreach (var kv in all) if (only == null || only.Contains(kv.Key)) Add(anim, kv.Key, kv.Value, moved, 0f, float.MaxValue);
			if (cuts != null)
				foreach (Cut c in cuts)
				{
					int i = all.FindIndex(x => x.Key == c.From);
					if (i < 0 || c.End <= c.Start || string.IsNullOrEmpty(c.Name) || anim.GetClip(c.Name) != null) { Notes.Add("The cut \"" + c.Name + "\" could not be made (check its clip, start and end)."); continue; }
					if (only == null || only.Contains(c.Name)) Add(anim, c.Name, all[i].Value, moved, c.Start, c.End);
				}
		}

		void Add(Animation anim, string name, List<Channel> channels, Dictionary<string, Channel> moved, float start, float end)
		{
			float last = 0f, first = float.MaxValue;
			foreach (Channel c in channels) { last = Mathf.Max(last, c.T[c.T.Length - 1]); if (c.T.Length > 1) first = Mathf.Min(first, c.T[0]); }
			start = Mathf.Max(start, Mathf.Min(first, last)); end = Mathf.Min(end, last);   // an export that starts late has no dead time before it
			if (end - start < 0.01f) end = start + 0.01f;
			var clip = new AnimationClip { name = name, legacy = true, wrapMode = WrapMode.Loop };
			var have = new HashSet<string>();
			foreach (Channel c in channels) { have.Add(c.Node.name + "/" + c.Path); Curves(clip, c, start, end); }
			foreach (var kv in moved)
			{
				if (have.Contains(kv.Key)) continue;
				Transform t = kv.Value.Node; Vector3 p = t.localPosition, s = t.localScale; Quaternion q = t.localRotation;
				// in glTF's frame, as Curves mirrors it
				Curves(clip, new Channel { Node = t, Path = kv.Value.Path, Size = kv.Value.Size, T = new[] { 0f }, V = kv.Value.Path == "rotation" ? new[] { q.x, -q.y, -q.z, q.w } : kv.Value.Path == "scale" ? new[] { s.x, s.y, s.z } : new[] { -p.x, p.y, p.z } }, start, end);
			}
			anim.AddClip(clip, name);
			Clips.Add(name);
		}

		static readonly string[] axes = { ".x", ".y", ".z", ".w" };

		void Curves(AnimationClip clip, Channel c, float start, float end)
		{
			string path = c.Node.name;
			for (Transform t = c.Node.parent; t != null && t != Prefab.transform; t = t.parent) path = t.name + "/" + path;
			// the keys inside the span, with one at each end of it
			var times = new List<float> { start }; var values = new List<float[]> { At(c, start) };
			for (int i = 0; i < c.T.Length; i++)
				if (c.T[i] > start + 1e-4f && c.T[i] < end - 1e-4f) { times.Add(c.T[i]); var v = new float[c.Size]; Array.Copy(c.V, i * c.Size, v, 0, c.Size); values.Add(v); }
			times.Add(end); values.Add(At(c, end));
			bool rot = c.Path == "rotation";
			for (int i = 0; i < values.Count; i++)
			{
				float[] v = values[i];
				if (rot)
				{
					v[1] = -v[1]; v[2] = -v[2];
					if (i > 0 && v[0] * values[i - 1][0] + v[1] * values[i - 1][1] + v[2] * values[i - 1][2] + v[3] * values[i - 1][3] < 0f) for (int k = 0; k < 4; k++) v[k] = -v[k];   // the short way round
				}
				else if (c.Path == "translation") v[0] = -v[0];
			}
			string prop = rot ? "localRotation" : c.Path == "scale" ? "localScale" : "localPosition";
			int n = times.Count;
			for (int k = 0; k < c.Size; k++)
			{
				bool still = true;
				for (int i = 1; i < n && still; i++) still = Mathf.Abs(values[i][k] - values[0][k]) < 1e-6f;
				Keyframe[] keys;
				if (still) keys = new[] { new Keyframe(0f, values[0][k], 0f, 0f), new Keyframe(end - start, values[0][k], 0f, 0f) };
				else
				{
					keys = new Keyframe[n];
					for (int i = 0; i < n; i++)
					{
						float into = i == 0 ? 0f : (values[i][k] - values[i - 1][k]) / (times[i] - times[i - 1]), outOf = i == n - 1 ? 0f : (values[i + 1][k] - values[i][k]) / (times[i + 1] - times[i]);
						keys[i] = c.Step ? new Keyframe(times[i] - start, values[i][k], float.PositiveInfinity, float.PositiveInfinity) : new Keyframe(times[i] - start, values[i][k], i == 0 ? outOf : into, i == n - 1 ? into : outOf);
					}
				}
				clip.SetCurve(path, typeof(Transform), prop + axes[k], new AnimationCurve(keys));
			}
		}

		static float[] At(Channel c, float t)
		{
			int i = Array.BinarySearch(c.T, t);
			if (i < 0) i = ~i - 1;   // the key before t
			var v = new float[c.Size];
			int a = Mathf.Clamp(i, 0, c.T.Length - 1), b = Mathf.Min(a + 1, c.T.Length - 1);
			float f = c.Step || a == b || i < 0 ? 0f : Mathf.Clamp01((t - c.T[a]) / (c.T[b] - c.T[a])), flip = 1f;
			if (c.Path == "rotation") { float dot = 0f; for (int k = 0; k < 4; k++) dot += c.V[a * 4 + k] * c.V[b * 4 + k]; if (dot < 0f) flip = -1f; }
			for (int k = 0; k < c.Size; k++) v[k] = c.V[a * c.Size + k] * (1f - f) + c.V[b * c.Size + k] * f * flip;
			return v;
		}

		// ---- the file's numbers ----

		static readonly int[] sizes = { 1, 1, 2, 2, 0, 4, 4 };   // bytes of component types 5120-5126

		// an accessor as floats; whole: as they are (bone numbers, indices), else normalised ones are scaled to 0..1 / -1..1
		float[] Accessor(int index, int size, bool whole = false)
		{
			object a = List(doc, "accessors")[index];
			int count = Int(Get(a, "count")), type = Int(Get(a, "componentType")), bytes = sizes[type - 5120];
			var r = new float[count * size];
			if (Has(a, "sparse")) throw new InvalidDataException("This file uses \"sparse\" data, which can't be read here. Open it in Blender and export it again.");
			if (!Has(a, "bufferView")) return r;   // glTF: zeros
			object view = List(doc, "bufferViews")[Int(Get(a, "bufferView"))];
			int at = bin + (Has(view, "byteOffset") ? Int(Get(view, "byteOffset")) : 0) + (Has(a, "byteOffset") ? Int(Get(a, "byteOffset")) : 0);
			int stride = Has(view, "byteStride") ? Int(Get(view, "byteStride")) : bytes * size;
			bool norm = !whole && Get(a, "normalized") is bool b && b;
			for (int i = 0; i < count; i++, at += stride)
				for (int k = 0; k < size; k++)
				{
					int p = at + k * bytes; float v;
					switch (type)
					{
						case 5120: v = (sbyte)file[p]; if (norm) v = Mathf.Max(v / 127f, -1f); break;
						case 5121: v = file[p]; if (norm) v /= 255f; break;
						case 5122: v = BitConverter.ToInt16(file, p); if (norm) v = Mathf.Max(v / 32767f, -1f); break;
						case 5123: v = BitConverter.ToUInt16(file, p); if (norm) v /= 65535f; break;
						case 5125: v = BitConverter.ToUInt32(file, p); break;   // exact up to 16.7 million vertices
						default: v = BitConverter.ToSingle(file, p); break;
					}
					r[i * size + k] = v;
				}
			return r;
		}

		static Matrix4x4 Mirror(float[] f, int at)
		{
			var m = new Matrix4x4();
			for (int c = 0; c < 4; c++) for (int r = 0; r < 4; r++) m[r, c] = f[at + c * 4 + r] * (r == 0 ? -1f : 1f) * (c == 0 ? -1f : 1f);
			return m;
		}

		static readonly ArrayList none = new ArrayList();
		static object Get(object o, string k) => (o as Hashtable)?[k];
		static bool Has(object o, string k) => Get(o, k) != null;
		static Hashtable Obj(object o, string k) => Get(o, k) as Hashtable;
		static ArrayList List(object o, string k) => Get(o, k) as ArrayList ?? none;
		static string Str(object o, string k) => Get(o, k) as string ?? "";
		static int Int(object o) => (int)(double)o;
		static float[] Floats(object o, string k)
		{
			if (!(Get(o, k) is ArrayList l)) return null;
			var r = new float[l.Count];
			for (int i = 0; i < r.Length; i++) r[i] = (float)(double)l[i];
			return r;
		}

		// what a name may not hold: the path separator, and what a KSP config file reads as its own
		static string Clean(string s, string empty)
		{
			foreach (char c in "/\\{}=,\t\r\n") s = s.Replace(c, '_');
			s = s.Trim();
			return s.Length > 0 ? s : empty;
		}

		static string Unique(string s, HashSet<string> used)
		{
			string r = s;
			for (int k = 2; !used.Add(r); k++) r = s + " " + k;
			return r;
		}
	}
}
