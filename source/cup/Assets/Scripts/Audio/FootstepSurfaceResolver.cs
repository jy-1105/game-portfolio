using CupCaper.GameplaySFX;
using UnityEngine;

// 足音の材質は後から登録した範囲を優先し、範囲外では足元のタグを使う。
public class FootstepSurfaceResolver : MonoBehaviour
{
    [System.Serializable]
    public struct Zone
    {
        public string name;
        public FootstepSfxPlayer.Surface surface;
        [Tooltip("ゾーンの角のXZ座標（基準オブジェクトのローカル座標）。")]
        public Vector2 min;
        public Vector2 max;
    }

    [Tooltip("ゾーンの基準となる座標系。未設定ならワールド座標。")]
    public Transform space;
    [Tooltip("ゾーンにも床のタグにも一致しないときの材質。")]
    public FootstepSfxPlayer.Surface defaultSurface = FootstepSfxPlayer.Surface.Wood;
    public Zone[] zones = new Zone[0];

    public FootstepSfxPlayer.Surface Resolve(Vector3 worldPoint, Collider ground)
    {
        Vector3 p = space != null ? space.InverseTransformPoint(worldPoint) : worldPoint;
        if (zones != null)
        {
            for (int i = zones.Length - 1; i >= 0; i--)
            {
                Zone z = zones[i];
                if (p.x >= z.min.x && p.x <= z.max.x && p.z >= z.min.y && p.z <= z.max.y)
                    return z.surface;
            }
        }
        if (ground != null)
        {
            FootstepSurfaceTag surfaceTag = ground.GetComponentInParent<FootstepSurfaceTag>();
            if (surfaceTag != null) return surfaceTag.surface;
        }
        return defaultSurface;
    }

    void OnDrawGizmosSelected()
    {
        if (zones == null) return;
        Gizmos.matrix = space != null ? space.localToWorldMatrix : Matrix4x4.identity;
        foreach (Zone z in zones)
        {
            Gizmos.color = z.surface == FootstepSfxPlayer.Surface.Carpet ? new Color(1f, .4f, .4f)
                : z.surface == FootstepSfxPlayer.Surface.Tile ? new Color(.4f, .8f, 1f) : new Color(.9f, .7f, .3f);
            Vector3 center = new Vector3((z.min.x + z.max.x) * .5f, .05f, (z.min.y + z.max.y) * .5f);
            Gizmos.DrawWireCube(center, new Vector3(z.max.x - z.min.x, .1f, z.max.y - z.min.y));
        }
    }
}
