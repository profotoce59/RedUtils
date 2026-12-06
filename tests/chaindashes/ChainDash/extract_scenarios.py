"""
Extraction des CHAINDASHES d'un replay -> scenarios de state setting.

Titan accelere au sol en enchainant des micro-dodges : saut d'un tick, dodge immediat, la
voiture ne decolle que de ~10-15 uu (z ~27-33 au lieu de 17) et retombe en ~0.1 s. Il en
enchaine un toutes les 3-5 frames de replay (0.10-0.17 s) et passe de ~1100 a 2300 uu/s
en ~0.3 s SANS boost. Ce script repere ces enchainements et en fait des cas de test :

    depart  = dernier etat AU SOL avant le premier dash (rejouable par state setting : rien
              de cache, pas de saut ni de flip en cours que le state setter remettrait a zero)
    cible   = position de Titan a la fin de l'acceleration (pic de vitesse apres le dernier dash)
    t_ref   = temps mis par Titan pour franchir la cible (voir MESURE ci-dessous)

MESURE (la meme pour Titan et pour notre bot, cf. GoToBot) : on trace le plan perpendiculaire
a la droite depart->cible, passant par la cible. L'arrivee est l'instant ou la voiture FRANCHIT
ce plan (interpole entre deux frames). On releve aussi l'ecart lateral au franchissement : un
bot qui passe a 300 uu a cote n'a pas vraiment atteint la cible.

Usage :
    pip install subtr-actor-py       (parseur de replays, bindings Rust/boxcars)
    python tests/chaindashes/ChainDash/extract_scenarios.py tests/chaindashes/replays_titan/*.replay
    python tests/chaindashes/ChainDash/extract_scenarios.py tests/chaindashes/replays_titan/ --player Titan -o tests/chaindashes/ChainDash/scenarios.json

Unites du replay (verifiees sur le replay fourni) :
  - 30 frames/s ; positions et vitesses en uu, uu/s ;
  - vitesse angulaire x100 (max observe 550 = 5.5 rad/s, le plafond du jeu) ;
  - boost en unites brutes 0-255 (85 au coup d'envoi = 33 %) ;
  - rotation en quaternion Unreal -> converti en pitch/yaw/roll RLBot (formule FQuat::Rotator,
    coherente avec RedUtils Mat3x3 : Right.z = -cos(pitch)*sin(roll)) ;
  - etat de jeu 31 = jeu actif (30 = compte a rebours, 44/47 = but et replay).
"""

import argparse
import glob
import json
import math
import os
import sys

try:
    import subtr_actor
except ImportError:
    sys.exit("Module subtr_actor absent : pip install subtr-actor-py")

GAME_STATE_ACTIVE = 31
GROUND_Z = 17.01
BOOST_RAW_MAX = 255.0
ANGVEL_SCALE = 100.0

# --- Detection des dashes ---
# Une chaine typique : un dodge d'ENTREE plus haut (wavedash classique, dodge vers z ~50-60 en
# redescendant), puis des MICRO-DASHES ou la voiture ne depasse pas z ~35.
DASH_START_MAX_Z = 70.0      # dodge pris en compte dans une chaine (au-dela : flip aerien)
MICRO_START_MAX_Z = 45.0     # micro-dash : z au debut du dodge...
MICRO_PEAK_MAX_Z = 60.0      # ...et z max sur les frames qui suivent (un vrai flip monte bien plus)
DASH_PEAK_WINDOW = 8         # frames
CHAIN_MAX_GAP = 12           # frames entre deux dashes d'une meme chaine (0.4 s)
CHAIN_MIN_MICRO = 2          # au moins 2 micro-dashes pour parler de chaindash

# --- Etat de depart rejouable ---
START_SEARCH_BACK = 30       # frames avant le 1er dash (1 s : le saut d'entree dure ~0.3-0.5 s)
START_MAX_Z = 26.0           # au sol : 17.01 au repos, jusqu'a ~25 a l'atterrissage (roues en contact)
START_MAX_VZ = 250.0         # |vz| : accepte la frame d'IMPACT a l'atterrissage (roues deja au contact)
START_MIN_UP_Z = 0.97        # voiture a plat
START_NO_DODGE_BEFORE = 8    # frames sans dodge avant le depart : jamais au milieu d'un flip
                             # (son effet persiste et le state setter ne sait pas le reproduire)

# --- Fin de l'acceleration ---
END_SEARCH = 8               # frames apres le dernier dash, on prend le pic de vitesse
SATURATION_SPEED = 2200.0    # l'acceleration est finie (plafond 2300)
SATURATION_PEAK = 3          # frames apres la saturation pour prendre le pic

# --- Filtres de qualite ---
MIN_DISTANCE = 300.0
MIN_SPEED_GAIN = 250.0
BALL_CLEARANCE = 260.0       # pas de contact balle pendant l'episode
CAR_CLEARANCE = 320.0        # pas de bump / demo
FIELD_MAX_X = 3900.0         # loin des murs lateraux
FIELD_MAX_Y = 4900.0         # loin des murs du fond
EPISODE_MAX_Z = 110.0        # le saut d'entree monte a ~70-80 ; au-dela ce n'est plus de la conduite


def quat_to_rotator(q):
    """FQuat (Unreal) -> (pitch, yaw, roll) en radians, convention RLBot."""
    x, y, z, w = q["x"], q["y"], q["z"], q["w"]
    sing = z * x - w * y
    pitch = math.asin(max(-1.0, min(1.0, 2.0 * sing)))
    yaw = math.atan2(2.0 * (w * z + x * y), 1.0 - 2.0 * (y * y + z * z))
    roll = math.atan2(-2.0 * (w * x + y * z), 1.0 - 2.0 * (x * x + y * y))
    return pitch, yaw, roll


def quat_up_z(q):
    x, y = q["x"], q["y"]
    return 1.0 - 2.0 * (x * x + y * y)


def v3(d):
    # Corps physique endormi : le replay omet la vitesse -> nulle.
    return (0.0, 0.0, 0.0) if d is None else (d["x"], d["y"], d["z"])


def sub(a, b):
    return (a[0] - b[0], a[1] - b[1], a[2] - b[2])


def dot(a, b):
    return a[0] * b[0] + a[1] * b[1] + a[2] * b[2]


def norm(a):
    return math.sqrt(dot(a, a))


def flat(a):
    return (a[0], a[1], 0.0)


def straight_line_time(distance, v0, boost, use_boost, tick=1.0 / 120.0, max_time=10.0):
    """Temps IDEALISE pour parcourir `distance` en ligne droite, deja aligne, sans tourner ni
    sauter : throttle plein (+ boost tant qu'il en reste). Modele 1D standard du jeu
    (throttle 1600 -> 160 uu/s2 entre 0 et 1400 uu/s, nul au-dela de 1410 ; boost +991.667,
    33.3 /s ; plafond 2300). Sert d'echelle : en dessous de 'no_boost', la chaine de dashes
    bat la conduite sans boost ; en dessous de 'boost', elle bat meme le boost."""
    v, x, t = v0, 0.0, 0.0
    while x < distance and t < max_time:
        if v < 1400.0:
            a = 1600.0 - v * (1600.0 - 160.0) / 1400.0
        elif v < 1410.0:
            a = 160.0 - (v - 1400.0) * 16.0
        else:
            a = 0.0
        if use_boost and boost > 0:
            a += 991.667
            boost -= 33.3 * tick
        v_new = min(2300.0, v + a * tick)
        step = (v + v_new) / 2.0 * tick
        if x + step >= distance:
            return t + tick * (distance - x) / max(step, 1e-9)
        x += step
        v = v_new
        t += tick
    return t


def player_frames(frame_data, name):
    for _pid, pdata in frame_data["players"]:
        for f in pdata["frames"]:
            if "Data" in f:
                if f["Data"].get("player_name") == name:
                    return pdata["frames"]
                break
    return None


def other_players_frames(frame_data, name):
    out = []
    for _pid, pdata in frame_data["players"]:
        first = next((f for f in pdata["frames"] if "Data" in f), None)
        if first is not None and first["Data"].get("player_name") != name:
            out.append(pdata["frames"])
    return out


class Track:
    """Colonnes par frame pour un joueur (None si la voiture n'existe pas a cette frame)."""

    def __init__(self, frames):
        self.ok, self.pos, self.vel, self.quat, self.angvel = [], [], [], [], []
        self.boost, self.dodge, self.jump, self.djump, self.boosting = [], [], [], [], []
        for f in frames:
            D = f.get("Data") if isinstance(f, dict) else None
            if D is None:
                self.ok.append(False)
                for col in (self.pos, self.vel, self.quat, self.angvel, self.boost,
                            self.dodge, self.jump, self.djump, self.boosting):
                    col.append(None)
                continue
            rb = D["rigid_body"]
            self.ok.append(True)
            self.pos.append(v3(rb["location"]))
            self.vel.append(v3(rb["linear_velocity"]))
            self.quat.append(rb["rotation"])
            w = v3(rb["angular_velocity"])
            self.angvel.append(tuple(c / ANGVEL_SCALE for c in w))
            self.boost.append(D["boost_amount"] * 100.0 / BOOST_RAW_MAX)
            self.dodge.append(bool(D["dodge_active"]))
            self.jump.append(bool(D["jump_active"]))
            self.djump.append(bool(D["double_jump_active"]))
            self.boosting.append(bool(D["boost_active"]))

    def speed(self, i):
        return norm(flat(self.vel[i]))


def crossing_time(track, times, s, e, start, direction, length):
    """Instant (interpole) ou la voiture franchit le plan {p : (p-start).dir = length}.
    Renvoie (t, ecart_lateral, vitesse) ou None."""
    prev = None
    for i in range(s, e + 1):
        p = dot(sub(flat(track.pos[i]), flat(start)), direction)
        if p >= length:
            if prev is None:
                a = 1.0
                i0 = i
            else:
                i0 = i - 1
                a = (length - prev) / max(p - prev, 1e-6)
            t = times[i0] + a * (times[i] - times[i0])
            pa, pb = track.pos[i0], track.pos[i]
            pt = tuple(pa[k] + a * (pb[k] - pa[k]) for k in range(3))
            rel = sub(flat(pt), flat(start))
            lateral = rel[0] * direction[1] - rel[1] * direction[0]
            sp = track.speed(i0) + a * (track.speed(i) - track.speed(i0))
            return t, lateral, sp
        prev = p
    return None


def extract(replay_path, player):
    data = subtr_actor.get_replay_frames_data(replay_path)
    fd = data["frame_data"]
    md = fd["metadata_frames"]
    times = [m["time"] for m in md]
    active = [m["replicated_game_state_name"] == GAME_STATE_ACTIVE for m in md]

    frames = player_frames(fd, player)
    if frames is None:
        names = [f["Data"]["player_name"] for _p, pd in fd["players"] for f in pd["frames"][:1] if "Data" in f]
        raise SystemExit(f"Joueur {player!r} absent de {replay_path} (joueurs : {names})")
    me = Track(frames)
    others = [Track(f) for f in other_players_frames(fd, player)]
    ball = [v3(b["Data"]["rigid_body"]["location"]) if "Data" in b else None
            for b in fd["ball_data"]["frames"]]
    n = len(times)

    def usable(i):
        return 0 <= i < n and active[i] and me.ok[i]

    # 1. Departs de dodges pres du sol (front montant de dodge_active)
    dashes, micro = [], set()
    for i in range(1, n):
        if not usable(i) or not me.dodge[i] or (me.ok[i - 1] and me.dodge[i - 1]):
            continue
        if me.pos[i][2] > DASH_START_MAX_Z:
            continue
        dashes.append(i)
        window = [me.pos[k][2] for k in range(i, min(n, i + DASH_PEAK_WINDOW)) if me.ok[k]]
        if me.pos[i][2] <= MICRO_START_MAX_Z and max(window) <= MICRO_PEAK_MAX_Z:
            micro.add(i)

    # 2. Chaines
    chains, cur = [], []
    for i in dashes:
        if cur and (i - cur[-1] > CHAIN_MAX_GAP or not all(usable(k) for k in range(cur[-1], i + 1))):
            chains.append(cur)
            cur = []
        cur.append(i)
    if cur:
        chains.append(cur)
    chains = [c for c in chains if sum(1 for i in c if i in micro) >= CHAIN_MIN_MICRO]

    scenarios, rejected = [], []
    base = os.path.splitext(os.path.basename(replay_path))[0][:8]
    for chain in chains:
        f0, fl = chain[0], chain[-1]
        info = {"first_dash_frame": f0, "dashes": len(chain), "t": round(times[f0], 2)}

        # 3. Etat de depart au sol
        s = None
        for k in range(f0 - 1, max(-1, f0 - 1 - START_SEARCH_BACK), -1):
            if not usable(k):
                break
            if (me.pos[k][2] < START_MAX_Z and not me.jump[k] and not me.djump[k]
                    and abs(me.vel[k][2]) < START_MAX_VZ and quat_up_z(me.quat[k]) > START_MIN_UP_Z
                    and not any(me.ok[j] and me.dodge[j] for j in range(max(0, k - START_NO_DODGE_BEFORE), k + 1))):
                s = k
                break
        if s is None:
            rejected.append({**info, "raison": "pas d'etat au sol rejouable avant le 1er dash"})
            continue

        # 4. Fin de l'ACCELERATION (pas de la chaine : Titan continue de dasher a 2300 pour
        #    tenir le supersonique, puis finit souvent sur la balle). Premiere frame ou la vitesse
        #    sature, puis le pic juste apres ; a defaut, le pic qui suit le dernier dash.
        sat = next((k for k in range(f0, fl + END_SEARCH + 1) if usable(k) and me.speed(k) >= SATURATION_SPEED), None)
        if sat is not None:
            fl = max([i for i in chain if i <= sat], default=f0)
            chain = [i for i in chain if i <= sat]
            cands = [k for k in range(sat, min(n, sat + SATURATION_PEAK + 1)) if usable(k)]
        else:
            cands = [k for k in range(fl, min(n, fl + END_SEARCH + 1)) if usable(k)]
        e = max(cands, key=me.speed)
        if not all(usable(k) for k in range(s, e + 1)):
            rejected.append({**info, "raison": "episode coupe (pause / but / voiture absente)"})
            continue

        start, target = me.pos[s], me.pos[e]
        chord = sub(flat(target), flat(start))
        length = norm(chord)
        path = sum(norm(sub(flat(me.pos[k + 1]), flat(me.pos[k]))) for k in range(s, e))
        v0, v1 = me.speed(s), me.speed(e)
        info.update({"distance": round(length), "v0": round(v0), "v1": round(v1)})

        # 5. Filtres
        reason = None
        if length < MIN_DISTANCE:
            reason = f"trop court ({length:.0f} uu)"
        elif v1 - v0 < MIN_SPEED_GAIN:
            reason = f"gain de vitesse trop faible ({v1 - v0:+.0f})"
        elif any(abs(me.pos[k][0]) > FIELD_MAX_X or abs(me.pos[k][1]) > FIELD_MAX_Y or me.pos[k][2] > EPISODE_MAX_Z
                 for k in range(s, e + 1)):
            reason = "hors du sol degage (mur, but, en l'air)"
        else:
            dball = min(norm(sub(me.pos[k], ball[k])) for k in range(s, e + 1) if ball[k] is not None)
            dcar = min((norm(sub(me.pos[k], o.pos[k])) for o in others for k in range(s, e + 1) if o.ok[k]),
                       default=1e9)
            info.update({"min_ball_dist": round(dball), "min_car_dist": round(dcar)})
            if dball < BALL_CLEARANCE:
                reason = f"contact balle possible (dist min {dball:.0f})"
            elif dcar < CAR_CLEARANCE:
                reason = f"contact voiture possible (dist min {dcar:.0f})"
        if reason:
            rejected.append({**info, "raison": reason})
            continue

        direction = (chord[0] / length, chord[1] / length, 0.0)
        cross = crossing_time(me, times, s, e, start, direction, length)
        t_ref, lateral, v_cross = cross if cross else (times[e], 0.0, v1)

        pitch, yaw, roll = quat_to_rotator(me.quat[s])
        heading = math.atan2(me.vel[s][1], me.vel[s][0]) if v0 > 100 else yaw
        angle_to_target = math.degrees((math.atan2(direction[1], direction[0]) - yaw + math.pi) % (2 * math.pi) - math.pi)

        # Coup d'envoi : le jeu vient de reprendre (< 2 s) et la balle est encore au centre
        resume = s
        while resume > 0 and active[resume - 1]:
            resume -= 1
        kickoff = times[s] - times[resume] < 2.0 and ball[s] is not None and abs(ball[s][0]) < 1 and abs(ball[s][1]) < 1

        scenarios.append({
            "id": f"{base}-{s}",
            "category": "kickoff" if kickoff else "jeu",
            "replay": os.path.basename(replay_path),
            "player": player,
            "frames": [s, e],
            "game_time": round(times[s], 3),
            "start": {
                "location": [round(c, 2) for c in me.pos[s]],
                "velocity": [round(c, 2) for c in me.vel[s]],
                "rotation": [round(pitch, 5), round(yaw, 5), round(roll, 5)],
                "angular_velocity": [round(c, 4) for c in me.angvel[s]],
                "boost": round(me.boost[s], 1),
            },
            "target": [round(target[0], 2), round(target[1], 2), GROUND_Z],
            "reference": {
                "time": round(t_ref - times[s], 4),
                "time_to_end_frame": round(times[e] - times[s], 4),
                "lateral_error": round(lateral, 1),
                "speed_at_target": round(v_cross),
                "boost_used": round(me.boost[s] - me.boost[e], 1),
                "boosting_frames": sum(1 for k in range(s, e + 1) if me.boosting[k]),
                "dashes": len(chain),
                "micro_dashes": sum(1 for k in chain if k in micro),
                "dash_times": [round(times[k] - times[s], 3) for k in chain],
                "straightness": round(length / path, 4) if path > 0 else 1.0,
            },
            # Echelles idealisees (ligne droite, deja aligne) : voir straight_line_time
            "ideal_straight": {
                "no_boost": round(straight_line_time(length, v0, 0.0, False), 3),
                "boost": round(straight_line_time(length, v0, me.boost[s], True), 3),
            },
            "summary": {
                "distance": round(length),
                "v0": round(v0),
                "v_end": round(v1),
                "angle_to_target_deg": round(angle_to_target, 1),
                "heading_vs_yaw_deg": round(math.degrees((heading - yaw + math.pi) % (2 * math.pi) - math.pi), 1),
            },
            # Trajectoire de Titan, pour l'affichage en jeu et la comparaison fine (t, x, y, z, vitesse sol)
            "path": [[round(times[k] - times[s], 3), round(me.pos[k][0], 1), round(me.pos[k][1], 1),
                      round(me.pos[k][2], 1), round(me.speed(k))] for k in range(s, e + 1)],
            "ball_at_start": [round(c, 1) for c in ball[s]] if ball[s] else None,
        })

    return scenarios, rejected, len(dashes), len(chains)


def main():
    here = os.path.dirname(os.path.abspath(__file__))
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("replays", nargs="+", help="fichiers .replay ou dossiers")
    ap.add_argument("--player", default="Titan")
    ap.add_argument("-o", "--output", default=os.path.join(here, "scenarios.json"))
    args = ap.parse_args()

    paths = []
    for p in args.replays:
        paths += sorted(glob.glob(os.path.join(p, "*.replay"))) if os.path.isdir(p) else [p]
    if not paths:
        sys.exit("Aucun replay trouve.")

    all_scen, all_rej = [], []
    for p in paths:
        scen, rej, ndash, nchain = extract(p, args.player)
        print(f"{os.path.basename(p)} : {ndash} dashes bas, {nchain} chaines, "
              f"{len(scen)} scenarios retenus, {len(rej)} rejetes")
        all_scen += scen
        all_rej += [{"replay": os.path.basename(p), **r} for r in rej]

    out = {
        "description": "Chaindashes de Titan extraits de replays. Voir ChainDash/README.md.",
        "measure": "arrivee = franchissement du plan perpendiculaire a depart->cible passant par la cible",
        "scenarios": all_scen,
        "rejected": all_rej,
    }
    with open(args.output, "w", encoding="utf-8") as f:
        json.dump(out, f, indent=1)

    print(f"\n{len(all_scen)} scenarios -> {args.output}\n")
    print(f"{'id':<18} {'cat':<7} {'dist':>5} {'v0':>5} {'vFin':>5} {'angle':>6} {'dashes':>6} {'boost0':>6} {'used':>5} "
          f"{'t_ref':>6} {'ideal_noB':>9} {'ideal_B':>8}")
    for s in all_scen:
        r, m, i = s["reference"], s["summary"], s["ideal_straight"]
        print(f"{s['id']:<18} {s['category']:<7} {m['distance']:>5} {m['v0']:>5} {m['v_end']:>5} {m['angle_to_target_deg']:>6.1f} "
              f"{r['dashes']:>6} {s['start']['boost']:>6.1f} {r['boost_used']:>5.1f} {r['time']:>6.3f} "
              f"{i['no_boost']:>9.3f} {i['boost']:>8.3f}")
    reasons = {}
    for r in all_rej:
        key = r["raison"].split(" (")[0]
        reasons[key] = reasons.get(key, 0) + 1
    print("\nRejets :", ", ".join(f"{k} x{v}" for k, v in sorted(reasons.items(), key=lambda kv: -kv[1])))


if __name__ == "__main__":
    main()
