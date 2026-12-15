using System.Collections.Generic;
using UnityEngine;

namespace CorridorHomeChoicesQuality
{
    // シーン内の記録だけを持つ。Update・ゲームプレイ・ライティングの処理はない。
    [DisallowMultipleComponent]
    [AddComponentMenu("")]
    public sealed class CorridorHomeVisualState : MonoBehaviour
    {
        [HideInInspector] public bool applied;
        [HideInInspector] public GameObject originalVisualRoot;
        [HideInInspector] public string originalRootName;
        [HideInInspector] public bool originalActiveSelf;
        [HideInInspector] public int originalSiblingIndex;
        [HideInInspector] public GameObject upgradedVisualRoot;
        [HideInInspector] public string generatedAssetFolder;
        [HideInInspector] public string sourceSignature;
        [HideInInspector] public string sourceDataPath;
        [HideInInspector] public string shaderName;
        [HideInInspector] public string geometryRevision;
        [HideInInspector] public int externalVisualReferenceCount;
        [HideInInspector] public List<GameObject> archivedUpgradeRoots = new List<GameObject>();
    }
}
