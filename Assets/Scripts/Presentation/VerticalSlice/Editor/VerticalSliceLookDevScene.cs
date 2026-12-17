#if UNITY_EDITOR && !UNITY_SERVER
using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using static VerticalSlice.Editor.VerticalSliceMaterials;
using static VerticalSlice.Editor.VerticalSliceShaderAudit;

namespace VerticalSlice.Editor
{
    // This builder runs only in an isolated batch project. All bindings are
    // instance overrides, leaving the art team's imported assets unchanged.
    public sealed class VerticalSliceLookDevScene
    {
        public const string Resident = "Character_VerticalSliceResident";
        public const string HeroFolder = Art + Resident + "/";
        public Camera Camera;
        public GameObject Hero;
        public GameObject Sentinel;
        public GameObject Board;
        public GameObject Bench;
        public GameObject Vein;
        public GameObject Staff;
        public Transform Head;
        public Transform WeaponTip;
        public Transform WeaponBase;
        public VerticalSliceCombatVfxAdapter Combat;
        public CharacterHairSpringBoneController Hair;
        public VerticalSliceActivityVfxAdapter Gather;
        public VerticalSliceActivityVfxAdapter Craft;
        public VerticalSliceActivityVfxAdapter Lantern;
        public SkinnedMeshRenderer[] Faces;
        public AnimationClip[] Clips;

        public static Bounds RendererBounds(GameObject instance)
        {
            Renderer[] renderers = instance.GetComponentsInChildren<Renderer>(true);
            if (renderers.Length == 0)
                throw new InvalidDataException("No visible geometry on " + instance.name);
            Bounds bounds = renderers[0].bounds;
            foreach (Renderer renderer in renderers)
                bounds.Encapsulate(renderer.bounds);
            return bounds;
        }

        private static GameObject Model(string name, Vector3 position, float yaw, string materialName)
        {
            GameObject model = Load<GameObject>($"{Art}{name}/{name}.fbx");
            GameObject instance = (GameObject)PrefabUtility.InstantiatePrefab(model);
            instance.transform.SetPositionAndRotation(position, Quaternion.Euler(0, yaw, 0));
            Material primary = Find(materialName);
            foreach (Renderer renderer in instance.GetComponentsInChildren<Renderer>(true))
            {
                bool head = renderer.name.StartsWith("ResidentHead_", StringComparison.Ordinal);
                int slots = renderer.sharedMaterials.Length;
                if (head && slots != 2)
                    throw new InvalidDataException("Expected two head surfaces on " + renderer.name);
                var materials = Enumerable.Repeat(primary, slots).ToArray();
                if (head)
                    materials[1] = Find("FaceOverlay");
                renderer.sharedMaterials = materials;
                PrefabUtility.RecordPrefabInstancePropertyModifications(renderer);
            }
            if (name != Resident && name != "Equipment_FrontierStaffTool_01")
            {
                // Architectural pivots can sit at a hinge. Align the visible
                // footprint, keeping all original transforms inside the instance.
                Bounds bounds = RendererBounds(instance);
                instance.transform.position += position - new Vector3(bounds.center.x, bounds.min.y, bounds.center.z);
            }
            PrefabUtility.RecordPrefabInstancePropertyModifications(instance.transform);
            return instance;
        }

        private static GameObject Effect(string name, Transform parent)
        {
            var instance = (GameObject)PrefabUtility.InstantiatePrefab(Load<GameObject>($"{Materials}Effect_{name}.prefab"), parent);
            instance.transform.localPosition = Vector3.zero;
            instance.transform.localRotation = Quaternion.identity;
            return instance;
        }

        private static VerticalSliceActivityVfxAdapter Activity(GameObject source,
            VerticalSliceActivityVfxAdapter.Activity kind, float relativeHeight)
        {
            Bounds bounds = RendererBounds(source);
            var anchor = new GameObject(kind.ToString());
            anchor.transform.position = new Vector3(bounds.center.x, bounds.min.y + relativeHeight * bounds.size.y, bounds.center.z);
            var adapter = anchor.AddComponent<VerticalSliceActivityVfxAdapter>();
            adapter.Kind = kind;
            adapter.Sparks = Effect(kind.ToString(), anchor.transform).GetComponent<ParticleSystem>();
            if (kind == VerticalSliceActivityVfxAdapter.Activity.Workbench)
                adapter.Completion = Effect("Completion", anchor.transform).GetComponent<ParticleSystem>();
            return adapter;
        }

        private static void Ground(string name, Vector3 center, Vector3 dimensions)
        {
            GameObject ground = GameObject.CreatePrimitive(PrimitiveType.Cube);
            ground.name = name;
            UnityEngine.Object.DestroyImmediate(ground.GetComponent<Collider>());
            ground.transform.position = center;
            ground.transform.localScale = dimensions;
            ground.GetComponent<MeshRenderer>().sharedMaterial = Find(name);
        }

        private static void Cottage(Vector3 position, float yaw)
        {
            const string prefix = "Architecture_SettlementHub_";
            Vector3 right = Quaternion.Euler(0, yaw, 0) * Vector3.right;
            GameObject door = Model(prefix + "ArchedDoor", position, yaw, "Architecture");
            Bounds doorBounds = RendererBounds(door);
            GameObject bay = Model(prefix + "WindowBay", position, yaw, "Architecture");
            Bounds bayBounds = RendererBounds(bay);
            float spacing = (doorBounds.size.x + bayBounds.size.x) * 0.5f;
            bay.transform.position += right * spacing;
            PrefabUtility.RecordPrefabInstancePropertyModifications(bay.transform);
            Model(prefix + "WindowBay", position - right * spacing, yaw, "Architecture");
            float eaves = Mathf.Max(doorBounds.max.y, bayBounds.max.y);
            GameObject roof = Model(prefix + "GableRoof", position + Vector3.up * eaves, yaw, "Architecture");
            float roofWidth = RendererBounds(roof).size.x;
            // Adjust only the presentation instance to span all three bays.
            roof.transform.localScale *= (doorBounds.size.x + 2 * bayBounds.size.x) / roofWidth;
            PrefabUtility.RecordPrefabInstancePropertyModifications(roof.transform);
        }

        private static Light Lamp(Vector3 position, string name)
        {
            var lamp = new GameObject(name).AddComponent<Light>();
            lamp.transform.position = position;
            lamp.type = LightType.Point;
            lamp.color = new Color(1, 0.62f, 0.28f);
            // Two local, unshadowed accents reach the nearest work surface
            // without spending another shadow atlas allocation on each lantern.
            lamp.range = 3.4f;
            lamp.intensity = 2.15f;
            lamp.shadows = LightShadows.None;
            return lamp;
        }

        private void World()
        {
            Ground("Meadow", new Vector3(0, -0.16f, 5), new Vector3(64, 0.32f, 68));
            Ground("Courtyard", new Vector3(0, -0.09f, -4.8f), new Vector3(14, 0.2f, 9));
            Cottage(new Vector3(0, 0.01f, -7), 0);
            Cottage(new Vector3(-7.3f, 0.01f, -5.7f), 22);
            Cottage(new Vector3(7.3f, 0.01f, -5.7f), -22);
            const string settlement = "Prop_SettlementHub_";
            Board = Model(settlement + "CommunityContractBoardKiosk", new Vector3(-2.7f, 0.01f, -3.7f), 19, "SettlementProps");
            Bench = Model(settlement + "ArtisanProvisioningWorkbench", new Vector3(2.6f, 0.01f, -3.6f), -21, "SettlementProps");
            GameObject post = Model(settlement + "ArcaneStreetLantern", new Vector3(-0.89f, 0.01f, -5.1f), 0, "SettlementProps");
            Lantern = Activity(post, VerticalSliceActivityVfxAdapter.Activity.Lantern, 0.79f);
            Craft = Activity(Bench, VerticalSliceActivityVfxAdapter.Activity.Workbench, 0.82f);
            Lamp(Lantern.transform.position + Vector3.forward * 0.25f, "Amber Street Lamp");
            Lamp(Craft.transform.position + Vector3.up, "Workbench Hearth");

            const string frontier = "Environment_FrontierClearing_";
            for (int index = 0; index < 5; index++)
                Model(frontier + "SteppedPath", new Vector3(-0.2f, 0, index * 1.53f - 0.45f), 0, "Rock");
            // A staggered tree line and rock outcrops frame the clearing while
            // leaving a clear central lane for the camera and the weapon arc.
            for (int index = 0; index < 18; index++)
            {
                float side = index % 2 == 0 ? -1 : 1;
                Vector3 location = new Vector3(side * (5.6f + Mathf.Sin(index) * 1.2f), 0, index * 1.55f - 1.0f);
                Model(frontier + "WindTree", location, index * 137, "Tree");
                Model(frontier + "RockStrata", location - Vector3.right * side * 1.36f, index * 73, "Rock");
                for (int tuft = 0; tuft < 4; tuft++)
                {
                    Vector3 scatter = new Vector3(-side * (1.75f + Mathf.Cos(index + tuft)), 0, tuft * 0.57f);
                    Model(frontier + "GrassTuft", location + scatter, tuft * 97 + index, "Grass");
                }
            }
            Model(frontier + "WindTree", new Vector3(0.3f, 0, 19.5f), 30, "Tree");
            const string node = "Prop_FrontierResource_";
            Vein = Model(node + "CrystalVein", new Vector3(2.05f, 0, 6.8f), -35, "FrontierProps");
            Model(node + "ArcaneHerb", new Vector3(-2, 0, 5.5f), 22, "FrontierProps");
            Model(node + "TimberLog", new Vector3(2.9f, 0, 3.6f), -14, "FrontierProps");
            Gather = Activity(Vein, VerticalSliceActivityVfxAdapter.Activity.Gather, 0.81f);
        }

        private void Lighting()
        {
            var sunlight = new GameObject("Late Afternoon Sun").AddComponent<Light>();
            sunlight.type = LightType.Directional;
            sunlight.transform.rotation = Quaternion.Euler(39, 143, 0);
            sunlight.color = new Color(1, 0.876f, 0.73f);
            sunlight.intensity = 1.23f;
            sunlight.shadows = LightShadows.Soft;
            sunlight.shadowStrength = 0.86f;
            RenderSettings.sun = sunlight;
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.64f, 0.77f, 0.96f);
            RenderSettings.ambientEquatorColor = new Color(0.58f, 0.62f, 0.72f);
            RenderSettings.ambientGroundColor = new Color(0.57f, 0.38f, 0.27f);
            RenderSettings.fogColor = new Color(0.62f, 0.78f, 0.82f);
            var volume = new GameObject("Golden Hour").AddComponent<Volume>();
            volume.isGlobal = true;
            volume.sharedProfile = Load<VolumeProfile>(Materials + "Volume_VerticalSlice_LookDev.asset");
            var pivot = new GameObject("Presentation Camera Impulse");
            Camera = new GameObject("Look Development Camera").AddComponent<Camera>();
            Camera.tag = "MainCamera";
            Camera.transform.SetParent(pivot.transform, false);
            Camera.allowHDR = true;
            Camera.clearFlags = CameraClearFlags.SolidColor;
            Camera.backgroundColor = new Color(0.62f, 0.78f, 0.86f);
            // A short near plane allows a face crop. Limit the far plane to
            // the diorama so a close camera retains depth precision at the lashes.
            Camera.nearClipPlane = 0.025f;
            Camera.farClipPlane = 70;
            Camera.GetUniversalAdditionalCameraData().renderPostProcessing = true;
        }

        public void Aim(Vector3 subject, Vector3 eyeOffset, float fieldOfView)
        {
            Camera.transform.localPosition = subject + eyeOffset;
            Camera.transform.localRotation = Quaternion.LookRotation(-eyeOffset, Vector3.up);
            Camera.fieldOfView = fieldOfView;
        }

        public void Assemble()
        {
            if (!Application.isBatchMode)
                throw new InvalidOperationException("Use an isolated batch project to protect open scenes.");
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            World();
            Lighting();
            Hero = Model(Resident, new Vector3(0, 0, 7.3f), 0, "Resident");
            Sentinel = Model("Character_FrontierSentinel", Hero.transform.position + Vector3.forward * 1.74f, 180, "Sentinel");
            Transform[] joints = Hero.GetComponentsInChildren<Transform>(true);
            Head = joints.Single(joint => joint.name == "Head");
            WeaponTip = joints.Single(joint => joint.name == "Socket_WeaponTip");
            WeaponBase = joints.Single(joint => joint.name == "Socket_WeaponBase");
            Staff = Model("Equipment_FrontierStaffTool_01", WeaponBase.position, 0, "FrontierProps");
            Staff.transform.SetParent(WeaponBase, true);
            Staff.transform.rotation = Quaternion.LookRotation(WeaponTip.position - WeaponBase.position, WeaponBase.up);
            PrefabUtility.RecordPrefabInstancePropertyModifications(Staff.transform);

            Clips = AssetDatabase.LoadAllAssetsAtPath(HeroFolder + Resident + ".fbx").OfType<AnimationClip>().ToArray();
            Faces = Hero.GetComponentsInChildren<SkinnedMeshRenderer>(true)
                .Where(item => item.name == "ResidentHead_Detail" || item.name == "ResidentHead_Distance").ToArray();
            if (Faces.Length != 2 || !Hero.GetComponent<LODGroup>())
                throw new InvalidDataException("Expected two Resident head levels under one LODGroup.");
            Hair = Hero.AddComponent<CharacterHairSpringBoneController>();
            Combat = Hero.AddComponent<VerticalSliceCombatVfxAdapter>();
            Combat.Hair = Hair;
            Combat.CameraPivot = Camera.transform.parent;
            Animator heroAnimator = Hero.GetComponent<Animator>();
            // Never use C# null-coalescing (??) on UnityEngine.Object because Unity returns a
            // fake-null wrapper for missing components; check Unity's bool operator explicitly.
            Combat.PresentationAnimator = heroAnimator ? heroAnimator : Hero.AddComponent<Animator>();
            Combat.SentinelSurfaces = Sentinel.GetComponentsInChildren<Renderer>(true);
            Combat.Slash = Effect("Slash", Hero.transform).GetComponent<MeshFilter>();
            Combat.Impact = Effect("Impact", Hero.transform).GetComponent<ParticleSystem>();
            Combat.Trajectories = new[] { "weapon_tip_trajectory.json", "ActionSwing_02_trajectory.json", "ActionSwing_03_trajectory.json" }
                .Select(file => Load<TextAsset>(HeroFolder + file)).ToArray();
            EditorUtility.SetDirty(Combat);
            Aim(Hero.transform.position + Vector3.up, new Vector3(0.59f, 0.66f, -1).normalized * 3.8f, 43);
        }

        public void SaveApprovedScene()
        {
            // This opt-in belongs exclusively to the Owner-authorized P4-01B
            // batch. Never overwrite an existing scene or save during import.
            if (!Environment.GetCommandLineArgs().Contains("-saveApprovedLookDev") || File.Exists(ScenePath))
                throw new InvalidOperationException("Expected explicit approval and an unused showcase path.");
            if (!EditorSceneManager.SaveScene(Hero.scene, ScenePath))
                throw new IOException("Failed to save the approved look development scene.");
        }
    }
}
#endif
