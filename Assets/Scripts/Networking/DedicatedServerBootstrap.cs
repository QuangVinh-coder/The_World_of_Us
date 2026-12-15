using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using GameProject3D.Domain.Networking;
using UnityEngine;
using UnityEngine.Rendering;
using Debug = UnityEngine.Debug;

namespace GameProject3D.Networking
{
    public sealed class DedicatedServerBootstrap : MonoBehaviour
    {
        public static Func<INetworkTransportAdapter> FishNetFactory;
        public static Func<INetworkTransportAdapter> FusionFactory;
        private const int TargetTickRateHz = AuthoritativeSessionSimulator.TargetTickRateHz;
        // Allow cold starts for up to 50 independent local processes. Bound failed joins
        // so a missing peer never leaves a server running indefinitely.
        private const int StartupSeconds = 120;
        // Allow delayed reliable acknowledgements to drain after the final tick.
        private const int DrainSeconds = 15;
        private readonly Stopwatch clock = Stopwatch.StartNew();
        private readonly List<double> durations = new List<double>();
        private readonly List<HeadlessLoadBotRunner> bots = new List<HeadlessLoadBotRunner>();
        private readonly BakeoffReport report = new BakeoffReport();
        private INetworkTransportAdapter transport;
        private ServerWorkload workload;
        private string reportPath;
        private bool running;
        private bool finished;
        private double measurementStart;
        private double nextTick;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Initialize() => Launch();

        [Conditional("UNITY_SERVER")]
        private static void Launch()
        {
            // Leave every other project build alone unless explicitly invoked as a bake-off.
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "-stack") < 0)
                return;
            var root = new GameObject("Netcode Bakeoff");
            DontDestroyOnLoad(root);
            root.AddComponent<DedicatedServerBootstrap>();
        }

        private static string Argument(string name, string fallback = null)
        {
            string[] arguments = Environment.GetCommandLineArgs();
            int index = Array.IndexOf(arguments, name);
            if (index >= 0 && index + 1 < arguments.Length)
                return arguments[index + 1];
            return fallback ?? throw new ArgumentException("ERR_MISSING_ARGUMENT " + name);
        }

        private async void Start()
        {
            try
            {
                CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
                CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
                reportPath = Argument("-reportPath");
                report.stack = Argument("-stack");
                report.role = Argument("-role", "server");
                report.botCount = int.Parse(Argument("-botCount"));
                report.durationSeconds = int.Parse(Argument("-durationSeconds"));
                ushort port = ushort.Parse(Argument("-port"));
                // These are the three approved load levels. Cap runs at ten minutes
                // to bound samples in memory and prevent orphaned load generators.
                if (port == 0 || (report.role != "server" && report.role != "bot") ||
                    (report.botCount != 10 && report.botCount != 25 && report.botCount != 50) ||
                    report.durationSeconds < 1 || report.durationSeconds > 600)
                    throw new ArgumentException("ERR_INVALID_ARGUMENT");
                report.graphicsDevice = SystemInfo.graphicsDeviceType.ToString();
                // The Null renderer reports a synthetic device capacity on Windows.
                // Only the OS process counters can measure actual dedicated memory usage.
                report.reportedDeviceCapacityMiB = SystemInfo.graphicsMemorySize;
                if (!Application.isBatchMode || Array.IndexOf(Environment.GetCommandLineArgs(), "-nographics") < 0 ||
                    SystemInfo.graphicsDeviceType != GraphicsDeviceType.Null)
                    throw new InvalidOperationException("ERR_GRAPHICS_ACTIVE");

                // Poll twice per simulation interval to limit scheduling jitter without busy waiting.
                Application.targetFrameRate = TargetTickRateHz * 2;
                int target = report.durationSeconds * TargetTickRateHz;
                if (report.stack == "loopback" && report.role == "server")
                {
                    workload = new ServerWorkload(report.botCount, target, (peer, data) => bots[peer].Receive(data));
                    for (int index = 0; index < report.botCount; index++)
                    {
                        int peer = index;
                        bots.Add(new HeadlessLoadBotRunner(data => workload.Receive(peer, data), target));
                        bots[peer].Connect();
                    }
                }
                else
                {
                    transport = CreateTransport(report.stack);
                    if (report.role == "server")
                        workload = new ServerWorkload(report.botCount, target, transport.Send);
                    else
                        bots.Add(new HeadlessLoadBotRunner(data => transport.Send(0, data), target));
                    transport.Received += Receive;
                    transport.Disconnected += OnDisconnect;
                    await transport.StartAsync(workload != null, port, report.botCount,
                        Argument("-session", "Bakeoff" + port));
                    if (finished)
                        return;
                    if (workload == null)
                        bots[0].Connect();
                }
                File.WriteAllText(reportPath + ".ready", report.role);
                running = true;
            }
            catch (Exception error)
            {
                Fail(error);
            }
        }

        private static INetworkTransportAdapter CreateTransport(string stack)
        {
            if (stack == "fishnet")
                return FishNetFactory?.Invoke() ?? throw new InvalidOperationException("ERR_FISHNET_SDK_MISSING");
            if (stack != "fusion")
                throw new ArgumentException("ERR_INVALID_STACK");
            if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("PHOTON_FUSION_APP_ID")))
                throw new InvalidOperationException("ERR_PHOTON_APP_ID_MISSING");
            return FusionFactory?.Invoke() ?? throw new InvalidOperationException("ERR_FUSION_SDK_MISSING");
        }

        private void Receive(int peer, byte[] payload)
        {
            try
            {
                if (workload != null)
                    workload.Receive(peer, payload);
                else
                    bots[0].Receive(payload);
            }
            catch (Exception error)
            {
                Fail(error);
            }
        }

        private void OnDisconnect(DisconnectNotice notice)
        {
            if (finished)
                return;
            if (workload == null && bots[0].Complete)
                Finish("COMPLETED");
            else if (workload != null && workload.Confirmed == report.botCount)
                Finish("COMPLETED");
            else
                Finish(notice.Reason);
        }

        private void Update()
        {
            if (finished)
                return;
            try
            {
                double now = clock.Elapsed.TotalSeconds;
                if (!running || (workload != null && !workload.Ready))
                {
                    if (now > StartupSeconds)
                        Finish("ERR_JOIN_TIMEOUT");
                    return;
                }
                if (measurementStart == 0)
                    measurementStart = nextTick = now;
                if (workload != null && workload.Confirmed == report.botCount)
                {
                    Finish("COMPLETED");
                    return;
                }
                double deadline = measurementStart + report.durationSeconds + DrainSeconds;
                // The first connected client can wait for the entire join window.
                if (now > deadline + (workload == null ? StartupSeconds : 0))
                {
                    Finish("ERR_RUN_TIMEOUT");
                    return;
                }
                if (now < nextTick)
                    return;
                nextTick += 1d / TargetTickRateHz;
                long start = Stopwatch.GetTimestamp();
                foreach (HeadlessLoadBotRunner bot in bots)
                    bot.Tick();
                workload?.Tick();
                if (workload != null)
                    durations.Add((Stopwatch.GetTimestamp() - start) * 1000d / Stopwatch.Frequency);
                // Loopback acknowledges synchronously. Avoid an extra idle sample.
                if (workload != null && workload.Confirmed == report.botCount)
                    Finish("COMPLETED");
            }
            catch (Exception error)
            {
                Fail(error);
            }
        }

        private void Fail(Exception error)
        {
            // SDK exception text can contain connection settings. Persist only our own
            // error identifiers and exception types, never a provider message or token.
            string code = error.Message.StartsWith("ERR_", StringComparison.Ordinal) &&
                System.Text.RegularExpressions.Regex.IsMatch(error.Message, "^ERR_[A-Z_]+$")
                ? error.Message : "ERR_" + error.GetType().Name;
            Debug.LogError(code + " " + error.StackTrace);
            Finish(code);
        }

        private void Finish(string status)
        {
            if (finished)
                return;
            finished = true;
            try
            {
                report.status = status;
                report.Record(workload, durations, clock.Elapsed.TotalSeconds - measurementStart);
                if (workload == null && bots.Count == 1)
                    report.verifiedSnapshots = bots[0].VerifiedSnapshots;
                if (!string.IsNullOrEmpty(reportPath))
                    File.WriteAllText(reportPath, JsonUtility.ToJson(report, true));
                Debug.Log("Bakeoff result " + status);
                transport?.Dispose();
            }
            finally
            {
                Application.Quit(status == "COMPLETED" ? 0 : 1);
            }
        }
    }
}
