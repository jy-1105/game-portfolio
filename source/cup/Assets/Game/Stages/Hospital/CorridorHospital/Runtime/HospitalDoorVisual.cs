using UnityEngine;

namespace CorridorHospital
{
    /// <summary>2枚の扉板は、ローカル +Z が進行方向の法線になる扉ルートの直接の子。</summary>
    [DisallowMultipleComponent]
    public sealed class HospitalDoorVisual : MonoBehaviour
    {
        public string doorId;
        public Transform leftLeaf, rightLeaf;
        [Min(.1f)] public float slideDistance = .98f;
        public float Openness { get; private set; }
        Vector3 leftClosed, rightClosed;
        bool captured;

        void Awake() { CaptureClosedPose(); }
        public void CaptureClosedPose()
        {
            if (captured) return;
            if (leftLeaf) leftClosed = leftLeaf.localPosition;
            if (rightLeaf) rightClosed = rightLeaf.localPosition;
            captured = true;
        }
        public void SetOpenness(float amount)
        {
            CaptureClosedPose(); Openness = Mathf.Clamp01(amount);
            if (leftLeaf) leftLeaf.localPosition = leftClosed - Vector3.right * (slideDistance * Openness);
            if (rightLeaf) rightLeaf.localPosition = rightClosed + Vector3.right * (slideDistance * Openness);
        }
    }
}
