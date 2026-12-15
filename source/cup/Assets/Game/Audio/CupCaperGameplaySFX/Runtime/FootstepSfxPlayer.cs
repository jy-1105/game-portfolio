using UnityEngine;

namespace CupCaper.GameplaySFX
{
    [AddComponentMenu("Cup Caper/Gameplay SFX/Footstep SFX Player")]
    [DisallowMultipleComponent]
    public sealed class FootstepSfxPlayer : MonoBehaviour
    {
        public enum Surface { Wood, Tile, Carpet }

        public AudioClip[] woodClips = new AudioClip[0];
        public AudioClip[] tileClips = new AudioClip[0];
        public AudioClip[] carpetClips = new AudioClip[0];

        [Range(0f, 1f)] public float volume = 0.65f;
        [Tooltip("空間内のNPCの足音は1、プレイヤー自身の足音は0。")]
        [Range(0f, 1f)] public float spatialBlend = 1f;
        [Min(0.01f)] public float minDistance = 1f;
        [Min(0.01f)] public float maxDistance = 12f;
        [Range(0.01f, 3f)] public float pitchMin = 0.96f;
        [Range(0.01f, 3f)] public float pitchMax = 1.04f;

        private readonly System.Random random = new System.Random();
        private readonly AudioClip[] previousClips = new AudioClip[3];
        private AudioSource source;
        private GameObject sourceObject;

        /// <summary>実際に足が着いたときに呼ぶ（アニメーションイベントなど）。</summary>
        public void PlayStep(Surface surface, float strength01)
        {
            if (!Application.isPlaying || !isActiveAndEnabled || !IsFinite(strength01))
                return;

            float strength = Mathf.Clamp01(strength01);
            float gain = Mathf.Clamp01(FiniteOr(volume, 0.65f));
            if (strength <= 0f || gain <= 0f)
                return;

            AudioClip[] clips;
            switch (surface)
            {
                case Surface.Wood: clips = woodClips; break;
                case Surface.Tile: clips = tileClips; break;
                case Surface.Carpet: clips = carpetClips; break;
                default: return;
            }

            AudioClip clip = ChooseClip(clips, previousClips[(int)surface]);
            if (clip == null)
                return;

            EnsureSource();
            source.volume = gain;
            source.spatialBlend = Mathf.Clamp01(FiniteOr(spatialBlend, 1f));
            source.minDistance = Mathf.Max(0.01f, FiniteOr(minDistance, 1f));
            source.maxDistance = Mathf.Max(source.minDistance, FiniteOr(maxDistance, 12f));

            float low = Mathf.Clamp(FiniteOr(pitchMin, 0.96f), 0.01f, 3f);
            float high = Mathf.Clamp(FiniteOr(pitchMax, 1.04f), 0.01f, 3f);
            source.pitch = Mathf.Lerp(Mathf.Min(low, high), Mathf.Max(low, high),
                (float)random.NextDouble());
            source.PlayOneShot(clip, strength);
            previousClips[(int)surface] = clip;
        }

        public void StopAll()
        {
            if (source != null)
                source.Stop();
        }

        private AudioClip ChooseClip(AudioClip[] clips, AudioClip previous)
        {
            if (clips == null)
                return null;

            int validCount = 0;
            int alternateCount = 0;
            for (int i = 0; i < clips.Length; i++)
            {
                if (clips[i] == null)
                    continue;
                validCount++;
                if (clips[i] != previous)
                    alternateCount++;
            }
            if (validCount == 0)
                return null;

            bool excludePrevious = alternateCount > 0;
            int choice = random.Next(excludePrevious ? alternateCount : validCount);
            for (int i = 0; i < clips.Length; i++)
            {
                AudioClip clip = clips[i];
                if (clip == null || (excludePrevious && clip == previous))
                    continue;
                if (choice-- == 0)
                    return clip;
            }
            return null;
        }

        private void EnsureSource()
        {
            if (source != null)
                return;

            if (sourceObject == null)
            {
                sourceObject = new GameObject("Footstep SFX (Runtime)");
                sourceObject.transform.SetParent(transform, false);
            }
            source = sourceObject.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.loop = false;
            source.dopplerLevel = 0f;
            source.rolloffMode = AudioRolloffMode.Logarithmic;
        }

        private void OnDisable()
        {
            StopAll();
        }

        private void OnDestroy()
        {
            if (sourceObject != null)
                Destroy(sourceObject);
        }

        private static bool IsFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }

        private static float FiniteOr(float value, float fallback)
        {
            return IsFinite(value) ? value : fallback;
        }
    }
}
