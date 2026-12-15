using UnityEngine;
using Valve.VR.InteractionSystem;

/// <summary>
/// ネタを持つ手を記録し、掴んでいる間は色を変える。
/// シャリと合わせたときの寿司の生成は GrabbableRice が受け持つ。
/// </summary>
[RequireComponent(typeof(Interactable))]
[RequireComponent(typeof(Rigidbody))]
public class GrabbableFish : MonoBehaviour
{
    [Header("ネタの設定")]
    [Tooltip("この魚の種類（マグロ、サーモンなど）")]
    public string fishType = "Maguro";

    [Header("操作時の表示")]
    [Tooltip("手で持ったときの色")]
    public Color heldColor = Color.yellow;

    [Tooltip("通常時の色")]
    public Color normalColor = Color.white;

    [Header("音声")]
    [Tooltip("掴んだときの効果音")]
    public AudioClip heldSound;

    private Interactable interactable;
    private Rigidbody rb;
    private bool isHeldByHand = false;
    private Hand currentHand;
    private Renderer[] renderers;
    private Color[] originalColors;

    void Awake()
    {
        interactable = GetComponent<Interactable>();
        rb = GetComponent<Rigidbody>();

        FishType fishTypeComponent = GetComponent<FishType>();
        if (fishTypeComponent != null)
        {
            fishType = fishTypeComponent.GetFishType();
        }

        renderers = GetComponentsInChildren<Renderer>();
        originalColors = new Color[renderers.Length];

        for (int i = 0; i < renderers.Length; i++)
        {
            if (renderers[i].material.HasProperty("_Color"))
            {
                originalColors[i] = renderers[i].material.color;
            }
        }

        interactable.onAttachedToHand += OnAttachedToHand;
        interactable.onDetachedFromHand += OnDetachedFromHand;
    }

    void OnDestroy()
    {
        if (interactable != null)
        {
            interactable.onAttachedToHand -= OnAttachedToHand;
            interactable.onDetachedFromHand -= OnDetachedFromHand;
        }
    }

    private void OnAttachedToHand(Hand hand)
    {
        isHeldByHand = true;
        currentHand = hand;

        if (heldSound != null)
        {
            AudioSource.PlayClipAtPoint(heldSound, transform.position);
        }

        SetColor(heldColor);
    }

    private void OnDetachedFromHand(Hand hand)
    {
        isHeldByHand = false;
        currentHand = null;

        ResetColor();
    }

    private void SetColor(Color color)
    {
        foreach (Renderer rend in renderers)
        {
            if (rend.material.HasProperty("_Color"))
            {
                rend.material.color = color;
            }
        }
    }

    private void ResetColor()
    {
        for (int i = 0; i < renderers.Length; i++)
        {
            if (renderers[i].material.HasProperty("_Color"))
            {
                renderers[i].material.color = originalColors[i];
            }
        }
    }

    public bool IsHeldByHand()
    {
        return isHeldByHand;
    }

    public Hand GetCurrentHand()
    {
        return currentHand;
    }

    public string GetFishType()
    {
        return fishType;
    }
}
