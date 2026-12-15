using System.Collections;
using UnityEngine;
using UnityEngine.UI;

// ゲーム中の案内文と判定メッセージの表示をまとめる。
public class UIManager : MonoBehaviour
{
    public void UpdateConnectionStatus(Text text, bool isConnected)
    {
        if (text == null) return;
        text.text = isConnected ? "接続成功" : "接続なし";
        text.color = isConnected ? new Color(0.35f, 1f, 0.45f) : new Color(1f, 0.4f, 0.35f);
    }

    public void ShowGameOver(Text text, GameOverReason reason)
    {
        if (text == null) return;
        text.text = $"ゲームオーバー\n({TranslateReason(reason)})\n\nRキーでリスタート";
        text.gameObject.SetActive(true);
    }

    public void ShowClear(Text text)
    {
        ShowClear(text, -1f);
    }

    // 残量が負ならスコアを表示しない。
    public void ShowClear(Text text, float remainingWaterRatio)
    {
        if (text == null) return;
        string score = remainingWaterRatio >= 0f
            ? $"\n残った水: {Mathf.RoundToInt(remainingWaterRatio * 100f)}%"
            : "";
        text.text = $"クリア!{score}\n\nRキーでリスタート";
        text.gameObject.SetActive(true);
    }

    public void SetRefillPrompt(Text text, bool visible, bool full, KeyCode key, string place = "テーブル")
    {
        if (text == null) return;
        if (visible) text.text = full ? "水は満タンです" : $"{place}で水を補充できます\n{key}キーで補充";
        text.gameObject.SetActive(visible);
    }

    public void SetStageGuide(Text text, string message)
    {
        if (text == null) return;
        bool visible = !string.IsNullOrEmpty(message);
        if (visible) text.text = message;
        text.gameObject.SetActive(visible);
    }

    public static string HospitalRouteLabel(string routeId)
    {
        switch (routeId)
        {
            case "choice1_left": return "サービス通路（近道・カート注意）";
            case "choice1_right": return "待合ホール（遠回り・静か）";
            case "choice2_left": return "静かな待合（遠回り・カーブ）";
            case "choice2_right": return "自動ドア（近道・停止と発進）";
            case "choice3_left": return "家族ラウンジ（給水・遠回り・カート注意）";
            case "choice3_right": return "診療エリア（近道・カート注意）";
            default: return routeId;
        }
    }

    public static string HospitalChoiceGuide(string leftRoute, string rightRoute)
    {
        return $"A: {HospitalRouteLabel(leftRoute)}\nD: {HospitalRouteLabel(rightRoute)}";
    }

    public const string HospitalCartGuide = "カートが横切ります。左右のバランスに注意";
    public const string HospitalRefillGuide = "給水中…";

    public void ShowCorrectionSuccess(Text text)
    {
        FlashText(text, "Success", new Color(0.25f, 1f, 0.4f));
    }

    public void ShowCorrectionFailed(Text text)
    {
        FlashText(text, "Fail", new Color(1f, 0.35f, 0.3f));
    }

    // 水がこぼれている間は連続表示し、補正結果のフェードと干渉させない。
    public void SetSpillNotice(Text text, bool visible)
    {
        if (text == null) return;
        if (visible)
        {
            text.text = "Warning";
            text.color = new Color(1f, 0.55f, 0.2f);
        }
        text.gameObject.SetActive(visible);
    }

    void FlashText(Text text, string message, Color color)
    {
        if (text == null) return;
        StopAllCoroutines();
        StartCoroutine(FlashRoutine(text, message, color));
    }

    IEnumerator FlashRoutine(Text text, string message, Color color)
    {
        const float holdTime = 1.0f;
        const float fadeTime = 0.4f;

        text.text = message;
        color.a = 1f;
        text.color = color;
        text.gameObject.SetActive(true);

        yield return new WaitForSeconds(holdTime);

        float t = 0f;
        while (t < fadeTime)
        {
            t += Time.deltaTime;
            color.a = 1f - Mathf.Clamp01(t / fadeTime);
            text.color = color;
            yield return null;
        }

        text.gameObject.SetActive(false);
    }

    static string TranslateReason(GameOverReason reason)
    {
        switch (reason)
        {
            case GameOverReason.WallCollision: return "壁に衝突";
            case GameOverReason.WaterEmpty: return "水切れ";
            case GameOverReason.NotEnoughWater: return "水が足りない";
            default: return reason.ToString();
        }
    }
}
