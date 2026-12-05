import sys, math
import os; sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from titan_replay_base import FR, set_from, stick_from_torque, state_of
from titan_replay_isdodge import isdodge
from rglab import Sim, ctl, angles
def sim_run(f0, nframes, subs, ptgt=-11, pk=2.0, rn=0.0, cancel_ticks=0, verbose=False):
    sim = Sim(); set_from(sim, FR[f0])
    dl = [k for k in range(1, nframes) if isdodge(FR[f0+k], FR[f0+k-1])]
    side = {k: (1 if FR[f0+k]["input"]["dodge_torque"][0] < 0 else -1) for k in dl}
    # tick absolu de chaque dodge : début de la frame k = (k-1)*4 ; sub dans [-3, 3]
    when = {}
    for i, k in enumerate(dl): when[(k-1)*4 + subs.get(i, 3)] = k
    err = []; nd = 0; ok = bad = 0; since = 999
    for k in range(1, nframes):
        D = FR[f0+k]; inp = D.get("input", {})
        thr = (inp.get("throttle",128)-128)/127; st = (inp.get("steer",128)-128)/127
        hb = 1 if D.get("powerslide_active") else 0
        for tick in range(4):
            T = (k-1)*4 + tick; c = sim.get(); p, r = angles(c); since += 1
            if T in when:
                kd = when[T]; Dd = FR[f0+kd]
                ps, ys = stick_from_torque(Dd["input"].get("dodge_torque"))
                if c.hasFlipped or c.isOnGround: bad += 1
                else: ok += 1
                nd += 1; since = 0
                kk = ctl(throttle=thr, steer=st, pitch=ps, yaw=ys, jump=1, boost=int(D["boost_active"]), handbrake=hb)
            else:
                if (nd == 1 and c.hasFlipped) or since <= cancel_ticks: pitch = 1.0
                else: pitch = max(-1, min(1, (ptgt - p) / pk))
                kk = ctl(throttle=thr, steer=st, pitch=pitch, boost=int(D["boost_active"]), handbrake=hb)
            sim.step(kk)
        c = sim.get(); p, r = angles(c); rb, (tp, ty, tr) = state_of(D)
        e = abs(c.pos.z - rb['location']['z']) + abs(r - math.degrees(tr)) * 0.5 + abs(p - math.degrees(tp)) * 0.5
        err.append(e)
        if verbose:
            print(f"f+{k:2d} sim z={c.pos.z:5.1f} v={math.hypot(c.vel.x,c.vel.y):5.0f} p={p:6.1f} r={r:6.1f} g={c.isOnGround} f={c.hasFlipped} | titan z={rb['location']['z']:5.1f} v={math.hypot(rb['linear_velocity']['x'],rb['linear_velocity']['y']):5.0f} p={math.degrees(tp):6.1f} r={math.degrees(tr):6.1f}{' <<DODGE %+d' % side[k] if k in side else ''}")
    sim.close(); return ok, bad, err, dl
def greedy(f0=2875+18, nframes=34, **kw):
    _, _, _, dl = sim_run(f0, nframes, {}, **kw)
    subs = {}
    for i, k in enumerate(dl):
        best = None
        for s in range(-3, 4):
            trial = dict(subs); trial[i] = s
            ok, bad, err, _ = sim_run(f0, min(nframes, k + 4), trial, **kw)
            score = (bad, sum(err[k-1:k+3]))
            if best is None or score < best[0]: best = (score, s)
        subs[i] = best[1]
    return subs
if __name__ == "__main__":
    for kw in (dict(ptgt=-11, pk=2.0), dict(ptgt=-8, pk=2.0, cancel_ticks=4), dict(ptgt=-11, pk=5.0, cancel_ticks=8)):
        subs = greedy(**kw)
        ok, bad, err, dl = sim_run(2875+18, 34, subs, **kw)
        print(kw, "subs", subs, "valides", ok, "ratés", bad, "err max", round(max(err),1), "dodges", dl)
    kw = dict(ptgt=-11, pk=2.0); subs = greedy(**kw); sim_run(2875+18, 34, subs, verbose=True, **kw)
