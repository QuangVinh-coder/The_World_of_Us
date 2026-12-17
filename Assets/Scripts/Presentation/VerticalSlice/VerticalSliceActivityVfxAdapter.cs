using UnityEngine;

namespace VerticalSlice
{
    [DisallowMultipleComponent]
    public sealed class VerticalSliceActivityVfxAdapter : MonoBehaviour
    {
#if !UNITY_SERVER
        public enum Activity { Gather, Workbench, Lantern }

        public Activity Kind;
        public ParticleSystem Sparks;
        public ParticleSystem Completion;
        private float elapsed;
        private float nextMote;
        private bool emitting;
        private bool prepared;

        public void Begin()
        {
            if (!Sparks || (Kind == Activity.Workbench && !Completion))
                throw new System.InvalidOperationException("The activity effect has incomplete particle bindings.");
            Interrupt();
            if (!prepared)
            {
                PrepareParticles(Sparks);
                if (Completion)
                    PrepareParticles(Completion);
                prepared = true;
            }
            emitting = true;
            Advance(0);
        }

        public void Complete()
        {
            if (!emitting || Kind == Activity.Lantern)
                throw new System.InvalidOperationException("Only a running workbench or gathering cue can finish.");
            emitting = false;
            // Keep both finishes inside the prefab budget even with lingering motes.
            // A wider, shorter burst separates gathering from slower craft embers.
            bool crafting = Kind == Activity.Workbench;
            Burst(Sparks, transform.position, crafting ? 14 : 18, crafting ? 1.15f : 1.6f,
                crafting ? 0.52f : 0.4f, 0.13f);
            if (crafting)
            {
                // A single expanding halo reads as a completion cue without
                // adding a light or implying that an inventory operation succeeded.
                var size = Completion.sizeOverLifetime;
                size.enabled = true;
                size.size = new ParticleSystem.MinMaxCurve(1, AnimationCurve.EaseInOut(0, 0.24f, 1, 1));
                Emit(Completion, transform.position, Vector3.up * 0.36f, 0.61f, 1.35f);
            }
        }

        private void OnEnable() => Begin();
        private void Update() => Advance(Time.deltaTime);

        internal static void PrepareParticles(ParticleSystem particles)
        {
            // Always start a pool lease with the same stream layout and lifetime
            // curve. An inherited local simulation space would drag an impact
            // along with its attacker, even after the weapon has moved away.
            particles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            particles.useAutoRandomSeed = false;
            particles.randomSeed = 417;
            var main = particles.main;
            main.playOnAwake = false;
            main.loop = false;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.simulationSpeed = 1;
            // The largest burst is 22 sparks. Ten extra slots cover overlapping
            // motes without allowing an unbounded additive overdraw spike.
            main.maxParticles = 32;
            main.startSpeed = 0;
            main.gravityModifier = 0;
            main.startSize3D = false;
            main.startColor = Color.white;
            var emission = particles.emission;
            emission.enabled = false;
            var shape = particles.shape;
            shape.enabled = false;
            var color = particles.colorOverLifetime;
            color.enabled = true;
            var fade = new Gradient();
            fade.SetKeys(new[] { new GradientColorKey(Color.white, 0), new GradientColorKey(Color.white, 1) },
                new[] { new GradientAlphaKey(1, 0), new GradientAlphaKey(0.76f, 0.45f), new GradientAlphaKey(0, 1) });
            color.color = fade;
            var renderer = particles.GetComponent<ParticleSystemRenderer>();
            renderer.renderMode = ParticleSystemRenderMode.Billboard;
            renderer.SetActiveVertexStreams(new System.Collections.Generic.List<ParticleSystemVertexStream>
            {
                ParticleSystemVertexStream.Position, ParticleSystemVertexStream.Color, ParticleSystemVertexStream.UV
            });
        }

        public void Advance(float seconds)
        {
            if (!emitting)
                return;
            if (!float.IsFinite(seconds) || seconds < 0)
                throw new System.ArgumentOutOfRangeException(nameof(seconds));
            elapsed += seconds;
            // Emitting by time instead of frame keeps the plume equally dense at
            // 30 and 120 Hz. Skip expired ambient motes after a long suspension.
            bool lantern = Kind == Activity.Lantern;
            float interval = lantern ? 0.18f : 0.09f;
            float lifetime = lantern ? 1.45f : 0.67f;
            if (elapsed - nextMote > lifetime)
                nextMote = elapsed;
            while (nextMote <= elapsed)
            {
                float angle = nextMote * 19.5f;
                Vector3 orbit = new Vector3(Mathf.Cos(angle), 0, Mathf.Sin(angle));
                float radius = Kind == Activity.Gather ? 0.21f : 0.13f;
                Vector3 velocity = Vector3.up * (lantern ? 0.26f : 0.51f) + orbit * 0.09f;
                Emit(Sparks, transform.position + orbit * radius, velocity, lifetime, lantern ? 0.066f : 0.103f);
                nextMote += interval;
            }
        }

        public static void Burst(ParticleSystem particles, Vector3 center, int count, float speed,
            float lifetime, float size)
        {
            // Golden-angle distribution avoids clumps and does not change Unity's
            // global random sequence, which other systems may rely on.
            for (int index = 0; index < count; index++)
            {
                float angle = 2.399963f * index;
                float height = Mathf.Lerp(-0.32f, 1, (index + 0.5f) / count);
                float radius = Mathf.Sqrt(1 - height * height);
                Vector3 direction = new Vector3(radius * Mathf.Cos(angle), height, radius * Mathf.Sin(angle));
                float variation = 0.72f + 0.28f * Mathf.Abs(Mathf.Sin(index));
                Emit(particles, center, direction * (speed * variation), lifetime * variation, size * variation);
            }
        }

        private static void Emit(ParticleSystem particles, Vector3 position, Vector3 velocity,
            float lifetime, float size)
        {
            if (!particles.isPlaying)
                particles.Play(false);
            var settings = new ParticleSystem.EmitParams
            {
                position = position,
                velocity = velocity,
                startSize = size,
                startLifetime = lifetime,
                startColor = Color.white
            };
            particles.Emit(settings, 1);
        }

        public void Interrupt()
        {
            elapsed = nextMote = 0;
            emitting = false;
            if (Sparks)
                Sparks.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            if (Completion)
                Completion.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        }

        private void OnDisable() => Interrupt();
#endif
    }
}
