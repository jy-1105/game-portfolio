using UnityEngine;

/// <summary>
/// 投げたわさびがクレーマーに当たると撃退する。
/// 床・壁・通常の客に当たった場合は爆発演出だけを再生する。
/// </summary>
public class Wasabi : MonoBehaviour
{
    [Header("爆発演出")]
    [Tooltip("爆発エフェクトのPrefab")]
    public GameObject explosionEffect;

    [Tooltip("爆発音")]
    public AudioClip explosionSound;

    private bool hasExploded = false;

    void OnCollisionEnter(Collision collision)
    {
        if (hasExploded) return;

        // 客の本体とコライダーが別の階層にある場合も、撃退対象を見つける。
        AngryCustomer angryCustomer = collision.gameObject.GetComponentInParent<AngryCustomer>();

        string hitTag = collision.gameObject.tag;
        bool shouldExplode = hitTag == "flooring" || hitTag == "wall" || hitTag == "Customer";

        if (angryCustomer != null || shouldExplode)
        {
            Explode(angryCustomer);
        }
    }

    private void Explode(AngryCustomer target)
    {
        hasExploded = true;

        if (explosionEffect != null)
        {
            GameObject effect = Instantiate(explosionEffect, transform.position, Quaternion.identity);
            Destroy(effect, 3f);
        }

        if (explosionSound != null)
        {
            AudioSource.PlayClipAtPoint(explosionSound, transform.position);
        }

        if (target != null)
        {
            target.OnHitByWasabi();
        }

        Destroy(gameObject);
    }
}
