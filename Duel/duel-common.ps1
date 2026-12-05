# Fonctions communes à run-duel.ps1 et champion.ps1 (dot-sourcé : . "$PSScriptRoot/duel-common.ps1").
#
# Disposition sur disque, HORS du dépôt (rien n'est versionné, rien n'est committé) :
#   ../duel-builds/src/<version>/            instantanés de sources (git archive ou copie de l'arbre)
#   ../duel-builds/src/<version>/Bot/bin/Release/net10.0/Bot.dll   leurs builds
#   ../duel-builds/champion/champion.json    le champion courant (meilleure version validée)
#   ../duel-builds/champion/history.jsonl    tous les duels, promus ou rejetés
#   ../duel-builds/champion/calibration.json variance mesurée par un duel A/A (champion contre lui-même)

$ErrorActionPreference = 'Stop'
$DuelRepo = Split-Path $PSScriptRoot -Parent
$DuelWork = Join-Path (Split-Path $DuelRepo -Parent) 'duel-builds'
$DuelSrcRoot = Join-Path $DuelWork 'src'
$DuelChampDir = Join-Path $DuelWork 'champion'
$DuelChampFile = Join-Path $DuelChampDir 'champion.json'
$DuelHistoryFile = Join-Path $DuelChampDir 'history.jsonl'
$DuelCalibFile = Join-Path $DuelChampDir 'calibration.json'
New-Item -ItemType Directory -Path $DuelSrcRoot, $DuelChampDir -Force | Out-Null

function Step([string]$m) { Write-Host "==> $m" -ForegroundColor Cyan }

function Find-BotDll([string]$dir) {
    Get-ChildItem $dir -Recurse -Filter 'Bot.dll' -ErrorAction SilentlyContinue |
        Where-Object { $_.FullName -match '[\\/]bin[\\/]Release[\\/]' -and $_.FullName -notmatch '[\\/]obj[\\/]' } |
        Sort-Object LastWriteTime -Descending | Select-Object -First 1
}

# Natifs du bot, posés à côté de chaque Bot.dll : sans eux la recherche de frappe d'une version
# serait coupée sans bruit et le duel faussé. RocketSimC pour les versions d'avant RocketGPU.
function Copy-Natives([string]$botDir) {
    foreach ($n in @(
        (Join-Path $DuelRepo 'native/RocketGPUC/build/Release/RocketGPUC.dll'),
        (Join-Path $DuelRepo 'native/RocketSimC/build/Release/RocketSimC.dll'))) {
        $dest = Join-Path $botDir (Split-Path $n -Leaf)
        if ((Test-Path $n) -and -not (Test-Path $dest)) { Copy-Item $n $dest }
    }
}

# Build Release de l'instantané, dans l'instantané. Ne touche jamais Bot/bin du dépôt.
function Build-Source([string]$src, [string]$label, [switch]$Rebuild) {
    $dll = Find-BotDll $src
    if ($dll -and -not $Rebuild) { return $dll.DirectoryName }
    Step "build $label (Release, dans $src)"
    $log = Join-Path $src 'duel-build.log'
    # Portée « Continue » : sous PowerShell 5.1, rediriger le stderr d'une commande native avec
    # ErrorActionPreference=Stop lève une exception au premier avertissement.
    & {
        $ErrorActionPreference = 'Continue'
        dotnet build (Join-Path $src 'Bot/Bot.csproj') -c Release -nologo -v q -clp:ErrorsOnly *> $log
    }
    if ($LASTEXITCODE -ne 0) {
        Get-Content $log | Select-String -Pattern 'error' | Select-Object -First 30 | ForEach-Object { Write-Host $_ -ForegroundColor Red }
        throw "build de $label en échec (journal complet : $log)"
    }
    $dll = Find-BotDll $src
    if (-not $dll) { throw "Bot.dll introuvable après le build de $label" }
    return $dll.DirectoryName
}

function Get-Champion {
    if (-not (Test-Path $DuelChampFile)) { return $null }
    return Get-Content $DuelChampFile -Raw -Encoding UTF8 | ConvertFrom-Json
}

function Snapshot-WorkingTree {
    $stamp = Get-Date -Format 'yyyyMMdd-HHmmss'
    $src = Join-Path $DuelSrcRoot "working-$stamp"
    Step "instantané de l'arbre de travail -> $src"
    robocopy $DuelRepo $src /E /NFL /NDL /NJH /NJS /NP `
        /XD .git .vs .venv bin obj build build-cpu build-cuda collision_meshes __pycache__ duel-results `
        /XF *.jsonl | Out-Null
    if ($LASTEXITCODE -ge 8) { throw "robocopy en échec ($LASTEXITCODE)" }
    $global:LASTEXITCODE = 0
    $sha = (git -C $DuelRepo rev-parse --short HEAD).Trim()
    $dirty = (git -C $DuelRepo status --porcelain | Measure-Object).Count
    Set-Content (Join-Path $src 'duel-version.txt') "working tree sur $sha ($dirty fichiers modifiés)"
    return @{ Src = $src; Label = "working@$sha" + $(if ($dirty) { "+$dirty" } else { '' }) }
}

# Une version : 'champion', 'working', une réf git, un dossier contenant Bot.dll, ou un dossier de
# sources (Bot/Bot.csproj). Renvoie @{ Dir; Label; Src }.
function Resolve-Version([string]$spec, [string]$role, [switch]$Rebuild) {
    if ($spec -eq 'champion') {
        $c = Get-Champion
        if (-not $c) { throw "Aucun champion enregistré. Lancer : ./Duel/champion.ps1 init  (par défaut : HEAD)" }
        if (-not (Test-Path (Join-Path $c.botDir 'Bot.dll'))) { throw "Le build du champion a disparu : $($c.botDir)" }
        Copy-Natives $c.botDir
        return @{ Dir = $c.botDir; Label = "champion#$($c.id) $($c.label)"; Src = $c.srcDir }
    }
    if ((Test-Path $spec) -and (Test-Path (Join-Path $spec 'Bot.dll'))) {
        $dir = (Resolve-Path $spec).Path
        Copy-Natives $dir
        return @{ Dir = $dir; Label = (Split-Path $dir -Leaf); Src = $null }
    }
    if ((Test-Path $spec) -and (Test-Path (Join-Path $spec 'Bot/Bot.csproj'))) {
        $src = (Resolve-Path $spec).Path
        $dir = Build-Source $src $role -Rebuild:$Rebuild
        Copy-Natives $dir
        return @{ Dir = $dir; Label = (Split-Path $src -Leaf); Src = $src }
    }
    if ($spec -eq 'working') {
        $snap = Snapshot-WorkingTree
        $dir = Build-Source $snap.Src $role
        Copy-Natives $dir
        return @{ Dir = $dir; Label = $snap.Label; Src = $snap.Src }
    }
    # Réf git — extraite par git archive : lecture seule (ni commit, ni branche, ni tag, ni worktree).
    $prev = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    $sha = git -C $DuelRepo rev-parse --short --verify --quiet "$spec^{commit}"
    $code = $LASTEXITCODE
    $ErrorActionPreference = $prev
    if ($code -ne 0 -or -not $sha) { throw "« $spec » n'est ni 'champion', ni 'working', ni un dossier, ni une réf git." }
    $sha = "$sha".Trim()
    $safe = ($spec -replace '[^A-Za-z0-9._-]', '_')
    $src = Join-Path $DuelSrcRoot "$safe-$sha"
    if (-not (Test-Path (Join-Path $src 'Bot/Bot.csproj'))) {
        Step "extraction de $spec ($sha) -> $src"
        New-Item -ItemType Directory -Path $src -Force | Out-Null
        $tar = Join-Path $DuelWork "$safe-$sha.tar"
        git -C $DuelRepo archive --format=tar -o $tar $sha
        if ($LASTEXITCODE -ne 0) { throw "git archive $spec en échec" }
        # tar de Windows explicitement : celui de Git lit « C: » comme un hôte distant.
        & (Join-Path $env:SystemRoot 'System32/tar.exe') -xf $tar -C $src
        if ($LASTEXITCODE -ne 0) { throw "extraction de $spec en échec" }
        Remove-Item $tar
        Set-Content (Join-Path $src 'duel-version.txt') "$spec ($sha)"
    }
    $dir = Build-Source $src $role -Rebuild:$Rebuild
    Copy-Natives $dir
    return @{ Dir = $dir; Label = "$spec@$sha"; Src = $src }
}

# Fichiers sources qui font le comportement du bot. Comparés en texte, fins de ligne normalisées
# (git archive et la copie de l'arbre peuvent différer en CRLF/LF sans que le code change).
function Get-SourceMap([string]$root) {
    $map = @{}
    foreach ($sub in 'Bot', 'RedUtils') {
        $base = Join-Path $root $sub
        if (-not (Test-Path $base)) { continue }
        Get-ChildItem $base -Recurse -File -Include *.cs, *.csproj |
            Where-Object { $_.FullName -notmatch '[\\/](bin|obj)[\\/]' } |
            ForEach-Object {
                $rel = $_.FullName.Substring($root.Length).TrimStart('\', '/') -replace '\\', '/'
                $text = [IO.File]::ReadAllText($_.FullName) -replace "`r`n", "`n"
                $sha = [Security.Cryptography.SHA256]::Create()
                $map[$rel] = [BitConverter]::ToString($sha.ComputeHash([Text.Encoding]::UTF8.GetBytes($text)))
            }
    }
    return $map
}

# Différences sources entre l'arbre de travail et un instantané : @{ Modified; Added; Removed }.
function Compare-Sources([string]$snapshotSrc) {
    $a = Get-SourceMap $snapshotSrc
    $b = Get-SourceMap $DuelRepo
    $mod = @($b.Keys | Where-Object { $a.ContainsKey($_) -and $a[$_] -ne $b[$_] } | Sort-Object)
    $add = @($b.Keys | Where-Object { -not $a.ContainsKey($_) } | Sort-Object)
    $rem = @($a.Keys | Where-Object { -not $b.ContainsKey($_) } | Sort-Object)
    return @{ Modified = $mod; Added = $add; Removed = $rem }
}

function Add-History($entry) {
    $line = $entry | ConvertTo-Json -Compress -Depth 5
    Add-Content -Path $DuelHistoryFile -Value $line -Encoding UTF8
}

# Enregistre une version comme champion. Le build et l'instantané de sources restent en place dans
# ../duel-builds/src : ils ne doivent plus être supprimés (champion.ps1 clean les épargne).
function Register-Champion([string]$botDir, [string]$srcDir, [string]$label, [string]$note, [string]$results) {
    $prev = Get-Champion
    $id = if ($prev) { [int]$prev.id + 1 } else { 0 }
    $head = (git -C $DuelRepo rev-parse --short HEAD).Trim()
    $c = [ordered]@{
        id = $id; label = $label; botDir = $botDir; srcDir = $srcDir; note = $note
        results = $results; baseCommit = $head; promotedAt = (Get-Date -Format 's')
        previousId = $(if ($prev) { $prev.id } else { $null })
    }
    ($c | ConvertTo-Json -Depth 5) | Set-Content $DuelChampFile -Encoding UTF8
    Add-History ([ordered]@{ type = 'promotion'; date = $c.promotedAt; championId = $id; label = $label; note = $note; results = $results })
    Write-Host "Nouveau champion #$id : $label" -ForegroundColor Green
    return $c
}

# Estimation, à partir de la calibration A/A, de ce qu'un duel pourra détecter dans son budget.
function Show-Forecast([int]$wave, [int]$maxMatches, [double]$maxMinutes, [int]$duration) {
    if (-not (Test-Path $DuelCalibFile)) {
        Write-Host "  (pas de calibration : ./Duel/champion.ps1 calibrate mesure la variance du bot et la durée d'une vague)" -ForegroundColor DarkGray
        return
    }
    $cal = Get-Content $DuelCalibFile -Raw -Encoding UTF8 | ConvertFrom-Json
    $secPerWave = [double]$cal.secondsPerWave * ($duration / [double]$cal.duration) * ($wave / [double]$cal.wave)
    $waves = [math]::Ceiling($maxMatches / [double]$wave)
    if ($maxMinutes -gt 0 -and $secPerWave -gt 0) { $waves = [math]::Min($waves, [math]::Max(1, [math]::Floor($maxMinutes * 60 / $secPerWave))) }
    $matches = [math]::Min($maxMatches, $waves * $wave)
    $mde = 2.8 * [double]$cal.pairSd / [math]::Sqrt([math]::Max(1, $matches / 2))
    Write-Host ("  prévision (calibration du {0}) : ~{1:0} s par vague, jusqu'à {2} matchs, écart détectable >= {3:0.00} but/match" -f $cal.date, $secPerWave, $matches, $mde) -ForegroundColor DarkGray
}
