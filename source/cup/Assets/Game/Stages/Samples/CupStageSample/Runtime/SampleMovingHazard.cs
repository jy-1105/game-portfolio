using UnityEngine;

namespace CupStageSample
{
    // 子どもと掃除機の例で共通の、予測できる動き。初期のずれで横切りの時刻をずらしても、周期は変わらない。
    [DisallowMultipleComponent]
    public sealed class SampleMovingHazard : MonoBehaviour
    {
        public Vector3[] waypoints;
        [Min(0.05f)] public float speed = 0.6f;
        [Min(0.1f)] public float waitSeconds = 1.6f;
        [Min(0f)] public float anticipationSeconds = 0.6f;
        [Min(0f)] public float startDelay;
        public TextMesh stateLabel;
        public CupStageWalker demo;

        private int next;
        private float waitRemaining;

        private void Start() { ResetCycle(); }

        public void ResetCycle()
        {
            if (waypoints == null || waypoints.Length < 2) return;
            transform.position = waypoints[0];
            next = 1;
            waitRemaining = waitSeconds + startDelay;
            SetLabel("WAIT", new Color(0.25f, 0.63f, 0.57f));
        }

        private void Update()
        {
            if (waypoints == null || waypoints.Length < 2 || (demo != null && !demo.IsRunning)) return;
            if (waitRemaining > 0f)
            {
                waitRemaining -= Time.deltaTime;
                SetLabel(waitRemaining <= Mathf.Min(anticipationSeconds, waitSeconds) ? "LOOK" : "WAIT", new Color(0.85f, 0.52f, 0.18f));
                return;
            }
            Vector3 target = waypoints[next];
            Vector3 delta = target - transform.position;
            if (delta.sqrMagnitude > 0.0001f) transform.rotation = Quaternion.LookRotation(delta.normalized, Vector3.up);
            transform.position = Vector3.MoveTowards(transform.position, target, speed * Time.deltaTime);
            SetLabel("CROSSING", new Color(0.7f, 0.29f, 0.24f));
            if ((transform.position - target).sqrMagnitude < 0.0001f)
            {
                next = (next + 1) % waypoints.Length;
                waitRemaining = waitSeconds;
            }
        }

        private void LateUpdate()
        {
            if (stateLabel != null && demo != null && demo.viewCamera != null)
                stateLabel.transform.rotation = demo.viewCamera.transform.rotation;
        }

        private void SetLabel(string value, Color tint)
        {
            if (stateLabel == null) return;
            stateLabel.text = value;
            stateLabel.color = tint;
        }
    }
}
