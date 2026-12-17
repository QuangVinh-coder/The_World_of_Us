using UnityEngine;

namespace VerticalSlice
{
    [DisallowMultipleComponent]
    public sealed class VerticalSliceCombatVfxAdapter : MonoBehaviour
    {
#if !UNITY_SERVER
        // Freeze only the presentation animator. This stays under the approved
        // 55 ms ceiling without changing the simulation clock or input timing.
        private const float PauseSeconds = 0.05f;
        // Four centimetres leaves headroom below the 45 mm comfort limit.
        private const float KickMeters = 0.04f;
        // Nine sample intervals preserve a short readable ribbon at 60 Hz.
        private const int TrailIntervals = 9;
        // Finish recoil and flash before the shortest exported recovery ends.
        private const float RecoilSeconds = 0.16f;
        private const float FlashSeconds = 0.095f;
        private static readonly int FlashProperty = Shader.PropertyToID("_FlashIntensity");

        public TextAsset[] Trajectories;
        public Animator PresentationAnimator;
        public Transform CameraPivot;
        public Renderer[] SentinelSurfaces;
        public MeshFilter Slash;
        public ParticleSystem Impact;
        public CharacterHairSpringBoneController Hair;
        public PresentationComfortSettings Comfort = new PresentationComfortSettings();

        private readonly ResidentSwingTrajectory[] combo = new ResidentSwingTrajectory[3];
        private readonly Vector3[] vertices = new Vector3[(TrailIntervals + 1) * 2];
        private readonly Vector2[] coordinates = new Vector2[(TrailIntervals + 1) * 2];
        private readonly Color[] colors = new Color[(TrailIntervals + 1) * 2];
        private readonly int[] triangles = new int[TrailIntervals * 6];
        private MaterialPropertyBlock[] previousBlocks;
        private MaterialPropertyBlock flashBlock;
        private ResidentSwingTrajectory current;
        private Mesh mesh;
        private Vector3 cameraOrigin;
        private bool feedback;
        private float feedbackTime;
        private bool bound;

        public float HitstopRemaining { get; private set; }
        public float Elapsed { get; private set; }
        public Vector3 CameraOffset { get; private set; }
        public int SlashVertexCount => mesh ? mesh.vertexCount : 0;
        public ResidentSwingTrajectory Current => current;

        private void OnEnable() => Bind();

        public void Bind()
        {
            if (bound)
                return;
            if (Trajectories?.Length != combo.Length || !PresentationAnimator || !CameraPivot || !Slash || !Impact
                || SentinelSurfaces == null || SentinelSurfaces.Length == 0)
                throw new System.InvalidOperationException("Missing swing presentation bindings.");

            for (int index = 0; index < combo.Length; index++)
            {
                combo[index] = ResidentSwingTrajectory.Load(Trajectories[index], index + 1);
                if (combo[index].animationRevision != combo[0].animationRevision)
                    throw new System.IO.InvalidDataException("Swing exports belong to different animation revisions.");
            }

            previousBlocks = new MaterialPropertyBlock[SentinelSurfaces.Length];
            for (int index = 0; index < previousBlocks.Length; index++)
            {
                if (!SentinelSurfaces[index])
                    throw new System.InvalidOperationException("Missing Sentinel surface.");
                previousBlocks[index] = new MaterialPropertyBlock();
            }
            flashBlock = new MaterialPropertyBlock();
            cameraOrigin = CameraPivot.localPosition;
            VerticalSliceActivityVfxAdapter.PrepareParticles(Impact);
            mesh = new Mesh { name = "VerticalSlice Resident Ribbon", hideFlags = HideFlags.DontSave };
            mesh.MarkDynamic();
            Slash.sharedMesh = mesh;
            for (int interval = 0; interval < TrailIntervals; interval++)
            {
                int first = interval * 2;
                int offset = interval * 6;
                triangles[offset] = first;
                triangles[offset + 1] = first + 1;
                triangles[offset + 2] = first + 2;
                triangles[offset + 3] = first + 2;
                triangles[offset + 4] = first + 1;
                triangles[offset + 5] = first + 3;
            }
            bound = true;
            Interrupt();
        }

        // The caller selects a clip. A visual swing alone never implies a hit.
        public void BeginSwing(int swing)
        {
            if (swing < 1 || swing > combo.Length)
                throw new System.ArgumentOutOfRangeException(nameof(swing));
            Bind();
            Interrupt();
            current = combo[swing - 1];
            DrawRibbon();
        }

        // Invoke only for a confirmed impact, or a scripted look-development cue.
        public void PresentImpact(Vector3 worldContact)
        {
            if (current == null || !float.IsFinite(worldContact.sqrMagnitude))
                throw new System.InvalidOperationException("An impact needs an active swing and a finite point.");
            ResetFeedback();
            for (int index = 0; index < SentinelSurfaces.Length; index++)
                SentinelSurfaces[index].GetPropertyBlock(previousBlocks[index]);
            feedback = true;
            feedbackTime = 0;
            HitstopRemaining = PauseSeconds * Comfort.HitstopScale;
            PresentationAnimator.speed = HitstopRemaining > 0 ? 0 : 1;
            // A small fan leaves room in the 32-particle prefab for its fading tail.
            VerticalSliceActivityVfxAdapter.Burst(Impact, worldContact, 22, 2.35f, 0.39f, 0.14f);
            ApplyFeedback();
        }

        private void Update() => Advance(Time.unscaledDeltaTime);

        public void Advance(float seconds)
        {
            if (seconds < 0 || !float.IsFinite(seconds))
                throw new System.ArgumentOutOfRangeException(nameof(seconds));
            if (current == null)
                return;
            float paused = Mathf.Min(HitstopRemaining, seconds);
            HitstopRemaining -= paused;
            Elapsed += seconds - paused;
            if (feedback)
            {
                feedbackTime += seconds;
                if (HitstopRemaining <= 0 && PresentationAnimator)
                    PresentationAnimator.speed = 1;
                if (feedbackTime >= RecoilSeconds)
                    ResetFeedback();
                else
                    ApplyFeedback();
            }

            if (Elapsed >= current.combatWindows.Recovery.endTimeSeconds)
                Interrupt();
            else
                DrawRibbon();
        }

        private void DrawRibbon()
        {
            float frame = Elapsed * ResidentSwingTrajectory.SamplesPerSecond;
            var window = current.combatWindows.ActiveOrImpact;
            // Reserve the next pair for a fractional tip. Rounding down would
            // drop the latest full sample and leave a gap on fast swings.
            int end = Mathf.Min(Mathf.CeilToInt(frame), window.endFrame);
            int start = Mathf.Max(window.startFrame, end - TrailIntervals);
            int count = end - start + 1;
            mesh.Clear();
            if (count < 2 || frame >= window.endFrame + TrailIntervals)
                return;

            // Fade the existing stroke in recovery. Never extend it along a
            // returning weapon, which would falsely suggest another strike.
            float opacity = Mathf.Clamp01(1 - (frame - window.endFrame) / TrailIntervals);
            for (int index = 0; index < count; index++)
            {
                float sample = index == count - 1 ? Mathf.Min(frame, window.endFrame) : start + index;
                Vector3 tip = ResidentSwingTrajectory.Interpolate(current.tipSamples, sample);
                Vector3 grip = ResidentSwingTrajectory.Interpolate(current.baseSamples, sample);
                float progress = (float)index / (count - 1);
                int first = 2 * index;
                // Keep the outside edge exactly at the exported tip. A taper toward
                // the hilt leaves the hands and the first half of the staff visible.
                Vector3 inner = Vector3.Lerp(tip, grip, 0.02f + 0.36f * Mathf.Sqrt(progress));
                vertices[first] = Slash.transform.InverseTransformPoint(transform.TransformPoint(tip));
                vertices[first + 1] = Slash.transform.InverseTransformPoint(transform.TransformPoint(inner));
                coordinates[first] = new Vector2(progress, 0);
                coordinates[first + 1] = new Vector2(progress, 1);
                colors[first] = new Color(1, 1, 1, opacity * progress);
                colors[first + 1] = new Color(0.36f, 0.82f, 1, opacity * progress);
            }
            mesh.SetVertices(vertices, 0, count * 2);
            mesh.SetUVs(0, coordinates, 0, count * 2);
            mesh.SetColors(colors, 0, count * 2);
            mesh.SetTriangles(triangles, 0, (count - 1) * 6, 0);
        }

        private void ApplyFeedback()
        {
            float decay = Mathf.Clamp01(1 - feedbackTime / RecoilSeconds);
            float flash = Mathf.Clamp01(1 - feedbackTime / FlashSeconds) * Comfort.FlashIntensityScale;
            // Use a dedicated pivot. Absolute offsets cannot accumulate across repeated hits.
            CameraOffset = Vector3.right * (KickMeters * Comfort.CameraImpulseScale * decay * decay
                * Mathf.Cos(2 * Mathf.PI * feedbackTime / RecoilSeconds));
            if (CameraPivot)
                CameraPivot.localPosition = cameraOrigin + CameraOffset;
            foreach (Renderer surface in SentinelSurfaces)
            {
                if (!surface)
                    continue;
                surface.GetPropertyBlock(flashBlock);
                flashBlock.SetFloat(FlashProperty, flash);
                surface.SetPropertyBlock(flashBlock);
            }
        }

        private void ResetFeedback()
        {
            if (feedback)
            {
                for (int index = 0; index < SentinelSurfaces.Length; index++)
                {
                    if (SentinelSurfaces[index])
                        SentinelSurfaces[index].SetPropertyBlock(previousBlocks[index].isEmpty ? null : previousBlocks[index]);
                }
            }
            feedback = false;
            HitstopRemaining = feedbackTime = 0;
            CameraOffset = Vector3.zero;
            if (CameraPivot)
                CameraPivot.localPosition = cameraOrigin;
            if (PresentationAnimator)
                PresentationAnimator.speed = 1;
        }

        public void Interrupt()
        {
            if (!bound)
                return;
            current = null;
            Elapsed = 0;
            ResetFeedback();
            if (Impact)
                Impact.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            if (mesh)
                mesh.Clear();
            if (Hair)
                Hair.Interrupt();
        }

        // Reuse one mesh during a pool lease and release it on return. Shared
        // materials belong to their assets and must never be destroyed here.
        public void Release()
        {
            Interrupt();
            if (mesh)
            {
                if (Slash && Slash.sharedMesh == mesh)
                    Slash.sharedMesh = null;
                if (Application.isPlaying)
                    Destroy(mesh);
                else
                    DestroyImmediate(mesh);
                mesh = null;
            }
            bound = false;
        }

        private void OnDisable() => Release();
        private void OnDestroy() => Release();
#endif
    }
}
