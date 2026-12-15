using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

// 住宅と病院の各シーンに傾きイベントの効果音とゲームオーバー曲を設定する。既存のクリップは保持する。
public static class ChallengeAudioInstaller
{
    const string StartClipPath = "Assets/Game/Audio/Shared/CupShake_Start.wav";
    const string WarningClipPath = "Assets/Game/Audio/Shared/CupShake_Warning.wav";
    const string SuccessClipPath = "Assets/Game/Audio/Shared/CupShake_Success.wav";
    const string ObjectName = "ChallengeSFX";

    [MenuItem("Tools/Cup Game/Setup/Install Challenge SFX + Game Over Music (All Stages)")]
    public static void InstallAllMenu()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
        {
            EditorUtility.DisplayDialog("Cup Game", "Stop Play mode first.", "OK");
            return;
        }
        Debug.Log("Cup Game: " + InstallAllStages());
    }

    /// <summary>ビルド対象のうち、傾き判定のあるシーンだけを更新して保存する。</summary>
    public static string InstallAllStages()
    {
        var report = new List<string>();
        foreach (EditorBuildSettingsScene entry in EditorBuildSettings.scenes)
        {
            if (!entry.enabled || string.IsNullOrEmpty(entry.path)) continue;
            Scene scene = SceneManager.GetSceneByPath(entry.path);
            bool openedHere = !scene.isLoaded;
            if (openedHere) scene = EditorSceneManager.OpenScene(entry.path, OpenSceneMode.Additive);

            if (FindInScene<CupCorrectionJudge>(scene) == null)
            {
                if (openedHere) EditorSceneManager.CloseScene(scene, true);
                continue;
            }

            CupChallengeSfx sfx = InstallChallengeSfx(scene);
            BackgroundMusicController music = ResultUIInstaller.InstallMusic(scene);
            EditorSceneManager.MarkSceneDirty(scene);
            bool saved = EditorSceneManager.SaveScene(scene);
            string introName = music != null && music.gameOverIntroMusic != null
                ? music.gameOverIntroMusic.name
                : "none";
            report.Add(scene.name + ": sfx=" + (sfx != null) + " music=" + (music != null) +
                " intro=" + introName + " saved=" + saved);
            if (openedHere) EditorSceneManager.CloseScene(scene, true);
        }
        return "challenge SFX + game-over music: " + (report.Count == 0 ? "no gameplay scenes" : string.Join(" | ", report));
    }

    public static CupChallengeSfx InstallChallengeSfx(Scene scene)
    {
        GameStateManager state = FindInScene<GameStateManager>(scene);
        CupCorrectionJudge judge = FindInScene<CupCorrectionJudge>(scene);
        CupDisturbanceSystem disturbance = FindInScene<CupDisturbanceSystem>(scene);
        if (state == null || judge == null || disturbance == null)
        {
            Debug.LogError("Cup Game: " + scene.name + " is missing GameStateManager / CupCorrectionJudge / CupDisturbanceSystem; challenge SFX not installed.");
            return null;
        }

        CupChallengeSfx sfx = FindInScene<CupChallengeSfx>(scene);
        if (sfx == null)
        {
            var go = new GameObject(ObjectName);
            Undo.RegisterCreatedObjectUndo(go, "Install Challenge SFX");
            go.transform.SetParent(state.transform, false);
            AudioSource source = go.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.loop = false;
            source.spatialBlend = 0f;
            sfx = go.AddComponent<CupChallengeSfx>();
        }

        AudioSource output = sfx.GetComponent<AudioSource>();
        if (output != null && output.outputAudioMixerGroup == null)
        {
            var mixer = Resources.Load<UnityEngine.Audio.AudioMixer>("CupCaperAudioMixer");
            var groups = mixer != null ? mixer.FindMatchingGroups("SFX") : null;
            if (groups != null && groups.Length > 0)
            {
                Undo.RecordObject(output, "Install Challenge SFX");
                output.outputAudioMixerGroup = groups[0];
            }
        }

        Undo.RecordObject(sfx, "Install Challenge SFX");
        sfx.gameStateManager = state;
        sfx.judge = judge;
        sfx.disturbance = disturbance;
        if (sfx.startClip == null) sfx.startClip = LoadClip(StartClipPath);
        if (sfx.warningClip == null) sfx.warningClip = LoadClip(WarningClipPath);
        if (sfx.successClip == null) sfx.successClip = LoadClip(SuccessClipPath);
        return sfx;
    }

    static AudioClip LoadClip(string path)
    {
        AudioClip clip = AssetDatabase.LoadAssetAtPath<AudioClip>(path);
        if (clip == null) Debug.LogWarning("Cup Game: " + path + " not found; assign it on ChallengeSFX.");
        return clip;
    }

    static T FindInScene<T>(Scene scene) where T : Component
    {
        return scene.GetRootGameObjects()
            .SelectMany(root => root.GetComponentsInChildren<T>(true))
            .FirstOrDefault();
    }
}
