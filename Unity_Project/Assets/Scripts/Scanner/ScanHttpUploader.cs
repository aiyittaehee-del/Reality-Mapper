using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Networking;

namespace RealityMapper.Scanner
{
    /// <summary>
    /// Uploads captured RGB + 16-bit Depth + frames_meta.json over local Wi-Fi
    /// to AI_Pipeline (--serve mode) at POST /upload_scan.
    /// </summary>
    public class ScanHttpUploader : MonoBehaviour
    {
        public bool IsUploading { get; private set; }

        public void UploadScanFolder(
            string serverUrl,
            string scanId,
            string folderPath,
            Action<bool, string> onCompleted)
        {
            if (IsUploading)
            {
                onCompleted?.Invoke(false, "Already uploading.");
                return;
            }
            StartCoroutine(UploadRoutine(serverUrl, scanId, folderPath, onCompleted));
        }

        private IEnumerator UploadRoutine(
            string serverUrl,
            string scanId,
            string folderPath,
            Action<bool, string> onCompleted)
        {
            IsUploading = true;

            string metaPath = Path.Combine(folderPath, "frames_meta.json");
            if (!File.Exists(metaPath))
            {
                IsUploading = false;
                onCompleted?.Invoke(false, $"Missing frames_meta.json in {folderPath}");
                yield break;
            }

            List<IMultipartFormSection> form = new List<IMultipartFormSection>();
            form.Add(new MultipartFormDataSection("scan_id", scanId));
            form.Add(new MultipartFormFileSection(
                "frames_meta",
                File.ReadAllBytes(metaPath),
                "frames_meta.json",
                "application/json"));

            int fileCount = 0;
            foreach (string filePath in Directory.GetFiles(folderPath))
            {
                string fileName = Path.GetFileName(filePath);
                if (fileName == "frames_meta.json") continue;

                string ext = Path.GetExtension(fileName).ToLowerInvariant();
                if (ext != ".jpg" && ext != ".jpeg" && ext != ".png") continue;

                string mime = ext == ".png" ? "image/png" : "image/jpeg";
                form.Add(new MultipartFormFileSection("files", File.ReadAllBytes(filePath), fileName, mime));
                fileCount++;
            }

            if (fileCount == 0)
            {
                IsUploading = false;
                onCompleted?.Invoke(false, "No captured RGB/Depth files to upload.");
                yield break;
            }

            string endpoint = serverUrl.TrimEnd('/') + "/upload_scan";
            using (UnityWebRequest req = UnityWebRequest.Post(endpoint, form))
            {
                req.timeout = 300; // includes AI analysis on the PC
                yield return req.SendWebRequest();

                IsUploading = false;
                if (req.result == UnityWebRequest.Result.Success)
                {
                    onCompleted?.Invoke(true, $"Done! Room created on PC ({fileCount} files sent).");
                }
                else
                {
                    onCompleted?.Invoke(false, $"Upload failed ({req.responseCode}): {req.error}");
                }
            }
        }
    }
}
