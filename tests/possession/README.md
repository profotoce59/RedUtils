# Pertes de possession sans toucher : tests

Question posée : dans quelles situations sommes-nous trop lents ? On cherche les moments où notre
équipe se croit `Possessed` ou `Contested`, et où **la touche suivante est adverse** sans qu'aucun
de nos bots n'ait touché la balle entre-temps.

```powershell
./tests/possession/possession-stats.ps1 -Matches 40          # 40 matchs RocketGPU (CPU) contre Necto, puis analyse
./tests/possession/possession-stats.ps1 -Dir <dossier>       # ré-analyser une mesure
```

Résultats dans `../possession-stats/<date>-<label>/` :

- `summary.txt` : le rapport ;
- `scenarios.json` : chaque perte, avec ses instantanés ;
- un `.jsonl` par équipe et par match : les épisodes bruts.

## Adversaire : Necto dans le banc

`Duel/run-necto.ps1` fait jouer l'arbre de travail contre Necto (RLBotPack), sans le jeu. Le banc
reproduit en C# ce que fait `bot.py` de Necto (`Duel/Necto.cs`). Le réseau tourne dans le Python de
RLBotGUI, qui a torch (`Duel/necto/necto_server.py`). Voir `Duel/README.md`.

`./Duel/run-necto.ps1 -Smoke` contrôle le portage. Il rejoue les observations du banc dans le
vrai code de Necto (`necto_obs.py` + `rlgym_compat`) et compare les observations et les actions
choisies. Elles doivent être identiques.

## Traceur : `Bot/PossessionStats.cs`

Il est inerte sans la variable `REDBOT_POSSESSION_STATS`, que le script pose. Chaque bot publie son
intent, son action et son rôle sur un tableau partagé par l'équipe. La voiture de plus petit index
tient le journal de l'équipe.

**Épisode** :

- **Ouverture :** premier tick, depuis la dernière touche, où l'état stabilisé ET l'état brut
  sont `Possessed` ou `Contested`.
- **Fermeture :** à la touche suivante, avec le résultat `nous` ou `eux` (perte).
- **Abandon :** un engagement abandonne l'épisode en cours.

Ce qui est relevé :

- **À l'ouverture :**
  - états stabilisé et brut, ETA des deux équipes ;
  - balle ;
  - chaque voiture : distance, vitesse, angle vers la balle, boost, ETA, et pour les nôtres
    l'intent, l'action et le rôle ;
  - l'attaquant (celui qui se déclare `Attacker`).
- **Pendant l'épisode :**
  - temps passé dans chaque état ;
  - intents et actions de l'attaquant ;
  - distance minimale de chacune de nos voitures à la balle ;
  - si l'attaquant a quitté le sol.
- **À la touche :**
  - qui touche, et où ;
  - distance de l'attaquant au point de touche.
- **Pour une perte :** trois instantanés complets (balle et voitures : position, vitesse, rotation,
  vitesse angulaire, boost) :
  - `snap0` : à l'ouverture ;
  - `snapPre` : environ 1 s avant la touche adverse ;
  - `snapTouch` : à la touche.

**Point de vue bleu** : les instantanés et les positions sont ramenés au point de vue de l'équipe
bleue. Notre but est en −y ; si nous étions orange, tout est tourné de 180° autour de z. Ils
servent tels quels de départs en state setting.

## Analyse : `analyze.py`

**Ce qui est mis à part :**

- les épisodes d'engagement (moins de 1 s après le coup d'envoi, ou attaquant encore en `Kickoff`) ;
- les **suites de perte** : l'adversaire, qui vient de prendre la balle, la retouche dans les
  0,5 s, par exemple en dribble. Ce n'est pas une nouvelle perte.

**Cause probable** d'une perte. Les règles sont testées dans l'ordre :

| Cause | Règle |
|---|---|
| 50/50 perdu | attaquant à moins de 350 uu du point de touche adverse |
| contact raté | attaquant passé à moins de 220 uu de la balle pendant l'épisode |
| balle en l'air, pas jouée | touche adverse à plus de 300 uu de haut, attaquant resté au sol |
| course perdue : plus lent que notre ETA | attaquant parti sur la balle, touche adverse plus de 0,15 s après notre ETA prévue |
| course perdue : adversaire plus rapide que prévu | attaquant parti sur la balle, adversaire arrivé avant notre ETA |
| détour trop long | attaquant en `Drive→Contour` / `Drive→GoalSide` / `Drive→RepliSave` |
| parti chercher du boost | `GetBoost` ou détour `+Boost` |
| en placement | `Arrive→BackupPos`, `Couverture`, `Drive→Shadow`, `Rotation` |

**Le rapport donne aussi :**

- le taux de perte par situation au début de l'épisode : état, avance d'ETA, hauteur et zone de la
  balle, mur, dernière touche, orientation, distance, vitesse et boost de l'attaquant, intent ;
- les causes croisées avec l'état et la hauteur de balle ;
- les pertes où nous nous croyions le plus en avance.

## Rejouer les pertes dans le vrai jeu : `select_cases.py`, `state_setting_necto.py`

Le banc tourne contre un portage de Necto dans RocketGPU. Pour vérifier une perte contre le vrai
Necto, dans Rocket League, on rejoue une cinquantaine de cas par state setting.

**1. Choisir les cas** (déjà fait : `cases_jeu.json`, 50 cas, graine 1) :

```powershell
python tests/possession/select_cases.py ../possession-stats/<mesure> --n 50 --seed 1
```

Le tirage est stratifié par cause, avec au moins 2 cas par cause. Il écarte les instantanés avec
une voiture démolie et les pertes trop rapides (moins de 0,4 s entre l'ouverture et la touche).

**2. Préparer le match dans RLBotGUI :**

- 2v2 : nos deux bots (`Bot.cfg`) en **bleu**, deux **Necto** en **orange** ;
- Extra : **Enable State Setting** coché, temps illimité ;
- lancer le match et laisser passer le premier engagement.

**3. Lancer le script** (avec le Python de RLBotGUI, qui a `rlbot`) :

```powershell
& "$env:LOCALAPPDATA\RLBotGUIX\Python311\python.exe" tests/possession/state_setting_necto.py
#   --snap pre      départ ~1 s avant la touche de Necto (défaut : début de l'épisode)
#   --repeat 3      chaque cas 3 fois
#   --only J07,J12  seulement ces cas
#   --timeout 4     secondes de jeu max par essai
```

Pour chaque cas, le script :

- attend que le jeu tourne (round actif, pas d'engagement en cours) ;
- pose la balle et les 4 voitures : nos voitures sur les index bleus, Necto sur les orange ;
- note qui touche en premier : `nous`, `eux`, `personne` (délai dépassé) ou `but nous` / `but eux`.

Un cas dure 1 à 4 s. Un but ajoute le temps du replay et de l'engagement. Compter environ 5 min
pour les 50 cas.

**Résultats :** dans `../possession-stats/jeu-<date>/` :

- `results.csv` : un essai par ligne ;
- `summary.txt` : bilan par cause.

Dans le banc, Necto touchait en premier dans **tous** ces cas. Le taux `nous` mesure donc l'écart
entre le banc et le jeu, ou l'effet d'une modification.

**Limites :**

- les instantanés n'ont ni l'état des pads, ni le saut et le flip réellement disponibles : les
  voitures sont posées avec saut et flip disponibles ;
- nos bots repartent sans leur action en cours ;
- Necto garde l'action qu'il avait choisie avant le state setting jusqu'à sa décision suivante
  (au plus 8 ticks).

Le résultat d'un cas n'est donc pas celui du match. C'est une situation de départ reproductible.
