using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace CupCaper.GoalDelivery
{
    // 本編と同じく、ゴール到着時に結果を確定する。
    // リザルト画面の表示と BGM の再生だけを、カップを置き終えるまで待つ。
    [DisallowMultipleComponent]
    public sealed class CupGoalResultGate : MonoBehaviour
    {
        // パッケージを取り込んだだけでは、家と病院の挙動を変えない。
        // 組み込みの判定には、コードストリッピング後も残るコールバックを使う。
        public static bool Installed { get; } = typeof(GameResultPresenter).GetMethod(
            "ShowPlacedGoalResult", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly) != null;

        readonly Dictionary<BackgroundMusicController, AudioClip> deferredMusic =
            new Dictionary<BackgroundMusicController, AudioClip>();
        GameStateManager state;
        bool restoreManager;
        bool restoreLegacyPanel;
        bool inProgress;

        public static bool TryBegin(GameResultPresenter presenter, Action show)
        {
            if (!presenter || show == null || !presenter.ResultController) return false;
            GameStateManager manager = presenter.StateManager;
            if (!manager || manager.State != GamePlayState.Clear || !manager.runner) return false;
            Transform coaster = CupGoalDeliveryTable.FindCoaster(presenter);
            if (!coaster || coaster.gameObject.scene != manager.gameObject.scene) return false;
            CupController cup = manager.runner.GetComponentInChildren<CupController>();
            if (!cup || cup.gameStateManager != manager) return false;

            var gate = presenter.GetComponent<CupGoalResultGate>();
            if (!gate) gate = presenter.gameObject.AddComponent<CupGoalResultGate>();
            if (gate.inProgress) return true;
            gate.inProgress = true;
            if (!CupGoalDeliverySequence.TryBegin(cup, coaster, () => gate.Placed(presenter, show)))
            {
                gate.inProgress = false;
                return false;
            }
            gate.Hold(presenter, manager, cup);
            return true;
        }

        void Hold(GameResultPresenter presenter, GameStateManager manager, CupController cup)
        {
            state = manager;
            // 移動、水量の変化、タイマーは Clear 状態に入ると停止する。
            // 演出中は R キーによるリトライも一時的に無効にする。
            restoreManager = state.enabled;
            if (restoreManager) state.enabled = false;
            if (IsSafeOverlay(state.clearPanel, presenter, cup))
            {
                restoreLegacyPanel = state.clearPanel.activeSelf;
                state.clearPanel.SetActive(false);
            }
            if (presenter.Hud && IsSafeOverlay(presenter.Hud.gameObject, presenter, cup))
                presenter.Hud.gameObject.SetActive(false);

            foreach (var root in manager.gameObject.scene.GetRootGameObjects())
            {
                foreach (var music in root.GetComponentsInChildren<BackgroundMusicController>())
                {
                    if (music.gameStateManager != state || !music.clearMusic) continue;
                    deferredMusic.Add(music, music.clearMusic);
                    music.clearMusic = null;
                }
            }
        }

        static bool IsSafeOverlay(GameObject candidate, GameResultPresenter presenter, CupController cup)
        {
            if (!candidate) return false;
            Transform panel = candidate.transform;
            return !cup.transform.IsChildOf(panel) && !presenter.transform.IsChildOf(panel)
                && !presenter.StateManager.transform.IsChildOf(panel);
        }

        void Placed(GameResultPresenter presenter, Action show)
        {
            if (!this || !inProgress) return;
            Release(false);
            if (presenter && presenter.isActiveAndEnabled && presenter.gameObject.scene.isLoaded)
                show();
        }

        void Release(bool restoreOverlay)
        {
            inProgress = false;
            foreach (var pair in deferredMusic)
                if (pair.Key && !pair.Key.clearMusic) pair.Key.clearMusic = pair.Value;
            deferredMusic.Clear();
            if (state)
            {
                if (restoreManager) state.enabled = true;
                // ぼかし用の背景を撮る間は、旧テキストパネルを非表示にしておく。
                // リザルト画面が旧 Canvas 内にある場合は、画面側で親オブジェクトを有効にする。
                if (restoreOverlay && restoreLegacyPanel && state.clearPanel) state.clearPanel.SetActive(true);
            }
            state = null;
            restoreManager = restoreLegacyPanel = false;
        }

        void OnDestroy()
        {
            // 遷移先の UI に影響しないよう、元のシーンが残っているときだけ表示を戻す。
            if (inProgress) Release(gameObject.scene.isLoaded);
        }
    }
}
