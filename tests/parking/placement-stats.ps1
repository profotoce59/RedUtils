<#
.SYNOPSIS
  Mesure, sur des matchs RocketGPU, la qualite des placements du bot : arrive-t-il au point qu'on
  lui designe et s'y tient-il, ou le depasse-t-il et tourne-t-il autour ?

.DESCRIPTION
  Pose REDBOT_PLACEMENT_STATS (le traceur Bot/PlacementStats.cs ecrit alors un .jsonl par voiture,
  une ligne par episode de placement), lance un duel a nombre de matchs FIXE (arbre de travail contre
  le champion, via Duel/run-duel.ps1 : seul le candidat porte le traceur), puis agrege.

  Sans -Matches/-Run, n'agrege qu'un dossier deja mesure (-Dir).

.EXAMPLE
  ./tests/parking/placement-stats.ps1 -Label avant-park
  ./tests/parking/placement-stats.ps1 -Dir ../parking-stats/20261206-120000-avant-park
#>
param(
    [string]$Label = 'mesure',
    [int]$Matches = 10,
    [ValidateSet('cuda', 'cpu')][string]$Backend = 'cpu',
    # Agreger seulement ce dossier (pas de match)
    [string]$Dir
)

$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path

if (-not $Dir) {
    $Dir = Join-Path (Split-Path $repo -Parent) ('parking-stats/' + (Get-Date -Format 'yyyyMMdd-HHmmss') + "-$Label")
    New-Item -ItemType Directory -Path $Dir -Force | Out-Null
    $env:REDBOT_PLACEMENT_STATS = $Dir
    try {
        & (Join-Path $repo 'Duel/run-duel.ps1') -Fixed $Matches -Backend $Backend -Note "stats placement : $Label"
    }
    finally {
        Remove-Item Env:REDBOT_PLACEMENT_STATS -ErrorAction SilentlyContinue
    }
}

$files = @(Get-ChildItem $Dir -Filter *.jsonl)
if ($files.Count -eq 0) { throw "Aucun episode dans $Dir (le candidat porte-t-il Bot/PlacementStats.cs ?)" }

$eps = foreach ($f in $files) {
    Get-Content $f.FullName -Encoding UTF8 | Where-Object { $_.Trim() } | ForEach-Object { $_ | ConvertFrom-Json }
}

function Summarize($name, $set) {
    $set = @($set)
    if ($set.Count -eq 0) { return }
    $dur = ($set | Measure-Object duration -Sum).Sum
    $reached = @($set | Where-Object { $_.reached }).Count
    $fast = ($set | Measure-Object fastEntries -Sum).Sum
    $over = ($set | Measure-Object overshoots -Sum).Sum
    $parked = ($set | Measure-Object parkedTime -Sum).Sum
    $orbit = ($set | Measure-Object orbitTime -Sum).Sum
    $pt = ($set | Measure-Object parkedTicks -Sum).Sum
    $yaw = if ($pt -gt 0) { ($set | Measure-Object parkedYawErrSum -Sum).Sum / $pt } else { [double]::NaN }
    $min = [math]::Max($dur / 60, 1e-9)
    [pscustomobject]@{
        intent            = $name
        episodes          = $set.Count
        'placement (s)'   = [math]::Round($dur, 0)
        'atteint %'       = [math]::Round(100 * $reached / $set.Count, 0)
        'entrees rapides' = $fast
        'depassements'    = $over
        'depass./min'     = [math]::Round($over / $min, 2)
        'gare %'          = [math]::Round(100 * $parked / [math]::Max($dur, 1e-9), 1)
        'a tourner %'     = [math]::Round(100 * $orbit / [math]::Max($dur, 1e-9), 1)
        'cap gare (deg)'  = [math]::Round($yaw, 1)
    }
}

$rows = @()
foreach ($g in ($eps | Group-Object intent)) { $rows += Summarize $g.Name $g.Group }
$rows += Summarize 'TOTAL' $eps

$table = $rows | Format-Table -AutoSize | Out-String -Width 200
$header = "Placements : $Dir`n$($files.Count) voiture(s), $(@($eps).Count) episodes`n" +
    "zone = 250 uu ; entree rapide > 1000 uu/s ; depassement = ressorti a > 500 uu, cible immobile ;`n" +
    "gare = dans la zone a < 300 uu/s ; a tourner = hors zone apres l'avoir atteinte, cible immobile`n"
$out = $header + $table
Write-Host $out
$out | Set-Content (Join-Path $Dir 'summary.txt') -Encoding UTF8
