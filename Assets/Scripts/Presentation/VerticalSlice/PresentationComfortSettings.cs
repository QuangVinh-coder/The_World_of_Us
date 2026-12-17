using System;
using UnityEngine;

namespace VerticalSlice
{
    [Serializable]
    public sealed class PresentationComfortSettings : ISerializationCallbackReceiver
    {
        [SerializeField, Range(0, 1)] private float cameraImpulseScale = 1;
        [SerializeField, Range(0, 1)] private float hitstopScale = 1;
        [SerializeField, Range(0, 1)] private float flashIntensityScale = 1;

        // Zero disables the cue. One preserves the approved maximum. Invalid
        // input must never propagate a non-finite offset to the camera.
        private static float Limit(float value) => float.IsFinite(value) ? Mathf.Clamp01(value) : 0;

        public float CameraImpulseScale
        {
            get => cameraImpulseScale;
            set => cameraImpulseScale = Limit(value);
        }

        public float HitstopScale
        {
            get => hitstopScale;
            set => hitstopScale = Limit(value);
        }

        public float FlashIntensityScale
        {
            get => flashIntensityScale;
            set => flashIntensityScale = Limit(value);
        }

        public void OnBeforeSerialize() => Clamp();
        public void OnAfterDeserialize() => Clamp();

        private void Clamp()
        {
            CameraImpulseScale = cameraImpulseScale;
            HitstopScale = hitstopScale;
            FlashIntensityScale = flashIntensityScale;
        }
    }
}
