#if UNITY_EDITOR
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using RealityMapper.Mapper;

namespace RealityMapper.Editor
{
    /// <summary>Renders the newest reconstructed room to Data/Processed/&lt;scene&gt;_unity.png (for reports).</summary>
    public static class RealityMapperPreview
    {
        [MenuItem("RealityMapper/Save Room Preview PNG", false, 2)]
        public static void SavePreview()
        {
            EditorSceneManager.OpenScene("Assets/Scenes/02_RoomMapper.unity");
            SceneJsonLoader loader = Object.FindFirstObjectByType<SceneJsonLoader>();
            loader.LoadAndBuild();

            Bounds b = new Bounds(loader.transform.position, Vector3.zero);
            foreach (Renderer r in loader.GetComponentsInChildren<Renderer>()) b.Encapsulate(r.bounds);

            string dir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "Data", "Processed"));
            Directory.CreateDirectory(dir);
            Render(b, new Vector3(-0.35f, 0.95f, -0.75f), Path.Combine(dir, "unity_preview_perspective.png"));
            Render(b, new Vector3(0f, 1f, -0.001f), Path.Combine(dir, "unity_preview_top.png"));
            foreach (Transform child in loader.transform) Object.DestroyImmediate(child.gameObject);
        }

        // Command line: Unity -batchmode -executeMethod RealityMapper.Editor.RealityMapperPreview.SetupAndSave
        public static void SetupAndSave()
        {
            RealityMapperSetup.SetupPrototype();
            SavePreview();
        }

        private static void Render(Bounds b, Vector3 dir, string path)
        {
            var go = new GameObject("PreviewCamera");
            Camera cam = go.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.14f, 0.16f, 0.20f);
            cam.fieldOfView = 40f;
            float radius = b.extents.magnitude;
            go.transform.position = b.center + dir.normalized * radius / Mathf.Sin(cam.fieldOfView * 0.5f * Mathf.Deg2Rad);
            go.transform.LookAt(b.center);
            cam.farClipPlane = radius * 6f;

            var rt = new RenderTexture(1600, 1000, 24);
            cam.targetTexture = rt;
            cam.Render();
            RenderTexture.active = rt;
            var tex = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
            tex.Apply();
            File.WriteAllBytes(path, tex.EncodeToPNG());
            RenderTexture.active = null;
            cam.targetTexture = null;
            Object.DestroyImmediate(rt);
            Object.DestroyImmediate(tex);
            Object.DestroyImmediate(go);
            Debug.Log($"[Preview] {path}");
        }
    }
}
#endif
