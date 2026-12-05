<#
.SYNOPSIS
  Construit les bibliothèques natives RocketGPU du bot et du banc de duel.

.DESCRIPTION
  1. Clone RocketGPU dans ../refs/RocketGPU (version figée) s'il est absent.
  2. Recopie les meshes de collision dans native/collision_meshes (soccar/*.cmf) et vérifie
     leurs empreintes contre celles du banc de validation RocketGPU.
  3. RocketGPUC      (CPU)  -> native/RocketGPUC/build/Release/RocketGPUC.dll      : le bot
  4. RocketGPUBatch  (CUDA) -> native/RocketGPUBatch/build-cuda/Release/*.dll      : le duel
     RocketGPUBatch  (CPU)  -> native/RocketGPUBatch/build-cpu/Release/*.dll       : -Cpu

  Le C# n'est PAS construit ici : Bot.csproj et Duel.csproj recopient ces DLL à leur build.

.PARAMETER MeshDir
  Dossier contenant soccar/*.cmf. Par défaut : celui de rlgym dans le venv parent, s'il existe.

.PARAMETER CudaRoot
  Racine du toolkit CUDA (12.8+ pour une RTX 50xx). Par défaut : la plus récente installée.

.PARAMETER SkipCuda
  Ne construit pas la variante CUDA (machine sans GPU NVIDIA).

.PARAMETER Cpu
  Construit aussi RocketGPUBatch en CPU (backend de secours du duel : --backend cpu).

.EXAMPLE
  ./native/build-native.ps1
  ./native/build-native.ps1 -SkipCuda -Cpu
#>
param(
    [string]$MeshDir,
    [string]$CudaRoot,
    [switch]$SkipCuda,
    [switch]$Cpu
)

$ErrorActionPreference = 'Stop'

# Version de RocketGPU contre laquelle les façades ont été écrites (11/11/2026).
$RocketGpuUrl = 'https://github.com/thecosmicskye/RocketGPU.git'
$RocketGpuCommit = '791c203'

$native = $PSScriptRoot
$repo = Split-Path $native -Parent
$refs = Join-Path (Split-Path $repo -Parent) 'refs'
$rocketGpu = Join-Path $refs 'RocketGPU'

function Invoke-Checked([string]$what, [scriptblock]$cmd) {
    Write-Host "==> $what" -ForegroundColor Cyan
    & $cmd
    if ($LASTEXITCODE -ne 0) { throw "$what : échec (code $LASTEXITCODE)" }
}

# --- 1. RocketGPU ---
if (-not (Test-Path (Join-Path $rocketGpu 'include/rocketgpu/rocketgpu.h'))) {
    if (-not (Test-Path $refs)) { New-Item -ItemType Directory -Path $refs | Out-Null }
    Invoke-Checked "clone RocketGPU -> $rocketGpu" { git clone $RocketGpuUrl $rocketGpu }
    Invoke-Checked "checkout $RocketGpuCommit" { git -C $rocketGpu checkout --detach $RocketGpuCommit }
}
else {
    $head = (git -C $rocketGpu rev-parse --short HEAD).Trim()
    if (-not $head.StartsWith($RocketGpuCommit)) {
        Write-Host "  ATTENTION : refs/RocketGPU est sur $head, les façades visent $RocketGpuCommit." -ForegroundColor Yellow
    }
}

# --- 1b. Compilateur des builds CPU : Clang (clang-cl), pas MSVC ---
# Le chemin CPU de RocketGPU est écrit pour GCC/Clang : vecteurs __attribute__((vector_size)),
# __builtin_inff, always_inline nus. MSVC échoue (C2065 'always_inline', C3861 'vector_size'…,
# raycast_wheels_and_contact_prep.hpp). Le build CUDA, lui, passe par nvcc et reste sous MSVC.
# clang-cl vient du composant Visual Studio « Compilateur C++ Clang pour Windows » (+ « Prise en
# charge de MSBuild pour l'ensemble d'outils LLVM (clang-cl) ») : toolset CMake ClangCL.
$vsWhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
$vsPath = if (Test-Path $vsWhere) { (& $vsWhere -latest -products * -property installationPath) } else { $null }
$clangCl = if ($vsPath) { Join-Path $vsPath 'VC\Tools\Llvm\x64\bin\clang-cl.exe' } else { $null }
if (-not $clangCl -or -not (Test-Path $clangCl)) {
    throw ("clang-cl introuvable. RocketGPU (CPU) ne se compile pas avec MSVC. Ouvrir Visual Studio Installer > " +
        "Build Tools 2022 > Modifier > Composants individuels, cocher « Compilateur C++ Clang pour Windows » et " +
        "« Prise en charge de MSBuild pour l'ensemble d'outils LLVM (clang-cl) », puis relancer ce script.")
}

# Un dossier de build configuré avec un autre toolset (MSVC) ne peut pas être reconfiguré : on le vide.
function Reset-IfNotClangCl([string]$buildDir) {
    $cache = Join-Path $buildDir 'CMakeCache.txt'
    if ((Test-Path $cache) -and -not (Select-String -Path $cache -Pattern 'CMAKE_GENERATOR_TOOLSET:INTERNAL=ClangCL' -Quiet)) {
        Write-Host "  $buildDir configuré sans ClangCL : on repart de zéro." -ForegroundColor Yellow
        Remove-Item -Recurse -Force $buildDir
    }
}

# --- 2. Meshes ---
$meshOut = Join-Path $native 'collision_meshes'
if (-not (Test-Path (Join-Path $meshOut 'soccar'))) {
    if (-not $MeshDir) {
        $candidate = Join-Path (Split-Path (Split-Path $repo -Parent) -Parent) '.venv/Lib/site-packages/rlgym/rocket_league/sim/collision_meshes'
        if (Test-Path (Join-Path $candidate 'soccar')) { $MeshDir = $candidate }
    }
    if (-not $MeshDir -or -not (Test-Path (Join-Path $MeshDir 'soccar'))) {
        throw "Meshes introuvables. Passer -MeshDir <dossier contenant soccar/> (RLArenaCollisionDumper, ou rlgym/rocketsim)."
    }
    Write-Host "==> meshes : $MeshDir -> $meshOut" -ForegroundColor Cyan
    New-Item -ItemType Directory -Path (Join-Path $meshOut 'soccar') -Force | Out-Null
    Copy-Item (Join-Path $MeshDir 'soccar/*.cmf') (Join-Path $meshOut 'soccar')
}
# Empreintes reprises de RocketGPU-fullstate-suite/meshes.sha256 : RocketGPU n'est exact au bit
# près qu'avec ces meshes-là.
$shaFile = Join-Path $native 'collision_meshes.sha256'
if (Test-Path $shaFile) {
    $bad = 0
    foreach ($line in Get-Content $shaFile) {
        if ($line -match '^([0-9a-f]{64})\s+\*?(.+)$') {
            $f = Join-Path $meshOut $Matches[2].Trim()
            if (-not (Test-Path $f) -or (Get-FileHash $f -Algorithm SHA256).Hash.ToLower() -ne $Matches[1]) {
                Write-Host "  mesh différent : $($Matches[2])" -ForegroundColor Yellow; $bad++
            }
        }
    }
    if ($bad -eq 0) { Write-Host "  meshes conformes." -ForegroundColor Green }
}

# --- 3. RocketGPUC (bot, CPU) ---
$gpuc = Join-Path $native 'RocketGPUC'
Reset-IfNotClangCl (Join-Path $gpuc 'build')
Invoke-Checked 'configure RocketGPUC (CPU, clang-cl)' { cmake -S $gpuc -B (Join-Path $gpuc 'build') -G 'Visual Studio 17 2022' -A x64 -T ClangCL }
Invoke-Checked 'build RocketGPUC' { cmake --build (Join-Path $gpuc 'build') --config Release --parallel }

# --- 4. RocketGPUBatch (duel) ---
$batch = Join-Path $native 'RocketGPUBatch'
if (-not $SkipCuda) {
    if (-not $CudaRoot) {
        $base = 'C:\Program Files\NVIDIA GPU Computing Toolkit\CUDA'
        $CudaRoot = Get-ChildItem $base -Directory -ErrorAction SilentlyContinue |
            Where-Object { $_.Name -match '^v(\d+)\.(\d+)$' } |
            Sort-Object { [version]($_.Name.TrimStart('v')) } -Descending |
            Select-Object -First 1 -ExpandProperty FullName
    }
    if (-not $CudaRoot) { throw "Aucun toolkit CUDA trouvé. Passer -CudaRoot, ou -SkipCuda." }
    $ver = [version]((Split-Path $CudaRoot -Leaf).TrimStart('v'))
    if ($ver -lt [version]'12.8') {
        Write-Host "  ATTENTION : CUDA $ver < 12.8 — ne sait pas compiler pour les RTX 50xx (sm_120)." -ForegroundColor Yellow
    }
    Write-Host "  CUDA : $CudaRoot" -ForegroundColor DarkGray
    # Le PATH peut pointer un autre nvcc (ex. 11.8) : on force celui-ci pour cette session.
    $env:CUDA_PATH = $CudaRoot
    $env:PATH = (Join-Path $CudaRoot 'bin') + ';' + $env:PATH
    Invoke-Checked 'configure RocketGPUBatch (CUDA)' {
        cmake -S $batch -B (Join-Path $batch 'build-cuda') -G 'Visual Studio 17 2022' -A x64 "-T" "cuda=$CudaRoot" -DRGB_CUDA=ON
    }
    Invoke-Checked 'build RocketGPUBatch (CUDA) — long : un seul fichier .cu sous MSVC' {
        cmake --build (Join-Path $batch 'build-cuda') --config Release --parallel
    }
    # RocketGPU lie le runtime CUDA en DLL (CUDA::cudart) : on la pose à côté de la sortie, d'où
    # Duel.csproj la recopie à côté de Duel.exe. CUDA 13 range ses DLL dans bin\x64.
    $rel = Join-Path $batch 'build-cuda/Release'
    foreach ($d in @((Join-Path $CudaRoot 'bin'), (Join-Path $CudaRoot 'bin/x64'))) {
        Get-ChildItem $d -Filter 'cudart64_*.dll' -ErrorAction SilentlyContinue | Copy-Item -Destination $rel
    }
}
if ($Cpu -or $SkipCuda) {
    Reset-IfNotClangCl (Join-Path $batch 'build-cpu')
    Invoke-Checked 'configure RocketGPUBatch (CPU, clang-cl)' { cmake -S $batch -B (Join-Path $batch 'build-cpu') -G 'Visual Studio 17 2022' -A x64 -T ClangCL -DRGB_CUDA=OFF }
    Invoke-Checked 'build RocketGPUBatch (CPU)' { cmake --build (Join-Path $batch 'build-cpu') --config Release --parallel }
}

Write-Host ""
Write-Host "Natif prêt. Construire ensuite le C# (Bot.csproj recopie RocketGPUC.dll et les meshes)." -ForegroundColor Green
