using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif
namespace CorridorHomeChoices
{
    // キーボードで試すための任意の部品。実際の IMU・カップ・水量とはつながっていない。
    public class CorridorDemoWater : MonoBehaviour
    {
        public CorridorContact contact;
        public CorridorRefill refill;
        public CorridorGoal goal;
        public CorridorWalkthrough movement;
        public CorridorStageProgress stage;
        public Vector3 startPosition;
        public Quaternion startRotation = Quaternion.identity;
        [Range(0f, 100f)] public float water = 100f;
        bool finished, failed, paused = true, refillNeedsRelease;
        float elapsed, refillHold;
        void OnEnable()
        {
            if (contact) contact.onSpill.AddListener(Spill);
            if (refill) refill.onRefilled.AddListener(AddWater);
            if (goal) goal.onReached.AddListener(Arrive);
        }
        void OnDisable()
        {
            if (contact) contact.onSpill.RemoveListener(Spill);
            if (refill) refill.onRefilled.RemoveListener(AddWater);
            if (goal) goal.onReached.RemoveListener(Arrive);
            if (stage) stage.SetRunning(false);
        }
        void Start() { ResetDemo(); }
        public void ResetDemo()
        {
            if (movement) movement.ResetPose(startPosition, startRotation);
            if (stage) stage.ResetStage();
            if (contact) contact.ResetCooldown();
            water = 100f; elapsed = refillHold = 0f;
            finished = failed = refillNeedsRelease = false;
            SetPaused(true);
        }
        void SetPaused(bool value) { paused = value; if (stage) stage.SetRunning(!value && !failed && !finished); }
        void Spill(float amount)
        {
            if (finished || failed || paused) return;
            water = Mathf.Max(0f, water - amount);
            if (water <= 0f) { failed = true; if (stage) stage.SetRunning(false); }
        }
        void AddWater(float amount) { if (!finished && !failed) water = Mathf.Min(100f, water + amount); }
        void Arrive() { if (!failed) { finished = true; if (stage) stage.SetRunning(false); } }
        void Update()
        {
            bool escape = false, restart = false, enter = false, held = false;
#if ENABLE_INPUT_SYSTEM
            var k = Keyboard.current;
            if (k != null) { escape = k.escapeKey.wasPressedThisFrame; restart = k.rKey.wasPressedThisFrame; enter = k.enterKey.wasPressedThisFrame; held = k.fKey.isPressed; }
#else
            escape = Input.GetKeyDown(KeyCode.Escape); restart = Input.GetKeyDown(KeyCode.R);
            enter = Input.GetKeyDown(KeyCode.Return); held = Input.GetKey(KeyCode.F);
#endif
            if (restart) { ResetDemo(); SetPaused(false); }
            if (escape && !finished && !failed) SetPaused(!paused);
            if (enter && paused && !finished && !failed) SetPaused(false);
            if (finished || failed || paused) { refillHold = 0f; return; }
            elapsed += Time.deltaTime;
            if (!held) refillNeedsRelease = false;
            bool canHold = refill && refill.HasUses && refill.InRange(transform) && water < 99.99f && (!movement || !movement.IsMoving);
            if (canHold && held && !refillNeedsRelease)
            {
                refillHold += Time.deltaTime;
                if (refillHold >= refill.holdSeconds && refill.TryRefill(transform))
                { refillHold = 0f; refillNeedsRelease = true; }
            }
            else refillHold = 0f;
        }
        void OnGUI()
        {
            GUI.Box(new Rect(16, 16, 440, 96), "CORRIDOR HOME / FIVE CHOICES");
            GUI.Label(new Rect(30, 42, 410, 24), "Water " + water.ToString("0") + "%    " + elapsed.ToString("0.0") + " s    Merges " + (stage ? stage.PassedSections : 0) + "/" + (stage ? stage.sectionCount : 5));
            GUI.Label(new Rect(30, 68, 410, 35), "WASD / Q,E turn / RMB look / Shift / F refill / Esc / R");
            if (refill && refill.InRange(transform) && !finished && !failed && !paused)
            {
                string hint = water >= 99.99f ? "Cup full: continue without refilling." : !refill.HasUses ? "Refill used: continue to the next room." : "Hold F while stopped: refill " + refillHold.ToString("0.0") + "/" + refill.holdSeconds.ToString("0.#") + " s";
                GUI.Box(new Rect(Screen.width * .5f - 200, Screen.height - 75, 400, 42), hint);
            }
            if (!paused && !finished && !failed) return;
            Rect panel = new Rect(Screen.width * .5f - 245, Screen.height * .5f - 100, 490, 200);
            GUI.Box(panel, finished ? "PRIVATE ROOM REACHED" : failed ? "THE CUP IS EMPTY" : "CORRIDOR HOME WALKTHROUGH");
            GUI.Label(new Rect(panel.x + 22, panel.y + 35, 446, 75), finished ? "Delivery complete. Water remaining: " + water.ToString("0") + "%" : failed ? "Retry and watch the moving obstacles before crossing." : "Five left / right choices, each merging ahead.\nChoice 3 right: optional rest lounge water dispenser.\nKeyboard stage demo; the real IMU is not connected.");
            if (GUI.Button(new Rect(panel.x + 22, panel.y + 133, 215, 40), finished || failed ? "RETRY" : "START / RESUME (Enter)"))
            { if (finished || failed) ResetDemo(); SetPaused(false); }
            if (GUI.Button(new Rect(panel.x + 253, panel.y + 133, 215, 40), "RESET TO START")) ResetDemo();
        }
    }
}
