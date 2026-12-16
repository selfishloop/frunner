# Spike ölçümlerini karşılaştırır.
# Varsayılan: her spike için tüm CSV'ler birleştirilir (soğuk açılış birden çok çalıştırmadan gelir).
# -LatestOnly ile sadece en son oturum alınır.
param(
    [string]$Dir = (Join-Path $env:LOCALAPPDATA 'Frunner\spikes'),
    [switch]$LatestOnly
)

$inv = [Globalization.CultureInfo]::InvariantCulture
$rows = foreach ($name in 'wpf', 'winui') {
    $files = @(Get-ChildItem $Dir -Filter "$name-*.csv" -ErrorAction SilentlyContinue | Sort-Object LastWriteTime -Descending)
    if ($files.Count -eq 0) { continue }
    if ($LatestOnly) { $files = @($files[0]) }

    $data = $files | ForEach-Object { Import-Csv $_.FullName }
    foreach ($g in $data | Group-Object metric) {
        $v = @($g.Group | ForEach-Object { [double]::Parse($_.value, $inv) } | Sort-Object)
        [pscustomobject]@{
            Metric = $g.Name
            Spike  = $name
            N      = $v.Count
            Median = [math]::Round($v[[int][math]::Floor(($v.Count - 1) / 2)], 1)
            P95    = [math]::Round($v[[int][math]::Floor(($v.Count - 1) * 0.95)], 1)
            Max    = [math]::Round($v[-1], 1)
        }
    }
}

if (-not $rows) { Write-Warning "Ölçüm bulunamadı: $Dir"; return }
$rows | Sort-Object Metric, Spike | Format-Table -AutoSize
