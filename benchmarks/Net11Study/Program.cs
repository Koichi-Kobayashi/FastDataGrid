using BenchmarkDotNet.Configs;
using BenchmarkDotNet.Environments;
using BenchmarkDotNet.Jobs;
using BenchmarkDotNet.Running;

if (args is ["--jit-probe"])
{
    var access = new AccessBenchmarks();
    Console.WriteLine((access.SnapshotBoxed(), access.SnapshotTypedDelegate(), access.SnapshotDirect(),
        access.AdjacentOffsets(), access.NullableFormat(), access.NullableEscapes()));
    var sort = new ComparerBenchmarks();
    Console.WriteLine((sort.InterfaceComparer(), sort.StructComparer()));
    return;
}

var artifacts = Path.GetFullPath("../../artifacts/net11-study/bdn");
var config = ManualConfig.Create(DefaultConfig.Instance)
    .WithArtifactsPath(artifacts)
    .AddJob(Job.ShortRun.WithRuntime(CoreRuntime.Core10_0)
        .WithEnvironmentVariable("DOTNET_ROLL_FORWARD", "LatestPatch").WithId("NET10"))
    .AddJob(Job.ShortRun.WithRuntime(CoreRuntime.Core10_0)
        .WithEnvironmentVariable("DOTNET_ROLL_FORWARD", "LatestMajor").WithId("NET11"));
BenchmarkSwitcher.FromAssembly(typeof(AccessBenchmarks).Assembly).Run(args, config);
