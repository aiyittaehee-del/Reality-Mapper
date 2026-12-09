using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace RealityMapper.Mapper
{
    /// <summary>
    /// Simple viewer camera for inspecting the reconstructed Low Poly room.
    /// Hold Right Mouse Button to rotate, WASD to move, Scroll wheel to zoom.
    /// </summary>
    public class SimpleOrbitCamera : MonoBehaviour
    {
        [SerializeField] private float moveSpeed = 4.5f;
        [SerializeField] private float lookSensitivity = 0.25f;
        [SerializeField] private float zoomSpeed = 2.0f;

        private float yaw;
        private float pitch;

        private void Start()
        {
            Vector3 euler = transform.eulerAngles;
            yaw = euler.y;
            pitch = euler.x;
        }

        private void Update()
        {
            HandleLook();
            HandleMove();
        }

        private void HandleLook()
        {
            bool rightHeld = false;
            Vector2 delta = Vector2.zero;
            float scroll = 0f;

#if ENABLE_INPUT_SYSTEM
            if (Mouse.current != null)
            {
                rightHeld = Mouse.current.rightButton.isPressed;
                delta = Mouse.current.delta.ReadValue();
                scroll = Mouse.current.scroll.ReadValue().y * 0.01f;
            }
#else
            rightHeld = Input.GetMouseButton(1);
            delta = new Vector2(Input.GetAxis("Mouse X"), Input.GetAxis("Mouse Y")) * 10f;
            scroll = Input.mouseScrollDelta.y;
#endif

            if (rightHeld)
            {
                yaw += delta.x * lookSensitivity;
                pitch = Mathf.Clamp(pitch - delta.y * lookSensitivity, -80f, 80f);
                transform.rotation = Quaternion.Euler(pitch, yaw, 0f);
            }

            if (Mathf.Abs(scroll) > 0.01f)
            {
                transform.position += transform.forward * (scroll * zoomSpeed);
            }
        }

        private void HandleMove()
        {
            Vector3 input = Vector3.zero;
#if ENABLE_INPUT_SYSTEM
            if (Keyboard.current != null)
            {
                if (Keyboard.current.wKey.isPressed) input.z += 1f;
                if (Keyboard.current.sKey.isPressed) input.z -= 1f;
                if (Keyboard.current.dKey.isPressed) input.x += 1f;
                if (Keyboard.current.aKey.isPressed) input.x -= 1f;
                if (Keyboard.current.eKey.isPressed) input.y += 1f;
                if (Keyboard.current.qKey.isPressed) input.y -= 1f;
            }
#else
            if (Input.GetKey(KeyCode.W)) input.z += 1f;
            if (Input.GetKey(KeyCode.S)) input.z -= 1f;
            if (Input.GetKey(KeyCode.D)) input.x += 1f;
            if (Input.GetKey(KeyCode.A)) input.x -= 1f;
            if (Input.GetKey(KeyCode.E)) input.y += 1f;
            if (Input.GetKey(KeyCode.Q)) input.y -= 1f;
#endif
            if (input.sqrMagnitude > 0.01f)
            {
                Vector3 dir = transform.TransformDirection(input.normalized);
                transform.position += dir * (moveSpeed * Time.deltaTime);
            }
        }
    }
}
