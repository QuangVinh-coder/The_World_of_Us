using UnityEngine;
using UnityEngine.InputSystem;

namespace GameProject3D.Runtime
{
    public sealed class ShoulderMovement
    {
        private readonly CharacterController controller;
        private readonly Transform body;
        private readonly Transform camera;
        private readonly InputActionMap controls;
        private float yaw;
        private float pitch = 14;
        private float verticalSpeed;
        private float distance;

        public ShoulderMovement(CharacterController controller, Transform camera, InputActionMap controls)
        {
            this.controller = controller;
            this.camera = camera;
            this.controls = controls;
            body = controller.transform.GetChild(0);
            Follow(0);
        }

        public void Move(float seconds)
        {
            InputAction look = controls["Look"];
            // Pointer deltas already describe one frame. Sticks give a rate.
            // Holding the right button leaves the pointer available for the HUD.
            bool pointer = look.activeControl?.device is Pointer;
            if (!pointer || (Mouse.current != null && Mouse.current.rightButton.isPressed))
            {
                Vector2 orbit = look.ReadValue<Vector2>() * (pointer ? 0.14f : 150f * seconds);
                yaw += orbit.x;
                // Keep the horizon reachable without flipping the view upside down.
                pitch = Mathf.Clamp(pitch - orbit.y, -28, 65);
            }

            Transform resident = controller.transform;
            resident.rotation = Quaternion.Euler(0, yaw, 0);
            bool crouch = controls["Crouch"].IsPressed();
            float height = crouch ? 1.2f : 1.8f;
            if (controller.height != height)
            {
                controller.height = height;
                controller.center = Vector3.up * (height / 2);
                body.localPosition = controller.center;
                body.localScale = new Vector3(0.72f, height / 2, 0.72f);
            }

            Vector2 input = Vector2.ClampMagnitude(controls["Move"].ReadValue<Vector2>(), 1);
            // Walking crosses one station gap in a second. Sprint doubles
            // crouch clearance speed without increasing diagonal speed.
            float speed = crouch ? 2 : controls["Sprint"].IsPressed() ? 6 : 3.5f;
            Vector3 velocity = resident.rotation * new Vector3(input.x, 0, input.y) * speed;
            // A small downward speed keeps ground contact on consecutive frames.
            // A 7 m/s launch against 20 m/s squared clears the low bench.
            if (controller.isGrounded)
                verticalSpeed = controls["Jump"].WasPressedThisFrame() && !crouch ? 7 : -2;
            verticalSpeed -= 20 * seconds;
            velocity.y = verticalSpeed;
            controller.Move(velocity * seconds);
            Follow(seconds);
        }

        private void Follow(float seconds)
        {
            Quaternion rotation = Quaternion.Euler(pitch, yaw, 0);
            Vector3 origin = controller.transform.position + Vector3.up * (controller.height - 0.25f);
            // Cast the complete shoulder offset, including the sideways part.
            // Snap inward to avoid clipping, then ease back over several frames.
            Vector3 offset = rotation * new Vector3(0.75f, 0.35f, -3.8f);
            float available = offset.magnitude;
            if (Physics.SphereCast(origin, 0.2f, offset.normalized, out RaycastHit contact, available,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                available = contact.distance;
            distance = seconds == 0 ? available : Mathf.Min(available, Mathf.Lerp(distance, available, 9 * seconds));
            camera.SetPositionAndRotation(origin + offset.normalized * distance, rotation);
        }
    }
}
