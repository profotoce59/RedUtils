# Duel — ancienne contre nouvelle version, sans le jeu

Fait jouer deux versions du bot l'une contre l'autre dans [RocketGPU](https://github.com/thecosmicskye/RocketGPU),
plusieurs matchs à la fois dans un seul `BatchSim` CUDA, puis rend un verdict statistique. Mode
d'emploi côté Claude : le skill `/duel` (`.claude/skills/duel/SKILL.md`).

```powershell
./native/build-native.ps1                 # une fois : RocketGPU (CPU + CUDA), stub RLBot, meshes
./Duel/run-duel.ps1 -Smoke                # 2 matchs de 30 s
./Duel/champion.ps1 init                  # champion de départ = HEAD
./Duel/champion.ps1 calibrate             # A/A : variance du bot, durée d'une vague
./Duel/run-duel.ps1 -Note "ma modif" -Promote   # arbre de travail contre le champion
```

La boucle complète (TODO → modification → duel → promotion ou annulation) est le skill
`/todo-duel`.

## Contre Necto

```powershell
./Duel/run-necto.ps1 -Smoke               # 2 matchs de 30 s + contrôle du portage de l'observation
./Duel/run-necto.ps1 -Matches 40          # arbre de travail contre Necto
```

Necto (RLBotPack, bot RLGym) remplace l'ancienne version (`--necto-model`, `--necto-python`,
`--necto-server`). Il faut que Necto soit installé dans RLBotGUI : le script prend son
`necto-model.pt` et le Python de RLBotGUI, qui a torch.

- **Code reproduit.** `Necto.cs` reprend en C# tout ce que fait `bot.py` autour du réseau :
  - décodage façon `rlgym_compat` (`on_ground` tolérant 6 ticks, `has_flip` = pas de double saut) ;
  - observation de `necto_obs.py`, avec ses particularités (minuterie de démo qui boucle, minuteries
    de pads) ;
  - une décision tous les 8 ticks, appliquée 7 ticks plus tard ;
  - engagement codé en dur.
- **Réseau.** Seul le réseau TorchScript tourne en Python (`necto/necto_server.py`). Il est appelé
  une fois par tick du banc avec les observations en attente de tous les matchs, une observation à
  la fois, comme dans RLBot.
- **Contrôle.** `-Smoke` vide l'état et les observations d'une voiture Necto (`DUEL_NECTO_DUMP`).
  `necto/check_obs.py` les rejoue dans le vrai `necto_obs.py` + `rlgym_compat` et compare les
  observations et les actions du réseau. Mesuré : écart max 1e-5, 0 action différente sur environ
  600 décisions.
- **Écart connu.** L'engagement codé en dur démarre à la fin du compte à rebours. Le banc annonce
  `IsKickoffPause` pendant le compte à rebours ; pris tel quel, la séquence (1,4 s) défilerait
  voiture bloquée.
- **Résultats.** Le bilan se lit comme un duel, Necto à la place du champion. Rien n'est promu ni
  écrit dans l'historique.

## Champion

Le **champion** est la meilleure version validée. C'est un build et l'instantané de sources qui l'a
produit, rangés dans `../duel-builds/` (hors dépôt, rien n'est committé). `champion.ps1` gère :

- `show` : champion, calibration, historique ;
- `init` : champion de départ ;
- `status` : arbre de travail comparé au champion ;
- `restore -Files …` : annuler un candidat rejeté ;
- `calibrate` : duel A/A ;
- `promote -Results <dossier>` : promotion manuelle ;
- `clean` : supprimer les vieux instantanés.

Chaque duel est consigné dans `../duel-builds/champion/history.jsonl`.

## Comment les bots tournent sans RLBot

```
            Duel.exe (un seul processus)
 ┌──────────────────────────────────────────────────────────┐
 │  BatchSim RocketGPU (CUDA)   env 0 │ env 1 │ … │ env N-1 │  ← un pas pour tous les matchs
 │        ▲ commandes      états ▼                          │
 │  Match e (thread du pool)                                │
 │   ├─ paquet GameTickPacket (flatbuffer RLBot v4)         │
 │   ├─ prédiction de balle (RocketGPU CPU, anneau 6 s)     │
 │   ├─ ALC « ancienne »  Bot.dll + RedUtils.dll  ×k bots   │
 │   └─ ALC « nouvelle »  Bot.dll + RedUtils.dll  ×k bots   │
 │  RLBotDotNet (partagé) ──DllImport──▶ RLBotCoreStub.dll  │
 └──────────────────────────────────────────────────────────┘
```

- **Aucune modification des bots.** `RLBotDotNet.Bot.GetFieldInfo()` et `GetBallPrediction()` ne sont
  pas virtuelles : elles appellent `RLBot_Core_Interface.dll`. Le banc redirige ce `DllImport` vers
  `RLBotCoreStub.dll`, qui renvoie les flatbuffers du match en cours (contexte par thread). Le banc
  appelle ensuite `bot.GetOutput(paquet)` lui-même, comme le ferait `BotManager`. Les anciennes
  versions archivées tournent donc telles quelles.
- **Un AssemblyLoadContext par version et par match.** RedUtils garde l'état du jeu dans des
  `static` (`Ball`, `Field`, `Game`). Chaque contexte a sa propre copie, donc ses propres statiques.
  `RLBotDotNet` et `FlatBuffers` sont partagés, pour que le paquet construit par le banc soit du
  même type que celui attendu par les bots.
- **Natifs du bot.** Chaque version charge `RocketGPUC.dll` (ou `RocketSimC.dll` avant RocketGPU)
  depuis **son** dossier. `run-duel.ps1` les y dépose : sans elle, la recherche de frappe d'une
  version serait coupée sans bruit.
- **Prédiction de balle.** RLBot ignore les voitures, le banc aussi : une arène RocketGPU CPU sans
  voiture par match. Tant que personne ne touche la balle, la trajectoire réelle suit exactement la
  prédiction (même moteur) : l'anneau glisse d'un tick, et un seul tick est simulé. On ne recalcule
  les 720 ticks qu'au contact.

## Déroulé d'un match

Il reproduit ce qu'un bot voit dans RLBot :

- compte à rebours de 3 s (`IsRoundActive` faux, voitures bloquées par RocketGPU) ;
- pause d'engagement jusqu'au premier contact (`IsKickoffPause`) ;
- horloge qui ne tourne qu'ensuite ;
- but : nouvel engagement, pads conservés ;
- fin à 0:00, ou prolongation en but en or avec `--overtime`.

Positions d'engagement tirées par RocketGPU. Toutes les voitures sont des Octane. Le banc nomme la
1re voiture de chaque équipe `MyBot` (c'est ce nom qui active `ShotSearch`) et la 2e `MyBot (2)`.

**Paires.** Le match 2p met l'ancienne version en bleu, le match 2p+1 en orange, avec la même graine
d'engagement. Le verdict est calculé sur les paires : l'avantage d'un côté ou d'une position de
départ s'annule.

## Test séquentiel : vagues, taux de variance, arrêt

Une **vague** = `--wave` matchs joués ensemble (défaut 10 = 5 paires : 5 matchs avec le candidat en
bleu, 5 en orange). La mesure est l'écart de buts par match (candidat − champion). Sa variance
est estimée sur les paires : c'est le **taux de variance** (écart-type par paire). La **précision**
obtenue est la demi-largeur de l'IC95. Après chaque vague, à partir de `--min-matches` :

| Condition | Verdict |
|---|---|
| IC99 entièrement > 0 / < 0 (regard intermédiaire, arrêt anticipé) | `BETTER` / `WORSE` |
| demi-largeur IC95 ≤ `--precision`, écart non significatif | `EQUIVALENT` |
| plafond `--max-matches` ou budget `--max-minutes` atteint | test final à 95 % : `BETTER`, `WORSE` ou `INCONCLUSIVE` |

Regarder après chaque vague au seuil 95 % finirait par donner une victoire par hasard. Les regards
intermédiaires exigent donc 99 %. Le budget temps arrête avant une vague qui le dépasserait.

**Décision** : `--accept better` → `PROMOTE` seulement sur `BETTER`. `--accept noninferior` →
`PROMOTE` si la borne basse de l'IC dépasse −`--margin`. Le rapport donne aussi l'**écart minimal
détectable** (2,8 × écart-type / √paires) : ce que ce duel pouvait voir. La calibration A/A
(`champion.ps1 calibrate`) permet de l'annoncer avant le duel.

Sorties dans `duel-results/<date>-<note>/` :

- `summary.txt` ;
- `results.json` (options, vagues, matchs, coûts) ;
- `note.txt`, `changes.txt`, `candidate.patch` : ce qui était testé ;
- `bots.log`, avec `--bot-logs`.

Les deux dernières lignes de `run-duel.ps1` sont stables : `RESULTATS <dossier>` et
`DECISION <décision> <verdict>`.

## Limites connues (les mêmes pour les deux versions)

- Pas de replay après un but. Fin exactement à 0:00. Pas de latence d'entrée : la commande calculée
  au tick t s'applique au pas t → t+1.
- `ShotSearch` est asynchrone : son résultat arrive après un nombre de ticks qui dépend de la vitesse
  du banc. `--max-speed 1` colle au temps réel.
- Le rendu, le quick chat et le state setting des bots sont ignorés. Un bot qui fait du state
  setting en match fausserait le duel.
- Le goulot d'étranglement est le calcul des bots (C#), pas la physique. Le GPU sert surtout à ne
  jamais attendre la simulation. Au-delà de quelques dizaines de matchs simultanés, `--threads`
  (cœurs CPU) limite davantage que la carte. `--backend cpu` fait la même chose sans GPU.

## Fichiers

| Fichier | Rôle |
|---|---|
| `Program.cs` | options, calendrier, boucle en lock-step, rapport |
| `Match.cs` | déroulé d'un match, contacts, horloge, anneau de prédiction |
| `Packets.cs` | flatbuffers RLBot v4 : `GameTickPacket`, `FieldInfo`, `BallPrediction` |
| `BotHost.cs` | `AssemblyLoadContext` par version et par match, instanciation des bots |
| `Native.cs` | `RocketGPUBatch` (pointeurs de fonction), stub RLBot, prédiction (`RocketGPUC`) |
| `Stats.cs` | V/N/D, écart de buts et IC95 par paires, Elo, verdict |
| `Necto.cs` | adversaire Necto : observation, cadence, engagement (C#) et pont vers le réseau (Python) |
| `necto/necto_server.py`, `necto/check_obs.py` | réseau de Necto ; contrôle du portage de l'observation |
| `run-necto.ps1` | matchs de l'arbre de travail (ou d'une autre version) contre Necto |
| `run-duel.ps1` | duel champion / candidat : instantanés, builds Release hors dépôt, lancement, historique, promotion |
| `champion.ps1` | champion courant : init, status, restore, calibrate, promote, clean |
| `duel-common.ps1` | fonctions communes (versions, builds, natifs, registre du champion) |
| `../native/RocketGPUBatch/` | façade C de `BatchSim` + `rlbot_core_stub.cpp` |
