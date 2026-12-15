using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using GameProject3D.Domain.Networking;
using NUnit.Framework.Api;
using NUnit.Framework.Internal;

public static class OfflineDomainTests
{
    public static int Main(string[] arguments)
    {
        // Execute NUnit's own case discovery so parameterized boundaries cannot be skipped.
        var runner = new NUnitTestAssemblyRunner(new DefaultTestAssemblyBuilder());
        runner.Load(Assembly.GetExecutingAssembly(), new Dictionary<string, object>());
        var result = runner.Run(TestListener.NULL, TestFilter.Empty);
        string output = arguments[0];
        File.WriteAllText(Path.Combine(output, "offline_nunit.xml"), result.ToXml(true).OuterXml);
        Console.WriteLine("NUnit passed {0} of {1}", result.PassCount, runner.LoadedTest.TestCaseCount);
        if (result.PassCount == 0 || result.PassCount != runner.LoadedTest.TestCaseCount)
            return 1;

        // Record the scheduler's actual event, independently checking the number of callbacks.
        // This fixture exercises the cap without assuming a production cost per timer.
        int limit = RegionSimulationScheduler.MaxCatchUpTicksPerArrival;
        using (var log = File.CreateText(Path.Combine(output, "region_wakes.jsonl")))
        {
            foreach (int elapsed in new[] { 0, 1, limit - 1, limit, limit + 1, 50 * limit })
            {
                int callbacks = 0;
                var region = new RegionSimulationScheduler();
                region.Woke += report =>
                {
                    if (report.TicksExecuted != callbacks)
                        throw new InvalidOperationException("ERR_REPLAY_COUNT");
                    log.WriteLine(string.Format(CultureInfo.InvariantCulture,
                        "{{\"elapsedSeconds\":{0:R},\"ticksExecuted\":{1},\"wasClamped\":{2}}}",
                        report.ElapsedSeconds, report.TicksExecuted, report.WasClamped ? "true" : "false"));
                };
                region.SetPopulation(1, elapsed, tick => callbacks++);
            }
        }
        return 0;
    }
}
