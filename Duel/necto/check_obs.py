"""Controle du portage C# de l'observation de Necto (Duel/Necto.cs).

Rejoue un vidage DUEL_NECTO_DUMP (etat brut facon paquet RLBot, tick par tick, + observation
construite par le banc) dans le VRAI code de Necto : rlgym_compat.GameState.decode puis
NectoObsBuilder.build_obs, et compare. Compare aussi l'action que le reseau choisit sur les deux
observations.

Usage : python -I check_obs.py <dossier Necto (bot.py, necto_obs.py, necto-model.pt)> <vidage.jsonl>
"""
import json
import sys
from types import SimpleNamespace as NS

import numpy as np


def vec(v):
    return NS(x=v[0], y=v[1], z=v[2])


def main():
    necto_dir, dump_path = sys.argv[1], sys.argv[2]
    sys.path.insert(0, necto_dir)
    from rlgym_compat import GameState
    from necto_obs import NectoObsBuilder
    from agent import Agent

    lines = [l for l in open(dump_path, encoding="utf-8") if l.strip()]
    rows = []
    for k, l in enumerate(lines):
        try:
            rows.append(json.loads(l))
        except json.JSONDecodeError:
            if k != len(lines) - 1:
                raise
            # derniere ligne coupee : le match s'est termine avant la fin du vidage
    if not rows:
        sys.exit("vidage vide")
    first = rows[0]
    n_pads = len(first["pads"])
    field_info = NS(
        num_boosts=n_pads,
        boost_pads=[NS(location=NS(x=p[0], y=p[1], z=73.0 if big else 70.0), is_full_boost=big)
                    for p, big in zip(first["padPos"], first["padBig"])],
    )
    gs = GameState(field_info)
    builder = NectoObsBuilder(field_info=field_info)
    agent = Agent()
    index, team = first["index"], first["team"]

    worst = 0.0
    worst_at = None
    checked = 0
    action_mismatch = 0
    for t, r in enumerate(rows):
        cars = []
        for c in r["cars"]:
            cars.append(NS(
                physics=NS(location=vec(c["pos"]), velocity=vec(c["vel"]), angular_velocity=vec(c["angVel"]),
                           rotation=NS(pitch=c["rot"][0], yaw=c["rot"][1], roll=c["rot"][2])),
                has_wheel_contact=c["wheel"], team=c["team"], is_demolished=c["demolished"],
                double_jumped=c["doubleJumped"], boost=c["boost"],
            ))
        packet = NS(
            teams=[NS(score=0), NS(score=0)],
            num_boost=n_pads, game_boosts=[NS(is_active=bool(a)) for a in r["pads"]],
            game_ball=NS(physics=NS(location=vec(r["ball"]["pos"]), velocity=vec(r["ball"]["vel"]),
                                    angular_velocity=vec(r["ball"]["angVel"]))),
            num_cars=len(cars), game_cars=cars,
        )
        gs.decode(packet, r["ticksElapsed"])
        if r["obs"] is None:
            continue

        player = gs.players[index]
        teammates = [p for p in gs.players if p.team_num == team and p != player]
        opponents = [p for p in gs.players if p.team_num != team]
        gs.players = [player] + teammates + opponents
        prev = np.array(r["prevAction"])
        q, kv, mask = builder.build_obs(player, gs, prev)

        ours = np.array(r["obs"], dtype=np.float64)
        l = kv.shape[1]
        oq = ours[:32].reshape(q.shape)
        okv = ours[32:32 + l * 24].reshape(kv.shape)
        omask = ours[32 + l * 24:].reshape(mask.shape)
        d = max(np.abs(oq - q).max(), np.abs(okv - kv).max(), np.abs(omask - mask).max())
        if d > worst:
            worst, worst_at = d, t
            if d > 1e-3:
                dq = np.abs(oq - q)[0, 0]
                dkv = np.abs(okv - kv)[0]
                print(f"tick {t}: ecart {d:.3g}  q cols {np.nonzero(dq > 1e-3)[0].tolist()}  "
                      f"kv (ligne, col) {[tuple(x) for x in np.argwhere(dkv > 1e-3)[:6].tolist()]}")
        a_py, _ = agent.act((q, kv, mask), 1)
        a_cs, _ = agent.act((oq.astype(np.float32), okv.astype(np.float32), omask.astype(np.float32)), 1)
        if not np.array_equal(a_py, a_cs):
            action_mismatch += 1
        checked += 1

    print(f"{len(rows)} ticks rejoues, {checked} observations comparees")
    print(f"ecart max {worst:.3g} (tick {worst_at}) ; actions differentes : {action_mismatch}/{checked}")
    sys.exit(0 if worst < 1e-3 and action_mismatch == 0 else 1)


if __name__ == "__main__":
    main()
