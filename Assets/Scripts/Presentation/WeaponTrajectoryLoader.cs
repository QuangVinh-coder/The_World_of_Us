using System;
using System.IO;
using UnityEngine;

namespace GameProject3D.Presentation
{
    /// <summary>
    /// Identifies the read-only presentation phase derived from an exported weapon trajectory clip.
    /// This enum drives visual opacity, dissolve, and impact burst cues only; it never authorizes gameplay hits.
    /// </summary>
    public enum CombatPresentationPhase
    {
        Idle = 0,
        Anticipation = 1,
        ActiveOrImpact = 2,
        Recovery = 3
    }

    [Serializable]
    public sealed class CombatWindowRange
    {
        public int startFrame;
        public int endFrame;
        public float startTimeSeconds;
        public float endTimeSeconds;
    }

    [Serializable]
    public sealed class CombatWindowCollection
    {
        public CombatWindowRange Anticipation;
        public CombatWindowRange ActiveOrImpact;
        public CombatWindowRange Recovery;
    }

    [Serializable]
    public sealed class TrajectoryPositionSample
    {
        public int frame;
        public float timeSeconds;
        public float[] position;

        public Vector3 ToVector3()
        {
            if (position == null || position.Length < 3)
            {
                return Vector3.zero;
            }

            return new Vector3(position[0], position[1], position[2]);
        }
    }

    [Serializable]
    public sealed class WeaponTrajectoryDocument
    {
        public string assetId;
        public string animationClipName;
        public string animationRevision;
        public string coordinateSpace;
        public float samplingRateHz;
        public CombatWindowCollection combatWindows;
        public TrajectoryPositionSample[] tipSamples;
        public TrajectoryPositionSample[] baseSamples;

        /// <summary>
        /// Total clip duration in seconds derived from the final validated trajectory sample.
        /// </summary>
        public float DurationSeconds
        {
            get
            {
                if (tipSamples == null || tipSamples.Length == 0)
                {
                    return 0.0f;
                }

                return Mathf.Max(0.0f, tipSamples[tipSamples.Length - 1].timeSeconds);
            }
        }
    }

    /// <summary>
    /// Validates and samples exported weapon_tip_trajectory.json files for visual arc alignment.
    /// Fails loudly with structured diagnostics on malformed inputs so misaligned combat VFX never ship silently.
    /// </summary>
    public static class WeaponTrajectoryLoader
    {
        // Minimum of two samples is required to interpolate a continuous weapon sweep segment.
        public const int MinimumRequiredSampleCount = 2;

        // Sampling rates below 1 Hz cannot resolve sub-second anticipation/active combat windows.
        public const float MinimumValidSamplingRateHz = 1.0f;

        /// <summary>
        /// Parses and validates a trajectory JSON TextAsset bound in a Unity scene or prefab.
        /// </summary>
        public static bool TryLoadFromTextAsset(
            TextAsset trajectoryJsonAsset,
            out WeaponTrajectoryDocument document,
            out string validationError)
        {
            document = null;
            if (trajectoryJsonAsset == null)
            {
                validationError = "Trajectory TextAsset reference is null.";
                Debug.LogError($"[WeaponTrajectoryLoader] Validation failed: {validationError}");
                return false;
            }

            return TryLoadFromJsonText(trajectoryJsonAsset.text, trajectoryJsonAsset.name, out document, out validationError);
        }

        /// <summary>
        /// Reads, parses, and validates a trajectory JSON file directly from disk (Editor or offline tooling).
        /// </summary>
        public static bool TryLoadFromFile(
            string filePath,
            out WeaponTrajectoryDocument document,
            out string validationError)
        {
            document = null;
            if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            {
                validationError = $"Trajectory file does not exist at path '{filePath}'.";
                Debug.LogError($"[WeaponTrajectoryLoader] Validation failed: {validationError}");
                return false;
            }

            try
            {
                string rawJson = File.ReadAllText(filePath);
                return TryLoadFromJsonText(rawJson, filePath, out document, out validationError);
            }
            catch (Exception exception)
            {
                validationError = $"Failed reading trajectory file '{filePath}': {exception.Message}";
                Debug.LogError($"[WeaponTrajectoryLoader] {validationError}");
                return false;
            }
        }

        /// <summary>
        /// Parses raw JSON content and validates contract fields required by Contracts/asset_contract.json.
        /// </summary>
        public static bool TryLoadFromJsonText(
            string rawJson,
            string sourceLabel,
            out WeaponTrajectoryDocument document,
            out string validationError)
        {
            document = null;
            if (string.IsNullOrWhiteSpace(rawJson))
            {
                validationError = $"Trajectory JSON from '{sourceLabel}' is empty.";
                Debug.LogError($"[WeaponTrajectoryLoader] Validation failed: {validationError}");
                return false;
            }

            try
            {
                document = JsonUtility.FromJson<WeaponTrajectoryDocument>(rawJson);
            }
            catch (Exception exception)
            {
                validationError = $"JSON deserialization failed for '{sourceLabel}': {exception.Message}";
                Debug.LogError($"[WeaponTrajectoryLoader] {validationError}");
                document = null;
                return false;
            }

            if (!ValidateDocument(document, out validationError))
            {
                Debug.LogError($"[WeaponTrajectoryLoader] Contract validation failed for '{sourceLabel}': {validationError}");
                document = null;
                return false;
            }

            return true;
        }

        /// <summary>
        /// Checks required metadata, sample counts, finite vector coordinates, and combat window integrity.
        /// </summary>
        public static bool ValidateDocument(WeaponTrajectoryDocument document, out string validationError)
        {
            if (document == null)
            {
                validationError = "Deserialized trajectory document is null.";
                return false;
            }

            if (string.IsNullOrWhiteSpace(document.assetId))
            {
                validationError = "Missing required 'assetId' field.";
                return false;
            }

            if (string.IsNullOrWhiteSpace(document.animationRevision))
            {
                validationError = "Missing required 'animationRevision' field.";
                return false;
            }

            if (document.samplingRateHz < MinimumValidSamplingRateHz)
            {
                validationError = $"Invalid 'samplingRateHz' ({document.samplingRateHz}); expected >= {MinimumValidSamplingRateHz}.";
                return false;
            }

            if (document.tipSamples == null || document.tipSamples.Length < MinimumRequiredSampleCount)
            {
                int actualCount = document.tipSamples == null ? 0 : document.tipSamples.Length;
                validationError = $"Insufficient 'tipSamples' ({actualCount}); expected >= {MinimumRequiredSampleCount}.";
                return false;
            }

            if (document.baseSamples == null || document.baseSamples.Length < MinimumRequiredSampleCount)
            {
                int actualCount = document.baseSamples == null ? 0 : document.baseSamples.Length;
                validationError = $"Insufficient 'baseSamples' ({actualCount}); expected >= {MinimumRequiredSampleCount}.";
                return false;
            }

            if (document.tipSamples.Length != document.baseSamples.Length)
            {
                validationError = $"Sample count mismatch: tipSamples={document.tipSamples.Length}, baseSamples={document.baseSamples.Length}.";
                return false;
            }

            if (document.combatWindows == null
                || document.combatWindows.Anticipation == null
                || document.combatWindows.ActiveOrImpact == null
                || document.combatWindows.Recovery == null)
            {
                validationError = "Missing required combatWindows (Anticipation, ActiveOrImpact, Recovery).";
                return false;
            }

            for (int sampleIndex = 0; sampleIndex < document.tipSamples.Length; ++sampleIndex)
            {
                if (!ValidateSample(document.tipSamples[sampleIndex], "tipSamples", sampleIndex, out validationError)
                    || !ValidateSample(document.baseSamples[sampleIndex], "baseSamples", sampleIndex, out validationError))
                {
                    return false;
                }
            }

            validationError = string.Empty;
            return true;
        }

        /// <summary>
        /// Linearly interpolates the character-root-space weapon tip and base positions at the specified clip time.
        /// </summary>
        public static void SamplePositionsAtTime(
            WeaponTrajectoryDocument document,
            float timeSeconds,
            out Vector3 basePositionLocal,
            out Vector3 tipPositionLocal)
        {
            basePositionLocal = Vector3.zero;
            tipPositionLocal = Vector3.forward;

            if (document == null || document.tipSamples == null || document.tipSamples.Length < MinimumRequiredSampleCount)
            {
                return;
            }

            int lastIndex = document.tipSamples.Length - 1;
            float clampedTime = Mathf.Clamp(timeSeconds, document.tipSamples[0].timeSeconds, document.tipSamples[lastIndex].timeSeconds);

            int lowerIndex = 0;
            for (int index = 0; index < lastIndex; ++index)
            {
                if (document.tipSamples[index + 1].timeSeconds >= clampedTime)
                {
                    lowerIndex = index;
                    break;
                }

                lowerIndex = index;
            }

            int upperIndex = Mathf.Min(lowerIndex + 1, lastIndex);
            float lowerTime = document.tipSamples[lowerIndex].timeSeconds;
            float upperTime = document.tipSamples[upperIndex].timeSeconds;
            float segmentDuration = Mathf.Max(upperTime - lowerTime, 1e-5f);
            float interpolationFactor = Mathf.Clamp01((clampedTime - lowerTime) / segmentDuration);

            Vector3 baseStart = document.baseSamples[lowerIndex].ToVector3();
            Vector3 baseEnd = document.baseSamples[upperIndex].ToVector3();
            Vector3 tipStart = document.tipSamples[lowerIndex].ToVector3();
            Vector3 tipEnd = document.tipSamples[upperIndex].ToVector3();

            basePositionLocal = Vector3.Lerp(baseStart, baseEnd, interpolationFactor);
            tipPositionLocal = Vector3.Lerp(tipStart, tipEnd, interpolationFactor);
        }

        /// <summary>
        /// Maps a clip timestamp in seconds to the exported Anticipation, ActiveOrImpact, or Recovery phase.
        /// </summary>
        public static CombatPresentationPhase ResolveCombatPhase(WeaponTrajectoryDocument document, float timeSeconds)
        {
            if (document == null || document.combatWindows == null)
            {
                return CombatPresentationPhase.Idle;
            }

            if (timeSeconds <= document.combatWindows.Anticipation.endTimeSeconds)
            {
                return CombatPresentationPhase.Anticipation;
            }

            if (timeSeconds <= document.combatWindows.ActiveOrImpact.endTimeSeconds)
            {
                return CombatPresentationPhase.ActiveOrImpact;
            }

            return CombatPresentationPhase.Recovery;
        }

        private static bool ValidateSample(
            TrajectoryPositionSample sample,
            string collectionName,
            int sampleIndex,
            out string validationError)
        {
            if (sample == null || sample.position == null || sample.position.Length != 3)
            {
                validationError = $"{collectionName}[{sampleIndex}] must contain a 3-component position array.";
                return false;
            }

            for (int axis = 0; axis < 3; ++axis)
            {
                float coordinate = sample.position[axis];
                if (float.IsNaN(coordinate) || float.IsInfinity(coordinate))
                {
                    validationError = $"{collectionName}[{sampleIndex}].position[{axis}] is non-finite.";
                    return false;
                }
            }

            validationError = string.Empty;
            return true;
        }
    }
}
