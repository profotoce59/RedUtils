"""Choisit des cas de test dans une mesure du banc Necto (scenarios.json) pour le vrai jeu.

Tirage stratifie par cause probable, proportionnel a la frequence de la cause (au moins 2 cas par
cause presente), graine fixe : la meme commande redonne les memes cas. Ecarte les cas inutilisables
en state setting :
  - une voiture demolie dans l'instantane ;
  - moins de MIN_DURATION entre le debut de l'episode et la touche de Necto (le state setting et
    la latence du jeu suffiraient a decider du resultat) ;
  - notre ETA inconnue.

Ecrit tests/possession/cases_jeu.json, lu par state_setting_necto.py.

Usage : python select_cases.py <dossier de mesure> [--n 50] [--seed 1]
"""
import argparse
import json
import os
import random
from collections import defaultdict

MIN_DURATION = 0.4


def usable(s):
    snaps = [s["snap0"], s["snapPre"]]
    if any(c["demolished"] for snap in snaps for c in snap["cars"]):
        return False
    return s["duration"] >= MIN_DURATION and s["ourEta0"] >= 0


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("dir")
    ap.add_argument("--n", type=int, default=50)
    ap.add_argument("--seed", type=int, default=1)
    ap.add_argument("--out", default=os.path.join(os.path.dirname(os.path.abspath(__file__)), "cases_jeu.json"))
    a = ap.parse_args()

    with open(os.path.join(a.dir, "scenarios.json"), encoding="utf-8") as f:
        scen = json.load(f)["scenarios"]
    pool = [s for s in scen if usable(s)]
    by_cause = defaultdict(list)
    for s in pool:
        by_cause[s["cause"]].append(s)

    # Quotas proportionnels, au moins 2 par cause, ajustes pour tomber sur n.
    total = len(pool)
    quota = {c: max(2, round(a.n * len(v) / total)) for c, v in by_cause.items()}
    while sum(quota.values()) > a.n:
        c = max(quota, key=lambda k: quota[k])
        quota[c] -= 1
    while sum(quota.values()) < a.n:
        c = max(by_cause, key=lambda k: len(by_cause[k]) - quota[k])
        quota[c] += 1

    rng = random.Random(a.seed)
    cases = []
    for c in sorted(by_cause):
        picked = rng.sample(by_cause[c], min(quota[c], len(by_cause[c])))
        for s in sorted(picked, key=lambda s: s["id"]):
            cases.append({
                "id": f"J{len(cases):02d}",
                "source": s["id"],
                "cause": c,
                "state0": s["state0"],
                "benchDuration": s["duration"],
                "ourEta0": s["ourEta0"],
                "theirEta0": s["theirEta0"],
                "situation": s["situation"],
                "attackerIntents": s["attackerIntents"],
                "snap0": s["snap0"],
                "snapPre": s["snapPre"],
            })

    with open(a.out, "w", encoding="utf-8") as f:
        json.dump({"source": os.path.abspath(a.dir), "seed": a.seed,
                   "pointDeVue": "bleu : nos bots en BLEU, Necto en ORANGE", "cases": cases},
                  f, ensure_ascii=False, indent=1)
    print(f"{len(pool)} cas utilisables sur {len(scen)} ; {len(cases)} retenus -> {a.out}")
    for c in sorted(by_cause):
        print(f"  {quota[c]:3d} / {len(by_cause[c]):4d}  {c}")


if __name__ == "__main__":
    main()
