using UnityEngine;

namespace CorridorHomeChoices
{
    // CharacterController と同じ場所に付け、onSpill を1回だけ購読する。
    public class CorridorContact : MonoBehaviour
    {
        public CorridorStageProgress stage;
        public AmountEvent onSpill = new AmountEvent();
        public float cooldown = 1.2f;
        float nextHit;
        public void ResetCooldown() { nextHit = 0f; }

        [Tooltip("前方の人物に触れる手前でプレイヤーが止まる距離（m）。")]
        public float blockGap = .05f;
        [Tooltip("進行方向からこの角度（度）以内の人物を前方とみなす。")]
        public float blockAngle = 70f;

        AutoRunner90TurnController runner;
        CharacterController controller;
        CorridorChild blocker;

        /// <summary>プレイヤーが今その前で止まっている相手。いなければ null。</summary>
        public CorridorChild Blocker => blocker;

        void Start()
        {
            runner = GetComponent<AutoRunner90TurnController>();
            controller = GetComponent<CharacterController>();
            if (runner != null) runner.forwardBlocker = BlockedAhead;
        }

        void OnDestroy()
        {
            if (runner != null && runner.forwardBlocker == (System.Func<bool>)BlockedAhead) runner.forwardBlocker = null;
        }

        // 前進の前に毎フレーム呼ばれる。ここでの接触を「ぶつかった」とみなし、
        // 障害物と同じ量・同じ間隔で1回こぼして、相手を止める。
        bool BlockedAhead()
        {
            if (stage && !stage.IsRunning) { blocker = null; return false; }
            float myRadius = controller ? controller.radius * Mathf.Max(transform.lossyScale.x, transform.lossyScale.z) : .3f;
            Vector3 forward = transform.forward; forward.y = 0f; forward.Normalize();
            float cos = Mathf.Cos(blockAngle * Mathf.Deg2Rad);
            CorridorChild found = null;
            foreach (var actor in CorridorChild.Active)
            {
                if (!actor || !actor.blocksPlayer) continue;
                Vector3 to = actor.BodyPosition - transform.position; to.y = 0f;
                float distance = to.magnitude;
                if (distance > actor.Radius + myRadius + blockGap || distance < 1e-4f) continue;
                if (Vector3.Dot(forward, to / distance) < cos) continue;
                found = actor;
                break;
            }
            if (found != null && found != blocker && !found.HazardSuppressed)
            {
                var hazard = found.GetComponentInChildren<CorridorHazard>();
                if (hazard) Report(hazard.spillAmount);
                found.NotifyHit();
            }
            blocker = found;
            return found != null;
        }
        public void Report(float amount)
        {
            if ((stage && !stage.IsRunning) || Time.time < nextHit || amount <= 0f) return;
            nextHit = Time.time + cooldown;
            onSpill.Invoke(amount);
        }
        void OnControllerColliderHit(ControllerColliderHit hit)
        {
            var hazard = hit.collider.GetComponentInParent<CorridorHazard>();
            if (!hazard) return;
            var actor = hazard.GetComponentInParent<CorridorChild>();
            if (actor && actor.HazardSuppressed) return;
            Report(hazard.spillAmount);
            if (actor) actor.NotifyHit();
        }
    }
}
