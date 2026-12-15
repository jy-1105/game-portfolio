using UnityEngine;

namespace CupCaper.GameplaySFX
{
    /// <summary>カップと水の音を、専用の 2D AudioSource で鳴らす。</summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("Cup Caper/Gameplay SFX/Cup Water SFX Player")]
    public sealed class CupWaterSfxPlayer : MonoBehaviour
    {
        public AudioClip[] lightSloshClips;
        public AudioClip[] heavySloshClips;
        public AudioClip[] smallSpillClips;
        public AudioClip[] largeSpillClips;
        public AudioClip[] spillEndClips;
        public AudioClip[] cupTouchClips;
        public AudioClip spillLoopClip;
        public AudioClip refillLoopClip;
        public AudioClip tremorPulseClip;
        [Range(0f, 1f)] public float tremorAudioGain = .65f;
        [Range(0f, 1f)] public float volume = .65f;
        [Min(0f)] public float sloshCooldown = .2f;
        [Min(0f)] public float spillBurstCooldown = .18f;
        [Min(.01f)] public float loopFadeSeconds = .15f;

        private AudioSource _oneShots, _spillLoop, _refillLoop, _tremor;
        private AudioClip _analyzedSpill;
        private float[] _spillEnvelope;
        private readonly System.Random _random = new System.Random();
        private AudioClip _lastLight, _lastHeavy, _lastSmall, _lastLarge, _lastEnd, _lastTouch;
        private float _lastSloshTime = float.NegativeInfinity;
        private float _lastBurstTime = float.NegativeInfinity;
        private float _spillTarget, _spillLevel, _refillTarget, _refillLevel;
        private bool _spillHadFlow;

        private void Awake()
        {
            if (tremorPulseClip == null)
                tremorPulseClip = Resources.Load<AudioClip>("CupCaperHaptics/Cup_Tremor_Shiver");
            PrepareSpillEnvelope(spillLoopClip);
        }

        /// <summary>振動の層 1 と同じタイミングで呼ぶ。音量はデバイスの強さと無関係。</summary>
        public void PlayTremorPulse(float normalizedStrength)
        {
            float gain = Unit(normalizedStrength) * Unit(tremorAudioGain) * Unit(volume);
            if (!CanPlay() || Time.timeScale <= 0f || tremorPulseClip == null || gain <= 0f) return;
            if (_tremor == null)
            {
                _tremor = CreateSource("Cup water - tremor", false);
                // 後から作った音源は CupAudioRouter が定期的に拾うが、最初の1回もここでミキサーへつなぐ。
                var mixer = Resources.Load<UnityEngine.Audio.AudioMixer>("CupCaperAudioMixer");
                if (mixer != null)
                {
                    var groups = mixer.FindMatchingGroups("SFX");
                    if (groups.Length != 0) _tremor.outputAudioMixerGroup = groups[0];
                }
            }
            _tremor.PlayOneShot(tremorPulseClip, gain);
        }

        public void StopTremorAudio()
        {
            if (_tremor != null) _tremor.Stop();
        }

        /// <summary>ループの再生位置でのこぼれ音の大きさ（0〜1）。SE 音量や他の音には左右されない。</summary>
        public bool TryGetSpillEnvelope(out float unit)
        {
            unit = .5f;
            if (!_spillHadFlow || _spillLoop == null || !_spillLoop.isPlaying ||
                _spillLoop.clip == null || _spillLoop.clip != spillLoopClip) return false;
            PrepareSpillEnvelope(_spillLoop.clip);
            if (_spillEnvelope == null) return false;

            int count = _spillEnvelope.Length;
            // 各値は窓の中心。ループのつなぎ目でも補間する。
            float window = (float)_spillLoop.timeSamples / spillLoopClip.samples * count - .5f;
            int left = Mathf.FloorToInt(window);
            int index = (left + count) % count;
            unit = Mathf.Lerp(_spillEnvelope[index], _spillEnvelope[(index + 1) % count], window - left);
            return true;
        }

        private void PrepareSpillEnvelope(AudioClip clip)
        {
            if (clip == _analyzedSpill) return;
            _spillEnvelope = null;
            _analyzedSpill = null;
            if (clip == null || clip.loadState != AudioDataLoadState.Loaded) return;
            _analyzedSpill = clip;
            if (clip.loadType != AudioClipLoadType.DecompressOnLoad || clip.samples < 2 || clip.channels <= 0) return;

            int frames = clip.samples;
            int count = Mathf.CeilToInt(frames / Mathf.Max(1f, clip.frequency * .02f));
            if (count < 2) return;
            float[] envelope = new float[count];
            int maxFrames = (frames - 1) / count + 1;
            float[] pcm = new float[maxFrames * clip.channels];
            for (int i = 0; i < count; i++)
            {
                int first = (int)((long)i * frames / count);
                int end = (int)((long)(i + 1) * frames / count);
                if (!clip.GetData(pcm, first)) return;
                int samples = (end - first) * clip.channels;
                double energy = 0;
                for (int j = 0; j < samples; j++) energy += pcm[j] * pcm[j];
                envelope[i] = Mathf.Sqrt((float)(energy / samples));
            }
            // 10〜90 パーセンタイルを使い、一滴の大きな音で全体の幅が決まらないようにする。
            float[] sorted = (float[])envelope.Clone();
            System.Array.Sort(sorted);
            float quiet = sorted[Mathf.RoundToInt((count - 1) * .1f)];
            float loud = sorted[Mathf.RoundToInt((count - 1) * .9f)];
            if (loud - quiet <= Mathf.Max(.0001f, loud * .02f)) return;
            for (int i = 0; i < count; i++)
                envelope[i] = Mathf.InverseLerp(quiet, loud, envelope[i]);
            _spillEnvelope = envelope;
        }

        public void PlaySlosh(float intensity01)
        {
            float intensity = Unit(intensity01);
            if (!CanPlay() || intensity <= 0f || Time.time - _lastSloshTime < Positive(sloshCooldown)) return;
            AudioClip clip = intensity < .55f
                ? Pick(lightSloshClips, ref _lastLight) : Pick(heavySloshClips, ref _lastHeavy);
            if (clip == null) return;
            _lastSloshTime = Time.time;
            PlayOneShot(clip, Mathf.Lerp(.25f, 1f, intensity));
        }

        public void PlaySpillBurst(float intensity01)
        {
            float intensity = Unit(intensity01);
            if (!CanPlay() || intensity <= 0f || Time.time - _lastBurstTime < Positive(spillBurstCooldown)) return;
            AudioClip clip = intensity < .55f
                ? Pick(smallSpillClips, ref _lastSmall) : Pick(largeSpillClips, ref _lastLarge);
            if (clip == null) return;
            _lastBurstTime = Time.time;
            PlayOneShot(clip, Mathf.Lerp(.3f, 1f, intensity));
        }

        /// <summary>実際に水が流れ続けている間の強さ。0 なら終わりの音なしでフェードアウトする。</summary>
        public void SetSpillIntensity(float intensity01)
        {
            if (!CanPlay()) return;
            float intensity = Unit(intensity01);
            if (intensity <= 0f || spillLoopClip == null) { StopSpill(false); return; }
            EnsureSources();
            _spillTarget = intensity;
            _spillHadFlow = true;
            StartLoop(_spillLoop, spillLoopClip, _spillLevel);
        }

        /// <summary>流れが止まったときに1回呼ぶ。流れていなければ終わりの音は鳴らない。</summary>
        public void StopSpill(bool playTail)
        {
            bool hadFlow = _spillHadFlow;
            _spillTarget = 0f;
            _spillHadFlow = false;
            if (hadFlow && playTail && CanPlay())
                PlayOneShot(Pick(spillEndClips, ref _lastEnd), .65f);
        }

        public void SetRefill(bool active)
        {
            if (!CanPlay()) return;
            _refillTarget = active && refillLoopClip != null ? 1f : 0f;
            if (_refillTarget <= 0f) return;
            EnsureSources();
            StartLoop(_refillLoop, refillLoopClip, _refillLevel);
        }

        public void PlayCupTouch()
        {
            if (CanPlay()) PlayOneShot(Pick(cupTouchClips, ref _lastTouch), .7f);
        }

        /// <summary>このコンポーネントのループ・フェード・単発音だけを、余韻なしで止める。</summary>
        public void StopAll()
        {
            _spillTarget = _spillLevel = _refillTarget = _refillLevel = 0f;
            _spillHadFlow = false;
            _lastSloshTime = _lastBurstTime = float.NegativeInfinity;
            if (_oneShots != null) _oneShots.Stop();
            if (_spillLoop != null) _spillLoop.Stop();
            if (_refillLoop != null) _refillLoop.Stop();
            StopTremorAudio();
        }

        private void Update()
        {
            float step = Time.deltaTime / Mathf.Max(.01f, Positive(loopFadeSeconds));
            _spillLevel = Mathf.MoveTowards(_spillLevel, _spillTarget, step);
            _refillLevel = Mathf.MoveTowards(_refillLevel, _refillTarget, step);
            UpdateLoopVolume(_spillLoop, _spillLevel, _spillTarget);
            UpdateLoopVolume(_refillLoop, _refillLevel, _refillTarget);
        }

        private void UpdateLoopVolume(AudioSource source, float level, float target)
        {
            if (source == null) return;
            source.volume = Unit(volume) * level;
            if (target <= 0f && level <= .0001f && source.isPlaying) source.Stop();
        }

        private void StartLoop(AudioSource source, AudioClip clip, float level)
        {
            if (source.clip != clip) { source.Stop(); source.clip = clip; }
            source.volume = Unit(volume) * level;
            if (!source.isPlaying) source.Play();
        }

        private void PlayOneShot(AudioClip clip, float strength)
        {
            if (clip == null) return;
            EnsureSources();
            _oneShots.PlayOneShot(clip, Unit(volume) * Unit(strength));
        }

        private void EnsureSources()
        {
            if (_oneShots == null) _oneShots = CreateSource("Cup water - one shots", false);
            if (_spillLoop == null) _spillLoop = CreateSource("Cup water - spill loop", true);
            if (_refillLoop == null) _refillLoop = CreateSource("Cup water - refill loop", true);
        }

        private AudioSource CreateSource(string sourceName, bool loop)
        {
            var child = new GameObject(sourceName);
            child.transform.SetParent(transform, false);
            var source = child.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.loop = loop;
            source.pitch = 1f;
            source.dopplerLevel = 0f;
            source.spatialBlend = 0f;
            source.ignoreListenerPause = false;
            source.bypassReverbZones = true;
            source.volume = loop ? 0f : 1f;
            return source;
        }

        private AudioClip Pick(AudioClip[] clips, ref AudioClip previous)
        {
            if (clips == null) return null;
            int count = 0;
            for (int i = 0; i < clips.Length; i++)
                if (clips[i] != null && clips[i] != previous) count++;
            bool allowRepeat = count == 0;
            if (allowRepeat)
                for (int i = 0; i < clips.Length; i++) if (clips[i] != null) count++;
            if (count == 0) return null;
            int selected = _random.Next(count);
            for (int i = 0; i < clips.Length; i++)
            {
                if (clips[i] == null || (!allowRepeat && clips[i] == previous)) continue;
                if (selected-- != 0) continue;
                previous = clips[i];
                return previous;
            }
            return null;
        }

        private bool CanPlay() { return Application.isPlaying && isActiveAndEnabled; }
        private static float Unit(float value) { return Mathf.Clamp01(Positive(value)); }
        private static float Positive(float value)
        {
            return float.IsNaN(value) || float.IsInfinity(value) ? 0f : Mathf.Max(0f, value);
        }
        private void OnDisable() { StopAll(); }
        private void OnDestroy()
        {
            StopAll();
            if (_oneShots != null) Destroy(_oneShots.gameObject);
            if (_spillLoop != null) Destroy(_spillLoop.gameObject);
            if (_refillLoop != null) Destroy(_refillLoop.gameObject);
            if (_tremor != null) Destroy(_tremor.gameObject);
        }
    }
}
