using UnityEngine;
using UnityEngine.Events;

namespace CorridorHomeChoices
{
    [System.Serializable] public class AmountEvent : UnityEvent<float> { }
    [System.Serializable] public class SectionEvent : UnityEvent<int> { }

    // 環境側の状態だけを持つ。Time.timeScale や水量は変えない。
    public class CorridorStageProgress : MonoBehaviour
    {
        public int sectionCount = 5;
        public CorridorChild[] movingActors;
        public CorridorRefill refill;
        public CorridorGoal goal;
        public SectionEvent onSectionPassed = new SectionEvent();
        public UnityEvent onReset = new UnityEvent();
        public int PassedSections { get; private set; }
        public bool IsRunning { get; private set; } = true;
        public bool AllSectionsPassed { get { return PassedSections >= sectionCount; } }

        public void SetRunning(bool value) { IsRunning = value; }

        public bool TryPassSection(int index)
        {
            if (!IsRunning || index != PassedSections || PassedSections >= sectionCount) return false;
            PassedSections++;
            onSectionPassed.Invoke(PassedSections);
            return true;
        }

        public void ResetStage()
        {
            PassedSections = 0;
            IsRunning = true;
            if (refill) refill.ResetState();
            if (goal) goal.ResetState();
            if (movingActors != null)
                foreach (var actor in movingActors) if (actor) actor.ResetCycle();
            onReset.Invoke();
        }
    }
}
