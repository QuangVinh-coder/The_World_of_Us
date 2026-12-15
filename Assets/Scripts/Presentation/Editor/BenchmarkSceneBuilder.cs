using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace GameProject3D.Presentation.Editor
{
    /// <summary>
    /// Holds live scene references produced when assembling Assets/Scenes/Benchmark_WorldIdentity.unity
    /// so automated Look-Dev screenshots and trajectory filmstrip captures bind deterministically.
    /// </summary>
    internal sealed class BuiltBenchmarkSceneContext
    {
        public Scene Scene;
        public Camera MainCamera;
        public GameObject CharacterInstance;
        public GameObject LanternInstance;
        public Transform WeaponBaseSocket;
        public Transform WeaponTipSocket;
        public Transform StaffTipSocket;
        public CombatPresentationController CombatController;
        public AnimationClip IdleClip;
        public AnimationClip ActionComboClip;
        public ParticleSystem LanternWispsPrimary;
        public ParticleSystem LanternWispsAura;
    }

    /// <summary>
    /// Assembles the 9-component World-Identity Art Benchmark Scene (Assets/Scenes/Benchmark_WorldIdentity.unity)
    /// consuming Assets/Art/Benchmark/** read-only and never mutating ProjectSettings or PC_RPAsset.
    /// </summary>
    internal static class BenchmarkSceneBuilder
    {
        public const string BenchmarkSceneAssetPath = "Assets/Scenes/Benchmark_WorldIdentity.unity";

        private const string StylizedSurfaceShaderName = "GameProject3D/Stylized/StylizedSurfaceURP";
        private const string StylizedFoliageShaderName = "GameProject3D/Stylized/StylizedFoliageURP";
        private const string TrajectorySlashShaderName = "GameProject3D/Stylized/TrajectorySlashURP";

        public static BuiltBenchmarkSceneContext BuildCompleteBenchmarkScene()
        {
            BenchmarkAssetFactory.EnsureOutputDirectoriesExist();
            AssetDatabase.Refresh();

            Texture2D slashFlowTexture = BenchmarkAssetFactory.CreateOrUpdateSlashFlowMaskTexture();
            Texture2D softGlowTexture = BenchmarkAssetFactory.CreateOrUpdateSoftParticleGlowTexture();
            Texture2D meadowGroundTexture = BenchmarkAssetFactory.CreateOrUpdateStylizedMeadowGroundTexture();
            AssetDatabase.Refresh();

            Shader surfaceShader = RequireShader(StylizedSurfaceShaderName);
            Shader foliageShader = RequireShader(StylizedFoliageShaderName);
            Shader slashShader = RequireShader(TrajectorySlashShaderName);
            Shader particleShader = Shader.Find("Universal Render Pipeline/Particles/Unlit");
            Shader proceduralSkyShader = Shader.Find("Skybox/Procedural");

            string materialsRoot = BenchmarkAssetFactory.MaterialsRootPath;
            string vfxRoot = BenchmarkAssetFactory.VfxRootPath;

            Material characterMaterial = BenchmarkAssetFactory.CreateSurfaceMaterial(
                $"{materialsRoot}/Material_Character_ResidentBenchmark.mat",
                surfaceShader,
                "Assets/Art/Benchmark/Character/Texture_ResidentBenchmark_BaseColor.png",
                "Assets/Art/Benchmark/Character/Texture_ResidentBenchmark_Normal.png",
                "Assets/Art/Benchmark/Character/Texture_ResidentBenchmark_PackedMask.png",
                null,
                Color.black,
                rampThreshold: 0.08f,
                rampSmoothness: 0.16f,
                shadowTint: new Color(0.45f, 0.48f, 0.64f, 1.0f),
                rimStrength: 0.42f,
                specularStrength: 0.42f);

            Material architectureMaterial = BenchmarkAssetFactory.CreateSurfaceMaterial(
                $"{materialsRoot}/Material_Architecture_TownCorner.mat",
                surfaceShader,
                "Assets/Art/Benchmark/Architecture/Texture_TownCorner_BaseColor.png",
                "Assets/Art/Benchmark/Architecture/Texture_TownCorner_Normal.png",
                "Assets/Art/Benchmark/Architecture/Texture_TownCorner_PackedMask.png",
                null,
                Color.black,
                rampThreshold: 0.12f,
                rampSmoothness: 0.22f,
                shadowTint: new Color(0.40f, 0.44f, 0.58f, 1.0f),
                rimStrength: 0.18f,
                specularStrength: 0.30f);

            Material rockMaterial = BenchmarkAssetFactory.CreateSurfaceMaterial(
                $"{materialsRoot}/Material_Environment_MeadowRock.mat",
                surfaceShader,
                "Assets/Art/Benchmark/Environment/Texture_NatureKit_BaseColor.png",
                "Assets/Art/Benchmark/Environment/Texture_NatureKit_Normal.png",
                "Assets/Art/Benchmark/Environment/Texture_NatureKit_PackedMask.png",
                null,
                Color.black,
                rampThreshold: 0.10f,
                rampSmoothness: 0.24f,
                shadowTint: new Color(0.38f, 0.45f, 0.56f, 1.0f),
                rimStrength: 0.22f,
                specularStrength: 0.22f);

            Material treeFoliageMaterial = BenchmarkAssetFactory.CreateFoliageMaterial(
                $"{materialsRoot}/Material_Environment_TreeFoliage.mat",
                foliageShader,
                "Assets/Art/Benchmark/Environment/Texture_NatureKit_BaseColor.png",
                sunlitTint: new Color(1.10f, 1.12f, 0.86f, 1.0f),
                shadedTint: new Color(0.42f, 0.58f, 0.52f, 1.0f),
                canopyGradientStart: 1.8f,
                canopyGradientSpan: 2.8f,
                windSpeed: 1.35f,
                windAmplitude: 0.045f,
                windMaskStartHeight: 2.1f,
                windMaskHeight: 2.4f);

            Material grassFoliageMaterial = BenchmarkAssetFactory.CreateFoliageMaterial(
                $"{materialsRoot}/Material_Environment_GrassFoliage.mat",
                foliageShader,
                "Assets/Art/Benchmark/Environment/Texture_NatureKit_BaseColor.png",
                sunlitTint: new Color(1.12f, 1.16f, 0.82f, 1.0f),
                shadedTint: new Color(0.45f, 0.62f, 0.48f, 1.0f),
                canopyGradientStart: 0.0f,
                canopyGradientSpan: 0.48f,
                windSpeed: 2.1f,
                windAmplitude: 0.055f,
                windMaskStartHeight: 0.04f,
                windMaskHeight: 0.40f);

            Material meadowGroundMaterial = BenchmarkAssetFactory.CreateGroundMaterial(
                $"{materialsRoot}/Material_Environment_StylizedMeadowGround.mat",
                surfaceShader,
                meadowGroundTexture);

            Material staffMaterial = BenchmarkAssetFactory.CreateSurfaceMaterial(
                $"{materialsRoot}/Material_Equipment_TravelerStaff.mat",
                surfaceShader,
                "Assets/Art/Benchmark/Equipment/Texture_TravelerStaff_BaseColor.png",
                "Assets/Art/Benchmark/Equipment/Texture_TravelerStaff_Normal.png",
                "Assets/Art/Benchmark/Equipment/Texture_TravelerStaff_PackedMask.png",
                "Assets/Art/Benchmark/Equipment/Texture_TravelerStaff_Emission.png",
                new Color(0.35f, 1.95f, 2.25f, 1.0f),
                rampThreshold: 0.10f,
                rampSmoothness: 0.16f,
                shadowTint: new Color(0.36f, 0.42f, 0.56f, 1.0f),
                rimStrength: 0.48f,
                specularStrength: 0.68f);

            Material lanternMaterial = BenchmarkAssetFactory.CreateSurfaceMaterial(
                $"{materialsRoot}/Material_Prop_CourtyardLantern.mat",
                surfaceShader,
                "Assets/Art/Benchmark/Equipment/Texture_CourtyardLantern_BaseColor.png",
                "Assets/Art/Benchmark/Equipment/Texture_CourtyardLantern_Normal.png",
                "Assets/Art/Benchmark/Equipment/Texture_CourtyardLantern_PackedMask.png",
                "Assets/Art/Benchmark/Equipment/Texture_CourtyardLantern_Emission.png",
                new Color(2.65f, 1.85f, 0.65f, 1.0f),
                rampThreshold: 0.10f,
                rampSmoothness: 0.18f,
                shadowTint: new Color(0.38f, 0.42f, 0.56f, 1.0f),
                rimStrength: 0.35f,
                specularStrength: 0.58f);

            Material skyboxMaterial = BenchmarkAssetFactory.CreateProceduralSkyMaterial(
                $"{materialsRoot}/Material_Sky_StylizedHorizon.mat",
                proceduralSkyShader);

            Material slashMaterial = BenchmarkAssetFactory.CreateSlashMaterial(
                $"{materialsRoot}/Material_VFX_ActionArcSlash.mat",
                slashShader,
                slashFlowTexture);

            Material lanternWispMaterial = BenchmarkAssetFactory.CreateParticleMaterial(
                $"{materialsRoot}/Material_VFX_LanternWisps.mat",
                particleShader,
                softGlowTexture,
                new Color(1.75f, 1.25f, 0.55f, 0.95f),
                isAdditive: true);

            Material impactBurstMaterial = BenchmarkAssetFactory.CreateParticleMaterial(
                $"{materialsRoot}/Material_VFX_ImpactBurst.mat",
                particleShader,
                softGlowTexture,
                new Color(0.18f, 1.65f, 2.25f, 1.0f),
                isAdditive: false);

            VolumeProfile volumeProfile = BenchmarkAssetFactory.CreateOrUpdateBenchmarkVolumeProfile(
                $"{materialsRoot}/Benchmark_VolumeProfile.asset");
            Mesh dioramaGroundMesh = BenchmarkAssetFactory.CreateOrUpdateDioramaGroundMesh(
                $"{vfxRoot}/Mesh_StylizedDioramaGround.asset");

            GameObject lanternWispsPrefab = BenchmarkAssetFactory.CreateLanternWispsPrefab(
                $"{vfxRoot}/VFX_ArcaneLanternWisps.prefab",
                lanternWispMaterial);
            GameObject actionSlashPrefab = BenchmarkAssetFactory.CreateActionSlashPrefab(
                $"{vfxRoot}/VFX_ActionArcSlash.prefab",
                slashMaterial);
            GameObject impactBurstPrefab = BenchmarkAssetFactory.CreateImpactBurstPrefab(
                $"{vfxRoot}/VFX_ImpactBurst.prefab",
                impactBurstMaterial);

            AssetDatabase.SaveAssets();

            Scene benchmarkScene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            if (SceneManager.GetActiveScene() != benchmarkScene)
            {
                SceneManager.SetActiveScene(benchmarkScene);
            }

            ConfigureSceneEnvironmentLighting(skyboxMaterial, volumeProfile);

            // Ground terrain blending warm flagstone courtyard into sunlit stylized meadow hillside.
            GameObject groundObject = new GameObject("Environment_StylizedMeadowGround");
            groundObject.AddComponent<MeshFilter>().sharedMesh = dioramaGroundMesh;
            MeshRenderer groundRenderer = groundObject.AddComponent<MeshRenderer>();
            groundRenderer.sharedMaterial = meadowGroundMaterial;
            groundRenderer.shadowCastingMode = ShadowCastingMode.Off;
            groundRenderer.receiveShadows = true;

            // Component 2: Modular pre-industrial + subtle arcane town courtyard corner.
            GameObject architectureRoot = new GameObject("Architecture_TownCorner_Root");
            architectureRoot.transform.position = new Vector3(1.15f, 0.0f, 4.15f);
            architectureRoot.transform.rotation = Quaternion.Euler(0.0f, 152.0f, 0.0f);

            InstantiateArtPrefab(
                "Assets/Art/Benchmark/Architecture/Architecture_TownCorner_Base_LOD0.fbx",
                architectureRoot.transform,
                Vector3.zero,
                Quaternion.identity,
                Vector3.one,
                architectureMaterial);

            InstantiateArtPrefab(
                "Assets/Art/Benchmark/Architecture/Architecture_TownCorner_TimberArch_LOD0.fbx",
                architectureRoot.transform,
                Vector3.zero,
                Quaternion.identity,
                Vector3.one,
                architectureMaterial);

            InstantiateArtPrefab(
                "Assets/Art/Benchmark/Architecture/Architecture_TownCorner_StoneSteps_LOD0.fbx",
                architectureRoot.transform,
                new Vector3(-1.05f, 0.0f, 1.18f),
                Quaternion.identity,
                Vector3.one,
                architectureMaterial);

            // Component 4B + 7A: Courtyard Lantern + Ambient Arcane Lantern Wisps + Forward+ Point Light.
            GameObject lanternInstance = InstantiateArtPrefab(
                "Assets/Art/Benchmark/Equipment/Prop_CourtyardLantern_01_LOD0.fbx",
                architectureRoot.transform,
                new Vector3(-3.05f, 0.0f, 0.85f),
                Quaternion.Euler(0.0f, 24.0f, 0.0f),
                Vector3.one,
                lanternMaterial);

            GameObject lanternWispsInstance = (GameObject)PrefabUtility.InstantiatePrefab(lanternWispsPrefab);
            lanternWispsInstance.name = "VFX_ArcaneLanternWisps";
            lanternWispsInstance.transform.SetParent(lanternInstance.transform, false);
            lanternWispsInstance.transform.localPosition = new Vector3(0.0f, 1.66f, 0.44f);

            GameObject lanternLightObject = new GameObject("Light_CourtyardLantern_Point");
            lanternLightObject.transform.SetParent(lanternInstance.transform, false);
            lanternLightObject.transform.localPosition = new Vector3(0.0f, 1.64f, 0.46f);
            Light lanternPointLight = lanternLightObject.AddComponent<Light>();
            lanternPointLight.type = LightType.Point;
            lanternPointLight.color = new Color(1.0f, 0.74f, 0.38f, 1.0f);
            lanternPointLight.intensity = 6.5f;
            lanternPointLight.range = 8.5f;
            // Decorative lantern point light disables 6-face cubemap shadows so it never overflows PC_RPAsset's
            // 2048x2048 additional shadow atlas or multiplies rendered triangle counts unnecessarily.
            lanternPointLight.shadows = LightShadows.None;

            // Component 3: Stylized Nature (Trees, Meadow Rocks, Grass Clusters).
            PopulateNaturalEnvironment(rockMaterial, treeFoliageMaterial, grassFoliageMaterial);

            // Component 1 + 4A + 8: Character + Traveler Staff attached cleanly to Socket_WeaponBase + Animation playback.
            GameObject characterInstance = InstantiateArtPrefab(
                "Assets/Art/Benchmark/Character/Character_ResidentBenchmark_LOD0.fbx",
                null,
                new Vector3(-0.35f, 0.0f, 0.0f),
                Quaternion.Euler(0.0f, 16.0f, 0.0f),
                Vector3.one,
                characterMaterial);
            characterInstance.name = "Character_ResidentBenchmark";

            // Ensure SkinnedMeshRenderer updates GPU bone matrices reliably even during deterministic EditMode captures.
            SkinnedMeshRenderer[] characterSkinnedRenderers = characterInstance.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            for (int skinnedIndex = 0; skinnedIndex < characterSkinnedRenderers.Length; ++skinnedIndex)
            {
                characterSkinnedRenderers[skinnedIndex].updateWhenOffscreen = true;
                characterSkinnedRenderers[skinnedIndex].forceMatrixRecalculationPerRender = true;
            }

            Transform weaponBaseSocket = FindChildRecursive(characterInstance.transform, "Socket_WeaponBase");
            Transform weaponTipSocket = FindChildRecursive(characterInstance.transform, "Socket_WeaponTip");

            GameObject staffInstance = InstantiateArtPrefab(
                "Assets/Art/Benchmark/Equipment/Equipment_TravelerStaff_01_LOD0.fbx",
                weaponBaseSocket != null ? weaponBaseSocket : characterInstance.transform,
                Vector3.zero,
                Quaternion.identity,
                Vector3.one,
                staffMaterial);
            staffInstance.name = "Equipment_TravelerStaff_01";
            Transform staffTipSocket = FindChildRecursive(staffInstance.transform, "Socket_WeaponTip");

            if (weaponBaseSocket != null && weaponTipSocket != null)
            {
                Vector3 worldTipDirection = (weaponTipSocket.position - weaponBaseSocket.position).normalized;
                Vector3 localTipDirection = weaponBaseSocket.InverseTransformDirection(worldTipDirection);
                if (localTipDirection.sqrMagnitude > 1e-4f)
                {
                    staffInstance.transform.localRotation = Quaternion.FromToRotation(Vector3.forward, localTipDirection.normalized);
                }
            }

            ExtractCharacterAnimationClips(
                "Assets/Art/Benchmark/Character/Character_ResidentBenchmark_LOD0.fbx",
                out AnimationClip idleClip,
                out AnimationClip actionComboClip);

            Animator characterAnimator = characterInstance.GetComponent<Animator>();
            if (characterAnimator == null)
            {
                characterAnimator = characterInstance.AddComponent<Animator>();
            }

            BenchmarkAmbientAnimationDriver animationDriver = characterInstance.AddComponent<BenchmarkAmbientAnimationDriver>();
            animationDriver.ConfigureClips(characterAnimator, idleClip, actionComboClip);

            // Third-person over-the-shoulder camera rig.
            GameObject cameraRig = new GameObject("CameraRig_ThirdPersonBenchmark");
            cameraRig.transform.position = new Vector3(0.55f, 1.92f, -3.55f);
            cameraRig.transform.rotation = Quaternion.LookRotation(
                new Vector3(0.10f, 1.38f, 1.45f) - cameraRig.transform.position,
                Vector3.up);

            GameObject mainCameraObject = new GameObject("Camera_MainThirdPerson");
            mainCameraObject.tag = "MainCamera";
            mainCameraObject.transform.SetParent(cameraRig.transform, false);
            Camera mainCamera = mainCameraObject.AddComponent<Camera>();
            mainCamera.fieldOfView = 46.0f;
            mainCamera.nearClipPlane = 0.1f;
            mainCamera.farClipPlane = 180.0f;
            mainCamera.allowHDR = true;
            UniversalAdditionalCameraData cameraData = mainCameraObject.AddComponent<UniversalAdditionalCameraData>();
            cameraData.renderPostProcessing = true;
            cameraData.antialiasing = AntialiasingMode.FastApproximateAntialiasing;

            // Component 7B: Trajectory-Driven Action VFX + Decoupled Presentation Controller.
            GameObject combatVfxRoot = new GameObject("CombatPresentation_TrajectoryVFX");
            GameObject actionSlashInstance = (GameObject)PrefabUtility.InstantiatePrefab(actionSlashPrefab);
            actionSlashInstance.name = "VFX_ActionArcSlash";
            actionSlashInstance.transform.SetParent(combatVfxRoot.transform, false);

            GameObject impactBurstInstance = (GameObject)PrefabUtility.InstantiatePrefab(impactBurstPrefab);
            impactBurstInstance.name = "VFX_ImpactBurst";
            impactBurstInstance.transform.SetParent(combatVfxRoot.transform, false);

            CombatPresentationController combatController = combatVfxRoot.AddComponent<CombatPresentationController>();
            TextAsset trajectoryTextAsset = AssetDatabase.LoadAssetAtPath<TextAsset>(
                "Assets/Art/Benchmark/Character/weapon_tip_trajectory.json");
            combatController.ConfigureReferences(
                trajectoryTextAsset,
                characterInstance.transform,
                weaponBaseSocket,
                weaponTipSocket,
                characterAnimator,
                actionSlashInstance.GetComponent<MeshFilter>(),
                actionSlashInstance.GetComponent<MeshRenderer>(),
                impactBurstInstance.GetComponent<ParticleSystem>(),
                mainCameraObject.transform);

            // Component 9: Read-Only Standalone Telemetry Collector (D116).
            GameObject telemetryObject = new GameObject("BenchmarkTelemetryCollector");
            telemetryObject.AddComponent<BenchmarkTelemetryCollector>();

            EditorSceneManager.SaveScene(benchmarkScene, BenchmarkSceneAssetPath);
            AssetDatabase.SaveAssets();

            ParticleSystem[] lanternSystems = lanternWispsInstance.GetComponentsInChildren<ParticleSystem>();
            return new BuiltBenchmarkSceneContext
            {
                Scene = benchmarkScene,
                MainCamera = mainCamera,
                CharacterInstance = characterInstance,
                LanternInstance = lanternInstance,
                WeaponBaseSocket = weaponBaseSocket,
                WeaponTipSocket = weaponTipSocket,
                StaffTipSocket = staffTipSocket,
                CombatController = combatController,
                IdleClip = idleClip,
                ActionComboClip = actionComboClip,
                LanternWispsPrimary = lanternSystems.Length > 0 ? lanternSystems[0] : null,
                LanternWispsAura = lanternSystems.Length > 1 ? lanternSystems[1] : null
            };
        }

        private static Shader RequireShader(string shaderName)
        {
            Shader shader = Shader.Find(shaderName);
            if (shader == null)
            {
                throw new InvalidDataException($"Required custom URP shader '{shaderName}' failed to compile or could not be found.");
            }

            return shader;
        }

        private static void ConfigureSceneEnvironmentLighting(Material skyboxMaterial, VolumeProfile volumeProfile)
        {
            GameObject sunLightObject = new GameObject("Light_DirectionalSun_Key");
            sunLightObject.transform.rotation = Quaternion.Euler(34.0f, -38.0f, 0.0f);
            Light sunLight = sunLightObject.AddComponent<Light>();
            sunLight.type = LightType.Directional;
            sunLight.color = new Color(1.0f, 0.94f, 0.84f, 1.0f);
            sunLight.intensity = 1.95f;
            sunLight.shadows = LightShadows.Soft;
            sunLight.shadowStrength = 0.72f;

            GameObject fillLightObject = new GameObject("Light_DirectionalSky_Fill");
            fillLightObject.transform.rotation = Quaternion.Euler(22.0f, 145.0f, 0.0f);
            Light fillLight = fillLightObject.AddComponent<Light>();
            fillLight.type = LightType.Directional;
            fillLight.color = new Color(0.68f, 0.82f, 1.0f, 1.0f);
            fillLight.intensity = 0.25f;
            fillLight.shadows = LightShadows.None;

            RenderSettings.skybox = skyboxMaterial;
            RenderSettings.sun = sunLight;
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.45f, 0.68f, 0.94f, 1.0f);
            RenderSettings.ambientEquatorColor = new Color(0.76f, 0.80f, 0.72f, 1.0f);
            RenderSettings.ambientGroundColor = new Color(0.32f, 0.36f, 0.42f, 1.0f);
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.ExponentialSquared;
            RenderSettings.fogColor = new Color(0.76f, 0.86f, 0.94f, 1.0f);
            RenderSettings.fogDensity = 0.0085f;
            DynamicGI.UpdateEnvironment();

            GameObject volumeObject = new GameObject("Volume_BenchmarkGlobalPostProcessing");
            Volume volume = volumeObject.AddComponent<Volume>();
            volume.isGlobal = true;
            volume.priority = 10.0f;
            volume.sharedProfile = volumeProfile;
        }

        private static void PopulateNaturalEnvironment(Material rockMaterial, Material treeMaterial, Material grassMaterial)
        {
            GameObject natureRoot = new GameObject("Environment_NaturalMeadow_Root");

            (Vector3 position, float rotationY, float uniformScale)[] treePlacements =
            {
                (new Vector3(-4.2f, 0.0f, 2.2f), 25.0f, 1.08f),
                (new Vector3(-6.4f, 0.0f, 6.4f), 115.0f, 1.22f),
                (new Vector3(5.8f, 0.0f, 6.2f), 210.0f, 1.12f),
                (new Vector3(-1.4f, 0.0f, 9.5f), 68.0f, 1.28f)
            };

            for (int index = 0; index < treePlacements.Length; ++index)
            {
                var placement = treePlacements[index];
                GameObject tree = InstantiateArtPrefab(
                    "Assets/Art/Benchmark/Environment/Environment_StylizedTree_01_LOD0.fbx",
                    natureRoot.transform,
                    placement.position,
                    Quaternion.Euler(0.0f, placement.rotationY, 0.0f),
                    Vector3.one * placement.uniformScale,
                    treeMaterial);
                tree.name = $"Environment_StylizedTree_{index + 1:00}";
            }

            (Vector3 position, float rotationY, Vector3 scale)[] rockPlacements =
            {
                (new Vector3(-2.65f, 0.0f, 1.35f), 22.0f, new Vector3(0.95f, 0.90f, 0.95f)),
                (new Vector3(-3.85f, 0.0f, 0.55f), 140.0f, new Vector3(0.68f, 0.65f, 0.72f)),
                (new Vector3(-4.85f, 0.0f, 3.65f), 65.0f, new Vector3(1.18f, 1.05f, 1.10f)),
                (new Vector3(5.35f, 0.0f, 1.15f), 195.0f, new Vector3(0.88f, 0.80f, 0.85f)),
                (new Vector3(-1.15f, 0.0f, 6.35f), 310.0f, new Vector3(1.05f, 0.88f, 1.00f)),
                (new Vector3(6.25f, 0.0f, 8.85f), 105.0f, new Vector3(1.25f, 1.10f, 1.15f))
            };

            for (int index = 0; index < rockPlacements.Length; ++index)
            {
                var placement = rockPlacements[index];
                GameObject rock = InstantiateArtPrefab(
                    "Assets/Art/Benchmark/Environment/Environment_MeadowRock_01_LOD0.fbx",
                    natureRoot.transform,
                    placement.position,
                    Quaternion.Euler(0.0f, placement.rotationY, 0.0f),
                    placement.scale,
                    rockMaterial);
                rock.name = $"Environment_MeadowRock_{index + 1:00}";
            }

            Vector3[] grassPositions =
            {
                new Vector3(-1.85f, 0.0f, 0.85f), new Vector3(-2.35f, 0.0f, 2.05f), new Vector3(-3.25f, 0.0f, 1.10f),
                new Vector3(-3.55f, 0.0f, 2.55f), new Vector3(-4.45f, 0.0f, 1.75f), new Vector3(-4.95f, 0.0f, 2.95f),
                new Vector3(-2.85f, 0.0f, 3.45f), new Vector3(-1.95f, 0.0f, 4.15f), new Vector3(-1.25f, 0.0f, 5.25f),
                new Vector3(-0.45f, 0.0f, 5.85f), new Vector3(-3.65f, 0.0f, 4.85f), new Vector3(-5.15f, 0.0f, 5.45f),
                new Vector3(5.15f, 0.0f, 0.85f), new Vector3(5.65f, 0.0f, 2.65f), new Vector3(5.95f, 0.0f, 4.15f),
                new Vector3(4.15f, 0.0f, -0.45f), new Vector3(2.35f, 0.0f, -0.95f), new Vector3(-2.25f, 0.0f, -0.85f),
                new Vector3(-3.15f, 0.0f, -1.45f), new Vector3(6.15f, 0.0f, 5.35f), new Vector3(6.45f, 0.0f, 6.25f),
                new Vector3(1.15f, 0.0f, 7.25f), new Vector3(-2.35f, 0.0f, 7.65f), new Vector3(0.45f, 0.0f, 8.15f)
            };

            for (int index = 0; index < grassPositions.Length; ++index)
            {
                float deterministicYaw = (index * 47.0f) % 360.0f;
                float deterministicScale = 0.90f + (index % 5) * 0.11f;
                GameObject grass = InstantiateArtPrefab(
                    "Assets/Art/Benchmark/Environment/Environment_GrassCluster_01_LOD0.fbx",
                    natureRoot.transform,
                    grassPositions[index],
                    Quaternion.Euler(0.0f, deterministicYaw, 0.0f),
                    Vector3.one * deterministicScale,
                    grassMaterial);
                grass.name = $"Environment_GrassCluster_{index + 1:00}";
            }
        }

        private static GameObject InstantiateArtPrefab(
            string fbxAssetPath,
            Transform parent,
            Vector3 localPosition,
            Quaternion localRotation,
            Vector3 localScale,
            Material overrideMaterial)
        {
            GameObject fbxAsset = AssetDatabase.LoadAssetAtPath<GameObject>(fbxAssetPath);
            if (fbxAsset == null)
            {
                throw new FileNotFoundException($"Missing required benchmark art asset '{fbxAssetPath}'.");
            }

            GameObject instance = (GameObject)PrefabUtility.InstantiatePrefab(fbxAsset);
            instance.transform.SetParent(parent, false);
            instance.transform.localPosition = localPosition;
            instance.transform.localRotation = localRotation;
            instance.transform.localScale = localScale;

            if (overrideMaterial != null)
            {
                Renderer[] renderers = instance.GetComponentsInChildren<Renderer>(true);
                for (int rendererIndex = 0; rendererIndex < renderers.Length; ++rendererIndex)
                {
                    Material[] slots = renderers[rendererIndex].sharedMaterials;
                    for (int slotIndex = 0; slotIndex < slots.Length; ++slotIndex)
                    {
                        slots[slotIndex] = overrideMaterial;
                    }

                    renderers[rendererIndex].sharedMaterials = slots;
                }
            }

            return instance;
        }

        private static void ExtractCharacterAnimationClips(
            string characterFbxPath,
            out AnimationClip idleClip,
            out AnimationClip actionComboClip)
        {
            idleClip = null;
            actionComboClip = null;

            Object[] subAssets = AssetDatabase.LoadAllAssetsAtPath(characterFbxPath);
            for (int index = 0; index < subAssets.Length; ++index)
            {
                if (subAssets[index] is AnimationClip clip && !clip.name.StartsWith("__preview__"))
                {
                    if (clip.name.Contains("Idle"))
                    {
                        idleClip = clip;
                    }
                    else if (clip.name.Contains("ActionCombo01"))
                    {
                        actionComboClip = clip;
                    }
                }
            }
        }

        private static Transform FindChildRecursive(Transform root, string targetName)
        {
            if (root.name == targetName)
            {
                return root;
            }

            for (int index = 0; index < root.childCount; ++index)
            {
                Transform found = FindChildRecursive(root.GetChild(index), targetName);
                if (found != null)
                {
                    return found;
                }
            }

            return null;
        }
    }
}
