using System;
using System.IO;
using Unity.Collections;
using UnityEngine;
using UnityEngine.UI;
#if AR_FOUNDATION_READY
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.ARSubsystems;
#endif

namespace RealityMapper.Scanner
{
    /// <summary>
    /// M3 Android ARCore Scanner for Samsung Galaxy S25 Edge (SM-S937N).
    /// Captures aligned RGB + 16-bit millimeter Depth PNG + Camera Intrinsics + Unity World Pose
    /// and uploads them over Wi-Fi to the Python AI_Pipeline server.
    /// </summary>
    public class ARScannerController : MonoBehaviour
    {
        [Header("Server Settings")]
        [SerializeField] private string defaultServerUrl = "http://192.168.0.10:8000";
        [SerializeField] private string scanIdPrefix = "s25_room";

        [Header("Capture Settings")]
        [Tooltip("Downscale RGB width to keep Wi-Fi upload & YOLO inference fast (0 = native).")]
        [SerializeField] private int maxRgbWidth = 960;
        [SerializeField] private int jpgQuality = 85;

        [Header("UI References")]
        [SerializeField] private Text statusText;
        [SerializeField] private InputField serverUrlInput;
        [SerializeField] private Button captureButton;
        [SerializeField] private Button uploadButton;
        [SerializeField] private Button shareButton;
        [SerializeField] private Button resetButton;

        [Header("Dependencies")]
        [SerializeField] private ScanHttpUploader uploader;
#if AR_FOUNDATION_READY
        [SerializeField] private ARCameraManager arCameraManager;
        [SerializeField] private AROcclusionManager arOcclusionManager;
#endif

        private string currentScanId;
        private string currentScanFolder;
        private ScanMetaManifest manifest;
        private Camera mainCam;
        private string lastMessage = "";
#if AR_FOUNDATION_READY
        private bool cameraConfigChosen;
#endif

        public void ConfigureUI(
            Text status,
            InputField urlInput,
            Button captureBtn,
            Button uploadBtn,
            Button shareBtn,
            Button resetBtn,
            ScanHttpUploader httpUploader)
        {
            statusText = status;
            serverUrlInput = urlInput;
            captureButton = captureBtn;
            uploadButton = uploadBtn;
            shareButton = shareBtn;
            resetButton = resetBtn;
            uploader = httpUploader;
        }

#if AR_FOUNDATION_READY
        public void ConfigureAR(ARCameraManager camMgr, AROcclusionManager occMgr)
        {
            arCameraManager = camMgr;
            arOcclusionManager = occMgr;
        }
#endif

        private void Start()
        {
            // Lock landscape-left so ARCore sensor CPU images match Unity camera intrinsics 1:1
            Screen.orientation = ScreenOrientation.LandscapeLeft;
            Screen.sleepTimeout = SleepTimeout.NeverSleep;

            mainCam = Camera.main;
            if (uploader == null) uploader = GetComponent<ScanHttpUploader>();

            if (serverUrlInput != null)
            {
                string savedUrl = PlayerPrefs.GetString("RM_ServerUrl", defaultServerUrl);
                serverUrlInput.text = savedUrl;
                serverUrlInput.onEndEdit.AddListener(val =>
                {
                    PlayerPrefs.SetString("RM_ServerUrl", val);
                    PlayerPrefs.Save();
                });
            }

            if (captureButton != null) captureButton.onClick.AddListener(OnCaptureClicked);
            if (uploadButton != null) uploadButton.onClick.AddListener(OnUploadClicked);
            if (shareButton != null) shareButton.onClick.AddListener(OnShareZipClicked);
            if (resetButton != null) resetButton.onClick.AddListener(StartNewScanSession);

            StartNewScanSession();

            Application.deepLinkActivated += OnDeepLink;
            if (!string.IsNullOrEmpty(Application.absoluteURL)) OnDeepLink(Application.absoluteURL);
        }

        private void OnDestroy()
        {
            Application.deepLinkActivated -= OnDeepLink;
        }

        // realitymapper://connect?url=http%3A%2F%2F172.16.0.5%3A8000 (link on the PC's web page)
        private void OnDeepLink(string link)
        {
            int at = link.IndexOf("url=", StringComparison.Ordinal);
            if (at < 0) return;
            string url = Uri.UnescapeDataString(link.Substring(at + 4));
            if (!url.StartsWith("http://") && !url.StartsWith("https://")) return;
            if (serverUrlInput != null) serverUrlInput.text = url;
            PlayerPrefs.SetString("RM_ServerUrl", url);
            PlayerPrefs.Save();
            SetStatus($"PC connected: {url}");
        }

        private void Update()
        {
#if AR_FOUNDATION_READY
            ChooseWidescreenCameraConfig();
            if (statusText != null && arOcclusionManager != null && (Time.frameCount % 20 == 0))
            {
                Supported depthState = arOcclusionManager.descriptor != null
                    ? arOcclusionManager.descriptor.environmentDepthImageSupported
                    : Supported.Unknown;
                int count = manifest != null ? manifest.frames.Count : 0;
                statusText.text = $"Scan: {currentScanId} | Frames: {count}\n" +
                                  $"Depth API ({SystemInfo.deviceModel}): {depthState}\n{lastMessage}";
            }
#endif
        }

        public void StartNewScanSession()
        {
            currentScanId = $"{scanIdPrefix}_{DateTime.Now:yyyyMMdd_HHmmss}";
            currentScanFolder = Path.Combine(Application.persistentDataPath, "Scans", currentScanId);
            Directory.CreateDirectory(currentScanFolder);

            manifest = new ScanMetaManifest
            {
                scan_id = currentScanId,
                device_model = SystemInfo.deviceModel,
                depth_unit = "millimeters"
            };

            SetStatus($"New scan ready: {currentScanId}\nMove phone gently 20~30cm, then tap Capture.");
        }

        public void OnCaptureClicked()
        {
#if AR_FOUNDATION_READY
            CaptureArFrame();
#else
            SetStatus("AR Foundation is not enabled yet. Run Menu: RealityMapper > M3 > 1. Enable ARFoundation.");
#endif
        }

        public void OnUploadClicked()
        {
            if (uploader == null)
            {
                SetStatus("ScanHttpUploader missing.");
                return;
            }

            string url = serverUrlInput != null ? serverUrlInput.text.Trim() : defaultServerUrl;
            PlayerPrefs.SetString("RM_ServerUrl", url);
            PlayerPrefs.Save();

            SetStatus($"Uploading {manifest.frames.Count} frames to {url} ...");
            uploader.UploadScanFolder(url, currentScanId, currentScanFolder, (ok, msg) =>
            {
                SetStatus(msg);
            });
        }

        public void OnShareZipClicked()
        {
            if (manifest == null || manifest.frames.Count == 0)
            {
                SetStatus("Capture at least one frame first.");
                return;
            }
            try
            {
                SetStatus(ScanZipShare.ZipAndShare(currentScanId, currentScanFolder));
            }
            catch (Exception e)
            {
                SetStatus($"ZIP failed: {e.Message}");
            }
        }

        private void SetStatus(string msg)
        {
            lastMessage = msg;
            if (statusText != null) statusText.text = msg;
            Debug.Log($"[ARScannerController] {msg}");
        }

#if AR_FOUNDATION_READY
        // The depth map is widescreen; a 4:3 CPU image would cover a different field of view.
        private void ChooseWidescreenCameraConfig()
        {
            if (cameraConfigChosen || arCameraManager == null || ARSession.state != ARSessionState.SessionTracking) return;
            using (var configs = arCameraManager.GetConfigurations(Allocator.Temp))
            {
                if (!configs.IsCreated || configs.Length == 0) return;
                cameraConfigChosen = true;
                XRCameraConfiguration? best = null;
                foreach (var cfg in configs)
                {
                    if (Mathf.Abs((float)cfg.width / cfg.height - 16f / 9f) > 0.03f) continue;
                    if (best == null || cfg.width > best.Value.width) best = cfg;
                }
                if (best == null) return;
                try { arCameraManager.currentConfiguration = best; }
                catch (Exception e) { Debug.LogWarning($"[ARScannerController] Camera config: {e.Message}"); }
            }
        }

        private void CaptureArFrame()
        {
            if (arCameraManager == null || arOcclusionManager == null)
            {
                SetStatus("Missing ARCameraManager or AROcclusionManager.");
                return;
            }

            if (!arCameraManager.TryGetIntrinsics(out XRCameraIntrinsics intrinsics))
            {
                SetStatus("Camera intrinsics not ready yet. Point at a lit textured surface.");
                return;
            }

            if (!arCameraManager.TryAcquireLatestCpuImage(out XRCpuImage rgbImage))
            {
                SetStatus("Failed to acquire RGB CPU image. Try again.");
                return;
            }

            if (!arOcclusionManager.TryAcquireEnvironmentDepthCpuImage(out XRCpuImage depthImage))
            {
                rgbImage.Dispose();
                SetStatus("Depth image not ready yet. Move phone 20~30cm slowly first.");
                return;
            }

            int idx = manifest.frames.Count;
            string rgbName = $"rgb_{idx:D4}.jpg";
            string depthName = $"depth_{idx:D4}.png";

            int outW = rgbImage.width;
            int outH = rgbImage.height;
            float scaleRatio = 1.0f;
            if (maxRgbWidth > 0 && rgbImage.width > maxRgbWidth)
            {
                scaleRatio = (float)maxRgbWidth / rgbImage.width;
                outW = maxRgbWidth;
                outH = Mathf.RoundToInt(rgbImage.height * scaleRatio);
            }

            using (rgbImage)
            using (depthImage)
            {
                SaveRgbJpg(rgbImage, outW, outH, Path.Combine(currentScanFolder, rgbName));
                if (!SaveDepth16Png(depthImage, Path.Combine(currentScanFolder, depthName)))
                {
                    SetStatus($"Unsupported depth format: {depthImage.format}");
                    return;
                }
            }

            Transform camTr = mainCam != null ? mainCam.transform : arCameraManager.transform;
            Vector3 pos = camTr.position;
            Quaternion rot = camTr.rotation;

            manifest.frames.Add(new CapturedFrameMeta
            {
                frame_index = idx,
                rgb_file = rgbName,
                depth_file = depthName,
                image_width = outW,
                image_height = outH,
                intrinsics = new CameraIntrinsicsData
                {
                    fx = intrinsics.focalLength.x * scaleRatio,
                    fy = intrinsics.focalLength.y * scaleRatio,
                    cx = intrinsics.principalPoint.x * scaleRatio,
                    cy = intrinsics.principalPoint.y * scaleRatio
                },
                camera_pose_unity = new CameraPoseUnityData
                {
                    position = new[] { pos.x, pos.y, pos.z },
                    rotation_xyzw = new[] { rot.x, rot.y, rot.z, rot.w }
                }
            });

            string metaPath = Path.Combine(currentScanFolder, "frames_meta.json");
            File.WriteAllText(metaPath, JsonUtility.ToJson(manifest, true));
            SetStatus($"Captured frame #{idx} ({outW}x{outH})! Tap Upload when done.");
        }

        private void SaveRgbJpg(XRCpuImage cpuImage, int outW, int outH, string path)
        {
            var conv = new XRCpuImage.ConversionParams
            {
                inputRect = new RectInt(0, 0, cpuImage.width, cpuImage.height),
                outputDimensions = new Vector2Int(outW, outH),
                outputFormat = TextureFormat.RGB24,
                // Texture rows start at the bottom, sensor rows at the top.
                transformation = XRCpuImage.Transformation.MirrorX
            };

            int size = cpuImage.GetConvertedDataSize(conv);
            using (var buffer = new NativeArray<byte>(size, Allocator.Temp))
            {
                cpuImage.Convert(conv, buffer);
                Texture2D tex = new Texture2D(outW, outH, TextureFormat.RGB24, false);
                tex.LoadRawTextureData(buffer);
                tex.Apply();
                byte[] jpg = tex.EncodeToJPG(jpgQuality);
                Destroy(tex);
                File.WriteAllBytes(path, jpg);
            }
        }

        // Reads the raw plane: Unity's texture conversion can drop depth to 8 bits.
        private static bool SaveDepth16Png(XRCpuImage depthImage, string path)
        {
            bool isU16 = depthImage.format == XRCpuImage.Format.DepthUint16;
            if (!isU16 && depthImage.format != XRCpuImage.Format.DepthFloat32) return false;

            int w = depthImage.width;
            int h = depthImage.height;
            XRCpuImage.Plane plane = depthImage.GetPlane(0);
            byte[] raw = plane.data.ToArray();
            var mm = new ushort[w * h];
            for (int y = 0; y < h; y++)
            {
                int dst = (h - 1 - y) * w; // PNG encoder expects bottom row first
                for (int x = 0; x < w; x++)
                {
                    int src = y * plane.rowStride + x * plane.pixelStride;
                    mm[dst + x] = isU16
                        ? BitConverter.ToUInt16(raw, src)
                        : (ushort)Mathf.Clamp(BitConverter.ToSingle(raw, src) * 1000f, 0f, 65535f);
                }
            }
            File.WriteAllBytes(path, ImageConversion.EncodeArrayToPNG(mm,
                UnityEngine.Experimental.Rendering.GraphicsFormat.R16_UNorm, (uint)w, (uint)h));
            return true;
        }
#endif
    }
}
