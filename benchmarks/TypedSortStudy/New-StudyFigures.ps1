$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$raw = Join-Path $repo 'artifacts/typed-sort-study'
$out = (New-Item -ItemType Directory -Force (Join-Path $repo 'docs/assets/typed-sort')).FullName
$colors = '#576b87', '#244469', '#be6a24', '#087e73'
$labels = '.NET 10 現行', '.NET 11 現行', '.NET 10 型付き', '.NET 11 型付き'
$cases = '10 Current', '11 Current', '10 Candidate', '11 Candidate'
$magick = (Get-Command magick -ErrorAction Stop).Source

function Xml([string]$value) { [Security.SecurityElement]::Escape($value) }

function Write-Figure($name, $title, $subtitle, $content, [int]$height = 530) {
    $title = Xml $title
    $subtitle = Xml $subtitle
    $file = Join-Path $out "$name.svg"
    @"
<svg xmlns="http://www.w3.org/2000/svg" xml:lang="ja" width="1200" height="$height" viewBox="0 0 1200 $height" role="img" aria-label="$title">
  <title>$title</title>
  <desc>$subtitle</desc>
  <rect width="1200" height="$height" fill="#f5f7fa"/>
  <g font-family="Meiryo, 'Noto Sans JP', sans-serif" fill="#182d44">
    <text x="48" y="60" font-size="37" font-weight="bold">$title</text>
    <text x="49" y="94" font-size="19" fill="#48617a">$subtitle</text>
    $content
  </g>
</svg>
"@ | Set-Content $file -Encoding utf8
    & $magick -background white -density 144 $file (Join-Path $out "$name.png")
    if ($LASTEXITCODE -ne 0) { throw "PNG export failed for $name" }
}

Write-Figure '01-array-layout' 'ソートキー配列のメモリ構造' '理論値 ｜ x64、非 null の int キー100万件、キー格納領域のみ' @'
  <rect x="48" y="127" width="532" height="340" rx="16" fill="white"/>
  <rect x="620" y="127" width="532" height="340" rx="16" fill="white"/>
  <text x="76" y="173" font-size="25" font-weight="bold">object?[]</text>
  <text x="648" y="173" font-size="25" font-weight="bold">int[]</text>
  <text x="76" y="203" font-size="17">配列には参照を格納</text>
  <text x="648" y="203" font-size="17">配列に値を直接格納</text>
  <rect x="76" y="224" width="468" height="54" rx="6" fill="#dee7f2"/>
  <rect x="648" y="224" width="468" height="54" rx="6" fill="#d7f0eb"/>
  <path d="M193 224v54 M310 224v54 M427 224v54 M765 224v54 M882 224v54 M999 224v54" stroke="#fff" stroke-width="2"/>
  <text x="134" y="258" font-size="17" text-anchor="middle">参照 8 B</text><text x="251" y="258" font-size="17" text-anchor="middle">参照 8 B</text><text x="368" y="258" font-size="17" text-anchor="middle">参照 8 B</text><text x="468" y="258" font-size="17">…</text>
  <text x="706" y="258" font-size="17" text-anchor="middle">整数 4 B</text><text x="823" y="258" font-size="17" text-anchor="middle">整数 4 B</text><text x="940" y="258" font-size="17" text-anchor="middle">整数 4 B</text><text x="1048" y="258" font-size="17">…</text>
  <path d="M134 278v47 M251 278v47 M368 278v47" stroke="#576b87" stroke-width="2"/>
  <path d="M129 320l5 7 5-7 M246 320l5 7 5-7 M363 320l5 7 5-7" fill="none" stroke="#576b87" stroke-width="2"/>
  <rect x="82" y="330" width="104" height="44" rx="7" fill="#f8e5d4"/><rect x="199" y="330" width="104" height="44" rx="7" fill="#f8e5d4"/><rect x="316" y="330" width="104" height="44" rx="7" fill="#f8e5d4"/>
  <text x="134" y="358" font-size="16" text-anchor="middle">ボックス 24 B</text><text x="251" y="358" font-size="16" text-anchor="middle">ボックス 24 B</text><text x="368" y="358" font-size="16" text-anchor="middle">ボックス 24 B</text>
  <text x="76" y="428" font-size="27" font-weight="bold">約 30.52 MiB</text>
  <text x="648" y="428" font-size="27" font-weight="bold" fill="#087e73">約 3.81 MiB</text>
  <text x="49" y="504" font-size="16" fill="#48617a">配列ヘッダーとソート用インデックスを除く。ボックスの容量にはオブジェクトの管理領域とアラインメントを含む。</text>
'@

Write-Figure '02-boxing' 'どこでボックス化が起こるか' '仕組み ｜ int 型のソートキー1件' @'
  <rect x="48" y="128" width="1104" height="156" rx="16" fill="white"/>
  <rect x="48" y="311" width="1104" height="156" rx="16" fill="white"/>
  <text x="76" y="167" font-size="23" font-weight="bold">現行の経路</text>
  <text x="76" y="350" font-size="23" font-weight="bold">型付きの経路</text>
  <rect x="76" y="187" width="282" height="65" rx="9" fill="#dee7f2"/><rect x="459" y="187" width="282" height="65" rx="9" fill="#f8e5d4"/><rect x="842" y="187" width="282" height="65" rx="9" fill="#dee7f2"/>
  <rect x="76" y="370" width="282" height="65" rx="9" fill="#d7f0eb"/><rect x="459" y="370" width="282" height="65" rx="9" fill="#d7f0eb"/><rect x="842" y="370" width="282" height="65" rx="9" fill="#d7f0eb"/>
  <g font-size="19" text-anchor="middle">
    <text x="217" y="227">getter が整数を返す</text><text x="600" y="227">整数を object にボックス化</text><text x="983" y="227">配列に参照を格納</text>
    <text x="217" y="410">getter が整数を返す</text><text x="600" y="410">整数の値をコピー</text><text x="983" y="410">配列に値を直接格納</text>
  </g>
  <path d="M371 220h73 m-8-6 8 6-8 6 M754 220h73 m-8-6 8 6-8 6 M371 402h73 m-8-6 8 6-8 6 M754 402h73 m-8-6 8 6-8 6" fill="none" stroke="#576b87" stroke-width="2"/>
  <text x="49" y="504" font-size="16" fill="#48617a">キー配列が参照を保持するため、ボックスは getter の終了後も残り、GC の管理対象になる。</text>
'@

Write-Figure '03-comparer-dispatch' 'Span.Sort の比較器呼び出し' '仕組み ｜ 同じ net10.0 向け IL を .NET 10 と .NET 11 で実行' @'
  <rect x="48" y="128" width="1104" height="156" rx="16" fill="white"/>
  <rect x="48" y="311" width="1104" height="156" rx="16" fill="white"/>
  <text x="76" y="167" font-size="23" font-weight="bold">.NET 10</text>
  <text x="76" y="350" font-size="23" font-weight="bold">.NET 11</text>
  <rect x="76" y="187" width="282" height="65" rx="9" fill="#dee7f2"/><rect x="459" y="187" width="282" height="65" rx="9" fill="#f8e5d4"/><rect x="842" y="187" width="282" height="65" rx="9" fill="#dee7f2"/>
  <rect x="76" y="370" width="282" height="65" rx="9" fill="#d7f0eb"/><rect x="459" y="370" width="282" height="65" rx="9" fill="#d7f0eb"/><rect x="842" y="370" width="282" height="65" rx="9" fill="#d7f0eb"/>
  <g font-size="18" text-anchor="middle">
    <text x="217" y="217">Span.Sort に</text><text x="217" y="241">構造体比較器を渡す</text>
    <text x="600" y="217">IComparer&lt;int&gt; として</text><text x="600" y="241">ボックス化</text>
    <text x="983" y="217">Comparison&lt;int&gt;.Invoke で</text><text x="983" y="241">間接呼び出し</text>
    <text x="217" y="400">Span.Sort に</text><text x="217" y="424">構造体比較器を渡す</text>
    <text x="600" y="400">比較器の型ごとに</text><text x="600" y="424">ソート処理を特殊化</text>
    <text x="983" y="400">JIT がキー比較を</text><text x="983" y="424">インライン化できる</text>
  </g>
  <path d="M371 220h73 m-8-6 8 6-8 6 M754 220h73 m-8-6 8 6-8 6 M371 402h73 m-8-6 8 6-8 6 M754 402h73 m-8-6 8 6-8 6" fill="none" stroke="#576b87" stroke-width="2"/>
  <text x="49" y="504" font-size="16" fill="#48617a">実装変更は dotnet/runtime #116109。ループ内にはキャンセル確認の分岐が残る場合がある。</text>
'@

function Measured-Chart($name, $title, $subtitle, $panels, $format, $footer) {
    $body = for ($p = 0; $p -lt $panels.Count; $p++) {
        $panel = $panels[$p]
        $x = 48 + (($p % 2) * 572)
        $y = 135 + ([math]::Floor($p / 2) * 220)
        $max = ($panel.Values | Measure-Object -Maximum).Maximum
        "<rect x='$x' y='$y' width='532' height='195' rx='14' fill='white'/>"
        "<text x='$($x + 22)' y='$($y + 35)' font-size='22' font-weight='bold'>$(Xml $panel.Name)</text>"
        for ($i = 0; $i -lt 4; $i++) {
            $value = $panel.Values[$i]
            $barY = $y + 55 + $i * 30
            $width = if ($max -gt 0) { [math]::Round(258 * $value / $max, 1) } else { 0 }
            $label = $format -f $value
            "<text x='$($x + 22)' y='$($barY + 14)' font-size='15'>$(Xml $labels[$i])</text>"
            "<rect x='$($x + 171)' y='$barY' width='$width' height='20' rx='4' fill='$($colors[$i])'/>"
            "<text x='$($x + 181 + $width)' y='$($barY + 15)' font-size='16' font-weight='bold'>$(Xml $label)</text>"
        }
    }
    $height = 160 + (220 * [math]::Ceiling($panels.Count / 2))
    $body += "<text x='49' y='$($height - 19)' font-size='16' fill='#48617a'>$(Xml $footer)</text>"
    Write-Figure $name $title $subtitle ($body -join "`n") $height
}

if (!(Test-Path (Join-Path $raw 'micro-summary.csv')) -or !(Test-Path (Join-Path $raw 'wpf-summary.csv'))) {
    throw 'Run Summarize-Study.ps1 before generating measured charts.'
}

$micro = @(Import-Csv (Join-Path $raw 'micro-summary.csv') | Where-Object Kind -eq 'Int')
$wpf = @(Import-Csv (Join-Path $raw 'wpf-summary.csv') | Where-Object Kind -eq 'Int')

function Get-Point($data, $case, $key) {
    $row = @($data | Where-Object { "$($_.Runtime) $($_.Mode)" -eq $case })
    if ($row.Count -ne 1 -or $null -eq $row[0].$key -or $row[0].$key -eq '') {
        throw "Missing or ambiguous measurement: $case / $key"
    }
    return [double]$row[0].$key
}

$time = foreach ($n in 1000, 10000, 100000, 1000000) {
    $subset = @($micro | Where-Object Count -eq $n)
    @{ Name = '{0:N0} 行' -f $n; Values = @($cases | ForEach-Object { Get-Point $subset $_ 'MeanMs' }) }
}
Measured-Chart '04-sort-speed' '4条件のソート性能比較' '実測 ｜ int キーの初回昇順ソート、BenchmarkDotNet の平均' $time '{0:F2} ms' '図枠ごとに棒の尺度が異なる。キー取得と行インデックス・逆引き配列の作成を含む。'

$alloc = foreach ($n in 1000, 10000, 100000, 1000000) {
    $subset = @($micro | Where-Object Count -eq $n)
    @{ Name = '{0:N0} 行' -f $n; Values = @($cases | ForEach-Object { (Get-Point $subset $_ 'Bytes') / 1KB }) }
}
Measured-Chart '05-allocation' '行数別のマネージド割り当て量' '実測 ｜ int キー、ソート1回あたりの割り当て量（BenchmarkDotNet）' $alloc '{0:N0} KiB' '図枠ごとに棒の尺度が異なる。短命なオブジェクトや作業用バッファの割り当ても含む。'

$screen = foreach ($n in 100000, 1000000) {
    foreach ($phase in 'Fresh','Toggle') {
        $subset = @($wpf | Where-Object { $_.Count -eq $n -and $_.Phase -eq $phase })
        $phaseLabel = if ($phase -eq 'Fresh') { '初回昇順' } else { '降順へ切り替え' }
        @{ Name = '{0:N0} 行 ｜ {1}' -f $n, $phaseLabel; Values = @($cases | ForEach-Object { Get-Point $subset $_ 'RenderMs' }) }
    }
}
Measured-Chart '06-wpf-sort' 'WPFでソート要求から描画反映まで' '実測 ｜ int キー、要求から反映後の Rendering コールバックまで、8試行の中央値' $screen '{0:F1} ms' '図枠ごとに棒の尺度が異なる。初回は元の行順から、降順への切り替えは昇順に整列済みの状態から開始。'
