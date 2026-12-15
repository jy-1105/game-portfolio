using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Audio;

namespace CupCaper.MenuUI
{
    /// <summary>
    /// メニューの設定だけを扱う。ゲームの既存のミキサーとライフサイクルを使い、
    /// AudioListener の追加・シーンの読み込み・UDP・難易度・記録の消去はしない。設定を書き込むのはこのクラスだけにする。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class MenuSettingsService : MonoBehaviour
    {
        public AudioMixer mixer;
        public string masterParameter = "MasterVolume", bgmParameter = "BGMVolume", sfxParameter = "SFXVolume";
        public AudioSource effectsPreviewSource;
        public AudioClip effectsPreviewClip;
        [Tooltip("メニューのボタンを押したときの効果音。")]
        public AudioClip uiClickClip;
        [Range(0f, 1f)] public float uiClickVolume = .75f;
        [Min(320)] public int preferredWindowWidth = 1280;
        [Min(240)] public int preferredWindowHeight = 720;
        public const float DefaultMasterVolume = .8f, DefaultBgmVolume = .6f, DefaultSfxVolume = .8f;
        public const bool DefaultFullscreen = true;
        public const float DisplayConfirmationSeconds = 15f;
        const string Prefix = "CupCaper.MenuUI.v1.";

        public float MasterVolume { get; private set; } = DefaultMasterVolume;
        public float BgmVolume { get; private set; } = DefaultBgmVolume;
        public float SfxVolume { get; private set; } = DefaultSfxVolume;
        // 画面の変更はフレームの終わりに確定する。その間は Changed で古い状態を読み直さず、UI の意図を保つ。
        public bool IsFullscreen { get { return displayedFullscreen; } }
        public bool DisplayChangePending { get; private set; }
        public float DisplayConfirmationRemaining
        { get { return DisplayChangePending ? Mathf.Max(0f, (float)(displayDeadline - Time.realtimeSinceStartupAsDouble)) : 0f; } }
        public bool AudioReady { get; private set; }
        public event Action Changed;

        bool started, confirmedFullscreen = DefaultFullscreen, requestedFullscreen, displayedFullscreen = DefaultFullscreen;
        FullScreenMode previousMode;
        int previousWidth, previousHeight;
        double displayDeadline;
        double nextPreviewTime;
        readonly HashSet<string> warnedAudio = new HashSet<string>();

        void Awake()
        {
            displayedFullscreen = Screen.fullScreenMode != FullScreenMode.Windowed;
            MasterVolume = ReadVolume("master", DefaultMasterVolume);
            BgmVolume = ReadVolume("bgm", DefaultBgmVolume);
            SfxVolume = ReadVolume("sfx", DefaultSfxVolume);
            int mode = PlayerPrefs.GetInt(Prefix + "fullscreen", DefaultFullscreen ? 1 : 0);
            confirmedFullscreen = mode == 0 ? false : mode == 1 ? true : DefaultFullscreen;
        }
        void Start()
        {
            started = true;
            ApplyAudio();
            // 以前に確定した設定は、確認なしで戻してよい。
            ApplyDisplay(confirmedFullscreen);
            Notify();
        }
        void Update()
        {
            if (DisplayChangePending && Time.realtimeSinceStartupAsDouble >= displayDeadline)
                RevertDisplayMode();
        }
        public void SetMasterVolume(float value)
        { MasterVolume = SanitizeVolume(value, MasterVolume); ApplyAudioIfStarted(); Notify(); }
        public void SetBgmVolume(float value)
        { BgmVolume = SanitizeVolume(value, BgmVolume); ApplyAudioIfStarted(); Notify(); }
        public void SetSfxVolume(float value)
        { SfxVolume = SanitizeVolume(value, SfxVolume); ApplyAudioIfStarted(); Notify(); }
        public void PreviewEffect()
        {
            // 既存の試聴用の音源を、ゲームと同じ SFX グループに通す。
            if (Time.realtimeSinceStartupAsDouble < nextPreviewTime) return;
            if (effectsPreviewSource && effectsPreviewClip)
            { effectsPreviewSource.PlayOneShot(effectsPreviewClip); nextPreviewTime = Time.realtimeSinceStartupAsDouble + .2d; }
        }
        public void PlayClick()
        {
            if (effectsPreviewSource && uiClickClip) effectsPreviewSource.PlayOneShot(uiClickClip, uiClickVolume);
        }
        public bool RequestDisplayMode(bool fullscreen)
        {
            if (DisplayChangePending)
            {
                if (requestedFullscreen == fullscreen) return true;
                RevertDisplayMode();
            }
            if (displayedFullscreen == fullscreen) return false;
            previousMode = Screen.fullScreenMode; previousWidth = Screen.width; previousHeight = Screen.height;
            requestedFullscreen = fullscreen;
            DisplayChangePending = true;
            displayDeadline = Time.realtimeSinceStartupAsDouble + DisplayConfirmationSeconds;
            ApplyDisplay(fullscreen); Notify(); return true;
        }
        public void ConfirmDisplayMode()
        {
            if (!DisplayChangePending) return;
            if (Time.realtimeSinceStartupAsDouble >= displayDeadline) { RevertDisplayMode(); return; }
            confirmedFullscreen = requestedFullscreen; DisplayChangePending = false;
            SaveSettings(); Notify();
        }
        public void RevertDisplayMode()
        {
            if (!DisplayChangePending) return;
            DisplayChangePending = false;
            displayedFullscreen = previousMode != FullScreenMode.Windowed;
            Screen.SetResolution(Mathf.Max(320, previousWidth), Mathf.Max(240, previousHeight), previousMode);
            Notify();
        }
        public void SaveSettings()
        {
            PlayerPrefs.SetFloat(Prefix + "master", MasterVolume);
            PlayerPrefs.SetFloat(Prefix + "bgm", BgmVolume);
            PlayerPrefs.SetFloat(Prefix + "sfx", SfxVolume);
            // パネルを閉じるときも、確定していないプレビューの表示モードは保存しない。
            PlayerPrefs.SetInt(Prefix + "fullscreen", confirmedFullscreen ? 1 : 0);
            PlayerPrefs.Save();
        }
        public void ResetDefaults()
        {
            RevertDisplayMode();
            MasterVolume = DefaultMasterVolume; BgmVolume = DefaultBgmVolume; SfxVolume = DefaultSfxVolume;
            ApplyAudioIfStarted();
            RequestDisplayMode(DefaultFullscreen);
            SaveSettings(); Notify();
        }
        public static float LinearVolumeToDecibels(float volume)
        {
            if (float.IsNaN(volume) || float.IsInfinity(volume)) return -80f;
            return volume <= .0001f ? -80f : Mathf.Clamp(20f * Mathf.Log10(Mathf.Clamp01(volume)), -80f, 0f);
        }

        /// <summary>メニューができる前の起動時に、保存した音量を戻す。Start 以降に呼ぶ。</summary>
        public static void ApplySavedAudio(AudioMixer target)
        {
            if (!target) return;
            target.SetFloat("MasterVolume", LinearVolumeToDecibels(ReadVolume("master", DefaultMasterVolume)));
            target.SetFloat("BGMVolume", LinearVolumeToDecibels(ReadVolume("bgm", DefaultBgmVolume)));
            target.SetFloat("SFXVolume", LinearVolumeToDecibels(ReadVolume("sfx", DefaultSfxVolume)));
        }

        void ApplyAudioIfStarted() { if (started) ApplyAudio(); }
        void ApplyAudio()
        {
            AudioReady = false;
            if (!mixer) { WarnOnce("mixer", "Assign the existing game AudioMixer to MenuSettingsService."); return; }
            if (masterParameter == bgmParameter || masterParameter == sfxParameter || bgmParameter == sfxParameter)
            { WarnOnce("duplicate_parameters", "Master, BGM and SFX require distinct exposed AudioMixer parameters."); return; }
            // SetFloat は Awake ではなく Start 以降に呼ぶ必要がある（Unity の仕様）。
            bool a = ApplyParameter(masterParameter, MasterVolume);
            bool b = ApplyParameter(bgmParameter, BgmVolume);
            bool c = ApplyParameter(sfxParameter, SfxVolume);
            AudioReady = a && b && c;
        }
        bool ApplyParameter(string parameter, float volume)
        {
            if (!string.IsNullOrEmpty(parameter) && mixer.SetFloat(parameter, LinearVolumeToDecibels(volume))) return true;
            WarnOnce("parameter:" + parameter, "AudioMixer parameter is not exposed or is unavailable: " + parameter);
            return false;
        }
        void WarnOnce(string key, string message)
        { if (warnedAudio.Add(key)) Debug.LogWarning(message, this); }
        void ApplyDisplay(bool fullscreen)
        {
            displayedFullscreen = fullscreen;
            // 排他的フルスクリーンは環境ごとの差が大きいので、ボーダーレスを使う。
            // ウィンドウ時の大きさを持ち越すと拡大表示になるので、画面の解像度を指定する。
            if (fullscreen) Screen.SetResolution(Display.main.systemWidth, Display.main.systemHeight, FullScreenMode.FullScreenWindow);
            else
            {
                int desktopW = Screen.currentResolution.width, desktopH = Screen.currentResolution.height;
                int width = Mathf.Max(320, Mathf.Min(preferredWindowWidth, desktopW > 0 ? desktopW : preferredWindowWidth));
                int height = Mathf.Max(240, Mathf.Min(preferredWindowHeight, desktopH > 0 ? desktopH : preferredWindowHeight));
                Screen.SetResolution(width, height, FullScreenMode.Windowed);
            }
        }
        static float ReadVolume(string key, float fallback)
        { return SanitizeVolume(PlayerPrefs.GetFloat(Prefix + key, fallback), fallback); }
        static float SanitizeVolume(float value, float fallback)
        { return float.IsNaN(value) || float.IsInfinity(value) ? fallback : Mathf.Clamp01(value); }
        void Notify() { if (Changed != null) Changed(); }
        void OnDisable() { RevertDisplayMode(); if (started) SaveSettings(); }
        void OnApplicationPause(bool paused) { if (paused && started) SaveSettings(); }
        void OnApplicationQuit() { if (started) SaveSettings(); }
    }
}
