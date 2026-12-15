using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace GameProject3D.Presentation.Editor
{
    /// <summary>
    /// Creates procedural <= 1024 VFX masks, stylized ground textures, URP material instances,
    /// the benchmark-local VolumeProfile, and reusable VFX prefabs strictly inside VFX-Combat-Executor's Write Boundary.
    /// </summary>
    internal static class BenchmarkAssetFactory
    {
        public const string MaterialsRootPath = "Assets/Materials/Benchmark";
        public const string VfxRootPath = "Assets/VFX/Benchmark";

        // Bounded particle budgets keep GPU overdraw and memory footprint negligible on RTX 3050 4096 MiB VRAM.
        private const int LanternWispMaxParticles = 40;
        private const int ImpactBurstMaxParticles = 64;

        public static void EnsureOutputDirectoriesExist()
        {
            Directory.CreateDirectory(Path.GetFullPath(MaterialsRootPath));
            Directory.CreateDirectory(Path.GetFullPath(VfxRootPath));
            Directory.CreateDirectory(Path.GetFullPath("Assets/Scenes"));
        }

        public static Material CreateSurfaceMaterial(
            string assetPath,
            Shader shader,
            string baseColorPath,
            string normalPath,
            string packedMaskPath,
            string emissionPath,
            Color emissionColorHdr,
            float rampThreshold,
            float rampSmoothness,
            Color shadowTint,
            float rimStrength,
            float specularStrength)
        {
            Material material = LoadOrCreateMaterial(assetPath, shader);
            material.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>(baseColorPath));
            material.SetColor("_BaseColor", Color.white);
            material.SetTexture("_BumpMap", AssetDatabase.LoadAssetAtPath<Texture2D>(normalPath));
            material.SetFloat("_BumpScale", 1.0f);
            material.SetTexture("_PackedMaskMap", AssetDatabase.LoadAssetAtPath<Texture2D>(packedMaskPath));
            material.SetFloat("_MetallicScale", 1.0f);
            material.SetFloat("_SmoothnessScale", 1.0f);
            material.SetFloat("_OcclusionStrength", 0.85f);
            material.SetFloat("_RampThreshold", rampThreshold);
            material.SetFloat("_RampSmoothness", rampSmoothness);
            material.SetColor("_ShadowTintColor", shadowTint);
            material.SetFloat("_AmbientStrength", 0.92f);
            material.SetColor("_SpecularColor", new Color(1.0f, 0.96f, 0.88f, 1.0f));
            material.SetFloat("_SpecularThreshold", 0.80f);
            material.SetFloat("_SpecularSmoothness", 0.10f);
            material.SetFloat("_SpecularStrength", specularStrength);
            material.SetColor("_RimColor", new Color(0.98f, 0.94f, 0.82f, 1.0f));
            material.SetFloat("_RimPower", 3.2f);
            material.SetFloat("_RimStrength", rimStrength);

            if (!string.IsNullOrEmpty(emissionPath))
            {
                material.SetTexture("_EmissionMap", AssetDatabase.LoadAssetAtPath<Texture2D>(emissionPath));
                material.SetColor("_EmissionColor", emissionColorHdr);
            }
            else
            {
                material.SetTexture("_EmissionMap", Texture2D.blackTexture);
                material.SetColor("_EmissionColor", Color.black);
            }

            EditorUtility.SetDirty(material);
            return material;
        }

        public static Material CreateFoliageMaterial(
            string assetPath,
            Shader shader,
            string baseColorPath,
            Color sunlitTint,
            Color shadedTint,
            float canopyGradientStart,
            float canopyGradientSpan,
            float windSpeed,
            float windAmplitude,
            float windMaskStartHeight,
            float windMaskHeight)
        {
            Material material = LoadOrCreateMaterial(assetPath, shader);
            material.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>(baseColorPath));
            material.SetColor("_BaseColor", Color.white);
            material.SetFloat("_AlphaCutoff", 0.5f);
            material.SetColor("_SunlitCanopyTint", sunlitTint);
            material.SetColor("_ShadedCanopyTint", shadedTint);
            material.SetFloat("_CanopyGradientStart", canopyGradientStart);
            material.SetFloat("_CanopyGradientSpan", canopyGradientSpan);
            material.SetFloat("_RampThreshold", 0.05f);
            material.SetFloat("_RampSmoothness", 0.28f);
            material.SetColor("_SubsurfaceColor", new Color(0.88f, 0.98f, 0.50f, 1.0f));
            material.SetFloat("_SubsurfaceStrength", 0.35f);
            material.SetFloat("_AmbientStrength", 0.95f);
            material.SetFloat("_WindSpeed", windSpeed);
            material.SetFloat("_WindAmplitude", windAmplitude);
            material.SetFloat("_WindFrequency", 1.35f);
            material.SetFloat("_WindMaskStartHeight", windMaskStartHeight);
            material.SetFloat("_WindMaskHeight", windMaskHeight);
            EditorUtility.SetDirty(material);
            return material;
        }

        public static Material CreateGroundMaterial(string assetPath, Shader shader, Texture2D groundBaseColor)
        {
            Material material = LoadOrCreateMaterial(assetPath, shader);
            material.SetTexture("_BaseMap", groundBaseColor);
            material.SetColor("_BaseColor", Color.white);
            material.SetFloat("_MetallicScale", 0.0f);
            material.SetFloat("_SmoothnessScale", 0.18f);
            material.SetFloat("_OcclusionStrength", 0.40f);
            material.SetFloat("_RampThreshold", 0.08f);
            material.SetFloat("_RampSmoothness", 0.30f);
            material.SetColor("_ShadowTintColor", new Color(0.42f, 0.50f, 0.58f, 1.0f));
            material.SetFloat("_AmbientStrength", 0.96f);
            material.SetFloat("_SpecularStrength", 0.12f);
            material.SetFloat("_RimStrength", 0.05f);
            material.SetTexture("_EmissionMap", Texture2D.blackTexture);
            material.SetColor("_EmissionColor", Color.black);
            EditorUtility.SetDirty(material);
            return material;
        }

        public static Material CreateProceduralSkyMaterial(string assetPath, Shader shader)
        {
            Material material = LoadOrCreateMaterial(assetPath, shader);
            material.SetFloat("_SunDisk", 2.0f);
            material.SetFloat("_SunSize", 0.045f);
            material.SetFloat("_SunSizeConvergence", 5.5f);
            material.SetFloat("_AtmosphereThickness", 0.88f);
            material.SetColor("_SkyTint", new Color(0.42f, 0.68f, 0.95f, 1.0f));
            material.SetColor("_GroundColor", new Color(0.54f, 0.62f, 0.52f, 1.0f));
            material.SetFloat("_Exposure", 1.15f);
            EditorUtility.SetDirty(material);
            return material;
        }

        public static Material CreateSlashMaterial(string assetPath, Shader shader, Texture2D flowMask)
        {
            Material material = LoadOrCreateMaterial(assetPath, shader);
            material.SetTexture("_FlowMaskMap", flowMask);
            material.SetVector("_ScrollSpeed", new Vector4(-1.85f, 0.25f, 0.90f, -0.45f));
            material.SetFloat("_DistortionStrength", 0.14f);
            material.SetColor("_CoreColor", new Color(0.02f, 0.52f, 1.38f, 1.0f));
            material.SetColor("_EdgeEmissionColor", new Color(3.45f, 1.75f, 0.32f, 1.0f));
            material.SetFloat("_EdgeEmissionWidth", 0.22f);
            material.SetFloat("_DissolveProgress", 0.10f);
            material.SetFloat("_DissolveEdgeSoftness", 0.12f);
            material.SetFloat("_TipFocusPower", 1.35f);
            material.SetFloat("_Opacity", 0.98f);
            EditorUtility.SetDirty(material);
            return material;
        }

        public static Material CreateParticleMaterial(
            string assetPath,
            Shader shader,
            Texture2D glowTexture,
            Color tintColorHdr,
            bool isAdditive)
        {
            Material material = LoadOrCreateMaterial(assetPath, shader);
            material.SetTexture("_BaseMap", glowTexture);
            material.SetColor("_BaseColor", tintColorHdr);
            material.SetFloat("_Surface", 1.0f);
            material.SetFloat("_Blend", isAdditive ? 2.0f : 0.0f);
            material.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            material.SetFloat("_DstBlend", (float)(isAdditive ? BlendMode.One : BlendMode.OneMinusSrcAlpha));
            material.SetFloat("_ZWrite", 0.0f);
            material.SetFloat("_Cull", (float)CullMode.Off);
            material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            if (isAdditive)
            {
                material.EnableKeyword("_BLENDMODE_ADD");
            }

            material.renderQueue = (int)RenderQueue.Transparent;
            EditorUtility.SetDirty(material);
            return material;
        }

        public static VolumeProfile CreateOrUpdateBenchmarkVolumeProfile(string assetPath)
        {
            if (AssetDatabase.LoadAssetAtPath<VolumeProfile>(assetPath) != null)
            {
                AssetDatabase.DeleteAsset(assetPath);
            }

            VolumeProfile profile = ScriptableObject.CreateInstance<VolumeProfile>();
            AssetDatabase.CreateAsset(profile, assetPath);

            Tonemapping tonemapping = profile.Add<Tonemapping>(true);
            tonemapping.mode.Override(TonemappingMode.Neutral);

            Bloom bloom = profile.Add<Bloom>(true);
            bloom.threshold.Override(1.05f);
            bloom.intensity.Override(0.32f);
            bloom.scatter.Override(0.55f);
            bloom.highQualityFiltering.Override(true);

            ColorAdjustments colorAdjustments = profile.Add<ColorAdjustments>(true);
            colorAdjustments.postExposure.Override(0.12f);
            colorAdjustments.contrast.Override(8.0f);
            colorAdjustments.saturation.Override(10.0f);

            Vignette vignette = profile.Add<Vignette>(true);
            vignette.intensity.Override(0.14f);
            vignette.smoothness.Override(0.32f);

            foreach (VolumeComponent component in profile.components)
            {
                component.hideFlags = HideFlags.HideInHierarchy | HideFlags.HideInInspector;
                AssetDatabase.AddObjectToAsset(component, profile);
            }

            EditorUtility.SetDirty(profile);
            return profile;
        }

        public static GameObject CreateLanternWispsPrefab(string prefabPath, Material wispMaterial)
        {
            GameObject root = new GameObject("VFX_ArcaneLanternWisps");

            // Layer 1: Gently orbiting warm arcane firefly motes rising around the courtyard lantern.
            ParticleSystem motes = root.AddComponent<ParticleSystem>();
            var main = motes.main;
            main.duration = 4.0f;
            main.loop = true;
            main.prewarm = true;
            main.startLifetime = new ParticleSystem.MinMaxCurve(1.8f, 3.2f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.08f, 0.22f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.065f, 0.15f);
            main.startColor = new ParticleSystem.MinMaxGradient(
                new Color(1.0f, 0.84f, 0.36f, 0.98f),
                new Color(0.45f, 0.95f, 1.0f, 0.92f));
            main.maxParticles = LanternWispMaxParticles;
            main.simulationSpace = ParticleSystemSimulationSpace.World;

            var emission = motes.emission;
            emission.rateOverTime = 16.0f;

            var shape = motes.shape;
            shape.shapeType = ParticleSystemShapeType.Sphere;
            shape.radius = 0.45f;

            // Keep all linear and orbital velocity curves in matching TwoConstants mode so Unity emits zero warnings.
            var velocity = motes.velocityOverLifetime;
            velocity.enabled = true;
            velocity.x = new ParticleSystem.MinMaxCurve(-0.04f, 0.04f);
            velocity.y = new ParticleSystem.MinMaxCurve(0.14f, 0.30f);
            velocity.z = new ParticleSystem.MinMaxCurve(-0.04f, 0.04f);
            velocity.orbitalX = new ParticleSystem.MinMaxCurve(0.0f, 0.0f);
            velocity.orbitalY = new ParticleSystem.MinMaxCurve(0.65f, 1.25f);
            velocity.orbitalZ = new ParticleSystem.MinMaxCurve(0.0f, 0.0f);
            velocity.radial = new ParticleSystem.MinMaxCurve(0.0f, 0.0f);

            var colorOverLifetime = motes.colorOverLifetime;
            colorOverLifetime.enabled = true;
            Gradient fadeGradient = new Gradient();
            fadeGradient.SetKeys(
                new[] { new GradientColorKey(new Color(1.0f, 0.92f, 0.65f), 0.0f), new GradientColorKey(new Color(0.75f, 0.96f, 1.0f), 1.0f) },
                new[] { new GradientAlphaKey(0.0f, 0.0f), new GradientAlphaKey(1.0f, 0.25f), new GradientAlphaKey(0.85f, 0.72f), new GradientAlphaKey(0.0f, 1.0f) });
            colorOverLifetime.color = fadeGradient;

            ParticleSystemRenderer motesRenderer = root.GetComponent<ParticleSystemRenderer>();
            motesRenderer.sharedMaterial = wispMaterial;
            motesRenderer.shadowCastingMode = ShadowCastingMode.Off;
            motesRenderer.receiveShadows = false;

            // Layer 2: Soft breathing lantern halo anchored at the glowing crystal core.
            GameObject auraChild = new GameObject("LanternGlowHalo");
            auraChild.transform.SetParent(root.transform, false);
            ParticleSystem aura = auraChild.AddComponent<ParticleSystem>();
            var auraMain = aura.main;
            auraMain.loop = true;
            auraMain.prewarm = true;
            auraMain.startLifetime = 2.0f;
            auraMain.startSpeed = 0.0f;
            auraMain.startSize = 0.82f;
            auraMain.startColor = new Color(1.0f, 0.78f, 0.36f, 0.32f);
            auraMain.maxParticles = 4;

            var auraEmission = aura.emission;
            auraEmission.rateOverTime = 1.5f;

            var auraShape = aura.shape;
            auraShape.enabled = false;

            ParticleSystemRenderer auraRenderer = auraChild.GetComponent<ParticleSystemRenderer>();
            auraRenderer.sharedMaterial = wispMaterial;
            auraRenderer.shadowCastingMode = ShadowCastingMode.Off;
            auraRenderer.receiveShadows = false;

            GameObject savedPrefab = PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
            Object.DestroyImmediate(root);
            return savedPrefab;
        }

        public static GameObject CreateActionSlashPrefab(string prefabPath, Material slashMaterial)
        {
            GameObject root = new GameObject("VFX_ActionArcSlash");
            root.AddComponent<MeshFilter>();
            MeshRenderer renderer = root.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = slashMaterial;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.enabled = false;

            GameObject savedPrefab = PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
            Object.DestroyImmediate(root);
            return savedPrefab;
        }

        public static GameObject CreateImpactBurstPrefab(string prefabPath, Material impactMaterial)
        {
            GameObject root = new GameObject("VFX_ImpactBurst");
            ParticleSystem burst = root.AddComponent<ParticleSystem>();

            var main = burst.main;
            main.duration = 0.55f;
            main.loop = false;
            main.playOnAwake = false;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.22f, 0.45f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(2.2f, 5.4f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.10f, 0.24f);
            main.startColor = new ParticleSystem.MinMaxGradient(
                new Color(0.45f, 1.0f, 1.0f, 1.0f),
                new Color(1.0f, 0.88f, 0.42f, 1.0f));
            main.maxParticles = ImpactBurstMaxParticles;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.stopAction = ParticleSystemStopAction.None;

            var emission = burst.emission;
            emission.rateOverTime = 0.0f;
            emission.SetBursts(new[] { new ParticleSystem.Burst(0.0f, 28) });

            var shape = burst.shape;
            shape.shapeType = ParticleSystemShapeType.Sphere;
            shape.radius = 0.14f;

            var limitVelocity = burst.limitVelocityOverLifetime;
            limitVelocity.enabled = true;
            limitVelocity.dampen = 0.18f;
            limitVelocity.limit = 1.6f;

            var sizeOverLifetime = burst.sizeOverLifetime;
            sizeOverLifetime.enabled = true;
            sizeOverLifetime.size = new ParticleSystem.MinMaxCurve(1.0f, AnimationCurve.EaseInOut(0.0f, 1.0f, 1.0f, 0.0f));

            ParticleSystemRenderer renderer = root.GetComponent<ParticleSystemRenderer>();
            renderer.renderMode = ParticleSystemRenderMode.Stretch;
            renderer.lengthScale = 2.4f;
            renderer.velocityScale = 0.12f;
            renderer.sharedMaterial = impactMaterial;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;

            GameObject savedPrefab = PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
            Object.DestroyImmediate(root);
            return savedPrefab;
        }

        public static Mesh CreateOrUpdateDioramaGroundMesh(string assetPath)
        {
            const int gridResolution = 40;
            const float worldSizeMeters = 44.0f;
            const float halfSize = worldSizeMeters * 0.5f;

            Mesh mesh = AssetDatabase.LoadAssetAtPath<Mesh>(assetPath);
            bool createdNew = false;
            if (mesh == null)
            {
                mesh = new Mesh { name = "Mesh_StylizedDioramaGround" };
                createdNew = true;
            }

            int vertexPerSide = gridResolution + 1;
            Vector3[] vertices = new Vector3[vertexPerSide * vertexPerSide];
            Vector2[] uvs = new Vector2[vertexPerSide * vertexPerSide];
            int[] triangles = new int[gridResolution * gridResolution * 6];

            for (int z = 0; z < vertexPerSide; ++z)
            {
                float normalizedZ = z / (float)gridResolution;
                float worldZ = -halfSize + normalizedZ * worldSizeMeters;
                for (int x = 0; x < vertexPerSide; ++x)
                {
                    float normalizedX = x / (float)gridResolution;
                    float worldX = -halfSize + normalizedX * worldSizeMeters;

                    float radialDistance = Mathf.Sqrt(worldX * worldX + worldZ * worldZ);
                    float hillMask = Mathf.SmoothStep(0.0f, 1.0f, Mathf.Clamp01((radialDistance - 10.5f) / 11.5f));
                    float rollingElevation = (Mathf.Sin(worldX * 0.24f) * Mathf.Cos(worldZ * 0.21f) * 0.85f + 1.15f) * hillMask;

                    int vertexIndex = z * vertexPerSide + x;
                    vertices[vertexIndex] = new Vector3(worldX, rollingElevation, worldZ);
                    uvs[vertexIndex] = new Vector2(normalizedX, normalizedZ);
                }
            }

            int triIndex = 0;
            for (int z = 0; z < gridResolution; ++z)
            {
                for (int x = 0; x < gridResolution; ++x)
                {
                    int bottomLeft = z * vertexPerSide + x;
                    int bottomRight = bottomLeft + 1;
                    int topLeft = bottomLeft + vertexPerSide;
                    int topRight = topLeft + 1;

                    triangles[triIndex++] = bottomLeft;
                    triangles[triIndex++] = topLeft;
                    triangles[triIndex++] = topRight;
                    triangles[triIndex++] = bottomLeft;
                    triangles[triIndex++] = topRight;
                    triangles[triIndex++] = bottomRight;
                }
            }

            mesh.Clear();
            mesh.vertices = vertices;
            mesh.uv = uvs;
            mesh.triangles = triangles;
            mesh.RecalculateNormals();
            mesh.RecalculateTangents();
            mesh.RecalculateBounds();

            if (createdNew)
            {
                AssetDatabase.CreateAsset(mesh, assetPath);
            }
            else
            {
                EditorUtility.SetDirty(mesh);
            }

            return mesh;
        }

        public static Texture2D CreateOrUpdateSlashFlowMaskTexture()
        {
            const int size = 512;
            string assetPath = $"{VfxRootPath}/Texture_SlashFlowMask.png";
            Texture2D texture = new Texture2D(size, size, TextureFormat.RGBA32, false, linear: true);

            for (int y = 0; y < size; ++y)
            {
                float v = y / (float)(size - 1);
                for (int x = 0; x < size; ++x)
                {
                    float u = x / (float)(size - 1);
                    float streakA = Mathf.Sin(v * 26.0f + Mathf.Sin(u * 12.0f) * 1.4f) * 0.5f + 0.5f;
                    float streakB = Mathf.Sin(v * 52.0f - u * 18.0f) * 0.5f + 0.5f;
                    float radialEdge = Mathf.SmoothStep(0.0f, 1.0f, Mathf.InverseLerp(0.05f, 0.85f, v))
                        * (1.0f - Mathf.SmoothStep(0.0f, 1.0f, Mathf.InverseLerp(0.86f, 1.0f, v)));
                    float energyMask = Mathf.Clamp01((streakA * 0.65f + streakB * 0.35f) * 0.65f + radialEdge * 0.55f);

                    float distortX = Mathf.Sin(u * Mathf.PI * 4.0f + v * Mathf.PI * 2.0f) * 0.5f + 0.5f;
                    float distortY = Mathf.Cos(u * Mathf.PI * 6.0f - v * Mathf.PI * 4.0f) * 0.5f + 0.5f;
                    texture.SetPixel(x, y, new Color(energyMask, distortX, distortY, 1.0f));
                }
            }

            texture.Apply();
            File.WriteAllBytes(Path.GetFullPath(assetPath), texture.EncodeToPNG());
            Object.DestroyImmediate(texture);

            AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceUpdate);
            TextureImporter importer = (TextureImporter)AssetImporter.GetAtPath(assetPath);
            importer.sRGBTexture = false;
            importer.maxTextureSize = 512;
            importer.wrapMode = TextureWrapMode.Repeat;
            importer.SaveAndReimport();

            return AssetDatabase.LoadAssetAtPath<Texture2D>(assetPath);
        }

        public static Texture2D CreateOrUpdateSoftParticleGlowTexture()
        {
            const int size = 256;
            string assetPath = $"{VfxRootPath}/Texture_SoftParticleGlow.png";
            Texture2D texture = new Texture2D(size, size, TextureFormat.RGBA32, false, linear: false);

            for (int y = 0; y < size; ++y)
            {
                float ny = (y / (float)(size - 1)) * 2.0f - 1.0f;
                for (int x = 0; x < size; ++x)
                {
                    float nx = (x / (float)(size - 1)) * 2.0f - 1.0f;
                    float distance = Mathf.Sqrt(nx * nx + ny * ny);
                    float radialFalloff = Mathf.Pow(Mathf.Clamp01(1.0f - distance), 2.2f);
                    float brightCore = Mathf.Pow(Mathf.Clamp01(1.0f - distance * 2.2f), 3.0f);
                    float alpha = Mathf.Clamp01(radialFalloff + brightCore * 0.5f);
                    texture.SetPixel(x, y, new Color(1.0f, 1.0f, 1.0f, alpha));
                }
            }

            texture.Apply();
            File.WriteAllBytes(Path.GetFullPath(assetPath), texture.EncodeToPNG());
            Object.DestroyImmediate(texture);

            AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceUpdate);
            TextureImporter importer = (TextureImporter)AssetImporter.GetAtPath(assetPath);
            importer.sRGBTexture = true;
            importer.alphaIsTransparency = true;
            importer.maxTextureSize = 256;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.SaveAndReimport();

            return AssetDatabase.LoadAssetAtPath<Texture2D>(assetPath);
        }

        public static Texture2D CreateOrUpdateStylizedMeadowGroundTexture()
        {
            const int size = 1024;
            string assetPath = $"{MaterialsRootPath}/Texture_StylizedMeadowGround_BaseColor.png";
            Texture2D texture = new Texture2D(size, size, TextureFormat.RGB24, false, linear: false);

            Color meadowBase = new Color(0.39f, 0.58f, 0.30f);
            Color meadowSunlit = new Color(0.54f, 0.69f, 0.34f);
            Color dirtPath = new Color(0.68f, 0.59f, 0.45f);
            Color courtyardStone = new Color(0.66f, 0.64f, 0.58f);
            Color stoneGrout = new Color(0.45f, 0.46f, 0.41f);

            for (int y = 0; y < size; ++y)
            {
                float v = y / (float)(size - 1);
                float worldZ = (v - 0.5f) * 44.0f;
                for (int x = 0; x < size; ++x)
                {
                    float u = x / (float)(size - 1);
                    float worldX = (u - 0.5f) * 44.0f;

                    float grassNoise = Mathf.PerlinNoise(u * 14.0f, v * 14.0f) * 0.65f
                        + Mathf.PerlinNoise(u * 38.0f + 7.1f, v * 38.0f + 3.4f) * 0.35f;
                    Color pixelColor = Color.Lerp(meadowBase, meadowSunlit, grassNoise);

                    // Warm inviting stone courtyard pad grounding the character, lantern, and town pavilion steps.
                    float dx = worldX - 1.15f;
                    float dz = worldZ - 2.35f;
                    float padDistance = Mathf.Sqrt(dx * dx * 0.68f + dz * dz * 0.72f)
                        + (Mathf.PerlinNoise(u * 18.0f, v * 18.0f) - 0.5f) * 0.95f;

                    float pathBlend = 1.0f - Mathf.SmoothStep(0.0f, 1.0f, Mathf.InverseLerp(3.9f, 5.6f, padDistance));
                    pixelColor = Color.Lerp(pixelColor, dirtPath, pathBlend * 0.82f);

                    float stoneBlend = 1.0f - Mathf.SmoothStep(0.0f, 1.0f, Mathf.InverseLerp(2.8f, 4.3f, padDistance));
                    if (stoneBlend > 0.01f)
                    {
                        float tileX = Mathf.Abs(Mathf.Repeat(worldX * 1.15f + Mathf.Floor(worldZ * 1.15f) * 0.45f, 1.0f) - 0.5f);
                        float tileZ = Mathf.Abs(Mathf.Repeat(worldZ * 1.15f, 1.0f) - 0.5f);
                        float groutMask = Mathf.SmoothStep(0.0f, 1.0f, Mathf.InverseLerp(0.42f, 0.48f, Mathf.Max(tileX, tileZ)));
                        float stoneToneNoise = Mathf.PerlinNoise(worldX * 1.3f + 20.0f, worldZ * 1.3f + 11.0f);
                        Color tileColor = Color.Lerp(courtyardStone * 0.90f, courtyardStone * 1.08f, stoneToneNoise);
                        Color flagstone = Color.Lerp(tileColor, stoneGrout, groutMask);
                        pixelColor = Color.Lerp(pixelColor, flagstone, stoneBlend);
                    }

                    texture.SetPixel(x, y, pixelColor);
                }
            }

            texture.Apply();
            File.WriteAllBytes(Path.GetFullPath(assetPath), texture.EncodeToPNG());
            Object.DestroyImmediate(texture);

            AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceUpdate);
            TextureImporter importer = (TextureImporter)AssetImporter.GetAtPath(assetPath);
            importer.sRGBTexture = true;
            importer.maxTextureSize = 1024;
            importer.SaveAndReimport();

            return AssetDatabase.LoadAssetAtPath<Texture2D>(assetPath);
        }

        private static Material LoadOrCreateMaterial(string assetPath, Shader shader)
        {
            Material existing = AssetDatabase.LoadAssetAtPath<Material>(assetPath);
            if (existing != null)
            {
                existing.shader = shader;
                return existing;
            }

            Material created = new Material(shader);
            AssetDatabase.CreateAsset(created, assetPath);
            return created;
        }
    }
}
