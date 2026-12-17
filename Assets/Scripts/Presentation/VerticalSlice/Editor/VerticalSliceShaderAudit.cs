#if UNITY_EDITOR && !UNITY_SERVER
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace VerticalSlice.Editor
{
    public static class VerticalSliceShaderAudit
    {
        public const string Materials = "Assets/VFX/VerticalSlice/";
        public const string Art = "Assets/Art/VerticalSlice/";
        public const string ScenePath = "Assets/Scenes/VerticalSlice_LookDev.unity";

        public static string Output => Path.GetFullPath(Environment.GetEnvironmentVariable("VERTICAL_SLICE_OUTPUT")
            ?? "QA_Artifacts/Phase-4/VFXLookDev");

        [Serializable]
        public class Stamp
        {
            public string unity = Application.unityVersion;
            public string pipeline = UnityEditor.PackageManager.PackageInfo.FindForAssembly(
                typeof(UniversalRenderPipelineAsset).Assembly).version;
            public string colorSpace = QualitySettings.activeColorSpace.ToString();
            public string device = SystemInfo.graphicsDeviceName;
            public string residentRevision = "6.1.0";
            public string contractVersion = "0.1.0";
        }

        [Serializable]
        private sealed class Audit : Stamp
        {
            public ShaderResult[] shaders;
            public int compatibleCount;
            public bool passed;
        }

        [Serializable]
        private sealed class ShaderResult
        {
            public string path;
            public int compatibilityCode;
            public string issueReason;
            public string[] messages;
            public bool supported;
        }

        public static void Write(string name, object data)
        {
            Directory.CreateDirectory(Output);
            File.WriteAllText(Path.Combine(Output, name), JsonUtility.ToJson(data, true));
        }

        public static T Load<T>(string path) where T : UnityEngine.Object
        {
            T asset = AssetDatabase.LoadAssetAtPath<T>(path);
            if (!asset)
                throw new FileNotFoundException($"Required {typeof(T).Name} missing at {path}.");
            return asset;
        }

        public static string ShaderPath(string name) =>
            $"Assets/Shaders/VerticalSlice/Shader_VerticalSlice_{name}_URP.shader";

        private static void InitializeShaderThroughUrp(Material sampleMaterial, string shaderPath)
        {
            // Layer 31 isolates the temporary probe quad from any active Look-Dev scene
            // geometry while forcing URP RenderGraph to compile and register SRP Batcher metadata.
            const int probeLayer = 31;
            const int probeResolution = 64;

            // Force synchronous device compilation for every named pass first so deferred
            // compilation cannot mask warnings or leave subshader batcher state uninitialized.
            for (int passIndex = 0; passIndex < sampleMaterial.passCount; passIndex++)
            {
                if (!sampleMaterial.SetPass(passIndex))
                    throw new InvalidOperationException($"Cannot bind {shaderPath} pass {passIndex}.");
            }

            RenderTexture temporaryTarget = RenderTexture.GetTemporary(
                probeResolution, probeResolution, 16, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            GameObject probeQuad = GameObject.CreatePrimitive(PrimitiveType.Quad);
            GameObject probeLightObject = new GameObject("VerticalSliceShaderAuditLight");
            GameObject probeCameraObject = new GameObject("VerticalSliceShaderAuditCamera");
            try
            {
                probeQuad.hideFlags = HideFlags.HideAndDontSave;
                probeQuad.layer = probeLayer;
                probeQuad.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                Collider quadCollider = probeQuad.GetComponent<Collider>();
                if (quadCollider)
                    UnityEngine.Object.DestroyImmediate(quadCollider);
                MeshRenderer quadRenderer = probeQuad.GetComponent<MeshRenderer>();
                quadRenderer.sharedMaterial = sampleMaterial;
                quadRenderer.shadowCastingMode = ShadowCastingMode.On;
                quadRenderer.receiveShadows = true;

                probeLightObject.hideFlags = HideFlags.HideAndDontSave;
                Light probeLight = probeLightObject.AddComponent<Light>();
                probeLight.type = LightType.Directional;
                probeLight.shadows = LightShadows.Soft;
                probeLight.cullingMask = 1 << probeLayer;
                probeLightObject.transform.rotation = Quaternion.Euler(40f, 30f, 0f);

                probeCameraObject.hideFlags = HideFlags.HideAndDontSave;
                Camera probeCamera = probeCameraObject.AddComponent<Camera>();
                probeCamera.transform.SetPositionAndRotation(new Vector3(0f, 0f, -2f), Quaternion.identity);
                probeCamera.cullingMask = 1 << probeLayer;
                probeCamera.clearFlags = CameraClearFlags.SolidColor;
                probeCamera.backgroundColor = Color.black;
                probeCamera.allowHDR = true;
                probeCamera.targetTexture = temporaryTarget;
                probeCamera.Render();
                probeCamera.targetTexture = null;
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(probeCameraObject);
                UnityEngine.Object.DestroyImmediate(probeLightObject);
                UnityEngine.Object.DestroyImmediate(probeQuad);
                RenderTexture.ReleaseTemporary(temporaryTarget);
            }
        }

        public static void Run()
        {
            // Both SRP Batcher inspection methods are internal in Unity 6000.0.74f1.
            // Resolve their exact signatures and fail closed if unavailable, because
            // shader.isSupported alone does not verify UnityPerMaterial batching across passes.
            MethodInfo compatibilityQuery = typeof(ShaderUtil).GetMethod("GetSRPBatcherCompatibilityCode",
                BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic,
                null, new[] { typeof(Shader), typeof(int) }, null)
                ?? throw new MissingMethodException("ShaderUtil.GetSRPBatcherCompatibilityCode(Shader, int)");
            MethodInfo issueReasonQuery = typeof(ShaderUtil).GetMethod("GetSRPBatcherCompatibilityIssueReason",
                BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic,
                null, new[] { typeof(Shader), typeof(int), typeof(int) }, null)
                ?? throw new MissingMethodException("ShaderUtil.GetSRPBatcherCompatibilityIssueReason(Shader, int, int)");

            string[] names = { "CharacterToon", "WorldStylized", "FoliageWind", "ArcaneVFX" };
            var audit = new Audit { shaders = new ShaderResult[names.Length] };
            bool previousAsyncCompilation = ShaderUtil.allowAsyncCompilation;
            ShaderUtil.allowAsyncCompilation = false;
            try
            {
                for (int index = 0; index < names.Length; index++)
                {
                    string path = ShaderPath(names[index]);
                    AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);
                    Shader shader = Load<Shader>(path);
                    var sample = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
                    try
                    {
                        InitializeShaderThroughUrp(sample, path);
                    }
                    finally
                    {
                        UnityEngine.Object.DestroyImmediate(sample);
                    }

                    int compatibilityCode = (int)compatibilityQuery.Invoke(null, new object[] { shader, 0 });
                    string issueReason = compatibilityCode == 0
                        ? string.Empty
                        : (string)issueReasonQuery.Invoke(null, new object[] { shader, 0, compatibilityCode })
                            ?? $"UnknownCompatibilityCode({compatibilityCode})";

                    var result = new ShaderResult
                    {
                        path = path,
                        compatibilityCode = compatibilityCode,
                        issueReason = issueReason,
                        supported = shader.isSupported,
                        messages = ShaderUtil.GetShaderMessages(shader)
                            .Select(message => $"{message.severity} at {message.line} {message.message}").ToArray()
                    };
                    audit.shaders[index] = result;
                    if (result.compatibilityCode == 0 && result.supported && result.messages.Length == 0)
                        audit.compatibleCount++;
                }
            }
            finally
            {
                ShaderUtil.allowAsyncCompilation = previousAsyncCompilation;
            }

            audit.passed = audit.compatibleCount == names.Length && audit.unity == "6000.0.74f1"
                && audit.pipeline == "17.0.4" && QualitySettings.activeColorSpace == ColorSpace.Linear
                && GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset;
            Write("srp_batcher_audit.json", audit);
            if (!audit.passed)
                throw new InvalidOperationException("P4-01B requires all four shaders, no messages and the locked URP environment.");
        }
    }
}
#endif
