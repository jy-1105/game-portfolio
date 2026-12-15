using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace CupCaper.GoalDelivery
{
    // The production presenter commits the result on arrival. Only opening the
    // result view and starting its music are held until the visible cup is down.
    [DisallowMultipleComponent]
    public sealed class CupGoalResultGate : MonoBehaviour
    {
        // Do not change either stage merely by importing the package. This method
        // is a live callback on installed projects, including stripped players.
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
            if (!presenter || show == null || !presenter.resultController) return false;
            GameStateManager manager = presenter.gameStateManager;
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
            // The ordinary Clear state already stops the runner, water and timer.
            // Temporarily suppress R, the native Clear-state restart shortcut.
            restoreManager = state.enabled;
            if (restoreManager) state.enabled = false;
            if (IsSafeOverlay(state.clearPanel, presenter, cup))
            {
                restoreLegacyPanel = state.clearPanel.activeSelf;
                state.clearPanel.SetActive(false);
            }
            if (presenter.hud && IsSafeOverlay(presenter.hud.gameObject, presenter, cup))
                presenter.hud.gameObject.SetActive(false);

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
                && !presenter.gameStateManager.transform.IsChildOf(panel);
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
                // Leave the old text panel off during the native blur capture. The result view
                // activates its own ancestors if a project nests it in the legacy canvas.
                if (restoreOverlay && restoreLegacyPanel && state.clearPanel) state.clearPanel.SetActive(true);
            }
            state = null;
            restoreManager = restoreLegacyPanel = false;
        }

        void OnDestroy()
        {
            // A scene change owns its own UI and never receives this callback.
            if (inProgress) Release(gameObject.scene.isLoaded);
        }
    }
}
