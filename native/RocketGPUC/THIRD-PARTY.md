# Composants tiers embarqués dans RocketGPUC

`RocketGPUC.dll` lie **statiquement** RocketGPU (https://github.com/thecosmicskye/RocketGPU), fork
non officiel de RocketSim. Distribuer la bibliothèque revient à redistribuer RocketGPU.

## RocketGPU — MIT

Copyright (c) 2022 ZealanL — Copyright (c) 2026 Cosmic Skye

La licence MIT exige que la notice de copyright et le texte de la licence accompagnent toute copie
ou portion substantielle du logiciel. Joindre le `LICENSE` (et le `NOTICE`) du dépôt RocketGPU à
toute distribution du bot qui inclut `RocketGPUC.dll`.

RocketGPU ne contient aucun code de Rocket League. Son auteur demande de ne pas l'utiliser pour
faire un clone jouable du jeu. Un banc de test de bots n'en est pas un.

## Meshes de collision — NON redistribuables

Les fichiers `soccar/*.cmf` sont extraits du jeu. Ils ne sont **pas** dans le dépôt
(`native/collision_meshes/` est ignoré par git) et ne doivent pas accompagner une distribution du
bot. Sans eux, la recherche de frappe se désactive (`ShotSearchRunner.Available` faux) et le bot
garde son comportement d'origine.

## Le banc de validation

`RocketGPU-fullstate-suite` (les enregistrements qui prouvent l'exactitude) est sous AGPL-3.0. Il
n'est **ni lié ni embarqué**. Seules ses empreintes de meshes sont reprises
(`native/collision_meshes.sha256`), comme simple liste de contrôle.
