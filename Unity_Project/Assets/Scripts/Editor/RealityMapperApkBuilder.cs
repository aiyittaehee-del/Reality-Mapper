#if UNITY_EDITOR
using System;
using System.IO;
using UnityEditor;
using UnityEditor.Android;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
#if AR_FOUNDATION_READY
using UnityEditor.XR.Management;
using UnityEditor.XR.Management.Metadata;
using UnityEngine.XR.Management;
#endif

namespace RealityMapper.Editor
{
    /// <summary>Cable-free build: produces Build/RealityMapperScanner.apk (see build_apk.bat).</summary>
    public static class RealityMapperApkBuilder
    {
        // Step 1 (its own Unity run, because both settings need a recompile).
        public static void Prepare()
        {
            RealityMapperM3Setup.AddDefineSymbol(NamedBuildTarget.Android, RealityMapperM3Setup.DefineSymbol);
            RealityMapperM3Setup.AddDefineSymbol(NamedBuildTarget.Standalone, RealityMapperM3Setup.DefineSymbol);

            // TrackedPoseDriver only works with the new Input System (1).
            var so = new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/ProjectSettings.asset")[0]);
            so.FindProperty("activeInputHandler").intValue = 1;
            so.ApplyModifiedPropertiesWithoutUndo();
            AssetDatabase.SaveAssets();
        }

        // Step 2
        public static void Build()
        {
#if !AR_FOUNDATION_READY
            throw new BuildFailedException("Run RealityMapperApkBuilder.Prepare first.");
#else
            VerifyDepthPngIs16Bit();
            RealityMapperM3Setup.BuildARScannerScene();
            EnableArCoreLoader();
            PlayerSettings.Android.forceInternetPermission = true;
            AssetDatabase.SaveAssets();

            string apk = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "Build", "RealityMapperScanner.apk"));
            Directory.CreateDirectory(Path.GetDirectoryName(apk));
            EditorUserBuildSettings.buildAppBundle = false;

            BuildReport report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = new[] { "Assets/Scenes/01_ARScanner.unity" },
                locationPathName = apk,
                target = BuildTarget.Android,
                targetGroup = BuildTargetGroup.Android
            });
            if (report.summary.result != BuildResult.Succeeded)
                throw new BuildFailedException($"APK build failed: {report.summary.result}");
            Debug.Log($"[ApkBuilder] OK -> {apk}");
#endif
        }

        private static void VerifyDepthPngIs16Bit()
        {
            byte[] png = ImageConversion.EncodeArrayToPNG(new ushort[] { 1234, 0, 300, 8000 },
                UnityEngine.Experimental.Rendering.GraphicsFormat.R16_UNorm, 2, 2);
            if (png[24] != 16 || png[25] != 0) // IHDR bit depth / greyscale
                throw new BuildFailedException($"Depth PNG is {png[24]}-bit, colour type {png[25]}; expected 16-bit greyscale.");
        }

#if AR_FOUNDATION_READY
        private static void EnableArCoreLoader()
        {
            const string path = "Assets/XR/XRGeneralSettingsPerBuildTarget.asset";
            if (!EditorBuildSettings.TryGetConfigObject(XRGeneralSettings.k_SettingsKey, out XRGeneralSettingsPerBuildTarget perTarget) || perTarget == null)
            {
                Directory.CreateDirectory("Assets/XR");
                perTarget = ScriptableObject.CreateInstance<XRGeneralSettingsPerBuildTarget>();
                AssetDatabase.CreateAsset(perTarget, path);
                EditorBuildSettings.AddConfigObject(XRGeneralSettings.k_SettingsKey, perTarget, true);
            }
            if (!perTarget.HasManagerSettingsForBuildTarget(BuildTargetGroup.Android))
                perTarget.CreateDefaultManagerSettingsForBuildTarget(BuildTargetGroup.Android);

            XRManagerSettings manager = perTarget.ManagerSettingsForBuildTarget(BuildTargetGroup.Android);
            if (!XRPackageMetadataStore.AssignLoader(manager, "UnityEngine.XR.ARCore.ARCoreLoader", BuildTargetGroup.Android)
                || manager.activeLoaders.Count == 0)
                throw new BuildFailedException("Could not enable the ARCore loader.");
            EditorUtility.SetDirty(manager);
            EditorUtility.SetDirty(perTarget);
        }
#endif
    }

    /// <summary>Adds realitymapper:// links so the PC's web page can hand its address to the app.</summary>
    public class DeepLinkManifest : IPostGenerateGradleAndroidProject
    {
        public int callbackOrder => 100;

        public void OnPostGenerateGradleAndroidProject(string unityLibraryPath)
        {
            string file = Path.Combine(unityLibraryPath, "src", "main", "AndroidManifest.xml");
            string xml = File.ReadAllText(file);
            bool hasLink = xml.Contains("android:scheme=\"realitymapper\""); // file is reused by incremental builds
            int at = xml.IndexOf("</activity>", StringComparison.Ordinal);
            if (at < 0) throw new BuildFailedException("No <activity> in generated AndroidManifest.xml");
            if (!hasLink) xml = xml.Insert(at,
                "<intent-filter><action android:name=\"android.intent.action.VIEW\" />" +
                "<category android:name=\"android.intent.category.DEFAULT\" />" +
                "<category android:name=\"android.intent.category.BROWSABLE\" />" +
                "<data android:scheme=\"realitymapper\" android:host=\"connect\" /></intent-filter>");
            // The PC server is plain http:// on the local network.
            if (!xml.Contains("usesCleartextTraffic"))
                xml = xml.Replace("<application", "<application android:usesCleartextTraffic=\"true\"");
            File.WriteAllText(file, xml);
        }
    }
}
#endif
