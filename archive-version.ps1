<#
.SYNOPSIS
  Archive la version courante du bot dans un worktree Git dédié, buildé et renommé,
  prêt à être ajouté comme bot séparé dans RLBotGUI (pour comparer / faire s'affronter
  les versions).

.DESCRIPTION
  Enchaîne :
    1. git tag <version>
    2. git worktree add ../versions/RedUtils-<version> (branche archive/<version>), SANS les
       dossiers de -ExcludeDirs (defaut : tests/chaindashes/GoToBot), via sparse-checkout
    3. renomme le bot dans le Bot.cfg du worktree (name = MyBot-<version>) et lui donne un PORT
       propre (36970, 36971... : le premier libre parmi les archives), avec le python_run_file.py
       actuel qui le lit. Sans port distinct, deux versions lancees ensemble dans RLBot se connectent
       au meme Bot.exe et jouent le meme code.
    4. dotnet build Bot.sln dans ce worktree (sortie indépendante, pas de conflit de
       fichier avec le bot en cours d'exécution)

  Le tag ne capture QUE le dernier commit : committe tes changements avant, ou passe
  -AllowDirty pour archiver quand même l'état committé.

  -FixPorts : ne cree rien ; donne un port unique (et le python_run_file.py actuel) a chaque archive
  existante de ../versions qui n'en a pas, ou qui partage le sien avec une autre.

.EXAMPLE
  ./archive-version.ps1 protocev1.1.0
  ./archive-version.ps1 -FixPorts
#>
param(
    [Parameter(Position = 0)]
    [string]$Version,

    [switch]$AllowDirty,

    # Dossiers (relatifs a la racine du depot) a ne pas mettre dans l'archive.
    [string[]]$ExcludeDirs = @('tests/chaindashes/GoToBot'),

    # Corriger les ports des archives existantes, sans rien archiver.
    [switch]$FixPorts
)

$ErrorActionPreference = 'Stop'

# --- Racine du repo = dossier du script ---
$repo = $PSScriptRoot
Set-Location $repo
if (-not (Test-Path (Join-Path $repo 'Bot.sln'))) {
    throw "Bot.sln introuvable dans '$repo'. Place archive-version.ps1 a la racine de RedUtils."
}

# --- Ports : un par version lancee en meme temps dans RLBot ---
$DevPort = 36969

function Get-CfgPort([string]$cfg) {
    $line = Get-Content $cfg | Where-Object { $_ -match '^\s*port\s*=\s*(\d+)\s*$' } | Select-Object -First 1
    if ($line -and $line -match '(\d+)') { return [int]$Matches[1] }
    return $null
}

# Donne a l'archive $dir le port $port (Bot.cfg) et le python_run_file.py du depot, qui le lit.
function Set-ArchivePort([string]$dir, [int]$port) {
    Copy-Item (Join-Path $repo 'python_run_file.py') (Join-Path $dir 'python_run_file.py') -Force
    $cfg = Join-Path $dir 'Bot.cfg'
    $lines = @(Get-Content $cfg)
    if ($lines | Where-Object { $_ -match '^\s*port\s*=' }) {
        $lines = $lines -replace '^\s*port\s*=.*$', "port = $port"
    }
    else {
        $out = New-Object System.Collections.Generic.List[string]
        foreach ($l in $lines) {
            $out.Add($l)
            if ($l -match '^\s*executable_path\s*=') {
                $out.Add('')
                $out.Add('# Port of the C# bot server, unique per bot version running at the same time (archive-version.ps1).')
                $out.Add("port = $port")
            }
        }
        $lines = $out.ToArray()
    }
    $lines | Set-Content $cfg -Encoding ascii
    if ((Get-CfgPort $cfg) -ne $port) { throw "Port non ecrit dans $cfg (ligne executable_path introuvable ?)" }
}

$versionsDir = Join-Path $repo '..\versions'
if (-not (Test-Path $versionsDir)) { New-Item -ItemType Directory -Path $versionsDir | Out-Null }
$versionsDir = (Resolve-Path $versionsDir).Path

# Ports deja pris : la version de dev et les archives qui en ont un (le premier qui le declare le garde).
function Get-TakenPorts {
    $taken = @{ $DevPort = 'RedUtils (dev)' }
    foreach ($d in Get-ChildItem $versionsDir -Directory) {
        $cfg = Join-Path $d.FullName 'Bot.cfg'
        if (-not (Test-Path $cfg)) { continue }
        $p = Get-CfgPort $cfg
        if ($p -and -not $taken.ContainsKey($p)) { $taken[$p] = $d.Name }
    }
    return $taken
}

function Get-FreePort($taken) {
    $p = $DevPort + 1
    while ($taken.ContainsKey($p)) { $p++ }
    return $p
}

if ($FixPorts) {
    $taken = @{ $DevPort = 'RedUtils (dev)' }
    foreach ($d in Get-ChildItem $versionsDir -Directory | Sort-Object Name) {
        $cfg = Join-Path $d.FullName 'Bot.cfg'
        if (-not (Test-Path $cfg)) { Write-Host "  ignore (pas de Bot.cfg) : $($d.Name)"; continue }
        $p = Get-CfgPort $cfg
        $py = Join-Path $d.FullName 'python_run_file.py'
        $pyOk = (Test-Path $py) -and ((Get-Content $py -Raw) -match "config_header.get\('port'\)")
        if ($p -and -not $taken.ContainsKey($p) -and $pyOk) {
            $taken[$p] = $d.Name
            Write-Host ("  OK      {0,-28} port {1}" -f $d.Name, $p)
            continue
        }
        if (-not $p -or $taken.ContainsKey($p)) { $p = Get-FreePort $taken }
        Set-ArchivePort $d.FullName $p
        $taken[$p] = $d.Name
        Write-Host ("  CORRIGE {0,-28} port {1}" -f $d.Name, $p) -ForegroundColor Green
    }
    Write-Host "Version de dev (RedUtils) : port $DevPort."
    return
}

if (-not $Version) { throw "Version manquante : ./archive-version.ps1 <version>  (ou -FixPorts)" }

# --- Verifications AVANT de creer quoi que ce soit ---
$dirty = git status --porcelain
if ($dirty -and -not $AllowDirty) {
    Write-Host "Modifications non committees :" -ForegroundColor Yellow
    Write-Host $dirty
    throw "Le tag ne capture que le DERNIER COMMIT. Committe d'abord, ou relance avec -AllowDirty."
}
if (git tag --list $Version) {
    throw "Le tag '$Version' existe deja."
}

$worktree = Join-Path $versionsDir "RedUtils-$Version"
if (Test-Path $worktree) {
    throw "Le dossier '$worktree' existe deja."
}

# --- 1. Tag ---
Write-Host "==> git tag $Version" -ForegroundColor Cyan
git tag $Version
if ($LASTEXITCODE -ne 0) { throw "git tag a echoue." }

# --- 2. Worktree (sans les dossiers exclus) ---
# Sparse-checkout : les dossiers de $ExcludeDirs ne sont jamais ecrits dans l'archive (git status
# reste propre, ce n'est pas une suppression). Sans ca, RLBotGUI (Add -> Load folder) trouve
# GoToBot.cfg dans l'archive et l'affiche comme un second bot.
Write-Host "==> git worktree add (branche archive/$Version) -> $worktree" -ForegroundColor Cyan
git worktree add --no-checkout -b "archive/$Version" $worktree $Version
if ($LASTEXITCODE -ne 0) { throw "git worktree add a echoue." }
$patterns = @('/*') + ($ExcludeDirs | ForEach-Object { '!/' + $_.Trim('/') + '/' })
Write-Host "==> exclus de l'archive : $($ExcludeDirs -join ', ')" -ForegroundColor Cyan
git -C $worktree sparse-checkout set --no-cone @patterns
if ($LASTEXITCODE -ne 0) { throw "git sparse-checkout a echoue." }
git -C $worktree read-tree -mu HEAD
if ($LASTEXITCODE -ne 0) { throw "le checkout du worktree a echoue." }

# --- 3. Renommer le bot dans le Bot.cfg du worktree ---
$cfg = Join-Path $worktree 'Bot.cfg'
Write-Host "==> Renommage : name = MyBot-$Version  ($cfg)" -ForegroundColor Cyan
$content = Get-Content $cfg
$renamed = $content -replace '^name\s*=\s*MyBot\s*$', "name = MyBot-$Version"
if (($content -join "`n") -eq ($renamed -join "`n")) {
    Write-Host "  ATTENTION : ligne 'name = MyBot' non trouvee, Bot.cfg inchange." -ForegroundColor Yellow
}
$renamed | Set-Content $cfg -Encoding ascii

# --- 3b. Port propre a cette version (+ python_run_file.py qui le lit) ---
$port = Get-FreePort (Get-TakenPorts)
Write-Host "==> Port : $port" -ForegroundColor Cyan
Set-ArchivePort $worktree $port

# --- 4. Build (dans le worktree) ---
Write-Host "==> dotnet build Bot.sln (dans le worktree)" -ForegroundColor Cyan
Push-Location $worktree
try {
    dotnet build Bot.sln -c Debug
    if ($LASTEXITCODE -ne 0) { throw "Le build du worktree a echoue." }
}
finally {
    Pop-Location
}

# --- Resume ---
Write-Host ""
Write-Host "Version '$Version' archivee." -ForegroundColor Green
Write-Host "  Worktree : $worktree"
Write-Host "  Bot.cfg  : $cfg  (name = MyBot-$Version, port = $port)"
Write-Host ""
Write-Host "Dans RLBotGUI : 'Add' -> charge le Bot.cfg ci-dessus comme bot separe."
Write-Host "Tu peux alors faire s'affronter MyBot (courant) et MyBot-$Version."
