#if UNITY_EDITOR && !UNITY_SERVER
using System;
using System.Diagnostics;
using System.Linq;
using UnityEngine;
using static VerticalSlice.Editor.VerticalSliceShaderAudit;

namespace VerticalSlice.Editor
{
    public static class VerticalSliceInterruptAudit
    {
        [Serializable]
        private sealed class Cleanup : Stamp
        {
            public int swingsChecked;
            public int liveInterrupts;
            public int trajectorySamples;
            public int ribbonSamples;
            public float maxTipErrMillimeters;
            public float maxSocketErrorMillimeters;
            public float maximumPauseSeconds;
            public float maximumKickMeters;
            public float animatorSpeed;
            public float hitstopRemaining;
            public float cameraDriftMeters;
            public int particleCount;
            public int slashVertices;
            public int leakedMeshes;
            public int leakedMaterials;
            public int hairCount;
            public double hairMeanMilliseconds;
            public bool hairReset;
            public bool flashRestored;
            public bool comfortZero;
            public bool pauseResumed;
            public bool activityCleanup;
            public bool poolReset;
            public bool allCleanupChecksPassed;
        }

        public static AnimationClip Clip(VerticalSliceLookDevScene scene, string name)
        {
            return scene.Clips.Single(clip => !clip.name.StartsWith("__preview__", StringComparison.Ordinal)
                && clip.name.EndsWith(name, StringComparison.Ordinal));
        }

        private static float Flash(Renderer renderer)
        {
            var block = new MaterialPropertyBlock();
            renderer.GetPropertyBlock(block);
            return block.GetFloat("_FlashIntensity");
        }

        private static bool IsClean(VerticalSliceCombatVfxAdapter adapter)
        {
            return adapter.Impact.particleCount == 0 && adapter.SlashVertexCount == 0
                && adapter.HitstopRemaining == 0 && adapter.PresentationAnimator.speed == 1
                && adapter.CameraOffset == Vector3.zero && adapter.CameraPivot.localPosition == Vector3.zero
                && adapter.SentinelSurfaces.All(surface => Flash(surface) == 0);
        }

        private static void CheckTrajectory(VerticalSliceLookDevScene scene, Cleanup report, int swing)
        {
            var adapter = scene.Combat;
            adapter.BeginSwing(swing);
            var data = adapter.Current;
            var active = data.combatWindows.ActiveOrImpact;
            var clip = Clip(scene, data.animationClipName);
            for (int frame = 0; frame < data.tipSamples.Length; frame++)
            {
                float time = data.tipSamples[frame].timeSeconds;
                clip.SampleAnimation(scene.Hero, time);
                Vector3 tip = scene.Hero.transform.TransformPoint(data.tipSamples[frame].Point);
                report.maxSocketErrorMillimeters = Mathf.Max(report.maxSocketErrorMillimeters,
                    Vector3.Distance(scene.WeaponTip.position, tip) * 1000);
                report.trajectorySamples++;
                if (frame <= active.startFrame || frame > active.endFrame)
                    continue;
                adapter.Advance(time - adapter.Elapsed);
                Mesh mesh = adapter.Slash.sharedMesh;
                if (mesh.vertexCount < 4)
                    throw new InvalidOperationException("The active ribbon contains no segment.");
                Vector3 edge = adapter.Slash.transform.TransformPoint(mesh.vertices[mesh.vertexCount - 2]);
                report.maxTipErrMillimeters = Mathf.Max(report.maxTipErrMillimeters, Vector3.Distance(edge, tip) * 1000);
                report.ribbonSamples++;
            }
            adapter.Interrupt();
            report.swingsChecked++;
        }

        private static void InterruptSwing(VerticalSliceLookDevScene scene, Cleanup report, int swing)
        {
            var adapter = scene.Combat;
            adapter.BeginSwing(swing);
            var active = adapter.Current.combatWindows.ActiveOrImpact;
            adapter.Advance((active.startTimeSeconds + active.endTimeSeconds) * 0.5f);
            adapter.PresentImpact(scene.WeaponTip.position);
            report.maximumPauseSeconds = Mathf.Max(report.maximumPauseSeconds, adapter.HitstopRemaining);
            report.maximumKickMeters = Mathf.Max(report.maximumKickMeters, adapter.CameraOffset.magnitude);
            // A clean inactive fixture is not proof of cancellation. Verify every
            // owned cue has actually started before interrupting during hitstop.
            bool live = adapter.HitstopRemaining > 0 && adapter.PresentationAnimator.speed == 0
                && adapter.CameraPivot.localPosition.sqrMagnitude > 0 && adapter.Impact.particleCount > 0
                && adapter.SlashVertexCount > 0 && adapter.SentinelSurfaces.All(surface => Flash(surface) > 0);
            adapter.Interrupt();
            if (live && IsClean(adapter))
                report.liveInterrupts++;
        }

        private static void CheckHair(VerticalSliceLookDevScene scene, Cleanup report)
        {
            var hair = scene.Hair;
            hair.Bind();
            report.hairCount = hair.BoundCount;
            Transform[] joints = scene.Head.GetComponentsInChildren<Transform>(true)
                .Where(joint => joint.name.StartsWith("Hair_Front_", StringComparison.Ordinal)
                    || joint.name.StartsWith("Hair_Back_", StringComparison.Ordinal)).ToArray();
            Quaternion[] rest = joints.Select(joint => joint.localRotation).ToArray();
            // Warm one second of 60 Hz movement before timing a long enough
            // sequence to make the timer resolution negligible next to 0.05 ms.
            const int iterations = 2400;
            for (int frame = 0; frame < 60; frame++)
                hair.Advance(1f / 60);
            var timer = Stopwatch.StartNew();
            for (int index = 0; index < iterations; index++)
                hair.Advance(1f / 60);
            timer.Stop();
            report.hairMeanMilliseconds = timer.Elapsed.TotalMilliseconds / iterations;
            bool moved = hair.MaximumAngle > 0;
            hair.Interrupt();
            report.hairReset = moved && hair.MaximumAngle == 0 &&
                joints.Select((joint, index) => joint.localRotation == rest[index]).All(equal => equal);
        }

        private static bool CheckActivity(VerticalSliceActivityVfxAdapter activity)
        {
            activity.Begin();
            if (activity.Kind != VerticalSliceActivityVfxAdapter.Activity.Lantern)
                activity.Complete();
            bool started = activity.Sparks.particleCount > 0 && (!activity.Completion || activity.Completion.particleCount > 0);
            activity.Interrupt();
            return started && activity.Sparks.particleCount == 0 && (!activity.Completion || activity.Completion.particleCount == 0);
        }

        public static void Run(VerticalSliceLookDevScene scene)
        {
            var report = new Cleanup();
            var adapter = scene.Combat;
            CheckHair(scene, report);
            adapter.Bind();
            for (int swing = 1; swing <= 3; swing++)
            {
                CheckTrajectory(scene, report, swing);
                InterruptSwing(scene, report, swing);
            }

            adapter.BeginSwing(1);
            adapter.PresentImpact(scene.WeaponTip.position);
            float pause = adapter.HitstopRemaining;
            adapter.Advance(pause);
            report.pauseResumed = adapter.Elapsed == 0 && adapter.PresentationAnimator.speed == 1;
            adapter.Interrupt();
            adapter.Comfort.CameraImpulseScale = 0;
            adapter.Comfort.HitstopScale = 0;
            adapter.Comfort.FlashIntensityScale = 0;
            adapter.BeginSwing(2);
            adapter.PresentImpact(scene.WeaponTip.position);
            report.comfortZero = adapter.CameraOffset == Vector3.zero && adapter.HitstopRemaining == 0
                && adapter.PresentationAnimator.speed == 1 && adapter.SentinelSurfaces.All(surface => Flash(surface) == 0);
            adapter.Interrupt();
            adapter.Comfort = new PresentationComfortSettings();
            report.activityCleanup = new[] { scene.Gather, scene.Craft, scene.Lantern }.Select(CheckActivity).ToArray().All(clean => clean);
            report.animatorSpeed = adapter.PresentationAnimator.speed;
            report.hitstopRemaining = adapter.HitstopRemaining;
            report.cameraDriftMeters = adapter.CameraPivot.localPosition.magnitude;
            report.particleCount = adapter.Impact.particleCount;
            report.slashVertices = adapter.SlashVertexCount;
            report.flashRestored = adapter.SentinelSurfaces.All(surface => Flash(surface) == 0);

            // Compare after a warm lease. Count actual Unity objects on either
            // side of 32 release/rebind cycles to detect growth, including clones.
            adapter.Release();
            int meshes = Resources.FindObjectsOfTypeAll<Mesh>().Length;
            int materials = Resources.FindObjectsOfTypeAll<Material>().Length;
            report.poolReset = true;
            for (int iteration = 0; iteration < 32; iteration++)
            {
                adapter.BeginSwing(1);
                adapter.Advance(0.4f);
                adapter.PresentImpact(scene.WeaponTip.position);
                adapter.Release();
                report.poolReset &= !adapter.Slash.sharedMesh && IsClean(adapter);
            }
            report.leakedMeshes = Resources.FindObjectsOfTypeAll<Mesh>().Length - meshes;
            report.leakedMaterials = Resources.FindObjectsOfTypeAll<Material>().Length - materials;

            // The approved asset contains 61, 55 and 73 samples. Compare both
            // actual socket playback and the rendered outside edge to the 15 mm limit.
            report.allCleanupChecksPassed = report.liveInterrupts == 3 && report.poolReset && report.activityCleanup
                && report.flashRestored && report.comfortZero && report.pauseResumed && IsClean(adapter)
                && report.leakedMeshes == 0 && report.leakedMaterials == 0 && report.hairReset;
            Write("vfx_interrupt_proof.json", report);
            if (!report.allCleanupChecksPassed || report.trajectorySamples != 189 || report.ribbonSamples == 0
                || report.maxTipErrMillimeters > 15 || report.maxSocketErrorMillimeters > 15
                || report.hairCount != 12 || report.hairMeanMilliseconds >= 0.05
                || report.maximumPauseSeconds > 0.055f || report.maximumKickMeters > 0.045f)
                throw new InvalidOperationException("Presentation checks failed. Inspect vfx_interrupt_proof.json.");
        }
    }
}
#endif
