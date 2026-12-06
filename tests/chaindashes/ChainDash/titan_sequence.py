# Séquence de Titan frame par frame, pour la comparer à la trace du bot (skill /chaindash, étape 3).
#   python -I -X utf8 tests/chaindashes/ChainDash/titan_sequence.py 892C16A8-2875 892C16A8-5325
# Colonnes : t depuis le départ du scénario, z, vz, vitesse, pitch, roulis (+ = côté droit en bas),
# boost (%), B/J/D/P = boost/saut/dodge/powerslide actifs, throttle/steer bruts (128 = neutre ;
# en l'air, steer = lacet), vitesses de rotation dans le repère voiture en deg/s (wR roulis, + = vers
# la droite ; wP tangage, + = nez qui monte ; wY lacet, + = vers la droite), hauteur estimée
# du bas de chaque roue (≈ 0 = au sol ; empattement Octane approché), direction de chaque dodge
# (0 = avant, − = gauche, + = droite), déduite de la variation de vitesse dans le repère voiture.
# Lancer avec C:\Python315\python.exe (là où subtr-actor-py est installé), sans -I (paquet
# installé côté utilisateur).
# Il faut subtr-actor-py (pip install subtr-actor-py).
import sys, json, math, os

root = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
sys.path.insert(0, os.path.join(root, "ChainDash"))
import extract_scenarios as E

REPLAY = os.path.join(root, "replays_titan", "892C16A84F3985561A37DA97CEA97385.replay")
FRAMES_AFTER = 48

# Bas de roue dans le repère voiture (x avant, y droite), voiture au repos à z = 17.01.
WHEELS = {"AvG": (51.0, -27.0), "AvD": (51.0, 27.0), "ArG": (-34.0, -29.0), "ArD": (-34.0, 29.0)}


def mat(p, y, r):
    """Mat3x3 de RedUtils (pitch, yaw, roll) -> forward, right, up."""
    cp, sp, cy, sy, cr, sr = math.cos(p), math.sin(p), math.cos(y), math.sin(y), math.cos(r), math.sin(r)
    return ((cp * cy, cp * sy, sp),
            (cy * sp * sr - cr * sy, sy * sp * sr + cr * cy, -cp * sr),
            (-cr * cy * sp - sr * sy, -cr * sy * sp + sr * cy, cp * cr))


def wheel_heights(D):
    rb = D["rigid_body"]
    p, y, r = E.quat_to_rotator(rb["rotation"])
    F, R, U = mat(p, y, r)
    z = rb["location"]["z"]
    return {k: z + F[2] * ox + R[2] * oy + U[2] * (-17.01) for k, (ox, oy) in WHEELS.items()}


def main(ids):
    scenarios = {s["id"]: s for s in json.load(open(os.path.join(root, "ChainDash", "scenarios.json")))["scenarios"]}
    data = E.subtr_actor.get_replay_frames_data(REPLAY)
    frames = E.player_frames(data["frame_data"], "Titan")
    for sid in ids:
        s = scenarios[sid]
        f0 = s["frames"][0]
        print("=====", sid, s["category"], "départ frame", f0,
              "| roues : hauteur estimée du bas de roue (≈0 = au sol)")
        print("  t     z    vz  vit  pitch  roll  boost B J D P   thr  str |   wR   wP   wY |  AvG  AvD  ArG  ArD | dodge")
        prev = None
        for i in range(f0 - 2, min(f0 + FRAMES_AFTER, len(frames))):
            x = frames[i]
            if "Data" not in x:
                continue
            D = x["Data"]
            rb = D["rigid_body"]
            p, y, r = E.quat_to_rotator(rb["rotation"])
            v = rb["linear_velocity"] or {"x": 0, "y": 0, "z": 0}
            speed = math.hypot(v["x"], v["y"])
            h = wheel_heights(D)
            F, R, U = mat(p, y, r)
            w = rb.get("angular_velocity") or {"x": 0, "y": 0, "z": 0}
            w = (w["x"] / 100, w["y"] / 100, w["z"] / 100)  # replay : rad/s × 100
            dot = lambda a, b: a[0] * b[0] + a[1] * b[1] + a[2] * b[2]
            # Repère RedUtils (Unreal, main gauche) : roulis + = côté droit en bas, lacet + = droite.
            wR, wP, wY = (math.degrees(-dot(w, F)), math.degrees(-dot(w, R)), math.degrees(dot(w, U)))
            inp = D.get("input", {})
            note = ""
            # Nouveau dodge : front montant de dodge_active, OU changement de dodge_torque (un dodge
            # relancé juste après le reset garde dodge_active à 1 : invisible sans ça), OU saut de
            # vitesse au sol > 150 uu/s en une frame sans boost suffisant pour l'expliquer.
            pv0 = (prev["rigid_body"]["linear_velocity"] or {"x": 0, "y": 0, "z": 0}) if prev else None
            jump_v = prev is not None and speed - math.hypot(pv0["x"], pv0["y"]) > 150
            new_torque = (prev is not None and inp.get("dodge_torque") is not None
                          and inp.get("dodge_torque") != prev.get("input", {}).get("dodge_torque"))
            if prev is not None and D["dodge_active"] and (not prev["dodge_active"] or new_torque or jump_v):
                F, R, U = mat(p, y, r)
                pv = prev["rigid_body"]["linear_velocity"] or {"x": 0, "y": 0, "z": 0}
                dv = (v["x"] - pv["x"], v["y"] - pv["y"])
                fwd = dv[0] * F[0] + dv[1] * F[1]
                rgt = dv[0] * R[0] + dv[1] * R[1]
                side = "droite" if rgt > 0 else "gauche"
                note = (f"<< DODGE {math.degrees(math.atan2(rgt, fwd)):+.0f}° (avant-{side}) "
                        f"Δv={math.hypot(*dv):.0f} torque={inp.get('dodge_torque')}")
            print(f" {(i - f0) / 30:5.2f} {rb['location']['z']:5.1f} {v['z']:5.0f} {speed:4.0f} "
                  f"{math.degrees(p):6.1f} {math.degrees(r):5.1f}  {D['boost_amount'] * 100 / 255:4.0f} "
                  f"{int(D['boost_active'])} {int(D['jump_active'])} {int(D['dodge_active'])} "
                  f"{int(D.get('powerslide_active') or 0)}  "
                  f"{inp.get('throttle', '-'):>4} {inp.get('steer', '-'):>4} |"
                  f"{wR:5.0f}{wP:5.0f}{wY:5.0f} |"
                  + "".join(f"{h[k]:5.1f}" for k in WHEELS) + " | " + note)
            prev = D


if __name__ == "__main__":
    main(sys.argv[1:] or ["892C16A8-2875", "892C16A8-5325"])
