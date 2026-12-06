---
name: chaindash
description: Boucle d'imitation du chaindash de Titan (saut + boost, bascule, dodge avant-gauche, puis dashes alternés sur les roues avant, sans saut) hors du jeu. Rejoue en parallèle, dans RocketGPU, les scénarios extraits des replays de Titan, avec le même contrôleur que le bot en jeu (RedUtils/Actions/ChainDash.cs). Compare la trace du bot à celle de Titan phase par phase, corrige la logique pour s'en rapprocher, n'affine les réglages qu'ensuite, garde ou annule selon la ressemblance puis le score, et note chaque itération dans tests/chaindashes/ChainDash/JOURNAL.md. À utiliser pour « relance les tests chaindash », « ajuste le chaindash », « essaie ça sur le chaindash », « fais une itération », « cherche de meilleurs réglages ».
---

# Chaindash : reproduire la séquence de Titan

## L'objectif : IMITER Titan et ENCHAÎNER, pas optimiser un chrono

Le but n'est pas « aller vite par n'importe quel moyen », mais **reproduire le mouvement de Titan**
: le même enchaînement de phases, les mêmes attitudes, le même rythme. **Le premier critère est le
nombre de dashes enchaînés** : une version qui en fait 2 puis rate tout est mauvaise, même rapide.
Romain (5 déc. 2026) : peu importe que le bot aille plus ou moins vite, qu'il prenne trop de vitesse,
use trop de boost ou finisse par perdre le contrôle. On reproduit d'abord, on optimisera plus tard.
Le chrono ne sert qu'à départager deux versions qui **enchaînent autant** et **ressemblent déjà**
à Titan.

**Ce qui est interdit** : lancer une recherche aléatoire sur des plages larges et garder ce qui
sort. La 1re itération l'a fait et a produit un « speedflip » : un dodge en montée, du boost, puis
un vol plané en tonneau. C'est plus rapide sur le papier, mais ce n'est pas un chaindash, et c'est
inutilisable en jeu. Romain l'a rejeté. Toute modification part de la séquence ci-dessous.

### La séquence de Titan

Décrite par Romain en regardant le replay, puis vérifiée frame par frame sur le coup d'envoi 2875 et
le cas de jeu 5325. Le script de vérification est rappelé plus bas.

Repères pour lire la suite :
- **Roulis** : + = toit vers la droite, côté droit en bas (« roues tournées vers la droite »).
- **Angle de dodge** : 0 = avant, −90 = gauche, +90 = droite.
- **Hauteur de roue** : 0 = au sol.

Ce que Romain voit dans le replay (5 déc. 2026) : **un tout petit saut, ≈ 9 de boost en penchant le
nez vers l'avant, puis la voiture tourne vers la droite, fait un air roll avant de toucher le sol
tout en redressant le nez, et lance son dodge. Elle fait un powerslide quand elle touche le sol.**
Le détail mesuré (2875, `titan_sequence.py`, colonnes `P` = powerslide et `wR wP wY` = vitesses de
roulis, tangage et lacet en °/s) :

**1. Départ arrêté : tout petit saut, PAS de boost à la montée, nez qui pique, bascule à droite.**
- Saut d'une seule frame (≈ 1-4 ticks), vz ≈ +300, throttle et steer à fond à droite au départ,
  vitesse ≈ 60 uu/s seulement. Sommet z ≈ 86 à t ≈ 0,43 s.
- Montée (0,10 → 0,30 s) : **roulis vers la droite** (jusqu'à +166 °/s, roulis +19°), nez qui pique
  (−90 °/s, jusqu'à −22° au sommet), léger lacet à droite. **Aucun boost.**
- Boost de t ≈ 0,33 à 0,63 s seulement (33 → 22 %, **≈ 9-10 de boost**), nez piqué : la voiture
  n'est qu'à ≈ 340 uu/s juste avant le dodge.

**2. Descente : air roll à droite en redressant le nez, puis dodge avant-gauche.**
- 0,43 → 0,60 s : **air roll vers la droite** (+107 °/s, roulis +31°) **et nez qui remonte**
  (+115 °/s, de −22° à −10°).
- Dodge **avant-gauche (stick diagonal 45°)** à t ≈ 0,63 s, **z ≈ 64, vz ≈ −200, roulis +31°,
  nez −10°**, avec **powerslide** ; ≈ 0,15 s avant l'impact. 340 → 846 uu/s.
- Cancel plein après le dodge : la rotation du dodge ramène le roulis de +31 à −21° au contact.

**3. La chaîne : sur les roues avant, un dash dès que la voiture quitte le sol.**
- Pendant toute la chaîne : **z ≈ 26-29, vz ≈ 0, nez ≈ −10° (−4 à −14)**, roulis qui balance de
  ±22°. Les roues avant au sol, l'arrière du côté penché touche (contact à 3 roues = dodge rendu).
- **Powerslide** à presque chaque contact / dodge (pas en continu). Throttle à fond la plupart du
  temps, **plus de boost** après l'entrée.
- Sur 2875 : **8 dashes en 0,87 s** (0,63 → 1,50 s), côtés **G D D G D G G D**, un dash toutes les
  0,10 à 0,13 s, 846 → 1090 → 1518 → 1899 → 2010 → 2264 → 2300. **Les côtés n'alternent pas
  strictement** : le dodge part du côté opposé à la pente quand la voiture est nettement penchée
  (≈ ±20°), sinon dans le sens où elle roule. Il amplifie le balancement.
- Stick : diagonal 45° la plupart du temps, **purement latéral (90°)** par moments, surtout à haute
  vitesse (1,17 s sur 2875, 0,17 s sur 5325) : pas de couple de tangage, le nez ne pique pas.
  **Une fois à 2300, Titan continue la chaîne en dashes quasi exclusivement latéraux (85-105°)**,
  un toutes les 0,1-0,15 s (2875 et 669 prolongés, 1,4 → 2,5 s).
- En jeu ouvert (5325), la chaîne démarre sans le grand saut. Titan **saute au moment où la
  voiture retombe** (vz −400), reste à z ≈ 25-28, et dodge 3 frames plus tard.
- ⚠ Dans le replay, un dodge relancé juste après le reset **garde `dodge_active` à 1**. Il ne se
  voit qu'au changement de `dodge_torque` ou au saut de vitesse. `titan_sequence.py` le détecte
  depuis le 5 déc. 2026 ; avant, il manquait des dodges (0,83 s sur 2875).

**Ce que dit la physique** (RocketSim `Car.cpp`, RocketGPU, `rglab.py`) :
- **RocketGPU reproduit la chaîne de Titan** quand on lui rejoue l'état de Titan en vol (t = 0,60)
  et ses entrées : 7 dodges rendus d'affilée, z/nez/roulis/vitesse à quelques unités près
  (`tests/chaindashes/ChainDash/lab/titan_replay.py`). La physique n'est donc pas en cause, seule la politique l'est ;
- le **contrôle aérien est coupé dès qu'une roue touche** ; sur les roues avant, seul le couple du
  dodge tourne la voiture et le stick de tangage ne sert qu'au cancel (`× (1 − |pitch|)`) ;
- le dodge n'est rendu qu'à **3 roues** (`isOnGround`) ; un dodge en montée ou à plus de ≈ 35 uu
  fait planer la voiture : la vitesse verticale n'est amortie qu'entre 0,15 et 0,21 s de flip
  (`FLIP_Z_DAMP_START/END`). On ne peut donc pas relancer bas depuis un sol plat (saut + dodge
  immédiat = la voiture monte) : il faut, comme Titan, sauter quand la voiture retombe ;
- au sol avec throttle, une voiture à 2300 **garde** sa vitesse : un dash à 2300 ne sert qu'à tenir
  la chaîne, et un dash diagonal à cette vitesse fait pivoter la voiture (lacet de 70° sur 1620) ;
- après chaque dodge : **cancel plein ≈ 2-4 ticks, puis stick de tangage réglé sur le nez
  (≈ −11°)** ; sans ça le nez pique, la suspension avant soulève la voiture et la chaîne casse ;
- **dash diagonal depuis une voiture presque à plat** (3e dash de chaque coup d'envoi) : il ne
  tient que si la voiture a déjà commencé à basculer du côté du dash (≥ +0,5°) avec le nez ≥ −12° ;
  dashé dès le décollage, le nez pique et la voiture décolle. C'est lui qui donne la vitesse de Titan
  (+450-500 uu/s contre +120-150 en latéral). Outils : `tests/chaindashes/ChainDash/lab/restate.py` (repose RocketGPU
  dans l'état d'une trace du banc, exact) et `dash3.py` (grille depuis cet état) ;
- **throttle à fond** compte (throttle 0 : 4-5 dodges sur 9 en rejouant Titan) ; **powerslide en
  continu nuit** (2/9), celui de Titan, ponctuel, aide un peu.

### Critère de ressemblance : on le vérifie AVANT de regarder le score

Une version ne compte que si sa trace montre la séquence de Titan, sur un départ arrêté (2875) et
sur un cas de jeu (5325) :

| Point | Titan | Tolérance |
|---|---|---|
| Entrée (départ arrêté) | petit saut, nez qui pique + bascule à droite, boost au sommet, air roll + nez qui remonte, dodge avant-gauche en descente | même ordre ; z au dodge ≤ 70 et vz < 0 |
| Hauteur pendant la chaîne | 26-29 | z max ≤ 35 entre deux dashes |
| **Dashes enchaînés sans saut** (critère n° 1) | 7 sur 2875, 3 sur 5325 | le plus possible ; jamais moins que l'itération précédente |
| Côtés | selon le balancement (G D D G D G G D) | opposé à la pente si penchée, sinon sens du roulis |
| Rythme | 12-16 ticks | ≤ 25 ticks |
| Attitude au dash | nez −4 à −14°, roulis ±15-25° | même signe, même ordre de grandeur |
| Arrivée | sur les roues | jamais sur le toit ni en plein flip planant |

Ce critère passe avant le chrono. Une version plus rapide qui ne le respecte pas est **rejetée**.

Ce skill est le mode d'emploi d'**une itération**. Romain va le relancer souvent : chaque
itération repart du journal (`tests/chaindashes/ChainDash/JOURNAL.md`) et y ajoute son entrée.

Contexte complet : `tests/chaindashes/ChainDash/README.md` (extraction, scénarios, mesure d'arrivée).

## Les pièces

| Pièce | Rôle |
|---|---|
| `RedUtils/Actions/ChainDash.cs` | **seule pièce du dépôt principal**, utilisable par n'importe quel bot : `ChainDashParams` (réglages, défauts = valeurs retenues), `ChainDashController` (logique pure, ne lit que ce que le paquet RLBot donne), action `ChainDash` |
| `tests/chaindashes/` | **tout le reste** (tests) : |
| ├ `ChainDash/` | scénarios, scripts Python, `lab/`, `JOURNAL.md`, `README.md`, sorties `bench/` et `results/` |
| ├ `ChainDash/params.json` | réglages essayés ; lus par le banc **et** par GoToBot. Absent : défauts du code |
| ├ `ChainDashBench/` | banc hors jeu : une arène RocketGPU par scénario, toutes en parallèle |
| ├ `GoToBot/` + `--chaindash` | validation en jeu (entrée VS Code « GoToBot : ChainDash ») ; `ParamsIO.cs` (plages de recherche, params.json) et `Scenario.cs`, partagés avec le banc |
| └ `replays_titan/`, `state_setting_chaindash.py` | replays sources ; départs écrits à la main (« GoToBot : ChainDash (manuel) ») |

**Une version gardée passe dans les défauts du code** (`ChainDashParams`), pas seulement dans
`params.json` : un bot qui fait `new ChainDash(cible)` n'utilise que les défauts.

## Règles

- **Git en lecture seule** (CLAUDE.md) : ni commit, ni push, ni branche.
- **Builds.** Invoquer ce skill, c'est demander le build du **banc**, et seulement lui, hors du
  dépôt (`--artifacts-path ../chaindash-builds`). Annonce-le dans ton premier message. Jamais
  `Bot/bin` ni `GoToBot/bin`. GoToBot, c'est Romain qui le compile, pour la validation en jeu.
- **Natifs.** Il faut `native/RocketGPUC/build/Release/RocketGPUC.dll` et
  `native/collision_meshes/soccar/*.cmf`. S'ils manquent, Romain lance la tâche VS Code
  « rocketgpu: build natif (sans CUDA) » (`native/build-native.ps1 -SkipCuda`). Ne la lance pas
  toi-même.
- **Ne pas adoucir le test.** Pour rendre un score meilleur, on ne touche pas à :
  - la mesure d'arrivée, le score (`RunResult.Score`), les poids (`Sim.Weight`) ou la tolérance latérale ;
  - les timeouts, ni la liste des scénarios ;
  - le nombre ou la graine des départs générés (32, graine 12345).

  Si l'un d'eux est faux, c'est une décision à part. On la propose à Romain, et toutes les
  références doivent ensuite être recalculées.
- **Un changement de logique à la fois**, comme pour les duels : sinon on ne sait pas lequel a joué.
- **Le bot principal n'utilise pas encore ChainDash.** Si une itération le branche dans `Drive` ou
  `Bot.cs`, ça devient un changement de comportement : mettre à jour STRATEGY.md et passer par
  `/todo-duel`.

## Une itération

### 0. Où en est-on ?

Lis la fin de `tests/chaindashes/ChainDash/JOURNAL.md` : dernier score, ce qui a été essayé, piste suivante. Lis
aussi `tests/chaindashes/ChainDash/params.json` s'il existe.

### 1. Construire le banc

```powershell
dotnet build tests/chaindashes/ChainDashBench/ChainDashBench.csproj -c Release --artifacts-path ../chaindash-builds
$bench = "../chaindash-builds/bin/ChainDashBench/release/ChainDashBench.exe"
```

À refaire après toute modification de `ChainDash.cs`. Un simple changement de `params.json` ne
demande pas de rebuild.

### 2. Mesurer l'état actuel

Toujours depuis la racine du dépôt (le banc y trouve `tests/chaindashes/ChainDash/`) :

```powershell
& $bench eval
```

Le banc joue les 16 scénarios de Titan et 32 départs générés, deux fois chacun :

- avec les réglages ;
- en **ligne de base** : mêmes réglages, `Enabled = 0`, donc conduite au sol avec boost, sans dash.

Toutes les simulations tournent en parallèle et l'ensemble prend quelques secondes.

Les deux dernières lignes sont stables : `SCORE <x> BASELINE <y>` puis `RESULTATS <dossier>`. Dans
le dossier : `summary.txt` (tableau par scénario), `results.csv` et `params.json`.

**Jeu ↔ banc.** Rocket League doit tourner à **120 FPS ou plus** : RLBot envoie un paquet par image,
à 60 FPS le bot tourne à 60 Hz (`dt` = 0,017 dans les traces en jeu) et la chaîne casse (banc
équivalent : `--ctl-every 2`). À 120 Hz, la trace en jeu colle au banc **sans latence** (écart RMS
0,4 sur 80 ticks). Les traces en jeu sont dans `tests/chaindashes/ChainDash/results/trace_<date>/`, au format du banc
(colonne `dt` en plus) ; `tests/chaindashes/ChainDash/lab/compare_titan.py` les lit aussi. **En jeu, chaque contact au sol dure
un tick de moins qu'au banc** (2 au banc → 1 en jeu, 1 → 0 : le dodge n'est pas rendu) : la mesure
qui compte est **`& $bench eval --min-contact 2`** (banc fidèle, il reproduit les essais en jeu
scénario par scénario). Une version ne se garde que si elle tient au banc fidèle. Pour la robustesse,
mesurer aussi avec un départ perturbé comme en jeu après le state setting :
`& $bench eval --start-dvz 2.5 --start-dv -9`.

**Tests longs : aller jusqu'au supersonique** (`--long`, depuis le 5 déc. 2026). Dans
`scenarios.json`, chaque cas s'arrête là où Titan atteint 2200 uu/s : un bot un peu en retard arrive
sous le supersonique, et une chaîne qui casse juste avant la cible passe inaperçue.
`& $bench eval --min-contact 2 --long` joue `tests/chaindashes/ChainDash/scenarios_long.json`
(`extend_scenarios.py` : cible repoussée de 1500 uu le long de la même direction, dans la limite de
la ligne droite que Titan a vraiment faite ; référence = son franchissement dans le replay ; jeu
ouvert allongé de 200-400 uu seulement) et des départs générés plus longs de 1500 uu. Colonnes
`tSS` / `titSS` : l'instant où le bot / Titan atteint 2200 ; ligne « supersonique atteint n/N »
par catégorie. **Le score long ne se compare qu'à un score long.** Les deux bancs comptent : une
version ne se garde que si elle ne recule ni sur le court ni sur le long. En jeu : entrée VS Code
« GoToBot : ChainDash (long, supersonique) ».

**Départs lancés : la robustesse** (`--moving`, depuis le 5 déc. 2026). Les scénarios de Titan sont
surtout des départs arrêtés. `& $bench eval --min-contact 2 --moving` joue
`tests/chaindashes/ChainDash/scenarios_moving.json` (`generate_moving.py`, graine 2026, 48 départs) : 400 à 2250 uu/s
en 4 tranches égales ; au sol (25), en atterrissage (14 : z 25-60, vz −500 à −100, nez et roulis
inclinés, rotation) ou en rebond de suspension (9) ; glissade ±12° ; cible à ±40° du nez, à
1000-3000 uu ; boost 0-100. Référence = idéal en ligne droite avec boost, pas de Titan ; comparer
surtout à la ligne de base (sans dash) et la colonne `dashes`. Comme `--long`, ce score ne se
compare qu'à lui-même, et **une version ne se garde que si elle ne recule ni sur le court, ni sur le
long, ni sur les départs lancés.** Ne pas régénérer le fichier pour faire mieux (graine et tirages
fixes, comme les 32 départs synth). En jeu : « GoToBot : ChainDash (départs lancés) » (la voiture
tient le throttle pendant qu'elle se pose).

**Départs écrits à la main** (`--manual`, depuis le 6 déc. 2026). Romain écrit ses départs dans
`tests/chaindashes/state_setting_chaindash.py` (`TEST_STATES`) et les joue en jeu (« GoToBot :
ChainDash (manuel) »). Au banc : `python tests/chaindashes/ChainDash/manual_to_bench.py` (à relancer
après chaque modification de `TEST_STATES`), puis `& $bench eval --min-contact 2 --manual`
(`scenarios_manuels.json`, référence = idéal en ligne droite avec boost). Ce score ne se compare
qu'à lui-même.

**Lire le score.** Il vaut temps ÷ temps idéal en ligne droite avec boost, moyenné avec le jeu
ouvert compté ×3.

- **< 1** : on bat un boost parfait en ligne droite. C'est ce que fait Titan en jeu ouvert
  (0,83 à 0,88).
- **SCORE < BASELINE** : les dashes rapportent quelque chose.
- La colonne `dashes` (enchaînés/total) dit si la mécanique se produit vraiment. **0 enchaîné =
  la voiture ne récupère pas son dodge**, et aucun réglage ne compensera ça.

### 3. Comparer à Titan, tick par tick

Toujours les deux mêmes cas de référence, **2875** (départ arrêté) et **5325** (jeu ouvert) :

```powershell
& $bench trace --id 2875
& $bench trace --id 5325
# subtr-actor-py est installé dans C:\Python315, côté utilisateur : pas de -I (il masque ce paquet)
& C:\Python315\python.exe -X utf8 tests/chaindashes/ChainDash/titan_sequence.py 892C16A8-2875 892C16A8-5325
```

**Rejouer Titan dans RocketGPU** (`tests/chaindashes/ChainDash/lab/`, même interpréteur) : `titan_replay.py` pose
l'état de Titan en vol (t = 0,60 s sur 2875) et rejoue ses entrées ; `policy_sim.py` fait tourner
une politique autonome depuis ce même état. Une règle de chaîne s'y valide avant d'être codée.

`titan_sequence.py` déroule le replay de Titan frame par frame : z, vz, vitesse, pitch, roulis,
boost, saut, dodge, hauteur de chaque roue, et direction de chaque dodge. Il a besoin de
`subtr-actor-py`, comme `extract_scenarios.py`. Mets la trace du bot en regard, **phase par
phase**, et remplis le tableau du critère de ressemblance.

`trace_<id>.csv` contient, à chaque tick :

- la phase du contrôleur, la position, la vitesse et `vz` ;
- le pitch et le roll en degrés ;
- `grounded`, `has_jumped`, `has_flipped`, `is_flipping` ;
- les entrées envoyées ;
- le compteur de dashes.

Analyse-le avec un petit script Python dans le scratchpad. Les questions à se poser :

- **Après un dodge, `has_flipped` revient-il à 0 ?** Sinon le contact n'a pas rendu le dodge.
  Regarder le roll et la hauteur au contact, et si `grounded` passe à 1.
- **Roll et pitch au contact** sont-ils proches de ceux de Titan (≈ 14° et ≈ −10°) ?
- **Écart entre deux dashes** : Titan ≈ 16 ticks. Beaucoup plus long : la voiture retombe trop
  haut ou trop tard.
- **Gain de vitesse par dash** : +370 à +440 chez Titan. Un dash qui fait perdre de la vitesse
  part dans la mauvaise direction ou trop tard.
- La phase `Drive` revient-elle souvent ? Si oui, la chaîne casse et le bot relance par un saut.

**Pour comprendre la mécanique elle-même**, hors du contrôleur : `tests/chaindashes/ChainDash/rglab.py` (ctypes sur
RocketGPUC). Il pose une voiture dans un état précis (hauteur, vz, pitch, roll), envoie des
entrées tick par tick et lit tout l'état, y compris `isOnGround`, `hasFlipped` et `isFlipping`. Il
sert à écrire de petites expériences dans le scratchpad, par exemple une grille d'attitudes avec une
politique « redash dès que le dodge est rendu ». Une fois la règle trouvée, on la traduit dans le
contrôleur avec les seules infos RLBot.

**Ce qu'on sait déjà de RocketGPU** (itération du 5 déc. 2026, détails dans le journal) :
- un dodge en montée, ou à plus de ≈ 35 uu, fait planer la voiture pendant le flip ;
- penchée à 14°, z ≈ 28, la voiture compte comme au sol : saut, pas dodge ;
- le dodge est rendu par 1 tick de contact, puis la voiture redécolle si elle bascule sur un côté ;
- Titan amorce sa chaîne par un **saut au moment où la voiture retombe** (vz −100 à −600), pour
  rester à z ≈ 25-28.

### 4. Ajuster, une seule chose, vers Titan

**La règle** : chaque changement rapproche une phase précise de la séquence de Titan. On dit
laquelle, et ce que la trace doit montrer ensuite.

**(a) D'abord la logique.** Tant que la trace ne suit pas la séquence (entrée, bascule à droite,
dodge avant-gauche, chaîne alternée sur les roues avant), on corrige le contrôleur **à la main**.
On ne lance pas de recherche. Le contrôleur est une suite de phases calquée sur Titan :
1. saut + nez qui pique + boost ;
2. bascule de roulis avant le sol ;
3. dodge d'entrée du côté opposé à la bascule ;
4. chaîne : contact d'une roue arrière, redash de l'autre côté, sans saut.

Valide d'abord une règle physique dans `rglab.py` (par exemple, quel roulis et quel nez font
toucher l'arrière droite et rendent le dodge), puis code-la.

**(b) Ensuite seulement, l'affinage.** Quand le critère de ressemblance passe, une recherche peut
affiner les nombres :

```powershell
& $bench search --iters 1000 --save
```

- Les plages (`ParamsIO.Ranges`, `tests/chaindashes/GoToBot/ParamsIO.cs`) restent **resserrées autour des valeurs de Titan**. Par exemple :
  roulis 10-35°, nez −20 à 0°, angle de dodge 30-90°, dodge d'entrée en descente uniquement. Pas
  de plages qui autorisent un autre mouvement, comme un dodge en montée.
- Après la recherche, refais l'étape 3 sur le résultat. **Si la trace ne ressemble plus à Titan,
  on jette le résultat**, même s'il est plus rapide.
- `--save` n'écrit `params.json` que si le meilleur bat le point de départ. Les anciens réglages
  restent dans `start_params.json`.

Le contrôleur ne doit lire que ce que le paquet RLBot donne en jeu :
- position, vitesse, orientation, vitesse angulaire, `IsGrounded`, `HasJumped`, `Boost` ;
- jamais `has_flipped`, `jumpTime` ni rien d'autre qui vienne de RocketGPU. Ce que le banc trace
  sert au diagnostic, pas au contrôleur.

Un nouveau réglage = un champ public dans `ChainDashParams` + une entrée dans `ParamsIO.Ranges`
(`tests/chaindashes/GoToBot/ParamsIO.cs`, partagé par le banc et GoToBot). La recherche le prend
alors automatiquement.

### 5. Garder ou annuler

Dans l'ordre :

1. **Dashes enchaînés** (somme sur tous les scénarios, et 2875 / 5325 ; banc court, long et
   départs lancés) : s'ils reculent, on annule, quel que soit le chrono.
2. **Ressemblance** : le tableau du critère est-il mieux rempli qu'à l'itération précédente ? Si
   la ressemblance recule, on annule, quel que soit le chrono.
3. **Score**, seulement à enchaînement et ressemblance égaux ou meilleurs. Compare le nouveau
   `SCORE` à celui de la dernière entrée du journal, sur **le même jeu de scénarios**. Un score
   moins bon avec nettement plus de dashes enchaînés se garde (consigne de Romain).

- **Meilleur** : on garde. Si le score de jeu ouvert a nettement bougé, propose à Romain une
  validation en jeu (étape 6).
- **Pas meilleur** : annule le changement de code. Pour `params.json`, `--save` ne l'a pas écrit.
  L'essai va quand même au journal : un échec renseigne sur ce qui ne marche pas.

### 6. Validation en jeu (Romain)

Le banc est exact au bit près sur la physique. Il ne reproduit pas la latence d'entrée ni les
irrégularités de tick du vrai jeu. Après un vrai progrès :

1. Romain compile `GoToBot` (tâche `gotobot: build`).
2. Il lance l'entrée VS Code **« GoToBot : ChainDash »**, puis le match RLBot avec
   `GoToBot/GoToBot.cfg`.
3. Les résultats arrivent dans `tests/chaindashes/ChainDash/results/goto_chaindash_<date>.csv` (colonnes `mode` et
   `bot_dashes`).

Compare-les au `results.csv` du banc, scénario par scénario. Un gros écart entre le banc et le jeu
est un résultat en soi : le noter, et chercher d'où il vient avant d'ajuster plus loin.

### 7. Journal

Ajoute une entrée à `tests/chaindashes/ChainDash/JOURNAL.md` :

```markdown
## <date> — <ce qui a été essayé, en une ligne>
- Changement : <logique / recherche N essais graine S / plage élargie…>
- Score : <avant> → <après> (sans dash : <baseline>) ; jeu ouvert vs Titan : <écarts>
- Dashes enchaînés : <résumé>  ·  Décision : gardé / annulé
- Constat : <ce que la trace a montré>
- Piste suivante : <…>
- Dossier : tests/chaindashes/ChainDash/bench/<…>
```

## Ce qu'il faut rendre à Romain

- Le tableau de ressemblance avec Titan (2875 et 5325) : ce qui colle, ce qui ne colle pas encore.
- Le score avant et après, et la ligne de base sans dash.
- Le jeu ouvert contre Titan (3 cas), et le nombre de dashes enchaînés.
- Ce qui a été changé, la décision, et la piste suivante.
- Si un essai en jeu est utile, le dire, avec la marche à suivre.

Pas de conclusion plus forte que ce que montrent les chiffres. Ne parle que d'une amélioration
vue sur l'ensemble des scénarios, pas sur un seul.
