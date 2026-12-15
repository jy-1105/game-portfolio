using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace CorridorHospital
{
    /// <summary>デモ用の任意の移動。環境プレハブはプレイヤーを必要とせず、生成もしない。</summary>
    public sealed class HospitalAutoWalker : MonoBehaviour
    {
        public HospitalStage stage;
        public Transform view;
        [Min(.1f)] public float moveSpeed = 1.1f;
        public float eyeHeight = 1.58f;
        [Min(1f)] public float turnResponse = 9f;
        void OnEnable() { if (stage) stage.onReset.AddListener(ResetPose); }
        void OnDisable() { if (stage) stage.onReset.RemoveListener(ResetPose); }
        void Start()
        {
            if (stage) stage.Initialize();
            if (view) view.localPosition = new Vector3(0f, eyeHeight, 0f);
            ResetPose();
        }
        public void ResetPose() { UpdatePose(true); }
        void Update()
        {
            if (!stage || !stage.IsReady) return;
            bool left = false, right = false;
#if ENABLE_INPUT_SYSTEM
            var keyboard = Keyboard.current;
            if (keyboard != null)
            {
                left = keyboard.aKey.wasPressedThisFrame || keyboard.leftArrowKey.wasPressedThisFrame;
                right = keyboard.dKey.wasPressedThisFrame || keyboard.rightArrowKey.wasPressedThisFrame;
            }
#else
            left = Input.GetKeyDown(KeyCode.A) || Input.GetKeyDown(KeyCode.LeftArrow);
            right = Input.GetKeyDown(KeyCode.D) || Input.GetKeyDown(KeyCode.RightArrow);
#endif
            if (left != right) { if (left) stage.SelectLeft(); else stage.SelectRight(); }
            bool wasRunning = stage.IsRunning;
            stage.Tick(Time.deltaTime, moveSpeed);
            UpdatePose(wasRunning && stage.IsFinished);
        }
        void UpdatePose(bool immediate)
        {
            if (!stage || !stage.IsReady) return;
            if (!immediate && !stage.IsRunning) return;
            Vector3 forward;
            Vector3 local = stage.SampleLocalPosition(out forward);
            transform.position = stage.transform.TransformPoint(local);
            Quaternion rotation = Quaternion.LookRotation(stage.transform.TransformDirection(forward), stage.transform.up);
            transform.rotation = immediate ? rotation : Quaternion.Slerp(transform.rotation, rotation, 1f - Mathf.Exp(-turnResponse * Mathf.Min(Time.deltaTime, .1f)));
        }
    }
}
