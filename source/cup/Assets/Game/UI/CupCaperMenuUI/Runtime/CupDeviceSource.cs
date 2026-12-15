using UnityEngine;

namespace CupCaper.MenuUI
{
    /// <summary>
    /// プロジェクトの IMU 受信と補正 API につなぐアダプター。受信・接続・補正の成功を擬似的に作ることはしない。
    /// スレッドセーフなスナップショットを読み、メインスレッドから呼ぶ。
    /// </summary>
    public abstract class CupDeviceSource : MonoBehaviour
    {
        /// <summary>コンポーネントがあるかではなく、実際の受信・接続の状態。</summary>
        public abstract bool IsConnected { get; }
        // 2つの姿勢を使う任意の手順。他の入力元は従来の1姿勢の手順のまま。
        public virtual bool SupportsGripCalibration => false;
        public virtual bool GripReady => false;
        public virtual bool BlocksMenuInput => false;
        public virtual void OpenGripCalibration() { }

        /// <summary>
        /// 補正前の生のサンプル（ピッチ・ロール、度）をスレッドセーフに返す。
        /// Sequence はパケットごとに増やす。ReceivedAtSeconds は受信時に Time.realtimeSinceStartupAsDouble と同じ時計で記録する。
        /// 古いパケットを Update で打ち直したり、補正済みの値を生の値として返したりしない。
        /// </summary>
        public abstract bool TryGetSample(out CupDeviceSample sample);

        /// <summary>
        /// 水平のプレビュー用に、ゲームが補正済みのピッチ・ロールを返す（任意）。
        /// 使えなければ false を返し、UI は生の値のプレビューと表示する。補正済みの角度にさらにオフセットをかけない。
        /// </summary>
        public virtual bool TryGetDisplayTilt(out float pitchDegrees, out float rollDegrees)
        { pitchDegrees = rollDegrees = 0f; return false; }

        /// <summary>
        /// ゲームの補正の基準点を1つだけ、まとめて更新する。確定前に接続と軸を検証し、
        /// 失敗したら false を返して前の補正を残す。UI や別のアダプターで同じオフセットを二重に引かない。
        /// 基準の姿勢は接続ごとのものなので、再接続したら確認し直す。
        /// </summary>
        public abstract bool TryCommitCalibration(float pitchDegrees, float rollDegrees, out string error);
    }
}
