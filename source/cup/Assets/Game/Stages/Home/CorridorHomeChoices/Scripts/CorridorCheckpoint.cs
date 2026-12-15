using UnityEngine;

namespace CorridorHomeChoices
{
    public class CorridorCheckpoint : MonoBehaviour
    {
        public CorridorStageProgress stage;
        public int index;
        void OnTriggerEnter(Collider other) { Pass(other); }
        void OnTriggerStay(Collider other) { Pass(other); }
        void Pass(Collider other)
        {
            var actor = other.GetComponentInParent<CorridorContact>();
            if (actor != null && stage != null && (actor.stage == null || actor.stage == stage))
                stage.TryPassSection(index);
        }
    }
}
