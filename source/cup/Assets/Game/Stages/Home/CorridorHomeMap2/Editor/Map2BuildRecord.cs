using UnityEditor;
using UnityEngine;

namespace CorridorHomeMap2.Editor
{
    // エディターが持つ生成記録。プレイ用のシーンやプレハブからは参照しない。
    public sealed class Map2BuildRecord : ScriptableObject
    {
        public string scenePath, assetFolder, visualManifestPath;
        public LightingSettings lightingSettings;
        public LightingDataAsset ownedLightingData;
        public bool bakeAttempted, bakePending, bakeCompleted;
        public string status = "Realtime preview only - no Unity bake has run";
        public int lightmapCount, probeCount, reflectionCount;
    }
}
