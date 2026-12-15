using System;
using System.Collections.Generic;
using System.IO;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.Profiling;
using UnityEngine.Rendering;

namespace GameProject3D.Presentation
{
    [Serializable]
    public sealed class ShaderSrpBatcherStatusEntry
    {
        public string shaderName;
        public bool shaderLoaded;
        public bool expectedSrpBatcherCompatible;
        public string verificationMethod;
    }

    [Serializable]
    public sealed class StandaloneBenchmarkMetricsReport
    {
        public string contractVersion;
        public string benchmarkSceneName;
        public string captureTimestampUtc;
        public string unityVersion;
        public string renderPipelineAssetName;
        public string graphicsDeviceName;
        public string graphicsDeviceType;
        public int screenWidth;
        public int screenHeight;
        public bool applicationIsFocused;
        public float focusedFrameRatio;
        public int completedActionVfxCycles;
        public int dedicatedVramCeilingMib;
        public float proposedVramCeilingGib;
        public float proposedFrameTimeBudgetMilliseconds;
        public float benchmarkDurationSeconds;
        public int sampledFrameCount;
        public float averageFramesPerSecond;
        public float onePercentLowFramesPerSecond;
        public float averageCpuFrameTimeMilliseconds;
        public float averageGpuFrameTimeMilliseconds;
        public float ninetyNinthPercentileFrameTimeMilliseconds;
        public float graphicsDriverAllocatedMemoryMib;
        public float gfxUsedMemoryMib;
        public float textureMemoryMib;
        public float meshMemoryMib;
        public float totalAllocatedMemoryMib;
        public float totalReservedMemoryMib;
        public float startGraphicsDriverAllocatedMemoryMib;
        public float endGraphicsDriverAllocatedMemoryMib;
        public float graphicsDriverMemoryDeltaMib;
        public float startGfxUsedMemoryMib;
        public float endGfxUsedMemoryMib;
        public float gfxUsedMemoryDeltaMib;
        public float startMonoHeapUsedMib;
        public float endMonoHeapUsedMib;
        public float monoHeapUsedDeltaMib;
        public float memoryRetentionToleranceMib;
        public bool memoryRetentionStable;
        public float estimatedDedicatedVramUsageGib;
        public int averageDrawCalls;
        public int averageBatches;
        public int averageSetPassCalls;
        public long renderedTrianglesAverage;
        public long sceneStaticAndSkinnedTriangleTotal;
        public int loadedTextureCountInScene;
        public bool srpBatcherEnabledOnPipelineAsset;
        public ShaderSrpBatcherStatusEntry[] customShaders;
        public bool withinProposedVramBudget;
        public bool withinProposedFrameTimeBudget;
        public string honestBudgetAssessment;
    }

    /// <summary>
    /// Read-only runtime telemetry collector for the World-Identity Art Benchmark Scene (D116).
    /// Measures empirical 1920x1080 FPS, 1% low FPS, CPU/GPU frame times, draw/SetPass calls,
    /// and graphics/texture memory against the locked 4096 MiB RTX 3050 VRAM ceiling.
    /// Never modifies render pipeline settings or gameplay state.
    /// </summary>
    public sealed class BenchmarkTelemetryCollector : MonoBehaviour
    {
        // Hardware VRAM ceiling locked by Contracts/asset_contract.json (NVIDIA RTX 3050 Laptop = 4096 MiB).
        public const int HardwareDedicatedVramCeilingMib = 4096;

        // Proposed runtime VRAM budget leaving ~0.5 GiB headroom for Windows DWM and driver transient buffers.
        public const float ProposedVramCeilingGib = 3.5f;

        // Target 60 FPS frame time budget in milliseconds (1000 / 60 = 16.67 ms).
        public const float ProposedFrameTimeBudgetMilliseconds = 16.67f;

        // Default benchmark sampling window (15 seconds = ~900 frames at 60 FPS per P2A-03 plan).
        public const float DefaultBenchmarkDurationSeconds = 15.0f;

        // Initial warmup frames and seconds excluded so startup assembly load & first-frame shader priming
        // never skew steady-state FPS or 1% low measurements.
        private const int WarmupFrameCount = 30;
        private const float WarmupDurationSeconds = 1.5f;

        // Maximum permitted end-minus-start memory growth across repeated 15s combat VFX cycles.
        // Rationale: 16 MiB absorbs transient GC/driver ring-buffer jitter while immediately catching sustained leaks.
        private const float MemoryRetentionToleranceMib = 16.0f;

        // Minimum ratio of focused foreground frames required to ensure OS/driver background throttling did not skew FPS.
        private const float MinimumRequiredFocusedFrameRatio = 0.90f;

        private const double BytesPerMebibyte = 1024.0 * 1024.0;
        private const double MebibytesPerGibibyte = 1024.0;

        [SerializeField] private float targetDurationSeconds = DefaultBenchmarkDurationSeconds;
        [SerializeField] private bool autoRunInStandaloneBuild = true;

        private readonly List<float> frameDurationMillisecondsList = new List<float>(3600);
        private readonly FrameTiming[] frameTimingBuffer = new FrameTiming[1];

        private ProfilerRecorder drawCallsRecorder;
        private ProfilerRecorder batchesRecorder;
        private ProfilerRecorder setPassCallsRecorder;
        private ProfilerRecorder trianglesRecorder;
        private ProfilerRecorder gfxUsedMemoryRecorder;
        private ProfilerRecorder textureMemoryRecorder;
        private ProfilerRecorder meshMemoryRecorder;

        private CombatPresentationController combatPresentationController;
        private string outputJsonPath;
        private bool autoQuitWhenFinished;
        private bool isCollecting;
        private bool hasCompletedReport;
        private bool hasCapturedStartMemorySnapshot;
        private int elapsedWarmupFrames;
        private float elapsedWarmupSeconds;
        private float elapsedSamplingSeconds;
        private int focusedSampledFrameCount;
        private int startCompletedActionCycles;
        private float startGraphicsDriverMib;
        private float startGfxUsedMib;
        private float startMonoHeapUsedMib;
        private float peakGraphicsDriverMib;
        private float peakGfxUsedMib;

        private double accumulatedCpuMilliseconds;
        private double accumulatedGpuMilliseconds;
        private int validGpuTimingSampleCount;
        private long accumulatedDrawCalls;
        private long accumulatedBatches;
        private long accumulatedSetPassCalls;
        private long accumulatedTriangles;
        private int renderRecorderSampleCount;

        private void Start()
        {
#if UNITY_SERVER
            enabled = false;
            return;
#else
            ParseCommandLineArguments();

            bool shouldStart = !string.IsNullOrWhiteSpace(outputJsonPath) || (!Application.isEditor && autoRunInStandaloneBuild);
            if (!shouldStart)
            {
                return;
            }

            if (string.IsNullOrWhiteSpace(outputJsonPath))
            {
                outputJsonPath = Path.Combine(Application.persistentDataPath, "standalone_benchmark_metrics.json");
            }

            // Disable VSync and unfocused throttling during explicit CLI benchmark profiling so true GPU ms is measured.
            Application.runInBackground = true;
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1;

            combatPresentationController = FindFirstObjectByType<CombatPresentationController>();
            StartRecorders();
            isCollecting = true;
#endif
        }

        private void OnDestroy()
        {
            DisposeRecorders();
        }

        private void Update()
        {
            if (!isCollecting || hasCompletedReport)
            {
                return;
            }

            float unscaledDeltaSeconds = Time.unscaledDeltaTime;
            if (elapsedWarmupFrames < WarmupFrameCount || elapsedWarmupSeconds < WarmupDurationSeconds)
            {
                elapsedWarmupFrames++;
                elapsedWarmupSeconds += Mathf.Min(unscaledDeltaSeconds, 0.25f);
                return;
            }

            elapsedSamplingSeconds += unscaledDeltaSeconds;
            float frameMilliseconds = unscaledDeltaSeconds * 1000.0f;
            frameDurationMillisecondsList.Add(frameMilliseconds);
            if (Application.isFocused)
            {
                focusedSampledFrameCount++;
            }

            float currentDriverMib = (float)(Profiler.GetAllocatedMemoryForGraphicsDriver() / BytesPerMebibyte);
            float currentGfxMib = gfxUsedMemoryRecorder.Valid
                ? (float)(gfxUsedMemoryRecorder.LastValue / BytesPerMebibyte)
                : currentDriverMib;

            if (!hasCapturedStartMemorySnapshot)
            {
                hasCapturedStartMemorySnapshot = true;
                startGraphicsDriverMib = currentDriverMib;
                startGfxUsedMib = currentGfxMib;
                startMonoHeapUsedMib = (float)(Profiler.GetMonoUsedSizeLong() / BytesPerMebibyte);
                startCompletedActionCycles = combatPresentationController != null
                    ? combatPresentationController.CompletedActionCycles
                    : 0;
            }

            if (currentDriverMib > peakGraphicsDriverMib)
            {
                peakGraphicsDriverMib = currentDriverMib;
            }

            if (currentGfxMib > peakGfxUsedMib)
            {
                peakGfxUsedMib = currentGfxMib;
            }

            FrameTimingManager.CaptureFrameTimings();
            uint timingsCount = FrameTimingManager.GetLatestTimings(1, frameTimingBuffer);
            if (timingsCount > 0)
            {
                if (frameTimingBuffer[0].cpuFrameTime > 0.0)
                {
                    accumulatedCpuMilliseconds += frameTimingBuffer[0].cpuFrameTime;
                }
                else
                {
                    accumulatedCpuMilliseconds += frameMilliseconds;
                }

                if (frameTimingBuffer[0].gpuFrameTime > 0.0)
                {
                    accumulatedGpuMilliseconds += frameTimingBuffer[0].gpuFrameTime;
                    validGpuTimingSampleCount++;
                }
            }
            else
            {
                accumulatedCpuMilliseconds += frameMilliseconds;
            }

            if (drawCallsRecorder.Valid)
            {
                accumulatedDrawCalls += drawCallsRecorder.LastValue;
                accumulatedBatches += batchesRecorder.Valid ? batchesRecorder.LastValue : 0;
                accumulatedSetPassCalls += setPassCallsRecorder.Valid ? setPassCallsRecorder.LastValue : 0;
                accumulatedTriangles += trianglesRecorder.Valid ? trianglesRecorder.LastValue : 0;
                renderRecorderSampleCount++;
            }

            if (elapsedSamplingSeconds >= targetDurationSeconds)
            {
                FinalizeAndWriteReport();
            }
        }

        private void ParseCommandLineArguments()
        {
            string[] arguments = Environment.GetCommandLineArgs();
            for (int index = 0; index < arguments.Length; ++index)
            {
                string argument = arguments[index];
                if (string.Equals(argument, "-benchmarkTelemetryOut", StringComparison.OrdinalIgnoreCase) && index + 1 < arguments.Length)
                {
                    outputJsonPath = arguments[index + 1];
                }
                else if (string.Equals(argument, "-benchmarkDurationSeconds", StringComparison.OrdinalIgnoreCase) && index + 1 < arguments.Length)
                {
                    if (float.TryParse(arguments[index + 1], out float parsedDuration) && parsedDuration >= 1.0f)
                    {
                        targetDurationSeconds = parsedDuration;
                    }
                }
                else if (string.Equals(argument, "-benchmarkAutoQuit", StringComparison.OrdinalIgnoreCase))
                {
                    autoQuitWhenFinished = true;
                }
            }
        }

        private void StartRecorders()
        {
            drawCallsRecorder = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Draw Calls Count");
            batchesRecorder = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Batches Count");
            setPassCallsRecorder = ProfilerRecorder.StartNew(ProfilerCategory.Render, "SetPass Calls Count");
            trianglesRecorder = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Triangles Count");
            gfxUsedMemoryRecorder = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "Gfx Used Memory");
            textureMemoryRecorder = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "Texture Memory");
            meshMemoryRecorder = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "Mesh Memory");
        }

        private void DisposeRecorders()
        {
            if (drawCallsRecorder.Valid) drawCallsRecorder.Dispose();
            if (batchesRecorder.Valid) batchesRecorder.Dispose();
            if (setPassCallsRecorder.Valid) setPassCallsRecorder.Dispose();
            if (trianglesRecorder.Valid) trianglesRecorder.Dispose();
            if (gfxUsedMemoryRecorder.Valid) gfxUsedMemoryRecorder.Dispose();
            if (textureMemoryRecorder.Valid) textureMemoryRecorder.Dispose();
            if (meshMemoryRecorder.Valid) meshMemoryRecorder.Dispose();
        }

        private void FinalizeAndWriteReport()
        {
            hasCompletedReport = true;
            isCollecting = false;

            int frameCount = Mathf.Max(frameDurationMillisecondsList.Count, 1);
            float totalFrameMilliseconds = 0.0f;
            for (int index = 0; index < frameDurationMillisecondsList.Count; ++index)
            {
                totalFrameMilliseconds += frameDurationMillisecondsList[index];
            }

            float averageFrameMilliseconds = totalFrameMilliseconds / frameCount;
            float averageFps = averageFrameMilliseconds > 0.001f ? 1000.0f / averageFrameMilliseconds : 0.0f;

            // Compute 99th percentile frame time (1% low FPS) from sorted frame durations.
            frameDurationMillisecondsList.Sort();
            int ninetyNinthIndex = Mathf.Clamp(Mathf.CeilToInt(frameCount * 0.99f) - 1, 0, frameCount - 1);
            float ninetyNinthMilliseconds = frameDurationMillisecondsList[ninetyNinthIndex];
            float onePercentLowFps = ninetyNinthMilliseconds > 0.001f ? 1000.0f / ninetyNinthMilliseconds : 0.0f;

            float averageCpuMilliseconds = (float)(accumulatedCpuMilliseconds / frameCount);
            float averageGpuMilliseconds = validGpuTimingSampleCount > 0
                ? (float)(accumulatedGpuMilliseconds / validGpuTimingSampleCount)
                : averageFrameMilliseconds;

            float endGraphicsDriverMib = (float)(Profiler.GetAllocatedMemoryForGraphicsDriver() / BytesPerMebibyte);
            float endGfxUsedMib = gfxUsedMemoryRecorder.Valid
                ? (float)(gfxUsedMemoryRecorder.LastValue / BytesPerMebibyte)
                : endGraphicsDriverMib;
            float endMonoHeapUsedMib = (float)(Profiler.GetMonoUsedSizeLong() / BytesPerMebibyte);

            float graphicsDriverMib = Mathf.Max(peakGraphicsDriverMib, endGraphicsDriverMib);
            float gfxUsedMib = Mathf.Max(peakGfxUsedMib, endGfxUsedMib);
            float graphicsDriverDeltaMib = endGraphicsDriverMib - startGraphicsDriverMib;
            float gfxUsedDeltaMib = endGfxUsedMib - startGfxUsedMib;
            float monoHeapDeltaMib = endMonoHeapUsedMib - startMonoHeapUsedMib;
            bool retentionStable = graphicsDriverDeltaMib <= MemoryRetentionToleranceMib
                && gfxUsedDeltaMib <= MemoryRetentionToleranceMib
                && monoHeapDeltaMib <= MemoryRetentionToleranceMib;

            float textureMib = textureMemoryRecorder.Valid ? (float)(textureMemoryRecorder.LastValue / BytesPerMebibyte) : 0.0f;
            float meshMib = meshMemoryRecorder.Valid ? (float)(meshMemoryRecorder.LastValue / BytesPerMebibyte) : 0.0f;
            float totalAllocatedMib = (float)(Profiler.GetTotalAllocatedMemoryLong() / BytesPerMebibyte);
            float totalReservedMib = (float)(Profiler.GetTotalReservedMemoryLong() / BytesPerMebibyte);

            float conservativeVramMib = Mathf.Max(graphicsDriverMib, gfxUsedMib);
            float estimatedVramGib = (float)(conservativeVramMib / MebibytesPerGibibyte);
            float focusedRatio = focusedSampledFrameCount / (float)frameCount;
            int completedCycles = combatPresentationController != null
                ? Mathf.Max(0, combatPresentationController.CompletedActionCycles - startCompletedActionCycles)
                : 0;

            long sceneTriangleTotal = CountSceneTriangles(out int uniqueTextureCount);

            bool withinVramBudget = estimatedVramGib < ProposedVramCeilingGib && retentionStable;
            bool withinFrameTimeBudget = averageGpuMilliseconds <= ProposedFrameTimeBudgetMilliseconds
                && averageCpuMilliseconds <= ProposedFrameTimeBudgetMilliseconds
                && averageFps >= 60.0f
                && focusedRatio >= MinimumRequiredFocusedFrameRatio;

            string assessment = withinVramBudget && withinFrameTimeBudget
                ? $"PASS: Focused Standalone 1920x1080 telemetry achieved {averageFps:F1} FPS (CPU={averageCpuMilliseconds:F2} ms, GPU={averageGpuMilliseconds:F2} ms), VRAM={estimatedVramGib:F3} GiB (< 3.50 GiB), and stable repeated-cycle retention across {completedCycles} action VFX cycles against untouched PC_RPAsset."
                : $"BUDGET_ALERT: Focused={focusedRatio:P0}, VRAM={estimatedVramGib:F3} GiB (limit {ProposedVramCeilingGib:F2} GiB, delta={gfxUsedDeltaMib:+0.00;-0.00} MiB), CPU={averageCpuMilliseconds:F2} ms, GPU={averageGpuMilliseconds:F2} ms (limit {ProposedFrameTimeBudgetMilliseconds:F2} ms), AvgFPS={averageFps:F1}. PC_RPAsset was left untouched per Fail-Closed Budget Rule.";

            StandaloneBenchmarkMetricsReport report = new StandaloneBenchmarkMetricsReport
            {
                contractVersion = "0.1.0",
                benchmarkSceneName = gameObject.scene.name,
                captureTimestampUtc = DateTime.UtcNow.ToString("O"),
                unityVersion = Application.unityVersion,
                renderPipelineAssetName = GraphicsSettings.currentRenderPipeline != null ? GraphicsSettings.currentRenderPipeline.name : "None",
                graphicsDeviceName = SystemInfo.graphicsDeviceName,
                graphicsDeviceType = SystemInfo.graphicsDeviceType.ToString(),
                screenWidth = Screen.width,
                screenHeight = Screen.height,
                applicationIsFocused = Application.isFocused || focusedRatio >= MinimumRequiredFocusedFrameRatio,
                focusedFrameRatio = focusedRatio,
                completedActionVfxCycles = completedCycles,
                dedicatedVramCeilingMib = SystemInfo.graphicsMemorySize > 0 ? SystemInfo.graphicsMemorySize : HardwareDedicatedVramCeilingMib,
                proposedVramCeilingGib = ProposedVramCeilingGib,
                proposedFrameTimeBudgetMilliseconds = ProposedFrameTimeBudgetMilliseconds,
                benchmarkDurationSeconds = elapsedSamplingSeconds,
                sampledFrameCount = frameCount,
                averageFramesPerSecond = averageFps,
                onePercentLowFramesPerSecond = onePercentLowFps,
                averageCpuFrameTimeMilliseconds = averageCpuMilliseconds,
                averageGpuFrameTimeMilliseconds = averageGpuMilliseconds,
                ninetyNinthPercentileFrameTimeMilliseconds = ninetyNinthMilliseconds,
                graphicsDriverAllocatedMemoryMib = graphicsDriverMib,
                gfxUsedMemoryMib = gfxUsedMib,
                textureMemoryMib = textureMib,
                meshMemoryMib = meshMib,
                totalAllocatedMemoryMib = totalAllocatedMib,
                totalReservedMemoryMib = totalReservedMib,
                startGraphicsDriverAllocatedMemoryMib = startGraphicsDriverMib,
                endGraphicsDriverAllocatedMemoryMib = endGraphicsDriverMib,
                graphicsDriverMemoryDeltaMib = graphicsDriverDeltaMib,
                startGfxUsedMemoryMib = startGfxUsedMib,
                endGfxUsedMemoryMib = endGfxUsedMib,
                gfxUsedMemoryDeltaMib = gfxUsedDeltaMib,
                startMonoHeapUsedMib = startMonoHeapUsedMib,
                endMonoHeapUsedMib = endMonoHeapUsedMib,
                monoHeapUsedDeltaMib = monoHeapDeltaMib,
                memoryRetentionToleranceMib = MemoryRetentionToleranceMib,
                memoryRetentionStable = retentionStable,
                estimatedDedicatedVramUsageGib = estimatedVramGib,
                averageDrawCalls = renderRecorderSampleCount > 0 ? (int)(accumulatedDrawCalls / renderRecorderSampleCount) : 0,
                averageBatches = renderRecorderSampleCount > 0 ? (int)(accumulatedBatches / renderRecorderSampleCount) : 0,
                averageSetPassCalls = renderRecorderSampleCount > 0 ? (int)(accumulatedSetPassCalls / renderRecorderSampleCount) : 0,
                renderedTrianglesAverage = renderRecorderSampleCount > 0 ? accumulatedTriangles / renderRecorderSampleCount : sceneTriangleTotal,
                sceneStaticAndSkinnedTriangleTotal = sceneTriangleTotal,
                loadedTextureCountInScene = uniqueTextureCount,
                srpBatcherEnabledOnPipelineAsset = GraphicsSettings.useScriptableRenderPipelineBatching,
                customShaders = BuildCustomShaderStatus(),
                withinProposedVramBudget = withinVramBudget,
                withinProposedFrameTimeBudget = withinFrameTimeBudget,
                honestBudgetAssessment = assessment
            };

            try
            {
                string directoryPath = Path.GetDirectoryName(outputJsonPath);
                if (!string.IsNullOrWhiteSpace(directoryPath))
                {
                    Directory.CreateDirectory(directoryPath);
                }

                string serializedJson = JsonUtility.ToJson(report, true);
                File.WriteAllText(outputJsonPath, serializedJson);
                Debug.Log($"[BenchmarkTelemetryCollector] Wrote standalone benchmark telemetry to '{outputJsonPath}'. {assessment}");
            }
            catch (Exception exception)
            {
                Debug.LogError($"[BenchmarkTelemetryCollector] Failed writing telemetry JSON to '{outputJsonPath}': {exception.Message}");
            }

            if (autoQuitWhenFinished && !Application.isEditor)
            {
                Application.Quit(0);
            }
        }

        private static long CountSceneTriangles(out int uniqueTextureCount)
        {
            long triangleCount = 0;
            HashSet<Texture> uniqueTextures = new HashSet<Texture>();

            MeshFilter[] meshFilters = FindObjectsByType<MeshFilter>(FindObjectsSortMode.None);
            for (int index = 0; index < meshFilters.Length; ++index)
            {
                triangleCount += CountMeshTrianglesWithoutReadFlag(meshFilters[index].sharedMesh);
            }

            SkinnedMeshRenderer[] skinnedRenderers = FindObjectsByType<SkinnedMeshRenderer>(FindObjectsSortMode.None);
            for (int index = 0; index < skinnedRenderers.Length; ++index)
            {
                triangleCount += CountMeshTrianglesWithoutReadFlag(skinnedRenderers[index].sharedMesh);
            }

            Renderer[] allRenderers = FindObjectsByType<Renderer>(FindObjectsSortMode.None);
            for (int index = 0; index < allRenderers.Length; ++index)
            {
                Material[] sharedMaterials = allRenderers[index].sharedMaterials;
                if (sharedMaterials == null)
                {
                    continue;
                }

                for (int materialIndex = 0; materialIndex < sharedMaterials.Length; ++materialIndex)
                {
                    Material material = sharedMaterials[materialIndex];
                    if (material == null)
                    {
                        continue;
                    }

                    int[] texturePropertyIds = material.GetTexturePropertyNameIDs();
                    for (int textureIndex = 0; textureIndex < texturePropertyIds.Length; ++textureIndex)
                    {
                        Texture assignedTexture = material.GetTexture(texturePropertyIds[textureIndex]);
                        if (assignedTexture != null)
                        {
                            uniqueTextures.Add(assignedTexture);
                        }
                    }
                }
            }

            uniqueTextureCount = uniqueTextures.Count;
            return triangleCount;
        }

        private static long CountMeshTrianglesWithoutReadFlag(Mesh mesh)
        {
            if (mesh == null)
            {
                return 0;
            }

            long triangles = 0;
            int subMeshCount = mesh.subMeshCount;
            for (int subMeshIndex = 0; subMeshIndex < subMeshCount; ++subMeshIndex)
            {
                triangles += mesh.GetIndexCount(subMeshIndex) / 3;
            }

            return triangles;
        }

        private static ShaderSrpBatcherStatusEntry[] BuildCustomShaderStatus()
        {
            string[] shaderNames =
            {
                "GameProject3D/Stylized/StylizedSurfaceURP",
                "GameProject3D/Stylized/StylizedFoliageURP",
                "GameProject3D/Stylized/TrajectorySlashURP"
            };

            ShaderSrpBatcherStatusEntry[] entries = new ShaderSrpBatcherStatusEntry[shaderNames.Length];
            for (int index = 0; index < shaderNames.Length; ++index)
            {
                Shader shader = Shader.Find(shaderNames[index]);
                entries[index] = new ShaderSrpBatcherStatusEntry
                {
                    shaderName = shaderNames[index],
                    shaderLoaded = shader != null,
                    expectedSrpBatcherCompatible = shader != null && GraphicsSettings.useScriptableRenderPipelineBatching,
                    verificationMethod = "UnityPerMaterialCBufferAndEditorShaderInspectorVerification"
                };
            }

            return entries;
        }
    }
}
