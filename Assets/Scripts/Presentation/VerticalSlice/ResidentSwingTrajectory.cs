#if !UNITY_SERVER
using System;
using System.IO;
using UnityEngine;

namespace VerticalSlice
{
    // Names in the serialized data mirror the immutable exported JSON contract.
    [Serializable]
    public sealed class ResidentSwingTrajectory
    {
        [Serializable]
        public sealed class Window
        {
            public int startFrame;
            public int endFrame;
            public float startTimeSeconds;
            public float endTimeSeconds;

            internal bool Matches(int first, int last)
            {
                return startFrame == first && endFrame == last && first <= last
                    && OnFrame(first, startTimeSeconds) && OnFrame(last, endTimeSeconds);
            }
        }

        [Serializable]
        public sealed class Windows
        {
            public Window Anticipation;
            public Window ActiveOrImpact;
            public Window Recovery;
        }

        [Serializable]
        public sealed class Sample
        {
            public int frame;
            public float timeSeconds;
            public float[] position;

            public Vector3 Point => new Vector3(position[0], position[1], position[2]);

            internal bool Matches(int index)
            {
                return frame == index && OnFrame(index, timeSeconds) && position?.Length == 3
                    && float.IsFinite(position[0]) && float.IsFinite(position[1]) && float.IsFinite(position[2]);
            }
        }

        public string assetId;
        public string animationClipName;
        public string animationRevision;
        public string coordinateSpace;
        public int samplingRateHz;
        public Windows combatWindows;
        public Sample[] tipSamples;
        public Sample[] baseSamples;

        // The export defines inclusive windows on a 60 Hz grid. One microsecond
        // allows float conversion error but rejects a shift of even a single sample.
        public const int SamplesPerSecond = 60;
        private static bool OnFrame(int frame, float time) =>
            Mathf.Abs(time - (float)frame / SamplesPerSecond) < 0.000001f;

        public static ResidentSwingTrajectory Load(TextAsset source, int swing)
        {
            if (!source)
                throw new ArgumentNullException(nameof(source));
            var data = JsonUtility.FromJson<ResidentSwingTrajectory>(source.text);
            if (data == null)
                throw new InvalidDataException("Empty swing export " + source.name);
            data.Validate(swing);
            return data;
        }

        public void Validate(int swing)
        {
            if (assetId != "Character_VerticalSliceResident"
                || animationClipName != $"Animation_Resident_ActionSwing_{swing:00}"
                || coordinateSpace != "UnityCharacterRootSpace_PlusXRight_PlusYUp_PlusZForward_Meters"
                || samplingRateHz != SamplesPerSecond || string.IsNullOrEmpty(animationRevision)
                || tipSamples == null || baseSamples == null || tipSamples.Length != baseSamples.Length)
                throw new InvalidDataException("Incompatible swing export " + animationClipName);

            Windows windows = combatWindows;
            if (windows?.Anticipation == null || windows.ActiveOrImpact == null || windows.Recovery == null
                || !windows.Anticipation.Matches(0, windows.ActiveOrImpact.startFrame - 1)
                || !windows.ActiveOrImpact.Matches(windows.ActiveOrImpact.startFrame, windows.Recovery.startFrame - 1)
                || !windows.Recovery.Matches(windows.Recovery.startFrame, tipSamples.Length - 1))
                throw new InvalidDataException("Non-contiguous presentation windows in " + animationClipName);
            for (int index = 0; index < tipSamples.Length; index++)
            {
                if (tipSamples[index]?.Matches(index) != true || baseSamples[index]?.Matches(index) != true)
                    throw new InvalidDataException($"Invalid sample {index} in {animationClipName}.");
            }
        }

        public static Vector3 Interpolate(Sample[] samples, float frame)
        {
            int first = Mathf.FloorToInt(frame);
            int second = Mathf.Min(first + 1, samples.Length - 1);
            return Vector3.Lerp(samples[first].Point, samples[second].Point, frame - first);
        }
    }
}
#endif
