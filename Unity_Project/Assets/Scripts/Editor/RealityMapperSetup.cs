#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using RealityMapper.Mapper;

namespace RealityMapper.Editor
{
    public static class RealityMapperSetup
    {
        private const string PrefabsFolder = "Assets/Prefabs/LowPoly";
        private const string MaterialsFolder = "Assets/Materials/LowPoly";
        private const string CatalogPath = "Assets/ScriptableObjects/DefaultPrefabCatalog.asset";
        private const string ScenePath = "Assets/Scenes/02_RoomMapper.unity";

        [MenuItem("RealityMapper/Setup RoomMapper Prototype & LowPoly Prefabs", false, 1)]
        public static void SetupPrototype()
        {
            EnsureFolders();

            // Shared Low Poly Materials
            Material woodMat = GetOrCreateMat("Mat_LP_Wood", new Color(0.62f, 0.42f, 0.25f));
            Material darkWoodMat = GetOrCreateMat("Mat_LP_DarkWood", new Color(0.36f, 0.24f, 0.16f));
            Material fabricBlueMat = GetOrCreateMat("Mat_LP_FabricBlue", new Color(0.28f, 0.46f, 0.68f));
            Material fabricWarmMat = GetOrCreateMat("Mat_LP_FabricWarm", new Color(0.86f, 0.84f, 0.78f));
            Material screenMat = GetOrCreateMat("Mat_LP_Screen", new Color(0.10f, 0.12f, 0.16f));
            Material potMat = GetOrCreateMat("Mat_LP_Terracotta", new Color(0.76f, 0.38f, 0.22f));
            Material leafMat = GetOrCreateMat("Mat_LP_Leaf", new Color(0.22f, 0.62f, 0.28f));
            Material fallbackMat = GetOrCreateMat("Mat_LP_Fallback", new Color(0.95f, 0.65f, 0.18f));
            Material floorMat = GetOrCreateMat("Mat_Room_Floor", new Color(0.84f, 0.81f, 0.75f));
            Material wallMat = GetOrCreateMat("Mat_Room_Wall", new Color(0.94f, 0.94f, 0.96f));

            // Build & Save Low Poly Prefabs (all normalized with pivot at bottom-center y=0)
            var entries = new List<PrefabCatalogEntry>
            {
                BuildChairPrefab(woodMat, fabricBlueMat),
                BuildDeskPrefab(woodMat, darkWoodMat),
                BuildBedPrefab(darkWoodMat, fabricWarmMat, fabricBlueMat),
                BuildCouchPrefab(fabricBlueMat, darkWoodMat),
                BuildTvPrefab(screenMat, darkWoodMat),
                BuildPlantPrefab(potMat, leafMat),
                BuildMonitorPrefab(screenMat, darkWoodMat)
            };
            // The AI pipeline calls tables "desk" (found from depth) as well as COCO's "dining table".
            PrefabCatalogEntry table = entries.Find(e => e.label == "dining table");
            entries.Add(new PrefabCatalogEntry { label = "desk", prefab = table.prefab, baseSize = table.baseSize });
            GameObject fallbackPrefab = BuildFallbackPrefab(fallbackMat);

            // Save PrefabCatalog asset
            PrefabCatalog catalog = AssetDatabase.LoadAssetAtPath<PrefabCatalog>(CatalogPath);
            if (catalog == null)
            {
                catalog = ScriptableObject.CreateInstance<PrefabCatalog>();
                AssetDatabase.CreateAsset(catalog, CatalogPath);
            }
            catalog.SetEntries(entries, fallbackPrefab);
            EditorUtility.SetDirty(catalog);
            AssetDatabase.SaveAssets();

            // Create 02_RoomMapper.unity
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            GameObject lightObj = new GameObject("Directional Light");
            Light light = lightObj.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.15f;
            light.color = new Color(1.0f, 0.97f, 0.92f);
            light.shadows = LightShadows.Soft;
            lightObj.transform.rotation = Quaternion.Euler(48f, -35f, 0f);

            GameObject camObj = new GameObject("Main Camera");
            camObj.tag = "MainCamera";
            Camera cam = camObj.AddComponent<Camera>();
            cam.backgroundColor = new Color(0.14f, 0.16f, 0.20f);
            cam.clearFlags = CameraClearFlags.SolidColor;
            camObj.transform.position = new Vector3(0f, 3.6f, -3.2f);
            camObj.transform.rotation = Quaternion.Euler(32f, 0f, 0f);
            camObj.AddComponent<AudioListener>();
            camObj.AddComponent<SimpleOrbitCamera>();

            GameObject mapperObj = new GameObject("RoomMapperManager");
            RoomGenerator generator = mapperObj.AddComponent<RoomGenerator>();
            generator.ConfigureMaterials(floorMat, wallMat);

            SceneJsonLoader loader = mapperObj.AddComponent<SceneJsonLoader>();
            loader.Configure("", catalog, generator);
            loader.LoadAndBuild();

            bool saved = EditorSceneManager.SaveScene(scene, ScenePath);
            AssetDatabase.Refresh();
            Debug.Log($"[RealityMapper] Prototype setup complete! Scene saved ({saved}): {ScenePath}");
        }

        private static void EnsureFolders()
        {
            CreateFolderIfMissing("Assets", "Prefabs");
            CreateFolderIfMissing("Assets/Prefabs", "LowPoly");
            CreateFolderIfMissing("Assets", "Materials");
            CreateFolderIfMissing("Assets/Materials", "LowPoly");
            CreateFolderIfMissing("Assets", "ScriptableObjects");
            CreateFolderIfMissing("Assets", "Scenes");
        }

        private static void CreateFolderIfMissing(string parent, string child)
        {
            string full = $"{parent}/{child}";
            if (!AssetDatabase.IsValidFolder(full))
            {
                AssetDatabase.CreateFolder(parent, child);
            }
        }

        private static Material GetOrCreateMat(string matName, Color color)
        {
            string path = $"{MaterialsFolder}/{matName}.mat";
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                Shader shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
                mat = new Material(shader);
                AssetDatabase.CreateAsset(mat, path);
            }
            mat.color = color;
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", color);
            if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", 0.25f);
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static void AddPart(Transform parent, string name, Vector3 localPos, Vector3 localScale, Material mat, PrimitiveType type = PrimitiveType.Cube)
        {
            GameObject part = GameObject.CreatePrimitive(type);
            part.name = name;
            part.transform.SetParent(parent, false);
            part.transform.localPosition = localPos;
            part.transform.localScale = localScale;
            if (mat != null) part.GetComponent<Renderer>().sharedMaterial = mat;
        }

        private static GameObject SaveAsPrefab(GameObject tempRoot, string fileName)
        {
            string path = $"{PrefabsFolder}/{fileName}.prefab";
            GameObject saved = PrefabUtility.SaveAsPrefabAsset(tempRoot, path);
            Object.DestroyImmediate(tempRoot);
            return saved;
        }

        private static PrefabCatalogEntry BuildChairPrefab(Material wood, Material cushion)
        {
            GameObject root = new GameObject("LP_Chair");
            AddPart(root.transform, "Seat", new Vector3(0f, 0.44f, 0f), new Vector3(0.5f, 0.06f, 0.5f), cushion);
            AddPart(root.transform, "Back", new Vector3(0f, 0.72f, -0.22f), new Vector3(0.5f, 0.5f, 0.06f), cushion);
            AddPart(root.transform, "Leg_FL", new Vector3(-0.21f, 0.21f, 0.21f), new Vector3(0.05f, 0.42f, 0.05f), wood);
            AddPart(root.transform, "Leg_FR", new Vector3(0.21f, 0.21f, 0.21f), new Vector3(0.05f, 0.42f, 0.05f), wood);
            AddPart(root.transform, "Leg_BL", new Vector3(-0.21f, 0.21f, -0.21f), new Vector3(0.05f, 0.42f, 0.05f), wood);
            AddPart(root.transform, "Leg_BR", new Vector3(0.21f, 0.21f, -0.21f), new Vector3(0.05f, 0.42f, 0.05f), wood);

            return new PrefabCatalogEntry
            {
                label = "chair",
                prefab = SaveAsPrefab(root, "LP_Chair"),
                baseSize = new Vector3(0.5f, 0.97f, 0.5f)
            };
        }

        private static PrefabCatalogEntry BuildDeskPrefab(Material topMat, Material legMat)
        {
            GameObject root = new GameObject("LP_Desk");
            AddPart(root.transform, "TableTop", new Vector3(0f, 0.72f, 0f), new Vector3(1.4f, 0.06f, 0.75f), topMat);
            AddPart(root.transform, "Leg_FL", new Vector3(-0.62f, 0.35f, 0.30f), new Vector3(0.07f, 0.70f, 0.07f), legMat);
            AddPart(root.transform, "Leg_FR", new Vector3(0.62f, 0.35f, 0.30f), new Vector3(0.07f, 0.70f, 0.07f), legMat);
            AddPart(root.transform, "Leg_BL", new Vector3(-0.62f, 0.35f, -0.30f), new Vector3(0.07f, 0.70f, 0.07f), legMat);
            AddPart(root.transform, "Leg_BR", new Vector3(0.62f, 0.35f, -0.30f), new Vector3(0.07f, 0.70f, 0.07f), legMat);

            return new PrefabCatalogEntry
            {
                label = "dining table",
                prefab = SaveAsPrefab(root, "LP_Desk"),
                baseSize = new Vector3(1.4f, 0.75f, 0.75f)
            };
        }

        private static PrefabCatalogEntry BuildBedPrefab(Material frameMat, Material mattressMat, Material blanketMat)
        {
            GameObject root = new GameObject("LP_Bed");
            AddPart(root.transform, "Frame", new Vector3(0f, 0.15f, 0f), new Vector3(1.5f, 0.30f, 2.0f), frameMat);
            AddPart(root.transform, "Headboard", new Vector3(0f, 0.50f, -0.95f), new Vector3(1.5f, 0.70f, 0.10f), frameMat);
            AddPart(root.transform, "Mattress", new Vector3(0f, 0.38f, 0.04f), new Vector3(1.42f, 0.18f, 1.88f), mattressMat);
            AddPart(root.transform, "Blanket", new Vector3(0f, 0.41f, 0.34f), new Vector3(1.44f, 0.16f, 1.24f), blanketMat);
            AddPart(root.transform, "Pillow", new Vector3(0f, 0.51f, -0.68f), new Vector3(0.95f, 0.10f, 0.35f), mattressMat);

            return new PrefabCatalogEntry
            {
                label = "bed",
                prefab = SaveAsPrefab(root, "LP_Bed"),
                baseSize = new Vector3(1.5f, 0.85f, 2.0f)
            };
        }

        private static PrefabCatalogEntry BuildCouchPrefab(Material fabricMat, Material legMat)
        {
            GameObject root = new GameObject("LP_Couch");
            AddPart(root.transform, "Base", new Vector3(0f, 0.25f, 0f), new Vector3(1.8f, 0.35f, 0.82f), fabricMat);
            AddPart(root.transform, "Backrest", new Vector3(0f, 0.58f, -0.32f), new Vector3(1.8f, 0.48f, 0.18f), fabricMat);
            AddPart(root.transform, "Arm_L", new Vector3(-0.82f, 0.45f, 0f), new Vector3(0.16f, 0.36f, 0.82f), fabricMat);
            AddPart(root.transform, "Arm_R", new Vector3(0.82f, 0.45f, 0f), new Vector3(0.16f, 0.36f, 0.82f), fabricMat);
            AddPart(root.transform, "Leg_FL", new Vector3(-0.78f, 0.04f, 0.32f), new Vector3(0.06f, 0.08f, 0.06f), legMat);
            AddPart(root.transform, "Leg_FR", new Vector3(0.78f, 0.04f, 0.32f), new Vector3(0.06f, 0.08f, 0.06f), legMat);
            AddPart(root.transform, "Leg_BL", new Vector3(-0.78f, 0.04f, -0.32f), new Vector3(0.06f, 0.08f, 0.06f), legMat);
            AddPart(root.transform, "Leg_BR", new Vector3(0.78f, 0.04f, -0.32f), new Vector3(0.06f, 0.08f, 0.06f), legMat);

            return new PrefabCatalogEntry
            {
                label = "couch",
                prefab = SaveAsPrefab(root, "LP_Couch"),
                baseSize = new Vector3(1.8f, 0.82f, 0.82f)
            };
        }

        private static PrefabCatalogEntry BuildTvPrefab(Material screenMat, Material standMat)
        {
            GameObject root = new GameObject("LP_TV");
            AddPart(root.transform, "Base", new Vector3(0f, 0.02f, 0f), new Vector3(0.32f, 0.04f, 0.16f), standMat);
            AddPart(root.transform, "Neck", new Vector3(0f, 0.11f, 0f), new Vector3(0.06f, 0.16f, 0.05f), standMat);
            AddPart(root.transform, "Screen", new Vector3(0f, 0.34f, 0f), new Vector3(0.80f, 0.44f, 0.05f), screenMat);

            return new PrefabCatalogEntry
            {
                label = "tv",
                prefab = SaveAsPrefab(root, "LP_TV"),
                baseSize = new Vector3(0.80f, 0.56f, 0.16f)
            };
        }

        private static PrefabCatalogEntry BuildMonitorPrefab(Material screenMat, Material standMat)
        {
            GameObject root = new GameObject("LP_Monitor");
            AddPart(root.transform, "Base", new Vector3(0f, 0.01f, -0.04f), new Vector3(0.22f, 0.02f, 0.16f), standMat);
            AddPart(root.transform, "Neck", new Vector3(0f, 0.08f, -0.06f), new Vector3(0.04f, 0.14f, 0.03f), standMat);
            AddPart(root.transform, "Screen", new Vector3(0f, 0.28f, -0.03f), new Vector3(0.56f, 0.32f, 0.03f), screenMat);

            return new PrefabCatalogEntry
            {
                label = "monitor",
                prefab = SaveAsPrefab(root, "LP_Monitor"),
                baseSize = new Vector3(0.56f, 0.44f, 0.16f)
            };
        }

        private static PrefabCatalogEntry BuildPlantPrefab(Material potMat, Material leafMat)
        {
            GameObject root = new GameObject("LP_Plant");
            AddPart(root.transform, "Pot", new Vector3(0f, 0.16f, 0f), new Vector3(0.30f, 0.32f, 0.30f), potMat, PrimitiveType.Cylinder);
            AddPart(root.transform, "Foliage_1", new Vector3(0f, 0.55f, 0f), new Vector3(0.44f, 0.48f, 0.44f), leafMat, PrimitiveType.Sphere);
            AddPart(root.transform, "Foliage_2", new Vector3(0.10f, 0.72f, -0.05f), new Vector3(0.28f, 0.32f, 0.28f), leafMat, PrimitiveType.Sphere);

            return new PrefabCatalogEntry
            {
                label = "potted plant",
                prefab = SaveAsPrefab(root, "LP_Plant"),
                baseSize = new Vector3(0.45f, 0.90f, 0.45f)
            };
        }

        private static GameObject BuildFallbackPrefab(Material fallbackMat)
        {
            GameObject root = new GameObject("LP_FallbackBox");
            AddPart(root.transform, "Box", new Vector3(0f, 0.5f, 0f), Vector3.one, fallbackMat);
            return SaveAsPrefab(root, "LP_FallbackBox");
        }
    }
}
#endif
