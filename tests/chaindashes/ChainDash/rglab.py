# Labo RocketGPU en Python (ctypes) : pose une voiture dans un état précis, envoie des entrées tick
# par tick et lit TOUT l'état (isOnGround, hasFlipped, isFlipping…), y compris ce que le paquet
# RLBot ne donne pas. Sert à comprendre la mécanique avant de la coder dans ChainDashController.
# Ne sert PAS au contrôleur (qui ne doit lire que ce que RLBot donne).
#
#   python -I tests/chaindashes/ChainDash/rglab.py            -> petite démo (dodge bas, penché)
#   from rglab import Sim, ctl, angles      -> dans un script d'expérience
#
# Il faut native/RocketGPUC/build/Release/RocketGPUC.dll (native/build-native.ps1 -SkipCuda).
import ctypes as C, math, os
ROOT = os.path.abspath(os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "..", ".."))  # racine du dépôt (native/)
class V(C.Structure): _fields_=[("x",C.c_float),("y",C.c_float),("z",C.c_float)]
class Car(C.Structure):
    _fields_=[("pos",V),("vel",V),("ang",V),("fwd",V),("right",V),("up",V),
      ("isOnGround",C.c_int32),("hasJumped",C.c_int32),("hasDoubleJumped",C.c_int32),("hasFlipped",C.c_int32),
      ("isJumping",C.c_int32),("isFlipping",C.c_int32),("jumpTime",C.c_float),("flipTime",C.c_float),("airTimeSinceJump",C.c_float),
      ("flipRelTorque",V),("boost",C.c_float),("isBoosting",C.c_int32),("boostingTime",C.c_float),("timeSinceBoosted",C.c_float),
      ("supersonicTime",C.c_float),("handbrakeVal",C.c_float),("isDemoed",C.c_int32),("demoRespawnTimer",C.c_float),
      ("ballHitValid",C.c_int32),("ballHitTick",C.c_uint64)]
class Ctl(C.Structure): _fields_=[("throttle",C.c_float),("steer",C.c_float),("pitch",C.c_float),("yaw",C.c_float),("roll",C.c_float),("jump",C.c_int32),("boost",C.c_int32),("handbrake",C.c_int32)]
class Ball(C.Structure): _fields_=[("pos",V),("vel",V),("ang",V)]
L = C.CDLL(os.path.join(ROOT, r"native\RocketGPUC\build\Release\RocketGPUC.dll"))
L.rsc_init.argtypes=[C.c_char_p]; L.rsc_arena_create.restype=C.c_void_p; L.rsc_arena_create.argtypes=[C.c_float]
L.rsc_arena_destroy.argtypes=[C.c_void_p]; L.rsc_arena_step.argtypes=[C.c_void_p,C.c_int32]
L.rsc_arena_add_car.argtypes=[C.c_void_p,C.c_int32]; L.rsc_arena_add_car.restype=C.c_uint32
for f in ("rsc_car_set_state","rsc_car_get_state"): getattr(L,f).argtypes=[C.c_void_p,C.c_uint32,C.POINTER(Car)]
L.rsc_car_set_controls.argtypes=[C.c_void_p,C.c_uint32,C.POINTER(Ctl)]
L.rsc_ball_set_state.argtypes=[C.c_void_p,C.POINTER(Ball)]
assert L.rsc_init(os.path.join(ROOT,"native","collision_meshes").encode())==0

def mat(p,y,r):  # Mat3x3 RedUtils (pitch,yaw,roll) -> fwd,right,up
    cp,sp,cy,sy,cr,sr=math.cos(p),math.sin(p),math.cos(y),math.sin(y),math.cos(r),math.sin(r)
    return ((cp*cy,cp*sy,sp),(cy*sp*sr-cr*sy,sy*sp*sr+cr*cy,-cp*sr),(-cr*cy*sp-sr*sy,-cr*sy*sp+sr*cy,cp*cr))
def angles(s):
    pitch=math.degrees(math.asin(max(-1,min(1,s.fwd.z)))); roll=math.degrees(math.atan2(-s.right.z,s.up.z)); return pitch,roll

class Sim:
    def __init__(s):
        s.a=L.rsc_arena_create(120.0); s.id=L.rsc_arena_add_car(s.a,0)
        b=Ball(); b.pos=V(3000,4000,93.15); L.rsc_ball_set_state(s.a,C.byref(b))
    def set(s,z=17.01,speed=1000,vz=0,pitch=0,roll=0,ground=1,jumped=0,boost=0):
        c=Car(); f,r,u=mat(math.radians(pitch),0,math.radians(roll))
        c.pos=V(0,-2000,z); c.vel=V(speed,0,vz) if False else V(0,0,0)
        # direction = +x (yaw 0)
        c.vel=V(speed,0,vz); c.fwd=V(*f); c.right=V(*r); c.up=V(*u)
        c.isOnGround=ground; c.hasJumped=jumped; c.boost=boost; c.timeSinceBoosted=1
        L.rsc_car_set_state(s.a,s.id,C.byref(c))
    def get(s):
        c=Car(); L.rsc_car_get_state(s.a,s.id,C.byref(c)); return c
    def step(s,ctl):
        L.rsc_car_set_controls(s.a,s.id,C.byref(ctl)); L.rsc_arena_step(s.a,1)
    def close(s): L.rsc_arena_destroy(s.a)
def ctl(**k):
    c=Ctl(); [setattr(c,a,b) for a,b in k.items()]; return c

if __name__ == "__main__":
    # Démo : voiture qui retombe à 1200 uu/s, penchée de 20°, dodge avant au tick 1.
    s = Sim(); s.set(z=35, speed=1200, vz=-100, pitch=0, roll=20, ground=0)
    for t in range(30):
        c = s.get(); p, r = angles(c)
        print("t=%2d z=%5.1f vz=%6.0f v=%5.0f pitch=%6.1f roll=%6.1f sol=%d flipUsed=%d flipping=%d"
              % (t, c.pos.z, c.vel.z, math.hypot(c.vel.x, c.vel.y), p, r, c.isOnGround, c.hasFlipped, c.isFlipping))
        s.step(ctl(throttle=1, jump=1 if t == 1 else 0, pitch=-1 if t >= 1 else 0))
    s.close()
