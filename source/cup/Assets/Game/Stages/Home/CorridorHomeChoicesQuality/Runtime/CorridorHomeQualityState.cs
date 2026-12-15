using System;
using System.Collections.Generic;
using UnityEngine;

namespace CorridorHomeChoicesQuality
{
    // 復元用のデータだけを持つ。ゲーム中の動作はない。
    [DisallowMultipleComponent]
    [AddComponentMenu("")]
    public sealed class CorridorHomeQualityState : MonoBehaviour
    {
        public bool captured, applied, prepared, completedBake;
        public bool ownedBakeAttempted;
        public bool originalHadBakedData;
        public string scenePath, assetFolder, backupScenePath, geometrySignature;
        public string bakeStatus = "Not prepared";
        public string completedUtc;
        public TextAsset manifest;
        public UnityEngine.Object originalLightingSettings, qualityLightingSettings;
        public UnityEngine.Object originalLightingData, qualityLightingData;
        public int originalLightmapsMode, lightmapCount, lightProbeCount, reflectionProbeCount;
        public GameObject ownedProbeRoot;
        public List<RendererBackup> renderers = new List<RendererBackup>();
        public List<LightBackup> lights = new List<LightBackup>();
        public List<BehaviourBackup> budgets = new List<BehaviourBackup>();
        public List<LightmapBackup> originalLightmaps = new List<LightmapBackup>();
        public List<RendererMapBackup> originalSceneMaps = new List<RendererMapBackup>();
        public List<ReflectionProbe> reflectionProbes = new List<ReflectionProbe>();

        [Serializable] public class RendererBackup
        {
            public Renderer renderer;
            public MeshFilter filter;
            public Mesh originalMesh, uvMesh;
            public int staticFlags, receiveGI, lightProbeUsage, reflectionProbeUsage, shadowCastingMode;
            public bool receiveShadows, preparedStatic;
            public int lightmapIndex;
            public Vector4 lightmapScaleOffset;
        }
        [Serializable] public class LightBackup
        {
            public Light light;
            public int bakeType, shadows;
            public float shadowRadius;
        }
        [Serializable] public class BehaviourBackup { public Behaviour component; public bool enabled; }
        [Serializable] public class LightmapBackup { public Texture2D color, direction, shadowMask; }
        [Serializable] public class RendererMapBackup
        {
            public Renderer renderer;
            public int index;
            public Vector4 scaleOffset;
        }
    }
}
