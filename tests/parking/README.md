# Se garer — tests

Manœuvre testée : `Park` / `ParkController` (`RedUtils/Actions/Park.cs`). S'arrêter sur une
position, nez dans une direction donnée, dans des tolérances (`ParkParams` : 100 uu, 10°, < 50 uu/s).
Le bot s'en sert pour ses placements (`Fixes.ParkPlacement`).

## 1. Banc hors jeu : `ParkBench`

```powershell
./tests/parking/park-bench.ps1                               # build (../parking-builds) + tous les scénarios
./tests/parking/park-bench.ps1 -Only poteau                  # filtre sur l'identifiant
./tests/parking/park-bench.ps1 -Trace cote-b120-d1500-dir-v0 # trace CSV tick par tick d'un scénario
```

Le script construit le banc hors du dépôt, dans `../parking-builds` (jamais `Bot/bin`). Il faut
`native/RocketGPUC/build/Release/RocketGPUC.dll` et les meshes (`native/build-native.ps1`).

Le banc fait tourner `ParkController` seul, à 120 Hz, dans une arène RocketGPU CPU neuve par
scénario, avec la balle garée dans le coin le plus éloigné.

**Scénarios** : 5 cibles typiques (`milieu`, `couverture` devant notre but, `poteau`, `cote` près
d'un mur latéral, `soutien`) × 6 relèvements (0° = derrière la cible, sur la ligne d'arrivée) ×
3 distances (700, 1500, 2600) × 3 caps de départ (`vers` la cible, `dir` = déjà dans la direction
voulue, `contre` = à contresens) × 3 vitesses (0, 1200, 2300). Les départs hors du terrain sont
écartés, il en reste 621.

**Réussi** si la voiture est garée de façon continue pendant 0,25 s, mesuré par le banc et non par
le contrôleur : distance < 100 uu, écart de cap < 10°, vitesse < 50 uu/s, au sol. Le délai est de 8 s.

**Rapport** (`summary.txt`, `results.csv`) : taux de réussite et temps médian / p90, par cible,
vitesse, distance, relèvement et cap de départ, puis les pires échecs.

## 2. En match : `placement-stats.ps1`

```powershell
./tests/parking/placement-stats.ps1 -Label avant   # 10 matchs RocketGPU (CPU), arbre de travail contre le champion
./tests/parking/placement-stats.ps1 -Dir <dossier> # ré-agréger une mesure
```

Le script pose `REDBOT_PLACEMENT_STATS`. Le traceur `Bot/PlacementStats.cs` du candidat écrit alors
une ligne par **épisode de placement** : intents `Couverture`, `Arrive→Couverture`,
`Arrive→BackupPos`, `Drive→Shadow`, `Rotation`, même cible à 800 uu près. Sans la variable, le
traceur est inerte, en jeu comme en duel.

| Mesure | Définition |
|---|---|
| atteint % | épisodes où la voiture est passée à moins de 250 uu de la cible |
| entrées rapides | entrées dans la zone de 250 uu à plus de 1000 uu/s (elle ne s'y arrêtera pas) |
| dépassements | ressortie à plus de 500 uu alors que la cible a bougé de moins de 300 uu depuis l'entrée |
| garé % | part du temps de placement passée dans la zone à moins de 300 uu/s |
| à tourner % | part du temps hors de la zone après l'avoir atteinte, cible immobile |
| cap garé | écart moyen de cap avec « vers la balle », sur les ticks garés |

Résultats dans `../parking-stats/<date>-<label>/summary.txt`.
