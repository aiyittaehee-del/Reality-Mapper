using System;
using System.Collections.Generic;
using UnityEngine;

namespace RealityMapper.Mapper
{
    [Serializable]
    public class PrefabCatalogEntry
    {
        public string label;
        public GameObject prefab;
        [Tooltip("Authoring footprint (width, height, depth) in meters for proportional scaling.")]
        public Vector3 baseSize = Vector3.one;
    }

    [CreateAssetMenu(fileName = "PrefabCatalog", menuName = "RealityMapper/Prefab Catalog")]
    public class PrefabCatalog : ScriptableObject
    {
        [SerializeField] private List<PrefabCatalogEntry> entries = new List<PrefabCatalogEntry>();
        [SerializeField] private GameObject fallbackPrefab;

        public GameObject FallbackPrefab => fallbackPrefab;

        public void SetEntries(List<PrefabCatalogEntry> newEntries, GameObject fallback)
        {
            entries = newEntries;
            fallbackPrefab = fallback;
        }

        public bool TryGetEntry(string label, out PrefabCatalogEntry match)
        {
            if (!string.IsNullOrEmpty(label))
            {
                string norm = label.Trim().ToLowerInvariant();
                foreach (var entry in entries)
                {
                    if (entry != null && !string.IsNullOrEmpty(entry.label) &&
                        entry.label.Trim().ToLowerInvariant() == norm &&
                        entry.prefab != null)
                    {
                        match = entry;
                        return true;
                    }
                }
            }

            match = null;
            return false;
        }
    }
}
