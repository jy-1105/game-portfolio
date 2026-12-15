using System;
using UnityEngine;
using UnityEngine.UI;

/// <summary>プレイ中の残量と累計流出量を管理し、水切れを通知する。</summary>
public class WaterSystem : MonoBehaviour
{
    [Header("参照")]
    public GameStateManager gameStateManager;
    [Tooltip("最大水量と、方向転換・障害物で減る量")]
    public GameBalance balance;
    public Image waterFillImage;

    [Header("カップの揺れ（度）")]
    [SerializeField] private float turnShakeAmount = 6f;
    [SerializeField] private float obstacleShakeAmount = 14f;

    public float ObstacleShakeAmount => obstacleShakeAmount;

    /// <summary>カップを揺らすとき。引数は揺れの大きさ（度）。</summary>
    public event Action<float> OnShakePulse;

    /// <summary>旋回コストを適用した後もプレイを継続できるときに通知する。</summary>
    public event Action OnPlayerTurn;

    /// <summary>実際の減少量と、傾きによる継続的な流出かどうかを通知する。</summary>
    public event Action<float, bool> OnWaterLost;

    /// <summary>補充で水が増えたとき。引数は実際に増えた量。</summary>
    public event Action<float> OnWaterAdded;

    public float MaxWater => balance.maxWater;

    /// <summary>効果音と水しぶきの基準水量。カップの容量を変えても、同じ流出量なら同じ強さにできる。</summary>
    public float FeedbackWater => balance.feedbackReferenceWater > 0f ? balance.feedbackReferenceWater : balance.maxWater;
    public float CurrentWater { get; private set; }
    public float WaterRatio => CurrentWater / MaxWater;

    /// <summary>今回のプレイでこぼした量の合計。補充しても減らない。</summary>
    public float TotalSpilled { get; private set; }

    private bool AcceptsChanges => gameStateManager.State == GamePlayState.Playing;

    private void Start()
    {
        CurrentWater = MaxWater;
        UpdateGauge();
    }

    public void OnTurn()
    {
        if (!AcceptsChanges) return;

        Lose(balance.turnCost, turnShakeAmount, continuous: false);
        if (AcceptsChanges) OnPlayerTurn?.Invoke();
    }

    public void OnObstacleHit()
    {
        Lose(balance.obstacleCost, obstacleShakeAmount, continuous: false);
    }

    public void Decrease(float amount, float shakeAmount)
    {
        Lose(amount, shakeAmount, continuous: false);
    }

    /// <summary>傾きによる継続的な流出。衝撃の揺れは発生しない。</summary>
    public void DrainContinuous(float amount)
    {
        Lose(amount, 0f, continuous: true);
    }

    /// <summary>水を補充し、実際に増えた量を返す。</summary>
    public float Increase(float amount)
    {
        if (!AcceptsChanges || amount <= 0f) return 0f;

        float before = CurrentWater;
        CurrentWater = Mathf.Min(CurrentWater + amount, MaxWater);
        float added = CurrentWater - before;
        UpdateGauge();

        if (added > 0f) OnWaterAdded?.Invoke(added);
        return added;
    }

    public float PercentToUnits(float percent) => MaxWater * percent * 0.01f;

    private void Lose(float amount, float shakeAmount, bool continuous)
    {
        if (!AcceptsChanges) return;

        float before = CurrentWater;
        CurrentWater = Mathf.Max(CurrentWater - amount, 0f);
        // 残量を超えるペナルティでも、実際にこぼれた分だけを記録と演出に渡す。
        float lost = before - CurrentWater;
        TotalSpilled += lost;
        UpdateGauge();

        if (lost > 0f) OnWaterLost?.Invoke(lost, continuous);
        if (shakeAmount > 0f) OnShakePulse?.Invoke(shakeAmount);

        if (CurrentWater <= 0f) gameStateManager.TriggerGameOver(GameOverReason.WaterEmpty);
    }

    private void UpdateGauge()
    {
        waterFillImage.fillAmount = WaterRatio;
    }
}
