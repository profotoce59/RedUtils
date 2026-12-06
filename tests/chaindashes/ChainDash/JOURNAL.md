# Journal du chaindash

Une entrée par itération du skill `/chaindash` (la plus récente en bas). Le score du banc vaut
temps ÷ temps idéal en ligne droite avec boost, avec le jeu ouvert compté ×3 : plus petit = mieux,
< 1 = bat le boost en ligne droite. Il porte sur les 16 scénarios de Titan + 32 départs générés
(graine 12345). Deux scores ne se comparent que sur le même jeu de scénarios.

## Références

- **Titan, jeu ouvert** : 0,300 s / 0,267 s / 0,500 s, soit 0,85 / 0,88 / 0,83 × l'idéal avec
  boost.
- **Drive de RedUtils, en jeu** (GoToBot, 4 déc. 2026) : 0,426 / 0,307 / 1,127 s sur les mêmes cas.
  Aucun dodge.

## 2026-12-05 — mise en place

- Contrôleur `ChainDashController` écrit d'après le replay de Titan : dodge d'entrée depuis un
  saut, puis micro-dashes sans saut. Avant chaque dash, la voiture vise un roulis de 14° et un nez
  à −10°. Les dodges sont en diagonale à 45°, en alternant les côtés. Ce sont les réglages par
  défaut du code.
- Aucun score pour l'instant : RocketGPUC n'est pas encore construit.
- Piste suivante : construire les natifs, faire un premier `eval`, puis lancer une trace sur 7203
  pour savoir si le contact en biais rend bien le dodge dans RocketGPU.

## 2026-12-05 — 1re itération : entrée du dash, recherche, mécanique de RocketGPU

- **Changements** :
  - correction de bug : juste après le saut, les roues touchent encore, et le contrôleur relançait
    un saut (3 entrées sur le coup d'envoi 120) ;
  - déclenchement du dodge d'entrée au temps (`EntryDodgeTicks`), avec l'attente de la descente en
    option (`EntryWaitFall`, `EntryDodgeZ`) ;
  - plages élargies : `ReDashDelayTicks` 0-12, `GroundReDashTicks` 1-40 ;
  - recherches de 3000 essais (graines 1 et 2, deux points de départ).
- **Score** : 1,151 (défauts du code) → 1,074 (entrée au temps) → **0,916** après recherche. Sans dash :
  1,031.
- **Jeu ouvert contre Titan** : 3132 0,305 s (Titan 0,300), 5325 0,258 s (Titan 0,267), 7203 0,567 s
  (Titan 0,500, mais la cible est manquée de 304 uu).
- **Dashes enchaînés : 0 partout.** Décision : gardé (params.json), mais ce n'est **pas un chaindash**.
  Le meilleur réglage fait un seul dodge en montée, 5 ticks après le saut (+500 uu/s), puis boost.
  La voiture plane à z ≈ 75 en faisant un tonneau et arrive presque sur le toit (roulis −144° sur le
  coup d'envoi 120). Les deux recherches convergent vers ce même optimum : 0,9158 et 0,9149.
- **Constats sur RocketGPU** (trace et `rglab.py`) :
  - un dodge en montée, ou à plus de ≈ 35 uu, fait **planer** la voiture : pendant le flip, la chute
    est freinée (vz ≈ −20 pendant 0,6 s) ;
  - penchée à 14°, z ≈ 28, la voiture compte **au sol** : appuyer sur saut donne un saut, pas un dodge ;
  - un dodge bas (z 26-35) retouche les roues en 1 à 6 ticks et **le dodge est rendu**. La voiture
    redécolle ensuite si elle bascule sur un côté (roulis ≈ 15°), sinon elle se pose à plat. Au sol,
    l'entrée de roulis n'agit plus : la bascule vient de la rotation laissée par le dash ;
  - une politique gloutonne « redash dès que le dodge est rendu et qu'on est en l'air » enchaîne 3 à
    4 dashes en 1 s, et va de 1200 à 2228 uu/s sans boost (départ en l'air, z = 35, vz = −100,
    roulis 20°).
- **Constat sur Titan** (frames du replay, 3132 et 5325) : il amorce sa chaîne par un **saut au
  moment où la voiture retombe** (vz −100 à −600). L'impulsion du saut annule la chute, la voiture
  reste à z ≈ 25-28, et il dodge 2-3 frames plus tard. Toute la chaîne se joue ensuite à z ≈ 26, sur
  deux roues, avec un roulis qui alterne de −16° à +23°. Depuis un sol plat, un saut donne +291 uu/s
  et la voiture monte trop : c'est pour ça que notre entrée ne peut pas amorcer de chaîne.
- **À trancher par Romain** : le score ne regarde pas l'état de la voiture à l'arrivée. Une voiture
  qui arrive sur le toit en plein flip a le même score qu'une voiture sur ses roues. Proposition :
  pénaliser une arrivée qui n'est pas sur les roues, ou mesurer jusqu'à l'atterrissage. C'est un
  changement du test, donc toutes les références seraient à recalculer.
- **Piste suivante** (un changement à la fois) :
  1. une entrée « saut à l'atterrissage » : petit saut, puis on ressaute au contact, quand vz < 0,
     et on dodge 2-3 ticks après ;
  2. une logique de chaîne explicite : après le contact qui rend le dodge, redash dès que les roues
     ne comptent plus comme au sol, avec une alternance gauche/droite pour faire basculer la voiture.

  On valide d'abord dans `rglab.py`, puis on code dans le contrôleur.
- **Dossiers** : `ChainDash/bench/20261205_003349_eval` (départ), `…_003519_eval`,
  `…_003657_search`, `…_004045_search`.
- **Mise à jour : ANNULÉ par Romain.** « Tu me fais des speedflips » : la recherche a optimisé le
  chrono par un mouvement qui n'a rien à voir avec Titan. `params.json` est retiré et archivé dans
  `bench/20261205_004045_search/rejected_speedflip_params.json`, donc le contrôleur repart des
  défauts du code.

## 2026-12-05 — Objectif redéfini : imiter la séquence de Titan

- Romain a décrit la séquence d'après le replay, et elle a été vérifiée frame par frame sur 2875
  et 5325 avec `ChainDash/titan_sequence.py`. Le détail est dans le skill (section « La séquence de
  Titan ») :
  1. saut d'une frame, nez qui pique jusqu'à −20°, ≈ 10 de boost ;
  2. bascule à roulis +30° (côté droit en bas), puis dodge **avant-gauche** à z ≈ 64, vz ≈ −200 ;
  3. chaîne à z ≈ 26-29, nez ≈ −10°, **roues avant au sol, roues arrière en l'air** sauf celle du
     côté penché (l'arrière droite touche avant un dodge avant-gauche). Les côtés alternent à
     chaque dash (45-90°), un dash toutes les 12-16 ticks, sans saut. Sur 2875 : 846 → 2300 uu/s
     en 6 dashes.
- Nouvelle méthode : un **critère de ressemblance** (entrée, hauteur, dashes enchaînés, alternance,
  rythme, attitude, arrivée sur les roues) passe **avant** le score. La logique se corrige à la
  main, phase par phase. La recherche ne vient qu'après, pour affiner, sur des plages resserrées
  autour des valeurs de Titan.
- Constat sur le contrôleur actuel : ses plages autorisent des mouvements que Titan ne fait pas
  (dodge en montée avec `EntryWaitFall = 0`, nez à +25°). Elles seront resserrées.
- **Piste suivante** :
  1. coder l'entrée de Titan telle quelle (saut, nez qui pique et boost, bascule à droite, dodge
     avant-gauche en descente) et la comparer à 2875 ;
  2. vérifier dans `rglab.py` la règle de la chaîne : sur les roues avant, quel roulis fait
     toucher l'arrière du côté penché et rend le dodge, et quand redasher de l'autre côté.

## 2026-12-05 — 2e itération : l'entrée de Titan (bascule + cancel), puis la chaîne

- **Point de départ** (défauts du code, pas de params.json) : SCORE 1,1688, sans dash 1,0397.
  0 dash enchaîné partout. Sur 2875, le dodge d'entrée part à plat (roulis 0, nez 0) : aucun
  contact des roues, la rotation du dodge continue en tonneau (roulis −145°), le châssis rebondit.
- `titan_sequence.py` n'a pas pu tourner (`subtr-actor-py` absent de tous les interpréteurs). La
  comparaison s'est faite avec la séquence vérifiée décrite dans le skill.
- **Ce que dit RocketSim** (`refs/RocketSim/src/Sim/Car/Car.cpp`, vérifié dans `rglab.py`) :
  - le **contrôle aérien est coupé dès qu'une roue touche** (`_UpdateAirTorque(…, numWheelsInContact
    == 0)`). Sur les roues avant, le stick de roulis ou de lacet ne fait rien. Seul le couple du
    dodge agit, et le stick de tangage ne sert qu'au cancel ;
  - **flip cancel** : un stick de tangage de signe opposé au dodge multiplie le couple de tangage
    par `1 − |pitch|`. Sans cancel, un dodge avant-diagonal pique le nez (−31°) : la voiture se pose
    sur l'avant, puis bascule et remonte (z 39 → 78). Avec le cancel plein, l'arrière tombe et elle
    finit à plat ;
  - **le dodge n'est rendu qu'à 3 roues** (`isOnGround = numWheelsInContact >= 3` ⇒
    `hasFlipped = false`). Quand le roulis passe ≈ −20°, la roue avant opposée se soulève : 2 roues
    seulement, pas de reset ;
  - **auto-roll** : avec du throttle et 1 à 3 roues au sol, une force plaque la voiture et la remet
    à plat.
- **Changement A (gardé) : entrée de Titan.**
  - En l'air avant le dodge d'entrée, la voiture vise le nez à `EntryPitchDeg` = −10° et un roulis
    **du côté opposé au dodge** (`EntryRollDeg` = 40, c'est une consigne : le PD d'AimAt donne
    ≈ 34-35° réels au dodge ; 30 donne 26° réels et le contact rate).
  - Dodge avant-gauche (`EntrySide` = −1) en descente sous z = 64 (`EntryDodgeZ`), puis **cancel
    plein** (`EntryCancel` = 1) jusqu'au premier contact.
  - Plages resserrées : `EntryWaitFall` n'est plus cherché (descente imposée), `EntryPitchDeg` est
    limité à −20/0, `EntryDodgeZ` à 50/70.
  - `rglab` (z = 64, vz = −200, 850 uu/s) : avec roulis +30, nez −10 et cancel plein, contact à
    z = 29,7, nez −11°, roulis −21°, dodge rendu. À roulis 0 ou 15° : aucun contact. Avec un cancel
    de 0,5 ou 0,7 : aucun contact.
  - L'entrée est **au seuil** : à 25,8° réels, pas de contact ; dès 35° réels, contact dans tous les
    cas testés (avec ou sans boost, 697 et 850 uu/s).
- **Score : 1,1688 → 1,1238** (sans dash : 1,0397).
  - Coups d'envoi : les 13 enchaînent 1 ou 2 dashes (0 avant) et battent tous Titan (−1 à −22 %,
    −9 % en moyenne).
  - Jeu ouvert inchangé (le changement ne touche que l'entrée) : 3132 0,354 s (Titan 0,300),
    5325 0,302 s (Titan 0,267), 7203 0,604 s (Titan 0,500).
  - Décision : **gardé** (dans le code, pas de params.json).
- **Ressemblance sur 2875** :
  - dodge d'entrée à z = 62,8, vz = −185, roulis +34,5°, nez −11°, avant-gauche (Titan : z ≈ 64,
    vz ≈ −200, +30°, −10°) ✓ ;
  - 1er contact à z = 28,9, nez −11°, roulis −20° (Titan : z 26-29) ✓ ;
  - dash 2 avant-droit à z = 28,6, nez −8° (+340 uu/s), puis dash 3 avant-gauche **12 ticks** plus
    tard, z = 26,6, nez −13° (+438 uu/s) ✓ ;
  - vitesses 697 → 1165 → 1568 → 2059 (Titan 846 → 1090 → 1518 → 1899) ;
  - **2 enchaînés seulement** (critère : ≥ 3) ✗. Après le dash 3, le nez pique à −19°, la suspension
    avant soulève la voiture (vz +150) et elle finit en l'air, roulis −47° à l'arrivée ✗ ;
  - 5325 : pas de dash (le saut d'entrée n'a pas le temps), comme avant ✗.
- **Changement B (annulé)** : cancel régulé sur le nez après chaque micro-dash,
  `clamp((DashPitchDeg − nez) / span, 0, 1)`. SCORE 1,1241. Rien ne change : au dash 3, le dodge
  part du côté déjà bas.
- **Changement C (annulé)** : côté du micro-dash choisi d'après le roulis réel, à l'opposé du côté
  penché. SCORE 1,1240. Le dash 3 part bien à droite et le roulis repasse à +10°, mais le nez pique
  à −17° et la voiture décolle quand même.
- **B + C (annulé)** : SCORE 1,1233 à 1,1279 selon `DashPitchDeg` (−14/−10/−6) et le span (3/10).
  Même avec 0,4 à 0,74 de cancel, à 2046 uu/s le nez descend à −17° et vz monte à +190 dès le tick
  qui suit le dash 3.
- **Constat** : l'entrée et les deux premiers dashes ressemblent à Titan. Le mur est le dash 3, à
  ≈ 2000 uu/s : la composante de tangage du dodge écrase la suspension avant, qui renvoie la voiture
  vers le haut. Le cancel régulé n'arrive pas assez vite (le nez est déjà à −13° au dash).
- **Pistes suivantes** (une à la fois, d'abord dans `rglab`) :
  1. cancel **plein dès le tick qui suit** chaque micro-dash, relâché seulement quand le nez remonte
     au-dessus de −10° : un cancel anticipé plutôt que proportionnel ;
  2. angle de dodge de chaîne plus latéral à haute vitesse (60-90°, dans la plage de Titan) : moins
     de couple de tangage, plus de roulis ;
  3. ne redasher que si le nez est entre −14° et −4° (fenêtre de Titan), sinon attendre le contact
     suivant ;
  4. reprendre C (côté d'après le roulis) une fois le décollage réglé : c'est la règle de Titan, et
     elle corrigeait le côté au dash 3 ;
  5. installer `subtr-actor-py` pour relire la séquence de Titan à côté de chaque trace.
- **Dossiers (2e itération)** : `ChainDash/bench/20261205_110621_eval` (départ), `…_111820_eval` (A, retenu, avec
  les expériences `rglab/` : exp_entry, exp_cancel, exp_entry2, exp_chain5, exp_chain6),
  `…_111541_eval` (B), `…_111658_eval` (C), `…_111733_eval` (B + C).

## 2026-12-05 — 3e itération : la séquence exacte de Titan, rejouée puis codée

- **Consigne de Romain** : enchaîner le plus de dashes possible, la vitesse, le boost et la perte de
  contrôle finale importent peu. Ce qu'il voit : tout petit saut, ≈ 9 de boost nez vers l'avant,
  bascule à droite, air roll avant le sol en redressant le nez, puis dodge, et powerslide au contact.
  Le skill est mis à jour (objectif, séquence, critère : **dashes enchaînés d'abord**).
- **Outils** :
  - `titan_sequence.py` affiche maintenant le powerslide (`P`) et les vitesses de rotation
    (`wR wP wY`, replay en rad/s × 100) ;
  - il détecte les dodges cachés : un dodge relancé juste après le reset garde `dodge_active` à 1,
    on le voit au changement de `dodge_torque` ou au saut de vitesse. La vraie séquence de 2875 est
    **8 dashes en 0,87 s, G D D G D G G D**, et non pas une alternance stricte ;
  - `subtr-actor-py` est dans `C:\Python315` (installation utilisateur, donc sans `-I`).
- **Rejouer Titan dans RocketGPU** (`ChainDash/lab/titan_replay.py`) : on part de l'état de Titan
  en vol à t = 0,60 (convention de vitesse angulaire vérifiée) et on rejoue ses entrées, avec le
  dodge calé dans la frame et un cancel plein 4 ticks puis le nez réglé vers −8°. Résultat : **7
  dodges rendus d'affilée**, z, nez, roulis et vitesse à quelques unités près. La physique suit
  donc Titan. Ablations : throttle 0 → 4-5/9, powerslide permanent → 2/9, sans powerslide → 6/9,
  steer 0 → 6/9.
- **Politique autonome** (`ChainDash/lab/policy_sim.py`, depuis le même état) : redash dès le
  décollage après un contact ; côté opposé à la pente si |roulis| ≥ 8°, sinon dans le sens du
  roulis ; dodge à 45° sous 1500 uu/s et 75° au-dessus (à 2300, la diagonale fait piquer le nez et
  la voiture décolle) ; cancel plein 2 ticks puis nez vers −11° ; throttle à fond ; pas de boost.
  **7 dashes enchaînés**, G D D G G D D G, un toutes les 8 à 13 ticks.
- **Contrôleur réécrit** (`ChainDash.cs`) d'après cette politique, sans phase `Hold` ni PD de roulis
  dans la chaîne. Le roulis est dérivé de l'orientation.
  - Entrée de Titan : petit saut ; ni throttle ni boost à la montée (boost et throttle quand vz <
    100) ; montée nez −22° et bascule +22° ; descente nez −10° et air roll +31° ; dodge avant-gauche
    sous z = 60 ; cancel plein jusqu'au contact.
  - Le PD d'AimAt était trop mou pour l'entrée (nez −14° et roulis 29° au dodge) : il est remplacé
    par un PD plus raide (span 10°, Kd 0,08 s), à l'entrée seulement.
  - `StopSpeed` passe à 2400 : la chaîne ne s'arrête plus à 2200.
  - Balayages sur le banc (entrée puis chaîne, plages autour des valeurs de Titan) : plateau à
    ≈ 50-60 dashes enchaînés au total ; les valeurs proches de Titan sont retenues.
- **Essayé puis retiré** :
  - relance par petit saut quand la voiture reste au sol (Titan, 5325) : 22 à 46 enchaînés au lieu
    de 60 ;
  - throttle coupé au sol (contre l'auto-roll) : rien.
- **Gardé, mais désactivé par défaut** : le powerslide (`HandbrakeTicks`, `HandbrakeOnGround`),
  demandé par Romain. Sur le banc, 4 ticks autour du dodge donnent 53 enchaînés contre 60 sans, et
  au sol ce n'est pas mieux. À réessayer en jeu.
- **Résultat** (la version précédente entre parenthèses) :
  - dashes enchaînés **60** au total (17), dont 32 sur les coups d'envoi (17) ; 98 dashes en tout ;
  - 2875 : 5 enchaînés (2) et **la chaîne tient jusqu'à l'arrivée** ; 4489 et 7774 : 5 ;
  - SCORE 1,2278 (1,1238), sans dash 1,0397. Plus lent, attendu : plus de boost pendant la chaîne,
    et la consigne fait passer l'enchaînement avant le chrono. Coups d'envoi : +2 % sur Titan en
    moyenne, 4 sur 13 plus rapides que lui.
  - Décision : **gardé** (critère n° 1).
- **Ressemblance sur 2875** :
  - entrée : montée sans boost, nez −25°, bascule +22° ; boost dès z ≈ 82 ; air roll à +30° et nez
    qui remonte ; dodge G à z = 59,7 en descente ✓. Mais le nez n'est encore qu'à −16° au dodge
    (Titan −10°) ✗ ;
  - chaîne D D G G D (Titan D D G D G G D), z de 25 à 29,5, nez de −6 à −11°, roulis ±20°, un dash
    tous les 8 à 13 ticks ✓ ;
  - vitesses 456 → 865 → 1207 → 1585 → 1654 → 1832 (Titan 337 → 846 → 1090 → 1518 → 1899 → 2010).
- **Ce qui reste** :
  1. le jeu ouvert (5325, 3132, 7203) : 0 dash, l'entrée complète n'a pas le temps. Il faut
     l'amorce de Titan : sauter au moment où la voiture retombe, rester à z ≈ 26 et dodger 3 frames
     plus tard ;
  2. certains coups d'envoi cassent après 1 ou 2 dashes (120, 8653) : la voiture se pose sur 3-4
     roues et ne se soulève plus ;
  3. le nez au dodge d'entrée (−16° contre −10°) ;
  4. valider en jeu (GoToBot --chaindash), avec et sans powerslide.
- **Dossiers** : `ChainDash/bench/20261205_121112_eval`, `…_121113_trace` ; labo dans `ChainDash/lab/`.

## 2026-12-05 — essai en jeu, puis comparaison avec Titan

- **En jeu** (`results/goto_chaindash_20261205_121533.csv`) : **1 à 2 dashes** par coup d'envoi,
  entrée comprise (2875 : 2 en jeu, contre 6 au banc), et 0 en jeu ouvert. Le jeu est nettement
  moins bon que le banc. Le CSV n'a pas de trace tick par tick, donc on ne sait pas encore où ça
  diverge.
- **Comparaison Titan / banc** (alignés sur le dodge d'entrée, hauteur estimée de chaque roue,
  script `ChainDash/lab/compare_titan.py <trace.csv>`) : jusqu'au 2e dash (t = +0,20 s) les deux
  se suivent. Ensuite :
  - Titan garde le nez à −12°, z ≈ 27-28, les roues arrière à 15-20 uu : seules les roues avant
    touchent, il n'est pas « au sol » et redashe en plein balancement (+0,30 s) ;
  - le bot est 4 uu plus bas et son nez remonte (−4 à −8°) ; les roues arrière redescendent, 3
    roues touchent, il est « au sol » sans pouvoir dodger, le roulis s'éteint à +10° et il se pose.
    C'est ce que Romain voit en jeu (« elle se pose au lieu de basculer de l'autre côté ») ;
  - l'écart remonte à l'entrée. Au dodge, Titan a le nez à −9,9° en remontée à +115 °/s et le
    roulis à +31° en hausse à +74 °/s (z 63,6, vz −202). Le bot a le nez à −15° à peine en
    remontée et le roulis figé à +30° (z 59, vz −245).
- **Essayé puis annulé** :
  - dodge d'entrée plus haut (64-68) et cancel d'entrée plus faible (0,8-0,9) : la voiture ne
    retouche plus par les roues (0 à 32 enchaînés au lieu de 60) ;
  - bascule de l'attitude « descente » dès le boost (vz < 100, comme Titan) : nez à −12,9° au dodge,
    mieux, mais la chaîne casse pareil (34 enchaînés).
- **Piste suivante** :
  1. faire suivre à l'entrée la **courbe d'attitude de Titan** (nez et roulis en fonction du
     temps, avec leurs vitesses, tirés du replay) plutôt que deux consignes fixes. Le but : arriver
     au dodge dans l'état de Titan à t = 0,60, celui depuis lequel RocketGPU reproduit ses 7 dodges ;
  2. ajouter une trace tick par tick à GoToBot en jeu (même format que le banc) pour voir où le jeu
     diverge du banc.
- **Air roll dans le sens du dash (idée de Romain), annulé** :
  - pendant la chaîne : **aucun effet**, résultats identiques au chiffre près de 0 à 1. RocketSim
    coupe le contrôle aérien dès qu'une roue touche, et pendant le flip il n'agit que si le stick de
    tangage fait un cancel ;
  - après le dodge d'entrée : nuisible (0,5 → 50 enchaînés, 1 → 37, au lieu de 60) ;
  - après chaque dodge, Titan roule à ±300-315 °/s, c'est-à-dire la vitesse angulaire maximale du
    jeu (5,5 rad/s), que le dodge atteint seul. Le bot atteint les mêmes vitesses de roulis. Le
    vrai écart est le nez (−12° contre −4 à −8°) et donc la hauteur, pas la vitesse de bascule.

## 2026-12-05 — l'entrée suit la courbe d'attitude de Titan

- **Changement** : pendant l'entrée, le nez et le roulis suivent la courbe de Titan (replay 2875,
  20 valeurs à 30 Hz depuis le saut, `TitanEntryPitch` / `TitanEntryRoll`). La consigne vient de
  la courbe, la vitesse visée est sa dérivée (stick = (écart + Kd × écart de vitesse) / 3°, Kd
  0,15 s). La courbe est inversée si l'entrée part à droite. Le dodge d'entrée part au même instant
  que chez Titan, 75 ticks après le saut, en descente. Le suivi n'est utilisé que si la voiture part
  à moins de 200 uu/s (la courbe vient d'un départ arrêté) ; au-dessus, ce sont les anciennes
  consignes fixes (dodge à 12 ticks, z ≤ 60). Nez visé pendant la chaîne : −8° au lieu de −11°.
- **Ressemblance sur 2875** : les 4 premiers dashes de Titan sont reproduits **aux mêmes instants
  et du même côté** (G 0,00 · D 0,20 · D 0,30 · G 0,40), avec z, nez, roulis et hauteur des roues à
  quelques unités près. **La voiture ne se pose plus après le 2e dash**, l'arrière reste en l'air
  comme chez Titan. Écart à partir du 5e : le bot redashe G à 0,47, Titan D à 0,53. Le nez au dodge
  d'entrée reste en retard (−14° contre −10°).
- **Résultat** : enchaînés **61** au total (60), dont **42 sur les coups d'envoi** (37). Aucun coup
  d'envoi en recul : 120 passe de 1 à 3, 669 et 8175 de 2 à 3, 5989 de 2 à 3. 99 dashes en tout.
  SCORE 1,2272 (1,2278). Suivi appliqué à tous les départs (pas de seuil de vitesse) : 57 au total,
  les départs lancés y perdent. Décision : **gardé**.
- **Piste suivante** : un essai en jeu (le jeu donnait 1-2 dashes contre 6 au banc avant ce
  changement) ; une trace tick par tick dans GoToBot si l'écart persiste ; puis le 5e dash
  (attendre plus longtemps quand la voiture est presque à plat ?).
- **Dossiers** : `ChainDash/bench/20261205_123214_eval`, `…_123215_trace`.

## 2026-12-05 — en jeu ça casse : c'est la latence

- **En jeu** (`results/goto_chaindash_20261205_124352.csv`) : 2 à 4 dashes par coup d'envoi,
  entrée comprise, 33 au total (le banc en faisait 55). Souvent un 2e ou 3e saut d'entrée : la
  chaîne a cassé (« il part en l'air ou se pose »).
- **Nouvelles options du banc** : `--delay K` (les entrées s'appliquent K ticks plus tard) et
  `--ctl-every N` (contrôleur un tick sur N, entrées tenues). Défauts inchangés (0 et 1).
- **Un tick de latence suffit à reproduire le jeu** : sur les coups d'envoi, `--delay 1` donne 32
  dashes au total (jeu 33), scénario par scénario au même niveau ; `--delay 2` : 35 ;
  `--ctl-every 2` : 25 ; sans latence : 55. La politique était réglée au tick près sur un banc sans
  latence. Trace 2875 à `--delay 1` : chaque dodge part un tick plus tard (roulis −26° au lieu de
  −24°) ; au 3e, le nez pique à −16°, la voiture décolle (vz +130) et part en tonneau.
- **Changement** : compensation de latence dans le contrôleur (`LatencyTicks`, 1 par défaut). Le
  roulis et le nez sont extrapolés de L ticks pour décider (côté du dash, stick de nez). La courbe
  de Titan et l'instant du dodge d'entrée ne sont **pas** avancés : le saut est lui aussi retardé de
  L ticks, toute la trajectoire est décalée d'autant (les avancer donnait 14 au lieu de 32).
- **Résultat** (dashes enchaînés, tous scénarios ; `--delay 1` / `--delay 2` / sans latence) :
  - `LatencyTicks` 0 : 32 / 33 / 61 ;
  - **`LatencyTicks` 1 : 40 / 37 / 34** (gardé) ;
  - `LatencyTicks` 2 : 48 / 39 / 24.
  Coups d'envoi à `--delay 1`, dashes au total : 32 → 38 (2875, 4489, 7774, 1620, 5989 : 4). La
  plupart restent à 2.
- **Constat** : les résultats sautent beaucoup d'un réglage voisin à l'autre (par exemple nez −5°
  ou −8°, span 2 ou 5 : de 29 à 50 à `--delay 1`). La politique est fragile, la chaîne tient au
  tick près. Chercher des réglages ne fera que tomber sur des points chanceux.
- **À trancher par Romain** : faire de `--delay 1` la condition de référence du banc. Ce sont alors
  les chiffres comparables au jeu ; les références seraient à recalculer.
- **Piste suivante** : rendre la politique robuste à la latence (la décider et l'évaluer à
  `--delay 1` et 2) ; une trace tick par tick dans GoToBot pour mesurer la vraie latence du jeu.

## 2026-12-05 — trace en jeu : le bot tourne à 60 Hz

- **Trace tick par tick ajoutée** : `ChainDash.TraceSink`, écrite par GoToBot dans
  `results/trace_<date>/trace_<id>_run<n>.csv`, même format que le banc plus `dt`. Lanceur de
  match prêt dans `ChainDash/match/` (`run_goto_match.ps1`, `rlbot.cfg`).
- **Essai de Romain** (`results/goto_chaindash_20261205_131504.csv`, `trace_20261205_131504/`) :
  2 dashes partout (entrée + 1), 26 au total sur les coups d'envoi.
- **`dt` = 0,017 s à chaque appel : le bot reçoit 60 paquets/s, pas 120.** C'est exactement le cas
  `--ctl-every 2` du banc (25 au total sur les coups d'envoi).
- **Entrée en jeu ≈ Titan** (2875) : dodge d'entrée à z 63,4, nez −12,2°, roulis +30,4° (Titan
  63,6 / −9,9 / +31,3) ; 2e dash à 0,834 s (Titan 0,83). Ensuite la voiture compte « au sol » de
  0,90 à 1,02 s, le roulis passe de −11 à +12° sans qu'une roue se lève, et après 20 ticks le
  contrôleur relance une entrée.
- **Piste** : RLBot v4 envoie un paquet par image rendue. Si Rocket League est limité à 60 FPS, le
  bot tourne à 60 Hz. À essayer d'abord : FPS max ≥ 120, sans V-sync. Ensuite, rendre la chaîne
  robuste à 60 Hz (banc `--ctl-every 2`), car en match on ne contrôle pas toujours les FPS.

## 2026-12-05 — jeu à 120 FPS : le banc colle au jeu, l'entrée est au seuil

- **Essai de Romain à 120 FPS** (`results/goto_chaindash_20261205_132222.csv`,
  `trace_20261205_132222/`) : `dt` = 0,008 s (120 Hz) sur 2568 appels sur 2614. Résultats encore
  mauvais : 1 à 4 dashes, 2875 à 1. Mais ce GoToBot avait `LatencyTicks` = 1.
- **Calibrage** (trace en jeu contre banc, alignés sur le saut, 2875) : sur les 80 premiers ticks,
  écart RMS (z, nez, roulis) de 0,36 avec `--delay 0`, 0,80 avec 1, 1,67 avec 2. **À 120 Hz, le jeu
  colle au banc sans latence.** Le « 1 tick » de l'entrée précédente venait des 60 FPS (le bot ne
  voyait qu'un tick sur deux). `LatencyTicks` repasse à 0.
- **Pourquoi 2875 a raté en jeu** : la voiture en jeu est constamment 1,0-1,1 uu plus haute que
  sur le banc, angles identiques à 0,1° près. Au tick 95 après le saut, le banc touche à 3 roues
  (z 29,6) et le dodge est rendu ; le jeu (z 29,8) ne touche pas, le dodge n'est jamais rendu, la
  voiture roule à −35° et décolle. L'écart vient du départ : juste après le state setting, la
  voiture rebondit encore (vz +2 à +3 uu/s) quand le bot saute. **L'entrée est au seuil : 1 uu
  suffit.**
- **Banc** : options `--start-dz`, `--start-dvz`, `--start-dv` pour perturber le départ.
- **Changement** : le saut d'entrée attend |vz| < 1 (`EntrySettleVz`). Attendre en plus 8 ticks
  stables est pire (43 au lieu de 55 : la voiture accélère pendant l'attente) ; on garde 1 tick.
- **Résultat** (coups d'envoi, dashes au total) : départ normal 55, départ perturbé comme en jeu
  (`--start-dvz 2.5 --start-dv -9`) **50** (30 avant). Tous scénarios : 61 enchaînés, 99 dashes,
  SCORE 1,2189.
- **Reste** : l'entrée tient au seuil (une voiture lâchée de 1 uu donne 34). Il faut une entrée
  avec de la marge sur le contact à 3 roues.

## 2026-12-05 — en jeu, chaque contact dure un tick de moins : banc fidèle `--min-contact 2`

- **Essai de Romain** (`results/goto_chaindash_20261205_133811.csv`, `trace_20261205_133811/`,
  120 Hz, `LatencyTicks` 0) : sur beaucoup de cas, le wavedash d'entrée réussit, puis la voiture
  bascule de l'autre côté sans dasher (« il ne dash pas »).
- **Ce n'est pas le contrôleur** : sur ces cas (2875, 4489, 6469, 4901…), le dodge n'est jamais
  rendu (aucun tick au sol, drapeau de double saut toujours levé). Appuyer sur saut n'aurait rien
  fait.
- **Jeu et banc identiques au dixième près jusqu'au contact** (2875 : z 28,9, nez −10,1, roulis
  −21,4 au tick 95 des deux côtés). Mais **en jeu, chaque contact dure un tick de moins qu'au
  banc** : 2 ticks au banc → 1 en jeu (le dodge est rendu de justesse), 1 tick au banc → 0 en jeu
  (raté). Mesuré sur 2875, 4489, 120, 1620, 1118, 8175 et 5568. Cause probable : l'état caché
  (suspension, contacts « collants ») que le banc n'a pas au départ ; peu importe, la règle est
  stable.
- **Banc fidèle** : `--min-contact 2`. Un contact de moins de 2 ticks ne rend pas le dodge, et le
  contrôleur ne voit « au sol » qu'au 2e tick. Il reproduit l'essai scénario par scénario (2875:1,
  4489:1, 6469:1, 7774:1, 1620:4, 8175:4, 5568:3, 1118:2-3 ; 9 coups d'envoi sur 13 identiques au
  jeu, les autres à ±1-2).
- **Sur le banc fidèle**, l'entrée qui suit la courbe de Titan (dodge à z ≈ 64) touche 1 tick :
  ratée en jeu. **Changement** : entrée fixe pour tous les départs (`EntryTrackMaxSpeed` = 0),
  dodge d'entrée sous z = 54 (60 avant), roulis 32°, cancel d'entrée 0,8 (1 avant). Les réglages de
  chaîne bougent peu (46 → 47 au mieux), laissés tels quels.
- **Résultat, banc fidèle, coups d'envoi** : dashes 31 → **43**, enchaînés 18 → **30**. 2875 1 → 5,
  6469 1 → 5, 7774 1 → 5, 4489 1 → 3, 5989 1 → 3 ; recul sur 120, 669, 1620 et 8175 (4 → 3). Tous
  scénarios : 46 enchaînés, 84 dashes. Banc brut (`--min-contact 1`) : SCORE 1,2332.
- **Reste** : pendant la chaîne aussi, beaucoup de contacts ne durent qu'un tick au banc, donc zéro
  en jeu. Il faut une chaîne qui touche franchement, au moins 2 ticks au banc.

## 2026-12-05 — banc fidèle : on rejoint Titan sur les coups d'envoi

- **Constat** : sur le banc brut avec la nouvelle entrée, aucun contact de la chaîne ne dure 1 tick
  (59 contacts : 3 de 2 ticks, 13 de 3, 43 de 4 ou plus). Sur le banc fidèle, les contacts durent
  3 à 8 ticks. La plupart des chaînes ne cassaient pas : elles s'arrêtaient à la fin du scénario.
  Il faut comparer au nombre de dashes de Titan sur les mêmes cas (52 au total sur les coups
  d'envoi).
- **`MinDistance` 150 → 30** : on dashe jusqu'au bout comme Titan. Coups d'envoi, banc fidèle : 43 → 50.
- **Les deux vraies cassures** (4489, 120) ont la même forme : le 3e dash part la voiture presque à
  plat (roulis ≈ −1,5°), en diagonale ; le nez pique à −15°, la voiture rebondit sur l'avant
  (vz +130) et s'envole.
- **Changement** : quand |roulis| < `SideTiltDeg`, le dash est purement latéral
  (`DodgeAngleFlatDeg` = 90 ; Titan le fait par moments). Le choix du côté reste dans le sens du
  roulis (à contre-sens : moins bien).
- **Résultat, banc fidèle, coups d'envoi** : **58 dashes contre 52 pour Titan** (120:6, 669:4,
  1118:4, 1620:5, 2875:5, 4489:4, 4901:4, 5568:4, 5989:4, 6469:5, 7774:5, 8175:4, 8653:4 ; Titan
  5/3/3/3/5/5/3/3/4/6/6/3/3). Une seule entrée partout, aucune relance.
- **Tous scénarios** : banc fidèle 46 → **77** enchaînés (84 → 115 dashes), SCORE 1,2533 ; banc
  brut 61 → **82** enchaînés (99 → 120 dashes), SCORE 1,2345.
- **Ressemblance sur 2875** : G 0,00 · D 0,20 · D 0,30 · G 0,37 (Titan G · D 0,20 · D 0,30 · G 0,40),
  z de 25 à 30. Ensuite, un dash latéral fait rouler la voiture sur le côté juste avant l'arrivée
  (perte de contrôle en fin de course, acceptée pour l'instant).
- **Également testé sur le banc fidèle** : powerslide (4 ticks autour des dodges : 49 contre 46 avec
  throttle plein, au niveau du bruit), throttle 0,5 (50), angle du dash, raideur du nez, délai de
  redash : plateau à 46-50 avant le dash latéral à plat.
- **À valider en jeu.**

## 2026-12-05 — essai en jeu de la version « dash latéral à plat »

- **En jeu** (`results/goto_chaindash_20261205_145005.csv`, 120 Hz, 2 passages) : coups d'envoi
  120:6/6, 669:4/4, 1118:**1/1**, 1620:5/5, 2875:**4/4**, 4489:5/4, 4901:4, 5568:4, 5989:4,
  6469:5, 7774:5, 8175:4, 8653:4 → **55** au 1er passage (banc fidèle 58, Titan 52). 11 coups
  d'envoi sur 13 identiques au banc fidèle. Jeu ouvert : toujours 0.
- **Écarts 1118 et 2875** : en jeu, la voiture saute à 770 uu/s (banc 393) et à 485 (banc 34).
  Après le state setting, elle rebondit 20-25 ticks (vz −10 à +17) ; le saut attend qu'elle soit
  posée, et pendant ce temps le contrôleur roule plein gaz avec boost. L'entrée part à une autre
  vitesse.
- **Essayé puis retiré** : couper throttle et boost pendant l'attente, dans le contrôleur. Au banc,
  120 tombe de 6 à 4 ; la simulation du rebond au banc (`--start-dvz 17`) ne ressemble pas au jeu.
- **Changement (test, pas bot)** : GoToBot attend que la voiture soit posée (|vz| < 1 pendant 3
  ticks, au plus 0,6 s, sans commande) avant de démarrer les départs au sol ; le chrono est recalé
  sur la distance parcourue pendant l'attente. Sur un vrai coup d'envoi, la voiture est déjà posée :
  le test se rapproche du banc sans changer le bot. Le jeu ouvert démarre comme avant. À compiler
  (GoToBot) et à relancer.

## 2026-12-05 — Titan fait-il plus de dashes ? Non : il va beaucoup plus vite

- **Recomptage** : `extract_scenarios.py` ne compte que les fronts montants de `dodge_active` et
  rate les dodges cachés (même défaut que l'ancien `titan_sequence.py`). Recompté avec la détection
  corrigée, dans la fenêtre du test (départ → arrivée de Titan) : coups d'envoi **Titan 55** (le
  fichier disait 52 : +1 sur 120, 2875 et 4489), bot en jeu 55, bot au banc fidèle 58. Jeu ouvert :
  Titan 3 / 3 / 4, bot 0. `scenarios.json` n'est pas régénéré : la détection des chaînes changerait
  aussi la sélection des scénarios (décision de Romain).
- **La vraie différence est la vitesse** : à l'arrivée, Titan est à **2245-2300 uu/s** sur tous les
  coups d'envoi, le bot à **1436-1750** en jeu. Même nombre de dashes, mais ceux de Titan poussent
  vers l'avant (diagonale 45°, +300 à +500 par dash). En jeu, 44 de nos 109 dashes sont à 75-90°
  (latéraux, pour ne pas faire piquer le nez) : ils gardent la chaîne en vie mais ajoutent peu de
  vitesse et font tanguer la voiture.
- **Après l'arrivée**, GoToBot lâche les commandes (`Target = null` → `Action = null`) pendant le
  temps de pause : la voiture, en pleine chaîne, part en tonneau. C'est ce qu'on voit « partir en
  couille » à la fin de chaque essai ; ce n'est pas mesuré.
- **Pistes** : (1) des dashes vers l'avant comme Titan, sans que le nez pique : comprendre comment
  il tient son nez à 45° et à haute vitesse (relecture image par image et rejeu dans RocketGPU) ;
  (2) GoToBot : finir proprement après l'arrivée (reposer la voiture à plat au lieu de lâcher les
  commandes), pour que les essais en jeu soient lisibles.

## 2026-12-05 — des dashes plus vers l'avant (65° à haute vitesse, steer du côté du dash)

- **But** (Romain) : des dashes vers l'avant comme Titan. Critère : dashes enchaînés au banc
  fidèle, puis vitesse à l'arrivée (Titan 2245-2300 uu/s, bot ≈ 1580).
- **Constat** : par dash, notre dash latéral à plat n'ajoute que +171 uu/s, Titan +439 en
  diagonale. Titan dashe bien en diagonale depuis le plat (2875, 0,93 s : roulis +3°, +309 °/s, nez
  −11,8°) sans que le nez pique. Pendant ces dashes, son steer va du côté du dash.
- **Essais, banc fidèle, coups d'envoi** (dashes / vitesse moyenne à l'arrivée) :
  - point de départ (à plat 90°, rapide 75°) : 58 / 1581 ;
  - à plat 60° : 56 / 1677 ; à plat 45° : 50 / 1725 ;
  - attendre que la bascule s'installe quand la voiture est à plat (`FlatWaitTicks` 3) : 55-56,
    plus vite (jusqu'à 1750) ; 6 ticks casse la chaîne (32-44) ;
  - powerslide 4 ticks autour du dash : moins de dashes partout ;
  - angle rapide 65° au lieu de 75° : 58 / 1634 ;
  - **steer du côté du dash pendant 8 ticks (`SteerWithDashTicks`) + rapide 65°** : **60 / 1670** ;
  - variante plus rapide : à plat 60°, rapide 65°, steer 4 ticks : 56 / 1842 (moins de dashes).
- **Gardé** : `DodgeAngleFastDeg` 65, `SteerWithDashTicks` 8 (`FlatWaitTicks` ajouté, laissé à 0).
- **Tous scénarios** : banc fidèle 77 → **78** enchaînés (SCORE 1,2533 → **1,2420**) ; banc brut
  82 → **83** (1,2345 → **1,2237**) ; départ perturbé (`--start-dvz 2.5 --start-dv -9`) 45 → **52**.
  Jeu ouvert toujours 0 (Titan 3 / 3 / 4).
- **Ressemblance sur 2875** : G 0,00 · D 0,20 · D 0,30 · G 0,37 (Titan G · D 0,20 · D 0,30 · G 0,40),
  z 25-29 ; **vitesse au niveau de Titan pendant la chaîne** (1894 à 0,43 s, Titan 1915 ; avant
  1697). Écart au 5e dash : le bot redashe G tout de suite, Titan attend 0,53 s et dashe D de côté ;
  la voiture du bot roule alors sur le côté et décolle juste avant l'arrivée.
- **Piste suivante** : le 5e dash (attendre comme Titan quand la voiture revient à plat après une
  grande bascule) ; puis l'amorce du jeu ouvert.
- **Dossier** : `ChainDash/bench/20261205_153533_trace`.

## 2026-12-05 — d'où vient l'écart de vitesse avec Titan : le 3e dash (à plat)

- **Vitesse au fil du temps** (banc fidèle contre le replay, 13 coups d'envoi) : le bot suit Titan
  jusqu'à t ≈ 0,9 s, puis décroche d'un coup. Entre 0,9 et 1,0 s, Titan gagne +450-500 uu/s et le
  bot +120-150. C'est le 3e dash : il part toujours la voiture presque à plat (roulis 3-6°) ; le
  bot le faisait de côté (90°), Titan en diagonale.
- **Le dash diagonal tel quel casse la chaîne** : +410 uu/s, mais le nez pique de −12 à −17°, la
  voiture monte (vz +138) et ne retouche plus. Rejouer Titan avec les commandes du bot après ce dash
  (throttle, steer, powerslide) garde la chaîne : ce n'est pas l'après-dash.
- **Banc : état complet dans la trace** (`vx vy wx wy wz` et orientation), et `lab`
  `restate.py` repose RocketGPU dans cet état (reproduction exacte au dixième). Grille depuis
  l'état réel du bot juste avant son 3e dash (`dash3.py`) : à 45-55°, le dash réussit si on
  attend, et le steer, le powerslide et le cancel n'y changent rien. Le bon délai varie selon le
  coup d'envoi (2875 ≤ 2 ticks, 669 ≥ 4, 5989 ≥ 6) ; **la règle est un état : roulis déjà ≥ +0,5°
  du côté du dash et nez ≥ −12°**. Le premier tick qui les remplit réussit dans les 6 cas.
- **Changement** : `FlatDiagonal` = 1. Décollée à plat, la voiture choisit son côté au décollage,
  attend roulis ≥ `FlatDashMinRollDeg` (0,5°) dans ce sens et nez ≥ `FlatDashMinNoseDeg` (−11,5°),
  puis dashe en diagonale ; dash latéral au bout de `FlatWaitTicks` (10) sinon.
- **Résultat** (tous scénarios, banc fidèle) : enchaînés 78 → **70**, SCORE 1,2420 → **1,2183**
  (banc brut 1,2237 → 1,2174 ; départ perturbé 52 → 49 enchaînés). Coups d'envoi : vitesse à
  l'arrivée 1670 → **2005** (Titan 2290), temps **+1,8 %** sur Titan en moyenne, 6 sur 13 plus
  rapides que lui (2875 1,240 s contre 1,266 ; 6469 1,228 contre 1,233 ; 120 1,349 contre 1,400) ;
  dashes 60 → 53 (Titan 55). **Toutes les arrivées sur les roues** (avant : souvent en tonneau).
- **Décision : gardé**, à l'encontre de la règle « dashes enchaînés d'abord ». Romain a demandé de
  trouver l'écart de vitesse, la ressemblance progresse (vitesse et instants de Titan, arrivée
  propre) et le nombre de dashes reste au niveau de Titan. Pour revenir à l'ancien comportement :
  `ChainDash/params.json` = `{ "FlatDiagonal": 0 }`.
- **Reste** : départs lancés (669, 1118, 5989) 0,06-0,07 s derrière Titan ; certaines chaînes se
  posent avant l'arrivée (4489, 7774) ; jeu ouvert toujours 0.

## 2026-12-05 — tests longs : jusqu'au supersonique (`--long`)

- **Pourquoi** (demande de Romain) : chaque scénario s'arrête là où Titan atteint 2200 uu/s, donc
  le banc ne disait pas si le bot y arrive. Sur les coups d'envoi, Titan continue tout droit
  2200-2500 uu après la fin du cas ; en jeu ouvert, il tourne ou ralentit bien plus tôt.
- **Changement (banc, pas le bot)** : `extend_scenarios.py` → `scenarios_long.json` (cible
  +1500 uu sur 10 coups d'envoi, +987 à +1435 sur les 3 autres, +210 à +420 en jeu ouvert ; référence
  = franchissement de Titan dans le replay ; `time_to_supersonic` de Titan). Banc `--long` (départs
  générés +1500 uu), colonnes `tSS`/`titSS`, ligne « supersonique atteint » ; GoToBot `--long`.
  `scenarios.json`, le score et les poids sont inchangés : le banc court reste comparable.
- **Mesure de référence, banc fidèle long** : SCORE **1,2238** (sans dash 1,0132). Coups
  d'envoi : supersonique atteint **7/13** (Titan 13/13), **+0,51 s** après Titan sur ces 7 cas,
  vitesse à l'arrivée 2165 ; temps +5,1 % sur Titan, 2/13 plus rapides. Jeu ouvert 0/3. Départs
  générés : 16/32.
- **Constat** :
  1. La chaîne casse après 2-3 dashes sur presque tous les coups d'envoi (3/4 enchaînés), puis
     la voiture reste au sol 20 ticks et relance par **le grand saut d'entrée, à 1500 uu/s : 0,65 s
     en l'air** avant le dodge (2875 : ticks 154 → 233). C'est là que part la demi-seconde.
  2. La chaîne est fragile : 2875 enchaîne 5/6 au banc court et 2/4 au long, avec les mêmes
     réglages. Seule la cible change (plus loin dans le même axe), donc l'écart de cap vu par le
     contrôleur, et ça suffit à casser la chaîne au 3e dash.
  3. Sans dash, la conduite au boost bat Titan sur la distance longue (669 : 1,674 s contre 1,736),
     parce qu'elle brûle tout le boost (Titan n'en utilise que ≈ 9).
- **Piste suivante** : (a) relancer une chaîne cassée à haute vitesse comme Titan en jeu ouvert
  (petit saut quand la voiture retombe, dodge 3 frames plus tard), pas par le grand saut d'entrée ;
  (b) rendre le 3e dash insensible au cap (fragilité 2875).
- Dossiers : ChainDash/bench/20261205_165842_eval (long) ; court au même moment : SCORE 1,2183.

## 2026-12-05 — atteindre et tenir le supersonique (tests longs)

- **Changements** (un par un, chacun mesuré sur 8 conditions : court/long × fidèle, brut, deux
  départs perturbés ; total des dashes enchaînés) :
  1. `SteerWithDashTicks` 8 → **3**. À 8, le braquage du côté du dash chevauche le contact suivant :
     la voiture s'écrase au sol au lieu de rebasculer (2875 long : posée à z 24,7 au 3e dash). Titan
     braque ≈ 1 frame. Total 697 → **802**. Gardé.
  2. `EntryPushSpeed` = **1500** (nouveau) : une relance au-dessus de 1500 uu/s garde throttle et
     boost pendant la montée (sinon 40 ticks sans rien pousser). Supersonique 13/13 coups d'envoi
     dans toutes les conditions longues ; total 802 → 781 (cas qui arrivent plus tôt, pas de
     chaînes cassées). Gardé.
  3. `StopSpeed` 2150-2280 : rejeté (moins de dashes, Titan continue à dasher à 2300).
  4. `DodgeAngleSupersonicDeg` = **90** au-dessus de `SupersonicDashSpeed` = **2150** (nouveau) :
     Titan dashe à 85-105° une fois à 2300. À 65°, le dash à 2297 fait pivoter la voiture (1620 :
     lacet 81 → 147°, glissade 2300 → 1464, 756 uu à côté). Total 781 → 749 (les chaînes à 65°
     continuaient en dérivant : 669 +118 uu, 18 synth −194 uu), score meilleur sur 7 conditions sur 8,
     arrivées à 2290-2300 dans l'axe. **Gardé contre la règle « enchaînés d'abord »** (ressemblance,
     demande de Romain) ; retour : `{ "SupersonicDashSpeed": 9999 }`.
  5. `EntryMaxSpeed` = **2200** (nouveau) : pas de grand saut d'entrée au-dessus (au sol, le
     throttle tient 2300). Neutre à légèrement meilleur. Gardé.
  6. `ChainMaxZ` (pas de dash au-dessus de z 29-31) : pire partout, code retiré.
  - Relance basse depuis un sol plat (grille RocketGPU, `restart.py`) : impossible, le dodge en
    montée n'est pas amorti avant 0,15 s de flip.
- **Résultat** (banc fidèle) :
  - court : SCORE 1,2183 → **1,2146**, enchaînés 70 → **78** (coups d'envoi 40 → 45) ;
  - long : SCORE 1,2238 → **1,1248**, enchaînés 107 → **143** (coups d'envoi 44 → 57) ;
    supersonique **13/13** coups d'envoi (avant 7/13), **+0,19 s** après Titan (avant +0,51 s sur
    7 cas), vitesse à l'arrivée 2165 → 2202 ; départs générés 16 → 27/32 ;
  - total 8 conditions : 697 → 749. En recul : long avec départ perturbé (dvz 2,5, dv −9),
    98 → 77 enchaînés.
- **Reste** : 1118, 5568, 8653 (long) arrivent **sur le toit** à ≈ 1990 uu/s : le 6e dash part à
  z ≈ 31 en montée et la voiture ne retouche plus (déjà le cas avant cette itération). 2875 et 6469
  long : la chaîne casse au 3e dash puis relance (1/3). Jeu ouvert toujours 0 dash.
- **Piste suivante** : chaîne au supersonique comme Titan (90°, roulis ±15-25°, un dash toutes les
  0,1-0,15 s ; la nôtre se pose après le premier dash latéral) ; éviter le 6e dash en montée.
- Dossiers : ChainDash/bench/20261205_final_court, ChainDash/bench/20261205_final_long.

## 2026-12-05 — banc de départs lancés (`--moving`)

- **Pourquoi** (demande de Romain) : les scénarios partent surtout à l'arrêt ; le chaindash doit
  tenir quel que soit le départ.
- **Changement (banc, pas le bot)** : `generate_moving.py` → `scenarios_moving.json`, 48 départs,
  graine 2026 : 400-2250 uu/s (4 tranches de 12), au sol 25 / atterrissage 14 / rebond 9, glissade
  ±12°, cible à ±40° à 1000-3000 uu, boost 0-100. Banc `--moving` (pas de synth en plus) ; GoToBot
  `--moving` (throttle tenu pendant qu'un départ lancé se pose, sinon −525 uu/s²). Critère du skill :
  ne reculer ni sur le court, ni sur le long, ni sur les départs lancés.
- **Mesure de référence** (banc fidèle) : SCORE **1,1852**, sans dash **1,0361** : sur départ lancé,
  le chaindash est nettement plus lent que la conduite au boost. Dashes : 74 au total, **40
  enchaînés** ; 17 cas « 0/1 » (le dash d'entrée puis rien), 14 sans aucun dash ; supersonique 29/48.
  Par type (temps/idéal, chaindash contre sans dash) : sol 1,112 / 1,026 (27 enchaînés sur 25 cas),
  atterrissage 1,091 / 1,049 (**3 enchaînés sur 14 cas**), rebond 1,119 / 1,040 (10 sur 9 cas).
- **Constat** : depuis le sol à haute vitesse, la seule entrée est le grand saut (≈ 0,6 s en l'air) ;
  sur 1000-2000 uu, le cas finit juste après le dash d'entrée (lance-30 : 1777 uu/s, 1663 uu). Les
  départs en atterrissage ne profitent pas de la relance basse de Titan (sauter à l'impact, dodge
  3 frames plus tard, z ≈ 25-28) : le bot attend d'être posé puis fait le grand saut.
- **Piste suivante** : (a) entrée « à l'atterrissage » comme Titan en jeu ouvert ; (b) au sol à
  haute vitesse, choisir entre grand saut et conduite au boost selon la distance restante.
- Dossier : ChainDash/bench/20261205_moving_ref.


## 2026-12-05 — GoToBot `--moving` : la cible glissait sur le côté pendant l'attente

- **Constat** (Romain, en jeu) : sur les départs lancés, le bot tourne trop d'un côté et rate son
  premier dash. Le state setting est correct (pitch/yaw/roll dans le bon ordre, vitesse cohérente
  avec le nez). La cause est la phase `Settle` de GoToBot : pour un départ au sol, la voiture roule
  tout droit sans viser pendant 0,2-0,6 s le temps de se poser, alors que la cible reste fixe.
  Estimation sur les 30 départs au sol/rebond, cible/nez après 0,3 s puis 0,6 s : lance-15
  −12° → −43° → −102°, lance-35 −13° → −50° → −127°, lance-11 −14° → −18° → −96°.
- **Changement (banc en jeu, pas le bot)** : à la fin de `Settle`, tout le scénario (cible + droite
  de mesure) est translaté du trajet fait pendant l'attente, et le chrono part de là. La course
  démarre avec la géométrie prévue (distance, angle cible/nez ±40°). Le banc hors jeu n'a pas de
  phase d'attente : inchangé.
- **Conséquence** : les mesures GoToBot `--moving` antérieures sont faussées pour les départs au
  sol ; à refaire.

## 2026-12-05 — chaindash adaptatif : juste ce qu'il faut pour passer supersonique

- **Demande de Romain** : ne pas brûler de boost ; selon la vitesse de départ, ne faire que le
  nécessaire — si un seul wavedash suffit à passer supersonique, on ne fait qu'un wavedash, puis on
  garde le supersonique sur les roues.
- **Constat de départ** (ses 18 départs écrits à la main, `state_setting_chaindash.py`, banc fidèle) :
  à v0 ≥ 1500, l'entrée de Titan booste toute la montée (`EntryPushSpeed`), dodge à 2120-2290 avec le
  nez à −18°, la voiture frotte sur l'avant de la caisse, le roulis du dodge continue jusqu'à −110°,
  jamais sur les roues : supersonique atteint puis perdu (L3 : 2289 → 2063). Le powerslide
  (`HandbrakeTicks` 8/30/999) n'y peut rien : les roues ne touchent pas. Sans boost à la montée, L3
  se pose bien à 2200… puis la chaîne relance un dash latéral et retombe à 2110.
- **Changements (logique, `ChainDash.cs`)**, chacun mesuré :
  1. **Croisière** (`CruiseSpeed` 2200, `CruiseReEntrySpeed` 2100) : à 2200, plus de dash ni de
     boost, throttle seul (il tient la vitesse au sol) ; pas de nouvelle entrée avant 2100. **Seulement
     au sol ou après un wavedash simple** : appliquée à une chaîne de Titan en plein balancement, la
     voiture se pose penchée, rebondit et perd le supersonique (tests longs, arrivées ≥ 2200 : 25 → 11).
     La chaîne continue donc tant qu'elle tient.
  2. **Wavedash simple adaptatif** (`WaveGain` 450, `WaveBoostGain` 300) : à l'entrée, si
     vitesse + 450 (+ 300 s'il reste du boost) ≥ 2200, au lieu de la séquence de Titan : saut, à plat
     nez +10° (`WaveNoseDeg`), boost seulement tant que vitesse + 450 < 2200, **dodge avant** à z ≤ 30
     en descente (`WaveDodgeZ`), pas de cancel. Grille : à z 40 front flip (nez −36°), le cancel ne
     change rien sous z 35, nez 10° le meilleur. L3 : posé 3 ticks après le dodge, **2286 tenus
     jusqu'à l'arrivée, 0 boost**.
  3. **Dodge droit devant, cible dans l'axe** (`WaveMaxAngleDeg` 5) : viser la cible avec le dodge
     est pire (composante latérale amplifiée par la vitesse, voiture posée en biais : A0 2164 → 2131,
     plus l'angle est grand, pire c'est). On tourne au sol d'abord.
  4. **Garde-fou de distance** (`WaveTime` 0,95 s) : pas de wavedash si la cible est plus près que
     vitesse de vol (boost compris) × 0,95 s ; sinon l'entrée de Titan comme avant. Sans lui :
     supersonique 29 → 19 sur les départs lancés (arrivée pendant le vol).
  - `LandHandbrakeTicks` (powerslide à la réception) : 8 et 15 ticks ne changent rien, laissé à 0.
- **Résultat** (banc fidèle, `--min-contact 2` ; référence entre parenthèses) :

  | banc | enchaînés | supersonique | arrivées ≥ 2200 | boost | temps / sans dash |
  |---|---|---|---|---|---|
  | court | 78 (78) | 7 (7) | 6 (6) | 413 (413) | 1,1891 (1,1891), identique |
  | long | 143 (143) | 40 (40) | 26 (25) | **547 (615)** | **1,0950** (1,0962) |
  | lancés générés | 41 (40) | 30 (29) | 13 (14) | 497 (504) | **1,0645** (1,0694) |
  | manuels (18) | 12 (10) | 16 (15) | **11 (4)** | **168 (198)** | **1,0590** (1,0639) |

  Départ perturbé (`--start-dvz 2.5 --start-dv -9`) : court identique, long et lancés sans recul
  (boost 936 → 870 sur le long). Ressemblance Titan : 2875 et 5325 inchangés (banc court identique).
- **Par départ manuel** : L3, L4, D1, D2, B0 arrivent à 2286-2289 (avant 2063-2296) avec 0 boost
  (avant 8-15) ; A0/A1 2236 (1750/2175) ; A3 2230 (1463) ; P0 2079 (1808). Le wavedash coûte
  ≈ 0,05-0,07 s sur 2000 uu (vol de 0,95 s contre dodge à 0,62 s), gagne 0,1 s sur 5000 uu (D2).
  L5 (2200 au départ) : croisière sans boost, arrive à 2200 au lieu de 2299 (+0,037 s), voulu.
- **Décision** : gardé (aucun recul d'enchaînés ni de supersonique, moins de boost).
- **Piste suivante** : validation en jeu (`GoToBot : ChainDash (manuel)` + `state_setting_chaindash.py`) ;
  départs en atterrissage (R0, R1) : relance à l'impact comme Titan au lieu d'attendre d'être posé ;
  wavedash plus court (le vol de 0,95 s est le gros du coût sur 2000 uu).
- Dossiers : ChainDash/bench/20261205_adaptatif (court, long, moving, manuel) et
  ChainDash/bench/20261205_adaptatif_ref (référence).

## 2026-12-06 — rangement : tous les tests dans `tests/chaindashes/`

- **Demande de Romain** : garder dans le dépôt principal la seule action `RedUtils/Actions/ChainDash.cs`,
  utilisable par n'importe quel bot ; tout ce qui sert aux tests va dans `tests/chaindashes/`.
- **Déplacé** dans `tests/chaindashes/` : `ChainDash/` (ce dossier), `ChainDashBench/`, `GoToBot/`,
  `replays_titan/`, `state_setting_chaindash.py`. Disposition relative inchangée entre eux.
- **Sorti de `ChainDash.cs`** vers `tests/chaindashes/GoToBot/ParamsIO.cs` (lié dans le banc comme
  `Scenario.cs`) : les plages de recherche (`ParamsIO.Ranges`, ex-attributs `[ChainDashRange]`), la
  lecture / écriture de `params.json`, la recherche du dossier `ChainDash/`. La trace tick par tick
  en jeu passe dans GoToBot (`AfterAction`). L'action n'utilise plus que les défauts du code
  (`new ChainDash(cible)`) ou les `ChainDashParams` passés par le bot : **une version gardée doit
  être écrite dans les défauts du code**, `params.json` ne sert qu'aux tests.
- `ChainDashBench` retiré de `Bot.sln` (hors solution, comme GoToBot). VS Code, `.gitignore`,
  `CLAUDE.md` et le skill suivent les nouveaux chemins.
- **Nouveau** : `manual_to_bench.py` + `ChainDashBench --manual` (`scenarios_manuels.json`) pour jouer
  au banc les départs de `state_setting_chaindash.py`.
- **Vérification** : les quatre bancs (court, long, lancés, manuels) redonnent des `results.csv`
  identiques à ceux d'avant le déplacement.
