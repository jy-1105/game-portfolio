using UnityEngine;

/// <summary>
/// 指定位置で効果音やエフェクトを再生する。素材が未設定の演出はスキップする。
/// </summary>
public static class GameFx
{
    public static void PlaySound(AudioClip clip, Vector3 position)
    {
        if (clip != null) AudioSource.PlayClipAtPoint(clip, position);
    }

    public static void SpawnEffect(GameObject prefab, Vector3 position, float lifetime)
    {
        if (prefab == null) return;
        GameObject effect = Object.Instantiate(prefab, position, Quaternion.identity);
        Object.Destroy(effect, lifetime);
    }
}
