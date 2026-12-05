# RocketGPUC — RocketGPU (CPU) pour la recherche de frappe du bot

Remplace `native/RocketSimC`. Même API C (`rsc_*`, mêmes structures, octet pour octet) :
`RedUtils/Interop/RocketSimNative.cs` n'a changé que de nom de bibliothèque et d'initialisation.

[RocketGPU](https://github.com/thecosmicskye/RocketGPU) est un fork de RocketSim. Il reproduit le jeu
**au bit près** sur les 13,9 M de ticks du
[banc de validation](https://github.com/thecosmicskye/RocketGPU-fullstate-suite). RocketSim v3 n'y
atteint que 4,3 % de ticks exacts, avec une erreur moyenne de 1,63 à 120 ticks.

## Ce qui change pour le bot

| | RocketSimC | RocketGPUC |
|---|---|---|
| Géométrie | plans seulement (coins, rampes, buts **faux** sans signal) | meshes complets |
| Initialisation | `InitPlanesOnly()` | `Init(dossier des meshes)`, obligatoire |
| `JumpTime` | libre | arrondi au tick (RocketGPU l'exige multiple de 1/120) |
| Exactitude | approchée | exacte quand l'état de départ l'est (voir AUDIT §7.2) |

**Vitesse.** Le gain de RocketGPU vient du traitement *par lots* : des milliers d'arènes avancées
ensemble. Le bot déroule ses candidats un par un dans une seule arène : compter des performances
comparables à RocketSim, pas un ordre de grandeur. Passer `ShotSearch` en lots (un candidat = une
arène d'un `BatchSim`) serait l'étape suivante pour gagner en vitesse. Le banc de duel, lui,
exploite déjà les lots : voir `../RocketGPUBatch` et `Duel/`.

CUDA n'est pas utilisé ici. Pour une seule arène, chaque lecture d'état serait un aller-retour
GPU ↔ hôte : plus lent que le CPU.

## Meshes de collision

RocketGPU refuse de démarrer sans eux : `soccar/*.cmf`, tirés du jeu avec
[RLArenaCollisionDumper](https://github.com/ZealanL/RLArenaCollisionDumper). Ceux livrés avec
`rlgym` (dans le venv parent) ont les empreintes attendues (`../collision_meshes.sha256`).
`build-native.ps1` les recopie dans `native/collision_meshes/` (ignoré par git : données du jeu).
`Bot.csproj` les pose ensuite dans `collision_meshes/` à côté de `Bot.exe`.

Ordre de recherche (`RocketSimArena.ResolveMeshDir`) : `ROCKETGPU_COLLISION_MESH_DIR`, puis
`collision_meshes/` à côté de l'exécutable, puis `native/collision_meshes` en remontant.

## Construction

```powershell
./native/build-native.ps1            # clone RocketGPU dans ../refs, meshes, RocketGPUC + RocketGPUBatch (CUDA)
./native/build-native.ps1 -SkipCuda  # sans GPU NVIDIA
```

Puis rebuilder le bot : `Bot.csproj` recopie `RocketGPUC.dll` et les meshes.

**Non testé à la compilation au moment de l'écriture.** RocketGPU vise d'abord GCC/Clang. Son
CMake prévoit MSVC, mais c'est la configuration la moins éprouvée. Si la compilation échoue dans
les sources de RocketGPU, voir avec l'auteur, ou compiler avec `clang-cl`
(`-T ClangCL` dans le générateur Visual Studio).

## Licence

RocketGPU : MIT (© ZealanL, © Cosmic Skye). La notice `LICENSE` du dépôt RocketGPU doit
accompagner toute distribution de `RocketGPUC.dll`. Voir `THIRD-PARTY.md`.
