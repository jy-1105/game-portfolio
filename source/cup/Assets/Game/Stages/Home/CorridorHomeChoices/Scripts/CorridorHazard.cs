using UnityEngine;
namespace CorridorHomeChoices
{
    public class CorridorHazard : MonoBehaviour
    {
        public float spillAmount = 8f;
        void OnTriggerEnter(Collider other)
        {
            var self = GetComponentInParent<CorridorChild>();
            if (self && self.HazardSuppressed) return;
            var actor = other.GetComponentInParent<CorridorContact>();
            if (!actor) return;
            actor.Report(spillAmount);
            if (self) self.NotifyHit();
        }
    }
}
