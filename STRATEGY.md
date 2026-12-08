# Arbre de décision — RedBot

## Légende
- `→` : action à effectuer
- `| fallback` : si l'action principale échoue (ex: FindShot ne trouve rien), utiliser cette action à la place
- Indentation : niveau de condition imbriquée

## Actions disponibles
| Nom | Description |
|-----|-------------|
| `Drive(Balle)` | Conduite vers la balle |
| `Arrive(BackupPosition)` | Arrivée face à la balle sur la position de soutien (2500u goal-side de la balle, décalée back post) |
| `Cover(DefensivePosition)` | Tenue de poste du dernier homme (`Fixes.GoalieCover`) : rejoint le poste **en se présentant face à la balle** (staging du côté opposé à la balle → arrive nez dans le bon sens), s'y arrête et pivote pour garder le nez sur la balle. Sans le flag : ancien `Arrive(DefensivePosition)` (20% but→balle) |
| `Drive(ShadowPosition)` | Conduite vers le point à 60% entre notre but et la balle — le bot fait face à la balle |
| `Drive(Pressing)` | Conduite vers le point à 1100u goal-side de la balle — vient presser le porteur adverse |
| `Drive(Contest)` | Conduite vers le point à 500u goal-side de la balle — l'Attacker challenge le porteur en défense (2v2, Support couvre) |
| `Shot→Save` / `Arrive→Save` | Priorité défensive absolue : la balle va rentrer dans notre but, tir de dégagement ou interception d'urgence **temporisée** (Arrive qui arrive pile à l'heure sur le point d'interception) |
| `Shot→Dégagement` | Balle dangereuse dans notre tiers (Attacker) : tir loin de notre but |
| `Drive→GoalSide` | Repli entre la balle et notre but avant tout contact — anti-CSC |
| `FindShot(LeurBut)` | Cherche un tir vers le but adverse |
| `FindShot(Dégagement)` | Cherche un tir pour dégager loin de notre but |
| `GetBoost` | Va chercher le meilleur gros boost disponible |
| `Kickoff` | Speedflip vers la balle au kickoff |
| `Dodge(Balle)` | Dodge en direction de la balle (50/50) |
| `Rotate(destination)` | Sortie de rotation après un contest/tir (`Fixes.RotationMode`), en **trois temps**. **① LANCEMENT** — on ne vise PAS l'objectif : presque droit devant (cône `LaunchMaxAngle` ≈ 4,6°), on prend de la vitesse d'abord ; ce cône serré est aussi ce qui garde ouverte la fenêtre d'alignement (0,1 rad) que `Drive` exige pour speedflipper — viser le pad la refermerait et le bot ne flipperait jamais. Sortie à `LaunchExitSpeed`. **② PAD** — gros pad du **côté de rotation** (`Rotation.RotationSide` : opposé à la balle si elle est franchement latérale — pour ne pas repasser dans le jeu ; mais si elle est **centrale** (< `CentralBallWidth`), le côté le **moins cher**, celui vers lequel on va déjà, position + élan. Aucun côté ne met hors du jeu dans ce cas, et traverser pour les pads d'en face coûte le temps et le boost que la rotation est censée économiser), **le plus proche** (le détour ne sert que de garde-fou, pour écarter le pad du coin adverse). _On trie sur la distance et non sur le détour : ce qui compte est **quand** le boost arrive — pris tôt il finance toute la rotation, pris à la fin il ne finance rien. Mesuré : le tri par détour élisait le pad du fond, atteint après 5,6 s à 0 boost avec la vitesse tombée à 1066._ Braquage borné par `ArcMaxAngle` comme partout — arrivée orientée extérieur/notre but. **③ ARC** — courbe (`ArcMaxAngle`) vers le replacement. _Aucun filtre d'angle sur le choix du pad : aller large EST le principe de la rotation. Les « moins de 45° » décrivent le cap d'arrivée sur le pad, que `PadExitDirection` produit déjà._ Trajectoire décidée **une seule fois** et tenue. Utilise `Drive.PreserveSpeed` : jamais de freinage pour tourner, jamais de frein à main |
| `FastDrift(direction)` | Demi-tour rapide au frein à main vers une orientation cible : braquage plein + frein à main, sans throttle ni boost, jusqu'à l'alignement. Non-interruptible. Précondition : de la vitesse. Expose `ShouldStart`/`SlideDistance` : `Drive` s'en sert pour **anticiper** le drift quand une direction de sortie (`ExitDirection`) est demandée. Déclenché **seulement sur un point proche** (< `DriftMaxDistance` = 1000u) et à plus de 57° d'écart : de près le drift est le moyen le plus rapide d'y arriver (le rayon de virage ne permet pas de le prendre), de loin il ferait perdre plus de vitesse qu'un arc normal |
| `Wavedash(direction)` | Saut + dodge à l'atterrissage pour gagner de la vitesse. **Délai de relance : 0,1 s au sol** (`Drive`, `timeOnGround > 0.1f`) — **mesuré** au banc (série `Y*`, balayage 0,02 → 0,45 s). À 0,02 s le dash suivant partait pendant que le flip précédent agissait encore sur la rotation : le nez remontait malgré un pitch piqué, la séquence glissait et le dodge partait nez bas, donc en front flip. Cet état n'est exposé par aucun champ de `Car` et le state setter le remet à zéro — rejouer la pose exacte (position, vitesse, rotation, **vitesse angulaire**) ne reproduisait pas l'échec, seul le balayage du délai a pu le chiffrer. **Jamais de dodge nez piqué** (`MinDodgeNoseAngle` = −10°) : un dodge avant sur un nez déjà bas l'enfonce encore et la voiture repart en front flip au lieu de replaquer les roues — on redresse à fond et on atterrit à plat, sans gain mais sans dégât. La phase « nez en bas » de la variante boostée est plafonnée (`BoostDownMaxTime`) : une rotation résiduelle d'enchaînement la faisait passer de 0,12 s à 0,38 s, tout le séquencement glissait et le redressement n'avait plus le temps. Direction **bornée à 20°** du nez (`MaxDirectionAngle`) : au-delà le dodge part de biais et coûte plus de vitesse qu'il n'en rapporte. Plafond appliqué **dans l'action**, pas chez l'appelant — c'est une limite physique de la manœuvre. La variante boostée tient aussi le lacet/roulis en vol (`AimAt` à chaque tick) : elle ne pilotait que le pitch et dérivait. Les flips de `Drive` visent `finalTarget`, la même cible que la garde d'alignement — ils visaient `Target`, donc le bot se croyait aligné puis flippait ailleurs |
| `Park(position, direction)` | **Se garer** (`Fixes.ParkPlacement`) : s'arrêter sur un point, nez dans une direction, à 100 uu / 10° près. **Remplace `Arrive(BackupPosition)` et `Cover(DefensivePosition)`** (direction = vers la balle, re-ciblée à chaque tick ; détour par un pad conservé, intents inchangés). Au-delà de 2800 uu, trajet avec `Drive` ; plus près, `ParkController` : **bon côté** → rejoint la ligne d'arrivée (droite passant par le point dans la direction voulue) en amont et la suit en freinant ; **déjà orienté, cible derrière** → marche arrière ; **sinon** → droit sur la cible en freinant, puis **demi-tour sur place** (allers-retours avant/arrière braqués en sens opposés). Sur la ligne, freinage jusqu'à zéro et petits allers-retours tant que cap ou écart latéral ne sont pas bons. Pas de grande boucle : les placements sont dos au but ou à un mur. Banc hors jeu `tests/parking/` (621 scénarios, 100 % garés) |
| `ChainDash(cible)` | **Seule manœuvre de prise de vitesse de `Drive`** (`Fixes.ChainDashTravel`) : là où `Drive` lançait un speedflip ou un wavedash, il lance un `ChainDash` en sous-action, qui choisit lui-même wavedash simple (s'il suffit à passer en croisière, 2200) ou entrée de Titan + chaîne de micro-dashes, puis croisière au throttle. Tous les déplacements passant par `Drive` (Arrive, Cover, Rotate, GetBoost, tirs, Save, Fifty, Dribble, `SetDrive`), tous en profitent. Lancement : au sol à plat, aligné sur la cible (< 0,1 rad), 0,1 s au sol depuis la dernière manœuvre, cible à plus de 1 s, plus de vitesse demandée (`TargetSpeed`) ; pas de plancher de vitesse (la chaîne part de l'arrêt). Sans `WasteBoost` : chaîne sans boost. `Drive` reprend au sol après la manœuvre (wavedash posé, chaîne cassée, croisière), ou **en vol** si la cible est à moins de 0,5 s ou la vitesse > `TargetSpeed` + 200 (pacing d'`Arrive`, saut d'un tir). **Jamais un verrou** : `Drive` reste interruptible pendant une chaîne. Plus de wavedash de mur ni de réception. Inchangés : `AllowDodges = false` (aucun dash), half-flip en marche arrière, speedflip du `Kickoff` |

---

## Correction de frappe par simulation (`Fixes.ShotSearch`)

Se greffe **par-dessus** l'arbre de décision : ne choisit jamais l'action, corrige seulement les inputs d'un tir déjà engagé.

**Quand.** Au tick où la voiture quitte le sol pendant un `JumpShot`, un `DoubleJumpShot` ou un `AerialShot`. C'est le seul instant où l'état d'une voiture en l'air est exactement connu — les compteurs de saut absents du paquet RLBot y valent leur vraie valeur — et c'est aussi le moment où `Shot` cesse d'appeler sa sous-action `Arrive` ou `Drive`, donc où sa loi de commande devient rejouable. Les tirs qui ne décollent jamais (`GroundShot`, `QuickShot`) ne sont pas concernés.

**Quoi.** Une recherche part sur un thread de fond. Elle simule d'abord dans RocketSim **ce que le tir va faire** (`ShotReference` rejoue la branche aérienne de `Shot.Run`), puis rejoue la même trajectoire en imposant une autre assiette — braquage/lacet, tonneau, boost — sur un bloc de 8 ticks consécutifs. Chaque candidat est noté sur la vitesse de balle après contact et le franchissement du plan de but.

**Partage de préfixe (perturbation en fin de vol seulement).** On ne balaye les blocs que dans la **fenêtre finale** avant le contact (`ShotSearch.SweepWindowTicks`, ~0,5 s), pas sur tout le vol. Tout ce qui précède cette fenêtre est identique pour tous les candidats : la référence le simule **une seule fois**, l'arène est snapshotée à l'entrée de la fenêtre (RocketSim repose l'état physique complet, compteurs de saut/flip compris), et chaque candidat repart de ce snapshot. Le coût passe de `N × horizon` à `horizon + N × fenêtre`. Effet de bord voulu : un bloc tardif est loin dans le futur quand la réponse asynchrone revient, donc encore entièrement applicable — contrairement aux blocs précoces, souvent déjà écoulés à la lecture. `Fixes.ShotSearchValidateBranch` rejoue la référence depuis le snapshot et la compare au run direct : une ligne `[ShotSearch] DERIVE BRANCHE` signale une restauration d'arène infidèle (sinon le partage est bon).

**Application.** `MyBot.AfterAction` écrase assiette et boost pendant les 8 ticks du bloc retenu, et **seulement si le plan bat la référence**. Le saut reste à l'action : il porte la mécanique du double saut et du dodge, la contrarier annulerait la frappe. Aucun bloc ne peut commencer avant le tick où la réponse sera lue (latence mesurée × 1,5) — un plan qui agit avant qu'on le connaisse est inapplicable.

**Repli.** `Fixes.ShotSearch` à false : la recherche tourne et loggue toujours sous `Fixes.DebugShotSearch`, sans toucher aux inputs. Sans `RocketSimC.dll` à côté de `Bot.exe`, tout est inerte et le bot joue comme avant.

---

## Calcul de l'état de possession

ETA = temps avant que le joueur puisse intercepter un slice de `Ball.Prediction`, via `Drive.GetEta`.

> **`Drive.GetEta` — modèle d'accélération.** Le calcul intègre la vraie courbe d'accélération au sol
> depuis la vitesse **actuelle** de la voiture (`Drive.TimeToCoverDistance`) : throttle de 1600 uu/s²
> à l'arrêt jusqu'à 160 à 1400 uu/s (0 au-delà de 1410), plus 991,667 tant qu'il reste du boost,
> consommé à 33,3/s, plafond 2300.
> Auparavant un `MathF.Max(..., 1400)` supposait la voiture **déjà lancée à 1400 uu/s** — aucun modèle
> d'accélération au sol n'existait. Une voiture à l'arrêt était donc créditée d'une vitesse qu'elle
> met ~0,8 s à atteindre : sur DEF1 l'ETA annonçait 1,11 s pour un trajet en demandant 1,45 s, et le
> bot s'engageait sur des interceptions physiquement hors de portée (il « se faisait outspeed »).
`ourEta` = min sur notre équipe, `theirEta` = min sur l'équipe adverse **− 0.15s**
_(les adversaires flippent dans la balle, `Drive.GetEta` ne le modélise pas → on est pessimiste)_.

| État | Condition |
|------|-----------|
| `NOT POSSESSED` | `ourEta − theirEta > 0.4s` |
| `POSSESSED` | `ourEta − theirEta < −0.4s` **ET** `theirEta > 0.9s` **ET** pas de balle-projectile |
| `CONTESTED` | tout le reste |

**Fenêtre de contestation (0.9s)** : arriver 0.4s avant un adversaire qui est sur la balle
dans 0.5s, ce n'est pas de la possession — c'est un 50/50.

**Balle-projectile** : si l'adversaire a touché en dernier ET `|Ball.Velocity| > 800 u/s`,
son ETA explose (la balle le fuit) et ça se lit à tort comme de la possession pour nous.
Or personne ne contrôle cette balle → on force `CONTESTED` pour aller la challenger.

**Hystérésis (0.25s)** : un nouvel état doit tenir 0.25s avant d'être adopté.
L'estimateur d'ETA est une fonction en escalier (premier slice atteignable) : sans ça,
une seule frame bruitée bascule toute la stratégie. L'état brut est loggé (`raw=`)
quand il diffère de l'état retenu.

---

## Kickoff
- Coéquipier plus proche de la balle  →  `GetBoost`
- Je suis le plus proche              →  `Kickoff` (non-interruptible)

---

## Hors kickoff

### Priorités défensives (`TryDefensivePriority`, tous rôles, avant tout le reste)
Évaluées à chaque tick avant la logique standard (Support ou Attacker). Contrôlées par les flags de `Fixes.cs`.

1. **SAVE** _(si `Fixes.DefensiveOverhaul`, **Attacker et solo uniquement**)_ — **on n'engage que sur une slice atteignable dans le bon angle** : `InterceptSlack` utilise l'**ETA directionnel** (`Drive.GetEta(car, target, arrivalDirection)`, direction = face à la balle), et non `Movement.EtaFor` qui ignore l'alignement et déclarait jouables des slices qu'on ne pouvait pas atteindre de face. Tant qu'aucune slice ne passe, on ne temporise pas : `Drive→RepliSave` rentre **à pleine vitesse** vers notre but **en contournant la balle** (`SaveAvoidBallRadius`), et on engage dès qu'une slice devient jouable. _C'est le manque de vitesse dans cette phase qui faisait rater les saves : l'`Arrive` dose sa vitesse pour arriver pile à l'heure, donc sur une interception lointaine il roulait au ralenti et arrivait lent et hors de position._ — `Ball.Prediction.FindGoal(adversaire)` voit la balle franchir NOTRE ligne. Le Support n'y touche pas : il tient la couverture du but. Avec la règle de proximité de `ComputeRole` (ci-dessous), l'Attacker EST le plus proche de la balle → c'est lui qui sauve, l'autre couvre. Sans cette garde, les deux bots déclenchaient la save ensemble et convergeaient sur la balle.
   - **CHALLENGE d'abord** _(si `Fixes.ChallengeOverDriveSave`, **Attacker et solo uniquement**)_ — la prédiction voit souvent un but simplement **parce que l'adversaire porte la balle vers notre cage** (elle ignore sa voiture et extrapole tout droit). Si c'est en réalité un **50/50 à nos pieds** — adversaire le plus proche **et** nous à < `FiftyChallengeRange` (600u) de la balle, balle basse (`z` < `ChallengeMaxBallHeight` = 300u, dribble sol) **et** on est **goal-side** — on déclenche un `Fifty` pour disputer la balle au lieu de reculer en save passive. Placé **avant** les deux circuits de save (décision indépendante de `Fixes.UnifiedSave`). **Réservé à l'Attacker** : un Support qui challengerait ici abandonnerait sa couverture → les deux bots iraient sur la balle. Le `Fifty` reste interruptible : si la trajectoire devient un tir cadré imparable, on repasse en save au tick suivant.
     _Signal visible dans le log : champ `challenge=oui/non` (+ `ballZ=`)._
   - `FindShot(OurGoal, shootAwayFromGoal: true)` → `Shot→Save` si un tir est jouable
   - Sinon, interception d'urgence **temporisée** sur la trajectoire → `Arrive→Save`.
     - **Slice ciblée** = la **plus tôt** atteignable avec une petite **marge de confort**
       (`SaveInterceptMargin` = 0.1s), via `FindSaveInterceptSlice`. On va **au-devant** de la balle
       (haut, loin du but) au lieu de l'attendre devant la cage (ce que faisait « la dernière slice »,
       trop passif) — sans viser un point à **marge nulle** (« la première slice », trop fragile). La
       marge est une **préférence, pas une barrière** : si aucune slice ne l'offre (balle rapide,
       fenêtre étroite), on retombe sur la **plus tôt atteignable tout court**, même serrée — un save
       juste vaut mieux que pas de save, et le pacing empêche le dépassement de toute façon.
       L'atteignabilité (`InterceptSlack`) passe par **`Movement.EtaFor`** — le moteur documenté pour
       « aller à un point au sol » — donc la sélection est cohérente sur un seul moteur.
     - **Point de contact déduit de la DIRECTION de la balle** (`GoalSideContact`) : on se place sur le
       chemin de la balle, côté but, décalé de `rayon + demi-voiture` pour la **bloquer de face** — plus
       juste qu'un décalage vers le centre du but sur un tir qui rentre en angle. Sur une balle lente
       (`< SlowBallSpeed` = 300u) la vitesse n'indique rien → repli sur « vers notre but ». Le filtrage
       devant la ligne reste fait par `ContactInFrontOfGoal` (pas de clamp dans `GoalSideContact`, sinon
       une slice déjà dans le filet passerait le test).
     - **Exécution** = `Arrive` (et **non** `Drive`), `arrivalTime` = l'instant du slice, **sans direction
       d'arrivée**. Un `Drive` fonce à `MaxSpeed` + boost et **ne freine jamais** → il dépasse la balle
       (« passé trop devant »). `Arrive` dose sa vitesse (`distance / temps restant`,
       [Arrive.cs:59](RedUtils/Actions/Arrive.cs)) pour arriver **pile** quand la balle y sera. On ne lui
       donne **pas** de direction d'arrivée : sa mise en ligne recule le point d'approche de ~0.6× la
       distance vers notre but ([Arrive.cs:82](RedUtils/Actions/Arrive.cs)) et le planterait **dans le
       filet** sur un save profond — et ce shift ne s'active justement que lorsqu'on temporise. Le point
       de contact étant déjà devant la ligne et goal-side, le contact renvoie la balle vers le terrain
       sans qu'on ait à orienter la voiture.
     - **Répartition des moteurs d'ETA** : la *sélection* du point est un déplacement au sol → `Movement`
       (documenté, calibré) ; l'*exécution* est un contact approché → `Arrive`/`Drive.GetEta`, hors du
       domaine de Movement et mesuré meilleur en jeu. Le bon moteur à chaque phase, pas un seul partout.
2. **DÉGAGEMENT** _(Attacker uniquement, zone défensive)_ — déclenché si la balle est **dangereuse** : elle fonce vers notre but (`headingToUs`), OU elle est dans notre tiers **et** contestable (un adversaire à < 2500u d'elle). Une balle simplement posée sans adversaire proche n'est **pas** dégagée (cas DEF5 — on la contrôle). → `FindShot(Dégagement)` → `Shot→Dégagement`
   - **Sauf si `NotPossessed`** _(adversaire arrive > 0.4s avant nous, souvent il contrôle déjà la balle)_ : un dégagement suppose d'atteindre la balle en premier. `FindShot` ignore les touches adverses et s'accrocherait à un slice lointain que l'adversaire aura frappé bien avant (Shot→Dégagement fantôme). On saute alors le dégagement et on laisse la logique NotPossessed (`Drive→Contest` / `Fifty`) se rapprocher pour disputer le 50/50.
3. **GOAL-SIDE** _(Attacker uniquement, zone défensive, anti-CSC)_ — si on n'est pas entre la balle et notre but, on s'y replace AVANT tout contact (`Drive→GoalSide`) plutôt que de pousser la balle vers notre propre but en la poursuivant

Le Support garde toujours sa couverture (jamais concerné par 1, 2 et 3).

**Latch des tirs** : un `Shot` en cours n'est pas resélectionné tant que l'intent ne change pas
(`ShotInProgress`). Un `Shot` gère son propre cycle de vie — il rafraîchit sa cible toutes les 0.2s
et s'auto-abandonne via ses gardes internes. Rappeler `FindShot` à chaque tick jetait cet état et
imposait une cible choisie à froid, qui peut flip-flop d'un tick à l'autre sur les cas limites.

---

### Attribution des rôles (`ComputeRole`)
Score = ETA vers la balle + pénalité de 2s si l'angle car→balle→leur but dépasse 108°. Score le plus bas = Attacker.
- **Contrainte goal-side (prime sur le score)** : si **exactement un** des deux est goal-side, c'est **lui** l'Attacker, quel que soit l'ETA ; si les deux le sont (ou aucun), on retombe sur le score. « goal-side » = **pas clairement passé la balle** : le joueur qui aborde la balle par l'arrière le reste jusqu'au contact (profondeur ~0), tandis que celui qui la **dépasse ou la rate** (elle repart vers notre but, il se retrouve `GoalSideMargin` = 100u au-delà) devient ball-side et **passe Support**, le coéquipier resté goal-side reprenant l'attaque. Aucun court-circuit « déjà engagé » : rater la balle DOIT faire passer Support. Test symétrique → les deux bots s'accordent sans état partagé.
- **Sur la balle → Attacker par proximité** : une voiture à moins de `OnBallDistance` (600u) de la balle reçoit un score minuscule (`distance / MaxSpeed`), qui court-circuite l'ETA. Sinon, pour une voiture **en l'air** (Fifty engagé), `Movement.EtaFor` gonfle à plusieurs secondes → elle passerait Support et le coéquipier viendrait **doubler sur la balle**. Le calcul est symétrique (les deux bots évaluent les deux voitures pareil), donc ils restent d'accord sans état partagé. Même parade que `ContestDistance` dans `ComputeGameState`.
- **Départage d'égalité** : à score strictement égal (kickoff symétrique), l'index le plus bas est Attacker — sinon les deux bots se croient Attacker.
- **Hystérésis (0.3s)** : le titulaire garde son rôle tant que l'autre ne le bat pas de 0.3s. Les deux conditions sont complémentaires, donc les deux bots restent d'accord sans état partagé.

### SUPPORT _(coéquipier présent et mon score de rôle > celui du coéquipier)_
- **Sortie de rotation** _(`Fixes.RotationMode`, en tête de branche)_ — déclenchée au moment où l'on **perd le rôle d'Attacker** (le contest/tir vient d'être joué), **si le coéquipier est goal-side**. La bascule est **latchée dans `Run`** (fenêtre de 2s) et non détectée dans `SelectAction` : elle ne dure qu'un tick et tombe typiquement pendant une action non-interruptible (Kickoff, Shot), où `SelectAction` ne décide pas — le front serait perdu. Si l'allié n'est **pas** replacé, on est le dernier recours : pas de rotation, trajectoire courte = replacement classique ci-dessous. Une `Rotate` en cours n'est **jamais re-décidée** (on met seulement sa destination à jour) — c'est ce qui permet de tenir une vitesse au lieu de corriger sa direction à chaque tick. Réglage principal : `ArcMaxAngle` dans `Rotate.cs`
- État `NOT POSSESSED` **en zone défensive** _(ils ont la balle dans notre moitié)_ → `Cover(DefensivePosition)` — dernier homme, il couvre le but **boost ou pas**. Le `Cover` aborde le poste **via un point de staging** (côté opposé à la balle) : rouler droit au poste depuis n'importe où le ferait arriver **dos à la balle** et pivoter sur place (que la tenue gère mal) ; en passant par le staging, le dernier tronçon pointe vers la balle et il arrive **nez dans le bon sens**. Bascule directe (sans staging) si l'axe voiture→poste est déjà aligné avec poste→balle (`LineUpEnter`), avec hystérésis (`LineUpExit`) si la balle bascule de côté. Chaque tronçon (→ staging, puis → poste) est un `Drive` avec **direction de sortie** (`ExitDirection`) : Drive s'aligne en courbant sa trajectoire (line-up leg) ou, **si l'angle d'arrivée est trop grand**, enclenche un **fast-drift anticipé** (`FastDrift.ShouldStart`, calé pour finir la glisse au point). Le drift vit désormais dans `Drive`, plus dans `Cover`
  - En zone **offensive**, pas de repli : le Support monte en soutien (`Arrive(BackupPosition)` ci-dessous) pour servir de relais au pressing au lieu d'abandonner le terrain
- Collecte de boost _(hystérésis : entre si boost < 30, sort à ≥ 60)_ → `GetBoost` limité aux **gros pads goal-side de la balle** ; s'il n'y en a aucun, on se replace sans boost plutôt que de traverser le terrain
- Sinon → `Arrive(BackupPosition)` face à la balle

`BackupPosition` = 2500u goal-side de la **balle** (pas de l'attaquant, qui transmettrait ses erreurs de placement), décalée de 800u vers le poteau **opposé** à la balle (back post — deux bots jamais sur la même ligne), bornée au terrain (marge 400u).

Le décalage back post est une **rampe** sur ±1200u autour de `x = 0`, pas un `Sign()` : avec un signe, la cible saute de 1600u dès que la balle frôle l'axe central, ce qui dépasse le seuil de re-ciblage et recrée l'`Arrive` en boucle avec une direction inversée — le Support tourne alors en rond au lieu de se placer.

**Latch des actions** : `Drive`/`Arrive`/`GetBoost` ne sont **pas** recréés à chaque tick (la cible est mutée si elle dérive de < 800u). Recréer un `Drive` remet son `timeOnGround` à zéro, ce qui interdit dodges/speedflips/wavedashes (`Drive.cs:160` exige 0.2s au sol) — c'était la cause des replacements lents.

**Usage du boost (`wasteBoost`)** : un `Drive` ne boost et ne speedflip **que** si créé avec `wasteBoost: true` (`Drive.cs:143` coupe le boost sinon, `Drive.cs:170` idem pour le speedflip) — throttle seul plafonne à `MaxThrottleSpeed` (~1400 uu/s). Les déplacements où la vitesse gagne le duel sont donc en **full-send** : `Drive→Pressing`, `Drive→Contest`, `Drive→Balle`, `Drive→GoalSide`. Les placements de temporisation restent **cadencés** (boost gardé pour le duel) : `Drive→Shadow`, `Drive→Contour`, et les `Arrive` de replacement (`BackupPos`, `Couverture`). Le save (`Arrive→Save`) est lui aussi **cadencé** : Arrive dose sa vitesse pour arriver pile à l'heure sur l'interception — foncer dépasserait la balle.

---

### ATTACKER _(coéquipier présent et mon score de rôle ≤ celui du coéquipier)_ / SOLO _(pas de coéquipier)_

#### NOT POSSESSED _(ils ont la balle)_
- Temps avant que la balle passe à < 400u de moi < 1.5s → `Fifty` _(RedUtils/Actions/Fifty.cs)_
  - Approche : Drive vers intercept prédit
  - Contact (ballEta < 0.4s) :
    - z < 250u → Dodge plat
    - z < 400u → Saut + Dodge
    - z ≥ 400u → Saut + Boost + Dodge (aérien)
- Sinon, zone **Offensive** _(balle dans leur moitié)_ → `Drive(Pressing)` — on vient à 1100u goal-side de la balle mettre la pression ; le `Fifty` ci-dessus prend le relais au contact.
  _Le shadow à 60% depuis notre but placerait le bot au rond central : c'est un placement défensif, absurde quand la balle est chez eux._
  _La cible est calculée depuis `Ball.Location` (fonction continue) et **non** depuis un slice d'interception : un slice atteignable saute de plusieurs milliers d'unités d'un tick à l'autre, ce qui casse le latch de `SetDrive`, recrée le `Drive` et remet son `timeOnGround` à zéro — plus aucun dodge ni speedflip, le bot traverse le terrain à vitesse de base. Les dodges sont laissés **activés** ici : c'est un déplacement longue distance, pas une approche de contact._
- Sinon, zone **Défensive** _(balle dans notre moitié)_ :
  - **2v2** _(coéquipier vivant → rôle Attacker)_ → `Drive(Contest)` — on ferme sur le porteur pour le contester ; le Support couvre déjà le but (`DefensivePosition`), donc le premier homme peut challenger. Le `Fifty` prend le relais au contact.
    - **Cible = ligne balle→notre but** (`ContestPoint`) : on se place **sur l'axe balle→NOTRE but**, goal-side de la balle, à un standoff. On projette le long de cet axe **invariant** (l'axe dangereux), **pas** du cap du porteur : son cap est volatile — il peut tourner et couper la balle **derrière nous** vers le but pendant qu'on court vers son ancienne direction. En tenant la ligne du but, on est déjà devant lui sur l'axe qui compte ; il ne peut aller que sur les côtés → **on le repousse vers le corner**.
      - **Standoff anticipé** : `standoff = min(avancée_anticipée, ContestMaxAdvance=1800u) + ContestGap(500u)`. L'avancée n'est calculée que sur la composante de vitesse **vers le but** (le latéral vers le corner est ignoré, on ne le suit pas) ; si l'adversaire contrôle/est près (< `ContestCarryDistance`=500u) on l'anticipe **avec accélération boost** (`ReachDistance`), sinon vitesse constante. Le standoff **s'auto-ajuste** : loin (grand ETA, borné `ContestMaxLead`=2.5s) on contient profond sur la ligne ; près on ferme pour challenger. Le `Fifty` prend le relais au contact.
  - **Solo** _(pas de coéquipier)_ → `Drive(ShadowPosition)` _(60% entre notre but et la balle)_ : sans couverture derrière, on contient au lieu de challenger.

#### CONTESTED _(ETAs proches, ou balle-projectile adverse, ou adversaire contestable < 0.9s)_
- Zone Offensive _(balle dans leur moitié)_  →  `FindShot(LeurBut)` | `Drive(Balle)`
- Zone Défensive _(balle dans notre moitié)_
  - Temps avant que la balle passe à < 400u de moi < 1.5s → `Fifty` _(classe RedUtils/Actions/Fifty.cs)_
  - Sinon → `Drive(Balle)`
  - Sinon  →  `Drive(Balle)`

#### POSSESSED _(on a la balle, et personne ne peut nous la contester avant 0.9s)_
- Zone Offensive _(balle dans leur moitié)_  →  `FindShot(LeurBut)` | `Drive(Balle)`
- Zone Défensive _(balle dans notre moitié)_
  - Angle face à leur but > 0.15 → `FindShot(LeurBut)`
  - Côté but _(dot > 0.5)_ ET distance < 400u → `Dribble` _(RedUtils/Actions/Dribble.cs)_
    - Balle haute (z > 200u) : se placer sous le point d'atterrissage prédit, vitesse = vitesse horizontale balle + 100
    - Balle basse (z ≤ 200u) : pousser à 1100 u/s vers leur but
  - Sinon → vitesse de la balle vers moi _(Ball.Velocity · ballToMe)_ :
    - `> 500 u/s` _(balle qui arrive vite)_ → `FindShot(Dégagement)` | `Drive→Contour` _(300u côté notre but)_
    - `≤ 500 u/s` _(balle lente ou fuyante)_ :
      - distance < 800u → `Dribble`
      - distance ≥ 800u → `Drive→Contour` _(point prédit : slice où le bot peut atteindre position goal-side à temps)_
