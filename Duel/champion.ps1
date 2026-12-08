<#
.SYNOPSIS
  Gère le champion : la meilleure version du bot validée en duel.

.DESCRIPTION
  Le champion est un build (Bot.dll) et l'instantané de sources qui l'a produit, rangés dans
  ../duel-builds (hors dépôt). Aucune opération git d'écriture : pas de commit, pas de tag.

  show                       champion courant et derniers duels
  init [-From <version>]     déclarer le champion de départ (défaut : HEAD)
  status                     différences de sources entre l'arbre de travail et le champion
  restore -Files a,b         remettre ces fichiers dans l'état du champion (annuler un candidat rejeté)
  calibrate [-Matches N]     duel A/A champion contre lui-même : mesure la variance et la durée d'une vague
  promote -Results <dossier> promouvoir le candidat d'un duel (décision PROMOTE, ou -Force)
  clean                      supprimer les instantanés qui ne servent plus (ni champion, ni récents)

.EXAMPLE
  ./Duel/champion.ps1 init
  ./Duel/champion.ps1 status
  ./Duel/champion.ps1 restore -Files Bot/Bot.cs,Bot/Rotation.cs
#>
param(
    [Parameter(Position = 0)][ValidateSet('show', 'init', 'status', 'restore', 'calibrate', 'promote', 'clean')]
    [string]$Command = 'show',
    [string]$From = 'HEAD',
    [string[]]$Files = @(),
    # Pas « $Matches » : variable automatique de PowerShell, écrasée par chaque -match.
    [Alias('Matches')][int]$MatchCount = 20,
    [string]$Results,
    [switch]$Force,
    [int]$Keep = 5,
    # Backend de simulation de la calibration (transmis à run-duel.ps1).
    [ValidateSet('cuda', 'cpu')][string]$Backend = 'cuda'
)

. (Join-Path $PSScriptRoot 'duel-common.ps1')

function Show-History([int]$n) {
    if (-not (Test-Path $DuelHistoryFile)) { return }
    Get-Content $DuelHistoryFile -Encoding UTF8 | Select-Object -Last $n | ForEach-Object {
        $h = $_ | ConvertFrom-Json
        if ($h.type -eq 'promotion') { "  {0}  PROMU   champion#{1} {2}  {3}" -f $h.date, $h.championId, $h.label, $h.note }
        else {
            "  {0}  {1,-7} {2,-12} écart {3,6:+0.00;-0.00} [{4:+0.00;-0.00} ; {5:+0.00;-0.00}] {6} matchs  {7}" -f `
                $h.date, $h.decision, $h.verdict, [double]$h.meanGoalDiff, [double]$h.ciLow, [double]$h.ciHigh, $h.matches, $h.note
        }
    }
}

switch ($Command) {
    'show' {
        $c = Get-Champion
        if (-not $c) { Write-Host "Aucun champion. ./Duel/champion.ps1 init  (par défaut : HEAD)"; break }
        Write-Host "Champion #$($c.id) : $($c.label)" -ForegroundColor Green
        Write-Host "  promu le $($c.promotedAt) — $($c.note)"
        Write-Host "  build   : $($c.botDir)"
        Write-Host "  sources : $($c.srcDir)"
        if (Test-Path $DuelCalibFile) {
            $cal = Get-Content $DuelCalibFile -Raw -Encoding UTF8 | ConvertFrom-Json
            Write-Host ("  calibration (champion#{0}, {1}) : écart-type par paire {2:0.00} but/match, {3:0} s par vague de {4}" -f `
                $cal.championId, $cal.date, [double]$cal.pairSd, [double]$cal.secondsPerWave, $cal.wave)
        }
        else { Write-Host "  pas de calibration : ./Duel/champion.ps1 calibrate" -ForegroundColor Yellow }
        Write-Host "Derniers duels :"
        Show-History 10
    }

    'init' {
        $c = Get-Champion
        if ($c -and -not $Force) { throw "Un champion existe déjà (#$($c.id) $($c.label)). -Force pour le remplacer." }
        $v = Resolve-Version $From 'champion initial'
        if (-not $v.Src) { throw "Il faut des sources pour un champion (réf git, 'working' ou dossier de sources), pas un simple build." }
        Register-Champion $v.Dir $v.Src $v.Label "champion initial ($From)" $null | Out-Null
    }

    'status' {
        $c = Get-Champion
        if (-not $c) { throw "Aucun champion. ./Duel/champion.ps1 init" }
        $d = Compare-Sources $c.srcDir
        $n = $d.Modified.Count + $d.Added.Count + $d.Removed.Count
        if ($n -eq 0) { Write-Host "Arbre de travail = champion #$($c.id) ($($c.label))." -ForegroundColor Green; break }
        Write-Host "Arbre de travail ≠ champion #$($c.id) ($($c.label)) : $n fichier(s)" -ForegroundColor Yellow
        $d.Modified | ForEach-Object { "  M $_" }
        $d.Added | ForEach-Object { "  A $_" }
        $d.Removed | ForEach-Object { "  D $_" }
    }

    'restore' {
        $c = Get-Champion
        if (-not $c) { throw "Aucun champion." }
        if (-not $Files) { throw "Préciser -Files : seulement les fichiers modifiés pour le candidat rejeté (voir status)." }
        foreach ($f in $Files) {
            $rel = $f -replace '\\', '/'
            $champ = Join-Path $c.srcDir $rel
            $work = Join-Path $DuelRepo $rel
            if (Test-Path $champ) { Copy-Item $champ $work -Force; "  restauré : $rel" }
            elseif (Test-Path $work) { Remove-Item $work; "  supprimé (absent du champion) : $rel" }
            else { "  inchangé (absent des deux) : $rel" }
        }
    }

    'calibrate' {
        # A/A : le champion contre lui-même, nombre de matchs FIXE (pas d'arrêt anticipé). L'écart
        # attendu est nul ; ce qu'on mesure, c'est sa dispersion (la variance propre du bot) et la
        # durée d'une vague. Les duels suivants s'en servent pour annoncer ce qu'ils pourront détecter.
        $c = Get-Champion
        if (-not $c) { throw "Aucun champion. ./Duel/champion.ps1 init" }
        & (Join-Path $PSScriptRoot 'run-duel.ps1') -Old champion -New champion -Fixed $MatchCount -Backend $Backend -Note "calibration A/A champion#$($c.id)"
        $last = (Get-Content $DuelHistoryFile -Encoding UTF8 | Select-Object -Last 1) | ConvertFrom-Json
        $res = Get-Content (Join-Path $last.results 'results.json') -Raw -Encoding UTF8 | ConvertFrom-Json
        $waveSeconds = @($res.waves | ForEach-Object { [double]$_.seconds })
        $cal = [ordered]@{
            date = (Get-Date -Format 's'); championId = $c.id; matches = $res.summary.Matches
            pairSd = $res.summary.PairSd; meanGoalDiff = $res.summary.MeanGoalDiff
            wave = $res.options.Wave; duration = $res.options.Duration
            secondsPerWave = ($waveSeconds | Measure-Object -Average).Average
            results = $last.results
        }
        ($cal | ConvertTo-Json) | Set-Content $DuelCalibFile -Encoding UTF8
        Write-Host ("Calibration : écart-type par paire {0:0.00} but/match, {1:0} s par vague de {2} matchs." -f `
            [double]$cal.pairSd, [double]$cal.secondsPerWave, $cal.wave) -ForegroundColor Green
        if ($res.summary.VerdictCode -in 'BETTER', 'WORSE') {
            Write-Host "ATTENTION : le test A/A sort $($res.summary.VerdictCode). Le banc a un biais (côté, ordre, aléa) : à corriger avant tout duel." -ForegroundColor Red
        }
    }

    'promote' {
        if (-not $Results) { throw "Préciser -Results <dossier du duel>." }
        $res = Get-Content (Join-Path $Results 'results.json') -Raw -Encoding UTF8 | ConvertFrom-Json
        if ($res.summary.Decision -ne 'PROMOTE' -and -not $Force) {
            throw "Décision du duel : $($res.summary.Decision). -Force pour promouvoir quand même."
        }
        $hist = Get-Content $DuelHistoryFile -Encoding UTF8 | ForEach-Object { $_ | ConvertFrom-Json } |
            Where-Object { $_.type -eq 'duel' -and $_.results -eq (Resolve-Path $Results).Path } | Select-Object -Last 1
        $src = if ($hist) { $hist.candidateSrc } else { $null }
        if (-not $src) { throw "Instantané de sources du candidat introuvable dans l'historique." }
        $note = if (Test-Path (Join-Path $Results 'note.txt')) { Get-Content (Join-Path $Results 'note.txt') -Raw } else { '' }
        Register-Champion $res.newVersion.dir $src $res.newVersion.label $note.Trim() (Resolve-Path $Results).Path | Out-Null
    }

    'clean' {
        # Épargne : le champion, et les instantanés des $Keep derniers duels (pour une promotion tardive).
        $c = Get-Champion
        $keep = @()
        if ($c) { $keep += $c.srcDir }
        if (Test-Path $DuelHistoryFile) {
            $keep += Get-Content $DuelHistoryFile -Encoding UTF8 | ForEach-Object { $_ | ConvertFrom-Json } |
                Where-Object { $_.type -eq 'duel' -and $_.candidateSrc } | Select-Object -Last $Keep | ForEach-Object { $_.candidateSrc }
        }
        Get-ChildItem $DuelSrcRoot -Directory | Where-Object { $_.Name -like 'working-*' -and $keep -notcontains $_.FullName } |
            ForEach-Object { Remove-Item $_.FullName -Recurse -Force; "  supprimé : $($_.Name)" }
    }
}
