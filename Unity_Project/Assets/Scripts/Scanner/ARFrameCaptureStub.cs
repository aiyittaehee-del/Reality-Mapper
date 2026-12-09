using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace RealityMapper.Scanner
{
    [Serializable]
    public class ScanMetaManifest
    {
        public string scan_id;
        public string device_model = "SM-S937N";
        public string depth_unit = "millimeters";
        public List<CapturedFrameMeta> frames = new List<CapturedFrameMeta>();
    }

    [Serializable]
    public class CapturedFrameMeta
    {
        public int frame_index;
        public string rgb_file;
        public string depth_file;
        public int image_width;
        public int image_height;
        public CameraIntrinsicsData intrinsics;
        public CameraPoseUnityData camera_pose_unity;
    }

    [Serializable]
    public class CameraIntrinsicsData
    {
        public float fx;
        public float fy;
        public float cx;
        public float cy;
    }

    [Serializable]
    public class CameraPoseUnityData
    {
        public float[] position;      // [x, y, z]
        public float[] rotation_xyzw; // [x, y, z, w]
    }

    /// <summary>
    /// M3 Android AR Scanner placeholder.
    /// Captures RGB + 16-bit Depth + Camera Pose in the exact format expected by AI_Pipeline.
    /// Once AR Foundation & ARCore XR Plugin are installed in M3, connect XRCpuImage here.
    /// </summary>
    public class ARFrameCaptureStub : MonoBehaviour
    {
        [SerializeField] private string scanId = "room_scan_01";
        [SerializeField] private Camera arCamera;

        private ScanMetaManifest manifest;
        private string outputFolder;

        private void Start()
        {
            if (arCamera == null) arCamera = Camera.main;
            outputFolder = Path.Combine(Application.persistentDataPath, scanId);
            Directory.CreateDirectory(outputFolder);

            manifest = new ScanMetaManifest
            {
                scan_id = scanId,
                device_model = SystemInfo.deviceModel
            };
        }

        public void RecordFrameMetadata(string rgbFileName, string depthFileName, int width, int height,
            float fx, float fy, float cx, float cy)
        {
            if (arCamera == null) return;

            Transform camTr = arCamera.transform;
            Vector3 p = camTr.position;
            Quaternion q = camTr.rotation;

            manifest.frames.Add(new CapturedFrameMeta
            {
                frame_index = manifest.frames.Count,
                rgb_file = rgbFileName,
                depth_file = depthFileName,
                image_width = width,
                image_height = height,
                intrinsics = new CameraIntrinsicsData { fx = fx, fy = fy, cx = cx, cy = cy },
                camera_pose_unity = new CameraPoseUnityData
                {
                    position = new[] { p.x, p.y, p.z },
                    rotation_xyzw = new[] { q.x, q.y, q.z, q.w }
                }
            });

            string metaPath = Path.Combine(outputFolder, "frames_meta.json");
            File.WriteAllText(metaPath, JsonUtility.ToJson(manifest, true));
            Debug.Log($"[ARFrameCaptureStub] Saved frame #{manifest.frames.Count - 1} metadata -> {metaPath}");
        }
    }
}
