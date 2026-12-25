// One-click Honey Select 2 Studio item builder for the LIGHTBOUND penthouse.
// Unity 2018.4.11f1 (the engine version HS2 runs on). Menu: Penthouse > Build zipmod.
//
// Input  : Assets/Penthouse/Source/penthouse.fbx (1 unit = 1 m, Y up, floor at y=0,
//          origin at the character spot), Source/textures/PH_<Material>_{albedo,normal,
//          metallicsmoothness,emission}.png, optional Source/lights_unity.json,
//          Source/materials_unity.json, Source/mod_settings.json.
// Output : <project>/Build/<outputFileName>.zipmod  (put it into HS2's "mods" folder).
//
// The zipmod holds two Studio items in one group/category:
//   penthouse_room   - the whole room, every object on layer 11 ("Map"), Standard shader
//   penthouse_lights - the room's own lamps as Unity lights (optional, add it separately)
// Layout of the zipmod follows hooh's Modding Tool and BepisPlugins Sideloader:
//   manifest.xml, abdata/<bundlePath>, abdata/studio/info/<id>/ItemGroup_/ItemCategory_/ItemList_*.csv
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace Lightbound.PenthouseMod
{
    [Serializable]
    public class ModSettings
    {
        public string guid = "lightbound.penthouse";
        public string name = "LIGHTBOUND Penthouse";
        public string version = "1.0.0";
        public string author = "LIGHTBOUND";
        public string description = "Penthouse room for Honey Select 2 Studio (Studio item).";
        public float scale = 9f;                 // metres -> HS2 units (hooh's docs: ~9x)
        public int bigCategoryId = 7731;         // Studio "group"; pick another if it clashes
        public string bigCategoryName = "LIGHTBOUND";
        public int midCategoryId = 1;
        public string midCategoryName = "Penthouse";
        public int firstItemId = 1;
        public string roomItemName = "Penthouse - room";
        public string lightsItemName = "Penthouse - lamps";
        public string bundlePath = "studio/lightbound/penthouse.unity3d";
        public string outputFileName = "LIGHTBOUND_Penthouse";
        public int layer = 11;                   // HS2 "Map" layer, lit by map lights
        public bool bakeReflectionProbe = true;
        public int maxTextureSize = 2048;
    }

    [Serializable]
    public class LightDef
    {
        public string name = "Light";
        public string type = "Point";            // Point | Spot | Directional
        public float[] position;                 // metres, Unity axes
        public float[] rotationEuler;            // degrees, Unity axes
        public float[] color;                    // linear-ish 0..1 RGB
        public float intensity = 1f;             // Unity intensity
        public float range = 6f;                 // metres
        public float spotAngle = 60f;
        public string shadows = "None";          // None | Hard | Soft
    }

    [Serializable] public class LightList { public LightDef[] lights; }

    [Serializable]
    public class MaterialDef
    {
        public string name;
        public string mode = "Opaque";           // Opaque | Cutout | Fade | Transparent
        public float[] color;                    // RGBA multiplier for albedo
        public float metallic = 0f;              // used when there is no metallicsmoothness map
        public float smoothness = 0.5f;
        public float[] emissionColor;            // RGB; with no emission map it is a flat glow
        public float emissionIntensity = 1f;
        public float normalScale = 1f;
        public float[] tiling;                   // [x, y]
    }

    [Serializable] public class MaterialList { public MaterialDef[] materials; }

    public static class PenthouseZipmodBuilder
    {
        public const string Root = "Assets/Penthouse";
        public const string SourceDir = Root + "/Source";
        public const string TextureDir = SourceDir + "/textures";
        public const string ModelPath = SourceDir + "/penthouse.fbx";
        public const string GeneratedDir = Root + "/Generated";
        public const string RoomObject = "penthouse_room";
        public const string LightsObject = "penthouse_lights";
        static readonly string[] Suffixes = { "_albedo", "_normal", "_metallicsmoothness", "_emission" };

        [MenuItem("Penthouse/Build zipmod (Собрать zipmod)", false, 0)]
        public static void BuildMenu()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            try
            {
                string zip = Build();
                EditorUtility.RevealInFinder(zip);
                EditorUtility.DisplayDialog("Penthouse",
                    "Готово / Done:\n" + zip + "\n\nПоложите файл в папку mods игры Honey Select 2.", "OK");
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                EditorUtility.DisplayDialog("Penthouse: ошибка / error", e.Message, "OK");
            }
            finally
            {
                EditorUtility.ClearProgressBar();
            }
        }

        // For command-line builds: Unity.exe -batchmode -quit -projectPath . -executeMethod Lightbound.PenthouseMod.PenthouseZipmodBuilder.BuildBatch
        public static void BuildBatch()
        {
            Build();
        }

        public static string Build()
        {
            ModSettings settings = LoadJson<ModSettings>(SourceDir + "/mod_settings.json") ?? new ModSettings();
            if (!File.Exists(ModelPath))
                throw new FileNotFoundException("Нет модели / model missing: " + ModelPath);

            Progress("Textures", 0.05f);
            EnsureFolder(GeneratedDir);
            EnsureFolder(GeneratedDir + "/Materials");
            EnsureFolder(GeneratedDir + "/Prefabs");
            ConfigureTextures(settings);

            Progress("Model import", 0.15f);
            ConfigureModel(settings);

            Progress("Materials", 0.3f);
            MaterialList matDefs = LoadJson<MaterialList>(SourceDir + "/materials_unity.json");
            Dictionary<string, Material> materials = CreateMaterials(matDefs);

            Progress("Prefabs", 0.45f);
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.25f, 0.25f, 0.28f);

            GameObject room = BuildRoom(settings, materials);
            GameObject lamps = BuildLights(settings);
            if (settings.bakeReflectionProbe) AddReflectionProbe(room, settings);

            string roomPath = GeneratedDir + "/Prefabs/" + RoomObject + ".prefab";
            string lightsPath = GeneratedDir + "/Prefabs/" + LightsObject + ".prefab";
            PrefabUtility.SaveAsPrefabAsset(room, roomPath);
            bool hasLights = lamps != null;
            if (hasLights) PrefabUtility.SaveAsPrefabAsset(lamps, lightsPath);
            AssetDatabase.SaveAssets();

            Progress("AssetBundle", 0.7f);
            string projectDir = Path.GetDirectoryName(Application.dataPath);
            string bundleOut = Path.Combine(projectDir, "Build/bundles");
            Directory.CreateDirectory(bundleOut);
            var build = new AssetBundleBuild
            {
                assetBundleName = settings.bundlePath.ToLowerInvariant(),
                assetNames = hasLights ? new[] { roomPath, lightsPath } : new[] { roomPath }
            };
            AssetBundleManifest manifest = BuildPipeline.BuildAssetBundles(bundleOut, new[] { build },
                BuildAssetBundleOptions.ChunkBasedCompression | BuildAssetBundleOptions.StrictMode,
                BuildTarget.StandaloneWindows64);
            if (manifest == null) throw new Exception("BuildAssetBundles failed, see Console.");

            Progress("Zipmod", 0.9f);
            string bundleFile = Path.Combine(bundleOut, build.assetBundleName);
            string zipPath = Path.Combine(projectDir, "Build/" + settings.outputFileName + ".zipmod");
            WriteZipmod(settings, bundleFile, zipPath, hasLights);
            Debug.Log("[Penthouse] zipmod written: " + zipPath);
            return zipPath;
        }

        // ---------------------------------------------------------------- import

        static void ConfigureTextures(ModSettings s)
        {
            foreach (string guid in AssetDatabase.FindAssets("t:Texture2D", new[] { TextureDir }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                var ti = AssetImporter.GetAtPath(path) as TextureImporter;
                if (ti == null) continue;
                string n = Path.GetFileNameWithoutExtension(path).ToLowerInvariant();
                if (n.EndsWith("_normal"))
                {
                    ti.textureType = TextureImporterType.NormalMap;
                    ti.sRGBTexture = false;
                }
                else if (n.EndsWith("_metallicsmoothness"))
                {
                    ti.textureType = TextureImporterType.Default;
                    ti.sRGBTexture = false;
                    ti.alphaSource = TextureImporterAlphaSource.FromInput;
                }
                else
                {
                    ti.textureType = TextureImporterType.Default;
                    ti.sRGBTexture = true;
                }
                ti.mipmapEnabled = true;
                ti.wrapMode = TextureWrapMode.Repeat;
                ti.anisoLevel = 4;
                ti.maxTextureSize = s.maxTextureSize;
                ti.textureCompression = TextureImporterCompression.CompressedHQ;
                ti.SaveAndReimport();
            }
        }

        static void ConfigureModel(ModSettings s)
        {
            var mi = (ModelImporter)AssetImporter.GetAtPath(ModelPath);
            mi.useFileScale = true;
            mi.globalScale = s.scale;
            mi.importCameras = false;
            mi.importLights = false;
            mi.importBlendShapes = false;
            mi.importVisibility = false;
            mi.importAnimation = false;
            mi.animationType = ModelImporterAnimationType.None;
            mi.isReadable = false;
            mi.meshCompression = ModelImporterMeshCompression.Off;
            mi.importNormals = ModelImporterNormals.Import;
            mi.importTangents = ModelImporterTangents.CalculateMikk;
            mi.addCollider = false;
            mi.generateSecondaryUV = false;
            mi.importMaterials = true;
            mi.materialLocation = ModelImporterMaterialLocation.InPrefab;
            mi.SaveAndReimport();
        }

        // ---------------------------------------------------------------- materials

        static string BaseName(string n)
        {
            n = n.Replace(" (Instance)", "");
            int dot = n.LastIndexOf('.');
            if (dot > 0 && n.Substring(dot + 1).All(char.IsDigit)) n = n.Substring(0, dot); // "PH_Wall.001"
            return n;
        }

        static Texture2D Tex(string material, string suffix)
        {
            foreach (string ext in new[] { ".png", ".tga", ".jpg" })
            {
                var t = AssetDatabase.LoadAssetAtPath<Texture2D>(TextureDir + "/" + material + suffix + ext);
                if (t != null) return t;
            }
            return null;
        }

        static Dictionary<string, Material> CreateMaterials(MaterialList defs)
        {
            var names = new HashSet<string>();
            foreach (string guid in AssetDatabase.FindAssets("t:Texture2D", new[] { TextureDir }))
            {
                string n = Path.GetFileNameWithoutExtension(AssetDatabase.GUIDToAssetPath(guid));
                foreach (string suf in Suffixes)
                    if (n.EndsWith(suf, StringComparison.OrdinalIgnoreCase)) names.Add(n.Substring(0, n.Length - suf.Length));
            }
            foreach (Material m in AssetDatabase.LoadAllAssetsAtPath(ModelPath).OfType<Material>()) names.Add(BaseName(m.name));

            var byName = new Dictionary<string, MaterialDef>();
            if (defs != null && defs.materials != null)
                foreach (MaterialDef d in defs.materials) if (!string.IsNullOrEmpty(d.name)) { byName[d.name] = d; names.Add(d.name); }

            Shader standard = Shader.Find("Standard");
            var result = new Dictionary<string, Material>();
            foreach (string name in names)
            {
                string path = GeneratedDir + "/Materials/" + name + ".mat";
                Material mat = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (mat == null)
                {
                    mat = new Material(standard);
                    AssetDatabase.CreateAsset(mat, path);
                }
                MaterialDef def;
                byName.TryGetValue(name, out def);
                Material embedded = AssetDatabase.LoadAllAssetsAtPath(ModelPath).OfType<Material>()
                    .FirstOrDefault(m => BaseName(m.name) == name);
                SetupStandard(mat, standard, name, def, embedded);
                EditorUtility.SetDirty(mat);
                result[name] = mat;
            }
            AssetDatabase.SaveAssets();
            return result;
        }

        static Color ToColor(float[] c, Color fallback)
        {
            if (c == null || c.Length < 3) return fallback;
            return new Color(c[0], c[1], c[2], c.Length > 3 ? c[3] : 1f);
        }

        static void SetupStandard(Material m, Shader standard, string name, MaterialDef d, Material embedded)
        {
            m.shader = standard;
            m.shaderKeywords = new string[0];
            Texture2D albedo = Tex(name, "_albedo"), normal = Tex(name, "_normal"),
                ms = Tex(name, "_metallicsmoothness"), emission = Tex(name, "_emission");

            Color fallbackColor = embedded != null && embedded.HasProperty("_Color") ? embedded.color : Color.white;
            if (albedo == null && embedded != null && embedded.HasProperty("_MainTex"))
                albedo = embedded.GetTexture("_MainTex") as Texture2D;
            m.SetColor("_Color", d != null ? ToColor(d.color, albedo != null ? Color.white : fallbackColor)
                                           : (albedo != null ? Color.white : fallbackColor));
            m.SetTexture("_MainTex", albedo);
            // The penthouse skyline is an emissive image plane behind the windows.
            // Its baked albedo is intentionally almost black, and the City_Backdrop
            // mesh may be viewed from its reverse side in Studio, so use the bright
            // city map as the visible base texture and render both faces.
            if (string.Equals(name, "PH_City", StringComparison.OrdinalIgnoreCase))
            {
                if (emission != null)
                    m.SetTexture("_MainTex", emission);
                m.SetInt("_Cull", (int)CullMode.Off);
            }
            if (d != null && d.tiling != null && d.tiling.Length >= 2)
                m.SetTextureScale("_MainTex", new Vector2(d.tiling[0], d.tiling[1]));

            if (normal != null)
            {
                m.SetTexture("_BumpMap", normal);
                m.SetFloat("_BumpScale", d != null ? d.normalScale : 1f);
                m.EnableKeyword("_NORMALMAP");
            }
            if (ms != null)
            {
                m.SetTexture("_MetallicGlossMap", ms);
                m.SetFloat("_GlossMapScale", 1f);
                m.SetFloat("_SmoothnessTextureChannel", 0f); // smoothness from the map's alpha
                m.EnableKeyword("_METALLICGLOSSMAP");
            }
            else
            {
                m.SetFloat("_Metallic", d != null ? d.metallic : 0f);
                m.SetFloat("_Glossiness", d != null ? d.smoothness : 0.5f);
            }

            Color emissionColor = ToColor(d != null ? d.emissionColor : null, emission != null ? Color.white : Color.black);
            float emissionIntensity = d != null ? d.emissionIntensity : 1f;
            if (emission != null || emissionColor.maxColorComponent > 0f)
            {
                m.SetTexture("_EmissionMap", emission);
                m.SetColor("_EmissionColor", emissionColor * emissionIntensity);
                m.EnableKeyword("_EMISSION");
                m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
            }
            else
            {
                m.SetColor("_EmissionColor", Color.black);
                m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.EmissiveIsBlack;
            }

            string mode = d != null && !string.IsNullOrEmpty(d.mode) ? d.mode
                : (name.IndexOf("glass", StringComparison.OrdinalIgnoreCase) >= 0 ? "Transparent" : "Opaque");
            SetBlendMode(m, mode);
        }

        // Same values Unity's StandardShaderGUI writes for each rendering mode.
        static void SetBlendMode(Material m, string mode)
        {
            switch (mode)
            {
                case "Cutout":
                    m.SetFloat("_Mode", 1); m.SetOverrideTag("RenderType", "TransparentCutout");
                    m.SetInt("_SrcBlend", (int)BlendMode.One); m.SetInt("_DstBlend", (int)BlendMode.Zero);
                    m.SetInt("_ZWrite", 1); m.EnableKeyword("_ALPHATEST_ON");
                    m.renderQueue = (int)RenderQueue.AlphaTest;
                    break;
                case "Fade":
                    m.SetFloat("_Mode", 2); m.SetOverrideTag("RenderType", "Transparent");
                    m.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha); m.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
                    m.SetInt("_ZWrite", 0); m.EnableKeyword("_ALPHABLEND_ON");
                    m.renderQueue = (int)RenderQueue.Transparent;
                    break;
                case "Transparent":
                    m.SetFloat("_Mode", 3); m.SetOverrideTag("RenderType", "Transparent");
                    m.SetInt("_SrcBlend", (int)BlendMode.One); m.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
                    m.SetInt("_ZWrite", 0); m.EnableKeyword("_ALPHAPREMULTIPLY_ON");
                    m.renderQueue = (int)RenderQueue.Transparent;
                    break;
                default:
                    m.SetFloat("_Mode", 0); m.SetOverrideTag("RenderType", "");
                    m.SetInt("_SrcBlend", (int)BlendMode.One); m.SetInt("_DstBlend", (int)BlendMode.Zero);
                    m.SetInt("_ZWrite", 1);
                    m.renderQueue = -1;
                    break;
            }
        }

        // ---------------------------------------------------------------- prefabs

        static GameObject BuildRoom(ModSettings s, Dictionary<string, Material> materials)
        {
            var modelAsset = AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath);
            var model = (GameObject)PrefabUtility.InstantiatePrefab(modelAsset);
            PrefabUtility.UnpackPrefabInstance(model, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
            MakeBackdropDoubleSided(model);

            var root = new GameObject(RoomObject);
            model.name = "model";
            model.transform.SetParent(root.transform, false);

            foreach (Camera c in root.GetComponentsInChildren<Camera>(true)) Object.DestroyImmediate(c);
            foreach (Light l in root.GetComponentsInChildren<Light>(true)) Object.DestroyImmediate(l);
            foreach (Animator a in root.GetComponentsInChildren<Animator>(true)) Object.DestroyImmediate(a);
            foreach (Animation a in root.GetComponentsInChildren<Animation>(true)) Object.DestroyImmediate(a);

            var missing = new HashSet<string>();
            foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
            {
                Material[] mats = r.sharedMaterials;
                for (int i = 0; i < mats.Length; i++)
                {
                    if (mats[i] == null) continue;
                    Material gen;
                    if (materials.TryGetValue(BaseName(mats[i].name), out gen)) mats[i] = gen;
                    else missing.Add(mats[i].name);
                }
                r.sharedMaterials = mats;
                r.shadowCastingMode = ShadowCastingMode.On;
                r.receiveShadows = true;
                r.lightProbeUsage = LightProbeUsage.BlendProbes;
                r.reflectionProbeUsage = ReflectionProbeUsage.BlendProbesAndSkybox;
            }
            if (missing.Count > 0) Debug.LogWarning("[Penthouse] materials without generated copy: " + string.Join(", ", missing.ToArray()));

            SetLayer(root, s.layer);
            Bounds b = WorldBounds(root);
            Debug.Log(string.Format("[Penthouse] room bounds {0} units = {1} m (scale {2})", b.size, b.size / s.scale, s.scale));
            return root;
        }

        static void MakeBackdropDoubleSided(GameObject root)
        {
            Transform backdrop = root.GetComponentsInChildren<Transform>(true)
                .FirstOrDefault(t => string.Equals(t.name, "City_Backdrop", StringComparison.OrdinalIgnoreCase));
            MeshFilter filter = backdrop != null ? backdrop.GetComponent<MeshFilter>() : null;
            if (filter == null || filter.sharedMesh == null)
            {
                Debug.LogWarning("[Penthouse] City_Backdrop has no mesh; leaving it unchanged.");
                return;
            }

            Mesh source = filter.sharedMesh;
            Mesh doubleSided = Object.Instantiate(source);
            doubleSided.name = "City_Backdrop_DoubleSided";
            for (int submesh = 0; submesh < source.subMeshCount; submesh++)
            {
                int[] front = source.GetTriangles(submesh);
                int[] both = new int[front.Length * 2];
                Array.Copy(front, both, front.Length);
                for (int i = 0; i + 2 < front.Length; i += 3)
                {
                    int back = front.Length + i;
                    both[back] = front[i + 2];
                    both[back + 1] = front[i + 1];
                    both[back + 2] = front[i];
                }
                doubleSided.SetTriangles(both, submesh);
            }
            doubleSided.RecalculateBounds();

            string meshDir = GeneratedDir + "/Meshes";
            string meshPath = meshDir + "/City_Backdrop_DoubleSided.asset";
            EnsureFolder(meshDir);
            if (AssetDatabase.LoadAssetAtPath<Mesh>(meshPath) != null)
                AssetDatabase.DeleteAsset(meshPath);
            AssetDatabase.CreateAsset(doubleSided, meshPath);
            filter.sharedMesh = AssetDatabase.LoadAssetAtPath<Mesh>(meshPath);
            Debug.Log("[Penthouse] City_Backdrop mesh set to double-sided geometry.");
        }

        static GameObject BuildLights(ModSettings s)
        {
            LightList list = LoadJson<LightList>(SourceDir + "/lights_unity.json");
            if (list == null || list.lights == null || list.lights.Length == 0) return null;
            var root = new GameObject(LightsObject);
            foreach (LightDef d in list.lights)
            {
                var go = new GameObject(string.IsNullOrEmpty(d.name) ? "Light" : d.name);
                go.transform.SetParent(root.transform, false);
                if (d.position != null && d.position.Length >= 3)
                    go.transform.localPosition = new Vector3(d.position[0], d.position[1], d.position[2]) * s.scale;
                if (d.rotationEuler != null && d.rotationEuler.Length >= 3)
                    go.transform.localEulerAngles = new Vector3(d.rotationEuler[0], d.rotationEuler[1], d.rotationEuler[2]);
                Light l = go.AddComponent<Light>();
                l.type = d.type == "Spot" ? LightType.Spot : d.type == "Directional" ? LightType.Directional : LightType.Point;
                l.color = ToColor(d.color, Color.white);
                l.intensity = d.intensity;
                l.range = d.range * s.scale;
                l.spotAngle = d.spotAngle;
                l.shadows = d.shadows == "Soft" ? LightShadows.Soft : d.shadows == "Hard" ? LightShadows.Hard : LightShadows.None;
                l.renderMode = LightRenderMode.Auto;
                l.cullingMask = ~0;
            }
            SetLayer(root, s.layer);
            return root;
        }

        static void AddReflectionProbe(GameObject room, ModSettings s)
        {
            try
            {
                Bounds b = WorldBounds(room);
                var go = new GameObject("PH_ReflectionProbe");
                go.transform.SetParent(room.transform, false);
                go.transform.localPosition = new Vector3(0f, 1.5f * s.scale, 0f);
                go.layer = s.layer;
                var probe = go.AddComponent<ReflectionProbe>();
                probe.mode = ReflectionProbeMode.Custom;
                probe.boxProjection = true;
                probe.size = b.size;
                probe.center = b.center - go.transform.position;
                probe.resolution = 256;
                probe.hdr = true;
                probe.importance = 1;
                string cube = GeneratedDir + "/penthouse_reflection.exr";
                if (Lightmapping.BakeReflectionProbe(probe, cube))
                {
                    AssetDatabase.ImportAsset(cube);
                    probe.customBakedTexture = AssetDatabase.LoadAssetAtPath<Texture>(cube);
                }
                if (probe.customBakedTexture == null)
                {
                    Debug.LogWarning("[Penthouse] reflection probe bake failed, building without it");
                    Object.DestroyImmediate(go);
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Penthouse] reflection probe skipped: " + e.Message);
            }
        }

        // ---------------------------------------------------------------- zipmod

        public static string StudioInfoFolder(ModSettings s)
        {
            var sb = new StringBuilder();
            foreach (char c in s.guid.ToLowerInvariant()) sb.Append(char.IsLetterOrDigit(c) ? c : '_');
            return sb.ToString();
        }

        static string Csv(string v)
        {
            return (v ?? "").Replace(",", " ").Replace("\n", " ").Replace("\r", " ");
        }

        static string Xml(string v)
        {
            return System.Security.SecurityElement.Escape(v ?? "");
        }

        public static Dictionary<string, byte[]> ZipmodTextFiles(ModSettings s, bool hasLights)
        {
            var files = new Dictionary<string, byte[]>();
            var utf8 = new UTF8Encoding(false);
            string manifest =
                "<manifest schema-ver=\"1\">\n" +
                "    <guid>" + Xml(s.guid) + "</guid>\n" +
                "    <name>" + Xml(s.name) + "</name>\n" +
                "    <version>" + Xml(s.version) + "</version>\n" +
                "    <author>" + Xml(s.author) + "</author>\n" +
                "    <description>" + Xml(s.description) + "</description>\n" +
                "    <game>HS2</game>\n" +
                "</manifest>\n";
            files["manifest.xml"] = utf8.GetBytes(manifest);

            string dir = "abdata/studio/info/" + StudioInfoFolder(s) + "/";
            files[dir + "ItemGroup_" + StudioInfoFolder(s) + ".csv"] =
                utf8.GetBytes("ID,Name\n" + s.bigCategoryId + "," + Csv(s.bigCategoryName) + "\n");
            files[dir + string.Format("ItemCategory_{0:D2}_{1:D2}.csv", s.midCategoryId, s.bigCategoryId)] =
                utf8.GetBytes("ID,Name\n" + s.midCategoryId + "," + Csv(s.midCategoryName) + "\n");
            var list = new StringBuilder();
            list.Append("ID,BigCategory,MidCategory,Name,Manifest,Bundle,Object,Child,IsAnime,IsColor,柄,IsColor2,柄,IsColor3,柄,拡縮判定,Emission\n");
            list.Append(string.Join(",", new[] { s.firstItemId.ToString(), s.bigCategoryId.ToString(), s.midCategoryId.ToString(),
                Csv(s.roomItemName), "abdata", s.bundlePath, RoomObject })).Append("\n");
            if (hasLights)
                list.Append(string.Join(",", new[] { (s.firstItemId + 1).ToString(), s.bigCategoryId.ToString(), s.midCategoryId.ToString(),
                    Csv(s.lightsItemName), "abdata", s.bundlePath, LightsObject })).Append("\n");
            files[dir + string.Format("ItemList_01_{0:D2}_{1:D2}.csv", s.bigCategoryId, s.midCategoryId)] = utf8.GetBytes(list.ToString());
            return files;
        }

        static void WriteZipmod(ModSettings s, string bundleFile, string zipPath, bool hasLights)
        {
            var entries = new List<KeyValuePair<string, byte[]>>();
            foreach (var kv in ZipmodTextFiles(s, hasLights)) entries.Add(kv);
            entries.Add(new KeyValuePair<string, byte[]>("abdata/" + s.bundlePath.ToLowerInvariant(), File.ReadAllBytes(bundleFile)));
            StoredZip.Write(zipPath, entries);
        }

        // ---------------------------------------------------------------- helpers

        static T LoadJson<T>(string assetPath) where T : class
        {
            string full = Path.Combine(Path.GetDirectoryName(Application.dataPath), assetPath);
            if (!File.Exists(full)) return null;
            return JsonUtility.FromJson<T>(File.ReadAllText(full));
        }

        static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            string parent = Path.GetDirectoryName(path).Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
        }

        static void SetLayer(GameObject go, int layer)
        {
            foreach (Transform t in go.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = layer;
        }

        static Bounds WorldBounds(GameObject go)
        {
            Renderer[] rs = go.GetComponentsInChildren<Renderer>(true);
            if (rs.Length == 0) return new Bounds(go.transform.position, Vector3.one);
            Bounds b = rs[0].bounds;
            foreach (Renderer r in rs) b.Encapsulate(r.bounds);
            return b;
        }

        static void Progress(string step, float t)
        {
            EditorUtility.DisplayProgressBar("Penthouse zipmod", step, t);
        }
    }

    // Minimal ZIP writer (entries stored, not deflated). Sideloader reads stored
    // .unity3d entries straight from the archive; the bundle is already LZ4-compressed.
    public static class StoredZip
    {
        static uint[] _table;

        public static uint Crc32(byte[] data)
        {
            if (_table == null)
            {
                _table = new uint[256];
                for (uint i = 0; i < 256; i++)
                {
                    uint c = i;
                    for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
                    _table[i] = c;
                }
            }
            uint crc = 0xFFFFFFFFu;
            foreach (byte b in data) crc = _table[(crc ^ b) & 0xFF] ^ (crc >> 8);
            return crc ^ 0xFFFFFFFFu;
        }

        public static void Write(string path, IList<KeyValuePair<string, byte[]>> entries)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            using (var fs = new FileStream(path, FileMode.Create, FileAccess.Write))
            using (var w = new BinaryWriter(fs))
            {
                var central = new MemoryStream();
                var cw = new BinaryWriter(central);
                DateTime now = DateTime.Now;
                ushort dosTime = (ushort)((now.Hour << 11) | (now.Minute << 5) | (now.Second / 2));
                ushort dosDate = (ushort)(((now.Year - 1980) << 9) | (now.Month << 5) | now.Day);
                foreach (var e in entries)
                {
                    byte[] name = Encoding.UTF8.GetBytes(e.Key.Replace('\\', '/'));
                    uint crc = Crc32(e.Value);
                    uint offset = (uint)fs.Position;
                    w.Write(0x04034b50u); w.Write((ushort)20); w.Write((ushort)0x0800); w.Write((ushort)0);
                    w.Write(dosTime); w.Write(dosDate); w.Write(crc);
                    w.Write((uint)e.Value.Length); w.Write((uint)e.Value.Length);
                    w.Write((ushort)name.Length); w.Write((ushort)0);
                    w.Write(name); w.Write(e.Value);

                    cw.Write(0x02014b50u); cw.Write((ushort)20); cw.Write((ushort)20); cw.Write((ushort)0x0800); cw.Write((ushort)0);
                    cw.Write(dosTime); cw.Write(dosDate); cw.Write(crc);
                    cw.Write((uint)e.Value.Length); cw.Write((uint)e.Value.Length);
                    cw.Write((ushort)name.Length); cw.Write((ushort)0); cw.Write((ushort)0);
                    cw.Write((ushort)0); cw.Write((ushort)0); cw.Write(0u); cw.Write(offset);
                    cw.Write(name);
                }
                uint cdOffset = (uint)fs.Position;
                cw.Flush();
                byte[] cd = central.ToArray();
                w.Write(cd);
                w.Write(0x06054b50u); w.Write((ushort)0); w.Write((ushort)0);
                w.Write((ushort)entries.Count); w.Write((ushort)entries.Count);
                w.Write((uint)cd.Length); w.Write(cdOffset); w.Write((ushort)0);
            }
        }
    }
}
