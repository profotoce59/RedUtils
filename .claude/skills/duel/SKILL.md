---
name: duel
description: Lance un duel entre deux versions du bot (par défaut l'arbre de travail contre le champion, la meilleure version validée), sans Rocket League, sur RocketGPU (CUDA, 10 arènes en parallèle par vague, côtés alternés), et rend une décision statistique PROMOTE / REJECT. À utiliser pour un duel ponctuel — « teste ma modif », « est-ce que c'est mieux », « duel contre v1.2.2 », « compare deux commits ». Pour enchaîner TODO → modification → duel → promotion, utiliser plutôt le skill todo-duel.
---

# Duel entre deux versions

Le banc (`Duel/`) fait jouer deux versions du bot l'une contre l'autre, en 2v2 par défaut, dans
RocketGPU. Il n'a besoin ni du jeu ni de RLBot. Les bots tournent **sans modification** : le banc
remplace `RLBot_Core_Interface.dll` par un stub et charge chaque version dans un contexte isolé.
Les anciennes versions archivées marchent donc aussi. Détails : `Duel/README.md`.

Le skill `todo-duel` s'appuie sur celui-ci pour la boucle complète (implémenter, dueller, promouvoir
ou annuler). Le critère statistique (vagues, taux de variance, règles d'arrêt) y est expliqué en
détail.

## Avant de lancer

1. **Natifs construits ?** Il faut `native/RocketGPUBatch/build-cuda/Release/RocketGPUBatch.dll` et
   `native/RocketGPUC/build/Release/RocketGPUC.dll`. Sinon, Romain lance `./native/build-native.ps1`
   (build natif de code tiers, long la première fois). Ne le lance pas toi-même.
2. **Builds C#.** Le script construit les versions en Release dans `../duel-builds/`, hors du
   dépôt, et le banc dans `Duel/bin/Release`. Jamais dans `Bot/bin`. Invoquer ce skill revient à
   demander ces builds ; annonce-les quand même.
3. **Git en lecture seule** : réfs extraites par `git archive`. Ni commit, ni branche, ni tag.
4. **Champion.** Il faut un champion pour l'ancienne version par défaut :
   `./Duel/champion.ps1 show`, sinon `init` (= HEAD). Sans calibration, propose
   `./Duel/champion.ps1 calibrate` : c'est elle qui dit ce qu'un duel peut détecter.

## Choisir les versions

| Demande | `-Old` | `-New` |
|---|---|---|
| « ma modif est-elle meilleure ? » (défaut) | `champion` | `working` |
| contre une version archivée | le tag (`protosv1.2.2`…) | `working` |
| deux commits | réf | réf |
| un build déjà prêt | dossier contenant `Bot.dll` | … |

## Lancer

```powershell
./Duel/run-duel.ps1 -Smoke                          # 2 matchs de 30 s : la chaîne fonctionne-t-elle ?
./Duel/run-duel.ps1 -Note "ce que je teste"         # working contre champion, séquentiel
./Duel/run-duel.ps1 -Note "..." -Promote            # et promotion automatique si PROMOTE
./Duel/run-duel.ps1 -Old protosv1.2.2 -Fixed 40     # 40 matchs fixes, sans arrêt anticipé
```

Réglages par défaut :

- vagues de 10 matchs (5 candidat en bleu, 5 en orange), 10 à 40 matchs ;
- précision ±0,5 but/match, budget 20 min ;
- `-Accept better` ; `noninferior` pour un refactor ou un correctif sans effet de jeu attendu.

Autres options : `-Duration`, `-TeamSize`, `-Backend cpu`, `-Seed`, `-Rebuild`,
`-Extra @('--overtime')`. Les options du banc lui-même : `Duel/bin/Release/net10.0/Duel.exe --help`.

Lance en arrière-plan (`run_in_background`) et attends la notification. Le banc affiche le bilan à
la fin de chaque vague.

## Lire le résultat

Les deux dernières lignes de sortie sont stables : `RESULTATS <dossier>` et
`DECISION <PROMOTE|REJECT> <BETTER|WORSE|EQUIVALENT|INCONCLUSIVE>`. Dans le dossier :

- `summary.txt` : V/N/D, écart de buts ± IC, écart-type par paire, écart minimal détectable,
  raison de l'arrêt, coût et erreurs des bots ;
- `results.json` : tout le détail, vague par vague ;
- `changes.txt` / `candidate.patch` : ce qui distinguait les deux versions.

L'historique de tous les duels est dans `../duel-builds/champion/history.jsonl`
(`champion.ps1 show`).

Rends : la décision, l'écart avec son IC, V/N/D, l'écart minimal détectable, et toute anomalie
(erreurs, coût par tick qui explose). Pas de conclusion plus forte que ce que dit l'IC.

## Pièges

- **Ne pas adoucir le test** : ne pas changer graine, durée ni seuils pour changer le verdict.
  Plus de matchs pour lever un `INCONCLUSIVE`, oui ; relancer jusqu'à ce que ça passe, non.
- **Test A/A** (`champion.ps1 calibrate`) : doit sortir ni `BETTER` ni `WORSE`. Sinon, c'est le
  banc qu'il faut corriger.
- **Ce que le banc ne reproduit pas** (pareil pour les deux versions) :
  - pas de replay après un but, fin exactement à 0:00 ;
  - pas de latence d'entrée ;
  - Octane uniquement ;
  - `ShotSearch` asynchrone, dont le résultat dépend de la vitesse de simulation (`--max-speed 1`
    pour coller au temps réel).

  Un petit écart promu reste à confirmer en vrai match.
- **Nom des voitures** : la 1re voiture de chaque équipe s'appelle `MyBot`. C'est ce nom qui
  active `ShotSearch`. Les deux versions sont donc traitées pareil.
