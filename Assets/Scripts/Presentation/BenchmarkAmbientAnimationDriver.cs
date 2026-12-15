using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;

namespace GameProject3D.Presentation
{
    /// <summary>
    /// Lightweight presentation-only animation driver using Unity PlayableGraph so the benchmark
    /// character deforms cleanly during Standalone profiling and deterministically during filmstrip capture.
    /// </summary>
    public sealed class BenchmarkAmbientAnimationDriver : MonoBehaviour
    {
        [SerializeField] private Animator targetAnimator;
        [SerializeField] private AnimationClip idleClip;
        [SerializeField] private AnimationClip actionComboClip;
        [SerializeField] private bool playActionLoopInPlayMode = true;

        private PlayableGraph playableGraph;
        private AnimationClipPlayable activeClipPlayable;
        private bool graphCreated;

        public void ConfigureClips(Animator animator, AnimationClip idleAnimationClip, AnimationClip actionAnimationClip)
        {
            targetAnimator = animator;
            idleClip = idleAnimationClip;
            actionComboClip = actionAnimationClip;
        }

        private void OnEnable()
        {
#if UNITY_SERVER
            enabled = false;
            return;
#else
            if (Application.isPlaying)
            {
                InitializeRuntimePlayback();
            }
#endif
        }

        private void OnDisable()
        {
            DestroyGraph();
        }

        private void OnDestroy()
        {
            DestroyGraph();
        }

        private void InitializeRuntimePlayback()
        {
            if (targetAnimator == null)
            {
                targetAnimator = GetComponent<Animator>();
            }

            AnimationClip chosenClip = playActionLoopInPlayMode && actionComboClip != null ? actionComboClip : idleClip;
            if (targetAnimator == null || chosenClip == null)
            {
                return;
            }

            DestroyGraph();
            playableGraph = PlayableGraph.Create("BenchmarkCharacterPresentationGraph");
            playableGraph.SetTimeUpdateMode(DirectorUpdateMode.GameTime);

            AnimationPlayableOutput playableOutput = AnimationPlayableOutput.Create(playableGraph, "CharacterAnimation", targetAnimator);
            activeClipPlayable = AnimationClipPlayable.Create(playableGraph, chosenClip);
            activeClipPlayable.SetApplyFootIK(false);
            playableOutput.SetSourcePlayable(activeClipPlayable);
            playableGraph.Play();
            graphCreated = true;
        }

        private void Update()
        {
            if (!graphCreated || !playableGraph.IsValid())
            {
                return;
            }

            AnimationClip currentClip = activeClipPlayable.GetAnimationClip();
            if (currentClip == null || currentClip.length <= 0.0f)
            {
                return;
            }

            // Manually wrap non-looping imported FBX clips so continuous deformation persists for the 15s benchmark run.
            double currentTime = activeClipPlayable.GetTime();
            if (currentTime >= currentClip.length)
            {
                activeClipPlayable.SetTime(currentTime % currentClip.length);
            }
        }

        private void DestroyGraph()
        {
            if (graphCreated && playableGraph.IsValid())
            {
                playableGraph.Destroy();
            }

            graphCreated = false;
        }
    }
}
