using UnityEngine;

/// <summary>
/// 寿司のプレハブに種類を設定し、客の注文との照合に使う。
/// </summary>
public class SushiType : MonoBehaviour
{
    [Header("寿司の種類")]
    [Tooltip("この寿司の種類")]
    [SerializeField] private SushiKind sushiKind = SushiKind.Maguro;

    public SushiKind GetSushiType()
    {
        return sushiKind;
    }

    private void OnDrawGizmos()
    {
        switch (sushiKind)
        {
            case SushiKind.Maguro: Gizmos.color = Color.red; break;
            case SushiKind.Tamago: Gizmos.color = Color.yellow; break;
            case SushiKind.Salmon: Gizmos.color = new Color(1f, 0.5f, 0.3f); break;
            default: Gizmos.color = Color.white; break;
        }
        Gizmos.DrawWireCube(transform.position, Vector3.one * 0.2f);
    }
}
