using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace CupStageSample
{
    /// <summary>
    /// 配置を確認するための単独のデモ。IMU や製品のゲームの代わりではない。
    /// シーン移動・全体の時間の変更・外部パッケージへの依存はない。
    /// </summary>
    [RequireComponent(typeof(CharacterController))]
    [DisallowMultipleComponent]
    public sealed class CupStageWalker : MonoBehaviour
    {
        public Camera viewCamera;
        public Transform cupVisual;
        public Vector3 spawnPosition;
        public float spawnYaw;
        public Vector3 goalPosition;
        public Vector3 goalSize = new Vector3(1.3f, 2f, 1.3f);
        public float goalHoldSeconds = 2f;
        public Vector3 refillPosition;
        public string refillLabel = "Water refill";
        public int refillUses = 1;
        public float refillPercent = 30f;
        [Min(0.1f)] public float refillHoldSeconds = 2f;
        [Min(0.1f)] public float refillInteractionRadius = 0.9f;
        public StageCheckpointData[] checkpoints;
        [Min(0.1f)] public float walkSpeed = 1.1f;
        [Min(0.1f)] public float briskSpeed = 2f;
        [Min(0f)] public float contactSpillPercent = 8f;
        public bool IsRunning { get { return running && !complete && !failed; } }

        private CharacterController controller;
        private bool running;
        private bool complete;
        private bool failed;
        private int refillsUsed;
        private int nextCheckpoint;
        private float refillHold;
        private bool refillNeedsRelease;
        private float water = 100f;
        private float elapsed;
        private float pitch;
        private float verticalVelocity;
        private float goalHold;
        private float roll;
        private float cupPitch;
        private float impactRoll;
        private float contactCooldown;
        private Vector2 smoothMove;
        private string feedback = "Choose left or right at each fork, then continue toward the private room.";
        private GUIStyle titleStyle, normalStyle, smallStyle;

        private void Awake() { controller = GetComponent<CharacterController>(); }
        private void Start() { ResetDemo(); }
        private void OnDisable() { ReleaseCursor(); }

        public void ResetDemo()
        {
            if (controller == null) controller = GetComponent<CharacterController>();
            controller.enabled = false;
            transform.position = spawnPosition;
            transform.rotation = Quaternion.Euler(0f, spawnYaw, 0f);
            controller.enabled = true;
            water = 100f;
            elapsed = goalHold = roll = pitch = cupPitch = impactRoll = verticalVelocity = 0f;
            contactCooldown = 0f;
            smoothMove = Vector2.zero;
            complete = failed = running = false;
            refillsUsed = 0;
            nextCheckpoint = 0;
            refillHold = 0f;
            refillNeedsRelease = false;
            if (viewCamera != null) viewCamera.transform.localRotation = Quaternion.identity;
            if (cupVisual != null) cupVisual.localRotation = Quaternion.identity;
            foreach (SampleChildCrossing child in FindObjectsOfType<SampleChildCrossing>())
                if (child.demo == this) child.ResetCycle();
            foreach (SampleMovingHazard hazard in FindObjectsOfType<SampleMovingHazard>())
                if (hazard.demo == this) hazard.ResetCycle();
            feedback = "Choose left or right at each fork, then continue toward the private room.";
            ReleaseCursor();
        }

        private void Begin()
        {
            running = true;
            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
        }

        private static void ReleaseCursor()
        {
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
        }

        private void Update()
        {
            if (EscapePressed()) { running = false; ReleaseCursor(); }
            if (!running && !complete && !failed && EnterPressed()) Begin();
            if (ResetPressed()) { ResetDemo(); Begin(); }
            if (!IsRunning) return;

            float dt = Time.deltaTime;
            elapsed += dt;
            contactCooldown = Mathf.Max(0f, contactCooldown - dt);
            Vector2 look = LookInput();
            transform.Rotate(0f, look.x * 0.09f + ArrowLook() * 70f * dt, 0f);
            pitch = Mathf.Clamp(pitch - look.y * 0.09f, -55f, 60f);
            if (viewCamera != null) viewCamera.transform.localRotation = Quaternion.Euler(pitch, 0f, 0f);

            Vector2 move = MoveInput();
            if (move.sqrMagnitude > 1f) move.Normalize();
            float speed = BriskHeld() ? briskSpeed : walkSpeed;
            Vector2 oldMove = smoothMove;
            smoothMove = Vector2.MoveTowards(smoothMove, move * speed, 4f * dt);
            Vector2 acceleration = dt > 0.0001f ? (smoothMove - oldMove) / dt : Vector2.zero;

            if (controller.isGrounded && verticalVelocity < 0f) verticalVelocity = -2f;
            verticalVelocity += Physics.gravity.y * dt;
            Vector3 velocity = transform.right * smoothMove.x + transform.forward * smoothMove.y;
            velocity.y = verticalVelocity;
            controller.Move(velocity * dt);

            impactRoll = Mathf.MoveTowards(impactRoll, 0f, 35f * dt);
            float targetRoll = CupInput() * 22f - acceleration.x * 2f + impactRoll;
            float targetPitch = acceleration.y * 2f;
            float smoothing = 1f - Mathf.Exp(-10f * dt);
            roll = Mathf.Lerp(roll, targetRoll, smoothing);
            cupPitch = Mathf.Lerp(cupPitch, targetPitch, smoothing);
            if (cupVisual != null) cupVisual.localRotation = Quaternion.Euler(cupPitch, 0f, -roll);
            float tilt = Mathf.Sqrt(roll * roll + cupPitch * cupPitch);
            float spill = Mathf.Max(0f, tilt - 14f) * 0.65f * dt;
            water = Mathf.Max(0f, water - spill);
            if (spill > 0.001f) feedback = "Water is spilling. Ease the cup back toward level.";
            else if (contactCooldown <= 0f) feedback = "Every left / right choice merges ahead. Keep moving toward the next section.";

            Vector3 toRefill = transform.position - refillPosition;
            toRefill.y = 0f;
            bool nearRefill = toRefill.sqrMagnitude < refillInteractionRadius * refillInteractionRadius;
            bool refillHeld = RefillHeld();
            if (!refillHeld) refillNeedsRelease = false;
            bool hasRefill = refillUses < 0 || refillsUsed < refillUses;
            bool still = smoothMove.sqrMagnitude < 0.04f;
            if (nearRefill && hasRefill && water < 99.99f)
            {
                feedback = refillLabel + ": stop and hold F (" + refillHold.ToString("0.0") + "/" + refillHoldSeconds.ToString("0.#") + " s).";
                if (refillHeld && !refillNeedsRelease && still) refillHold += dt;
                else refillHold = 0f;
                if (refillHold >= refillHoldSeconds)
                {
                    water = Mathf.Min(100f, water + refillPercent);
                    refillsUsed++;
                    refillHold = 0f;
                    refillNeedsRelease = true;
                    feedback = "Refilled. Continue forward to rejoin the route.";
                }
            }
            else
            {
                refillHold = 0f;
                if (nearRefill) feedback = !hasRefill ? "The refill has been used. Continue toward the next merge." : "The cup is full. You can continue without refilling.";
            }
            if (water <= 0f)
            {
                failed = true;
                running = false;
                ReleaseCursor();
                return;
            }

            if (checkpoints != null && nextCheckpoint < checkpoints.Length)
            {
                StageCheckpointData checkpoint = checkpoints[nextCheckpoint];
                if (InsideXZ(StageVectors.Read(checkpoint.position), StageVectors.Read(checkpoint.size)))
                {
                    nextCheckpoint++;
                    feedback = "Section merged: " + nextCheckpoint + "/" + checkpoints.Length + ". Continue to the next left / right choice.";
                }
            }
            bool allSections = checkpoints == null || nextCheckpoint >= checkpoints.Length;
            bool atGoal = Mathf.Abs(transform.position.x - goalPosition.x) <= goalSize.x * 0.5f
                && Mathf.Abs(transform.position.z - goalPosition.z) <= goalSize.z * 0.5f;
            bool settled = controller.velocity.sqrMagnitude < 0.12f && tilt < 8f;
            goalHold = atGoal && settled && allSections ? goalHold + dt : 0f;
            if (atGoal) feedback = allSections
                ? "At the destination: stop and hold the cup level for " + goalHoldSeconds.ToString("0.#") + " seconds."
                : "Follow the marked route through section " + (nextCheckpoint + 1) + " before finishing.";
            if (goalHold >= goalHoldSeconds)
            {
                complete = true;
                running = false;
                ReleaseCursor();
            }
        }

        private bool InsideXZ(Vector3 position, Vector3 size)
        {
            return Mathf.Abs(transform.position.x - position.x) <= size.x * 0.5f
                && Mathf.Abs(transform.position.z - position.z) <= size.z * 0.5f;
        }

        private void OnControllerColliderHit(ControllerColliderHit hit)
        {
            if (!IsRunning || contactCooldown > 0f || Mathf.Abs(hit.normal.y) > 0.6f) return;
            if (hit.collider.GetComponentInParent<SampleChildCrossing>() == null
                && hit.collider.GetComponentInParent<SampleMovingHazard>() == null) return;
            contactCooldown = 1f;
            water = Mathf.Max(0f, water - contactSpillPercent);
            impactRoll = Vector3.Dot(hit.normal, transform.right) < 0f ? -22f : 22f;
            feedback = "Contact with a moving obstacle. Watch its signal and use a waiting bay.";
        }

        private void OnGUI()
        {
            if (titleStyle == null)
            {
                titleStyle = new GUIStyle(GUI.skin.label) { fontSize = 23, fontStyle = FontStyle.Bold, wordWrap = true };
                normalStyle = new GUIStyle(GUI.skin.label) { fontSize = 15, wordWrap = true };
                smallStyle = new GUIStyle(GUI.skin.label) { fontSize = 12, wordWrap = true };
            }
            float scale = Mathf.Min(Screen.width / 1100f, Screen.height / 700f);
            scale = Mathf.Max(0.55f, scale);
            Matrix4x4 oldMatrix = GUI.matrix;
            GUI.matrix = Matrix4x4.TRS(Vector3.zero, Quaternion.identity, new Vector3(scale, scale, 1f));
            float width = Screen.width / scale, height = Screen.height / scale;
            GUI.Box(new Rect(20, 20, 510, 162), GUIContent.none);
            GUI.Label(new Rect(36, 29, 420, 31), "ONE CAREFUL STEP / FIVE CHOICES", normalStyle);
            GUI.Label(new Rect(36, 57, 420, 35), "WATER " + Mathf.CeilToInt(water) + "%     " + elapsed.ToString("0.0") + " s", titleStyle);
            GUI.Label(new Rect(36, 94, 480, 22), "1 unit = 1 m  /  eye 1.58 m  /  refill " + refillsUsed + "/" + (refillUses < 0 ? "unlimited" : refillUses.ToString()), smallStyle);
            int sectionCount = checkpoints == null ? 0 : checkpoints.Length;
            string nextSection = nextCheckpoint < sectionCount ? checkpoints[nextCheckpoint].label : "Destination";
            GUI.Label(new Rect(36, 120, 480, 26), "SECTIONS " + nextCheckpoint + "/" + sectionCount + "   NEXT: " + nextSection, smallStyle);
            GUI.Label(new Rect(36, 146, 480, 26), "Five left / right choices. Each pair merges before the next section.", smallStyle);
            GUI.Box(new Rect(20, height - 88, width - 40, 68), GUIContent.none);
            GUI.Label(new Rect(36, height - 80, width - 72, 27), feedback, normalStyle);
            GUI.Label(new Rect(36, height - 53, width - 72, 30), "WASD move  |  Mouse / Left & Right arrows look  |  Q/E cup tilt  |  Hold F refill  |  Shift brisk walk  |  Esc pause  |  R restart", smallStyle);

            if (!running)
            {
                Rect panel = new Rect((width - 610) * 0.5f, (height - 300) * 0.5f, 610, 300);
                GUI.Box(panel, GUIContent.none);
                GUI.Label(new Rect(panel.x + 26, panel.y + 20, 558, 50), complete ? "DELIVERY COMPLETE" : failed ? "THE CUP IS EMPTY" : "A walk through the new stage", titleStyle);
                string body = complete
                    ? "Water remaining: " + Mathf.CeilToInt(water) + "%\nTime: " + elapsed.ToString("0.0") + " s\nTry the other route and compare clearance and waiting time."
                    : failed ? "Try again with gentler movement. At choice 3, the right route enters a rest lounge with a water dispenser.\n\nThis is a keyboard layout prototype; the existing game's IMU and balance rules are not connected."
                    : "Common kitchen -> five left / right choices -> private room. Both routes rejoin after every choice.\n\nChoice 3: left bypass, or right rest lounge with optional water refill. Cup response is illustrative; the existing IMU is not connected.";
                GUI.Label(new Rect(panel.x + 26, panel.y + 78, 558, 135), body, normalStyle);
                if (GUI.Button(new Rect(panel.x + 26, panel.y + 232, 265, 42), complete || failed ? "TRY AGAIN" : "WALK / RESUME (Enter)"))
                {
                    if (complete || failed) ResetDemo();
                    Begin();
                }
                if (GUI.Button(new Rect(panel.x + 310, panel.y + 232, 274, 42), "RESET TO START")) ResetDemo();
            }
            GUI.matrix = oldMatrix;
        }

#if ENABLE_INPUT_SYSTEM
        private static Vector2 MoveInput()
        {
            Keyboard k = Keyboard.current;
            if (k == null) return Vector2.zero;
            return new Vector2((k.dKey.isPressed ? 1f : 0f) - (k.aKey.isPressed ? 1f : 0f),
                (k.wKey.isPressed ? 1f : 0f) - (k.sKey.isPressed ? 1f : 0f));
        }
        private static Vector2 LookInput() { return Mouse.current != null ? Mouse.current.delta.ReadValue() : Vector2.zero; }
        private static float ArrowLook() { return Keyboard.current == null ? 0f : (Keyboard.current.rightArrowKey.isPressed ? 1f : 0f) - (Keyboard.current.leftArrowKey.isPressed ? 1f : 0f); }
        private static float CupInput() { return Keyboard.current == null ? 0f : (Keyboard.current.eKey.isPressed ? 1f : 0f) - (Keyboard.current.qKey.isPressed ? 1f : 0f); }
        private static bool BriskHeld() { return Keyboard.current != null && Keyboard.current.leftShiftKey.isPressed; }
        private static bool EscapePressed() { return Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame; }
        private static bool EnterPressed() { return Keyboard.current != null && Keyboard.current.enterKey.wasPressedThisFrame; }
        private static bool ResetPressed() { return Keyboard.current != null && Keyboard.current.rKey.wasPressedThisFrame; }
        private static bool RefillHeld() { return Keyboard.current != null && Keyboard.current.fKey.isPressed; }
#else
        private static Vector2 MoveInput() { return new Vector2((Input.GetKey(KeyCode.D) ? 1f : 0f) - (Input.GetKey(KeyCode.A) ? 1f : 0f), (Input.GetKey(KeyCode.W) ? 1f : 0f) - (Input.GetKey(KeyCode.S) ? 1f : 0f)); }
        private static Vector2 LookInput() { return new Vector2(Input.GetAxisRaw("Mouse X"), Input.GetAxisRaw("Mouse Y")) * 12f; }
        private static float ArrowLook() { return (Input.GetKey(KeyCode.RightArrow) ? 1f : 0f) - (Input.GetKey(KeyCode.LeftArrow) ? 1f : 0f); }
        private static float CupInput() { return (Input.GetKey(KeyCode.E) ? 1f : 0f) - (Input.GetKey(KeyCode.Q) ? 1f : 0f); }
        private static bool BriskHeld() { return Input.GetKey(KeyCode.LeftShift); }
        private static bool EscapePressed() { return Input.GetKeyDown(KeyCode.Escape); }
        private static bool EnterPressed() { return Input.GetKeyDown(KeyCode.Return); }
        private static bool ResetPressed() { return Input.GetKeyDown(KeyCode.R); }
        private static bool RefillHeld() { return Input.GetKey(KeyCode.F); }
#endif
    }
}
