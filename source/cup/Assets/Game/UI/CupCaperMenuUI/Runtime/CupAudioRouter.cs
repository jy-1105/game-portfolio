using System.Collections;
using UnityEngine;
using UnityEngine.Audio;
using UnityEngine.SceneManagement;

namespace CupCaper.MenuUI
{
    /// <summary>
    /// ゲーム内のすべての AudioSource を1つのミキサーへ送る（音楽は BGM、それ以外は SFX、どちらも Master の下）。
    /// 音源は各シーンのものを使い、出力先だけを1回設定する。保存した音量はここで戻すので、メニューを通らずに始めたシーンでも同じ音量になる。
    /// 変更の書き込みは MenuSettingsService が行う。
    /// </summary>
    public sealed class CupAudioRouter : MonoBehaviour
    {
        const string MixerResource = "CupCaperAudioMixer";

        AudioMixer mixer;
        AudioMixerGroup bgmGroup, sfxGroup;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Boot()
        {
            var mixer = Resources.Load<AudioMixer>(MixerResource);
            if (mixer == null)
            {
                Debug.LogWarning("CupAudioRouter: AudioMixer resource not found: " + MixerResource);
                return;
            }

            var go = new GameObject("CupAudioRouter");
            DontDestroyOnLoad(go);
            var router = go.AddComponent<CupAudioRouter>();
            router.mixer = mixer;
            router.bgmGroup = FindGroup(mixer, "BGM");
            router.sfxGroup = FindGroup(mixer, "SFX");
        }

        static AudioMixerGroup FindGroup(AudioMixer mixer, string name)
        {
            AudioMixerGroup[] groups = mixer.FindMatchingGroups(name);
            return groups.Length > 0 ? groups[0] : null;
        }

        void OnEnable() => SceneManager.sceneLoaded += HandleSceneLoaded;
        void OnDisable() => SceneManager.sceneLoaded -= HandleSceneLoaded;

        // ミキサーは Start より前の SetFloat を無視する。
        void Start()
        {
            MenuSettingsService.ApplySavedAudio(mixer);
            RouteAll();
            StartCoroutine(RouteLateSources());
        }

        void HandleSceneLoaded(Scene scene, LoadSceneMode mode) => RouteAll();

        // シーンの読み込み後に音源を追加する仕組みもある。
        IEnumerator RouteLateSources()
        {
            var wait = new WaitForSecondsRealtime(0.5f);
            while (true)
            {
                yield return wait;
                RouteAll();
            }
        }

        void RouteAll()
        {
            if (bgmGroup == null || sfxGroup == null) return;
            foreach (AudioSource source in FindObjectsOfType<AudioSource>(true))
                if (source.outputAudioMixerGroup == null)
                    source.outputAudioMixerGroup = IsMusic(source) ? bgmGroup : sfxGroup;
        }

        static bool IsMusic(AudioSource source)
        {
            if (source.GetComponent<BackgroundMusicController>() != null) return true;
            string name = source.gameObject.name;
            return name.Contains("BGM") || name.Contains("Music");
        }
    }
}
