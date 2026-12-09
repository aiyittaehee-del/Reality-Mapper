using System;
using UnityEngine;

namespace RealityMapper.Common
{
    [Serializable]
    public class SceneMapData
    {
        public string schema_version;
        public string scan_id;
        public RoomBoundsData room_bounds;
        public DetectedObjectData[] objects;
    }

    [Serializable]
    public class RoomBoundsData
    {
        public float width = 5.0f;
        public float height = 2.7f;
        public float depth = 4.5f;
        public float center_x = 0.0f;
        public float center_z = 2.25f;
        public float floor_y = 0.0f;
    }

    [Serializable]
    public class DetectedObjectData
    {
        public string id;
        public string label;
        public float confidence;
        public float[] position; // [x, y, z] bottom-center in Unity world meters
        public float yaw_deg;
        public float[] size;     // [width, height, depth] in meters
        public int source_frames;

        public Vector3 GetPosition()
        {
            if (position == null || position.Length < 3) return Vector3.zero;
            return new Vector3(position[0], position[1], position[2]);
        }

        public Vector3 GetSize()
        {
            if (size == null || size.Length < 3) return Vector3.one;
            return new Vector3(
                Mathf.Max(0.1f, size[0]),
                Mathf.Max(0.1f, size[1]),
                Mathf.Max(0.1f, size[2])
            );
        }
    }
}
