# ChainDash — reproduire l'accélération de Titan

> **Emplacement** : tout ce qui sert aux tests du chaindash vit dans `tests/chaindashes/` (ce dossier
> `ChainDash/`, `ChainDashBench/`, `GoToBot/`, `replays_titan/`, `state_setting_chaindash.py`). Le
> dépôt principal ne garde que l'action `RedUtils/Actions/ChainDash.cs`, utilisable par n'importe quel
> bot (`Action = new ChainDash(cible)`), avec les réglages retenus ici comme défauts du code.

Titan accélère au sol en **enchaînant des micro-dashes** : un saut très court, un dodge immédiat,
et la voiture ne décolle que de ~12 uu. On veut des cas de test tirés de ses replays, une
référence de temps pour chacun, puis un bot qui fait au moins aussi bien.

| Étape | Contenu | État |
|---|---|---|
| 1 | Repérer les chaindashes dans les replays → scénarios de state setting | `extract_scenarios.py` → `scenarios.json` |
| 2 | Bot à fonction unique : on lui donne une position, il roule jusqu'à elle | `../GoToBot/` |
| 3 | Cible et temps de référence par scénario, faire rouler GoToBot dessus | `ScenarioRunner` (dans GoToBot) |
| 4 | Reproduire les chaindashes | `RedUtils/Actions/ChainDash.cs` (racine du dépôt) + banc `../ChainDashBench/`, boucle : skill `/chaindash`, suivi : `JOURNAL.md` |

## Ce que fait Titan (mesuré sur le replay fourni, 413 micro-dashes)

| Mesure | Valeur |
|---|---|
| Intervalle entre deux dashes | médiane **0,133 s** (p10 0,10 / p90 0,23) |
| Hauteur max après le dash | médiane z = **29** (17 au repos), p90 31,5 |
| Gain de vitesse par dash | **+424 à +443** sous 1200 uu/s, **+371** de 1200 à 2000, +67 au-delà (plafond) |
| Pitch juste avant le dash | médiane **−9°** (nez piqué), p10 −14°, p90 −1° |
| Throttle autour du dash | neutre 62 %, plein 37 % |
| Direction du dodge (`dodge_torque` répliqué) | diagonale 53 %, latérale 29 %, avant 16 % |

Une chaîne commence presque toujours par un **dodge d'entrée plus haut** (wavedash classique, dodge
vers z ≈ 50-60 en redescendant), suivi des micro-dashes à z ≈ 27-30.

Pour comparaison, le wavedash actuel de `Drive` dure ~1 s (`../../../wavedash.txt`). Titan en place un
toutes les 0,13 s.

## Étape 1 — extraction

```powershell
pip install subtr-actor-py                     # parseur de replays (bindings Rust/boxcars)
python tests/chaindashes/ChainDash/extract_scenarios.py tests/chaindashes/replays_titan/        # dossier ou fichiers .replay
python tests/chaindashes/ChainDash/extract_scenarios.py tests/chaindashes/replays_titan/ --player Titan -o tests/chaindashes/ChainDash/scenarios.json
```

Un épisode est construit en quatre temps :

1. **Dashes** : fronts montants de `dodge_active` avec z < 70. Un *micro-dash* reste sous z = 60.
2. **Chaîne** : dashes espacés de 12 frames au plus (0,4 s), dont au moins 2 micro-dashes.
3. **Départ** : dernier état rejouable avant le 1er dash. Il faut une voiture au sol (z < 26), à
   plat, |vz| < 250 (la frame d'impact à l'atterrissage passe), sans saut en cours, et sans
   dodge dans les 8 frames précédentes. Un flip en cours n'est pas reproductible par state
   setting : son effet persiste et le state setter le remet à zéro (voir les scénarios Y* de
   `state_setting_tests_wavedash.py`).
4. **Cible** : position de Titan à la fin de l'**accélération**, c'est-à-dire au pic de vitesse
   juste après le passage à 2200 uu/s. Ce n'est pas la fin de la chaîne : à 2300, Titan continue
   de dasher pour tenir le supersonique, puis finit souvent sur la balle.

Les épisodes sont ensuite filtrés : distance ≥ 300 uu, gain ≥ 250 uu/s, loin des murs, pas de
balle à moins de 260 uu ni de voiture à moins de 320 uu (aucun contact), jeu actif.

**Mesure d'arrivée**, la même pour Titan et pour GoToBot : on trace le plan perpendiculaire à
départ → cible qui passe par la cible. L'arrivée est l'instant où la voiture franchit ce plan,
interpolé entre deux frames. L'écart latéral au franchissement dit si la cible a vraiment été
atteinte.

Chaque scénario contient l'état de départ (position, vitesse, pitch/yaw/roll RLBot, vitesse
angulaire, boost en %), la cible, la référence Titan (temps, vitesse et boost à l'arrivée,
instants des dashes) et sa trajectoire frame par frame. Il contient aussi deux **échelles
idéalisées** en ligne droite, voiture déjà alignée : throttle seul (`no_boost`) et throttle + boost
disponible (`boost`).

Unités du replay, vérifiées : 30 frames/s, vitesse angulaire ×100, boost brut 0-255, quaternion
Unreal converti par la formule `FQuat::Rotator` (cohérente avec `Mat3x3`). Le signe du lacet est
confirmé sur 1062 frames contre 1.

### Scénarios actuels (1 replay)

`boost` = boost au départ / consommé (négatif : pad ramassé en route).

| id | cat | dist | v0 | vFin | angle | dashes | boost | **Titan (s)** | idéal sans boost | idéal boost |
|---|---|---|---|---|---|---|---|---|---|---|
| `892C16A8-120` | kickoff | 1178 | 0 | 2284 | +2° | 5 | 33 / −2 | **1,400** | 1,525 | 1,143 |
| `892C16A8-669` | kickoff | 906 | 212 | 2299 | +2° | 3 | 33 / +7 | **1,067** | 1,169 | 0,895 |
| `892C16A8-1118` | kickoff | 903 | 375 | 2300 | −8° | 3 | 33 / +11 | **0,967** | 1,072 | 0,835 |
| `892C16A8-1620` | kickoff | 961 | 194 | 2290 | −5° | 3 | 33 / −6 | **1,333** | 1,226 | 0,936 |
| `892C16A8-2875` | kickoff | 952 | 13 | 2264 | +6° | 5 | 33 / +2 | **1,266** | 1,329 | 0,998 |
| `892C16A8-3132` | jeu | 553 | 1385 | 2288 | −11° | 3 | 38 / +10 | **0,300** | 0,394 | 0,354 |
| `892C16A8-4489` | kickoff | 980 | 13 | 2245 | +4° | 5 | 33 / −1 | **1,300** | 1,353 | 1,016 |
| `892C16A8-4901` | kickoff | 903 | 212 | 2299 | +1° | 3 | 33 / +6 | **1,066** | 1,166 | 0,893 |
| `892C16A8-5325` | jeu | 523 | 1584 | 2300 | +3° | 3 | 82 / +9 | **0,267** | 0,330 | 0,302 |
| `892C16A8-5568` | kickoff | 954 | 375 | 2297 | −9° | 3 | 33 / +11 | **1,000** | 1,116 | 0,867 |
| `892C16A8-5989` | kickoff | 863 | 192 | 2296 | −0° | 4 | 33 / +23 | **1,066** | 1,143 | 0,875 |
| `892C16A8-6469` | kickoff | 928 | 13 | 2300 | +5° | 6 | 33 / +5 | **1,233** | 1,308 | 0,983 |
| `892C16A8-7203` | jeu | 872 | 1079 | 2297 | +27° | 4 | 86 / −7 | **0,500** | 0,716 | 0,604 |
| `892C16A8-7774` | kickoff | 1122 | 13 | 2298 | +2° | 6 | 33 / −2 | **1,366** | 1,471 | 1,103 |
| `892C16A8-8175` | kickoff | 906 | 212 | 2299 | +2° | 3 | 33 / +7 | **1,066** | 1,169 | 0,895 |
| `892C16A8-8653` | kickoff | 866 | 370 | 2300 | −8° | 3 | 33 / +12 | **0,933** | 1,043 | 0,814 |

**Lecture.**

- **Jeu ouvert (3 cas)** : Titan bat même l'idéal *avec boost*, de 15 à 17 % (0,300 contre
  0,354 ; 0,267 contre 0,302 ; 0,500 contre 0,604), alors qu'il n'a lancé que 3-4 dashes. Ce sont
  les cas qui mesurent vraiment le chaindash.
- **Coups d'envoi (13 cas)** : Titan se situe entre les deux idéaux. Sa routine d'engagement saute
  dès la fin du compte à rebours et reste ~0,6 s en l'air avant le premier dash. Ces temps
  mesurent donc *son kickoff*, pas la meilleure accélération possible depuis l'arrêt.
  669/4901/8175 et 1118/5568/8653 sont quasi identiques : Titan est déterministe.
- **Rejets (20 chaînes)** : 9 sans état de départ rejouable (Titan ressaute sur la frame même de
  l'atterrissage, ou dashe déjà à 2300), les autres pour contact balle ou voiture, épisode trop
  court ou gain trop faible. Le détail est dans `scenarios.json` → `rejected`. **Plus de replays
  = plus de cas en jeu ouvert.**

### Version longue (jusqu'au supersonique)

`scenarios.json` s'arrête là où Titan sature (2200 uu/s). Pour voir si le bot atteint et tient le
supersonique, `extend_scenarios.py` écrit `scenarios_long.json` : même départ, cible repoussée de
1500 uu (`--extra`) le long de la même direction, dans la limite de ce que Titan a parcouru tout
droit, au sol, au-dessus de 2000 uu/s ; temps de référence = son franchissement dans le replay, et
`reference.time_to_supersonic`. `scenarios.json` n'est pas modifié.

```powershell
C:\Python315\python.exe -X utf8 tests/chaindashes/ChainDash/extend_scenarios.py
```

Banc : option `--long` ; GoToBot : argument `--long`.

### Départs lancés (robustesse)

`generate_moving.py` écrit `scenarios_moving.json` : 48 départs générés (graine 2026), 400-2250 uu/s,
au sol, en atterrissage ou en rebond, en glissade, cible à ±40° du nez, boost 0-100. Référence =
idéal en ligne droite avec boost. Banc : `--moving` ; GoToBot : `--moving`.

```powershell
python tests/chaindashes/ChainDash/generate_moving.py
```

## Étapes 2 et 3 — GoToBot et le banc

`GoToBot` n'a qu'une fonction : `Target` en entrée, il conduit avec `Drive` de RedUtils (dodges,
speedflips et wavedashes automatiques). C'est la référence « ce que notre bot sait faire
aujourd'hui ». `UseBoost = true`, car `Drive` ne booste jamais avec `wasteBoost: false`, alors que
Titan dispose du même boost au départ.

`ScenarioRunner` enchaîne les scénarios :

1. Il place la voiture par state setting (position, vitesse, rotation, vitesse angulaire, boost).
   La balle et les autres voitures sont garées loin de la trajectoire.
2. Il démarre le chrono au premier paquet où la voiture est vue à l'état demandé, en reculant t0
   du trajet déjà fait sur l'élan (50 ms au plus).
3. Il donne la cible à GoToBot et chronomètre le franchissement du plan d'arrivée. Timeout :
   max(3 × t_Titan, t_Titan + 2 s).
4. Il écrit une ligne `[GOTO]` en console et dans `tests/chaindashes/ChainDash/results/goto_<date>.csv`, puis un
   bilan à la fin.

Réglages en tête de `ScenarioRunner` : `UseBoost`, `Repeats` (2 passages), `Only` (filtre sur
l'id ou la catégorie, par exemple `{ "jeu" }`).

### Lancer

1. `dotnet build tests/chaindashes/GoToBot/GoToBot.csproj` (hors de `Bot.sln` : une erreur ici ne casse pas le bot).
2. RLBot : ajouter `GoToBot/GoToBot.cfg`, **match à une seule voiture**, state setting activé,
   temps illimité de préférence.
3. Lire les lignes `[GOTO]` dans la console du bot. Format (valeurs **fictives**, aucune mesure
   n'a encore été faite) :

```
[GOTO] 892C16A8-7203 jeu run1 dist=872 v0=1079 angle=27° | titan=0.500s bot=0.712s écart=+0.212s (+42%) | lat=+8 latMax=40 vArr=1740 (titan 2297) boost=21 (titan -7) sauts=0 (titan dashes 4) | idéal noB=0.716 B=0.604
```

En jeu : la trajectoire de Titan est tracée en or, départ → cible en blanc, la cible et le plan
d'arrivée en vert.

## Étape 4 — reproduire le chaindash

**La mécanique.** Titan ne ressaute pas entre deux dashes : 366 des 372 dashes enchaînés partent
sans aucun saut. La voiture retombe penchée (roulis ≈ 14°, nez ≈ −10°, centre à z ≈ 27) et ne
touche le sol que par les roues d'un côté. Ce contact lui rend son dodge, et elle redashe
aussitôt.

**Le contrôleur** : `ChainDashController` (`RedUtils/Actions/ChainDash.cs`). Il fait un dodge
d'entrée depuis un saut, puis :

1. en l'air, il vise le roulis et le nez réglés ;
2. il voit le contact des roues ;
3. il redashe en diagonale, en alternant les côtés.

Il ne lit que ce que le paquet RLBot donne. Ses réglages (`ChainDashParams`, avec leurs plages de
recherche) sont dans `params.json`.

**Le banc hors jeu** (`../ChainDashBench/`) rejoue les 16 scénarios et 32 départs générés dans
RocketGPU, une arène par scénario, en parallèle. Le contrôleur est le même qu'en jeu, et la mesure
d'arrivée celle de GoToBot.

- `eval` : réglages contre une ligne de base sans dash ;
- `search` : recherche automatique des réglages ;
- `trace` : un scénario, tick par tick.

**La boucle** mesure → diagnostic → ajustement → garder ou annuler est décrite dans le skill
`/chaindash`, et chaque itération est notée dans `JOURNAL.md`. En jeu, la validation se fait avec
GoToBot en mode `--chaindash` (entrée VS Code « GoToBot : ChainDash »).

Il faut `native/build-native.ps1 -SkipCuda` une fois, pour RocketGPUC.

## Départs écrits à la main

`../state_setting_chaindash.py` (`TEST_STATES`) : départs écrits à la main, joués en jeu avec
« GoToBot : ChainDash (manuel) » (GoToBot `--manual` lit la cible dans `manual_target.json`). Au banc
hors jeu : `python tests/chaindashes/ChainDash/manual_to_bench.py` écrit `scenarios_manuels.json`,
puis `ChainDashBench eval --min-contact 2 --manual`.

