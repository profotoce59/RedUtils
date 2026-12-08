<#
.SYNOPSIS
  Matchs du bot contre Necto (RLBotPack) sur RocketGPU, sans le jeu.

.DESCRIPTION
  Meme banc que run-duel.ps1, mais l'adversaire est Necto au lieu du champion : le banc reproduit
  bot.py / necto_obs.py en C# (Duel/Necto.cs) et appelle le reseau dans un processus Python
  (Duel/necto/necto_server.py, avec le Python de RLBotGUI qui a torch).

  Ce n'est pas une validation : rien n'est promu, rien n'est ecrit dans l'historique du champion.
  Le bilan (V/N/D, ecart de buts, IC) se lit comme celui d'un duel, Necto a la place du champion.

  -Smoke : 2 matchs de 30 s, et controle du portage de l'observation (check_obs.py rejoue les
  observations du banc dans le vrai code de Necto).

.EXAMPLE
  ./Duel/run-necto.ps1 -Smoke
  ./Duel/run-necto.ps1 -Matches 40 -Note "stats de possession"
#>
param(
    [string]$New = 'working',
    [int]$Matches = 40,
    [int]$Parallel = 10,
    [int]$Duration = 300,
    [int]$TeamSize = 2,
    [ValidateSet('cuda', 'cpu')][string]$Backend = 'cpu',
    [string]$Seed,
    [string]$Note = '',
    [switch]$Smoke,
    [string]$NectoDir = (Join-Path $env:LOCALAPPDATA 'RLBotGUIX\RLBotPackDeletable\RLBotPack-master\RLBotPack\Necto\Necto'),
    [string]$Python = (Join-Path $env:LOCALAPPDATA 'RLBotGUIX\Python311\python.exe'),
    [string[]]$Extra = @()
)

. (Join-Path $PSScriptRoot 'duel-common.ps1')
$repo = $DuelRepo

$model = Join-Path $NectoDir 'necto-model.pt'
if (-not (Test-Path $model)) { throw "necto-model.pt introuvable dans $NectoDir (installer Necto depuis RLBotGUI, ou -NectoDir)." }
if (-not (Test-Path $Python)) { throw "Python introuvable : $Python (-Python <python.exe avec torch>)." }
$server = Join-Path $PSScriptRoot 'necto/necto_server.py'

$batchLib = Join-Path $repo "native/RocketGPUBatch/build-$Backend/Release/RocketGPUBatch.dll"
if (-not (Test-Path $batchLib)) { throw "$batchLib absent. Lancer d'abord : ./native/build-native.ps1$(if ($Backend -eq 'cpu') { ' -Cpu' })" }

$newV = Resolve-Version $New 'bot'

Step 'build du banc (Duel, Release)'
& {
    $ErrorActionPreference = 'Continue'
    dotnet build (Join-Path $repo 'Duel/Duel.csproj') -c Release -nologo -v q -clp:ErrorsOnly | Out-Host
}
if ($LASTEXITCODE -ne 0) { throw 'build de Duel en echec' }
$exe = Join-Path $repo 'Duel/bin/Release/net10.0/Duel.exe'

if ($Smoke) { $Matches = 2; $Duration = 30; $Parallel = 2 }

$slug = ("necto " + $Note) -replace '[^A-Za-z0-9]+', '-'
$slug = $slug.Trim('-'); if ($slug.Length -gt 40) { $slug = $slug.Substring(0, 40) }
$out = Join-Path $repo ('duel-results/' + (Get-Date -Format 'yyyyMMdd-HHmmss') + "-$slug")
New-Item -ItemType Directory -Path $out -Force | Out-Null
if ($Note) { Set-Content (Join-Path $out 'note.txt') $Note -Encoding UTF8 }

$dump = $null
if ($Smoke) {
    $dump = Join-Path $out 'necto_dump.jsonl'
    $env:DUEL_NECTO_DUMP = $dump
}

$argsList = @(
    '--necto-model', $model, '--necto-python', $Python, '--necto-server', $server,
    '--new', $newV.Dir, '--new-label', $newV.Label,
    '--parallel', $Parallel, '--duration', $Duration, '--team-size', $TeamSize, '--backend', $Backend,
    '--matches', $Matches, '--wave', [math]::Max(2, [math]::Min(10, $Matches)), '--out', $out
)
if ($Seed) { $argsList += @('--seed', $Seed) }
$argsList += $Extra

Step "matchs : $($newV.Label)  vs  Necto"
try {
    & $exe @argsList
    if ($LASTEXITCODE -ne 0) { throw "Duel.exe a echoue (code $LASTEXITCODE)" }
}
finally {
    Remove-Item Env:DUEL_NECTO_DUMP -ErrorAction SilentlyContinue
}

if ($dump) {
    Step "controle du portage de l'observation de Necto"
    & $Python -I (Join-Path $PSScriptRoot 'necto/check_obs.py') $NectoDir $dump
    if ($LASTEXITCODE -ne 0) { Write-Host "ECART entre l'observation du banc et celle de Necto : voir ci-dessus." -ForegroundColor Red }
    else { Write-Host "Observation identique a celle de Necto." -ForegroundColor Green }
}
Write-Host "RESULTATS $out"
