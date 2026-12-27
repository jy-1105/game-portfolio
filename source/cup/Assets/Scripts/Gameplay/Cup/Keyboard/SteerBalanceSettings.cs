using UnityEngine;

namespace Kobosanai.Keyboard
{
    /// <summary>左右キーを押し替えて水平を保つ操作の調整値。チュートリアル・家・病院で同じアセットを使う。</summary>
    [CreateAssetMenu(fileName = "SteerBalance", menuName = "Cup Game/Steer Balance")]
    public class SteerBalanceSettings : ScriptableObject
    {
        [Header("カップの動き")]
        [Tooltip("水平から遠いとき、押した向きへ動く目標の速さ（度/秒）。")]
        [Min(1f)] public float outerSpeed = 60f;
        [Tooltip("水平に近いとき、押した向きへ動く目標の速さ（度/秒）。")]
        [Min(1f)] public float innerSpeed = 28f;
        [Tooltip("水平からこの角度以内では、近いときの速さを使う（度）。")]
        [Min(0f)] public float innerAngle = 10f;
        [Tooltip("キーを押していないとき、直前に動いていた向きへ傾き続ける速さ（度/秒）。")]
        [Min(0f)] public float driftSpeed = 10f;
        [Tooltip("キーを押したときと押し替えたときの、速さの反応の時定数（秒）。")]
        [Min(0.005f)] public float inputResponse = 0.04f;
        [Tooltip("キーを離したときの、速さの反応の時定数（秒）。")]
        [Min(0.005f)] public float driftResponse = 0.12f;
        [Tooltip("左右それぞれの傾きの上限（度）。")]
        [Range(1f, 60f)] public float maxAngle = 35f;

        [Header("水平を保つ判定")]
        [Tooltip("水平とみなす角度（度）。水がこぼれ始める角度とは別。")]
        [Min(0.1f)] public float balanceAngle = 11f;
        [Tooltip("成功に必要な、水平の範囲で操作した合計時間（秒）。")]
        [Min(0.1f)] public float balanceSeconds = 1f;
        [Tooltip("範囲を外れたり指を替えたりしても、たまった時間が減らない猶予（秒）。")]
        [Min(0f)] public float graceSeconds = 0.35f;
        [Tooltip("猶予を過ぎてから、たまった時間が減る速さ（秒/秒）。")]
        [Min(0f)] public float decayPerSecond = 0.5f;

        [Header("最初の案内")]
        [Tooltip("起動後の最初のチャレンジで、操作の説明を表示する時間（秒）。")]
        [Min(0f)] public float hintSeconds = 3.5f;
    }
}
