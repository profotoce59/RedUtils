# Lance GoToBot en mode chaindash puis le match RLBot, attend la fin des scénarios, arrête tout.
# Usage (depuis la racine du dépôt) : powershell -File tests/chaindashes/ChainDash/match/run_goto_match.ps1 [-TimeoutSec 600]
param([int]$TimeoutSec = 600)
$root = Resolve-Path "$PSScriptRoot/../.."          # tests/chaindashes
$repo = Resolve-Path "$PSScriptRoot/../../../.."    # racine du dépôt (.venv)
$exe = Join-Path $root "GoToBot/bin/Debug/net10.0/GoToBot.exe"
$results = Join-Path $root "ChainDash/results"
$before = Get-ChildItem $results -Filter "goto_chaindash_*.csv" -ErrorAction SilentlyContinue | Select-Object -ExpandProperty FullName

$bot = Start-Process -FilePath $exe -ArgumentList "36970", "--chaindash" -WorkingDirectory (Join-Path $root "GoToBot") -PassThru -RedirectStandardOutput (Join-Path $results "goto_console.log") -RedirectStandardError (Join-Path $results "goto_console.err")
Start-Sleep -Seconds 2
$py = Join-Path $repo ".venv/Scripts/python.exe"
$match = Start-Process -FilePath $py -ArgumentList "-c", "from rlbot import runner; runner.main()" -WorkingDirectory $PSScriptRoot -PassThru

# Fin : la console de GoToBot affiche le résumé après le dernier scénario.
$t0 = Get-Date
while (((Get-Date) - $t0).TotalSeconds -lt $TimeoutSec) {
    Start-Sleep -Seconds 5
    if ((Get-Content (Join-Path $results "goto_console.log") -ErrorAction SilentlyContinue) -match "===== BILAN") { break }
    if ($bot.HasExited) { break }
}
Stop-Process -Id $match.Id -ErrorAction SilentlyContinue
Stop-Process -Id $bot.Id -ErrorAction SilentlyContinue
$new = Get-ChildItem $results -Filter "goto_chaindash_*.csv" | Where-Object { $before -notcontains $_.FullName } | Sort-Object LastWriteTime | Select-Object -Last 1
"RESULTATS $($new.FullName)"
