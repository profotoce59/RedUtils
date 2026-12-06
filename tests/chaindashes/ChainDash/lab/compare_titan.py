# Titan (replay 2875, 30 Hz) contre la trace du banc, alignés sur le dodge d'entrée, avec hauteur des roues.
import sys, os, json, math, csv
ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))  # tests/chaindashes
sys.path.insert(0, os.path.join(ROOT, "ChainDash")); sys.path.insert(0, os.path.join(ROOT, "ChainDash", "lab"))
import extract_scenarios as E
from titan_replay_base import FR
from titan_replay_isdodge import isdodge
WHEELS = {"AvG": (51.0, -27.0), "AvD": (51.0, 27.0), "ArG": (-34.0, -29.0), "ArD": (-34.0, 29.0)}
def heights(z, p, r):
    cp, sp, cr, sr = math.cos(p), math.sin(p), math.cos(r), math.sin(r)
    Fz, Rz, Uz = sp, -cp*sr, cp*cr
    return [z + Fz*ox + Rz*oy + Uz*(-17.01) for ox, oy in WHEELS.values()]
def fmt_h(h): return " ".join("%5.1f" % x for x in h)
# Titan
f0 = 2875
td = [k for k in range(f0, f0+60) if isdodge(FR[k], FR[k-1])]
fe = td[0]
titan = []
for k in range(fe-3, fe+30):
    D = FR[k]; rb = D["rigid_body"]; p, y, r = E.quat_to_rotator(rb["rotation"]); v = rb["linear_velocity"]
    titan.append(((k-fe)/30, rb["location"]["z"], v["z"], math.hypot(v["x"], v["y"]), math.degrees(p), math.degrees(r),
                  heights(rb["location"]["z"], p, r), ("D%+d" % (1 if D["input"]["dodge_torque"][0] < 0 else -1)) if k in td else "", int(D.get("powerslide_active") or 0)))
# Bot
rows = list(csv.DictReader(open(sys.argv[1])))
ie = next(i for i, x in enumerate(rows) if x["in_jump"] == "1" and float(x["z"]) > 40)
bot = []
for i in range(ie-12, min(len(rows), ie+124), 4):
    # dodge pendant ces 4 ticks ?
    dd = ""
    for j in range(max(0, i-3), i+1):
        x = rows[j]
        if x["in_jump"] == "1" and x["grounded"] == "0": dd = "D%+d" % (1 if float(x["in_yaw"]) > 0 else -1)
    x = rows[i]; p = math.radians(float(x["pitch_deg"])); r = math.radians(float(x["roll_deg"]))
    bot.append(((i-ie)/120, float(x["z"]), float(x["vz"]), float(x["speed"]), float(x["pitch_deg"]), float(x["roll_deg"]),
                heights(float(x["z"]), p, r), dd, x["grounded"], x["has_flipped"]))
print(f"{'t':>5} | TITAN  z    vz    v   nez  roulis | AvG   AvD   ArG   ArD  |dodge P|| BOT    z    vz    v   nez  roulis | AvG   AvD   ArG   ArD  |dodge g f")
for a, b in zip(titan, bot):
    print(f"{a[0]:5.2f} | {a[1]:5.1f} {a[2]:5.0f} {a[3]:4.0f} {a[4]:5.1f} {a[5]:6.1f} | {fmt_h(a[6])} |{a[7]:>4} {a[8]}|| "
          f"{b[1]:5.1f} {b[2]:5.0f} {b[3]:4.0f} {b[4]:5.1f} {b[5]:6.1f} | {fmt_h(b[6])} |{b[7]:>4} {b[8]} {b[9]}")
