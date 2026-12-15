using System.Collections;
using CupCaper.GameplaySFX;
using CupCaper.PauseUI;
using CupCaperVisuals;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Rendering;
using UnityEngine.UI;

namespace CupCaper.Practice
{
    /// <summary>
    /// Runs only in the practice scene. The main game's systems own input, motion, tilt judgment,
    /// feedback, the water HUD, the start countdown and the pause menu; this director only drives
    /// the short scripted route and the tutorial-only instruction card.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class CupPracticeDirector : MonoBehaviour, ICupExternalTilt
    {
        [SerializeField] GameObject playerPrefab;
        [Tooltip("本編と同じ HUD（左上のカップの水位とカウントダウン）。")]
        [SerializeField] GameObject hudPrefab;
        [SerializeField] AudioClip startClip;
        [SerializeField] AudioClip warningClip;
        [SerializeField] AudioClip successClip;

        [Header("本編から複製した画面")]
        [SerializeField] PauseMenuController pauseMenu;
        [Tooltip("到着後に出す、一時停止メニューと同じ見た目のパネル。")]
        [SerializeField] CanvasGroup completePanel;
        [SerializeField] Text completeHeading;
        [SerializeField] Text completeMessage;
        [SerializeField] Button completeRetry;
        [SerializeField] Button completeTitle;

        [Header("開発用")]
        [Tooltip("開発者のテスト専用。オンにすると実機を使わず、矢印キーでカップを傾ける。")]
        [SerializeField] bool keyboardTestMode;

        const float WalkSpeed = 1.15f;
        const float TurnBuffer = .4f;
        const float FixedLeftLean = 18f;
        const float ChallengeRamp = .15f;
        const float LinkLossSeconds = .5f;
        float missingSince = -1f;
        enum Phase { Intro, FirstLeg, ToChallenge, Attempt, ToGoal, Delivery, Complete }
        Phase phase;

        Transform turn, challenge, goal, coaster;
        AutoRunner90TurnController runner;
        CupController cup;
        GameStateManager state;
        WaterSystem water;
        GameBalance balance;
        CupDisturbanceSystem disturbance;
        CupCorrectionJudge judge;
        ImuCalibration calibration;
        CupWaterSfxBridge waterAudio;
        CupWaterSfxPlayer waterSounds;
        CupPracticeHUD hud;
        Camera playerCamera;
        float challengeStartedAt, goalHintAt;
        bool turnPrompt, goalPrompt, ready, waitingForCup, finished;

        // The systems prefab sets the native random magnitude to zero. Its normal start/end lifecycle
        // remains intact; the judge adds this one repeatable left lean through the stage-tilt API.
        public bool ExternalTiltActive => disturbance != null && disturbance.IsActive;
        public Vector2 ExternalTilt => ExternalTiltActive
            ? new Vector2(0f, FixedLeftLean * Mathf.Clamp01((Time.time - challengeStartedAt) / ChallengeRamp))
            : Vector2.zero;

        void Awake()
        {
            hud = gameObject.AddComponent<CupPracticeHUD>();
            hud.UseFonts(completeHeading ? completeHeading.font : null, completeMessage ? completeMessage.font : null);
            Transform spawn = Marker("Spawn");
            turn = Marker("Turn");
            challenge = Marker("Challenge");
            goal = Marker("Goal");
            coaster = Marker("Coaster");
            GameObject systemsPrefab = Resources.Load<GameObject>("CupPracticeStage/PracticeSystems");
            if (!spawn || !turn || !challenge || !goal || !coaster || !playerPrefab || !hudPrefab || !systemsPrefab ||
                !pauseMenu || !completePanel || !completeRetry || !completeTitle)
            {
                Debug.LogError("Cup Practice: a route marker or native rig reference is missing.", this);
                enabled = false;
                return;
            }

            // Configure native scene references before the first Awake/OnEnable/Start of the rig.
            var mount = new GameObject("Practice actors");
            mount.transform.SetParent(transform, false);
            mount.SetActive(false);
            GameObject player = Instantiate(playerPrefab, spawn.position + Vector3.up * .04f, spawn.rotation, mount.transform);
            GameObject systems = Instantiate(systemsPrefab, mount.transform, false);
            GameObject hudObject = Instantiate(hudPrefab, mount.transform, false);
            runner = player.GetComponent<AutoRunner90TurnController>();
            cup = player.GetComponentInChildren<CupController>(true);
            playerCamera = player.GetComponentInChildren<Camera>(true);

            // The prefab's GameStateManager carries the title scene name used by the pause menu.
            state = systems.GetComponent<GameStateManager>();
            if (!state) state = systems.AddComponent<GameStateManager>();
            state.runner = runner;
            state.uiManager = systems.AddComponent<UIManager>();
            state.clearPanel = Child("Unused native clear panel", systems.transform);
            state.gameOverPanel = Child("Unused native game-over panel", systems.transform);
            balance = ScriptableObject.CreateInstance<GameBalance>();
            balance.maxWater = 100f;
            balance.feedbackReferenceWater = 100f;
            balance.turnCost = 2f;
            balance.strongTiltThreshold = 12f;  // 本編と同じ安定判定（2026-12-14 に 8 → 12）
            balance.strongTiltDrainPerSecond = 3f;
            balance.freeTiltSpillThreshold = 0f;
            balance.failPenalty = 8f;
            balance.correctionTimeLimit = 4f;
            balance.successHoldTime = 1f;

            var hudController = hudObject.GetComponent<HudController>();
            var countdown = hudObject.GetComponent<StartCountdown>();
            if (countdown) countdown.gameStateManager = state;

            water = systems.AddComponent<WaterSystem>();
            water.balance = balance;
            water.gameStateManager = state;
            water.waterFillImage = hudController.waterFill;   // the main game's cup icon in the top left
            runner.waterSystem = water;
            runner.forwardSpeed = WalkSpeed;
            runner.SetHeld(true);
            var route = player.AddComponent<ChoiceRouteAssist>();
            route.bufferDistance = route.chainDistance = TurnBuffer;
            route.lateTolerance = 1f;
            route.nodes = new[] { new ChoiceRouteAssist.Node {
                name = "Dining room", position = new Vector2(turn.position.x, turn.position.z),
                exits = ChoiceRouteAssist.Exit.East
            } };
            runner.routeAssist = route;
            // World obstacles constrain the capsule normally. Practice has no wall-collision loss trigger.
            var collision = player.GetComponent<CollisionHandler>();
            if (collision) collision.enabled = false;

            // Same input path as the main stages: the ATOM receiver stays open the whole time, so a cup
            // that connects late is picked up without reloading. Arrow keys only in the developer mode.
            calibration = systems.GetComponent<ImuCalibration>();
            var bridge = systems.AddComponent<AtomUdpBridge>();
            var mock = systems.AddComponent<MockImuInputProvider>();
            mock.maxMockAngle = 12f;
            disturbance = systems.GetComponent<CupDisturbanceSystem>();
            disturbance.gameStateManager = state;
            disturbance.SetSuppressed(true);
            judge = systems.AddComponent<CupCorrectionJudge>();
            judge.gameStateManager = state;
            judge.waterSystem = water;
            judge.calibration = calibration;
            judge.balance = balance;
            judge.disturbance = disturbance;
            judge.externalTiltSource = this;
            hudController.judge = judge;
            hudController.uiManager = state.uiManager;

            cup.gameStateManager = state;
            cup.waterSystem = water;
            cup.judge = judge;
            var preview = cup.GetComponent<CupPreviewController>();
            preview.gameStateManager = state;
            preview.calibration = calibration;
            cup.GetComponent<CupWaterVisualController>().balance = balance;
            cup.GetComponent<CupFootstepBob>().gameStateManager = state;
            if (GraphicsSettings.currentRenderPipeline == null)
            {
                var visuals = systems.AddComponent<CupCaperInstaller>();
                visuals.target = cup;
            }
            var haptic = AddFeedback(systems, bridge);

            var selector = systems.AddComponent<ImuInputSelector>();
            selector.useRealDevice = !keyboardTestMode;
            selector.atomBridge = bridge;
            selector.mockProvider = mock;
            selector.calibration = calibration;
            selector.haptic = haptic;
            selector.Apply();

            disturbance.OnDisturbanceStart += ChallengeStarted;
            judge.OnCorrectionSuccess += Succeeded;
            judge.OnCorrectionFailed += Failed;
            state.OnGameOver += WaterRanOut;

            pauseMenu.gameState = state;
            completeRetry.onClick.AddListener(RetryFromPanel);
            completeTitle.onClick.AddListener(TitleFromPanel);
            completePanel.gameObject.SetActive(false);

            mount.SetActive(true);
            if (GraphicsSettings.currentRenderPipeline != null) CupPracticeSrpVisuals.Install(cup);
            hud.SetKeyboardInput(keyboardTestMode);
            ready = true;
        }

        HapticFeedbackController AddFeedback(GameObject systems, AtomUdpBridge bridge)
        {
            var haptic = systems.AddComponent<HapticFeedbackController>();
            haptic.atomBridge = bridge;
            haptic.judge = judge;
            haptic.disturbance = disturbance;
            haptic.cupController = cup;
            haptic.waterSystem = water;

            waterSounds = systems.GetComponent<CupWaterSfxPlayer>();
            waterAudio = systems.AddComponent<CupWaterSfxBridge>();
            waterAudio.sfx = waterSounds;
            waterAudio.gameStateManager = state;
            waterAudio.calibration = calibration;
            waterAudio.waterSystem = water;
            waterAudio.judge = judge;
            waterAudio.cupController = cup;
            waterAudio.player = runner.transform;

            var steps = systems.AddComponent<FootstepSfxDriver>();
            steps.sfx = systems.GetComponent<FootstepSfxPlayer>();
            steps.body = runner.transform;
            steps.gameStateManager = state;

            var sounds = Child("Challenge SFX", systems.transform).AddComponent<CupChallengeSfx>();
            sounds.gameStateManager = state;
            sounds.disturbance = disturbance;
            sounds.judge = judge;
            sounds.startClip = startClip;
            sounds.warningClip = warningClip;
            sounds.successClip = successClip;
            return haptic;
        }

        IEnumerator Start()
        {
            if (!ready) yield break;
            hud.ShowStart();
            // The HUD's StartCountdown runs the main game's start: it waits for the cup (or opens the grip
            // wizard) and counts 3-2-1. A late cup simply lets the countdown begin when it arrives.
            while (state.State != GamePlayState.Playing) yield return null;
            runner.SetHeld(false);
            phase = Phase.FirstLeg;
            hud.ShowMovement();
        }

        void Update()
        {
            if (!ready || finished) return;
            hud.SetKeyboardInput(!calibration.UsesRealGrip);
            // The pause menu and grip wizard carry their own hints; keep the tutorial card out of their way.
            hud.SetCardVisible(state.State != GamePlayState.Paused && !CupGripCalibrationView.IsVisible);
            if (phase == Phase.Intro) return;
            HoldWhileCupIsMissing();
            if (waitingForCup || state.State != GamePlayState.Playing) return;
            Vector3 p = runner.transform.position;
            switch (phase)
            {
                case Phase.FirstLeg:
                    if (!turnPrompt && p.z >= turn.position.z - TurnBuffer)
                    {
                        turnPrompt = true;
                        hud.ShowTurn();
                    }
                    if (runner.TargetForward.x > .85f)
                    {
                        phase = Phase.ToChallenge;
                        hud.ShowMovement();
                    }
                    break;
                case Phase.ToChallenge:
                    if (p.x >= challenge.position.x)
                    {
                        phase = Phase.Attempt;
                        runner.SetHeld(true);
                        disturbance.SetSuppressed(false);
                        disturbance.ForceTrigger();
                    }
                    break;
                case Phase.ToGoal:
                    if (!goalPrompt && Time.time >= goalHintAt)
                    {
                        goalPrompt = true;
                        hud.ShowGoal();
                    }
                    if (p.x >= goal.position.x)
                    {
                        phase = Phase.Delivery;
                        runner.SetHeld(true);
                        StartCoroutine(Deliver());
                    }
                    break;
            }
        }

        // A cup that stops sending freezes walking, draining and the challenge clock (all scaled time)
        // until packets return; the run then continues from the same place. The pause menu owns
        // time while it is open, so the hold only applies during play.
        void HoldWhileCupIsMissing()
        {
            if (!calibration.UsesRealGrip || CupGripCalibrationView.BlocksInput) return;
            if (state.State != GamePlayState.Playing)
            {
                waitingForCup = false;   // re-evaluated as soon as play resumes
                return;
            }
            // A single late packet (Wi-Fi jitter, a long frame) must not flash the hold on and off.
            bool stale = !calibration.HasFreshGripSample;
            if (!stale) missingSince = -1f;
            else if (missingSince < 0f) missingSince = Time.realtimeSinceStartup;
            bool missing = stale && Time.realtimeSinceStartup - missingSince >= LinkLossSeconds;
            if (missing)
            {
                if (!waitingForCup) hud.ShowWaitingForCup(true);
                waitingForCup = true;
                Time.timeScale = 0f;
            }
            else if (waitingForCup && !stale)
            {
                waitingForCup = false;
                Time.timeScale = 1f;
                hud.ShowWaitingForCup(false);
            }
        }

        void ChallengeStarted()
        {
            disturbance.SetSuppressed(true);
            challengeStartedAt = Time.time;
            hud.ShowChallenge();
        }

        void Succeeded() => FinishAttempt(true);
        void Failed() => FinishAttempt(false);

        void FinishAttempt(bool success)
        {
            if (phase != Phase.Attempt) return;
            phase = Phase.ToGoal;
            goalHintAt = Time.time + 1.55f;
            hud.ShowOutcome(success);
            runner.SetHeld(false);
        }

        IEnumerator Deliver()
        {
            // Use the same visible glass and water. The actor rig remains scene-owned for clean retries.
            cup.enabled = false;
            waterAudio.enabled = false;
            cup.GetComponent<CupFootstepBob>().enabled = false;
            Transform glassPivot = cup.cup;
            Transform glass = glassPivot.Find("Glass");
            Renderer shell = glass ? glass.GetComponent<Renderer>() : null;
            Quaternion initialRotation = glassPivot.rotation;
            Quaternion upright = Quaternion.Euler(0f, runner.transform.eulerAngles.y, 0f) * cup.cupBaseRotation;
            glassPivot.rotation = upright;
            Vector3 contact = shell ? new Vector3(shell.bounds.center.x, shell.bounds.min.y, shell.bounds.center.z)
                                    : glassPivot.position + Vector3.down * .06f;
            Vector3 end = glassPivot.position + coaster.position - contact;
            glassPivot.rotation = initialRotation;
            Vector3 start = glassPivot.position;
            var lens = playerCamera.transform;
            Quaternion lensStart = lens.localRotation;
            Quaternion lensEnd = lensStart * Quaternion.Euler(11f, 0f, 0f);
            const float seconds = .8f;
            for (float t = 0f; t < seconds; t += Time.deltaTime)
            {
                float f = Mathf.SmoothStep(0f, 1f, t / seconds);
                lens.localRotation = Quaternion.Slerp(lensStart, lensEnd, f);
                glassPivot.SetPositionAndRotation(Vector3.Lerp(start, end, f) + Vector3.up * (.035f * Mathf.Sin(f * Mathf.PI)),
                    Quaternion.Slerp(initialRotation, upright, f));
                yield return null;
            }
            lens.localRotation = lensEnd;
            glassPivot.SetPositionAndRotation(end, upright);
            foreach (string name in new[] { "Hand", "Nails", "Sleeve" })
            {
                Transform part = glassPivot.Find(name);
                if (!part) continue;
                foreach (Renderer mesh in part.GetComponentsInChildren<Renderer>(true)) mesh.enabled = false;
            }
            waterSounds.PlayCupTouch();
            yield return new WaitForSeconds(.45f);
            phase = Phase.Complete;
            ShowEndPanel("窓辺でひと休み", "カップを置くと、水面の揺れがゆっくりおさまった");
        }

        void WaterRanOut(GameOverReason reason)
        {
            if (finished) return;
            ShowEndPanel("カップが空になった", "台所に戻って、もう一度水をくもう");
        }

        // The run is over: hand input to the completion panel only. The pause menu and the state
        // manager's shortcut keys (P / C / R) are switched off so one key never opens two menus.
        void ShowEndPanel(string heading, string message)
        {
            finished = true;
            waitingForCup = false;
            Time.timeScale = 1f;
            if (pauseMenu) pauseMenu.enabled = false;
            state.enabled = false;
            runner.SetHeld(true);
            hud.HideAll();
            if (completeHeading) completeHeading.text = heading;
            if (completeMessage) completeMessage.text = message;
            completePanel.gameObject.SetActive(true);
            completePanel.alpha = 1f;
            completePanel.interactable = completePanel.blocksRaycasts = true;
            completeRetry.interactable = completeTitle.interactable = true;
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
            if (EventSystem.current) EventSystem.current.SetSelectedGameObject(completeRetry.gameObject);
        }

        bool leaving;
        void RetryFromPanel() => Leave(false);
        void TitleFromPanel() => Leave(true);

        void Leave(bool toTitle)
        {
            if (leaving || !finished || CupGripCalibrationView.BlocksInput) return;
            leaving = true;
            completeRetry.interactable = completeTitle.interactable = false;
            if (completeMessage) completeMessage.text = "読み込み中…";
            Time.timeScale = 1f;
            AudioListener.pause = false;
            if (toTitle) state.ReturnToTitle();
            else state.RestartScene();
        }

        Transform Marker(string markerName)
        {
            foreach (var root in gameObject.scene.GetRootGameObjects())
                foreach (Transform item in root.GetComponentsInChildren<Transform>(true))
                    if (item.name == markerName) return item;
            return null;
        }

        static GameObject Child(string label, Transform parent)
        {
            var child = new GameObject(label);
            child.transform.SetParent(parent, false);
            return child;
        }

        void OnDestroy()
        {
            if (disturbance) disturbance.OnDisturbanceStart -= ChallengeStarted;
            if (judge)
            {
                judge.OnCorrectionSuccess -= Succeeded;
                judge.OnCorrectionFailed -= Failed;
            }
            if (state) state.OnGameOver -= WaterRanOut;
            if (completeRetry) completeRetry.onClick.RemoveListener(RetryFromPanel);
            if (completeTitle) completeTitle.onClick.RemoveListener(TitleFromPanel);
            // Never carry a frozen clock into the next scene.
            if (waitingForCup) Time.timeScale = 1f;
            if (balance) Destroy(balance);
        }
    }
}
