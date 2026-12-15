using UnityEngine;
using UnityEngine.UI;

// HUD の表示要素をまとめ、傾きの補正結果を画面に反映する。
public class HudController : MonoBehaviour
{
    [Header("画面の要素")]
    public Image waterFill;
    public GameObject startPanel;
    public Text connectionStatusText;
    public Button calibrateButton;
    public Button startButton;
    public Text gameOverText;
    public Text clearText;
    public Text correctionResultText;
    public Text spillNoticeText;
    public Text refillPromptText;
    public Text debugText;

    [Header("立て直しの結果")]
    public CupCorrectionJudge judge;
    public UIManager uiManager;

    CupCorrectionJudge boundJudge;

    void OnEnable() => Rebind();
    void OnDisable() => Unbind();

    public void Rebind()
    {
        Unbind();
        boundJudge = judge;
        if (boundJudge != null)
        {
            boundJudge.OnCorrectionSuccess += ShowCorrectionSuccess;
            boundJudge.OnCorrectionFailed += ShowCorrectionFailed;
        }
    }

    void Unbind()
    {
        if (boundJudge != null)
        {
            boundJudge.OnCorrectionSuccess -= ShowCorrectionSuccess;
            boundJudge.OnCorrectionFailed -= ShowCorrectionFailed;
        }
        boundJudge = null;
    }

    void ShowCorrectionSuccess()
    {
        if (uiManager != null) uiManager.ShowCorrectionSuccess(correctionResultText);
    }

    void ShowCorrectionFailed()
    {
        if (uiManager != null) uiManager.ShowCorrectionFailed(correctionResultText);
    }
}
