using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace CorridorHomeChoices
{
    [RequireComponent(typeof(CharacterController))]
    public class CorridorWalkthrough : MonoBehaviour
    {
        public CorridorStageProgress stage;
        public Transform view;
        [Range(.3f, 4f)] public float moveSpeed = 1.1f;
        [Range(.3f, 4f)] public float briskSpeed = 2f;
        public float turnSpeed = 75f, mouseSensitivity = .10f;
        CharacterController controller;
        float pitch, vertical;
        public bool IsMoving { get { return controller && new Vector2(controller.velocity.x, controller.velocity.z).sqrMagnitude > .02f; } }
        void Awake() { controller = GetComponent<CharacterController>(); }
        public void ResetPose(Vector3 position, Quaternion rotation)
        {
            if (!controller) controller = GetComponent<CharacterController>();
            controller.enabled = false;
            transform.SetPositionAndRotation(position, rotation);
            controller.enabled = true;
            pitch = vertical = 0f;
            if (view) view.localRotation = Quaternion.identity;
        }
        void Update()
        {
            if (stage && !stage.IsRunning) return;
            float x = 0f, z = 0f, turn = 0f;
            Vector2 mouse = Vector2.zero;
            bool brisk = false;
#if ENABLE_INPUT_SYSTEM
            var k = Keyboard.current; var m = Mouse.current;
            if (k != null)
            {
                x = (k.dKey.isPressed ? 1 : 0) - (k.aKey.isPressed ? 1 : 0);
                z = (k.wKey.isPressed ? 1 : 0) - (k.sKey.isPressed ? 1 : 0);
                turn = (k.eKey.isPressed || k.rightArrowKey.isPressed ? 1 : 0) - (k.qKey.isPressed || k.leftArrowKey.isPressed ? 1 : 0);
                brisk = k.leftShiftKey.isPressed;
            }
            if (m != null && m.rightButton.isPressed) mouse = m.delta.ReadValue();
#else
            x = (Input.GetKey(KeyCode.D) ? 1 : 0) - (Input.GetKey(KeyCode.A) ? 1 : 0);
            z = (Input.GetKey(KeyCode.W) ? 1 : 0) - (Input.GetKey(KeyCode.S) ? 1 : 0);
            turn = (Input.GetKey(KeyCode.E) || Input.GetKey(KeyCode.RightArrow) ? 1 : 0) - (Input.GetKey(KeyCode.Q) || Input.GetKey(KeyCode.LeftArrow) ? 1 : 0);
            brisk = Input.GetKey(KeyCode.LeftShift);
            if (Input.GetMouseButton(1)) mouse = new Vector2(Input.GetAxisRaw("Mouse X"), Input.GetAxisRaw("Mouse Y")) * 12f;
#endif
            transform.Rotate(0f, turn * turnSpeed * Time.deltaTime + mouse.x * mouseSensitivity, 0f);
            pitch = Mathf.Clamp(pitch - mouse.y * mouseSensitivity, -65f, 65f);
            if (view) view.localRotation = Quaternion.Euler(pitch, 0f, 0f);
            Vector3 direction = Vector3.ClampMagnitude(transform.right * x + transform.forward * z, 1f);
            if (controller.isGrounded && vertical < 0f) vertical = -2f;
            vertical += Physics.gravity.y * Time.deltaTime;
            controller.Move((direction * (brisk ? briskSpeed : moveSpeed) + Vector3.up * vertical) * Time.deltaTime);
        }
    }
}
