#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using RealityMapper.Scanner;

#if AR_FOUNDATION_READY
using Unity.XR.CoreUtils;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.XR;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.ARSubsystems;
#endif

namespace RealityMapper.Editor
{
    public static class RealityMapperM3Setup
    {
        private const string ScannerScenePath = "Assets/Scenes/01_ARScanner.unity";
        private const string MapperScenePath = "Assets/Scenes/02_RoomMapper.unity";
        internal const string DefineSymbol = "AR_FOUNDATION_READY";

        [MenuItem("RealityMapper/M3/1. Enable ARFoundation 6 & ARCore Packages", false, 10)]
        public static void EnableARPackages()
        {
            string manifestPath = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Packages", "manifest.json"));
            if (!File.Exists(manifestPath))
            {
                Debug.LogError($"[RealityMapperM3] manifest.json not found at {manifestPath}");
                return;
            }

            string json = File.ReadAllText(manifestPath);
            bool modified = false;

            modified |= EnsurePackageInManifest(ref json, "com.unity.xr.arfoundation", "6.0.8");
            modified |= EnsurePackageInManifest(ref json, "com.unity.xr.arcore", "6.0.8");
            modified |= EnsurePackageInManifest(ref json, "com.unity.xr.management", "4.5.0");

            if (modified)
            {
                File.WriteAllText(manifestPath, json);
            }

            AddDefineSymbol(NamedBuildTarget.Android, DefineSymbol);
            AddDefineSymbol(NamedBuildTarget.Standalone, DefineSymbol);

            UnityEditor.PackageManager.Client.Resolve();
            AssetDatabase.Refresh();

            EditorUtility.DisplayDialog(
                "M3 Packages Enabled",
                "AR Foundation 6.0.8, Google ARCore XR Plugin 6.0.8, and XR Plug-in Management have been added.\n\n" +
                "Wait for Unity Package Manager to finish resolving, then run:\n" +
                "RealityMapper > M3 > 2. Build 01_ARScanner Scene & Android Settings",
                "OK");
        }

        [MenuItem("RealityMapper/M3/2. Build 01_ARScanner Scene & Configure Android (SM-S937N)", false, 11)]
        public static void BuildARScannerScene()
        {
#if !AR_FOUNDATION_READY
            EditorUtility.DisplayDialog(
                "AR Foundation Not Enabled",
                "Please run 'RealityMapper > M3 > 1. Enable ARFoundation 6 & ARCore Packages' first and wait for compilation to finish.",
                "OK");
            return;
#else
            EnsureScenesFolder();
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            // 1. AR Session
            GameObject sessionObj = new GameObject("AR Session");
            sessionObj.AddComponent<ARSession>();
            sessionObj.AddComponent<ARInputManager>();

            // 2. XR Origin + AR Camera + Occlusion (Depth API) + Plane Manager
            GameObject originObj = new GameObject("XR Origin");
            XROrigin xrOrigin = originObj.AddComponent<XROrigin>();

            GameObject cameraOffset = new GameObject("Camera Offset");
            cameraOffset.transform.SetParent(originObj.transform, false);
            xrOrigin.CameraFloorOffsetObject = cameraOffset;

            GameObject camObj = new GameObject("Main Camera");
            camObj.tag = "MainCamera";
            camObj.transform.SetParent(cameraOffset.transform, false);
            Camera cam = camObj.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = Color.black;
            cam.nearClipPlane = 0.1f;
            cam.farClipPlane = 20f;
            camObj.AddComponent<AudioListener>();

            TrackedPoseDriver poseDriver = camObj.AddComponent<TrackedPoseDriver>();
            poseDriver.trackingType = TrackedPoseDriver.TrackingType.RotationAndPosition;
            // Without these bindings the camera pose never moves.
            var posAction = new InputAction("Position", binding: "<XRHMD>/centerEyePosition", expectedControlType: "Vector3");
            posAction.AddBinding("<HandheldARInputDevice>/devicePosition");
            var rotAction = new InputAction("Rotation", binding: "<XRHMD>/centerEyeRotation", expectedControlType: "Quaternion");
            rotAction.AddBinding("<HandheldARInputDevice>/deviceRotation");
            poseDriver.positionInput = new InputActionProperty(posAction);
            poseDriver.rotationInput = new InputActionProperty(rotAction);

            ARCameraManager camMgr = camObj.AddComponent<ARCameraManager>();
            camMgr.requestedFacingDirection = CameraFacingDirection.World;

            camObj.AddComponent<ARCameraBackground>();

            AROcclusionManager occMgr = camObj.AddComponent<AROcclusionManager>();
            occMgr.requestedEnvironmentDepthMode = EnvironmentDepthMode.Best;

            xrOrigin.Camera = cam;

            ARPlaneManager planeMgr = originObj.AddComponent<ARPlaneManager>();
            planeMgr.requestedDetectionMode = PlaneDetectionMode.Horizontal;

            // 3. Mobile Touch UI + Scanner Controller
            GameObject controllerObj = BuildScannerUIAndController(camMgr, occMgr);

            // 4. EventSystem
            GameObject esObj = new GameObject("EventSystem");
            esObj.AddComponent<EventSystem>();
#if ENABLE_INPUT_SYSTEM
            esObj.AddComponent<UnityEngine.InputSystem.UI.InputSystemUIInputModule>();
#else
            esObj.AddComponent<StandaloneInputModule>();
#endif

            EditorSceneManager.SaveScene(scene, ScannerScenePath);
            ConfigureAndroidPlayerSettings();
            ConfigureBuildScenes();
            AssetDatabase.Refresh();

            EditorUtility.DisplayDialog(
                "01_ARScanner Built!",
                "Scene saved to Assets/Scenes/01_ARScanner.unity and Android settings configured for Galaxy S25 Edge (SM-S937N).\n\n" +
                "IMPORTANT LAST STEP BEFORE BUILDING APK:\n" +
                "Open Edit > Project Settings > XR Plug-in Management > Android tab, and check 'Google ARCore'!",
                "OK");
#endif
        }

#if AR_FOUNDATION_READY
        private static GameObject BuildScannerUIAndController(ARCameraManager camMgr, AROcclusionManager occMgr)
        {
            GameObject canvasObj = new GameObject("ScannerCanvas");
            Canvas canvas = canvasObj.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            CanvasScaler scaler = canvasObj.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            canvasObj.AddComponent<GraphicRaycaster>();

            Font uiFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

            // Top Status Bar
            Text statusText = CreatePanelText(canvasObj.transform, "StatusPanel",
                new Vector2(0.03f, 0.78f), new Vector2(0.97f, 0.96f),
                "Initializing ARCore Depth API...", uiFont, 32);

            // Server URL Input (bottom-left)
            InputField urlInput = CreateInputField(canvasObj.transform, "ServerUrlInput",
                new Vector2(0.03f, 0.04f), new Vector2(0.36f, 0.16f),
                "http://192.168.0.10:8000", uiFont);

            // Action Buttons (bottom-right)
            Button captureBtn = CreateButton(canvasObj.transform, "Btn_Capture",
                new Vector2(0.38f, 0.04f), new Vector2(0.55f, 0.18f),
                "CAPTURE", new Color(0.16f, 0.62f, 0.32f), uiFont);

            Button uploadBtn = CreateButton(canvasObj.transform, "Btn_Upload",
                new Vector2(0.57f, 0.04f), new Vector2(0.71f, 0.18f),
                "UPLOAD", new Color(0.18f, 0.48f, 0.85f), uiFont);

            Button shareBtn = CreateButton(canvasObj.transform, "Btn_ShareZip",
                new Vector2(0.73f, 0.04f), new Vector2(0.85f, 0.18f),
                "ZIP", new Color(0.50f, 0.36f, 0.70f), uiFont);

            Button resetBtn = CreateButton(canvasObj.transform, "Btn_Reset",
                new Vector2(0.87f, 0.04f), new Vector2(0.97f, 0.18f),
                "NEW", new Color(0.55f, 0.25f, 0.25f), uiFont);

            GameObject mgrObj = new GameObject("ARScannerController");
            ScanHttpUploader uploader = mgrObj.AddComponent<ScanHttpUploader>();
            ARScannerController controller = mgrObj.AddComponent<ARScannerController>();
            controller.ConfigureUI(statusText, urlInput, captureBtn, uploadBtn, shareBtn, resetBtn, uploader);
            controller.ConfigureAR(camMgr, occMgr);

            return mgrObj;
        }
#endif

        private static void ConfigureAndroidPlayerSettings()
        {
            PlayerSettings.companyName = "RealityMapper";
            PlayerSettings.productName = "RealityMapperScanner";
            PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.Android, "com.realitymapper.scanner");
            PlayerSettings.Android.minSdkVersion = AndroidSdkVersions.AndroidApiLevel29;
            PlayerSettings.Android.targetSdkVersion = AndroidSdkVersions.AndroidApiLevelAuto;
            PlayerSettings.SetScriptingBackend(NamedBuildTarget.Android, ScriptingImplementation.IL2CPP);
            PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
            PlayerSettings.defaultInterfaceOrientation = UIOrientation.LandscapeLeft;
            PlayerSettings.insecureHttpOption = InsecureHttpOption.AlwaysAllowed; // Allow local Wi-Fi HTTP upload

            // ARCore background rendering is safest with OpenGLES3
            PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.Android, false);
            PlayerSettings.SetGraphicsAPIs(BuildTarget.Android, new[] { UnityEngine.Rendering.GraphicsDeviceType.OpenGLES3 });
        }

        private static void ConfigureBuildScenes()
        {
            var scenes = new List<EditorBuildSettingsScene>();
            if (File.Exists(ScannerScenePath)) scenes.Add(new EditorBuildSettingsScene(ScannerScenePath, true));
            if (File.Exists(MapperScenePath)) scenes.Add(new EditorBuildSettingsScene(MapperScenePath, false));
            EditorBuildSettings.scenes = scenes.ToArray();
        }

        private static bool EnsurePackageInManifest(ref string json, string pkgName, string version)
        {
            if (json.Contains($"\"{pkgName}\"")) return false;
            int idx = json.IndexOf("\"dependencies\": {", StringComparison.Ordinal);
            if (idx < 0) return false;
            int braceIdx = json.IndexOf('{', idx);
            string insert = $"\n    \"{pkgName}\": \"{version}\",";
            json = json.Insert(braceIdx + 1, insert);
            return true;
        }

        internal static void AddDefineSymbol(NamedBuildTarget target, string symbol)
        {
            string current = PlayerSettings.GetScriptingDefineSymbols(target);
            if (!current.Contains(symbol))
            {
                string updated = string.IsNullOrEmpty(current) ? symbol : $"{current};{symbol}";
                PlayerSettings.SetScriptingDefineSymbols(target, updated);
            }
        }

        private static void EnsureScenesFolder()
        {
            if (!AssetDatabase.IsValidFolder("Assets/Scenes"))
                AssetDatabase.CreateFolder("Assets", "Scenes");
        }

        private static Text CreatePanelText(Transform parent, string name, Vector2 min, Vector2 max, string initial, Font font, int size)
        {
            GameObject panel = new GameObject(name);
            panel.transform.SetParent(parent, false);
            RectTransform rt = panel.AddComponent<RectTransform>();
            rt.anchorMin = min;
            rt.anchorMax = max;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;

            Image bg = panel.AddComponent<Image>();
            bg.color = new Color(0f, 0f, 0f, 0.55f);

            GameObject txtObj = new GameObject("Text");
            txtObj.transform.SetParent(panel.transform, false);
            RectTransform trt = txtObj.AddComponent<RectTransform>();
            trt.anchorMin = Vector2.zero;
            trt.anchorMax = Vector2.one;
            trt.offsetMin = new Vector2(20, 10);
            trt.offsetMax = new Vector2(-20, -10);

            Text txt = txtObj.AddComponent<Text>();
            txt.font = font;
            txt.fontSize = size;
            txt.color = Color.white;
            txt.alignment = TextAnchor.MiddleLeft;
            txt.text = initial;
            return txt;
        }

        private static Button CreateButton(Transform parent, string name, Vector2 min, Vector2 max, string label, Color color, Font font)
        {
            GameObject btnObj = new GameObject(name);
            btnObj.transform.SetParent(parent, false);
            RectTransform rt = btnObj.AddComponent<RectTransform>();
            rt.anchorMin = min;
            rt.anchorMax = max;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;

            Image img = btnObj.AddComponent<Image>();
            img.color = color;

            Button btn = btnObj.AddComponent<Button>();

            GameObject txtObj = new GameObject("Label");
            txtObj.transform.SetParent(btnObj.transform, false);
            RectTransform trt = txtObj.AddComponent<RectTransform>();
            trt.anchorMin = Vector2.zero;
            trt.anchorMax = Vector2.one;
            trt.offsetMin = Vector2.zero;
            trt.offsetMax = Vector2.zero;

            Text txt = txtObj.AddComponent<Text>();
            txt.font = font;
            txt.fontSize = 32;
            txt.fontStyle = FontStyle.Bold;
            txt.color = Color.white;
            txt.alignment = TextAnchor.MiddleCenter;
            txt.text = label;
            return btn;
        }

        private static InputField CreateInputField(Transform parent, string name, Vector2 min, Vector2 max, string placeholderText, Font font)
        {
            GameObject obj = new GameObject(name);
            obj.transform.SetParent(parent, false);
            RectTransform rt = obj.AddComponent<RectTransform>();
            rt.anchorMin = min;
            rt.anchorMax = max;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;

            Image img = obj.AddComponent<Image>();
            img.color = new Color(0.12f, 0.14f, 0.18f, 0.85f);

            InputField input = obj.AddComponent<InputField>();

            GameObject txtObj = new GameObject("Text");
            txtObj.transform.SetParent(obj.transform, false);
            RectTransform trt = txtObj.AddComponent<RectTransform>();
            trt.anchorMin = Vector2.zero;
            trt.anchorMax = Vector2.one;
            trt.offsetMin = new Vector2(18, 8);
            trt.offsetMax = new Vector2(-18, -8);

            Text txt = txtObj.AddComponent<Text>();
            txt.font = font;
            txt.fontSize = 28;
            txt.color = Color.white;
            txt.alignment = TextAnchor.MiddleLeft;
            txt.supportRichText = false;

            input.textComponent = txt;
            input.text = placeholderText;
            return input;
        }
    }
}
#endif
