# Git
Il est interdit de commit ou push quoi que ce soit sur git, la seul chose que tu puisse faire c'est utiliser l'historique pour voir d'ancienne version que j'aurais pu pousser si je te demande de revenir en arrière

# HardcodeBot — Référence projet

Bot Rocket League **hardcodé** (décisions déterministes, pas de ML), basé sur la librairie RedUtils en C#. Le bridge Python connecte le bot au framework RLBot via socket.

## Architecture

```
HardcodeBot/
└── RedUtils/               # Repo git principal
    ├── Bot/
    │   ├── Bot.cs          # Stratégie principale (RedBot)
    │   ├── Rotation.cs     # Rôles 2v2 (Attacker / Support)
    │   └── Program.cs      # Entry point C#
    ├── RedUtils/
    │   ├── Bot.cs          # Base framework (RUBot)
    │   ├── Actions/        # Actions disponibles (dont ChainDash, utilisable par n'importe quel bot)
    │   ├── Objects/        # Car, Ball, Field, Game, Goal, Boost…
    │   ├── Math/           # Vec3, Mat3x3
    │   ├── Tools.cs
    │   └── Utils.cs
    ├── Loadouts/
    │   ├── loadout_generator.py     # Apparence aléatoire parmi les .cfg
    │   └── default_appearance.cfg  # Octane, couleurs blue/orange
    ├── native/
    │   ├── RocketGPUC/      # Façade C de RocketGPU (CPU) pour ShotSearch — API rsc_* (ex-RocketSimC)
    │   ├── RocketGPUBatch/  # Façade BatchSim (CUDA/CPU) + stub RLBot_Core_Interface, pour Duel
    │   ├── collision_meshes/ # soccar/*.cmf (ignoré par git, recopié par build-native.ps1)
    │   └── build-native.ps1 # Construit tout le natif (clone RocketGPU dans ../refs)
    ├── Duel/                # Banc ancienne vs nouvelle version sans le jeu (skill /duel) ; contre Necto : run-necto.ps1
    ├── tests/
    │   └── chaindashes/     # Tests de l'action ChainDash (skill /chaindash), hors du bot :
    │       ├── ChainDash/       # scénarios de Titan, scripts, lab/, params.json, JOURNAL.md, bench/, results/
    │       ├── ChainDashBench/  # Banc hors jeu (RocketGPU CPU) : eval / search / trace
    │       ├── GoToBot/         # Bot « va à la position » (Drive ou --chaindash) + banc state setting en jeu
    │       ├── replays_titan/   # Replays sources (Titan)
    │       └── state_setting_chaindash.py # Départs écrits à la main (GoToBot --manual)
    │   └── parking/         # Tests de l'action Park (se garer) : banc hors jeu ParkBench + stats de placement en match (README.md)
    │   └── possession/      # Pertes de possession sans toucher, mesurées contre Necto (Bot/PossessionStats.cs, analyze.py, README.md)
    ├── python_run_file.py   # Bridge Python → C# (ExecutableWithSocketAgent)
    └── Bot.cfg              # Config bot (nom, exe, python entry)
```

**Simulation physique** : RocketGPU, simulation exacte au bit près **du vrai jeu** (100 % des ticks
identiques sur 144 enregistrements de matchs réels, contre 4,3 % pour RocketSim v3 ; son API reste
compatible RocketSim). `Ball.Prediction` vient
toujours de RLBot ; RocketGPU sert à la recherche de frappe (`Fixes.ShotSearch`, via
`RedUtils/Interop/RocketSim*.cs`, noms conservés) et au banc de duel.

**Valider un comportement** : skill `/todo-duel` (TODO → modification → duel contre le champion →
promotion ou annulation) ; skill `/duel` pour un duel ponctuel. Le **champion** (meilleure version
validée) vit dans `../duel-builds/champion/` (`Duel/champion.ps1`), hors git. Duels par vagues de 10
arènes (5 bleu / 5 orange), arrêt séquentiel sur IC. Builds en Release dans `../duel-builds/`,
jamais dans `Bot/bin`.

**Communication** : Python → C# via socket, port lu dans `Bot.cfg` (`port`) : **36969** pour la
version de dev, 36970+ pour les archives de `../versions` (un port par version, voir README
« Un port par version »).

## Stratégie du bot (RedBot) — état actuel

### Kickoff
- Le plus proche de la balle parmi les coéquipiers fait le kickoff (`Kickoff` — speedflip, non-interruptible)
- L'autre va chercher du boost (`GetBoost`, non-interruptible)

### États de jeu (`Rotation.ComputeGameState`)
Comparaison ETA min de chaque équipe vers la balle (marge 0.3s) :

| État | Condition | Affiché en jeu |
|------|-----------|----------------|
| `Offensive` | Notre ETA < leur ETA − 0.3s | jaune |
| `Contested` | ETAs proches (< 0.3s d'écart) | jaune |
| `Defensive` | Leur ETA < notre ETA − 0.3s | jaune |

### Rotation 2v2 (`Rotation.cs`)
Chaque tick, si `LivingTeammates.Count == 1` :
- `ComputeRole(me, teammate, theirGoal)` calcule un score pour chaque bot :
  - **ETA** : temps pour atteindre le premier slice de `Ball.Prediction` accessible
  - **Pénalité d'angle** : +2s si l'angle car→ball→theirGoal dépasse 108° (tir en arrière)
- Le bot avec le score le plus bas = **Attacker (Player1)**, l'autre = **Support (Player2)**

### Comportement Player1 (Attacker)

| État | Comportement |
|------|-------------|
| `Defensive` | `Drive` vers `Ball.Location` — ferme le gap, transite vers Contested naturellement |
| `Contested` | `FindShot(TheirGoal)` → shot ou `Drive(Ball)` |
| `Offensive` + adversaire a touché en dernier | `FindShot(OurGoal, shootAwayFromGoal: true)` → dégagement |
| `Offensive` + nous avons touché en dernier | `FindShot(TheirGoal)` → tir au but |

`FindShot` parcourt les 360 slices de prédiction, teste dans l'ordre : Aerial → Ground → Jump → DoubleJump.
`Ball.LatestTouch.Team` détermine si le tir vient de l'adversaire.

### Comportement Player2 (Support)
- `Me.Boost < 70` → `GetBoost` (collecte du boost)
- `Me.Boost >= 70` → `Drive` vers `BackupPosition` = 1500 unités derrière Player1 dans la direction de `OurGoal`

### Interruption des actions
Les actions se reset si : terminées (`Finished`), ballon touché + action `Interruptible`, ou bot démoli.

## Actions disponibles (RedUtils/Actions/)

| Action | Description |
|--------|-------------|
| `Drive` | Conduite sol/mur, intègre dodge/speedflip/wavedash automatiquement |
| `Kickoff` | Speedflip kickoff non-interruptible |
| `GroundShot` | Tir au sol |
| `AerialShot` | Tir aérien |
| `JumpShot` | Tir avec saut simple |
| `DoubleJumpShot` | Tir avec double saut |
| `QuickShot` | Tir rapide au sol |
| `GetBoost` | Collecte le meilleur gros boost pad disponible |
| `Dodge` | Dodge/flip |
| `HalfFlip` | Demi-flip (demi-tour rapide) |
| `SpeedFlip` | Flip d'accélération |
| `Wavedash` | Wavedash sur mur |
| `Arrive` | Arrivée à une position cible |
| `ChainDash` | Va vers une cible en chaindash adaptatif : wavedash seul s'il suffit à passer supersonique, sinon chaîne de micro-dashes (Titan), puis croisière au throttle. Pas encore utilisée par RedBot. Tests : `tests/chaindashes/` |
| `Park` | Se garer : s'arrête sur une position, nez dans une direction donnée (tolérances `ParkParams`). Utilisée pour les placements du Support (`Fixes.ParkPlacement`). Tests : `tests/parking/` |
| `Shot` | Classe abstraite de base pour les tirs |

## Objets principaux (RedUtils/Objects/)

### Car
- `Location`, `Velocity`, `AngularVelocity`, `Rotation`, `Orientation`
- `Forward`, `Right`, `Up` — vecteurs déduits de l'orientation
- `IsGrounded`, `HasJumped`, `HasDoubleJumped`, `IsDemolished`, `IsSupersonic`
- `Boost`, `Hitbox`, `Team`

### Ball (propriétés statiques)
- `Ball.Location`, `Ball.Velocity`, `Ball.AngularVelocity`
- `Ball.Prediction` — trajectoire prédite (6s, 360 slices à 1/60s)
- `Ball.LatestTouch`
- `Ball.Predict(float time)` — prédiction physique locale

### Field (propriétés statiques)
- `Field.Goals[]` — buts blue (0) et orange (1)
- `Field.Boosts` — tous les boost pads
- `Field.Surfaces` — toutes les surfaces (sol, plafond, murs, coins, goals)
- `Field.DrivableSurfaces` — surfaces utilisables

### RUBot (base)
- `Me`, `Teammates`, `Opponents`, `LivingTeammates`, `LivingOpponents`
- `OurGoal`, `TheirGoal`, `OurScore`, `TheirScore`
- `IsKickoff`, `DeltaTime`, `Controller`, `Action`

## Constantes utiles

```csharp
// Car
Car.MaxSpeed = 2300
Car.BoostAccel = 991.667
Car.BoostConsumption = 33.3
Car.JumpVel = 291.667
Car.BrakeAccel = 3500

// Ball
Ball.MaxSpeed = 6000
Ball.Radius = 93.15

// Field
Field.Length = 10240   // axe Y
Field.Width = 8192     // axe X
Field.Height = 1950    // axe Z
Field.CornerIntersection = 8064
```

## Config (Bot.cfg)

- **Nom** : RedBot
- **Dev** : CodeRed
- **Exe** : `./Bot/bin/Debug/net6.0/Bot.exe`
- **Python entry** : `./python_run_file.py`
- **Loadout** : `./Loadouts/loadout_generator.py`

## Build & Run

```bash
# Compiler le bot C#
cd RedUtils
dotnet build Bot.sln

# Lancer via RLBot (Python)
# Configurer Bot.cfg dans l'interface RLBot
```
