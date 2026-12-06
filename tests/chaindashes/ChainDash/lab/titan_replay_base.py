# Rejoue dans RocketGPU l'état + les entrées de Titan (replay 30 Hz -> 4 ticks à 120 Hz par frame).
import sys, os, math, json, ctypes as C
ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))  # tests/chaindashes
sys.path.insert(0, os.path.join(ROOT, "ChainDash"))
import extract_scenarios as E
from rglab import Sim, ctl, angles, mat, V, Car, L
REPLAY = os.path.join(ROOT, "replays_titan", "892C16A84F3985561A37DA97CEA97385.replay")
cache = os.path.join(os.path.dirname(os.path.abspath(__file__)), "titan_frames.json")  # cache du replay (régénéré si absent)
if not os.path.exists(cache):
    data = E.subtr_actor.get_replay_frames_data(REPLAY)
    fr = E.player_frames(data["frame_data"], "Titan")
    out = [x.get("Data") if isinstance(x, dict) else None for x in fr]
    json.dump(out, open(cache, "w"))
FR = json.load(open(cache))

def state_of(D):
    rb = D["rigid_body"]; p, y, r = E.quat_to_rotator(rb["rotation"])
    return rb, (p, y, r)

def set_from(sim, D, angsign=1.0):
    rb, (p, y, r) = state_of(D)
    c = Car(); f, rr, u = mat(p, y, r)
    L_ = rb["location"]; v = rb["linear_velocity"] or {"x":0,"y":0,"z":0}; w = rb["angular_velocity"] or {"x":0,"y":0,"z":0}
    c.pos = V(L_["x"], L_["y"], L_["z"]); c.vel = V(v["x"], v["y"], v["z"])
    c.ang = V(angsign*w["x"]/100, angsign*w["y"]/100, angsign*w["z"]/100)
    c.fwd = V(*f); c.right = V(*rr); c.up = V(*u)
    c.isOnGround = 0; c.hasJumped = 0; c.boost = D["boost_amount"]*100/255; c.timeSinceBoosted = 1
    L.rsc_car_set_state(sim.a, sim.id, C.byref(c))

def stick_from_torque(t):
    # relDodgeTorque = (-dodgeDir.y*X, dodgeDir.x*Y) avec X=2.6, Y=2.24 (×0.7071 en diagonale)
    if t is None: return 0.0, 0.0
    dy = -t[0] / 2.6; dx = t[1] / 2.24
    n = math.hypot(dx, dy) or 1
    return -dx / n, dy / n  # pitch stick, yaw stick

def run(f0, nframes=30, angsign=1.0, cancel=0.0, verbose=True, hb_on=True, sub=0):
    sim = Sim(); set_from(sim, FR[f0], angsign)
    prev = FR[f0]; ok = 0; bad = 0; dodges = 0
    for k in range(1, nframes):
        D = FR[f0 + k]; inp = D.get("input", {})
        thr = (inp.get("throttle", 128) - 128) / 127; st = (inp.get("steer", 128) - 128) / 127
        hb = 1 if (hb_on and D.get("powerslide_active")) else 0
        newdodge = D["dodge_active"] and not prev["dodge_active"]
        for tick in range(4):
            c = sim.get()
            if newdodge and tick == sub:
                ps, ys = stick_from_torque(inp.get("dodge_torque"))
                if c.hasFlipped or c.isOnGround: bad += 1
                else: ok += 1
                dodges += 1
                k_ = ctl(throttle=thr, steer=st, pitch=ps, yaw=ys, jump=1, boost=int(D["boost_active"]), handbrake=hb)
            else:
                k_ = ctl(throttle=thr, steer=st, pitch=cancel, yaw=0, boost=int(D["boost_active"]), handbrake=hb)
            sim.step(k_)
        c = sim.get(); p, r = angles(c)
        rb, (tp, ty, tr) = state_of(D)
        if verbose:
            print(f"f+{k:2d} sim z={c.pos.z:5.1f} vz={c.vel.z:5.0f} v={math.hypot(c.vel.x,c.vel.y):5.0f} p={p:6.1f} r={r:6.1f} g={c.isOnGround} f={c.hasFlipped} | "
                  f"titan z={rb['location']['z']:5.1f} p={math.degrees(tp):6.1f} r={math.degrees(tr):6.1f} D={int(D['dodge_active'])}{' <<DODGE' if newdodge else ''} P={int(D.get('powerslide_active') or 0)}")
        prev = D
    sim.close()
    return ok, bad, dodges

if __name__ == "__main__":
    f0 = 2875 + 25   # t = 0.83 s, Titan sur la chaîne
    for s in (1.0, -1.0):
        print("==== angsign", s)
        print(run(f0, 6, angsign=s))
