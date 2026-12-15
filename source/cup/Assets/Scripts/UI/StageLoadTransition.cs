using System;
using System.Collections;
using System.Collections.Generic;
using CupCaper.LoadingUI;
using UnityEngine;
using UnityEngine.SceneManagement;

public enum StageLoadReadiness { Pending, Ready, Failed }

/// <summary>ステージの初期化状態を知らせる。Pending の間はロード画面を閉じない。</summary>
public interface IStageLoadReadiness
{
    StageLoadReadiness LoadReadiness { get; }
    string LoadError { get; }
}

/// <summary>ステージの初期化と最初の描画が終わるまで、ロード画面と入力ロックを維持する。</summary>
public sealed class StageLoadTransition : MonoBehaviour
{
    static StageLoadTransition current;

    public static bool IsBusy => current != null;

    const string LoadFailedMessage = "ステージを開けませんでした。";
    const string InitFailedMessage = "ステージの準備に失敗しました。";
    const string ReturnHint = "\nキーを押すとメニューに戻ります。";
    const float ErrorAutoReturnSeconds = 6f;

    int buildIndex;
    int originBuildIndex;
    Action onFailedBeforeLoad;

    /// <summary>遷移中は false を返す。読み込み開始前の失敗時だけ、元のメニューに制御を返す。</summary>
    public static bool Begin(int buildIndex, string stageLabel, CupLoadingOverlay overlayPrefab, Action onFailedBeforeLoad)
    {
        if (IsBusy) return false;

        var go = new GameObject("StageLoadTransition");
        DontDestroyOnLoad(go);
        current = go.AddComponent<StageLoadTransition>();
        current.buildIndex = buildIndex;
        current.originBuildIndex = SceneManager.GetActiveScene().buildIndex;
        current.onFailedBeforeLoad = onFailedBeforeLoad;

        CupLoadingOverlay overlay = EnsureOverlay(overlayPrefab);
        if (overlay == null || !overlay.TryShow(stageLabel))
            Debug.LogWarning("StageLoadTransition: loading overlay unavailable; loading without it.", go);

        current.StartCoroutine(current.Run());
        return true;
    }

    static CupLoadingOverlay EnsureOverlay(CupLoadingOverlay prefab)
    {
        if (CupLoadingOverlay.Instance != null) return CupLoadingOverlay.Instance;
        if (prefab == null) return null;
        Instantiate(prefab);
        return CupLoadingOverlay.Instance;
    }

    IEnumerator Run()
    {
        // ロードがメインスレッドを使う前に、待機画面を一度描画する。
        yield return null;

        AsyncOperation operation = null;
        string startError = null;
        try
        {
            operation = SceneManager.LoadSceneAsync(buildIndex, LoadSceneMode.Single);
            if (operation == null) startError = "LoadSceneAsync returned null.";
        }
        catch (Exception exception)
        {
            startError = exception.Message;
        }

        if (startError != null)
        {
            Debug.LogWarning("StageLoadTransition: " + startError, this);
            yield return ShowErrorAndWait(LoadFailedMessage);
            HideOverlay();
            Finish();
            onFailedBeforeLoad?.Invoke();
            yield break;
        }

        // 進捗が 0.9 に達したら「準備中」に切り替え、シーンの有効化と初期化を待つ。
        bool preparing = false;
        while (!operation.isDone)
        {
            CupLoadingOverlay overlay = CupLoadingOverlay.Instance;
            if (overlay != null)
            {
                if (operation.progress < 0.9f) overlay.SetProgress(operation.progress);
                else if (!preparing)
                {
                    overlay.ShowPreparing();
                    preparing = true;
                }
            }
            yield return null;
        }
        if (!preparing && CupLoadingOverlay.Instance != null) CupLoadingOverlay.Instance.ShowPreparing();

        // 遷移先の Start が完了してから初期化状態を調べる。
        yield return null;
        yield return null;

        string failure = CheckStarted();
        while (failure == null)
        {
            bool pending = false;
            failure = CheckReadiness(ref pending);
            if (failure != null || !pending) break;
            yield return null;
        }

        if (failure != null)
        {
            Debug.LogWarning("StageLoadTransition: " + failure, this);
            yield return ShowErrorAndWait(InitFailedMessage);
            yield return ReturnToOrigin();
            yield break;
        }

        yield return new WaitForEndOfFrame();

        CupLoadingOverlay done = CupLoadingOverlay.Instance;
        if (done != null && done.IsVisible) yield return done.CompleteAndHide();
        Finish();
    }

    static string CheckStarted()
    {
        GameStateManager state = FindObjectOfType<GameStateManager>();
        if (state != null && state.isActiveAndEnabled && !state.IsInitialized)
            return "GameStateManager did not finish Start().";
        return null;
    }

    static string CheckReadiness(ref bool pending)
    {
        Scene scene = SceneManager.GetActiveScene();
        var found = new List<IStageLoadReadiness>();
        foreach (GameObject root in scene.GetRootGameObjects())
            found.AddRange(root.GetComponentsInChildren<IStageLoadReadiness>(true));

        foreach (IStageLoadReadiness reporter in found)
        {
            if (reporter is Behaviour behaviour && !behaviour.isActiveAndEnabled) continue;
            switch (reporter.LoadReadiness)
            {
                case StageLoadReadiness.Failed: return reporter.LoadError ?? "Stage initialization failed.";
                case StageLoadReadiness.Pending: pending = true; break;
            }
        }
        return null;
    }

    IEnumerator ShowErrorAndWait(string message)
    {
        CupLoadingOverlay overlay = CupLoadingOverlay.Instance;
        if (overlay == null || !overlay.IsVisible) yield break;
        overlay.ShowError(message + ReturnHint);
        yield return null; // 直前に押したキーでエラー表示まで閉じないようにする。
        float shown = 0f;
        while (shown < ErrorAutoReturnSeconds && !Input.anyKeyDown)
        {
            shown += Time.unscaledDeltaTime;
            yield return null;
        }
    }

    // シーン切り替え後の失敗では、元のメニューを読み込み直す。
    IEnumerator ReturnToOrigin()
    {
        if (originBuildIndex >= 0)
        {
            Time.timeScale = 1f;
            SceneManager.LoadScene(originBuildIndex);
            yield return null;
            yield return null;
        }
        HideOverlay();
        Finish();
    }

    static void HideOverlay()
    {
        if (CupLoadingOverlay.Instance != null) CupLoadingOverlay.Instance.HideImmediate();
    }

    void Finish()
    {
        if (current == this) current = null;
        Destroy(gameObject);
    }

    void OnDestroy()
    {
        if (current == this) current = null;
    }
}
