using System;
using GameProject3D.Runtime;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

namespace GameProject3D.Editor
{
    public static class PrototypeSceneBuilder
    {
        public const string ScenePath = "Assets/Scenes/Prototype_SandboxPlaytest.unity";

        [MenuItem("Tools/Gameplay/Build sandbox playtest")]
        public static void Build()
        {
            InputActionAsset input = AssetDatabase.LoadAssetAtPath<InputActionAsset>(
                "Assets/InputSystem_Actions.inputactions");
            if (!input)
                throw new InvalidOperationException("Input template unavailable");
            foreach (string action in new[] { "Move", "Look", "Attack", "Interact", "Jump", "Sprint", "Crouch" })
                input.FindAction("Player/" + action, true);

            // Refuse to overwrite a prototype that is open for editing.
            if (SceneManager.GetSceneByPath(ScenePath).isLoaded)
                throw new InvalidOperationException("Close the prototype scene before rebuilding");

            // Unity rejects additive creation beside an untitled startup scene.
            // In the interactive editor, replace only a lone, untouched default scene.
            Scene previous = SceneManager.GetActiveScene();
            bool useSingleScene = Application.isBatchMode ||
                (SceneManager.sceneCount == 1 && string.IsNullOrEmpty(previous.path) && !previous.isDirty);
            NewSceneMode mode = useSingleScene ? NewSceneMode.Single : NewSceneMode.Additive;
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, mode);
            try
            {
                if (SceneManager.GetActiveScene() != scene && !SceneManager.SetActiveScene(scene))
                    throw new InvalidOperationException("Could not activate prototype scene");
                var sandbox = new GameObject("Sandbox").AddComponent<PrototypeSandbox>();
                var settings = new SerializedObject(sandbox);
                settings.FindProperty("inputTemplate").objectReferenceValue = input;
                settings.ApplyModifiedPropertiesWithoutUndo();
                Light sunlight = new GameObject("Sun").AddComponent<Light>();
                sunlight.type = LightType.Directional;
                sunlight.transform.rotation = Quaternion.Euler(48, -32, 0);
                if (!EditorSceneManager.SaveScene(scene, ScenePath))
                    throw new InvalidOperationException("Could not save prototype scene");
                Debug.Log("[Gameplay][INFO] Prototype built at " + ScenePath);
            }
            finally
            {
                // Single mode replaces the previous scene and must leave the new scene open.
                if (mode == NewSceneMode.Additive)
                {
                    if (previous.isLoaded)
                        SceneManager.SetActiveScene(previous);
                    EditorSceneManager.CloseScene(scene, true);
                }
            }
        }
    }
}
