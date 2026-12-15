using UnityEngine;
using UnityEngine.Events;
namespace CorridorHomeChoices
{
    public class CorridorGoal : MonoBehaviour
    {
        public CorridorStageProgress stage;
        public UnityEvent onReached = new UnityEvent();
        bool reached;
        public void ResetState() { reached = false; }
        void OnTriggerEnter(Collider other) { Reach(other); }
        void OnTriggerStay(Collider other) { Reach(other); }
        void Reach(Collider other)
        {
            var actor = other.GetComponentInParent<CorridorContact>();
            if (reached || actor == null || (actor.stage != null && actor.stage != stage)) return;
            if (stage && (!stage.IsRunning || !stage.AllSectionsPassed)) return;
            reached = true;
            if (stage) stage.SetRunning(false);
            onReached.Invoke();
        }
    }
}
