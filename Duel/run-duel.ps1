<#
.SYNOPSIS
  Duel champion / candidat sur RocketGPU, sans le jeu, avec test séquentiel par vagues.

.DESCRIPTION
  Prépare les deux versions dans ../duel-builds (HORS du dépôt), les construit là-bas en Release,
  construit le banc (Duel/), joue les matchs par vagues et rend une DÉCISION : PROMOTE (le candidat
  devient champion) ou REJECT (le champion reste).

  Une vague = -Wave matchs simultanés (défaut 10) : moitié candidat en bleu, moitié en orange,
  en paires de même engagement. Après chaque vague, arrêt si l'écart est significatif, si la
  précision visée est atteinte, ou si le plafond de matchs / le budget temps est atteint.

  Versions : champion (le meilleur validé, voir champion.ps1), working (arbre de travail, non
  committé compris), une réf git (extraite par git archive, lecture seule), un dossier contenant
  Bot.dll, ou un dossier de sources.

  Le build ne touche JAMAIS Bot/bin du dépôt.

.EXAMPLE
  ./Duel/run-duel.ps1 -Note "TODO : dégagement plus tôt en défense" -Promote
  ./Duel/run-duel.ps1 -Old protosv1.2.2 -New working
  ./Duel/run-duel.ps1 -Smoke
#>
param(
    [string]$Old = 'champion',
    [string]$New = 'working',
    # Validation séquentielle
    [int]$Wave = 10,
    [int]$MinMatches = 10,
    [int]$MaxMatches = 40,
    [double]$Precision = 0.5,
    [double]$MaxMinutes = 20,
    [ValidateSet('better', 'noninferior')][string]$Accept = 'better',
    [double]$Margin = 0.2,
    [int]$Fixed = 0,
    # Match
    [int]$Parallel = 10,
    [int]$Duration = 300,
    [int]$TeamSize = 2,
    [ValidateSet('cuda', 'cpu')][string]$Backend = 'cuda',
    [string]$Seed,
    # Suivi
    [string]$Note = '',
    [switch]$Promote,
    [switch]$Smoke,
    [switch]$Rebuild,
    [string[]]$Extra = @()
)

. (Join-Path $PSScriptRoot 'duel-common.ps1')
$repo = $DuelRepo

# --- prérequis natifs ---
$batchLib = Join-Path $repo "native/RocketGPUBatch/build-$Backend/Release/RocketGPUBatch.dll"
if (-not (Test-Path $batchLib)) {
    throw "$batchLib absent. Lancer d'abord : ./native/build-native.ps1$(if ($Backend -eq 'cpu') { ' -Cpu' })"
}
if (-not (Test-Path (Join-Path $repo 'native/RocketGPUC/build/Release/RocketGPUC.dll'))) {
    throw "RocketGPUC.dll absent. Lancer d'abord : ./native/build-native.ps1"
}

# Le smoke test sert justement avant toute initialisation : sans champion, il prend HEAD.
if ($Smoke -and $Old -eq 'champion' -and -not (Get-Champion)) { $Old = 'HEAD' }
$oldV = Resolve-Version $Old 'champion' -Rebuild:$Rebuild
$newV = Resolve-Version $New 'candidat' -Rebuild:$Rebuild

Step 'build du banc (Duel, Release)'
& {
    $ErrorActionPreference = 'Continue'
    dotnet build (Join-Path $repo 'Duel/Duel.csproj') -c Release -nologo -v q -clp:ErrorsOnly | Out-Host
}
if ($LASTEXITCODE -ne 0) { throw 'build de Duel en échec' }
$exe = Join-Path $repo 'Duel/bin/Release/net10.0/Duel.exe'

# --- dossier de résultats, avec la trace de ce qui est testé ---
$slug = ($Note -replace '[^A-Za-z0-9]+', '-').Trim('-')
if ($slug.Length -gt 40) { $slug = $slug.Substring(0, 40) }
$out = Join-Path $repo ('duel-results/' + (Get-Date -Format 'yyyyMMdd-HHmmss') + $(if ($slug) { "-$slug" } else { '' }))
New-Item -ItemType Directory -Path $out -Force | Out-Null
if ($Note) { Set-Content (Join-Path $out 'note.txt') $Note -Encoding UTF8 }
if ($oldV.Src -and $newV.Src) {
    # Ce qui distingue le candidat du champion, fichier par fichier (sources du comportement).
    $a = Get-SourceMap $oldV.Src; $b = Get-SourceMap $newV.Src
    $lines = @()
    $lines += $b.Keys | Where-Object { $a.ContainsKey($_) -and $a[$_] -ne $b[$_] } | Sort-Object | ForEach-Object { "M $_" }
    $lines += $b.Keys | Where-Object { -not $a.ContainsKey($_) } | Sort-Object | ForEach-Object { "A $_" }
    $lines += $a.Keys | Where-Object { -not $b.ContainsKey($_) } | Sort-Object | ForEach-Object { "D $_" }
    Set-Content (Join-Path $out 'changes.txt') ($(if ($lines) { $lines } else { '(aucune différence de sources)' })) -Encoding UTF8
    if (-not $lines -and $Old -ne $New) {
        Write-Host "  ATTENTION : candidat et champion ont les mêmes sources — c'est un test A/A." -ForegroundColor Yellow
    }
}
if ($New -eq 'working') {
    & { $ErrorActionPreference = 'Continue'; git -C $repo diff HEAD } | Set-Content (Join-Path $out 'candidate.patch') -Encoding UTF8
}

if ($Smoke) { $Fixed = 2; $Duration = 30; $Parallel = 2; $Wave = 2; $MaxMinutes = 0 }

$argsList = @(
    '--old', $oldV.Dir, '--old-label', $oldV.Label,
    '--new', $newV.Dir, '--new-label', $newV.Label,
    '--parallel', $Parallel, '--duration', $Duration, '--team-size', $TeamSize, '--backend', $Backend,
    '--accept', $Accept, '--margin', $Margin, '--out', $out
)
if ($Fixed -gt 0) {
    $argsList += @('--matches', $Fixed, '--wave', [math]::Max(2, [math]::Min($Wave, $Fixed)))
}
else {
    $argsList += @('--wave', $Wave, '--min-matches', $MinMatches, '--max-matches', $MaxMatches,
        '--precision', $Precision, '--max-minutes', $MaxMinutes)
    Show-Forecast $Wave $MaxMatches $MaxMinutes $Duration
}
if ($Seed) { $argsList += @('--seed', $Seed) }
$argsList += $Extra

Step "duel : $($oldV.Label)  vs  $($newV.Label)"
& $exe @argsList
if ($LASTEXITCODE -ne 0) { throw "Duel.exe a échoué (code $LASTEXITCODE)" }

# --- décision, historique, promotion ---
$res = Get-Content (Join-Path $out 'results.json') -Raw -Encoding UTF8 | ConvertFrom-Json
$s = $res.summary
Add-History ([ordered]@{
    type = 'duel'; date = (Get-Date -Format 's'); note = $Note
    champion = $oldV.Label; candidate = $newV.Label; candidateDir = $newV.Dir; candidateSrc = $newV.Src
    verdict = $s.VerdictCode; decision = $s.Decision; meanGoalDiff = $s.MeanGoalDiff
    ciLow = $s.CiLow; ciHigh = $s.CiHigh; matches = $s.Matches; pairSd = $s.PairSd; mde = $s.Mde
    accept = $Accept; results = $out
})

if ($Promote -and $s.Decision -eq 'PROMOTE' -and $Old -ne $New) {
    Register-Champion $newV.Dir $newV.Src $newV.Label $Note $out | Out-Null
}
elseif ($s.Decision -eq 'PROMOTE') {
    Write-Host "Candidat promouvable (relancer avec -Promote, ou ./Duel/champion.ps1 promote -Results `"$out`")." -ForegroundColor Green
}
else {
    Write-Host "Champion conservé." -ForegroundColor Yellow
}
Write-Host "RESULTATS $out"
Write-Host "DECISION $($s.Decision) $($s.VerdictCode)"
