$ErrorActionPreference = 'Stop'
$inputPath = Join-Path $PSScriptRoot '../../../src/FastDataGrid/FastDataGrid.Sorting.cs'
$original = (Get-Content -LiteralPath $inputPath -Raw).Replace("`r`n", "`n")
$start = '            var keys = new object?[count];'
$finish = '            var orderMs = Stopwatch.GetElapsedTime(orderStart).TotalMilliseconds;'
$first = $original.IndexOf($start, [StringComparison]::Ordinal)
$last = $original.IndexOf($finish, [StringComparison]::Ordinal)
if ($first -lt 0 -or $last -le $first) { throw 'The source sort anchors changed.' }
$baseline = $original.Substring($first, $last - $first).TrimEnd("`n")
$baseline = $baseline.Replace('var orderStart =', 'orderStart =').Replace('var order =', 'order =')
$baseline = $baseline.Replace('var snapshotMs =', 'snapshotMs =')
$baseline = ($baseline.Split("`n") | ForEach-Object { if ($_ -ne '') { "    $_" } }) -join "`n"
$prefix = @'
            RowOrder? order;
            long orderStart;
            double snapshotMs;
            IStudySortPlan? trialPlan = null;
            IStudyKeys? trialKeys = null;
            if (count > 0 && StudyPlan is { } plan && plan.CanUse(ItemsSource, column))
            {
                trialPlan = plan;
                var keys = trialKeys = await plan.Snapshot(count, items, token);
                snapshotMs = Stopwatch.GetElapsedTime(snapshotStart).TotalMilliseconds;
                orderStart = Stopwatch.GetTimestamp();
                var previousOrder = useCollationKeys && ReferenceEquals(SortColumn, column) ? rowOrder : null;
                var previousDirection = SortDirection.GetValueOrDefault();
                order = await Task.Run(() => keys.Calculate(previousOrder, previousDirection, direction, token), token);
            }
            else
            {
'@
$result = $original.Substring(0, $first) + $prefix + "`n" + $baseline + "`n            }`n" + $original.Substring($last)
$anchor = '            ApplyRowOrder(order, column, direction);'
if ([regex]::Matches($result, [regex]::Escape($anchor)).Count -ne 1) { throw 'The publish anchor changed.' }
$result = $result.Replace($anchor, $anchor + "`n            trialPlan?.Commit(trialKeys!, order!);")
$output = New-Item (Join-Path $PSScriptRoot 'obj') -ItemType Directory -Force
Set-Content -LiteralPath (Join-Path $output 'StudySorting.g.cs') -Value ("#nullable enable`n" + $result) -Encoding utf8
