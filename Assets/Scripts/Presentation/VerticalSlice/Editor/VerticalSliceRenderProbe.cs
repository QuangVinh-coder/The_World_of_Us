#if UNITY_EDITOR && !UNITY_SERVER
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using static VerticalSlice.Editor.VerticalSliceShaderAudit;

namespace VerticalSlice.Editor
{
    // Capture from the real URP camera. Always release targets even when an
    // assertion fails halfway through a gallery or an overdraw measurement.
    internal sealed class VerticalSliceRenderProbe : IDisposable
    {
        // The benchmark resolution in art bible 0.1 allows hardware comparisons.
        private const int Width = 1920;
        private const int Height = 1080;
        private readonly Camera camera;
        private readonly RenderTexture target;
        private readonly Texture2D pixels;
        private readonly Metrics metrics = new Metrics();

        [Serializable]
        private sealed class Metrics : Stamp
        {
            public string source = "Unity Editor offscreen URP camera throughput, one final GPU readback fence";
            public string renderMode;
            public bool nativeRenderGraph;
            public int width = Width;
            public int height = Height;
            public int timedFrames;
            public double framesPerSecond;
            public double meanFrameMilliseconds;
            public int dedicatedUsedMiB;
            public int dedicatedTotalMiB;
            public string memorySource = "nvidia-smi device-wide dedicated memory while the scene is resident";
            public string coverageMethod = "Additive VFX fragment layers in an isolated floating-point target before scene occlusion";
            public List<Coverage> overdraw = new List<Coverage>();
        }

        [Serializable]
        private sealed class Coverage
        {
            public string name;
            public int particles;
            public int vertices;
            public int coveredPixels;
            public int peakLayers;
            public double meanLayersOnCoveredPixels;
        }

        public VerticalSliceRenderProbe(Camera camera)
        {
            this.camera = camera;
            var pipeline = (UniversalRenderPipelineAsset)GraphicsSettings.currentRenderPipeline;
            var settings = new SerializedObject(pipeline);
            var index = settings.FindProperty("m_DefaultRendererIndex").intValue;
            var renderer = (UniversalRendererData)settings.FindProperty("m_RendererDataList")
                .GetArrayElementAtIndex(index).objectReferenceValue;
            metrics.renderMode = renderer.renderingMode.ToString();
            metrics.nativeRenderGraph = !GraphicsSettings.GetRenderPipelineSettings<RenderGraphSettings>().enableRenderCompatibilityMode;
            if (!metrics.nativeRenderGraph || renderer.renderingMode != RenderingMode.ForwardPlus)
                throw new InvalidDataException("Expected native URP RenderGraph and Forward+.");
            target = RenderTexture.GetTemporary(Width, Height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            pixels = new Texture2D(Width, Height, TextureFormat.RGB24, false);
            camera.targetTexture = target;
        }

        private static void Read(RenderTexture texture, Texture2D output)
        {
            RenderTexture previous = RenderTexture.active;
            try
            {
                RenderTexture.active = texture;
                output.ReadPixels(new Rect(0, 0, Width, Height), 0, 0, false);
                output.Apply(false, false);
            }
            finally
            {
                RenderTexture.active = previous;
            }
        }

        public void Capture(string name)
        {
            camera.Render();
            Read(target, pixels);
            string path = Path.Combine(Output, "Unity", name + ".png");
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllBytes(path, pixels.EncodeToPNG());
        }

        public void SaveFilmstrip(string sequence)
        {
            // A 4 by 3 sheet holds the twelve chronological samples. Keep
            // individual 1080p files for detailed inspection of the contact frame.
            const int columns = 4;
            const int rows = 3;
            const int cellWidth = Width / columns;
            const int cellHeight = Height / columns;
            string folder = Path.Combine(Output, "Unity", sequence);
            string[] files = Directory.GetFiles(folder, "*.png").OrderBy(file => file, StringComparer.Ordinal).ToArray();
            if (files.Length != columns * rows)
                throw new InvalidDataException("Unexpected frame count for " + sequence);
            var sheet = new Texture2D(Width, rows * cellHeight, TextureFormat.RGB24, false);
            var tile = RenderTexture.GetTemporary(cellWidth, cellHeight, 0, RenderTextureFormat.ARGB32,
                RenderTextureReadWrite.sRGB);
            RenderTexture previous = RenderTexture.active;
            try
            {
                for (int index = 0; index < files.Length; index++)
                {
                    if (!pixels.LoadImage(File.ReadAllBytes(files[index])))
                        throw new InvalidDataException("Unreadable Unity capture " + files[index]);
                    Graphics.Blit(pixels, tile);
                    RenderTexture.active = tile;
                    int row = rows - 1 - index / columns;
                    sheet.ReadPixels(new Rect(0, 0, cellWidth, cellHeight), index % columns * cellWidth,
                        row * cellHeight, false);
                }
                sheet.Apply(false, false);
                File.WriteAllBytes(folder + "_Filmstrip.png", sheet.EncodeToPNG());
            }
            finally
            {
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(tile);
                UnityEngine.Object.DestroyImmediate(sheet);
            }
        }

        public void MeasureLayers(string name, params Renderer[] effects)
        {
            // Layer 31 is used only for this in-memory capture. No layer
            // registration, saved material or renderer setting is modified.
            const int probeLayer = 31;
            var originalLayers = effects.Select(effect => effect.gameObject.layer).ToArray();
            var blocks = effects.Select(effect =>
            {
                var block = new MaterialPropertyBlock();
                effect.GetPropertyBlock(block);
                return block;
            }).ToArray();
            var cameraData = camera.GetUniversalAdditionalCameraData();
            bool postProcessing = cameraData.renderPostProcessing;
            Color background = camera.backgroundColor;
            int mask = camera.cullingMask;
            var buffer = RenderTexture.GetTemporary(Width, Height, 24, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
            var image = new Texture2D(Width, Height, TextureFormat.RGBAFloat, false, true);
            try
            {
                var measure = new MaterialPropertyBlock();
                measure.SetFloat("_MeasureCoverage", 1);
                var record = new Coverage { name = name };
                foreach (Renderer effect in effects)
                {
                    effect.gameObject.layer = probeLayer;
                    effect.SetPropertyBlock(measure);
                    if (effect.TryGetComponent(out ParticleSystem particles))
                        record.particles += particles.particleCount;
                    if (effect.TryGetComponent(out MeshFilter filter) && filter.sharedMesh)
                        record.vertices += filter.sharedMesh.vertexCount;
                }
                cameraData.renderPostProcessing = false;
                camera.cullingMask = 1 << probeLayer;
                camera.backgroundColor = Color.black;
                camera.targetTexture = buffer;
                camera.Render();
                Read(buffer, image);
                long fragments = 0;
                foreach (Color pixel in image.GetPixels())
                {
                    int layers = Mathf.RoundToInt(pixel.r);
                    if (layers == 0)
                        continue;
                    record.coveredPixels++;
                    fragments += layers;
                    record.peakLayers = Mathf.Max(layers, record.peakLayers);
                }
                if (record.coveredPixels == 0)
                    throw new InvalidDataException("No effect coverage for " + name);
                record.meanLayersOnCoveredPixels = (double)fragments / record.coveredPixels;
                metrics.overdraw.Add(record);
            }
            finally
            {
                for (int index = 0; index < effects.Length; index++)
                {
                    effects[index].gameObject.layer = originalLayers[index];
                    effects[index].SetPropertyBlock(blocks[index].isEmpty ? null : blocks[index]);
                }
                camera.targetTexture = target;
                cameraData.renderPostProcessing = postProcessing;
                camera.cullingMask = mask;
                camera.backgroundColor = background;
                UnityEngine.Object.DestroyImmediate(image);
                RenderTexture.ReleaseTemporary(buffer);
            }
        }

        public void MeasurePerformance()
        {
            // Warm shader variants and temporary buffers before measuring. A
            // 120-frame sample spans two seconds at the 60 FPS design target.
            for (int frame = 0; frame < 12; frame++)
                camera.Render();
            Read(target, pixels);
            metrics.timedFrames = 120;
            var timer = Stopwatch.StartNew();
            for (int frame = 0; frame < metrics.timedFrames; frame++)
                camera.Render();
            Read(target, pixels);
            timer.Stop();
            metrics.meanFrameMilliseconds = timer.Elapsed.TotalMilliseconds / metrics.timedFrames;
            metrics.framesPerSecond = metrics.timedFrames / timer.Elapsed.TotalSeconds;

            var command = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "nvidia-smi.exe"),
                "--query-gpu=name,memory.used,memory.total --format=csv,noheader,nounits")
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true
            };
            using (Process process = Process.Start(command))
            {
                // The local query normally completes immediately. Allow ten seconds
                // for driver startup and bound a stalled telemetry request.
                if (!process.WaitForExit(10000))
                {
                    process.Kill();
                    throw new TimeoutException("GPU memory query timed out.");
                }
                if (process.ExitCode != 0)
                    throw new InvalidOperationException("GPU memory query failed.");
                string row = process.StandardOutput.ReadToEnd().Split('\n').Single(line => line.Contains("RTX 3050"));
                string[] fields = row.Split(',');
                metrics.dedicatedUsedMiB = int.Parse(fields[1]);
                metrics.dedicatedTotalMiB = int.Parse(fields[2]);
            }
            Write("vfx_performance.json", metrics);
            // Reserve 512 MiB for the desktop, drivers and transient render targets.
            if (!metrics.device.Contains("RTX 3050") || metrics.dedicatedTotalMiB != 4096
                || metrics.dedicatedUsedMiB <= 0 || metrics.dedicatedUsedMiB >= 3584)
                throw new InvalidDataException("Unverified target hardware or insufficient dedicated memory headroom.");
        }

        public void Dispose()
        {
            camera.targetTexture = null;
            UnityEngine.Object.DestroyImmediate(pixels);
            RenderTexture.ReleaseTemporary(target);
        }
    }
}
#endif
