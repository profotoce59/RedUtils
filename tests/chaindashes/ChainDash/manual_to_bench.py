"""
Convertit les departs ecrits a la main (../state_setting_chaindash.py, TEST_STATES) au format du
banc : ChainDash/scenarios_manuels.json, joue par `ChainDashBench eval --manual`.

A relancer apres chaque modification de TEST_STATES :
    python tests/chaindashes/ChainDash/manual_to_bench.py

Reference de chaque depart (colonne idealB du banc) : le temps ideal en ligne droite avec boost,
calcule comme pour les departs lances generes (generate_moving.straight_line_time).
L'import de state_setting_chaindash.py n'a pas besoin du jeu (rlbot est importe, rien n'est lance).
"""

import importlib.util
import json
import math
import os

HERE = os.path.dirname(os.path.abspath(__file__))
SOURCE = os.path.join(HERE, "..", "state_setting_chaindash.py")
OUTPUT = os.path.join(HERE, "scenarios_manuels.json")


def load(name, path):
    spec = importlib.util.spec_from_file_location(name, path)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


def main():
    ss = load("state_setting_chaindash", SOURCE)
    gm = load("generate_moving", os.path.join(HERE, "generate_moving.py"))
    scenarios = []
    for name, d in ss.TEST_STATES:
        sid = name.split()[0]
        (sx, sy, sz), (vx, vy, vz), (tx, ty, tz) = d.location, d.velocity, d.target
        dist = math.hypot(tx - sx, ty - sy)
        v0 = math.hypot(vx, vy)
        angle = math.degrees((math.atan2(ty - sy, tx - sx) - d.rotation[1] + math.pi) % (2 * math.pi) - math.pi)
        ideal_boost = gm.straight_line_time(dist, v0, d.boost, True)
        scenarios.append({
            "id": sid,
            "category": "lance",
            "start": {"location": list(d.location), "velocity": list(d.velocity), "rotation": list(d.rotation),
                      "angular_velocity": list(d.angular_velocity), "boost": d.boost},
            "target": list(d.target),
            "reference": {"time": ideal_boost, "speed_at_target": 0, "boost_used": 0, "dashes": 0,
                          "time_to_supersonic": None},
            "ideal_straight": {"no_boost": gm.straight_line_time(dist, v0, 0.0, False), "boost": ideal_boost},
            "summary": {"distance": round(dist), "v0": round(v0), "v_end": 0, "angle_to_target_deg": round(angle, 1)},
            "path": [[0.0, sx, sy, sz, v0]],
        })
    with open(OUTPUT, "w", encoding="utf-8") as f:
        json.dump({"description": "Departs ecrits a la main (state_setting_chaindash.py), "
                                  "convertis par ChainDash/manual_to_bench.py.",
                   "scenarios": scenarios}, f, indent=1)
    print(f"{len(scenarios)} departs -> {OUTPUT}")


if __name__ == "__main__":
    main()
