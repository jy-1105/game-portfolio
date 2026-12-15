using UnityEngine;

/// <summary>
/// 客の頭の動きに合わせて注文パネルの位置を更新し、必要に応じてカメラに向ける。
/// </summary>
public class HeadUIFollower : MonoBehaviour
{
    [Tooltip("客のAnimator（Humanoid）。未設定なら自身と親から探す")]
    [SerializeField] private Animator animator;

    [Tooltip("頭の位置に加えるオフセット（ワールド座標）")]
    [SerializeField] private Vector3 offset = new Vector3(0f, 0.25f, 0f);

    [Tooltip("注文パネルをメインカメラに向ける")]
    [SerializeField] private bool lookAtCamera = true;

    private Transform head;

    private void Start()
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
            Debug.LogWarning($"[{nameof(HeadUIFollower)}] Head ボーンが見つかりません。", this);
        }
    }

    private void LateUpdate()
    {
        if (head == null) return;

        transform.position = head.position + offset;

        if (lookAtCamera && Camera.main != null)
        {
            transform.rotation = Quaternion.LookRotation(transform.position - Camera.main.transform.position);
        }
    }
}
