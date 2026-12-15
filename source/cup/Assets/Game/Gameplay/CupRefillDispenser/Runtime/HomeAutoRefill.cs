using System.Collections.Generic;
using UnityEngine;

namespace CupRefillDispenser
{
    /// <summary>自宅の自動給水の時間を管理する。移動・水量・報酬は元のブリッジが扱う。</summary>
    [DisallowMultipleComponent, RequireComponent(typeof(HomeRefillGlassMarker))]
    public sealed class HomeAutoRefill : MonoBehaviour
    {
        public enum Step { Idle, Waiting, Commit, Release }

        [Min(.1f), Tooltip("台所の給水にかかる時間（秒）。休憩室は CorridorRefill.holdSeconds を使う。")]
        public float kitchenSeconds = 2f;
        [Tooltip("給水の開始時に一度だけ鳴らす効果音。")]
        public AudioClip serveClip;
        [Range(0f, 1f)] public float serveVolume = .9f;
        public bool IsAvailable { get; private set; }
        public bool IsServing { get; private set; }
        public float DisplayFill { get; private set; }

        static readonly Dictionary<MonoBehaviour, HomeAutoRefill> stations = new Dictionary<MonoBehaviour, HomeAutoRefill>();
        HomeRefillGlassMarker marker;
        MonoBehaviour bound;
        bool visitClosed;
        float elapsed, startFill, nextUse;
        AudioSource serveSource;

        public static HomeAutoRefill For(MonoBehaviour bridge)
        {
            return stations.TryGetValue(bridge, out var station) ? station : null;
        }

        void OnEnable()
        {
            marker = GetComponent<HomeRefillGlassMarker>();
            Bind();
        }

        void Update()
        {
            // 保存済みシーンは有効化時に結び付く。起動時に作られるプレイヤーやブリッジにも追従する。
            Bind();
            if (bound == null || !bound.isActiveAndEnabled) ResetVisit();
        }

        void Bind()
        {
            MonoBehaviour bridge = marker.choicesBridge != null ? (MonoBehaviour)marker.choicesBridge : marker.homeBridge;
            if (bridge == bound) return;
            Unbind();
            if (bridge == null) return;
            if (stations.ContainsKey(bridge))
            {
                Debug.LogError("The home refill bridge is already linked to a different automatic station.", this);
                enabled = false;
                return;
            }
            bound = bridge;
            stations.Add(bound, this);
        }

        void Unbind()
        {
            if (!ReferenceEquals(bound, null)) stations.Remove(bound);
            bound = null;
            ResetVisit();
            nextUse = 0f;
        }

        void OnDisable() { Unbind(); }

        void ResetVisit()
        {
            IsAvailable = IsServing = visitClosed = false;
            elapsed = 0f;
            if (serveSource != null) serveSource.Stop();
        }

        void PlayServe()
        {
            if (serveClip == null) return;
            if (serveSource == null)
            {
                serveSource = gameObject.AddComponent<AudioSource>();
                serveSource.playOnAwake = false;
                serveSource.loop = false;
                serveSource.spatialBlend = 0f;
                var mixer = Resources.Load<UnityEngine.Audio.AudioMixer>("CupCaperAudioMixer");
                var groups = mixer != null ? mixer.FindMatchingGroups("SFX") : null;
                if (groups != null && groups.Length > 0) serveSource.outputAudioMixerGroup = groups[0];
            }
            serveSource.PlayOneShot(serveClip, serveVolume);
        }

        /// <summary>ブリッジが現在の停止状態を読んだ後、Update ごとに1回呼ぶ。</summary>
        public Step Tick(bool waiting, bool allowPassing)
        {
            var choices = marker.choicesBridge;
            if (choices != null)
            {
                var refill = choices.refill;
                if (refill == null) return Unavailable(waiting);
                return Advance(choices.gameStateManager, choices.waterSystem, choices.player,
                    refill, refill.InRange(choices.player), choices.RefillCount < choices.maxRefills && refill.HasUses &&
                    (refill.stage == null || refill.stage.IsRunning), refill.amount, choices.refillAmountIsPercent,
                    refill.holdSeconds, waiting, allowPassing);
            }
            var home = marker.homeBridge;
            if (home == null || home.refill == null) return Unavailable(waiting);
            return Advance(home.gameStateManager, home.waterSystem, home.player, home.refill,
                home.refill.InRange(home.player), home.RefillCount < home.maxRefills, home.refill.amount,
                home.refillAmountIsPercent, kitchenSeconds, waiting, allowPassing);
        }

        Step Advance(GameStateManager game, WaterSystem water, Transform player, MonoBehaviour point,
            bool inRange, bool hasUses, float amount, bool percent, float seconds, bool waiting, bool allowPassing)
        {
            if (game != null && game.State == GamePlayState.Paused) return Step.Idle;
            if (game == null || game.State != GamePlayState.Playing)
            {
                ResetVisit();
                return Step.Idle;
            }
            if (!inRange && !waiting) visitClosed = false;
            if (visitClosed) return Step.Idle;
            if (!point.isActiveAndEnabled || (marker.refillPoint != null && marker.refillPoint != point.transform) ||
                !hasUses || amount <= 0f || water == null || water.MaxWater <= 0f || water.CurrentWater >= water.MaxWater ||
                player == null || Time.time < nextUse)
                return Unavailable(waiting);

            IsAvailable = true;
            if (!inRange || (!waiting && !allowPassing))
            {
                IsServing = false;
                elapsed = 0f;
                if (waiting) return Unavailable(true);
                return Step.Idle;
            }
            if (!IsServing)
            {
                IsServing = true;
                startFill = Mathf.Clamp01(water.WaterRatio);
                PlayServe();
            }
            elapsed += Time.deltaTime;
            float progress = Mathf.Clamp01(elapsed / Mathf.Max(.1f, seconds));
            float units = percent ? water.PercentToUnits(amount) : amount;
            float target = Mathf.Clamp01((water.CurrentWater + units) / water.MaxWater);
            DisplayFill = Mathf.Lerp(startFill, target, progress);
            if (progress < 1f) return Step.Waiting;

            // TryRefill はマップのリスナーを同期で呼ぶので、先に閉じておく。
            visitClosed = true;
            IsAvailable = IsServing = false;
            elapsed = 0f;
            return Step.Commit;
        }

        Step Unavailable(bool waiting)
        {
            IsAvailable = IsServing = false;
            elapsed = 0f;
            if (!waiting || visitClosed) return Step.Idle;
            visitClosed = true;
            return Step.Release;
        }

        public void NotifyCommitResult(bool success)
        {
            if (!success) return;
            float cooldown = marker.choicesBridge != null ? marker.choicesBridge.refill.cooldown : marker.homeBridge.refill.cooldown;
            nextUse = Time.time + Mathf.Max(0f, cooldown);
        }
    }
}
