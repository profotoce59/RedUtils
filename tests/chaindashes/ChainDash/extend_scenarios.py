"""Version LONGUE des scenarios de Titan : la cible est repoussee pour aller jusqu'au supersonique.

Dans scenarios.json, chaque cas s'arrete la ou Titan sature (>= 2200 uu/s) : c'est la definition
de extract_scenarios.py (fin de l'ACCELERATION). Un bot un peu en retard arrive donc a la cible sans
avoir atteint le supersonique, et le banc ne dit pas s'il l'atteindrait.

Ce script lit scenarios.json et le replay, et ecrit scenarios_long.json :
- meme depart, meme direction depart -> cible ;
- cible repoussee de --extra uu (defaut 1500) le long de cette direction, dans la limite de ce que
  Titan a vraiment parcouru en ligne droite au sol apres la fin du cas (sur les coups d'envoi il
  continue tout droit 2200-2500 uu vers la balle ; en jeu ouvert il tourne ou ralentit bien plus
  tot) : au sol, dans un couloir de 300 uu, sans passer sous 2000 uu/s ;
- temps de reference = franchissement du nouveau plan par Titan, dans le replay (meme mesure que
  extract_scenarios.py) ;
- reference.time_to_supersonic = premier instant ou Titan atteint 2200 uu/s (vitesse au sol),
  depuis le depart.

scenarios.json n'est pas modifie : ses references et le journal restent comparables.

Usage (C:\\Python315, sans -I : il masque subtr_actor) :
    C:\\Python315\\python.exe -X utf8 tests/chaindashes/ChainDash/extend_scenarios.py [--extra 1500]
"""
import argparse
import json
import math
import os
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import extract_scenarios as X  # noqa: E402

SUPERSONIC = 2200.0
LATERAL_MAX = 300.0      # Titan doit rester dans ce couloir (uu) autour de la droite depart -> cible
MIN_EXTRA = 200.0        # en dessous, on garde la cible d'origine (extension inutile)
MARGIN = 100.0           # on s'arrete un peu avant la fin de la ligne droite de Titan
MIN_HOLD_SPEED = 2000.0  # Titan doit tenir sa vitesse : en dessous, il fait autre chose (virage, balle)


def supersonic_time(me, times, s, e):
    """Premier instant (interpole) ou la vitesse au sol atteint 2200, depuis le depart, ou None."""
    for k in range(s + 1, e + 1):
        if me.ok[k] and me.speed(k) >= SUPERSONIC:
            a, b = me.speed(k - 1), me.speed(k)
            f = (SUPERSONIC - a) / max(b - a, 1e-6)
            return times[k - 1] + f * (times[k] - times[k - 1]) - times[s]
    return None


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--extra", type=float, default=1500.0, help="allongement vise (uu), defaut 1500")
    ap.add_argument("-i", "--input", default=os.path.join(HERE, "scenarios.json"))
    ap.add_argument("-o", "--output", default=os.path.join(HERE, "scenarios_long.json"))
    ap.add_argument("--replays", default=os.path.join(HERE, "..", "replays_titan"))
    args = ap.parse_args()

    with open(args.input, encoding="utf-8") as f:
        src = json.load(f)

    cache = {}
    out = []
    print(f"{'id':<18} {'cat':<7} {'dist':>5} {'+ext':>5} {'t_ref':>6} {'t_long':>6} {'tSS':>6} {'vArr':>5} {'lat':>5}")
    for sc in src["scenarios"]:
        rp = sc["replay"]
        if rp not in cache:
            data = X.subtr_actor.get_replay_frames_data(os.path.join(args.replays, rp))
            fd = data["frame_data"]
            times = [m["time"] for m in fd["metadata_frames"]]
            active = [m["replicated_game_state_name"] == X.GAME_STATE_ACTIVE for m in fd["metadata_frames"]]
            me = X.Track(X.player_frames(fd, sc["player"]))
            others = [X.Track(fr) for fr in X.other_players_frames(fd, sc["player"])]
            ball = [X.v3(b["Data"]["rigid_body"]["location"]) if "Data" in b else None for b in fd["ball_data"]["frames"]]
            cache[rp] = (times, active, me, others, ball)
        times, active, me, others, ball = cache[rp]
        n = len(times)

        s, e = sc["frames"]
        start = me.pos[s]
        chord = X.sub(X.flat(me.pos[e]), X.flat(start))
        length = X.norm(chord)
        u = (chord[0] / length, chord[1] / length, 0.0)

        # Ligne droite de Titan apres la fin du cas : au sol, dans le couloir, sans balle ni voiture.
        last, along_last = e, length
        for k in range(e + 1, n):
            if not (active[k] and me.ok[k]):
                break
            p = me.pos[k]
            rel = X.sub(X.flat(p), X.flat(start))
            along = X.dot(rel, u)
            lat = rel[0] * u[1] - rel[1] * u[0]
            if (p[2] > X.EPISODE_MAX_Z or abs(lat) > LATERAL_MAX or me.speed(k) < MIN_HOLD_SPEED or abs(p[0]) > X.FIELD_MAX_X
                    or abs(p[1]) > X.FIELD_MAX_Y):
                break
            if ball[k] is not None and X.norm(X.sub(p, ball[k])) < X.BALL_CLEARANCE:
                break
            if any(o.ok[k] and X.norm(X.sub(p, o.pos[k])) < X.CAR_CLEARANCE for o in others):
                break
            last, along_last = k, along
            if along > length + args.extra + MARGIN:
                break

        extra = min(args.extra, along_last - length - MARGIN)
        new = json.loads(json.dumps(sc))
        tss = supersonic_time(me, times, s, last)
        if extra >= MIN_EXTRA:
            new_len = length + extra
            cross = X.crossing_time(me, times, s, last, start, u, new_len)
            if cross is None:
                extra = 0.0
        else:
            extra = 0.0
        if extra > 0.0:
            t_cross, lateral, v_cross = cross
            k_end = next(k for k in range(s, last + 1) if X.dot(X.sub(X.flat(me.pos[k]), X.flat(start)), u) >= new_len)
            v0 = me.speed(s)
            new["frames"] = [s, k_end]
            new["target"] = [round(start[0] + u[0] * new_len, 2), round(start[1] + u[1] * new_len, 2), X.GROUND_Z]
            r = new["reference"]
            r["time"] = round(t_cross - times[s], 4)
            r["time_to_end_frame"] = round(times[k_end] - times[s], 4)
            r["lateral_error"] = round(lateral, 1)
            r["speed_at_target"] = round(v_cross)
            r["boost_used"] = round(me.boost[s] - me.boost[k_end], 1)
            r["boosting_frames"] = sum(1 for k in range(s, k_end + 1) if me.boosting[k])
            new["ideal_straight"] = {
                "no_boost": round(X.straight_line_time(new_len, v0, 0.0, False), 3),
                "boost": round(X.straight_line_time(new_len, v0, me.boost[s], True), 3),
            }
            new["summary"]["distance"] = round(new_len)
            new["summary"]["v_end"] = round(me.speed(k_end))
            new["path"] = [[round(times[k] - times[s], 3), round(me.pos[k][0], 1), round(me.pos[k][1], 1),
                            round(me.pos[k][2], 1), round(me.speed(k))] for k in range(s, k_end + 1)]
        new["reference"]["time_to_supersonic"] = round(tss, 4) if tss is not None else None
        new["extension"] = round(extra)
        out.append(new)
        r = new["reference"]
        print(f"{sc['id']:<18} {sc['category']:<7} {round(length):>5} {round(extra):>+5} {sc['reference']['time']:>6.3f} "
              f"{r['time']:>6.3f} {tss if tss is not None else float('nan'):>6.3f} {r['speed_at_target']:>5} {r['lateral_error']:>+5.0f}")

    res = {
        "description": "Version longue de scenarios.json (cible repoussee jusqu'au supersonique). "
                       "Genere par tests/chaindashes/ChainDash/extend_scenarios.py, voir son en-tete.",
        "measure": src.get("measure"),
        "extra": args.extra,
        "scenarios": out,
    }
    with open(args.output, "w", encoding="utf-8") as f:
        json.dump(res, f, indent=1)
    print(f"\n{len(out)} scenarios -> {args.output}")


if __name__ == "__main__":
    main()
