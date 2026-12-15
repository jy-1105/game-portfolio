using UnityEngine;

namespace CupCaper.ClearMusic
{
    /// <summary>
    /// 結果画面の音楽。イントロとループをオーディオの DSP 時刻で予約する。
    /// 自分の子の AudioSource 2つだけを扱い、他の音楽・ゲーム時間・AudioListener は変えない。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class ClearMusicPlayer : MonoBehaviour
    {
        [Header("クリア曲の音声")]
        public AudioClip introClip;
        public AudioClip loopClip;
        [Range(0f, 1f)] public float gain = 0.5f;
        [Tooltip("イントロ再生前に確保する準備時間（秒）。")]
        [Range(0.05f, 1f)] public float scheduleLeadSeconds = 0.1f;

        private AudioSource _introSource;
        private AudioSource _loopSource;
        private AudioClip _requestedIntro;
        private AudioClip _requestedLoop;
        private bool _pendingLoad;
        private bool _playing;
        private bool _fadingOut;
        private float _loadElapsed;
        private float _fadeElapsed;
        private float _fadeDuration;
        private float _fadeStartGain;
        private double _scheduledStart;

        public bool IsPlaying { get { return _playing || _pendingLoad; } }

        /// <summary>イントロから再生する。再度呼ぶと前の再生を取り消して最初からやり直す。</summary>
        [ContextMenu("Play Clear Music (Play Mode)")]
        public void PlayClearMusic()
        {
            if (!Application.isPlaying || !isActiveAndEnabled)
            {
                Debug.LogWarning("Cup Caper: PlayClearMusic needs an active, enabled component in Play mode.", this);
                return;
            }
            StopImmediately();
            if (introClip == null || loopClip == null || introClip.samples <= 0 || loopClip.samples <= 0 ||
                introClip.frequency <= 0 || loopClip.frequency <= 0)
            {
                Debug.LogWarning("Cup Caper: assign Clear_Intro.wav and Clear_Loop.wav before playback.", this);
                return;
            }
            if (AudioListener.pause)
            {
                Debug.LogWarning("Cup Caper: AudioListener.pause freezes the DSP schedule. Keep the audio listener " +
                    "unpaused for this music; Time.timeScale = 0 is supported. No global setting was changed.", this);
                return;
            }

            EnsureSources();
            _requestedIntro = introClip;
            _requestedLoop = loopClip;
            if (_requestedIntro.loadState == AudioDataLoadState.Unloaded) _requestedIntro.LoadAudioData();
            if (_requestedLoop.loadState == AudioDataLoadState.Unloaded) _requestedLoop.LoadAudioData();
            _pendingLoad = true;
            _loadElapsed = 0f;
            TryScheduleLoadedClips();
        }

        /// <summary>この音楽だけをフェードアウトする。0 ならすぐ止めて予約も取り消す。</summary>
        public void StopMusic(float fadeSeconds = 0.35f)
        {
            float duration = NonNegativeFinite(fadeSeconds);
            if (duration <= 0f || !isActiveAndEnabled || _pendingLoad || !_playing ||
                AudioSettings.dspTime < _scheduledStart)
            {
                StopImmediately();
                return;
            }
            if (_fadingOut) return;  // 停止を重ねて呼んでもフェードは延びない
            _fadeStartGain = _introSource != null ? _introSource.volume : 0f;
            _fadeDuration = duration;
            _fadeElapsed = 0f;
            _fadingOut = true;
        }

        private void Update()
        {
            if (_pendingLoad)
            {
                _loadElapsed += Time.unscaledDeltaTime;
                TryScheduleLoadedClips();
                if (_pendingLoad && _loadElapsed > 10f)
                {
                    StopImmediately();
                    Debug.LogWarning("Cup Caper: music loading timed out. Use preloaded PCM / Decompress On Load.", this);
                }
            }
            if (!_fadingOut)
            {
                if (_playing) ApplyVolume(Mathf.Clamp01(NonNegativeFinite(gain)));
                return;
            }
            _fadeElapsed += Time.unscaledDeltaTime;
            float progress = Mathf.Clamp01(_fadeElapsed / _fadeDuration);
            ApplyVolume(_fadeStartGain * (1f - progress));
            if (progress >= 1f) StopImmediately();
        }

        private void TryScheduleLoadedClips()
        {
            if (!_pendingLoad) return;
            if (_requestedIntro == null || _requestedLoop == null ||
                _requestedIntro.loadState == AudioDataLoadState.Failed ||
                _requestedLoop.loadState == AudioDataLoadState.Failed)
            {
                StopImmediately();
                Debug.LogWarning("Cup Caper: a music clip could not be loaded. Check its import settings.", this);
                return;
            }
            if (_requestedIntro.loadState != AudioDataLoadState.Loaded ||
                _requestedLoop.loadState != AudioDataLoadState.Loaded) return;
            if (AudioListener.pause)
            {
                StopImmediately();
                Debug.LogWarning("Cup Caper: the audio listener was paused before music could be scheduled.", this);
                return;
            }

            _pendingLoad = false;
            _introSource.clip = _requestedIntro;
            _loopSource.clip = _requestedLoop;
            ApplyVolume(Mathf.Clamp01(NonNegativeFinite(gain)));
            _scheduledStart = AudioSettings.dspTime + Mathf.Clamp(NonNegativeFinite(scheduleLeadSeconds), .05f, 1f);
            // 表示用の丸めた長さやフレームのタイマーではなく、実際のサンプル数で計算する。
            double loopStart = _scheduledStart + (double)_requestedIntro.samples / _requestedIntro.frequency;
            _introSource.PlayScheduled(_scheduledStart);
            _introSource.SetScheduledEndTime(loopStart);
            _loopSource.PlayScheduled(loopStart);
            _playing = true;
        }

        private void EnsureSources()
        {
            if (_introSource == null) _introSource = CreateSource("Clear music - intro");
            if (_loopSource == null) _loopSource = CreateSource("Clear music - loop");
            ConfigureSource(_introSource, false);
            ConfigureSource(_loopSource, true);
        }

        private AudioSource CreateSource(string sourceName)
        {
            var child = new GameObject(sourceName);
            child.transform.SetParent(transform, false);
            return child.AddComponent<AudioSource>();
        }

        private static void ConfigureSource(AudioSource source, bool loop)
        {
            source.playOnAwake = false;
            source.loop = loop;
            source.pitch = 1f;
            source.dopplerLevel = 0f;
            source.spatialBlend = 0f;
            source.ignoreListenerPause = true;
            source.bypassReverbZones = true;
        }

        private void ApplyVolume(float volume)
        {
            if (_introSource != null) _introSource.volume = volume;
            if (_loopSource != null) _loopSource.volume = volume;
        }

        private void StopImmediately()
        {
            _pendingLoad = false;
            _playing = false;
            _fadingOut = false;
            _requestedIntro = null;
            _requestedLoop = null;
            if (_introSource != null) _introSource.Stop();
            if (_loopSource != null) _loopSource.Stop();
        }

        private void OnDisable() { StopImmediately(); }

        private void OnDestroy()
        {
            StopImmediately();
            if (_introSource != null) Destroy(_introSource.gameObject);
            if (_loopSource != null) Destroy(_loopSource.gameObject);
        }

        private static float NonNegativeFinite(float value)
        {
            return float.IsNaN(value) || float.IsInfinity(value) ? 0f : Mathf.Max(0f, value);
        }
    }
}
