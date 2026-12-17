using UnityEngine;

namespace VerticalSlice
{
    // Keep a component shell on headless builds so serialized client scenes
    // cannot turn into missing script references on a dedicated server.
    [DisallowMultipleComponent]
    public sealed class CharacterHairSpringBoneController : MonoBehaviour
    {
#if !UNITY_SERVER
        // The approved rig has twelve isolated secondary joints. The short front
        // strands have less travel so they stay out of the eye overlay.
        private const int StrandCount = 12;
        private const float FrontLimitDegrees = 3.4f;
        private const float BackLimitDegrees = 5.5f;

        // This spring settles in a fraction of a second. Near-critical damping
        // avoids repeated crossings of the face after a sharp turn.
        private const float Stiffness = 115f;
        private const float Damping = 19f;
        private readonly Transform[] strands = new Transform[StrandCount];
        private readonly Quaternion[] rest = new Quaternion[StrandCount];
        private readonly float[] limits = new float[StrandCount];
        private readonly Vector2[] angles = new Vector2[StrandCount];
        private readonly Vector2[] velocities = new Vector2[StrandCount];

        private Transform head;
        private Quaternion previousHead;
        private float phase;
        public int BoundCount { get; private set; }
        public float MaximumAngle { get; private set; }

        public void Bind()
        {
            if (BoundCount == StrandCount)
                return;

            Transform[] hierarchy = GetComponentsInChildren<Transform>(true);
            head = System.Array.Find(hierarchy, item => item.name == "Head");
            if (!head)
                throw new System.InvalidOperationException("Resident Head joint is missing.");

            int found = 0;
            foreach (Transform bone in hierarchy)
            {
                bool front = bone.name.StartsWith("Hair_Front_", System.StringComparison.Ordinal);
                bool back = bone.name.StartsWith("Hair_Back_", System.StringComparison.Ordinal);
                if ((!front && !back) || !bone.IsChildOf(head))
                    continue;
                if (found == StrandCount)
                    throw new System.InvalidOperationException("Unexpected secondary hair joint.");
                strands[found] = bone;
                rest[found] = bone.localRotation;
                limits[found] = front ? FrontLimitDegrees : BackLimitDegrees;
                found++;
            }
            if (found != StrandCount)
                throw new System.InvalidOperationException($"Expected twelve hair joints and found {found}.");
            BoundCount = found;
            Interrupt();
        }

        private void OnEnable()
        {
            Bind();
            Interrupt();
        }

        private void LateUpdate() => Advance(Time.deltaTime);

        public void Advance(float seconds)
        {
            if (BoundCount == 0 || seconds <= 0)
                return;
            // Discard time beyond a 30 Hz frame after a hitch. A large Euler
            // step would inject energy and snap every spring to the hard stop.
            float step = Mathf.Min(seconds, 1f / 30f);
            Quaternion rotation = head.rotation;
            Quaternion movement = Quaternion.Inverse(previousHead) * rotation;
            previousHead = rotation;
            float sign = movement.w < 0 ? -1 : 1;
            Vector2 turn = new Vector2(movement.x, movement.y) * (sign * -2f * Mathf.Rad2Deg);
            phase = Mathf.Repeat(phase + step * 2.2f, Mathf.PI * 2);
            MaximumAngle = 0;
            for (int index = 0; index < StrandCount; index++)
            {
                float breeze = Mathf.Sin(phase + index * 0.53f);
                Vector2 target = new Vector2(0.35f, breeze) * (limits[index] * 0.24f);
                Vector2 velocity = velocities[index] + turn * 2.5f;
                velocity += ((target - angles[index]) * Stiffness - velocity * Damping) * step;
                Vector2 angle = angles[index] + velocity * step;
                if (angle.sqrMagnitude > limits[index] * limits[index])
                {
                    angle = Vector2.ClampMagnitude(angle, limits[index]);
                    velocity = Vector2.zero;
                }
                angles[index] = angle;
                velocities[index] = velocity;
                MaximumAngle = Mathf.Max(MaximumAngle, angle.magnitude);
                strands[index].localRotation = rest[index] * Quaternion.Euler(angle.x, 0, angle.y);
            }
        }

        public void Interrupt()
        {
            for (int index = 0; index < BoundCount; index++)
            {
                angles[index] = velocities[index] = Vector2.zero;
                if (strands[index])
                    strands[index].localRotation = rest[index];
            }
            phase = MaximumAngle = 0;
            if (head)
                previousHead = head.rotation;
        }

        private void OnDisable() => Interrupt();
#endif
    }
}
