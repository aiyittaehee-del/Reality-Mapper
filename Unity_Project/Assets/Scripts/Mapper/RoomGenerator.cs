using UnityEngine;
using RealityMapper.Common;

namespace RealityMapper.Mapper
{
    /// <summary>
    /// Generates a clean Low Poly rectangular room shell (floor + 4 walls) from room_bounds.
    /// </summary>
    public class RoomGenerator : MonoBehaviour
    {
        [SerializeField] private Material floorMaterial;
        [SerializeField] private Material wallMaterial;
        [SerializeField] private float wallThickness = 0.15f;
        [SerializeField] private bool cutFrontWallLow = true;

        public void ConfigureMaterials(Material floorMat, Material wallMat)
        {
            floorMaterial = floorMat;
            wallMaterial = wallMat;
        }

        public Transform BuildRoom(RoomBoundsData bounds, Transform parent)
        {
            if (bounds == null) bounds = new RoomBoundsData();

            GameObject shell = new GameObject("RoomShell");
            shell.transform.SetParent(parent, false);

            float w = Mathf.Max(2.0f, bounds.width);
            float d = Mathf.Max(2.0f, bounds.depth);
            float h = Mathf.Max(1.8f, bounds.height);
            float cx = bounds.center_x;
            float cz = bounds.center_z;
            float fy = bounds.floor_y;

            // Floor
            CreateBox("Floor", shell.transform,
                new Vector3(cx, fy - 0.05f, cz),
                new Vector3(w, 0.1f, d),
                floorMaterial);

            // Back Wall (+Z)
            CreateBox("Wall_Back", shell.transform,
                new Vector3(cx, fy + h * 0.5f, cz + d * 0.5f + wallThickness * 0.5f),
                new Vector3(w + wallThickness * 2f, h, wallThickness),
                wallMaterial);

            // Left Wall (-X)
            CreateBox("Wall_Left", shell.transform,
                new Vector3(cx - w * 0.5f - wallThickness * 0.5f, fy + h * 0.5f, cz),
                new Vector3(wallThickness, h, d),
                wallMaterial);

            // Right Wall (+X)
            CreateBox("Wall_Right", shell.transform,
                new Vector3(cx + w * 0.5f + wallThickness * 0.5f, fy + h * 0.5f, cz),
                new Vector3(wallThickness, h, d),
                wallMaterial);

            // Front Wall (-Z): low cutaway height so camera view into the room isn't blocked
            float frontH = cutFrontWallLow ? 0.35f : h;
            CreateBox("Wall_Front", shell.transform,
                new Vector3(cx, fy + frontH * 0.5f, cz - d * 0.5f - wallThickness * 0.5f),
                new Vector3(w + wallThickness * 2f, frontH, wallThickness),
                wallMaterial);

            return shell.transform;
        }

        private GameObject CreateBox(string objName, Transform parent, Vector3 pos, Vector3 scale, Material mat)
        {
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = objName;
            go.transform.SetParent(parent, false);
            go.transform.position = pos;
            go.transform.localScale = scale;
            if (mat != null)
            {
                go.GetComponent<Renderer>().sharedMaterial = mat;
            }
            return go;
        }
    }
}
