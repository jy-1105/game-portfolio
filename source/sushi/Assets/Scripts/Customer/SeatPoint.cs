using UnityEngine;

/// <summary>
/// 客席1つ分の位置と向き。客が予約してから立ち去るまでは使用中になる。
/// </summary>
public class SeatPoint : MonoBehaviour
{
    public bool IsOccupied { get; private set; }

    public void Reserve()
    {
        IsOccupied = true;
    }

    public void Release()
    {
        IsOccupied = false;
    }
}
