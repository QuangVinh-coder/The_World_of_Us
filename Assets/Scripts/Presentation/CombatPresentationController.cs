using System;
using UnityEngine;

namespace GameProject3D.Presentation
{
    /// <summary>
    /// Diagnostic snapshot emitted after an explicit mid-swing Interrupt() call to verify
    /// zero stuck hitstop timers, zero orphaned particles, and zero lingering slash geometry.
    /// </summary>
    [Serializable]
    public sealed class PresentationInterruptProofReport
    {
        public string assetId;
        public string animationRevision;
        public float interruptedAtClipTimeSeconds;
        public string phaseBeforeInterrupt;
        public float hitstopRemainingBeforeInterruptSeconds;
        public int activeParticlesBeforeInterrupt;
        public int slashMeshVerticesBeforeInterrupt;
        public float hitstopRemainingAfterInterruptSeconds;
        public int activeParticlesAfterInterrupt;
        public int slashMeshVerticesAfterInterrupt;
        public float cameraImpulseMagnitudeAfterInterrupt;
        public float animatorSpeedAfterInterrupt;
        public bool slashRendererEnabledAfterInterrupt;
        public bool allCleanupChecksPassed;
    }

    /// <summary>
    /// Strictly read-only combat visual presentation adapter.
    /// Drives trajectory-aligned slash ribbons, impact particle bursts, bounded visual hitstop,
    /// and decaying camera impulse from exported weapon trajectory data.
    /// Never calculates damage, validates hitboxes, or mutates authoritative gameplay/economy state.
    /// </summary>
    public sealed class CombatPresentationController : MonoBehaviour
    {
        // Bounded visual hitstop ceiling (<= 0.06s per P2A-03 plan).
        // Rationale: 0.055 seconds (~3.3 frames at 60 FPS) delivers crisp anime-style impact weight
        // without creating perceived input lag or desynchronizing authoritative server combat timers.
        public const float MaximumVisualHitstopSeconds = 0.055f;

        // Number of trail history samples swept behind the active weapon position to form a smooth curved arc.
        // Rationale: 18 quads (36 triangles) produce a smooth curve while keeping VFX geometry cost negligible on 4096 MiB VRAM GPUs.
        private const int SlashTrailSubdivisionSteps = 18;

        // Time window in seconds of trailing motion retained behind the leading staff tip.
        // Rationale: 0.20 seconds spans roughly half of the ActiveOrImpact window so the swing arc reads clearly in motion and filmstrips.
        private const float SlashTrailHistoryDurationSeconds = 0.20f;

        // Exponential decay rate for subtle camera impulse offset after impact.
        // Rationale: 18.0/s damps the offset below 0.5 mm within 0.22 seconds so the camera never feels nauseating or permanently drifted.
        private const float CameraImpulseDecayRate = 18.0f;

        // Maximum camera impulse displacement in meters.
        // Rationale: 0.045 meters provides legible tactile punch at 3rd-person distance while staying comfortable for accessibility.
        private const float MaximumCameraImpulseMeters = 0.045f;

        // Minimum vertical lift above world ground to prevent slash arc clipping into courtyard stone when sweeping low.
        private const float MinimumSlashRibbonWorldHeightMeters = 0.08f;

        private static readonly int DissolveProgressPropertyId = Shader.PropertyToID("_DissolveProgress");
        private static readonly int OpacityPropertyId = Shader.PropertyToID("_Opacity");
        private static readonly int EdgeEmissionColorPropertyId = Shader.PropertyToID("_EdgeEmissionColor");

        [Header("Read-Only Trajectory Source")]
        [SerializeField] private TextAsset trajectoryJsonAsset;

        [Header("Character and Socket Bindings")]
        [SerializeField] private Transform characterRootTransform;
        [SerializeField] private Transform weaponBaseSocket;
        [SerializeField] private Transform weaponTipSocket;
        [SerializeField] private Animator targetAnimator;

        [Header("Presentation VFX Bindings")]
        [SerializeField] private MeshFilter actionSlashMeshFilter;
        [SerializeField] private MeshRenderer actionSlashMeshRenderer;
        [SerializeField] private ParticleSystem impactBurstParticleSystem;
        [SerializeField] private Transform presentationCameraRigTransform;

        [Header("Playback Options")]
        [SerializeField] private bool loopDemoPlaybackInPlayMode = true;
        [SerializeField] private float demoLoopPauseSeconds = 0.45f;

        private WeaponTrajectoryDocument loadedTrajectory;
        private Mesh runtimeSlashMesh;
        private MaterialPropertyBlock slashPropertyBlock;

        private bool isActionPresentationActive;
        private float currentActionTimeSeconds;
        private float loopCooldownRemainingSeconds;
        private bool hasTriggeredImpactForCurrentSwing;
        private float remainingVisualHitstopSeconds;
        private Vector3 activeCameraImpulseOffset;
        private Vector3 lastAppliedCameraOffset;
        private CombatPresentationPhase currentPhase = CombatPresentationPhase.Idle;
        private int completedActionCycles;

        public WeaponTrajectoryDocument LoadedTrajectory => loadedTrajectory;
        public CombatPresentationPhase CurrentPhase => currentPhase;
        public float RemainingVisualHitstopSeconds => remainingVisualHitstopSeconds;
        public Vector3 ActiveCameraImpulseOffset => activeCameraImpulseOffset;
        public int CompletedActionCycles => completedActionCycles;

        public void ConfigureReferences(
            TextAsset trajectoryAsset,
            Transform rootTransform,
            Transform baseSocket,
            Transform tipSocket,
            Animator animator,
            MeshFilter slashMeshFilter,
            MeshRenderer slashMeshRenderer,
            ParticleSystem impactParticleSystem,
            Transform cameraRigTransform)
        {
            trajectoryJsonAsset = trajectoryAsset;
            characterRootTransform = rootTransform;
            weaponBaseSocket = baseSocket;
            weaponTipSocket = tipSocket;
            targetAnimator = animator;
            actionSlashMeshFilter = slashMeshFilter;
            actionSlashMeshRenderer = slashMeshRenderer;
            impactBurstParticleSystem = impactParticleSystem;
            presentationCameraRigTransform = cameraRigTransform;
        }

        private void Awake()
        {
#if UNITY_SERVER
            // Dedicated Server runs headless (-batchmode -nographics) and never instantiates GPU VFX meshes.
            enabled = false;
            return;
#else
            EnsureRuntimeResourcesInitialized();
            TryInitializeTrajectory();
#endif
        }

        private void OnEnable()
        {
#if !UNITY_SERVER
            EnsureRuntimeResourcesInitialized();
            ResetPresentationStateImmediate();
#endif
        }

        private void OnDisable()
        {
#if !UNITY_SERVER
            ResetPresentationStateImmediate();
#endif
        }

        private void OnDestroy()
        {
#if !UNITY_SERVER
            ResetPresentationStateImmediate();
            if (runtimeSlashMesh != null)
            {
                if (Application.isPlaying)
                {
                    Destroy(runtimeSlashMesh);
                }
                else
                {
                    DestroyImmediate(runtimeSlashMesh);
                }

                runtimeSlashMesh = null;
            }
#endif
        }

        private void Update()
        {
#if !UNITY_SERVER
            float deltaTime = Time.deltaTime;
            UpdateCameraImpulseDecay(deltaTime);

            // Visual hitstop pauses presentation progression only for a strictly bounded duration.
            if (remainingVisualHitstopSeconds > 0.0f)
            {
                remainingVisualHitstopSeconds = Mathf.Max(0.0f, remainingVisualHitstopSeconds - deltaTime);
                if (remainingVisualHitstopSeconds <= 0.0f && targetAnimator != null)
                {
                    targetAnimator.speed = 1.0f;
                }

                return;
            }

            if (!isActionPresentationActive)
            {
                if (loopDemoPlaybackInPlayMode && loadedTrajectory != null)
                {
                    loopCooldownRemainingSeconds -= deltaTime;
                    if (loopCooldownRemainingSeconds <= 0.0f)
                    {
                        TriggerActionPresentation();
                    }
                }

                return;
            }

            currentActionTimeSeconds += deltaTime;
            EvaluatePresentationAtTime(currentActionTimeSeconds, allowImpactTrigger: true);

            if (loadedTrajectory != null && currentActionTimeSeconds >= loadedTrajectory.DurationSeconds)
            {
                isActionPresentationActive = false;
                currentPhase = CombatPresentationPhase.Idle;
                completedActionCycles++;
                HideSlashMesh();
                loopCooldownRemainingSeconds = demoLoopPauseSeconds;
            }
#endif
        }

        /// <summary>
        /// Ensures the exported weapon_tip_trajectory.json is loaded and validated before playback.
        /// </summary>
        public bool TryInitializeTrajectory()
        {
            if (loadedTrajectory != null)
            {
                return true;
            }

            return WeaponTrajectoryLoader.TryLoadFromTextAsset(trajectoryJsonAsset, out loadedTrajectory, out _);
        }

        /// <summary>
        /// Starts a trajectory-aligned slash presentation cycle from timestamp 0.
        /// Consumes an external gameplay/animation trigger without making any combat authority decisions.
        /// </summary>
        public void TriggerActionPresentation()
        {
#if UNITY_SERVER
            return;
#else
            EnsureRuntimeResourcesInitialized();
            if (!TryInitializeTrajectory())
            {
                return;
            }

            ResetPresentationStateImmediate();
            isActionPresentationActive = true;
            currentActionTimeSeconds = 0.0f;
            hasTriggeredImpactForCurrentSwing = false;
            EvaluatePresentationAtTime(0.0f, allowImpactTrigger: false);
#endif
        }

        /// <summary>
        /// Plays the bounded visual hitstop, subtle camera impulse, and impact spark burst at an externally supplied world point.
        /// </summary>
        public void TriggerImpactPresentation(Vector3 worldImpactPosition, float requestedHitstopSeconds = MaximumVisualHitstopSeconds)
        {
#if UNITY_SERVER
            return;
#else
            remainingVisualHitstopSeconds = Mathf.Clamp(requestedHitstopSeconds, 0.0f, MaximumVisualHitstopSeconds);
            if (targetAnimator != null && remainingVisualHitstopSeconds > 0.0f)
            {
                targetAnimator.speed = 0.0f;
            }

            activeCameraImpulseOffset = new Vector3(0.025f, -0.020f, -0.030f);
            if (activeCameraImpulseOffset.magnitude > MaximumCameraImpulseMeters)
            {
                activeCameraImpulseOffset = activeCameraImpulseOffset.normalized * MaximumCameraImpulseMeters;
            }

            ApplyCameraImpulseOffset(activeCameraImpulseOffset);

            if (impactBurstParticleSystem != null)
            {
                impactBurstParticleSystem.transform.position = worldImpactPosition;
                impactBurstParticleSystem.Clear(true);
                impactBurstParticleSystem.Play(true);
                impactBurstParticleSystem.Emit(28);
            }
#endif
        }

        /// <summary>
        /// Deterministically evaluates the slash ribbon geometry, shader dissolve state, and impact burst
        /// at a specific timestamp in seconds. Used both at runtime and during Unity URP filmstrip capture.
        /// </summary>
        public void EvaluatePresentationAtTime(float clipTimeSeconds, bool allowImpactTrigger, float simulatedImpactAgeSeconds = -1.0f)
        {
#if UNITY_SERVER
            return;
#else
            EnsureRuntimeResourcesInitialized();
            if (!TryInitializeTrajectory())
            {
                return;
            }

            currentActionTimeSeconds = Mathf.Clamp(clipTimeSeconds, 0.0f, loadedTrajectory.DurationSeconds);
            currentPhase = WeaponTrajectoryLoader.ResolveCombatPhase(loadedTrajectory, currentActionTimeSeconds);

            CombatWindowRange activeWindow = loadedTrajectory.combatWindows.ActiveOrImpact;
            CombatWindowRange recoveryWindow = loadedTrajectory.combatWindows.Recovery;

            // Compute smooth dissolve and opacity envelopes across Anticipation -> ActiveOrImpact -> Recovery.
            float opacity = 0.0f;
            float dissolveProgress = 1.0f;
            Color edgeEmission = new Color(2.4f, 2.1f, 1.15f, 1.0f);

            if (currentPhase == CombatPresentationPhase.Anticipation)
            {
                float anticipationDuration = Mathf.Max(loadedTrajectory.combatWindows.Anticipation.endTimeSeconds, 0.01f);
                float anticipationProgress = Mathf.Clamp01(currentActionTimeSeconds / anticipationDuration);
                // Subtle charge gleam appears near the end of anticipation to telegraph the incoming arc.
                opacity = Mathf.SmoothStep(0.0f, 0.38f, Mathf.Clamp01((anticipationProgress - 0.55f) / 0.45f));
                dissolveProgress = Mathf.Lerp(0.88f, 0.42f, anticipationProgress);
                edgeEmission = new Color(1.4f, 2.2f, 2.6f, 1.0f);
            }
            else if (currentPhase == CombatPresentationPhase.ActiveOrImpact)
            {
                float activeSpan = Mathf.Max(activeWindow.endTimeSeconds - activeWindow.startTimeSeconds, 0.01f);
                float activeProgress = Mathf.Clamp01((currentActionTimeSeconds - activeWindow.startTimeSeconds) / activeSpan);
                opacity = 0.96f;
                dissolveProgress = Mathf.Lerp(0.18f, 0.05f, Mathf.Sin(activeProgress * Mathf.PI));
                edgeEmission = new Color(3.45f, 1.75f, 0.32f, 1.0f);

                float peakImpactTime = Mathf.Lerp(activeWindow.startTimeSeconds, activeWindow.endTimeSeconds, 0.52f);
                if (allowImpactTrigger && !hasTriggeredImpactForCurrentSwing && currentActionTimeSeconds >= peakImpactTime)
                {
                    hasTriggeredImpactForCurrentSwing = true;
                    Vector3 impactWorldPosition = ResolveWorldPositionFromTrajectoryTip(peakImpactTime);
                    TriggerImpactPresentation(impactWorldPosition, MaximumVisualHitstopSeconds);
                }
            }
            else if (currentPhase == CombatPresentationPhase.Recovery)
            {
                float recoverySpan = Mathf.Max(recoveryWindow.endTimeSeconds - recoveryWindow.startTimeSeconds, 0.01f);
                float recoveryProgress = Mathf.Clamp01((currentActionTimeSeconds - recoveryWindow.startTimeSeconds) / recoverySpan);
                opacity = Mathf.Lerp(0.82f, 0.0f, recoveryProgress);
                dissolveProgress = Mathf.Lerp(0.18f, 0.98f, recoveryProgress);
                edgeEmission = new Color(1.2f, 1.8f, 2.0f, 1.0f);
            }

            if (opacity <= 0.01f)
            {
                HideSlashMesh();
            }
            else
            {
                RebuildTrajectorySlashRibbonMesh(currentActionTimeSeconds, opacity);
                ApplySlashMaterialProperties(dissolveProgress, opacity, edgeEmission);
            }

            // Optional deterministic particle simulation path used by Editor filmstrip capture.
            if (simulatedImpactAgeSeconds >= 0.0f && impactBurstParticleSystem != null)
            {
                float peakImpactTime = Mathf.Lerp(activeWindow.startTimeSeconds, activeWindow.endTimeSeconds, 0.52f);
                impactBurstParticleSystem.transform.position = ResolveWorldPositionFromTrajectoryTip(peakImpactTime);
                impactBurstParticleSystem.Simulate(simulatedImpactAgeSeconds, withChildren: true, restart: true, fixedTimeStep: false);
            }
#endif
        }

        /// <summary>
        /// Deterministically cancels all in-flight combat presentation effects (hitstop, particles, slash ribbon,
        /// and camera impulse) so mid-swing interrupts never leave orphaned visuals or frozen animation state.
        /// </summary>
        public PresentationInterruptProofReport Interrupt()
        {
            int particlesBefore = impactBurstParticleSystem != null ? impactBurstParticleSystem.particleCount : 0;
            int verticesBefore = runtimeSlashMesh != null ? runtimeSlashMesh.vertexCount : 0;
            float hitstopBefore = remainingVisualHitstopSeconds;
            string phaseBefore = currentPhase.ToString();
            float timeBefore = currentActionTimeSeconds;

            ResetPresentationStateImmediate();

            int particlesAfter = impactBurstParticleSystem != null ? impactBurstParticleSystem.particleCount : 0;
            int verticesAfter = runtimeSlashMesh != null ? runtimeSlashMesh.vertexCount : 0;
            float animatorSpeedAfter = targetAnimator != null ? targetAnimator.speed : 1.0f;
            bool rendererEnabledAfter = actionSlashMeshRenderer != null && actionSlashMeshRenderer.enabled;

            bool allChecksPassed = hitstopBefore > 0.0f
                && particlesBefore > 0
                && verticesBefore > 0
                && remainingVisualHitstopSeconds <= 0.0f
                && particlesAfter == 0
                && verticesAfter == 0
                && activeCameraImpulseOffset.sqrMagnitude <= 1e-8f
                && Mathf.Approximately(animatorSpeedAfter, 1.0f)
                && !rendererEnabledAfter;

            return new PresentationInterruptProofReport
            {
                assetId = loadedTrajectory != null ? loadedTrajectory.assetId : "Unloaded",
                animationRevision = loadedTrajectory != null ? loadedTrajectory.animationRevision : "Unloaded",
                interruptedAtClipTimeSeconds = timeBefore,
                phaseBeforeInterrupt = phaseBefore,
                hitstopRemainingBeforeInterruptSeconds = hitstopBefore,
                activeParticlesBeforeInterrupt = particlesBefore,
                slashMeshVerticesBeforeInterrupt = verticesBefore,
                hitstopRemainingAfterInterruptSeconds = remainingVisualHitstopSeconds,
                activeParticlesAfterInterrupt = particlesAfter,
                slashMeshVerticesAfterInterrupt = verticesAfter,
                cameraImpulseMagnitudeAfterInterrupt = activeCameraImpulseOffset.magnitude,
                animatorSpeedAfterInterrupt = animatorSpeedAfter,
                slashRendererEnabledAfterInterrupt = rendererEnabledAfter,
                allCleanupChecksPassed = allChecksPassed
            };
        }

        private void ResetPresentationStateImmediate()
        {
            isActionPresentationActive = false;
            hasTriggeredImpactForCurrentSwing = false;
            remainingVisualHitstopSeconds = 0.0f;
            currentPhase = CombatPresentationPhase.Idle;

            if (targetAnimator != null)
            {
                targetAnimator.speed = 1.0f;
            }

            activeCameraImpulseOffset = Vector3.zero;
            ApplyCameraImpulseOffset(Vector3.zero);
            HideSlashMesh();

            if (impactBurstParticleSystem != null)
            {
                impactBurstParticleSystem.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            }
        }

        private void EnsureRuntimeResourcesInitialized()
        {
            if (slashPropertyBlock == null)
            {
                slashPropertyBlock = new MaterialPropertyBlock();
            }

            if (runtimeSlashMesh == null)
            {
                runtimeSlashMesh = new Mesh
                {
                    name = "Runtime_VFX_ActionArcSlashRibbon"
                };
                runtimeSlashMesh.MarkDynamic();
            }

            if (actionSlashMeshFilter != null && actionSlashMeshFilter.sharedMesh != runtimeSlashMesh)
            {
                actionSlashMeshFilter.sharedMesh = runtimeSlashMesh;
            }
        }

        private void RebuildTrajectorySlashRibbonMesh(float leadingTimeSeconds, float alphaWeight)
        {
            if (loadedTrajectory == null || actionSlashMeshFilter == null || actionSlashMeshRenderer == null)
            {
                return;
            }

            Transform referenceRoot = characterRootTransform != null ? characterRootTransform : transform;
            Transform slashTransform = actionSlashMeshFilter.transform;

            float trailingStartTime = Mathf.Max(0.0f, leadingTimeSeconds - SlashTrailHistoryDurationSeconds);
            float historySpan = Mathf.Max(leadingTimeSeconds - trailingStartTime, 0.016f);

            int ringCount = SlashTrailSubdivisionSteps + 1;
            Vector3[] vertices = new Vector3[ringCount * 2];
            Vector2[] uvs = new Vector2[ringCount * 2];
            Color[] colors = new Color[ringCount * 2];
            int[] triangles = new int[SlashTrailSubdivisionSteps * 6];

            for (int step = 0; step < ringCount; ++step)
            {
                float normalizedAlongTrail = step / (float)SlashTrailSubdivisionSteps;
                float sampleTime = trailingStartTime + normalizedAlongTrail * historySpan;

                WeaponTrajectoryLoader.SamplePositionsAtTime(
                    loadedTrajectory,
                    sampleTime,
                    out Vector3 baseLocalToCharacter,
                    out Vector3 tipLocalToCharacter);

                Vector3 baseWorld = referenceRoot.TransformPoint(baseLocalToCharacter);
                Vector3 tipWorld = referenceRoot.TransformPoint(tipLocalToCharacter);

                // Keep low sweep points slightly clear of the stone ground to prevent z-fighting artifacts.
                baseWorld.y = Mathf.Max(baseWorld.y, referenceRoot.position.y + MinimumSlashRibbonWorldHeightMeters);
                tipWorld.y = Mathf.Max(tipWorld.y, referenceRoot.position.y + MinimumSlashRibbonWorldHeightMeters);

                // Keep the inner ribbon edge anchored on the outer two-thirds of the staff shaft and the outer edge
                // tightly aligned to the crystal tip so the slash crescent never detaches from the animated weapon.
                Vector3 innerWorld = Vector3.Lerp(baseWorld, tipWorld, 0.32f);
                Vector3 outerWorld = tipWorld + (tipWorld - baseWorld).normalized * 0.08f;

                int vertexOffset = step * 2;
                vertices[vertexOffset] = slashTransform.InverseTransformPoint(innerWorld);
                vertices[vertexOffset + 1] = slashTransform.InverseTransformPoint(outerWorld);

                uvs[vertexOffset] = new Vector2(normalizedAlongTrail, 0.0f);
                uvs[vertexOffset + 1] = new Vector2(normalizedAlongTrail, 1.0f);

                float edgeFade = Mathf.SmoothStep(0.0f, 1.0f, normalizedAlongTrail) * alphaWeight;
                colors[vertexOffset] = new Color(0.75f, 0.95f, 1.0f, edgeFade * 0.55f);
                colors[vertexOffset + 1] = new Color(1.0f, 1.0f, 1.0f, edgeFade);

                if (step < SlashTrailSubdivisionSteps)
                {
                    int triangleOffset = step * 6;
                    triangles[triangleOffset] = vertexOffset;
                    triangles[triangleOffset + 1] = vertexOffset + 1;
                    triangles[triangleOffset + 2] = vertexOffset + 2;

                    triangles[triangleOffset + 3] = vertexOffset + 1;
                    triangles[triangleOffset + 4] = vertexOffset + 3;
                    triangles[triangleOffset + 5] = vertexOffset + 2;
                }
            }

            runtimeSlashMesh.Clear();
            runtimeSlashMesh.vertices = vertices;
            runtimeSlashMesh.uv = uvs;
            runtimeSlashMesh.colors = colors;
            runtimeSlashMesh.triangles = triangles;
            runtimeSlashMesh.RecalculateNormals();
            runtimeSlashMesh.RecalculateBounds();

            actionSlashMeshFilter.sharedMesh = runtimeSlashMesh;
            actionSlashMeshRenderer.enabled = true;
        }

        private void ApplySlashMaterialProperties(float dissolveProgress, float opacity, Color edgeEmission)
        {
            if (actionSlashMeshRenderer == null || slashPropertyBlock == null)
            {
                return;
            }

            actionSlashMeshRenderer.GetPropertyBlock(slashPropertyBlock);
            slashPropertyBlock.SetFloat(DissolveProgressPropertyId, Mathf.Clamp01(dissolveProgress));
            slashPropertyBlock.SetFloat(OpacityPropertyId, Mathf.Clamp01(opacity));
            slashPropertyBlock.SetColor(EdgeEmissionColorPropertyId, edgeEmission);
            actionSlashMeshRenderer.SetPropertyBlock(slashPropertyBlock);
        }

        private void HideSlashMesh()
        {
            if (runtimeSlashMesh != null)
            {
                runtimeSlashMesh.Clear();
            }

            ApplySlashMaterialProperties(1.0f, 0.0f, Color.black);

            if (actionSlashMeshRenderer != null)
            {
                actionSlashMeshRenderer.enabled = false;
            }
        }

        private Vector3 ResolveWorldPositionFromTrajectoryTip(float clipTimeSeconds)
        {
            if (loadedTrajectory != null)
            {
                Transform referenceRoot = characterRootTransform != null ? characterRootTransform : transform;
                WeaponTrajectoryLoader.SamplePositionsAtTime(loadedTrajectory, clipTimeSeconds, out _, out Vector3 tipLocal);
                return referenceRoot.TransformPoint(tipLocal);
            }

            return weaponTipSocket != null ? weaponTipSocket.position : transform.position + Vector3.up;
        }

        private void UpdateCameraImpulseDecay(float deltaTime)
        {
            if (activeCameraImpulseOffset.sqrMagnitude <= 1e-8f)
            {
                if (lastAppliedCameraOffset.sqrMagnitude > 1e-8f)
                {
                    ApplyCameraImpulseOffset(Vector3.zero);
                }

                return;
            }

            float decayFactor = Mathf.Exp(-CameraImpulseDecayRate * Mathf.Max(deltaTime, 0.0f));
            activeCameraImpulseOffset *= decayFactor;
            if (activeCameraImpulseOffset.sqrMagnitude <= 1e-7f)
            {
                activeCameraImpulseOffset = Vector3.zero;
            }

            ApplyCameraImpulseOffset(activeCameraImpulseOffset);
        }

        private void ApplyCameraImpulseOffset(Vector3 desiredOffset)
        {
            if (presentationCameraRigTransform == null)
            {
                lastAppliedCameraOffset = Vector3.zero;
                return;
            }

            Vector3 deltaOffset = desiredOffset - lastAppliedCameraOffset;
            presentationCameraRigTransform.localPosition += deltaOffset;
            lastAppliedCameraOffset = desiredOffset;
        }
    }
}
