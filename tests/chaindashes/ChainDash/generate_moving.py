"""Departs LANCES generes : le chaindash doit tenir quelle que soit la situation de depart.

scenarios.json est surtout fait de coups d'envoi (depart arrete) ; les departs generes du banc
(--synthetic) sont tous au sol, a plat, la vitesse dans l'axe du nez, sous 1800 uu/s. En jeu, la
chaine demarre plutot en roulant vite, en retombant d'un saut ou d'un rebond, en glissant, la cible
pas tout a fait dans l'axe. Ce script ecrit ChainDash/scenarios_moving.json (meme format, lu par le
banc avec --moving et par GoToBot avec --moving) :

- vitesse au sol en 4 tranches egales : 400-900, 900-1400, 1400-1900, 1900-2250 uu/s ;
- 3 types de depart :
    sol          (50 %) z 17.01, a plat, vz 0 ;
    atterrissage (30 %) z 25-60, vz -500 a -100, nez +-8 deg, roulis +-12 deg, rotation +-1.5 rad/s ;
    rebond       (20 %) z 17.5-22, vz -150 a +100, nez et roulis +-3 deg (suspension, comme apres
                        un state setting ou une reception) ;
- glissade : vitesse decalee du nez de +-12 deg ;
- cible a +-40 deg du nez (au-dela de 15 deg, le bot doit d'abord tourner), a 1000-3000 uu ;
- boost 0-100 (le chaindash n'en a pas besoin : les cas a 0 comptent).

Pas de temps de Titan : la reference est l'ideal en ligne droite avec boost (meme modele que
extract_scenarios.py et le banc). Graine fixe : le fichier est reproductible.

    python tests/chaindashes/ChainDash/generate_moving.py [--count 48] [--seed 2026]
"""
import argparse
import json
import math
import os
import random

HERE = os.path.dirname(os.path.abspath(__file__))
GROUND_Z = 17.01
SPEED_BINS = [(400, 900), (900, 1400), (1400, 1900), (1900, 2250)]


def straight_line_time(distance, v0, boost, use_boost, tick=1.0 / 120.0, max_time=10.0):
    """Copie de extract_scenarios.straight_line_time (sans dependre de subtr_actor)."""
    v, x, t, b = v0, 0.0, 0.0, boost
    while x < distance and t < max_time:
        if v < 1400.0:
            a = 1600.0 - v * (1600.0 - 160.0) / 1400.0
        elif v < 1410.0:
            a = 160.0 - (v - 1400.0) * 16.0
        else:
            a = 0.0
        if use_boost and b > 0:
            a += 991.667
            b -= 33.3 * tick
        v_new = min(2300.0, v + a * tick)
        step = (v + v_new) / 2.0 * tick
        if x + step >= distance:
            return t + tick * (distance - x) / max(step, 1e-9)
        x += step
        v = v_new
        t += tick
    return t


def generate(count, seed):
    rng = random.Random(seed)
    out = []
    i = 0
    while len(out) < count:
        lo, hi = SPEED_BINS[len(out) % len(SPEED_BINS)]
        v0 = rng.uniform(lo, hi)
        yaw = rng.uniform(-math.pi, math.pi)
        drift = math.radians(rng.uniform(-12, 12))
        angle = rng.uniform(-40, 40)
        dist = rng.uniform(1000, 3000)
        boost = rng.uniform(0, 100)
        sx, sy = rng.uniform(-3000, 3000), rng.uniform(-4000, 4000)
        r = rng.random()
        if r < 0.5:
            kind, z, vz, pitch, roll, w = "sol", GROUND_Z, 0.0, 0.0, 0.0, (0.0, 0.0, 0.0)
        elif r < 0.8:
            kind = "atterr"
            z, vz = rng.uniform(25, 60), rng.uniform(-500, -100)
            pitch, roll = math.radians(rng.uniform(-8, 8)), math.radians(rng.uniform(-12, 12))
            w = tuple(rng.uniform(-1.5, 1.5) for _ in range(3))
        else:
            kind = "rebond"
            z, vz = rng.uniform(17.5, 22), rng.uniform(-150, 100)
            pitch, roll = math.radians(rng.uniform(-3, 3)), math.radians(rng.uniform(-3, 3))
            w = (0.0, 0.0, 0.0)
        heading = yaw + math.radians(angle)
        tx, ty = sx + math.cos(heading) * dist, sy + math.sin(heading) * dist
        i += 1
        if abs(tx) > 3600 or abs(ty) > 4600:
            continue
        vel = (math.cos(yaw + drift) * v0, math.sin(yaw + drift) * v0, vz)
        ideal_b = straight_line_time(dist, v0, boost, True)
        out.append({
            "id": f"lance-{len(out):02d}-{kind}",
            "category": "lance",
            "replay": None,
            "player": None,
            "start": {
                "location": [round(sx, 2), round(sy, 2), round(z, 2)],
                "velocity": [round(c, 2) for c in vel],
                "rotation": [round(pitch, 5), round(yaw, 5), round(roll, 5)],
                "angular_velocity": [round(c, 4) for c in w],
                "boost": round(boost, 1),
            },
            "target": [round(tx, 2), round(ty, 2), GROUND_Z],
            "reference": {
                "time": round(ideal_b, 4),
                "speed_at_target": 0,
                "boost_used": 0,
                "dashes": 0,
                "time_to_supersonic": None,
            },
            "ideal_straight": {
                "no_boost": round(straight_line_time(dist, v0, 0.0, False), 3),
                "boost": round(ideal_b, 3),
            },
            "summary": {
                "distance": round(dist),
                "v0": round(v0),
                "v_end": 0,
                "angle_to_target_deg": round(angle, 1),
                "heading_vs_yaw_deg": round(math.degrees(drift), 1),
            },
            "path": [[0.0, round(sx, 1), round(sy, 1), round(z, 1), round(v0)]],
            "kind": kind,
        })
    return out


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--count", type=int, default=48)
    ap.add_argument("--seed", type=int, default=2026)
    ap.add_argument("-o", "--output", default=os.path.join(HERE, "scenarios_moving.json"))
    args = ap.parse_args()
    sc = generate(args.count, args.seed)
    with open(args.output, "w", encoding="utf-8") as f:
        json.dump({
            "description": "Departs lances generes (ChainDash/generate_moving.py, voir son en-tete). "
                           f"count={args.count} seed={args.seed}",
            "measure": "arrivee = franchissement du plan perpendiculaire a depart->cible passant par la cible",
            "scenarios": sc,
        }, f, indent=1)
    kinds = {}
    for s in sc:
        kinds[s["kind"]] = kinds.get(s["kind"], 0) + 1
    print(f"{len(sc)} departs -> {args.output}  ({', '.join(f'{k} {v}' for k, v in kinds.items())})")


if __name__ == "__main__":
    main()
