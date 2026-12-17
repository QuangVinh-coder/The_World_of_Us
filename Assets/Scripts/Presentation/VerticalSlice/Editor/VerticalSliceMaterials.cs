#if UNITY_EDITOR && !UNITY_SERVER
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using static VerticalSlice.Editor.VerticalSliceShaderAudit;

namespace VerticalSlice.Editor
{
    public static class VerticalSliceMaterials
    {
        public static Material Find(string name) => Load<Material>($"{Materials}Material_{name}.mat");

        public static void Verify()
        {
            // Inspect imported assets exactly as delivered. Recreating them
            // before capture could hide a broken GUID or an incorrect queue.
            CheckSurface("Resident", "Resident", "CharacterToon");
            CheckSurface("FaceOverlay", "Resident", "CharacterToon");
            CheckSurface("Sentinel", "Frontier", "CharacterToon");
            CheckSurface("Architecture", "Settlement", "WorldStylized");
            CheckSurface("SettlementProps", "Settlement", "WorldStylized");
            CheckSurface("FrontierProps", "Frontier", "WorldStylized");
            CheckSurface("Rock", "Frontier", "WorldStylized");
            CheckSurface("Tree", "Frontier", "FoliageWind");
            CheckSurface("Grass", "Frontier", "FoliageWind");
            CheckSurface("Meadow", null, "WorldStylized");
            CheckSurface("Courtyard", null, "WorldStylized");

            foreach (string name in new[] { "Slash", "Impact", "Gather", "Workbench", "Completion", "Lantern" })
            {
                GameObject prefab = Load<GameObject>($"{Materials}Effect_{name}.prefab");
                Material material = Find(name);
                if (!prefab.TryGetComponent(out Renderer renderer) || renderer.sharedMaterial != material
                    || material.shader != Load<Shader>(ShaderPath("ArcaneVFX")))
                    throw new InvalidDataException($"Unbound arcane material on {name}.");
                if (name == "Slash")
                {
                    if (!prefab.GetComponent<MeshFilter>() || !(renderer is MeshRenderer))
                        throw new InvalidDataException("Expected a dynamic ribbon mesh.");
                }
                else if (!prefab.TryGetComponent(out ParticleSystem particles) || particles.main.playOnAwake
                    || particles.emission.enabled || !(renderer is ParticleSystemRenderer))
                    throw new InvalidDataException("Expected event-driven particles on " + name);
            }

            var profile = Load<VolumeProfile>(Materials + "Volume_VerticalSlice_LookDev.asset");
            // Keep diffuse white below bloom and preserve corner visibility.
            // Only the HDR effects should exceed the glow threshold.
            if (!profile.TryGet(out Tonemapping tone) || tone.mode.value != TonemappingMode.Neutral
                || !profile.TryGet(out Bloom bloom) || bloom.threshold.value <= 1 || bloom.intensity.value <= 0
                || !profile.TryGet(out Vignette vignette) || vignette.intensity.value <= 0)
                throw new InvalidDataException("The look development profile lost a required override.");
        }

        private static void CheckMap(Material material, string atlas, string channel, string property)
        {
            string path = $"{Art}Textures/Texture_{atlas}_{channel}.png";
            var importer = AssetImporter.GetAtPath(path) as TextureImporter;
            bool color = channel == "BaseColor" || channel == "Emission";
            if (!importer || importer.sRGBTexture != color || (channel == "Normal"
                && importer.textureType != TextureImporterType.NormalMap)
                || material.GetTexture(property) != Load<Texture2D>(path))
                throw new InvalidDataException($"Unexpected texture or color space for {material.name} at {path}.");
        }

        private static void CheckSurface(string name, string atlas, string shaderName)
        {
            Material material = Find(name);
            bool overlay = name == "FaceOverlay";
            if (material.shader != Load<Shader>(ShaderPath(shaderName))
                || material.renderQueue != (int)(overlay ? RenderQueue.Transparent : RenderQueue.AlphaTest)
                || material.GetFloat("_ZWrite") != (overlay ? 0 : 1)
                || material.GetFloat("_SourceBlend") != (int)(overlay ? BlendMode.SrcAlpha : BlendMode.One)
                || material.GetFloat("_DestinationBlend") != (int)(overlay ? BlendMode.OneMinusSrcAlpha : BlendMode.Zero))
                throw new InvalidDataException("Invalid surface settings on " + name);
            if (atlas == null)
                return;
            CheckMap(material, atlas, "BaseColor", "_BaseMap");
            CheckMap(material, atlas, "Normal", "_NormalMap");
            CheckMap(material, atlas, "PackedMask", "_PackedMask");
            if (name == "FrontierProps")
                CheckMap(material, atlas, "Emission", "_EmissionMap");
        }
    }
}
#endif
