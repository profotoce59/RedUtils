"""Analyse des pertes de possession sans toucher (Bot/PossessionStats.cs).

Lit les .jsonl d'un dossier de mesure, ecrit summary.txt (taux de perte par situation, causes
probables, lenteur par rapport a notre ETA) et scenarios.json (les pertes, avec leurs instantanes
balle + voitures au point de vue bleu, pour le state setting).

Usage : python analyze.py <dossier>
"""
import glob
import json
import os
import statistics
import sys
from collections import Counter, defaultdict

BALL_INTENTS = {"Drive→Balle", "Fifty", "Dribble", "Shot→LeurBut", "Shot→Save", "Save", "Arrive→Save",
                "Kickoff", "Drive→Contest", "Drive→Pressing", "Drive"}
DETOUR_INTENTS = {"Drive→Contour", "Drive→GoalSide", "Drive→RepliSave"}
PLACEMENT_INTENTS = {"Arrive→BackupPos", "Couverture", "Drive→Shadow", "Rotation", "Arrive→Couverture"}

CAUSES = [
    "50/50 perdu (arrives ensemble a la balle)",
    "contact rate (passe pres de la balle sans la toucher)",
    "balle en l'air, pas jouee",
    "course perdue : plus lent que notre ETA",
    "course perdue : adversaire plus rapide que prevu",
    "detour (contour / goal-side) trop long",
    "parti chercher du boost",
    "en placement, pas sur la balle",
    "autre",
]


def intent_kind(intent):
    if intent is None:
        return "autre"
    if intent.startswith("GetBoost") or intent.endswith("+Boost"):
        return "boost"
    if intent in DETOUR_INTENTS:
        return "detour"
    if intent in PLACEMENT_INTENTS:
        return "placement"
    if intent in BALL_INTENTS or intent.startswith("Shot"):
        return "balle"
    return "autre"


def car(ep, index):
    for c in ep["cars0"]:
        if c["index"] == index:
            return c
    return None


def bucket(v, edges, labels):
    for e, l in zip(edges, labels):
        if v < e:
            return l
    return labels[-1]


def features(ep):
    a = car(ep, ep["attacker"]) or {}
    margin = ep["theirEta0"] - ep["ourEta0"] if ep["theirEta0"] >= 0 and ep["ourEta0"] >= 0 else None
    by = ep["ball0"]["loc"][1]
    bx = ep["ball0"]["loc"][0]
    f = {
        "etat au debut": ep["state0"],
        "avance d'ETA (leur - notre)": "inconnue" if margin is None else
        bucket(margin, [0.4, 0.8, 1.5], ["< 0,4 s", "0,4 - 0,8 s", "0,8 - 1,5 s", "> 1,5 s"]),
        "hauteur de balle": bucket(ep["ball0"]["z"], [150, 400], ["sol (< 150)", "rebond (150 - 400)", "air (> 400)"]),
        "zone de la balle": "notre tiers" if by < -1700 else ("leur tiers" if by > 1700 else "milieu"),
        "balle pres d'un mur": "oui" if abs(bx) > 3500 or abs(by) > 4600 else "non",
        "derniere touche avant": ep["prevTouch"],
        "juste apres engagement (< 3 s)": "oui" if ep["sinceKickoff"] < 3 else "non",
        "attaquant : orientation": bucket(a.get("angleToBall", 0), [45, 110], ["face a la balle", "de cote", "dos a la balle"]),
        "attaquant : distance": bucket(a.get("dist", 0), [1000, 2500], ["< 1000", "1000 - 2500", "> 2500"]),
        "attaquant : vitesse vers la balle": bucket(a.get("speedToBall", 0), [0, 1000, 1800], ["s'eloigne", "0 - 1000", "1000 - 1800", "> 1800"]),
        "attaquant : boost": bucket(a.get("boost", 0), [20, 50], ["< 20", "20 - 50", ">= 50"]),
        "attaquant : au sol": "oui" if a.get("grounded") else "non",
        "attaquant : intent au debut": a.get("intent") or "?",
    }
    return f


def cause(ep):
    md = ep["minDist"].get(str(ep["attacker"]), 1e9)
    at_touch = ep["touch"]["attackerDist"]
    kinds = [intent_kind(i) for i in ep["attackerIntents"]]
    if at_touch is not None and at_touch < 350:
        return CAUSES[0]
    if md < 220:
        return CAUSES[1]
    if ep["touch"]["loc"][2] > 300 and not ep["attackerLeftGround"]:
        return CAUSES[2]
    if "balle" in kinds:
        if ep["ourEta0"] >= 0 and ep["duration"] > ep["ourEta0"] + 0.15:
            return CAUSES[3]
        return CAUSES[4]
    if "detour" in kinds:
        return CAUSES[5]
    if "boost" in kinds:
        return CAUSES[6]
    if "placement" in kinds:
        return CAUSES[7]
    return CAUSES[8]


def pct(a, b):
    return f"{100.0 * a / b:5.1f} %" if b else "    -"


def main():
    # Console Windows (cp1252) : les intents contiennent des fleches.
    sys.stdout.reconfigure(encoding="utf-8", errors="replace")
    d = sys.argv[1]
    all_eps = []
    files = glob.glob(os.path.join(d, "*.jsonl"))
    for f in files:
        with open(f, encoding="utf-8") as fh:
            mine = [json.loads(line) for line in fh if line.strip()]
        mine.sort(key=lambda e: e["t0"])
        prev = None
        for e in mine:
            e["_kickoff"] = e["sinceKickoff"] < 1.0 or (car(e, e["attacker"]) or {}).get("intent") == "Kickoff"
            # Suite d'une perte : l'adversaire avait deja la balle (sa touche precedente vient de clore
            # un episode perdu) et retouche. C'est la meme perte de possession, pas une nouvelle.
            e["_followup"] = (e["outcome"] == "eux" and e["prevTouch"] == "eux" and prev is not None
                              and prev["outcome"] == "eux" and e["t0"] - (prev["t0"] + prev["duration"]) < 0.5)
            prev = e
        all_eps += mine
    if not all_eps:
        sys.exit(f"aucun episode dans {d}")

    kick = [e for e in all_eps if e["_kickoff"]]
    follow = [e for e in all_eps if not e["_kickoff"] and e["_followup"]]
    eps = [e for e in all_eps if not e["_kickoff"] and not e["_followup"]]
    losses = [e for e in eps if e["outcome"] == "eux"]
    wins = [e for e in eps if e["outcome"] == "nous"]
    out = []
    w = out.append
    w(f"Pertes de possession sans toucher : {d}")
    w(f"{len(files)} journaux d'equipe, {len(all_eps)} episodes Possessed/Contested au total")
    w(f"  engagements (< 1 s apres le coup d'envoi), a part : {len(kick)} episodes, "
      f"{sum(1 for e in kick if e['outcome'] == 'eux')} pertes")
    w(f"  suites de pertes (l'adversaire retouche dans la foulee), a part : {len(follow)}")
    w(f"  ANALYSES : {len(eps)} episodes -> {len(wins)} touches par nous, {len(losses)} pertes "
      f"(taux de perte {pct(len(losses), len(eps)).strip()})")
    w("Episode : du premier tick Possessed/Contested (etat stabilise ET brut) depuis la derniere touche,")
    w("jusqu'a la touche suivante. Perte = la touche suivante est adverse.")
    w("")

    # --- causes ---
    w("== Causes probables des pertes ==")
    cc = Counter(cause(e) for e in losses)
    for c in CAUSES:
        if cc[c]:
            w(f"  {cc[c]:5d}  {pct(cc[c], len(losses))}  {c}")
    w("")

    # --- lenteur ---
    w("== Lenteur (pertes ou l'attaquant allait a la balle) ==")
    racing = [e for e in losses if "balle" in [intent_kind(i) for i in e["attackerIntents"]] and e["ourEta0"] >= 0]
    if racing:
        late = [e["duration"] - e["ourEta0"] for e in racing]
        their = [e["theirEta0"] + 0.15 - e["duration"] for e in racing if e["theirEta0"] >= 0]
        rem = [e["touch"]["attackerDist"] for e in racing if e["touch"]["attackerDist"] is not None]
        w(f"  {len(racing)} pertes")
        w(f"  touche adverse - notre ETA prevue : mediane {statistics.median(late):+.2f} s "
          f"(> 0 : nous n'y etions pas a l'heure prevue ; {sum(1 for x in late if x > 0.15)} cas > +0,15 s)")
        if their:
            w(f"  ETA adverse prevue - touche reelle : mediane {statistics.median(their):+.2f} s "
              f"(> 0 : l'adversaire a ete plus rapide que notre modele)")
        if rem:
            w(f"  distance restante de l'attaquant a la balle au moment de leur touche : mediane {statistics.median(rem):.0f} uu")
    w("")

    # --- taux de perte par situation ---
    w("== Taux de perte par situation (au debut de l'episode) ==")
    groups = defaultdict(lambda: defaultdict(lambda: [0, 0]))
    for e in eps:
        for k, v in features(e).items():
            g = groups[k][v]
            g[0] += 1
            if e["outcome"] == "eux":
                g[1] += 1
    for k, vals in groups.items():
        w(f"  {k}")
        for v, (n, l) in sorted(vals.items(), key=lambda kv: -kv[1][0]):
            w(f"     {v:<34} {n:5d} episodes  {l:5d} pertes  {pct(l, n)}")
    w("")

    # --- causes par situation cle ---
    w("== Causes par etat de depart et hauteur de balle ==")
    cross = defaultdict(Counter)
    for e in losses:
        f = features(e)
        cross[(f["etat au debut"], f["hauteur de balle"])][cause(e)] += 1
    for key, cnt in sorted(cross.items(), key=lambda kv: -sum(kv[1].values())):
        total = sum(cnt.values())
        top = ", ".join(f"{c.split(' (')[0]} {n}" for c, n in cnt.most_common(3))
        w(f"  {key[0]:<10} {key[1]:<20} {total:4d} pertes : {top}")
    w("")

    # --- pertes les plus surprenantes ---
    w("== Pertes avec la plus grande avance d'ETA au debut (on se croyait largement premiers) ==")
    ranked = sorted([e for e in losses if e["theirEta0"] >= 0 and e["ourEta0"] >= 0],
                    key=lambda e: e["theirEta0"] - e["ourEta0"], reverse=True)
    for e in ranked[:12]:
        a = car(e, e["attacker"]) or {}
        w(f"  t={e['t0']:7.1f}  {e['state0']:<9} avance {e['theirEta0'] - e['ourEta0']:+.2f} s  duree {e['duration']:.2f} s  "
          f"balle z={e['ball0']['z']:.0f}  attaquant d={a.get('dist', 0):.0f} angle={a.get('angleToBall', 0):.0f} "
          f"intents={'/'.join(e['attackerIntents'])}  -> {cause(e)}")

    text = "\n".join(out)
    print(text)
    with open(os.path.join(d, "summary.txt"), "w", encoding="utf-8") as fh:
        fh.write(text + "\n")

    scen = []
    for i, e in enumerate(sorted(losses, key=lambda e: (cause(e), -(e["theirEta0"] - e["ourEta0"])))):
        scen.append({
            "id": f"perte-{i:04d}",
            "cause": cause(e),
            "situation": features(e),
            "state0": e["state0"], "ourEta0": e["ourEta0"], "theirEta0": e["theirEta0"],
            "duration": e["duration"], "attacker": e["attacker"],
            "attackerIntents": e["attackerIntents"], "attackerActions": e["attackerActions"],
            "snap0": e["snap0"], "snapPre": e["snapPre"], "snapTouch": e["snapTouch"],
        })
    with open(os.path.join(d, "scenarios.json"), "w", encoding="utf-8") as fh:
        json.dump({"pointDeVue": "bleu (notre equipe attaque vers +y)", "scenarios": scen}, fh, ensure_ascii=False, indent=1)
    print(f"\n{len(scen)} scenarios -> {os.path.join(d, 'scenarios.json')}")


if __name__ == "__main__":
    main()
