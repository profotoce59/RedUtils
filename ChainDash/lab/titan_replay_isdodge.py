import sys, math
import os; sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from titan_replay_base import FR, set_from, stick_from_torque, state_of
from rglab import Sim, ctl, angles
def isdodge(D, P):
    if not D["dodge_active"]: return False
    if not P["dodge_active"]: return True
    if D["input"].get("dodge_torque") != P["input"].get("dodge_torque"): return True
    v = D["rigid_body"]["linear_velocity"]; pv = P["rigid_body"]["linear_velocity"]
    return math.hypot(v["x"], v["y"]) - math.hypot(pv["x"], pv["y"]) > 150
def run(f0, nframes, sub=3, ptgt=-11, pk=5.0, roll_next=0.0, hb_on=True, verbose=True, cancel_entry=1.0, steer_on=True):
    sim = Sim(); set_from(sim, FR[f0])
    dl = [k for k in range(1, nframes) if isdodge(FR[f0+k], FR[f0+k-1])]
    side = {k: (1 if FR[f0+k]["input"]["dodge_torque"][0] < 0 else -1) for k in dl}
    ok = bad = 0; nd = 0; diverge = None
    for k in range(1, nframes):
        D = FR[f0+k]; inp = D.get("input", {})
        thr = (inp.get("throttle",128)-128)/127; st = (inp.get("steer",128)-128)/127 if steer_on else 0
        hb = 1 if (hb_on and D.get("powerslide_active")) else 0
        nxt = next((side[kk] for kk in dl if kk > k), 0)
        for tick in range(4):
            c = sim.get(); p, r = angles(c)
            if k in side and tick == sub:
                ps, ys = stick_from_torque(inp.get("dodge_torque"))
                if c.hasFlipped or c.isOnGround: bad += 1
                else: ok += 1
                nd += 1
                kk = ctl(throttle=thr, steer=st, pitch=ps, yaw=ys, jump=1, boost=int(D["boost_active"]), handbrake=hb)
            else:
                if nd == 1 and c.hasFlipped: pitch, roll = cancel_entry, 0.0
                else: pitch, roll = max(-1, min(1, (ptgt - p) / pk)), roll_next * nxt
                kk = ctl(throttle=thr, steer=st, pitch=pitch, roll=roll, boost=int(D["boost_active"]), handbrake=hb)
            sim.step(kk)
        c = sim.get(); p, r = angles(c); rb, (tp, ty, tr) = state_of(D)
        if diverge is None and (abs(c.pos.z - rb['location']['z']) > 8 or abs(r - math.degrees(tr)) > 15): diverge = k
        if verbose:
            print(f"f+{k:2d} sim z={c.pos.z:5.1f} v={math.hypot(c.vel.x,c.vel.y):5.0f} p={p:6.1f} r={r:6.1f} g={c.isOnGround} f={c.hasFlipped} | "
                  f"titan z={rb['location']['z']:5.1f} v={math.hypot(rb['linear_velocity']['x'],rb['linear_velocity']['y']):5.0f} p={math.degrees(tp):6.1f} r={math.degrees(tr):6.1f}{' <<DODGE %+d' % side[k] if k in side else ''} P={int(D.get('powerslide_active') or 0)}")
    sim.close(); return ok, bad, diverge
if __name__ == "__main__":
    best = []
    for sub in (0, 1, 2, 3):
        for ptgt in (-14, -11, -8):
            for rn in (0.0, 1.0):
                for hb in (True, False):
                    ok, bad, dv = run(2875+18, 34, sub, ptgt, 5.0, rn, hb, verbose=False)
                    best.append((ok, -bad, dv or 99, sub, ptgt, rn, hb))
    best.sort(reverse=True)
    for b in best[:10]: print(b)
