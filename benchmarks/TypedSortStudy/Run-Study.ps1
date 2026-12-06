param([ValidateSet('all', 'small', 'large')][string]$Batch = 'all')

$ErrorActionPreference = 'Stop'
$out = (New-Item -ItemType Directory -Force (Join-Path $PSScriptRoot '../../artifacts/typed-sort-study')).FullName
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_CLI_USE_MSBUILD_SERVER = '0'
$env:MSBUILDDISABLENODEREUSE = '1'

function Assert-Success($step) {
    if ($LASTEXITCODE -ne 0) { throw "$step failed with exit code $LASTEXITCODE" }
}

Push-Location $PSScriptRoot
try {
    & ./Wpf/Prepare-Wpf.ps1
    dotnet build Wpf -c Release --nologo
    Assert-Success 'WPF build'
    dotnet build Micro -c Release --nologo
    Assert-Success 'BenchmarkDotNet build'
    $wpf = (Resolve-Path ./Wpf/bin/Release/net10.0-windows/Wpf.dll).Path
    $micro = (Resolve-Path ./Micro/bin/Release/net10.0/Micro.dll).Path
    foreach ($runtime in 10,11) {
        $env:DOTNET_ROLL_FORWARD = if ($runtime -eq 10) { 'LatestPatch' } else { 'LatestMajor' }
        dotnet $micro --verify *> (Join-Path $out "verify-$runtime.log")
        Assert-Success "Core verification on .NET $runtime"
        $env:DOTNET_JitDisasm = '*PickPivotAndPartition*'
        $env:DOTNET_ReadyToRun = '0'
        $env:DOTNET_TieredCompilation = '0'
        dotnet $micro --jit-probe *> (Join-Path $out "jit-$runtime.txt")
        Assert-Success "Disassembly on .NET $runtime"
        Remove-Item Env:DOTNET_JitDisasm,Env:DOTNET_ReadyToRun,Env:DOTNET_TieredCompilation
    }

    foreach ($size in @('small', 'large') | Where-Object { $Batch -eq 'all' -or $_ -eq $Batch }) {
        $order = if ($size -eq 'small') { 10,11 } else { 11,10 }
        foreach ($runtime in $order) {
            $env:DOTNET_ROLL_FORWARD = if ($runtime -eq 10) { 'LatestPatch' } else { 'LatestMajor' }
            $mode = if ($runtime -eq $order[0]) { 'current' } else { 'candidate' }
            Write-Output "WPF .NET $runtime ($size)"
            dotnet $wpf $size (Join-Path $out "wpf-$runtime-$size.jsonl") $mode *> (Join-Path $out "wpf-$runtime-$size.log")
            Assert-Success "WPF .NET $runtime ($size)"
        }
        Remove-Item Env:DOTNET_ROLL_FORWARD
        Push-Location Micro
        try {
            foreach ($runtime in @($order[1], $order[0])) {
                $env:TYPED_SORT_RUNTIME = "$runtime"
                $env:TYPED_SORT_BATCH = $size
                Write-Output "BDN .NET $runtime ($size)"
                dotnet $micro --filter '*' *> (Join-Path $out "bdn-$runtime-$size.log")
                Assert-Success "BDN .NET $runtime ($size)"
            }
        } finally { Pop-Location }
    }
} finally {
    Remove-Item Env:DOTNET_ROLL_FORWARD,Env:TYPED_SORT_RUNTIME,Env:TYPED_SORT_BATCH -ErrorAction SilentlyContinue
    Pop-Location
}
