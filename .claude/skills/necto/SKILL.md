---
name: necto
description: Fait jouer le bot contre Necto (bot RLGym du RLBotPack) dans RocketGPU, sans le jeu, et mesure les pertes de possession sans toucher (on est Possessed ou Contested, et c'est l'adversaire qui touche la balle ensuite) : taux de perte par situation, causes probables (course perdue, plus lent que notre ETA, 50/50 perdu, contact raté…), et export des pertes en instantanés réutilisables en state setting. À utiliser pour « joue contre Necto », « où est-ce qu'on est trop lents », « mesure les pertes de possession », « relance le banc Necto », « compare les pertes avant/après ma modif ».
---

# Banc Necto : pertes de possession sans toucher

Le banc `Duel/` fait jouer l'arbre de travail (ou une autre version) contre **Necto**, en 2v2,
dans RocketGPU. Le traceur `Bot/PossessionStats.cs` note chaque épisode Possessed/Contested et son
issue. `tests/possession/analyze.py` en fait un rapport. Détails :

- `tests/possession/README.md` : définitions, causes, instantanés ;
- `Duel/README.md`, section « Contre Necto » : comment Necto tourne dans le banc.

Ce banc **ne valide rien** : la validation d'un changement reste le duel contre le champion
(skills `duel` / `todo-duel`). Il sert à **trouver** où on perd la balle, et à **vérifier** qu'un
changement réduit bien les pertes qu'il visait.

## Lancer

```powershell
./tests/possession/possession-stats.ps1 -Matches 40 -Label <nom>   # 40 matchs contre Necto + analyse
./tests/possession/possession-stats.ps1 -Dir <dossier>             # ré-analyser une mesure existante
./Duel/run-necto.ps1 -Smoke                                        # 2 matchs de 30 s + contrôle de fidélité de Necto
```

- Par défaut : arbre de travail (`-New working`), backend CPU, 10 arènes en parallèle, matchs de
  5 min. 40 matchs prennent environ 15 à 20 minutes. Lance en arrière-plan (`run_in_background`) et
  attends la notification.
- `-New champion`, une réf git ou un dossier de build mesurent une autre version. Une version sans
  `Bot/PossessionStats.cs` ne produit aucun épisode, et le script échoue à l'analyse.
- Résultats :
  - `../possession-stats/<date>-<label>/summary.txt` : le rapport ;
  - `scenarios.json` : chaque perte avec 3 instantanés, au point de vue bleu ;
  - les matchs eux-mêmes : `duel-results/<date>-necto-…`.

### Dans le vrai jeu (50 cas de perte en state setting)

Romain lance un match 2v2 dans RLBotGUI : nos deux bots en bleu, deux Necto en orange, **Enable
State Setting** coché, temps illimité. Ensuite :

```powershell
& "$env:LOCALAPPDATA\RLBotGUIX\Python311\python.exe" tests/possession/state_setting_necto.py   # --snap pre | --repeat 3 | --only J07,J12
python tests/possession/select_cases.py ../possession-stats/<mesure> --n 50                     # retirer d'autres cas
```

- Les cas viennent de `tests/possession/cases_jeu.json` : 50 pertes du banc, toutes des pertes là-bas.
- Le script donne qui touche en premier, par cas et par cause, dans
  `../possession-stats/jeu-<date>/`.
- C'est Romain qui le lance : il faut le jeu ouvert. Détails et limites :
  `tests/possession/README.md`.

## Prérequis

- **Necto installé dans RLBotGUI** (RLBotPack). Le script prend `necto-model.pt` dans
  `%LOCALAPPDATA%\RLBotGUIX\RLBotPackDeletable\RLBotPack-master\RLBotPack\Necto\Necto` et le Python
  de RLBotGUI (`%LOCALAPPDATA%\RLBotGUIX\Python311\python.exe`), qui a torch. Sinon : `-NectoDir`,
  `-Python`.
- **Natifs** : `native/RocketGPUBatch/build-cpu/Release/RocketGPUBatch.dll` et
  `native/RocketGPUC/build/Release/RocketGPUC.dll`. Sinon, c'est Romain qui lance
  `./native/build-native.ps1`.
- **Builds.** Les versions sont construites en Release dans `../duel-builds/`, le banc dans
  `Duel/bin/Release`. Jamais `Bot/bin`. Invoquer ce skill revient à demander ces builds.
- **Git en lecture seule** : pas de commit, pas de branche, pas de tag.

## Lire le rapport

1. **Bilan des matchs**, dans la sortie : V/N/D et buts contre Necto. « champion » y désigne Necto.
2. **`summary.txt`** :
   - taux de perte global, hors engagements et hors suites de perte (Necto qui retouche en dribble) ;
   - **causes probables** ;
   - **lenteur** : retard médian de notre arrivée sur notre ETA prévue ;
   - **taux de perte par situation** : état, avance d'ETA, hauteur et zone de la balle, orientation,
     distance, vitesse et boost de l'attaquant, intent ;
   - causes croisées ;
   - pertes les plus surprenantes.
3. **Comparer deux mesures** (avant/après un changement) : mêmes réglages, 40 matchs chacune.
   Compare les **taux** (pertes / épisodes) des lignes visées par le changement, pas les nombres
   bruts : le nombre d'épisodes dépend du jeu. Un écart de quelques points sur quelques centaines
   d'épisodes reste dans le bruit. Dis-le plutôt que de conclure.

## Contrôle de fidélité

Après toute modification de `Duel/Necto.cs`, de `Duel/necto/` ou de la construction des paquets
(`Duel/Packets.cs`, `Duel/Match.cs`), relance `./Duel/run-necto.ps1 -Smoke`. Il doit finir sur
« Observation identique à celle de Necto » (0 action différente). Sinon, Necto ne joue plus comme
dans RLBot et les mesures ne valent rien.

## Mesure de référence

| Date | Version | Matchs | Score | Épisodes analysés | Taux de perte |
|---|---|---|---|---|---|
| 2026-12-06 | champion#1 (Park) | 40 | 0 V / 40 D, 32–705 | 2515 | 55,8 % (Contested 59,8 %, Possessed 19,4 %) |

Candidats déjà mesurés (tous rejetés en duel contre le champion) :

| Piste | Duel contre champion#1 | Contre Necto | Taux de perte |
|---|---|---|---|
| Balle en l'air : viser le rebond (`Drive→Balle` + approche `Fifty`) | −0,10 [−1,07 ; +0,87], non concluant | 33–702 | 54,2 % (rebond 56,3 % contre 57,6 %) |
| Contested au contact : `Fifty` tout de suite | **−1,60** [−3,07 ; −0,13] à 99 %, régression | 41–707 | 53,5 % (contacts ratés 20,3 % contre 17,9 %) |
| ETA d'un adversaire en l'air en ligne droite | **−2,85** [−4,60 ; −1,10] à 99 %, régression | 30–675 | 54,0 % (« plus lent que notre ETA » 41 % contre 32 %) |
