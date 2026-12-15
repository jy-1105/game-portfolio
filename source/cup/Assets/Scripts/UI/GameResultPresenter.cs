using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using CupCaper.Results;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Serialization;

/// <summary>ゴール時の残水量とチャレンジ成功数からランクを決め、クリア時間とともに結果画面に渡す。</summary>
public class GameResultPresenter : MonoBehaviour
{
    public enum PersonalBestMetric
    {
        None,
        RemainingWater,
        ClearTime
    }

    [Serializable]
    public class RankThreshold
    {
        [SerializeField] private string rank = "A";
        [Range(0, 100)] [SerializeField] private int minRemainingPercent;

        public string Rank => rank;
        public int MinRemainingPercent => minRemainingPercent;
    }

    [Header("ゲーム進行")]
    [SerializeField] private GameStateManager gameStateManager;
    [SerializeField] private WaterSystem waterSystem;
    [Tooltip("成功回数を取得するチャレンジ判定。未設定ならシーン内で探す。")]
    [SerializeField] private CupCorrectionJudge correctionJudge;
    [Tooltip("記録条件に住宅ステージの給水回数上限を含めるための参照。")]
    [SerializeField] private CorridorGameBridge corridorBridge;
    [Tooltip("分岐のある住宅ステージの給水回数上限を取得するための参照。")]
    [SerializeField] private CorridorChoicesGameBridge choicesBridge;
    [Tooltip("病院ステージの給水回数上限を取得するための参照。")]
    [SerializeField] private HospitalGameBridge hospitalBridge;
    [Tooltip("リザルト画面を開くときに隠すHUD。")]
    [SerializeField] private HudController hud;
    [Tooltip("リザルト画面を開くときに隠すその他のオブジェクト。")]
    [SerializeField] private GameObject[] hideOnResult = new GameObject[0];

    [Header("リザルト画面")]
    [SerializeField] private ResultSequenceController resultController;
    [Tooltip("リザルトの背景に使う、表示開始時のゲーム画面のぼかし画像。")]
    [SerializeField] private ResultBackgroundBlur backgroundBlur;
    [Tooltip("リザルトにチャレンジの成功回数を表示する。")]
    [FormerlySerializedAs("showRefillCount")]
    [SerializeField] private bool showChallengeCount = true;
    [Tooltip("クリアからリザルトを表示するまでの待ち時間（実時間・秒）。")]
    [Min(0f)] [SerializeField] private float showDelaySeconds = 0f;

    [Header("ランク判定")]
    [Tooltip("残水率の下限を上位ランクから順に指定する。最初に条件を満たしたランクを採用する。")]
    [SerializeField] private List<RankThreshold> rankThresholds = new List<RankThreshold>();
    [Tooltip("ランクを1段上げるために必要な成功回数。0で昇格なし。")]
    [Min(0)] [SerializeField] private int challengeBonusMinSuccesses = 3;
    [Tooltip("最上位ランクでさらに昇格条件を満たしたときのランク。空欄なら最上位のまま。")]
    [SerializeField] private string topRankBonusRank = "S+";

    [Header("自己ベスト")]
    [SerializeField] private PersonalBestMetric personalBestMetric = PersonalBestMetric.None;
    [Tooltip("記録を区分するステージ名。空欄なら現在のシーン名を使う。")]
    [SerializeField] private string stageId = "";
    [Tooltip("記録を区分する難易度名。")]
    [SerializeField] private string difficultyId = "default";
    [Tooltip("同じ条件で自己ベストを比較するためのルール番号。")]
    [SerializeField] private string rulesVersion = "1";
    [Tooltip("初回記録も自己ベスト更新として表示する。無効時は記録だけを保存する。")]
    [SerializeField] private bool celebrateFirstRecord = true;

    private GameStateManager boundState;
    private ResultSequenceController boundController;
    private bool committed;
    private bool leaving;
    private ResultData committedResult;
    private bool committedIsNewBest;
    private CursorLockMode savedLockState;
    private bool savedCursorVisible;

    public GameStateManager StateManager => gameStateManager;
    public HudController Hud => hud;
    public ResultSequenceController ResultController => resultController;
    public bool ResultCommitted => committed;
    public ResultData CommittedResult => committedResult;
    public bool CommittedIsNewPersonalBest => committedIsNewBest;

    public float ShowDelaySeconds
    {
        get => showDelaySeconds;
        set => showDelaySeconds = value;
    }

    private void Awake()
    {
        if (resultController == null)
        {
            return;
        }
        if (transform.IsChildOf(resultController.transform))
        {
            Debug.LogWarning($"[{nameof(GameResultPresenter)}] 結果画面を非表示にすると、このコンポーネントも停止します。GameManager に配置してください。", this);
        }

        // サンプル値で結果画面が再生されないよう、Start より先にデモを無効にする。
        foreach (ResultDemo demo in resultController.GetComponentsInChildren<ResultDemo>(true))
        {
            demo.playOnStart = false;
            demo.enabled = false;
        }
        resultController.Hide();
    }

    private void OnEnable() => Rebind();
    private void OnDisable() => Unbind();

    public void Rebind()
    {
        Unbind();
        boundState = gameStateManager;
        boundController = resultController;
        if (boundState != null)
        {
            boundState.OnCleared += HandleCleared;
        }
        // ボタンのクリックと画面側の通知を重複して受けないようにする。
        if (boundController != null)
        {
            boundController.onRetry.AddListener(HandleRetry);
            boundController.onTitle.AddListener(HandleTitle);
        }
    }

    private void Unbind()
    {
        if (boundState != null)
        {
            boundState.OnCleared -= HandleCleared;
        }
        if (boundController != null)
        {
            boundController.onRetry.RemoveListener(HandleRetry);
            boundController.onTitle.RemoveListener(HandleTitle);
        }
        boundState = null;
        boundController = null;
    }

    private void HandleCleared()
    {
        // 到着演出の前に結果を一度だけ確定し、その値で表示と自己ベストをそろえる。
        if (committed)
        {
            return;
        }
        committed = true;

        committedResult = BuildResult();
        committedResult.baseRank = EvaluateRank(committedResult);
        committedResult.rank = ApplyChallengeBonus(committedResult.baseRank, committedResult.challengeSuccessCount);
        committedIsNewBest = RecordPersonalBest(committedResult);

        // カップを置く演出が始まった場合は、置き終わってから結果画面を開く。
        if (CupCaper.GoalDelivery.CupGoalResultGate.TryBegin(this, ShowPlacedGoalResult))
        {
            return;
        }
        HideDuringGoalResult();

        if (showDelaySeconds > 0f)
        {
            StartCoroutine(ShowResultAfterDelay());
        }
        else
        {
            ShowResultScreen();
        }
    }

    private void ShowPlacedGoalResult()
    {
        if (leaving || !isActiveAndEnabled)
        {
            return;
        }
        HideDuringGoalResult();
        ShowResultScreen();
    }

    private void HideDuringGoalResult()
    {
        if (hud != null)
        {
            hud.gameObject.SetActive(false);
        }
        foreach (GameObject target in hideOnResult)
        {
            if (target != null)
            {
                target.SetActive(false);
            }
        }
    }

    private IEnumerator ShowResultAfterDelay()
    {
        yield return new WaitForSecondsRealtime(showDelaySeconds);
        if (!leaving)
        {
            ShowResultScreen();
        }
    }

    private void ShowResultScreen()
    {
        savedLockState = Cursor.lockState;
        savedCursorVisible = Cursor.visible;
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;

        if (resultController == null)
        {
            Debug.LogWarning($"[{nameof(GameResultPresenter)}] {nameof(ResultSequenceController)} が未設定のため、結果画面を表示できません。", this);
            return;
        }
        if (backgroundBlur != null)
        {
            backgroundBlur.Capture();
        }
        ActivateParents(resultController.transform);
        resultController.Show(committedResult, committedIsNewBest);
    }

    private ResultData BuildResult()
    {
        float remaining = 0f;
        float spilledPercent = 0f;
        if (waterSystem != null)
        {
            float max = waterSystem.MaxWater;
            if (Finite(max) && max > 0f)
            {
                if (Finite(waterSystem.CurrentWater))
                {
                    remaining = Mathf.Clamp01(waterSystem.CurrentWater / max);
                }
            }
            // 補充できるため、こぼした総量はカップの容量（100%）を超えることがある。
            if (Finite(waterSystem.TotalSpilled) && Finite(max) && max > 0f)
            {
                spilledPercent = Mathf.Max(0f, waterSystem.TotalSpilled / max * 100f);
            }
        }
        CupCorrectionJudge judge = correctionJudge != null ? correctionJudge : FindObjectOfType<CupCorrectionJudge>();

        var data = new ResultData
        {
            remainingFraction = remaining,
            clearTimeSeconds = gameStateManager != null ? gameStateManager.PlayTimeSeconds : 0f,
            spilledPercent = spilledPercent,
            challengeSuccessCount = judge != null ? judge.SuccessCount : 0,
            showChallengeCount = showChallengeCount
        };
        return data;
    }

    private string EvaluateRank(ResultData data)
    {
        int percent = DisplayedPercent(data.remainingFraction);
        foreach (RankThreshold threshold in rankThresholds)
        {
            if (threshold != null && !string.IsNullOrWhiteSpace(threshold.Rank) && percent >= threshold.MinRemainingPercent)
            {
                return threshold.Rank.Trim();
            }
        }
        return "—";
    }

    // 立て直しに必要な回数だけ成功したら、残水量で決めたランクを一段上げる。
    private string ApplyChallengeBonus(string rank, int successes)
    {
        if (challengeBonusMinSuccesses <= 0 || successes < challengeBonusMinSuccesses)
        {
            return rank;
        }
        // 基本ランクが最上位のときは、設定されていれば特別ランクを使う。
        foreach (RankThreshold top in rankThresholds)
        {
            if (top == null || string.IsNullOrWhiteSpace(top.Rank))
            {
                continue;
            }
            if (string.Equals(top.Rank.Trim(), rank, StringComparison.OrdinalIgnoreCase)
                && !string.IsNullOrWhiteSpace(topRankBonusRank))
            {
                return topRankBonusRank.Trim();
            }
            break;
        }
        for (int i = 1; i < rankThresholds.Count; i++)
        {
            RankThreshold threshold = rankThresholds[i];
            if (threshold == null || !string.Equals(threshold.Rank?.Trim(), rank, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            for (int j = i - 1; j >= 0; j--)
            {
                if (rankThresholds[j] != null && !string.IsNullOrWhiteSpace(rankThresholds[j].Rank))
                {
                    return rankThresholds[j].Rank.Trim();
                }
            }
        }
        return rank;
    }

    private bool RecordPersonalBest(ResultData data)
    {
        float value;
        bool higherIsBetter;
        switch (personalBestMetric)
        {
            // 表示上同じ成績は、同点として扱う。
            case PersonalBestMetric.RemainingWater:
                value = DisplayedPercent(data.remainingFraction);
                higherIsBetter = true;
                break;
            case PersonalBestMetric.ClearTime:
                value = Mathf.Floor(data.clearTimeSeconds);
                higherIsBetter = false;
                break;
            default:
                return false;
        }

        string scope = ScopeKey();
        // 初回記録では TryRecord が false を返すため、保存後の値で初回更新を確認する。
        bool hadBest = PersonalBestStore.TryGet(scope, out _, out _);
        bool improved = PersonalBestStore.TryRecord(scope, value, higherIsBetter);
        if (improved)
        {
            return true;
        }
        return celebrateFirstRecord && !hadBest && PersonalBestStore.TryGet(scope, out _, out _);
    }

    // 同じステージでも、カップの容量や補充上限が違うプレイは別々に記録する。
    public string ScopeKey()
    {
        string stage = string.IsNullOrWhiteSpace(stageId) ? SceneManager.GetActiveScene().name : stageId.Trim();
        string capacity = waterSystem != null ? waterSystem.MaxWater.ToString("0.###", CultureInfo.InvariantCulture) : "?";
        int maxRefills = hospitalBridge != null ? Mathf.Max(0, hospitalBridge.maxRefills)
            : choicesBridge != null ? Mathf.Max(0, choicesBridge.maxRefills)
            : corridorBridge != null ? Mathf.Max(0, corridorBridge.maxRefills) : 0;
        return "stage=" + stage +
               "|difficulty=" + difficultyId +
               "|capacity=" + capacity +
               "|maxRefills=" + maxRefills.ToString(CultureInfo.InvariantCulture) +
               "|rules=" + rulesVersion +
               "|metric=" + personalBestMetric;
    }

    private void HandleRetry()
    {
        if (!BeginLeaving())
        {
            return;
        }
        if (gameStateManager != null)
        {
            gameStateManager.RestartScene();
        }
        else
        {
            Time.timeScale = 1f;
            SceneManager.LoadScene(SceneManager.GetActiveScene().buildIndex);
        }
    }

    private void HandleTitle()
    {
        if (!BeginLeaving())
        {
            return;
        }
        if (gameStateManager != null)
        {
            gameStateManager.ReturnToTitle();
        }
        else
        {
            Time.timeScale = 1f;
            SceneManager.LoadScene(SceneManager.GetActiveScene().buildIndex);
        }
    }

    private bool BeginLeaving()
    {
        if (leaving)
        {
            return false;
        }
        leaving = true;
        Cursor.lockState = savedLockState;
        Cursor.visible = savedCursorVisible;
        return true;
    }

    private static void ActivateParents(Transform target)
    {
        for (Transform parent = target.parent; parent != null; parent = parent.parent)
        {
            if (!parent.gameObject.activeSelf)
            {
                parent.gameObject.SetActive(true);
            }
        }
    }

    private static int DisplayedPercent(float fraction) => Mathf.RoundToInt(Mathf.Clamp01(fraction) * 100f);

    private static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
}
