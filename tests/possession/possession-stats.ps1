<#
.SYNOPSIS
  Pertes de possession sans toucher, mesurees en matchs RocketGPU contre Necto.

.DESCRIPTION
  Pose REDBOT_POSSESSION_STATS (le traceur Bot/PossessionStats.cs ecrit alors un .jsonl par equipe),
  lance des matchs de l'arbre de travail contre Necto (Duel/run-necto.ps1), puis analyse
  (tests/possession/analyze.py) : summary.txt et scenarios.json dans ../possession-stats/<date>-<label>/.

  Sans match (-Dir) : re-analyse un dossier deja mesure.

.EXAMPLE
  ./tests/possession/possession-stats.ps1 -Matches 40
  ./tests/possession/possession-stats.ps1 -Dir ../possession-stats/20261206-140000-necto
#>
param(
    [string]$Label = 'necto',
    [int]$Matches = 40,
    [ValidateSet('cuda', 'cpu')][string]$Backend = 'cpu',
    [string]$New = 'working',
    [string]$Dir,
    [string]$Python = (Join-Path $env:LOCALAPPDATA 'RLBotGUIX\Python311\python.exe')
)

$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path

if (-not $Dir) {
    $Dir = Join-Path (Split-Path $repo -Parent) ('possession-stats/' + (Get-Date -Format 'yyyyMMdd-HHmmss') + "-$Label")
    New-Item -ItemType Directory -Path $Dir -Force | Out-Null
    $env:REDBOT_POSSESSION_STATS = $Dir
    try {
        & (Join-Path $repo 'Duel/run-necto.ps1') -New $New -Matches $Matches -Backend $Backend -Note "possession : $Label"
    }
    finally {
        Remove-Item Env:REDBOT_POSSESSION_STATS -ErrorAction SilentlyContinue
    }
}

& $Python -I (Join-Path $PSScriptRoot 'analyze.py') $Dir
if ($LASTEXITCODE -ne 0) { throw "analyse en echec" }
