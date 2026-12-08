"""Rejoue dans le VRAI jeu des situations ou nous avons perdu la balle contre Necto.

Les cas viennent du banc Necto (tests/possession) : des moments ou notre equipe etait Possessed ou
Contested, et ou Necto a touche la balle en premier. select_cases.py en a tire une cinquantaine dans
tests/possession/cases_jeu.json. Ce script pose chaque situation (balle + 4 voitures) par state
setting, laisse jouer, et note qui touche la balle en premier : nous, eux, personne (delai), ou un but.

Match a preparer dans RLBotGUI :
  - 2v2 : nos deux bots (Bot.cfg, MyBot) en BLEU, deux Necto (RLBotPack) en ORANGE ;
  - Extra : "Enable State Setting" coche ; temps illimite conseille (Unlimited time) ;
  - lancer le match, attendre la fin du premier engagement.

Puis, dans un terminal (Python de RLBotGUI, qui a rlbot) :
  %LOCALAPPDATA%\\RLBotGUIX\\Python311\\python.exe tests/possession/state_setting_necto.py
Options :
  --snap pre      partir ~1 s avant la touche de Necto au lieu du debut de l'episode
  --repeat 3      jouer chaque cas 3 fois
  --only J07,J12  seulement ces cas
  --timeout 4     secondes de jeu max par essai

Resultats : ../possession-stats/jeu-<date>/results.csv et summary.txt (bilan par cause).

Limites : les instantanes ne contiennent ni l'etat des pads, ni le saut / flip disponible (les
voitures sont posees avec saut et flip disponibles), ni l'action en cours des bots. Un cas n'est donc
pas une copie exacte du match : c'est une situation de depart reproductible.
"""
import argparse
import csv
import json
import os
import sys
import time
from collections import Counter, defaultdict
from datetime import datetime

from rlbot.setup_manager import SetupManager
from rlbot.utils.game_state_util import GameState, BallState, CarState, Physics, Vector3, Rotator
from rlbot.utils.structures.game_data_struct import GameTickPacket

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.abspath(os.path.join(HERE, "..", ".."))
# Une touche juste apres le state setting peut etre un reste de l'etat precedent : on l'ignore.
TOUCH_GRACE = 0.05


def vec(v):
    return Vector3(v[0], v[1], v[2])


def build_state(snap, blue, orange):
    """Instantane (point de vue bleu) -> GameState : nos voitures sur les index bleus, Necto sur les orange."""
    ours = sorted((c for c in snap["cars"] if c["us"]), key=lambda c: c["index"])
    theirs = sorted((c for c in snap["cars"] if not c["us"]), key=lambda c: c["index"])
    cars = {}
    for game_index, c in list(zip(blue, ours)) + list(zip(orange, theirs)):
        cars[game_index] = CarState(
            physics=Physics(location=vec(c["loc"]), velocity=vec(c["vel"]),
                            angular_velocity=vec(c["angVel"]), rotation=Rotator(*c["rot"])),
            boost_amount=c["boost"], jumped=False, double_jumped=False,
        )
    b = snap["ball"]
    return GameState(ball=BallState(physics=Physics(location=vec(b["loc"]), velocity=vec(b["vel"]),
                                                    angular_velocity=vec(b["angVel"]))), cars=cars)


class Game:
    def __init__(self):
        self.sm = SetupManager()
        self.sm.connect_to_game()
        self.gi = self.sm.game_interface
        self.packet = GameTickPacket()

    def tick(self):
        time.sleep(1 / 120)
        self.gi.update_live_data_packet(self.packet)
        return self.packet

    def score(self):
        return self.packet.teams[0].score, self.packet.teams[1].score

    def wait_live(self):
        """Attend un jeu en cours : round actif et pas de pause d'engagement (sinon notre bot lance son
        Kickoff sur la balle posee). Apres un but : replay, compte a rebours, puis l'engagement se joue."""
        shown = False
        while True:
            p = self.tick()
            if p.game_info.is_round_active and not p.game_info.is_kickoff_pause and not p.game_info.is_match_ended:
                return
            if not shown:
                print("   ... attente de la reprise du jeu (but, replay ou engagement en cours)")
                shown = True


def run_case(game, case, snap_key, blue, orange, timeout):
    game.wait_live()
    p = game.packet
    score0 = game.score()
    game.gi.set_game_state(build_state(case[snap_key], blue, orange))
    t_set = p.game_info.seconds_elapsed
    while True:
        p = game.tick()
        t = p.game_info.seconds_elapsed
        if game.score() != score0:
            s = game.score()
            return ("but nous" if s[0] > score0[0] else "but eux"), t - t_set
        lt = p.game_ball.latest_touch
        if lt.time_seconds > t_set + TOUCH_GRACE:
            return ("nous" if lt.team == 0 else "eux"), lt.time_seconds - t_set
        if t - t_set > timeout:
            return "personne", t - t_set


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--cases", default=os.path.join(HERE, "cases_jeu.json"))
    ap.add_argument("--snap", choices=["0", "pre"], default="0")
    ap.add_argument("--repeat", type=int, default=1)
    ap.add_argument("--only", default="")
    ap.add_argument("--timeout", type=float, default=4.0)
    ap.add_argument("--pause", type=float, default=0.5)
    a = ap.parse_args()

    with open(a.cases, encoding="utf-8") as f:
        cases = json.load(f)["cases"]
    if a.only:
        keep = {x.strip() for x in a.only.split(",")}
        cases = [c for c in cases if c["id"] in keep]
    snap_key = "snap0" if a.snap == "0" else "snapPre"

    game = Game()
    p = game.tick()
    blue = [i for i in range(p.num_cars) if p.game_cars[i].team == 0]
    orange = [i for i in range(p.num_cars) if p.game_cars[i].team == 1]
    names = {i: p.game_cars[i].name for i in range(p.num_cars)}
    print(f"Bleu : {[names[i] for i in blue]}   Orange : {[names[i] for i in orange]}")
    if len(blue) != 2 or len(orange) != 2:
        sys.exit("Il faut un match 2v2 : nos deux bots en bleu, deux Necto en orange.")
    if not all("necto" in names[i].lower() for i in orange):
        print("ATTENTION : l'equipe orange n'est pas Necto.")

    out_dir = os.path.join(os.path.dirname(REPO), "possession-stats",
                           "jeu-" + datetime.now().strftime("%Y%m%d-%H%M%S"))
    os.makedirs(out_dir, exist_ok=True)
    rows = []
    print(f"{len(cases)} cas x {a.repeat}, depart = {snap_key}, delai {a.timeout} s\n")
    for case in cases:
        for r in range(a.repeat):
            result, dt = run_case(game, case, snap_key, blue, orange, a.timeout)
            rows.append({"id": case["id"], "run": r + 1, "cause": case["cause"], "state0": case["state0"],
                         "result": result, "dt": round(dt, 3), "benchDuration": case["benchDuration"],
                         "source": case["source"]})
            print(f"  {case['id']} essai {r + 1}  {result:<9} apres {dt:4.2f} s   "
                  f"(banc : Necto en {case['benchDuration']:.2f} s ; {case['cause']})")
            time.sleep(a.pause)

    with open(os.path.join(out_dir, "results.csv"), "w", newline="", encoding="utf-8") as f:
        w = csv.DictWriter(f, fieldnames=list(rows[0].keys()))
        w.writeheader()
        w.writerows(rows)

    lines = [f"Cas de perte rejoues dans le jeu contre Necto : {a.cases}",
             f"depart = {snap_key}, {len(cases)} cas x {a.repeat} essai(s), delai {a.timeout} s",
             "Dans le banc, Necto touchait en premier dans TOUS ces cas.", ""]
    total = Counter(r["result"] for r in rows)
    lines.append("Total : " + ", ".join(f"{k} {v}" for k, v in total.most_common())
                 + f"  -> nous en premier : {100 * total['nous'] / len(rows):.0f} %")
    lines.append("")
    by = defaultdict(Counter)
    for r in rows:
        by[r["cause"]][r["result"]] += 1
    for cause, cnt in sorted(by.items(), key=lambda kv: -sum(kv[1].values())):
        n = sum(cnt.values())
        lines.append(f"  {cause:<55} {n:3d} essais : " + ", ".join(f"{k} {v}" for k, v in cnt.most_common()))
    text = "\n".join(lines)
    print("\n" + text)
    with open(os.path.join(out_dir, "summary.txt"), "w", encoding="utf-8") as f:
        f.write(text + "\n")
    print(f"\nResultats : {out_dir}")


if __name__ == "__main__":
    main()
