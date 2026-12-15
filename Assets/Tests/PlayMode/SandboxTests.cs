#if UNITY_EDITOR
using System.Collections;
using System.IO;
using System.Linq;
using GameProject3D.Domain;
using GameProject3D.Runtime;
using NUnit.Framework;
using TMPro;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace GameProject3D.PlayMode
{
    public sealed class SandboxTests
    {
        private PrototypeSandbox sandbox;
        private Keyboard keyboard;
        private InputSettings.EditorInputBehaviorInPlayMode previousEditorInputBehavior;
        private InputSettings.BackgroundBehavior previousBackgroundBehavior;
        private const string ScenePath = "Assets/Scenes/Prototype_SandboxPlaytest.unity";

        [UnitySetUp]
        public IEnumerator EnterScene()
        {
            // Batch-mode test runs have no focused Game view window. Temporarily disable
            // focus gating so synthetic KeyboardState events reach Play Mode actions, then
            // restore the original settings during teardown so editor state stays untouched.
            previousEditorInputBehavior = InputSystem.settings.editorInputBehaviorInPlayMode;
            previousBackgroundBehavior = InputSystem.settings.backgroundBehavior;
            InputSystem.settings.editorInputBehaviorInPlayMode =
                InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
            InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;

            // Loading by path keeps the prototype out of production build settings.
            keyboard = InputSystem.AddDevice<Keyboard>();
            InputSystem.EnableDevice(keyboard);
            yield return EditorSceneManager.LoadSceneAsyncInPlayMode(ScenePath,
                new LoadSceneParameters(LoadSceneMode.Additive));
            yield return null;
            sandbox = Object.FindFirstObjectByType<PrototypeSandbox>();
            Assert.IsNotNull(sandbox);
            LogAssert.NoUnexpectedReceived();
        }

        [UnityTearDown]
        public IEnumerator ExitScene()
        {
            if (keyboard != null)
            {
                InputSystem.RemoveDevice(keyboard);
                keyboard = null;
            }
            InputSystem.settings.editorInputBehaviorInPlayMode = previousEditorInputBehavior;
            InputSystem.settings.backgroundBehavior = previousBackgroundBehavior;
            Scene loadedScene = SceneManager.GetSceneByPath(ScenePath);
            if (loadedScene.isLoaded)
                yield return SceneManager.UnloadSceneAsync(loadedScene);
            LogAssert.NoUnexpectedReceived();
        }

        [UnityTest]
        public IEnumerator MoveAndInteractThroughPlayerMap()
        {
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.E));
            // Give the template's Hold interaction twice its configured duration
            // so scheduling differences cannot shorten the required press.
            yield return new WaitForSecondsRealtime(InputSystem.settings.defaultHoldTime * 2);
            Assert.AreEqual(1, sandbox.Inventory.Count);
            Assert.Less(sandbox.Inventory.Durability, ResidentInventoryState.MaximumDurability);

            Vector3 start = sandbox.Resident.transform.position;
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.W, Key.LeftShift));
            yield return null;
            yield return null;
            Assert.Greater(sandbox.Resident.transform.position.z, start.z);
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.C));
            yield return null;
            Assert.Less(sandbox.Resident.height, 1.8f);
            InputSystem.QueueStateEvent(keyboard, new KeyboardState());
            yield return null;
            Assert.AreEqual(1.8f, sandbox.Resident.height);
        }

        [UnityTest]
        public IEnumerator ChainAttacksAgainstTarget()
        {
            sandbox.Resident.enabled = false;
            sandbox.Resident.transform.position = Vector3.forward * 3.5f;
            sandbox.Resident.enabled = true;
            int hits = 0;
            sandbox.Combat.HitConfirmed += confirmation => hits++;
            // Bound the wait to several full combos to turn a stuck phase
            // into a test failure instead of hanging the entire runner.
            float deadline = Time.realtimeSinceStartup + 8;
            for (int step = 1; step <= 3; step++)
            {
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.Enter));
                yield return null;
                InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                while (hits < step && Time.realtimeSinceStartup < deadline)
                    yield return null;
                Assert.AreEqual(step, hits);
                Assert.AreEqual(step, sandbox.Combat.ComboStep);
            }
            while (sandbox.Combat.Phase != CombatPhase.Idle && Time.realtimeSinceStartup < deadline)
                yield return null;
            Assert.AreEqual(CombatPhase.Idle, sandbox.Combat.Phase);
            Assert.AreEqual(3, hits);
        }

        [UnityTest]
        public IEnumerator SwitchLanguageAndCaptureBothFrames()
        {
            PrototypeHud display = sandbox.Interface;
            Assert.AreEqual("vi", display.Catalog.Language);
            string title = display.Title.text;
            foreach (string language in new[] { "vi", "en" })
            {
                yield return null;
                Assert.AreEqual(language, display.Catalog.Language);
                Assert.AreEqual(display.Catalog.Get("TITLE"), display.Title.text);
                string letters = string.Concat(display.Catalog.Keys.Select(display.Catalog.Get));
                foreach (char letter in letters.Distinct().Where(character => !char.IsWhiteSpace(character)))
                    Assert.IsTrue(display.Typeface.HasCharacter(letter, false, true), $"Missing U+{(int)letter:X4}");
                Capture(language);
                display.LanguageButton.onClick.Invoke();
            }
            yield return null;
            Assert.AreEqual("vi", display.Catalog.Language);
            Assert.AreEqual(title, display.Title.text);
        }

        private void Capture(string language)
        {
            // Render at the HUD reference resolution. Batch mode cannot rely
            // on WaitForEndOfFrame or a visible Game view for screenshots.
            Camera camera = sandbox.View;
            RenderTexture previous = RenderTexture.active;
            RenderTexture target = RenderTexture.GetTemporary(1280, 720, 24);
            var pixels = new Texture2D(target.width, target.height, TextureFormat.RGB24, false);
            try
            {
                camera.targetTexture = target;
                Canvas.ForceUpdateCanvases();
                foreach (TMP_Text label in sandbox.Interface.GetComponentsInChildren<TMP_Text>())
                {
                    label.ForceMeshUpdate();
                    Assert.IsFalse(label.isTextOverflowing, label.name);
                    if (label.text.Length > 0)
                        Assert.IsTrue(label.textInfo.characterInfo.Any(character => character.isVisible));
                }
                camera.Render();
                RenderTexture.active = target;
                pixels.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0);
                pixels.Apply();
                string folder = Path.GetFullPath("QA_Artifacts/Phase-2A/GameplayPrototype");
                Directory.CreateDirectory(folder);
                File.WriteAllBytes(Path.Combine(folder, "hud_" + language + ".png"), pixels.EncodeToPNG());
            }
            finally
            {
                camera.targetTexture = null;
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(target);
                Object.Destroy(pixels);
            }
        }
    }
}
#endif
