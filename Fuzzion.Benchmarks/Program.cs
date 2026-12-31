using System;
using System.Linq;
using BenchmarkDotNet.Configs;
using BenchmarkDotNet.Jobs;
using BenchmarkDotNet.Running;

var config = ManualConfig.Create(DefaultConfig.Instance);

// A plain `dotnet run` uses the short job. A --job argument (the regression workflow passes
// --job medium) replaces it instead of adding a second, noisier set of results.
if (!args.Any(a => a is "--job" or "-j" || a.StartsWith("--job=", StringComparison.Ordinal)))
{
    config = config.AddJob(Job.ShortRun);
}

var summaries = BenchmarkSwitcher.FromAssembly(typeof(Program).Assembly).Run(args, config);

// Exit with an error when a benchmark failed to build or run, so scripts and CI notice
// instead of comparing incomplete results.
var failed = summaries
    .SelectMany(s => s.Reports)
    .Where(r => !r.Success)
    .Select(r => r.BenchmarkCase.DisplayInfo)
    .ToList();
var invalid = summaries.Where(s => s.HasCriticalValidationErrors).ToList();

foreach (var name in failed)
{
    Console.Error.WriteLine($"Benchmark failed: {name}");
}

foreach (var summary in invalid)
{
    Console.Error.WriteLine($"Benchmark validation failed: {summary.Title}");
}

return failed.Count > 0 || invalid.Count > 0 ? 1 : 0;
