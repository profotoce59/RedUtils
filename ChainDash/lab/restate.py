# Pose dans RocketGPU l'état d'une trace du banc à un tick donné, puis rejoue des entrées.
import sys, csv, math, ctypes as C
sys.path.insert(0, r"c:/Users/Romain/Documents/Codes/RLBot/hardcodBot/RedUtils/ChainDash")
from rglab import Sim, ctl, angles, V, Car, L
def norm(v):
    n = math.sqrt(sum(x*x for x in v)); return [x/n for x in v]
def load(path): return list(csv.DictReader(open(path)))
def set_from_row(sim, x, flipped=0, jumped=0):
    c = Car()
    f = norm([float(x["fx"]), float(x["fy"]), float(x["fz"])]); u = norm([float(x["ux"]), float(x["uy"]), float(x["uz"])])
    r = [u[1]*f[2]-u[2]*f[1], u[2]*f[0]-u[0]*f[2], u[0]*f[1]-u[1]*f[0]]  # right = up × forward (repère RL main gauche)
    rr = [float(x["rx"]), float(x["ry"]), float(x["rz"])]
    if sum(a*b for a, b in zip(r, rr)) < 0: r = [-a for a in r]
    u = [f[1]*r[2]-f[2]*r[1], f[2]*r[0]-f[0]*r[2], f[0]*r[1]-f[1]*r[0]]
    if sum(a*b for a, b in zip(u, [float(x["ux"]), float(x["uy"]), float(x["uz"])])) < 0: u = [-a for a in u]
    c.pos = V(float(x["x"]), float(x["y"]), float(x["z"])); c.vel = V(float(x["vx"]), float(x["vy"]), float(x["vz"]))
    c.ang = V(float(x["wx"]), float(x["wy"]), float(x["wz"])); c.fwd = V(*f); c.right = V(*r); c.up = V(*u)
    c.isOnGround = int(x["grounded"]); c.hasJumped = jumped; c.hasFlipped = int(x["has_flipped"]); c.boost = 0; c.timeSinceBoosted = 1
    L.rsc_car_set_state(sim.a, sim.id, C.byref(c))
def row_ctl(x):
    return ctl(throttle=float(x["in_throttle"]), steer=float(x["in_steer"]), pitch=float(x["in_pitch"]), yaw=float(x["in_yaw"]),
               roll=float(x["in_roll"]), jump=int(x["in_jump"]), boost=int(x["in_boost"]), handbrake=int(x["in_hb"]))
if __name__ == "__main__":
    rows = load(sys.argv[1]); t0 = int(sys.argv[2])
    sim = Sim(); set_from_row(sim, rows[t0])
    for k in range(t0, t0 + 18):
        c = sim.get(); p, r = angles(c); x = rows[k]
        print(f"{k} sim z={c.pos.z:5.1f} vz={c.vel.z:5.0f} v={math.hypot(c.vel.x,c.vel.y):5.0f} p={p:6.1f} r={r:6.1f} g={c.isOnGround} f={c.hasFlipped} | banc z={float(x['z']):5.1f} vz={float(x['vz']):5.0f} v={float(x['speed']):5.0f} p={float(x['pitch_deg']):6.1f} r={float(x['roll_deg']):6.1f} g={x['grounded']} f={x['has_flipped']}")
        sim.step(row_ctl(x))
