using UnityEngine;

/// <summary>
/// キャラクターの頭上に追従するUI（吹き出し・注文パネルなど）の位置を制御する。
/// </summary>
public class HeadUIFollower : MonoBehaviour
{
    [Tooltip("対象キャラクターの Animator（Humanoid）")]
    public Animator animator;

    [Tooltip("頭の位置からのオフセット")]
    public Vector3 offset = new Vector3(0f, 0.25f, 0f);

    [Tooltip("常にカメラの方向を向かせるか")]
    public bool lookAtCamera = true;

    private Transform head;

    void Start()
    {
        if (animator == null)
        {
            animator = GetComponentInParent<Animator>();
        }

        if (animator != null)
        {
            head = animator.GetBoneTransform(HumanBodyBones.Head);
        }

        if (head == null)
        {
            Debug.LogWarning("[HeadUIFollower] Head ボーンが見つかりません。");
        }
    }

    void LateUpdate()
    {
        if (head == null) return;

        transform.position = head.position + offset;

        if (lookAtCamera && Camera.main != null)
        {
            transform.rotation = Quaternion.LookRotation(transform.position - Camera.main.transform.position);
        }
    }
}
