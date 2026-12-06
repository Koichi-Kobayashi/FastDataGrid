using BenchmarkDotNet.Configs;
using BenchmarkDotNet.Environments;
using BenchmarkDotNet.Jobs;
using BenchmarkDotNet.Running;
using FastDataGrid;
using Perfolizer.Horology;
using System.ComponentModel;

if (args is ["--verify"])
{
    await Verification.Run();
    return;
}
if (args is ["--jit-probe"])
{
    var rows = StudyData.Create(10_000, static (i, key) => key);
    var fixture = new Fixture<int>(rows);
    Console.WriteLine($"{fixture.Sort(false).SourceAt(0)} / {fixture.Sort(true).SourceAt(0)}");
    return;
}

var runtime = Environment.GetEnvironmentVariable("TYPED_SORT_RUNTIME") ?? "10";
var batch = Environment.GetEnvironmentVariable("TYPED_SORT_BATCH") ?? "all";
var job = Job.Default.WithRuntime(CoreRuntime.Core10_0).WithId($"NET{runtime}")
    .WithEnvironmentVariable("DOTNET_ROLL_FORWARD", runtime == "11" ? "LatestMajor" : "LatestPatch")
    .WithEnvironmentVariable("TYPED_SORT_BATCH", batch)
    .WithWarmupCount(5).WithIterationCount(10).WithIterationTime(TimeInterval.FromMilliseconds(100));
var config = ManualConfig.Create(DefaultConfig.Instance)
    .WithArtifactsPath(Path.GetFullPath($"../../../artifacts/typed-sort-study/bdn-{runtime}-{batch}"))
    .AddJob(job);
var summaries = BenchmarkSwitcher.FromAssembly(typeof(StudyBenchmarks).Assembly).Run(args, config);
if (!summaries.Any() || summaries.Any(summary => summary.Reports.Any(report => !report.Success)))
    Environment.ExitCode = 1;
