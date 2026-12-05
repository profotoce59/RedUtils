import sys, math, itertools
import os; sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from titan_replay_base import FR, set_from
from rglab import Sim, ctl, angles
def policy(side_rule="tilt_rate", tilt_th=12, rate_th=60, delay=0, cang=45, hb="contact", ptgt=-8, pk=2.0,
           cancel_ticks=4, thr=1.0, entry_sub=3, n=360, f0=2875+18, verbose=False, maxdelay=12, cang_hi=None, vth=1900):
    sim = Sim(); set_from(sim, FR[f0])
    nd = 0; touched = False; sinceLift = 0; sinceDodge = 999; last = -1; flat = 0; valid = 0; t_end = n
    gaps = []; tl = None; sides = []; ever = False
    for t in range(n):
        c = sim.get(); p, r = angles(c); g = c.isOnGround
        F = (c.fwd.x, c.fwd.y, c.fwd.z)
        rate = -math.degrees(c.ang.x*F[0] + c.ang.y*F[1] + c.ang.z*F[2])
        if g: touched = True; sinceLift = 0; ever = True
        else: sinceLift += 1
        flat = flat + 1 if (g and abs(r) < 4 and abs(p) < 4) else 0
        if ever and (c.pos.z > 45 or flat > 24 or abs(r) > 70):
            t_end = t; break
        sinceDodge += 1
        h = 0
        if hb == "always": h = 1
        elif hb == "contact": h = 1 if (g or sinceLift <= 2) else 0
        elif hb == "dodge": h = 1 if sinceDodge <= 4 else 0
        want = False
        if nd == 0: want = (t == entry_sub)
        elif touched and not g and sinceLift > delay: want = True
        elif touched and not g and sinceLift > maxdelay: want = True
        if want:
            if nd == 0: side = -1
            else:
                if side_rule == "alt": side = -last
                elif side_rule == "tilt": side = -1 if r > 0 else 1
                else:  # tilt_rate : penchée nettement -> côté opposé ; sinon sens du roulis
                    if abs(r) >= tilt_th: side = -1 if r > 0 else 1
                    elif abs(rate) >= rate_th: side = 1 if rate > 0 else -1
                    else: side = -last
            vv = math.hypot(c.vel.x, c.vel.y)
            A = math.radians(45 if nd == 0 else (cang_hi if (cang_hi is not None and vv >= vth) else cang))
            if nd >= 1 and not c.hasFlipped: valid += 1
            k = ctl(throttle=thr, jump=1, pitch=-math.cos(A), yaw=side*math.sin(A), handbrake=h, boost=1 if nd == 0 else 0)
            if tl is not None: gaps.append(t - tl)
            tl = t; nd += 1; last = side; touched = False; sinceDodge = 0; sides.append(side)
        else:
            if (nd == 1 and c.hasFlipped and not touched) or sinceDodge <= cancel_ticks: pitch = 1.0
            else: pitch = max(-1.0, min(1.0, (ptgt - p) / pk))
            k = ctl(throttle=thr, pitch=pitch, handbrake=h, boost=1 if nd == 0 else 0)
        if verbose: print("t=%3d z=%5.1f v=%5.0f p=%6.1f r=%6.1f rate=%5.0f g=%d f=%d nd=%d" % (t, c.pos.z, math.hypot(c.vel.x, c.vel.y), p, r, rate, g, c.hasFlipped, nd))
        sim.step(k)
    c = sim.get(); v = math.hypot(c.vel.x, c.vel.y); sim.close()
    return valid, t_end, gaps, "".join("D" if s > 0 else "G" for s in sides), round(v)
if __name__ == "__main__":
    res = []
    for sr, tt, dl, cang, hb, ptgt, ct in itertools.product(("alt", "tilt", "tilt_rate"), (8, 15), (0, 2, 5), (45, 60, 90), ("none", "contact", "dodge"), (-11, -8), (2, 4, 8)):
        if sr != "tilt_rate" and tt == 15: continue
        out = policy(sr, tt, 60, dl, cang, hb, ptgt, 2.0, ct)
        res.append((out[0], sr, tt, dl, cang, hb, ptgt, ct, out[1], out[2][:12], out[3][:14], out[4]))
    res.sort(key=lambda x: (-x[0], -x[8]))
    for r in res[:20]: print(r)
    from collections import Counter
    print(sorted(Counter(r[0] for r in res).items()))
