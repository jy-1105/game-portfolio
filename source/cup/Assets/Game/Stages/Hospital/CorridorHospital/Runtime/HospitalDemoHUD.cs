using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace CorridorHospital
{
    /// <summary>
    /// キーボードで試すデモ。Q/E = 左右、W/S = 前後の傾き。
    /// 用意した加速度を、大げさだが打ち消せるカップの傾きに変える。
    /// 水が減るのは合計の傾きだけで、トリガーや扉に当たっても減らない。
    /// 製品の IMU・水量・スコア・ポーズ・結果画面とはアダプター経由でつなぐ。
    /// </summary>
    [DefaultExecutionOrder(-100)]
    public sealed class HospitalDemoHUD : MonoBehaviour
    {
        public HospitalStage stage;
        public HospitalAutoWalker walker;
        public Transform cupPivot, waterVolume, waterSurface;
        [Range(0f, 100f)] public float water = 100f;
        public float safeTiltDegrees = 7f;
        public float inputTiltDegrees = 22f;
        public float accelerationToTiltDegrees = 22f;
        public float disturbanceDegrees = 26f;
        public float spillRatePerDegree = 1.05f;
        public bool showHUD = true;
        public float TotalSpilled { get; private set; }
        public float TotalRefilled { get; private set; }
        public Vector2 CupTilt { get; private set; }
        public bool Failed { get { return failed; } }
        public bool Delivered { get { return delivered; } }
        bool failed, delivered, arrivalPending;
        Vector2 inputAxis, handTilt, motionTilt;
        float disturbance;
        Quaternion cupRest = Quaternion.identity, surfaceRest = Quaternion.identity;
        Vector3 waterRestScale = Vector3.one, waterRestPosition, surfaceRestPosition;
        float volumeLocalMinY = -.054f, volumeLocalHeight = .108f;
        bool visualCaptured;
        GUIStyle titleStyle, bodyStyle, smallStyle, largeStyle, buttonStyle;
        static readonly Color PanelColor = new Color(.035f, .14f, .17f, .93f);

        void OnEnable()
        {
            if (!stage) return;
            stage.onDisturbance.AddListener(ApplyDisturbance);
            stage.onRefill.AddListener(Refill);
            stage.onGoal.AddListener(Arrive);
            stage.onReset.AddListener(ResetDemoState);
        }
        void OnDisable()
        {
            if (!stage) return;
            stage.onDisturbance.RemoveListener(ApplyDisturbance);
            stage.onRefill.RemoveListener(Refill);
            stage.onGoal.RemoveListener(Arrive);
            stage.onReset.RemoveListener(ResetDemoState);
            stage.SetPaused(true);
        }
        void Start() { CaptureVisuals(); ResetDemoState(); }
        void CaptureVisuals()
        {
            if (visualCaptured) return;
            if (cupPivot) cupRest = cupPivot.localRotation;
            if (waterVolume)
            {
                waterRestScale = waterVolume.localScale; waterRestPosition = waterVolume.localPosition;
                var filter = waterVolume.GetComponent<MeshFilter>();
                if (filter && filter.sharedMesh)
                {
                    volumeLocalMinY = filter.sharedMesh.bounds.min.y;
                    volumeLocalHeight = Mathf.Max(.001f, filter.sharedMesh.bounds.size.y);
                }
            }
            if (waterSurface) { surfaceRest = waterSurface.localRotation; surfaceRestPosition = waterSurface.localPosition; }
            visualCaptured = true;
        }
        void ResetDemoState()
        {
            CaptureVisuals();
            water = 100f; disturbance = TotalSpilled = TotalRefilled = 0f;
            inputAxis = handTilt = motionTilt = CupTilt = Vector2.zero;
            failed = delivered = arrivalPending = false;
            UpdateCupVisual();
        }
        void ApplyDisturbance(float signedStrength)
        {
            if (!failed && !delivered) disturbance += Mathf.Clamp(signedStrength, -1f, 1f) * disturbanceDegrees;
        }
        void Refill(float amount)
        {
            float added = Mathf.Min(Mathf.Max(0f, amount), 100f - water);
            water += added; TotalRefilled += added; UpdateCupVisual();
        }
        void Arrive() { arrivalPending = true; }
        public void Restart()
        {
            if (!stage) return;
            stage.ResetRun(); stage.BeginRun();
        }
        void Update()
        {
            if (!stage) return;
            bool escape = false, restart = false, enter = false;
            inputAxis = Vector2.zero;
#if ENABLE_INPUT_SYSTEM
            var k = Keyboard.current;
            if (k != null)
            {
                escape = k.escapeKey.wasPressedThisFrame; restart = k.rKey.wasPressedThisFrame;
                enter = k.enterKey.wasPressedThisFrame;
                inputAxis.x = (k.eKey.isPressed ? 1f : 0f) - (k.qKey.isPressed ? 1f : 0f);
                inputAxis.y = (k.wKey.isPressed ? 1f : 0f) - (k.sKey.isPressed ? 1f : 0f);
            }
#else
            escape = Input.GetKeyDown(KeyCode.Escape); restart = Input.GetKeyDown(KeyCode.R);
            enter = Input.GetKeyDown(KeyCode.Return);
            inputAxis.x = (Input.GetKey(KeyCode.E) ? 1f : 0f) - (Input.GetKey(KeyCode.Q) ? 1f : 0f);
            inputAxis.y = (Input.GetKey(KeyCode.W) ? 1f : 0f) - (Input.GetKey(KeyCode.S) ? 1f : 0f);
#endif
            if (restart) { Restart(); return; }
            if (escape && stage.HasStarted && !failed && !delivered) stage.SetPaused(!stage.IsPaused);
            if (enter && !failed && !delivered) stage.BeginRun();
        }
        void LateUpdate()
        {
            if (!stage || failed || delivered) return;
            // 最後の更新でゴールに着くことがある。到着を受け付ける前にその分を処理し、
            // コールバックの順序のせいで空のカップで勝たないようにする。
            if (stage.LastTickFrame == Time.frameCount && stage.LastTickSeconds > 0f && (!stage.IsPaused || arrivalPending))
            {
                float dt = stage.LastTickSeconds;
                float previousMagnitude = CupTilt.magnitude;
                handTilt = Vector2.Lerp(handTilt, inputAxis * inputTiltDegrees, 1f - Mathf.Exp(-10f * dt));
                motionTilt = Vector2.Lerp(motionTilt, -stage.MotionAcceleration * accelerationToTiltDegrees, 1f - Mathf.Exp(-8f * dt));
                disturbance *= Mathf.Exp(-dt / 1.25f);
                CupTilt = handTilt + motionTilt + new Vector2(disturbance, 0f);
                float before = Mathf.Max(0f, previousMagnitude - safeTiltDegrees);
                float after = Mathf.Max(0f, CupTilt.magnitude - safeTiltDegrees);
                float loss = Mathf.Min(water, (before + after) * .5f * spillRatePerDegree * dt);
                water -= loss; TotalSpilled += loss;
                if (water <= .0001f) { water = 0f; failed = true; arrivalPending = false; stage.StopRun(); }
                UpdateCupVisual();
            }
            if (arrivalPending)
            {
                arrivalPending = false; delivered = !failed && water > .0001f;
                if (!delivered) { water = 0f; failed = true; stage.StopRun(); UpdateCupVisual(); }
            }
        }
        void UpdateCupVisual()
        {
            if (cupPivot) cupPivot.localRotation = cupRest * Quaternion.Euler(CupTilt.y, 0f, -CupTilt.x);
            float fraction = Mathf.Clamp01(water / 100f);
            float bottom = waterRestPosition.y + volumeLocalMinY * waterRestScale.y;
            float top = bottom + volumeLocalHeight * waterRestScale.y * fraction;
            if (waterVolume)
            {
                Vector3 scale = waterRestScale; scale.y *= Mathf.Max(.0001f, fraction);
                Vector3 position = waterRestPosition; position.y = bottom - volumeLocalMinY * scale.y;
                waterVolume.localScale = scale; waterVolume.localPosition = position;
                waterVolume.gameObject.SetActive(fraction > .0001f);
            }
            if (waterSurface)
            {
                Vector3 position = surfaceRestPosition; position.y = top + .0005f;
                waterSurface.localPosition = position;
                // デモ用の器の中だけで、水面を少し動かす。製品では実際の水のシェーダーに置き換える。
                waterSurface.localRotation = surfaceRest * Quaternion.Euler(Mathf.Clamp(-CupTilt.y, -4f, 4f), 0f, Mathf.Clamp(CupTilt.x, -4f, 4f));
                waterSurface.gameObject.SetActive(fraction > .0001f);
            }
        }
        void BuildStyles()
        {
            if (titleStyle != null) return;
            titleStyle = new GUIStyle(GUI.skin.label) { fontSize = 25, fontStyle = FontStyle.Bold, wordWrap = true };
            bodyStyle = new GUIStyle(GUI.skin.label) { fontSize = 21, wordWrap = true };
            smallStyle = new GUIStyle(GUI.skin.label) { fontSize = 17, wordWrap = true };
            largeStyle = new GUIStyle(GUI.skin.label) { fontSize = 35, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
            buttonStyle = new GUIStyle(GUI.skin.button) { fontSize = 21, wordWrap = true };
        }
        static void Panel(Rect rect, Color color)
        {
            Color previous = GUI.color; GUI.color = color; GUI.DrawTexture(rect, Texture2D.whiteTexture); GUI.color = previous;
        }
        void OnGUI()
        {
            if (!showHUD || !stage) return;
            BuildStyles(); Matrix4x4 old = GUI.matrix;
            float scale = Mathf.Min(Screen.width / 1920f, Screen.height / 1080f);
            GUI.matrix = Matrix4x4.TRS(new Vector3((Screen.width - 1920f * scale) * .5f, (Screen.height - 1080f * scale) * .5f), Quaternion.identity, Vector3.one * scale);
            Color ink = GUI.contentColor; GUI.contentColor = new Color(.95f, .98f, .96f);
            Panel(new Rect(26, 24, 405, 154), PanelColor);
            GUI.Label(new Rect(44, 34, 375, 37), "HOSPITAL  /  A GENTLE ARRIVAL", titleStyle);
            GUI.Label(new Rect(44, 82, 375, 30), "WATER " + water.ToString("0") + "%    " + stage.ElapsedSeconds.ToString("0.0") + " s", bodyStyle);
            Panel(new Rect(45, 122, 365, 9), new Color(.20f, .32f, .34f));
            Panel(new Rect(45, 122, 365 * Mathf.Clamp01(water / 100f), 9), new Color(.42f, .79f, .85f));
            GUI.Label(new Rect(44, 140, 375, 28), "Routes " + stage.CompletedChoices + " / " + (stage.Definition == null ? 3 : stage.Definition.choices.Length) + "    Doors " + stage.DoorsPassed, smallStyle);
            Panel(new Rect(26, 999, 1868, 55), PanelColor);
            GUI.Label(new Rect(46, 1010, 1830, 30), "AUTO WALK   |   A / D: choose route   |   Q / E: tilt left / right   |   W / S: tilt forward / back   |   Esc: pause   |   R: retry", bodyStyle);
            DrawBalance();
            if (!stage.IsReady) DrawStatus("MAP DATA NOT READY", stage.Error ?? "Build the supplied hospital demo scene.", false);
            else if (failed || delivered)
                DrawStatus(delivered ? "WATER DELIVERED" : "THE CUP IS EMPTY",
                    "Water remaining: " + water.ToString("0.0") + "%    Time: " + stage.ElapsedSeconds.ToString("0.0") + " s\n" +
                    "Spilled: " + TotalSpilled.ToString("0.0") + "%    Refilled: " + TotalRefilled.ToString("0.0") + "%\n" +
                    "Choose a different route on your next delivery.", true);
            else if (!stage.HasStarted || stage.IsPaused)
                DrawStatus(stage.HasStarted ? "PAUSED" : "HOSPITAL  /  KEYBOARD PREVIEW",
                    "Deliver water to the family lounge.\nAutomatic doors slow you down, open, then let you restart.\nUse W / S to balance the cup during braking and acceleration.\nA / D chooses routes. Q / E balances turns and cart encounters.\nThis standalone preview does not read the physical cup device.", true);
            else
            {
                var choice = stage.PreviewChoice;
                if (choice != null)
                {
                    Panel(new Rect(452, 25, 995, 165), PanelColor);
                    GUI.Label(new Rect(475, 36, 950, 32), "NEXT ROUTE  /  choose before the junction", titleStyle);
                    string side = stage.PreviewSide;
                    if (GUI.Button(new Rect(475, 80, 467, 60), (side == "left" ? "[SELECTED] " : "") + "A  " + choice.leftLabel, buttonStyle)) stage.SelectLeft();
                    if (GUI.Button(new Rect(957, 80, 467, 60), (side == "right" ? "[SELECTED] " : "") + "D  " + choice.rightLabel, buttonStyle)) stage.SelectRight();
                    GUI.Label(new Rect(476, 150, 947, 28), "No input: " + choice.safeSide.ToUpperInvariant() + ". You can change your choice until the junction.", smallStyle);
                }
                if (stage.RefillRemaining > 0f) DrawCue("REFILLING  " + stage.RefillRemaining.ToString("0.0") + " s", "Take a breath. Walking resumes automatically.", new Color(.06f, .30f, .32f, .94f));
                else if (!string.IsNullOrEmpty(stage.ActiveDoorId))
                {
                    var phase = stage.DoorPhase;
                    string heading = phase == HospitalDoorTimeline.DoorPhase.Decelerating ? "AUTOMATIC DOOR  /  SLOWING DOWN" :
                        phase == HospitalDoorTimeline.DoorPhase.Opening || phase == HospitalDoorTimeline.DoorPhase.Holding ? "DOOR OPENING  /  KEEP THE CUP LEVEL" :
                        phase == HospitalDoorTimeline.DoorPhase.Accelerating ? "MOVING AGAIN  /  BALANCE THE CUP" : "DOORWAY CLEAR";
                    string tip = phase == HospitalDoorTimeline.DoorPhase.Decelerating ? "The cup leans forward. S gently counters it." :
                        phase == HospitalDoorTimeline.DoorPhase.Accelerating ? "The cup leans back. W gently counters it." : "No extra button is needed to open the door.";
                    DrawCue(heading, tip, new Color(.08f, .28f, .32f, .94f));
                }
                else if (stage.ActiveEncounter != null)
                    DrawCue("CART CROSSING AHEAD", stage.RouteDistance < stage.ActiveEncounter.impactDistanceAlongRoute ? "Watch the crossing. Prepare to balance left or right." : "Recover your balance on the straight corridor.", new Color(.37f, .27f, .10f, .94f));
            }
            GUI.contentColor = ink; GUI.matrix = old;
        }
        void DrawCue(string heading, string detail, Color color)
        {
            Panel(new Rect(590, 818, 740, 93), color);
            GUI.Label(new Rect(613, 828, 695, 35), heading, titleStyle);
            GUI.Label(new Rect(613, 866, 695, 36), detail, smallStyle);
        }
        void DrawBalance()
        {
            Panel(new Rect(1470, 24, 424, 154), PanelColor);
            GUI.Label(new Rect(1488, 34, 390, 32), "CUP BALANCE", titleStyle);
            DrawBalanceBar(new Rect(1585, 81, 280, 14), CupTilt.x);
            DrawBalanceBar(new Rect(1585, 122, 280, 14), CupTilt.y);
            GUI.Label(new Rect(1488, 73, 95, 28), "Q / E", smallStyle);
            GUI.Label(new Rect(1488, 114, 95, 28), "W / S", smallStyle);
            GUI.Label(new Rect(1582, 146, 290, 26), "Keep both markers near the centre", smallStyle);
        }
        void DrawBalanceBar(Rect bar, float value)
        {
            Panel(bar, new Color(.24f, .37f, .39f));
            float safe = Mathf.Clamp01(safeTiltDegrees / 30f);
            Panel(new Rect(bar.center.x - bar.width * safe * .5f, bar.y, bar.width * safe, bar.height), new Color(.36f, .69f, .58f));
            float x = Mathf.Lerp(bar.x, bar.xMax, Mathf.InverseLerp(-30f, 30f, value));
            Panel(new Rect(x - 3f, bar.y - 4f, 6f, bar.height + 8f), Color.white);
        }
        void DrawStatus(string heading, string message, bool actions)
        {
            Panel(new Rect(475, 304, 970, 410), PanelColor);
            GUI.Label(new Rect(497, 327, 926, 51), heading, largeStyle);
            GUI.Label(new Rect(518, 397, 880, 215), message, bodyStyle);
            if (!actions) return;
            if (GUI.Button(new Rect(520, 641, 417, 48), failed || delivered ? "RETRY (R)" : "START / RESUME (Enter)", buttonStyle))
            { if (failed || delivered) Restart(); else stage.BeginRun(); }
            if (GUI.Button(new Rect(977, 641, 417, 48), "RESET TO START", buttonStyle)) stage.ResetRun();
        }
    }
}
