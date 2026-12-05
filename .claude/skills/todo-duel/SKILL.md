---
name: todo-duel
description: Boucle d'amélioration du bot à partir d'un TODO. Pour chaque élément, implémente la modification, génère la nouvelle version, la fait affronter le champion (la meilleure version validée) en duel RocketGPU (10 arènes par vague, 5 avec le candidat en bleu et 5 en orange), puis promeut le candidat ou le rejette selon un critère statistique. À utiliser quand Romain donne une liste de choses à faire ou à essayer sur le bot — « voici le TODO », « fais ces améliorations et valide-les », « essaie ça et garde si c'est mieux », « traite le TODO.md ».
---

# TODO → modification → duel contre le champion → promotion ou rejet

Romain donne un TODO (texte libre, ou des éléments de `TODO.md`). Pour **chaque élément, un à
la fois** :

1. implémenter la modification ;
2. générer la nouvelle version, c'est-à-dire l'instantané de l'arbre de travail construit en Release ;
3. la faire affronter le **champion** (la meilleure version validée jusqu'ici) ;
4. **promouvoir** le candidat s'il est meilleur, sinon **rejeter** et revenir au champion.

Un seul élément par duel : si deux changements passent ensemble, on ne sait pas lequel a joué.
Les éléments s'enchaînent. Un candidat promu devient le champion du suivant.

L'outil de duel est décrit dans le skill `duel` et dans `Duel/README.md`. Ce skill-ci en est le
mode d'emploi pour la boucle complète.

## Règles du projet qui s'appliquent ici

- **Jamais de commit, de push, de branche ni de tag** (CLAUDE.md). Le champion vit hors du dépôt,
  dans `../duel-builds/champion/` (voir `Duel/champion.ps1`). C'est Romain qui committe quand il
  veut. Le champion courant correspond alors à son arbre de travail.
- **Builds.** Ce skill construit les versions en Release dans `../duel-builds/` et le banc dans
  `Duel/bin/Release`. Il ne touche jamais `Bot/bin`, donc un bot lancé dans RLBot n'est pas gêné.
  Invoquer ce skill, c'est demander ces builds. Annonce-les quand même dans ton premier message.
- **STRATEGY.md** est mis à jour avec chaque changement de comportement, dans le même pas que le
  code. Si le candidat est rejeté, cette mise à jour est annulée aussi.
- **Ne pas adoucir les tests.** Un duel perdu est un résultat. On ne relance pas un duel à
  l'identique ni avec une autre graine pour obtenir un meilleur verdict. On ne touche pas aux
  seuils pendant une série.

## Le critère : taux de variance et règles d'arrêt

Le score d'un match est bruité : rebonds, engagements, démolitions. Le banc mesure l'**écart de
buts par match** (candidat − champion) et sa **variance** sur des *paires*. Une paire, c'est la même
graine d'engagement jouée deux fois, une fois avec le candidat en bleu, une fois en orange.

**Une vague = 10 arènes en parallèle = 5 paires**, donc 5 matchs avec le candidat en bleu et 5 en
orange. Après chaque vague :

| Condition (au moins 10 matchs joués) | Arrêt | Verdict |
|---|---|---|
| IC **99 %** de l'écart entièrement > 0 ou < 0 | oui, anticipé | `BETTER` / `WORSE` |
| demi-largeur de l'IC95 ≤ **précision** (0,5 but/match par défaut) | oui | `EQUIVALENT` si pas significatif à 95 % |
| plafond de matchs (40) ou budget temps (20 min) atteint | oui | test final à 95 % |
| sinon | vague suivante | — |

Le **taux de variance** est l'écart-type de l'écart d'une paire. Il est mesuré une fois par la
**calibration A/A** (champion contre lui-même). Il fixe ce qu'un duel peut détecter dans son
budget : écart minimal détectable ≈ 2,8 × écart-type / √paires. Le banc l'affiche avant le duel
(prévision) et après (`écart minimal détectable`). Plus il y a d'arènes, plus ce seuil baisse.
Le budget temps borne le coût de chaque validation.

Les regards intermédiaires demandent 99 % parce qu'on regarde plusieurs fois. À 95 % à chaque
vague, on finirait par « gagner » par hasard. Le risque global de fausse promotion reste autour de
5 à 7 %.

**Décision**

- `-Accept better` (défaut, **tout changement de comportement**) : PROMOTE seulement sur `BETTER`.
  `EQUIVALENT`, `INCONCLUSIVE` et `WORSE` mènent à REJECT.
- `-Accept noninferior` (refactor, correctif de bug, nettoyage, coût CPU : rien qui doive changer
  le jeu) : PROMOTE si la borne basse de l'IC dépasse −0,2 but/match (`-Margin`). Dis toujours
  lequel tu as choisi et pourquoi, dans `-Note` et dans ton compte rendu.

Réglages : `-MaxMinutes` (budget par duel), `-MaxMatches`, `-Precision`, `-Wave` (pair, au moins
10), `-Duration` (secondes de jeu par match). Garde les mêmes réglages pendant toute une série de
TODO. Si la calibration annonce un écart minimal détectable trop grand (au-delà de ~0,5
but/match), dis-le à Romain et propose d'augmenter le budget plutôt que de baisser la barre.

## Déroulé

### 0. Préparation (une fois par série)

1. **Natifs** : `native/RocketGPUBatch/build-cuda/Release/RocketGPUBatch.dll` et
   `native/RocketGPUC/build/Release/RocketGPUC.dll` doivent exister. Sinon, stop : demande à Romain
   de lancer `./native/build-native.ps1` (build natif de code tiers, c'est lui qui le lance).
2. **Champion** : `./Duel/champion.ps1 show`. S'il n'y en a pas, initialise-le depuis le dernier
   commit (`./Duel/champion.ps1 init`, défaut HEAD) et annonce-le.
3. **Calibration** : si `show` n'en affiche pas, ou si elle date d'un ancien champion, lance
   `./Duel/champion.ps1 calibrate` (20 matchs A/A, en arrière-plan). Si l'A/A sort `BETTER` ou
   `WORSE`, **stop** : le banc a un biais, c'est lui qu'il faut corriger. Ne lance aucun duel.
4. **Arbre de travail = champion ?** Lance `./Duel/champion.ps1 status`. S'il y a des différences
   que tu n'as pas faites, demande à Romain (AskUserQuestion) :
   - « valider d'abord ces changements » : un duel avec la note « modifications en cours » ;
   - « les ignorer » : elles entreraient dans chaque candidat, déconseillé ;
   - « les mettre de côté » : c'est à lui de le faire.

   Ne restaure jamais des fichiers que tu n'as pas modifiés.

### 1. Pour chaque élément du TODO

1. **Comprendre** : lis le code concerné, `STRATEGY.md`, et l'historique des duels
   (`champion.ps1 show`, une idée proche a peut-être déjà été rejetée). Si l'élément est ambigu,
   pose la question avant de coder.
2. **Implémenter** la modification la plus petite qui réalise l'élément, et mettre à jour
   `STRATEGY.md`. Note la liste exacte des fichiers que tu touches.
3. **Duel**, en arrière-plan (`run_in_background`), puis attends la notification :
   ```powershell
   ./Duel/run-duel.ps1 -Note "<élément du TODO, court>" -Promote -MaxMinutes 20
   ```
   (`-Accept noninferior` le cas échéant.) Le script construit le candidat. Une **erreur de
   compilation** n'est pas un duel : corrige et relance.
4. **Lire** les deux dernières lignes (`RESULTATS <dossier>`, `DECISION <PROMOTE|REJECT> <verdict>`)
   et `summary.txt` dans ce dossier. Regarde aussi le coût des bots et les **erreurs**. Un candidat
   qui lève des exceptions est rejeté même s'il gagne : signale-le et corrige.
5. **PROMOTE** : le script a déjà enregistré le nouveau champion. La modification reste dans l'arbre
   de travail. Si l'élément vient de `TODO.md`, coche-le et ajoute le résultat (écart, IC, matchs).
6. **REJECT** : reviens au champion. `./Duel/champion.ps1 restore -Files <tes fichiers>` remet les
   sources du bot. Annule à la main ta modification de `STRATEGY.md`. Puis vérifie que
   `champion.ps1 status` est revenu à « = champion ». Dans `TODO.md`, note l'élément comme essayé
   et rejeté, avec le résultat.
   - **Une variante au plus** par élément, et seulement si tu as une raison concrète, tirée du
     résultat ou du code, de penser que la première implémentation était mauvaise. Essayer des
     variantes jusqu'à ce qu'une passe, c'est tirer au sort une promotion.
   - `INCONCLUSIVE` parce que le budget est épuisé : propose à Romain de relancer avec un budget
     plus grand. C'est légitime, on ajoute des données. Ne le fais pas de toi-même.

### 2. Compte rendu final

Un tableau, une ligne par élément : décision, verdict, écart ± IC, nombre de matchs, durée.
Ensuite le champion courant (`champion.ps1 show`), ce qui reste à traiter, et la remarque qu'il
faudra le valider en vrai match si l'écart promu est petit. Le banc ne reproduit pas tout : voir
`Duel/README.md`, « Limites ». Rappelle que rien n'est committé.

## Commandes de référence

```powershell
./Duel/champion.ps1 show                       # champion, calibration, derniers duels
./Duel/champion.ps1 init                       # champion initial = HEAD
./Duel/champion.ps1 calibrate                  # A/A : variance et durée d'une vague
./Duel/champion.ps1 status                     # arbre de travail vs champion
./Duel/champion.ps1 restore -Files Bot/Bot.cs  # annuler un candidat rejeté
./Duel/run-duel.ps1 -Note "..." -Promote       # duel candidat (working) vs champion
./Duel/run-duel.ps1 -Smoke                     # 2 matchs de 30 s : la chaîne fonctionne-t-elle ?
```
