using System.IO;
using UnityEngine;
using RealityMapper.Common;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace RealityMapper.Mapper
{
    /// <summary>
    /// Reads scene.json exported by the Python AI pipeline and reconstructs the Low Poly room.
    /// Press [R] in Play Mode to hot-reload the JSON file.
    /// </summary>
    public class SceneJsonLoader : MonoBehaviour
    {
        [Header("Data Source")]
        [Tooltip("Empty = newest scan in Data/Maps (falls back to the sample room).")]
        [SerializeField] private string jsonPath = "";
        [SerializeField] private bool loadOnStart = true;

        [Header("Dependencies")]
        [SerializeField] private PrefabCatalog prefabCatalog;
        [SerializeField] private RoomGenerator roomGenerator;

        [Header("Scaling Clamp")]
        [SerializeField] private float minScaleFactor = 0.45f;
        [SerializeField] private float maxScaleFactor = 2.5f;

        private GameObject generatedRoot;
        private float floorY;

        public void Configure(string path, PrefabCatalog catalog, RoomGenerator generator)
        {
            jsonPath = path;
            prefabCatalog = catalog;
            roomGenerator = generator;
        }

        private void Start()
        {
            if (loadOnStart)
            {
                LoadAndBuild();
            }
        }

        private void Update()
        {
            bool reloadPressed = false;
#if ENABLE_INPUT_SYSTEM
            if (Keyboard.current != null && Keyboard.current.rKey.wasPressedThisFrame)
                reloadPressed = true;
#else
            if (Input.GetKeyDown(KeyCode.R))
                reloadPressed = true;
#endif
            if (reloadPressed)
            {
                LoadAndBuild();
            }
        }

        [ContextMenu("Load & Build Room Now")]
        public void LoadAndBuild()
        {
            string path = string.IsNullOrEmpty(jsonPath) ? FindNewestScene() : jsonPath;
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                Debug.LogError($"[SceneJsonLoader] JSON file not found: {path}");
                return;
            }

            string rawJson = File.ReadAllText(path);
            SceneMapData data = JsonUtility.FromJson<SceneMapData>(rawJson);
            if (data == null)
            {
                Debug.LogError("[SceneJsonLoader] Failed to parse scene JSON.");
                return;
            }

            ClearPrevious();

            generatedRoot = new GameObject($"ReconstructedRoom_{data.scan_id}");
            generatedRoot.transform.SetParent(transform, false);

            floorY = data.room_bounds != null ? data.room_bounds.floor_y : 0f;
            if (roomGenerator != null)
            {
                roomGenerator.BuildRoom(data.room_bounds, generatedRoot.transform);
            }

            if (data.objects == null) return;

            Transform furnitureParent = new GameObject("Furniture").transform;
            furnitureParent.SetParent(generatedRoot.transform, false);

            foreach (var obj in data.objects)
            {
                SpawnObject(obj, furnitureParent);
            }

            Debug.Log($"[SceneJsonLoader] Reconstructed '{data.scan_id}' with {data.objects.Length} objects.");
        }

        private static string FindNewestScene()
        {
            string maps = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "Data", "Maps"));
            string sample = Path.Combine(maps, "sample_room_scene.json");
            if (!Directory.Exists(maps)) return sample;

            string newest = null;
            foreach (string file in Directory.GetFiles(maps, "*_scene.json"))
            {
                string name = Path.GetFileName(file);
                if (name == "sample_room_scene.json" || name == "test_pipeline_scene.json") continue;
                if (newest == null || File.GetLastWriteTimeUtc(file) > File.GetLastWriteTimeUtc(newest)) newest = file;
            }
            return newest ?? sample;
        }

        private void ClearPrevious()
        {
            if (generatedRoot != null)
            {
                if (Application.isPlaying) Destroy(generatedRoot);
                else DestroyImmediate(generatedRoot);
            }
        }

        private void SpawnObject(DetectedObjectData obj, Transform parent)
        {
            GameObject prefab = null;
            Vector3 baseSize = Vector3.one;

            if (prefabCatalog != null && prefabCatalog.TryGetEntry(obj.label, out var entry))
            {
                prefab = entry.prefab;
                baseSize = entry.baseSize;
            }
            else if (prefabCatalog != null && prefabCatalog.FallbackPrefab != null)
            {
                prefab = prefabCatalog.FallbackPrefab;
            }

            if (prefab == null)
            {
                Debug.LogWarning($"[SceneJsonLoader] No prefab mapped for label '{obj.label}'.");
                return;
            }

            GameObject instance = Instantiate(prefab, parent);
            instance.name = $"{obj.id}_{obj.label}";
            instance.transform.position = obj.GetPosition();
            instance.transform.rotation = Quaternion.Euler(0f, obj.yaw_deg, 0f);

            Vector3 targetSize = obj.GetSize();
            Vector3 ratio = new Vector3(
                Mathf.Clamp(targetSize.x / Mathf.Max(0.05f, baseSize.x), minScaleFactor, maxScaleFactor),
                Mathf.Clamp(targetSize.y / Mathf.Max(0.05f, baseSize.y), minScaleFactor, maxScaleFactor),
                Mathf.Clamp(targetSize.z / Mathf.Max(0.05f, baseSize.z), minScaleFactor, maxScaleFactor)
            );
            instance.transform.localScale = ratio;

            // A TV hanging high on a wall has no table stand.
            if (obj.label == "tv" && obj.GetPosition().y - floorY > 0.5f)
            {
                foreach (string part in new[] { "Base", "Neck" })
                {
                    Transform t = instance.transform.Find(part);
                    if (t != null) t.gameObject.SetActive(false);
                }
            }
        }
    }
}
