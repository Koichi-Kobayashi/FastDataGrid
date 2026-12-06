param([switch]$AllowPartial)

$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$root = Join-Path $repo 'artifacts/typed-sort-study'
$culture = [Globalization.CultureInfo]::InvariantCulture
$cases = '10 Current','11 Current','10 Candidate','11 Candidate'

function Parse-Measure([string]$measurement) {
    if (!$measurement -or $measurement -in '-', 'NA') { return $null }
    $number, $unit = $measurement.Replace(',', '') -split '\s+'
    $value = [double]::Parse($number, $culture)
    switch ($unit) {
        'ns' { $value / 1e6 }
        { $_ -in 'us', 'μs', 'µs' } { $value / 1e3 }
        'ms' { $value }
        's' { $value * 1e3 }
        'B' { $value }
        'KB' { $value * 1KB }
        'MB' { $value * 1MB }
        'GB' { $value * 1GB }
        default { $value }
    }
}

function Median($values) {
    $sorted = @($values | Sort-Object)
    if (!$sorted.Count) { return $null }
    $middle = [int][math]::Floor($sorted.Count / 2)
    if ($sorted.Count % 2) { return $sorted[$middle] }
    return ($sorted[$middle] + $sorted[$middle - 1]) / 2.0
}

function Percentile($values, $p) {
    $sorted = @($values | Sort-Object)
    if ($sorted.Count) { $sorted[[math]::Ceiling($sorted.Count * $p) - 1] }
}

$micro = @(foreach ($csv in Get-ChildItem $root -Recurse -Filter 'StudyBenchmarks-report.csv') {
    foreach ($item in Import-Csv $csv.FullName) {
        if (!$item.Mean -or $item.Mean -eq 'NA') { continue }
        [pscustomobject]@{
            Runtime = [int]($item.Job -replace '\D', ''); Mode = $item.Method; Kind = $item.Kind; Count = [int]$item.Count
            MeanMs = Parse-Measure $item.Mean; ErrorMs = Parse-Measure $item.Error
            StdDevMs = Parse-Measure $item.StdDev; Bytes = Parse-Measure $item.Allocated
            Gen0 = [double](Parse-Measure $item.Gen0); Gen1 = [double](Parse-Measure $item.Gen1)
            Gen2 = [double](Parse-Measure $item.Gen2)
        }
    }
})

$wpf = @(foreach ($jsonl in Get-ChildItem $root -Filter 'wpf-*-*.jsonl') {
    foreach ($line in Get-Content $jsonl.FullName) {
        $item = $line | ConvertFrom-Json
        $warm = $item.Trials | Where-Object Iteration -ge $item.Warmups
        foreach ($candidate in $false, $true) {
            foreach ($reverse in $false, $true) {
                $trials = @($warm | Where-Object { $_.Candidate -eq $candidate -and $_.Reverse -eq $reverse })
                if ($trials.Count -ne $item.Repeats) { throw "Incomplete WPF case: $($jsonl.Name), $($item.Kind)" }
                $gaps = @($trials | ForEach-Object { $_.TimerGaps })
                [pscustomobject]@{
                    Runtime = [int]($item.Runtime.Split(' ')[1].Split('.')[0])
                    Mode = if ($candidate) { 'Candidate' } else { 'Current' }
                    Phase = if ($reverse) { 'Toggle' } else { 'Fresh' }
                    Kind = $item.Kind; Count = $item.Count; Trials = $trials.Count
                    KeyMs = Median $trials.KeyMs; OrderMs = Median $trials.OrderMs
                    PublishMs = Median $trials.PublishMs; RenderMs = Median $trials.RenderMs
                    RenderP95 = Percentile $trials.RenderMs 0.95
                    InputGapP95 = Percentile $gaps 0.95; InputSamples = $gaps.Count
                    Bytes = Median $trials.Bytes; UiBytes = Median $trials.UiBytes
                    Gen0 = ($trials.Gen0 | Measure-Object -Sum).Sum
                    Gen1 = ($trials.Gen1 | Measure-Object -Sum).Sum
                    Gen2 = ($trials.Gen2 | Measure-Object -Sum).Sum
                }
            }
        }
    }
})

if (!$AllowPartial -and ($micro.Count -ne 112 -or $wpf.Count -ne 224)) {
    throw "Expected 112 BDN and 224 WPF cells, got $($micro.Count) and $($wpf.Count)."
}

$micro | Sort-Object Count,Kind,Runtime,Mode | Export-Csv (Join-Path $root 'micro-summary.csv') -NoTypeInformation
$wpf | Sort-Object Phase,Count,Kind,Runtime,Mode | Export-Csv (Join-Path $root 'wpf-summary.csv') -NoTypeInformation

function Format-Micro($metric) {
    if (!$metric) { return '未取得' }
    '{0:F3} ± {1:F3} / {2:F1} / {3:F1},{4:F1},{5:F1}' -f
        $metric.MeanMs, $metric.ErrorMs, ($metric.Bytes / 1KB), $metric.Gen0, $metric.Gen1, $metric.Gen2
}

function Format-Wpf($metric) {
    if (!$metric) { return '未取得' }
    $gap = if ($metric.InputSamples) { '{0:F1}' -f $metric.InputGapP95 } else { '—' }
    '{0:F1} / {1:F1} / {2:F1} / {3:F1} / {4} / {5:F1} / {6},{7},{8}' -f
        $metric.KeyMs, $metric.OrderMs, $metric.PublishMs, $metric.RenderMs, $gap,
        ($metric.Bytes / 1KB), $metric.Gen0, $metric.Gen1, $metric.Gen2
}

function Metric-Table($source, $formatter) {
    '| 行数 | キー | .NET 10 現行 | .NET 11 現行 | .NET 10 PoC | .NET 11 PoC |'
    '|---:|---|---:|---:|---:|---:|'
    foreach ($count in 1000, 10000, 100000, 1000000) {
        foreach ($kind in 'Int', 'Long', 'Double', 'Decimal', 'DateTime', 'String', 'NullableInt') {
            $data = @($source | Where-Object { $_.Count -eq $count -and $_.Kind -eq $kind })
            $values = foreach ($case in $cases) {
                &$formatter ($data | Where-Object { "$($_.Runtime) $($_.Mode)" -eq $case } | Select-Object -First 1)
            }
            "| $count | $kind | $($values -join ' | ') |"
        }
    }
}

$result = @(
    '# 型付きソート追加検証の全計測表'
    ''
    '検証条件と読み方は[本報告書](typed-sort-validation.md)を参照。String の PoC 欄は現行経路を使う対照。'
    ''
    '## BenchmarkDotNet'
    ''
    '各セルは平均 ± 99.9%信頼区間の半幅（ms）／割り当て（KiB/操作）／Gen0,Gen1,Gen2（1,000操作あたり）。'
    ''
    Metric-Table $micro { param($m) Format-Micro $m }
    ''
    foreach ($phase in 'Fresh', 'Toggle') {
        if ($phase -eq 'Fresh') { '## WPF 初回昇順' } else { '## WPF 降順切り替え' }
        ''
        '各セルはキー取得／順序計算／公開／描画反映（いずれも中央値 ms）／入力タイマー間隔 p95（ms、— は発火なし）／割り当て（中央値 KiB）／Gen0,Gen1,Gen2（8試行の合計）。'
        ''
        Metric-Table @($wpf | Where-Object Phase -eq $phase) { param($m) Format-Wpf $m }
        ''
    }
)
($result -join [Environment]::NewLine).TrimEnd() |
    Set-Content (Join-Path $repo 'docs/typed-sort-validation-results.md') -Encoding utf8
Write-Output "BDN $($micro.Count) cells, WPF $($wpf.Count) cells"
