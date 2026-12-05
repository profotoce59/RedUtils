import sys, math, itertools, os
sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), ".."))
from rglab import Sim, ctl, angles

def run(V, J, R, PN, D, A, C, n=180, verbose=False):
    sim = Sim(); sim.set(speed=V)
    for _ in range(8):
        sim.step(ctl(throttle=1.0))
    side = -1
    nd = 0; touched = False; sinceLift = 0; sinceDodge = 999; last = side; valid = 0; ever = False; zmax = 0
    t_end = n; v_at = None; firstFlipped = False
    for t in range(n):
        c = sim.get(); p, r = angles(c); g = c.isOnGround
        F = (c.fwd.x, c.fwd.y, c.fwd.z)
        rate = -math.degrees(c.ang.x*F[0] + c.ang.y*F[1] + c.ang.z*F[2])
        vv = math.hypot(c.vel.x, c.vel.y)
        if t == 120: v_at = vv
        zmax = max(zmax, c.pos.z)
        if nd >= 1:
            if g: touched = True; sinceLift = 0; ever = True
            else: sinceLift += 1
            if ever and (c.pos.z > 45 or abs(r) > 70):
                t_end = t; break
            if g and sinceLift == 0 and touched and nd >= 1 and False: pass
        sinceDodge += 1
        if nd == 0:
            # relance : saut J ticks, entrées pendant l'attente, dodge au tick D
            if t < J:
                k = ctl(throttle=1.0, jump=1, roll=R*(-side), pitch=PN)
            elif t < D:
                k = ctl(throttle=1.0, roll=R*(-side), pitch=PN)
            else:
                Ar = math.radians(A)
                k = ctl(throttle=1.0, jump=1, pitch=-math.cos(Ar), yaw=side*math.sin(Ar))
                nd = 1; sinceDodge = 0; touched = False; last = side
            sim.step(k); continue
        want = touched and not g
        if want:
            if abs(r) >= 8: s2 = -1 if r > 0 else 1
            elif abs(rate) >= 60: s2 = 1 if rate > 0 else -1
            else: s2 = -last
            Ar = math.radians(65 if vv >= 1500 else 45)
            if not c.hasFlipped: valid += 1
            k = ctl(throttle=1.0, jump=1, pitch=-math.cos(Ar), yaw=s2*math.sin(Ar))
            nd += 1; last = s2; touched = False; sinceDodge = 0
        else:
            if (C == "entry" and nd == 1 and not ever) or sinceDodge <= 2: pitch = 1.0 if C != "entry" or nd > 1 else 0.8
            else: pitch = max(-1.0, min(1.0, (-8 - p) / 2.0))
            k = ctl(throttle=1.0, pitch=pitch)
        if verbose:
            print("t=%3d z=%5.1f vz=%5.0f v=%5.0f p=%6.1f r=%6.1f g=%d f=%d nd=%d" % (t, c.pos.z, c.vel.z, vv, p, r, g, c.hasFlipped, nd))
        sim.step(k)
    c = sim.get(); v = math.hypot(c.vel.x, c.vel.y); sim.close()
    return valid, t_end, round(zmax), round(v_at or v)

if __name__ == "__main__":
    for V in (1000, 1300, 1600):
        res = []
        for J, R, PN, D, A, C in itertools.product((1, 2), (0, 0.5, 1), (0, -0.5, 0.5), range(2, 17, 2), (45, 60, 90), ("entry", "chain")):
            if D <= J: continue
            out = run(V, J, R, PN, D, A, C)
            res.append((out[0], out[3], out[1], out[2], J, R, PN, D, A, C))
        res.sort(key=lambda x: (-x[0], -x[1]))
        print("=== V", V, "combos", len(res))
        for x in res[:8]: print(x)
