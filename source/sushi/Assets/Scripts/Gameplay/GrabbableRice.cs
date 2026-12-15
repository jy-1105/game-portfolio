using UnityEngine;
using Valve.VR.InteractionSystem;

/// <summary>
/// 手に持ったシャリとネタを合わせて、一貫の寿司を作る。
/// 完成した寿司は、ネタを持っていた手に優先して渡す。
/// </summary>
[RequireComponent(typeof(Interactable))]
[RequireComponent(typeof(Rigidbody))]
public class GrabbableRice : MonoBehaviour
{
    [Header("寿司の設定")]
    [Tooltip("マグロ寿司のPrefab")]
    public GameObject maguroSushiPrefab;

    [Tooltip("たまご寿司のPrefab")]
    public GameObject tamagoSushiPrefab;

    [Tooltip("サーモン寿司のPrefab")]
    public GameObject salmonSushiPrefab;

    [Tooltip("寿司の生成位置オフセット")]
    public Vector3 sushiSpawnOffset = Vector3.zero;

    [Tooltip("寿司の回転（Eulerアングル）")]
    public Vector3 sushiRotation = new Vector3(-90f, 0f, 0f);

    [Header("音声")]
    [Tooltip("寿司生成時の効果音")]
    public AudioClip sushiMakeSound;

    [Header("演出")]
    [Tooltip("寿司生成時のエフェクト（CFXR Magic Poofなど）")]
    public GameObject sushiMakeEffect;

    [Header("デバッグ")]
    [Tooltip("デバッグモード：手で持たなくても寿司を作れる")]
    public bool allowWithoutHand = false;

    private Interactable interactable;
    private Rigidbody rb;
    private bool isHeldByHand = false;
    private Hand currentHand;
    private bool hasCreatedSushi = false;

    void Awake()
    {
        interactable = GetComponent<Interactable>();
        rb = GetComponent<Rigidbody>();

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
    }

    private void OnDetachedFromHand(Hand hand)
    {
        isHeldByHand = false;
        currentHand = null;
    }

    void OnCollisionEnter(Collision collision)
    {
        if (hasCreatedSushi) return;

        // 実機なしで衝突を試す場合だけ、両方の材料を手に持つ条件を外せる。
        if (!isHeldByHand && !allowWithoutHand) return;

        GrabbableFish fish = collision.gameObject.GetComponent<GrabbableFish>();

        if (fish != null && (allowWithoutHand || fish.IsHeldByHand()))
        {
            MakeSushi(fish, collision.contacts[0].point);
        }
    }

    void Update()
    {
        // 手に持った材料は衝突通知が遅れる場合があるため、距離でも握り合わせを判定する。
        if (isHeldByHand && !hasCreatedSushi)
        {
            Collider[] colliders = Physics.OverlapSphere(transform.position, 0.1f);
            foreach (var col in colliders)
            {
                GrabbableFish fish = col.GetComponent<GrabbableFish>();
                if (fish != null && fish.IsHeldByHand())
                {
                    MakeSushi(fish, transform.position);
                    return;
                }
            }
        }
    }

    /// <summary>
    /// 接触位置に寿司を生成し、手に持っていた材料と入れ替える。
    /// </summary>
    public void MakeSushi(GrabbableFish fish, Vector3 collisionPoint)
    {
        if (hasCreatedSushi || fish == null) return;
        hasCreatedSushi = true;

        GameObject sushiPrefab = GetSushiPrefabForFish(fish.gameObject);
        if (sushiPrefab == null)
        {
            Debug.LogError($"[{nameof(GrabbableRice)}] 寿司のPrefabが設定されていません。", this);
            return;
        }

        // 材料を手から外す際に、不正な投擲速度が計算されるのを防ぐ。
        var throwable = GetComponent<Throwable>();
        if (throwable != null) throwable.enabled = false;
        var velEst = GetComponent<VelocityEstimator>();
        if (velEst != null) velEst.enabled = false;

        var fishThrowable = fish.GetComponent<Throwable>();
        if (fishThrowable != null) fishThrowable.enabled = false;
        var fishVelEst = fish.GetComponent<VelocityEstimator>();
        if (fishVelEst != null) fishVelEst.enabled = false;

        // 材料を外すと保持中の手への参照が消えるため、ここで控えておく。
        Hand myHand = currentHand;
        if (myHand == null && interactable.attachedToHand != null)
        {
            myHand = interactable.attachedToHand;
        }

        Hand fishHand = fish.GetCurrentHand();
        if (fishHand == null)
        {
            var fishInteractable = fish.GetComponent<Interactable>();
            if (fishInteractable != null && fishInteractable.attachedToHand != null)
            {
                fishHand = fishInteractable.attachedToHand;
            }
        }

        if (myHand != null)
        {
            myHand.DetachObject(gameObject);
        }

        if (fishHand != null)
        {
            fishHand.DetachObject(fish.gameObject);
        }

        Vector3 spawnPosition = collisionPoint + sushiSpawnOffset;
        Quaternion spawnRotation = Quaternion.Euler(sushiRotation);
        GameObject newSushi = Instantiate(sushiPrefab, spawnPosition, spawnRotation);

        if (sushiMakeEffect != null)
        {
            GameObject effect = Instantiate(sushiMakeEffect, newSushi.transform.position, Quaternion.identity);
            effect.transform.localScale = Vector3.one * 2f;
            Destroy(effect, 3f);
        }

        if (sushiMakeSound != null)
        {
            AudioSource.PlayClipAtPoint(sushiMakeSound, spawnPosition);
        }

        Hand targetHand = fishHand != null ? fishHand : myHand;
        if (targetHand != null)
        {
            StartCoroutine(AttachSushiDelayed(targetHand, newSushi));
        }
        else
        {
            Debug.LogWarning("[GrabbableRice] 寿司を持たせる手が見つかりませんでした。", this);
        }

        StartCoroutine(DestroyObjectsDelayed(fish.gameObject));
    }

    private System.Collections.IEnumerator AttachSushiDelayed(Hand hand, GameObject sushi)
    {
        // 材料を手から外す処理が落ち着いてから、完成した寿司を同じ手に持たせる。
        yield return new WaitForSeconds(0.05f);

        if (hand != null && sushi != null)
        {
            hand.AttachObject(sushi, GrabTypes.Grip);
        }
    }

    private System.Collections.IEnumerator DestroyObjectsDelayed(GameObject fishObject)
    {
        HideObject(gameObject);
        if (fishObject != null) HideObject(fishObject);

        // 材料は先に非表示にし、手から外す処理が終わってから破棄する。
        yield return new WaitForSeconds(0.1f);

        Destroy(gameObject);
        if (fishObject != null)
        {
            Destroy(fishObject);
        }
    }

    private void HideObject(GameObject obj)
    {
        foreach (var r in obj.GetComponentsInChildren<Renderer>())
        {
            r.enabled = false;
        }
        foreach (var c in obj.GetComponentsInChildren<Collider>())
        {
            c.enabled = false;
        }
    }

    private GameObject GetSushiPrefabForFish(GameObject fishObject)
    {
        GrabbableFish grabbableFish = fishObject.GetComponent<GrabbableFish>();
        string fishTypeName = grabbableFish != null ? grabbableFish.GetFishType() : "";

        switch (fishTypeName)
        {
            case "Maguro": return maguroSushiPrefab;
            case "Tamago": return tamagoSushiPrefab;
            case "Salmon": return salmonSushiPrefab;
            default:
                Debug.LogWarning("[GrabbableRice] 不明な魚の種類です: " + fishTypeName, this);
                return maguroSushiPrefab;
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
}
