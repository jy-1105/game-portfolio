using UnityEngine;
namespace CorridorHomeChoices
{
    // 分岐3の右側にある休憩室の給水ポイント。実際の水量は購読側が持つ。
    public class CorridorRefill : MonoBehaviour
    {
        public CorridorStageProgress stage;
        public float amount = 30f, range = 1.1f, cooldown = 2f, holdSeconds = 2f;
        public int maxUses = 1;
        public AmountEvent onRefilled = new AmountEvent();
        public int UsedCount { get; private set; }
        float nextUse;
        public bool HasUses { get { return maxUses < 0 || UsedCount < maxUses; } }
        public void ResetState() { UsedCount = 0; nextUse = 0f; }
        public bool InRange(Transform player)
        {
            if (!player) return false;
            Vector3 delta = player.position - transform.position;
            delta.y = 0f;
            return delta.sqrMagnitude <= range * range;
        }
        public bool TryRefill(Transform player)
        {
            if ((stage && !stage.IsRunning) || !InRange(player) || !HasUses || Time.time < nextUse) return false;
            nextUse = Time.time + cooldown;
            UsedCount++;
            onRefilled.Invoke(amount);
            return true;
        }
    }
}
