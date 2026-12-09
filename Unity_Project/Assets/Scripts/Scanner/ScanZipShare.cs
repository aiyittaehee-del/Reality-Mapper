using System;
using System.IO;
using System.IO.Compression;
using UnityEngine;

namespace RealityMapper.Scanner
{
    /// <summary>
    /// Fallback for when the phone cannot reach the PC: zips a scan into the phone's
    /// Download/RealityMapper folder and opens the Android share sheet (KakaoTalk, Drive, ...).
    /// </summary>
    public static class ScanZipShare
    {
        public static string ZipAndShare(string scanId, string folder)
        {
            string zipName = scanId + ".zip";
            string zipPath = Path.Combine(Application.temporaryCachePath, zipName);
            if (File.Exists(zipPath)) File.Delete(zipPath);
            ZipFile.CreateFromDirectory(folder, zipPath);

#if UNITY_ANDROID && !UNITY_EDITOR
            byte[] bytes = File.ReadAllBytes(zipPath);
            using (var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
            using (var activity = player.GetStatic<AndroidJavaObject>("currentActivity"))
            using (var resolver = activity.Call<AndroidJavaObject>("getContentResolver"))
            using (var downloads = new AndroidJavaClass("android.provider.MediaStore$Downloads"))
            using (var collection = downloads.GetStatic<AndroidJavaObject>("EXTERNAL_CONTENT_URI"))
            using (var values = new AndroidJavaObject("android.content.ContentValues"))
            {
                // MediaStore (API 29+) needs no storage permission.
                values.Call("put", "_display_name", zipName);
                values.Call("put", "mime_type", "application/zip");
                values.Call("put", "relative_path", "Download/RealityMapper");
                using (var uri = resolver.Call<AndroidJavaObject>("insert", collection, values))
                {
                    if (uri == null) throw new IOException("MediaStore insert failed");
                    using (var stream = resolver.Call<AndroidJavaObject>("openOutputStream", uri))
                    {
                        stream.Call("write", (sbyte[])(Array)bytes);
                        stream.Call("close");
                    }

                    using (var intentClass = new AndroidJavaClass("android.content.Intent"))
                    using (var intent = new AndroidJavaObject("android.content.Intent", "android.intent.action.SEND"))
                    {
                        intent.Call<AndroidJavaObject>("setType", "application/zip").Dispose();
                        intent.Call<AndroidJavaObject>("putExtra", "android.intent.extra.STREAM", uri).Dispose();
                        intent.Call<AndroidJavaObject>("addFlags", 1).Dispose(); // FLAG_GRANT_READ_URI_PERMISSION
                        using (var chooser = intentClass.CallStatic<AndroidJavaObject>("createChooser", intent, "Send scan to PC"))
                            activity.Call("startActivity", chooser);
                    }
                }
            }
            File.Delete(zipPath);
            return $"Saved Download/RealityMapper/{zipName}";
#else
            return $"Saved {zipPath}";
#endif
        }
    }
}
