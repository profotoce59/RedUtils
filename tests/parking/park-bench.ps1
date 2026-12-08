<#
.SYNOPSIS
  Construit le banc ParkBench hors du depot (../parking-builds) et le lance.

.EXAMPLE
  ./tests/parking/park-bench.ps1                              # tous les scenarios
  ./tests/parking/park-bench.ps1 -Out ../parking-builds/runs/v2
  ./tests/parking/park-bench.ps1 -Trace cote-b120-d1500-dir-v0 # une trace tick par tick (CSV)
#>
param(
    [string]$Out,
    [string]$Only,
    [string]$Trace,
    [double]$Timeout = 8
)

$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$builds = Join-Path (Split-Path $repo -Parent) 'parking-builds'

& {
    $ErrorActionPreference = 'Continue'
    dotnet build (Join-Path $repo 'tests/parking/ParkBench/ParkBench.csproj') -c Release --artifacts-path $builds -nologo -v q -clp:ErrorsOnly | Out-Host
}
if ($LASTEXITCODE -ne 0) { throw 'build de ParkBench en echec' }

$exe = Join-Path $builds 'bin/ParkBench/release/ParkBench.exe'
$a = @('--timeout', $Timeout.ToString([Globalization.CultureInfo]::InvariantCulture))
if (-not $Out) { $Out = Join-Path $builds ('runs/' + (Get-Date -Format 'yyyyMMdd-HHmmss')) }
$a += @('--out', $Out)
if ($Only) { $a += @('--only', $Only) }
if ($Trace) { $a += @('--trace', $Trace) }
& $exe @a
