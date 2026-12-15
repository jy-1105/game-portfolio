using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace CorridorHomeMap2
{
    /// <summary>
    /// キーボードだけで新しいマップを試すデモ。製品の IMU・水量・スコアのスクリプトとは分けてあり、それらを探したり変えたりしない。
    /// Q/E で符号付きの傾きの衝撃を打ち消す。しきい値を超えて傾いたときだけ水が減る。
    /// </summary>
    public sealed class Map2DemoHUD : MonoBehaviour
    {
        public Map2Stage stage;
        public Map2AutoWalker walker;
        public Transform cupPivot;
        [Range(0f, 100f)] public float water = 100f;
        public float safeTiltDegrees = 7f;
        public float inputTiltDegrees = 22f;
        public float disturbanceDegrees = 26f;
        public float spillRatePerDegree = 1.5f;
        public bool showHUD = true;
        public float TotalSpilled { get; private set; }
        public float TotalRefilled { get; private set; }
        public float CupTilt { get; private set; }
        bool failed, delivered;
        float inputAxis, handTilt, disturbance;
        Quaternion cupRest = Quaternion.identity;
        GUIStyle titleStyle, bodyStyle, smallStyle, largeStyle, buttonStyle;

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
        void Start() { if (cupPivot) cupRest = cupPivot.localRotation; ResetDemoState(); }
        void ResetDemoState()
        {
            water = 100f; handTilt = disturbance = CupTilt = TotalSpilled = TotalRefilled = 0f;
            inputAxis = 0f; failed = delivered = false;
            if (cupPivot) cupPivot.localRotation = cupRest;
        }
        void ApplyDisturbance(float signedStrength)
        {
            if (failed || delivered) return;
            disturbance += Mathf.Clamp(signedStrength, -1f, 1f) * disturbanceDegrees;
        }
        void Refill(float amount)
        {
            float added = Mathf.Min(Mathf.Max(0f, amount), 100f - water);
            water += added; TotalRefilled += added;
        }
        void Arrive() { delivered = !failed && water > 0f; }
        public void Restart()
        {
            if (!stage) return;
            stage.ResetRun(); stage.BeginRun();
        }
        void Update()
        {
            if (!stage) return;
            bool escape = false, restart = false, enter = false;
            inputAxis = 0f;
#if ENABLE_INPUT_SYSTEM
            var k = Keyboard.current;
            if (k != null)
            {
                escape = k.escapeKey.wasPressedThisFrame; restart = k.rKey.wasPressedThisFrame;
                enter = k.enterKey.wasPressedThisFrame;
                inputAxis = (k.eKey.isPressed ? 1f : 0f) - (k.qKey.isPressed ? 1f : 0f);
            }
#else
            escape = Input.GetKeyDown(KeyCode.Escape); restart = Input.GetKeyDown(KeyCode.R);
            enter = Input.GetKeyDown(KeyCode.Return);
            inputAxis = (Input.GetKey(KeyCode.E) ? 1f : 0f) - (Input.GetKey(KeyCode.Q) ? 1f : 0f);
#endif
            if (restart) { Restart(); return; }
            if (escape && stage.HasStarted && !failed && !delivered) stage.SetPaused(!stage.IsPaused);
            if (enter && !failed && !delivered) stage.BeginRun();
        }
        void LateUpdate()
        {
            if (!stage || !stage.IsRunning || failed || delivered) return;
            if (stage.LastTickFrame != Time.frameCount) return;
            float dt = stage.LastTickSeconds;
            float previousTilt = CupTilt;
            handTilt = Mathf.Lerp(handTilt, inputAxis * inputTiltDegrees, 1f - Mathf.Exp(-10f * dt));
            disturbance *= Mathf.Exp(-dt / 1.45f);
            CupTilt = handTilt + disturbance;
            float before = Mathf.Max(0f, Mathf.Abs(previousTilt) - safeTiltDegrees);
            float after = Mathf.Max(0f, Mathf.Abs(CupTilt) - safeTiltDegrees);
            float loss = Mathf.Min(water, (before + after) * .5f * spillRatePerDegree * dt);
            water -= loss; TotalSpilled += loss;
            if (cupPivot) cupPivot.localRotation = cupRest * Quaternion.Euler(0f, 0f, -CupTilt);
            if (water <= .0001f) { water = 0f; failed = true; stage.StopRun(); }
        }
        void BuildStyles()
        {
            if (titleStyle != null) return;
            titleStyle = new GUIStyle(GUI.skin.label) { fontSize = 27, fontStyle = FontStyle.Bold, wordWrap = true };
            bodyStyle = new GUIStyle(GUI.skin.label) { fontSize = 22, wordWrap = true };
            smallStyle = new GUIStyle(GUI.skin.label) { fontSize = 18, wordWrap = true };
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
            BuildStyles();
            Matrix4x4 old = GUI.matrix;
            float scale = Mathf.Min(Screen.width / 1920f, Screen.height / 1080f);
            GUI.matrix = Matrix4x4.TRS(new Vector3((Screen.width - 1920f * scale) * .5f, (Screen.height - 1080f * scale) * .5f), Quaternion.identity, Vector3.one * scale);
            Color ink = GUI.contentColor; GUI.contentColor = new Color(.97f, .95f, .88f);
            Panel(new Rect(26, 24, 425, 139), new Color(.12f, .10f, .085f, .88f));
            GUI.Label(new Rect(44, 34, 390, 37), "MAP 02  /  A STEADIER WAY", titleStyle);
            GUI.Label(new Rect(44, 78, 390, 32), "Water " + water.ToString("0") + "%   |   " + stage.ElapsedSeconds.ToString("0.0") + " s", bodyStyle);
            GUI.Label(new Rect(44, 117, 390, 30), "Rooms cleared " + stage.CompletedChoices + " / 4", smallStyle);
            Panel(new Rect(26, 997, 1868, 58), new Color(.12f, .10f, .085f, .84f));
            GUI.Label(new Rect(47, 1008, 1825, 32), "AUTO WALK   |   A / D or arrows: choose a room   |   Q / E: balance the demo cup   |   Esc: pause   |   R: retry", bodyStyle);
            DrawCupMeter();
            if (!stage.IsReady)
            {
                DrawStatus("MAP DATA NOT READY", stage.Error ?? "Assign the Map 2 gameplay JSON and rebuild this demo.", false);
            }
            else if (failed || delivered)
            {
                DrawStatus(delivered ? "WATER DELIVERED" : "THE CUP IS EMPTY",
                    "Water remaining: " + water.ToString("0.0") + "%    Time: " + stage.ElapsedSeconds.ToString("0.0") + " s\n" +
                    "Spilled: " + TotalSpilled.ToString("0.0") + "%    Refilled: " + TotalRefilled.ToString("0.0") + "%\n" +
                    "Try another route and compare its length and hazards.", true);
            }
            else if (!stage.HasStarted || stage.IsPaused)
            {
                DrawStatus(stage.HasStarted ? "PAUSED" : "MAP 02  /  KEYBOARD PREVIEW",
                    "Carry water through four pairs of rooms.\nShort routes bring stronger interruptions; longer routes give more recovery.\nChoosing the lounge at choice 3 includes a 2-second refill stop.\nThis preview uses Q / E instead of the physical cup device.", true);
            }
            else
            {
                var choice = stage.PreviewChoice;
                if (choice != null)
                {
                    Panel(new Rect(465, 28, 990, 155), new Color(.12f, .10f, .085f, .92f));
                    GUI.Label(new Rect(487, 39, 950, 32), "NEXT ROOM  /  choose before the doorway", titleStyle);
                    string side = stage.PreviewSide;
                    if (GUI.Button(new Rect(487, 80, 466, 56), (side == "left" ? "[SELECTED] " : "") + "A  " + choice.leftLabel, buttonStyle)) stage.SelectLeft();
                    if (GUI.Button(new Rect(967, 80, 466, 56), (side == "right" ? "[SELECTED] " : "") + "D  " + choice.rightLabel, buttonStyle)) stage.SelectRight();
                    GUI.Label(new Rect(488, 142, 945, 28), "No input: " + choice.safeSide.ToUpperInvariant() + " route. You can change your choice until the fork.", smallStyle);
                }
                if (stage.RefillRemaining > 0f)
                {
                    Panel(new Rect(650, 760, 620, 92), new Color(.08f, .27f, .31f, .93f));
                    GUI.Label(new Rect(672, 771, 580, 70), "REFILLING  " + stage.RefillRemaining.ToString("0.0") + " s\nWalking resumes automatically.", bodyStyle);
                }
                else
                {
                    var encounter = stage.ActiveEncounter;
                    if (encounter != null)
                    {
                        string name = encounter.kind == "child" ? "FOOTSTEPS AHEAD" : encounter.kind == "vacuum" ? "VACUUM CROSSING" : "BOOKS UNDERFOOT";
                        bool warning = stage.RouteDistance < encounter.impactDistanceAlongRoute;
                        Panel(new Rect(650, 760, 620, 88), new Color(.37f, .23f, .08f, .90f));
                        GUI.Label(new Rect(672, 771, 580, 65), name + "\n" + (warning ? "Get ready to keep the cup level." : "Recover your balance."), bodyStyle);
                    }
                }
            }
            GUI.contentColor = ink; GUI.matrix = old;
        }
        void DrawCupMeter()
        {
            Panel(new Rect(1535, 24, 359, 139), new Color(.12f, .10f, .085f, .88f));
            GUI.Label(new Rect(1552, 35, 325, 32), "CUP BALANCE  " + CupTilt.ToString("+0.0;-0.0;0.0") + "°", bodyStyle);
            Rect bar = new Rect(1560, 84, 302, 21);
            Panel(bar, new Color(.37f, .28f, .20f));
            float safe = Mathf.Clamp01(safeTiltDegrees / 30f);
            Panel(new Rect(bar.center.x - bar.width * safe * .5f, bar.y, bar.width * safe, bar.height), new Color(.35f, .62f, .58f));
            float x = Mathf.Lerp(bar.x, bar.xMax, Mathf.InverseLerp(-30f, 30f, CupTilt));
            Panel(new Rect(x - 3, bar.y - 5, 6, bar.height + 10), Color.white);
            GUI.Label(new Rect(1552, 116, 325, 27), "Q = tilt left     E = tilt right", smallStyle);
        }
        void DrawStatus(string heading, string message, bool actions)
        {
            Panel(new Rect(505, 330, 910, 360), new Color(.12f, .10f, .085f, .96f));
            GUI.Label(new Rect(527, 350, 866, 50), heading, largeStyle);
            GUI.Label(new Rect(545, 416, 830, 170), message, bodyStyle);
            if (!actions) return;
            if (GUI.Button(new Rect(550, 616, 392, 47), failed || delivered ? "RETRY (R)" : "START / RESUME (Enter)", buttonStyle))
            { if (failed || delivered) Restart(); else stage.BeginRun(); }
            if (GUI.Button(new Rect(978, 616, 392, 47), "RESET TO START", buttonStyle)) stage.ResetRun();
        }
    }
}
