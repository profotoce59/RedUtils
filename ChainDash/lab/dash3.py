import sys, math, itertools
import os; sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from restate import load, set_from_row, row_ctl
from rglab import Sim, ctl, angles
def trial(rows, t0, delay, ang, cancel_ticks, ptgt, steer_mode, thr, hb_ticks, n=40):
    sim = Sim(); set_from_row(sim, rows[t0])
    dash_t = None; side = None; air = 0; streak = 0; best_streak = 0; zmax = 0; vafter = None; lift = None
    for k in range(n):
        c = sim.get(); p, r = angles(c); g = c.isOnGround; v = math.hypot(c.vel.x, c.vel.y)
        if dash_t is None:
            if not g: air += 1
            if not g and air > delay and c.hasFlipped == 0:
                rate = r - pr if k > 0 else 0
                side = 1 if rate > 0 else -1  # sens du roulis, comme le bot à plat
                A = math.radians(ang); dash_t = k
                kk = ctl(throttle=thr, pitch=-math.cos(A), yaw=side*math.sin(A), jump=1, handbrake=1 if hb_ticks else 0)
            else:
                kk = row_ctl(rows[min(t0 + k, len(rows) - 1)]); kk.jump = 0; kk.yaw = 0
        else:
            s = k - dash_t
            if s == 3: vafter = v
            zmax = max(zmax, c.pos.z)
            if g: streak += 1; best_streak = max(best_streak, streak)
            else: streak = 0
            if best_streak >= 2: break
            pitch = 1.0 if s <= cancel_ticks else max(-1, min(1, (ptgt - p) / 2.0))
            st = {"0": 0.0, "dash": side, "contre": -side}[steer_mode] if s <= 8 else 0.0
            kk = ctl(throttle=thr, steer=st, pitch=pitch, handbrake=1 if s <= hb_ticks else 0)
        pr = r
        sim.step(kk)
    sim.close()
    ok = best_streak >= 2 and zmax < 33
    return ok, round(zmax, 1), round(vafter or 0), dash_t
if __name__ == "__main__":
    path, t0 = sys.argv[1], int(sys.argv[2]); rows = load(path)
    res = []
    for delay, ang, ct, pt, sm, thr, hb in itertools.product((0, 1, 2, 4), (45, 55, 65, 90), (1, 3, 6, 12), (-12, -8, -4), ("0", "dash", "contre"), (1.0, 0.0), (0, 4)):
        ok, zm, va, dt = trial(rows, t0, delay, ang, ct, pt, sm, thr, hb)
        res.append((ok, va, ang, delay, ct, pt, sm, thr, hb, zm))
    good = [x for x in res if x[0]]
    print(f"{len(good)} réussites sur {len(res)}")
    from collections import Counter
    print("réussites par angle :", dict(Counter(x[2] for x in good)))
    print("réussites par délai :", dict(Counter(x[3] for x in good)))
    for x in sorted(good, key=lambda x: (-(x[2] <= 55), -x[1]))[:15]: print(x)

def breakdown(path, t0, angs=(45, 55)):
    rows = load(path); out = []
    for delay, ang, ct, pt, sm, thr, hb in itertools.product((0, 1, 2, 3, 4, 5, 6), angs, (1, 3, 6), (-12, -8), ("0", "dash", "contre"), (1.0,), (0, 4)):
        ok, zm, va, dt = trial(rows, t0, delay, ang, ct, pt, sm, thr, hb); out.append((ok, delay, ang, ct, pt, sm, hb, va))
    return out
