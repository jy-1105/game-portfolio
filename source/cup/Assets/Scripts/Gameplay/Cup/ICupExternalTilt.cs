using UnityEngine;

// 急停止やカートの通過など、ステージがカップに加える傾き。
public interface ICupExternalTilt
{
    /// <summary>度単位。x は前傾が正、y は左傾が正。</summary>
    Vector2 ExternalTilt { get; }

    /// <summary>ステージの傾きに対して水の流出を判定する間は真。</summary>
    bool ExternalTiltActive { get; }
}
