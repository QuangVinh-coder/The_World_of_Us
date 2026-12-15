using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using GameProject3D.Domain.Networking;

namespace GameProject3D.Networking
{
    [Serializable]
    internal sealed class BakeoffReport
    {
        public string stack;
        public string role;
        public string status;
        public string graphicsDevice;
        public int reportedDeviceCapacityMiB;
        public int botCount;
        public int durationSeconds;
        public int targetTickRateHz = AuthoritativeSessionSimulator.TargetTickRateHz;
        public int serverTicks;
        public int commands;
        public int confirmedBots;
        public int verifiedSnapshots;
        public double elapsedSeconds;
        public double tickRateHz;
        public double averageTickMilliseconds;
        public double percentile99TickMilliseconds;
        public double workingSetMiB;
        public double applicationBytesPerSecond;
        public double connectSuccessRatio;

        public void Record(ServerWorkload workload, List<double> durations, double elapsed)
        {
            using var process = Process.GetCurrentProcess();
            process.Refresh();
            workingSetMiB = process.WorkingSet64 / (1024d * 1024);
            // Some Mono builds return zero for WorkingSet64. Preserve the unknown
            // state until the external runner samples the process on Windows.
            if (workingSetMiB == 0)
                workingSetMiB = -1;
            if (workload == null)
                return;
            commands = workload.Commands;
            confirmedBots = workload.Confirmed;
            connectSuccessRatio = (double)workload.Connected / botCount;
            if (durations.Count == 0 || elapsed <= 0)
                return;
            elapsedSeconds = elapsed;
            serverTicks = durations.Count;
            tickRateHz = serverTicks / elapsed;
            // Count command and snapshot bytes at the common application boundary.
            // Provider framing and socket retransmissions are outside this counter.
            applicationBytesPerSecond = workload.ApplicationBytes / elapsed;
            durations.Sort();
            averageTickMilliseconds = durations.Average();
            // Nearest-rank p99 exposes slow steps hidden by the mean.
            percentile99TickMilliseconds = durations[(int)Math.Ceiling(serverTicks * 0.99) - 1];
        }
    }
}
