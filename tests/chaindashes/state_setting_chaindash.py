"""
Departs LANCES du chaindash, ecrits A LA MAIN (remplace scenarios_moving.json pour GoToBot).

Ce script fait lui-meme le state setting, comme les autres state_setting_tests_*.py. GoToBot ne
place plus rien : il lit seulement la cible que ce script lui annonce, roule vers elle TELLE
QU'ELLE EST ECRITE ici (aucune attente, aucun recalage), et chronometre l'arrivee.

Workflow :
    1. dotnet build tests/chaindashes/GoToBot/GoToBot.csproj
    2. Match RLBot a UNE voiture (GoToBot/GoToBot.cfg), "Enable State Setting" coche.
       La voiture de GoToBot est alors l'index 0 (CAR_INDEX ci-dessous).
    3. VS Code : lancer "GoToBot : ChainDash (manuel)" (GoToBot.exe 36970 --chaindash --manual).
    4. python tests/chaindashes/state_setting_chaindash.py, puis choisir les departs un par un.
       Laisser chaque course FINIR (ligne [GOTO] dans la console de GoToBot) avant la suivante.

Sortie cote GoToBot :
    [GOTO] L3 (course 1) dist=2000 v0=1500 angle=+0deg | temps=1.023s | lat=+12 latMax=30 ... dashes=4
  (le nom cote GoToBot = premier mot du libelle, ici "L3")
  temps   -> du state setting au franchissement du plan d'arrivee (perpendiculaire a
             depart -> cible, passant par la cible) ;
  lat     -> ecart lateral au franchissement (uu) ; latMax -> pire ecart pendant la course ;
  dashes  -> dodges du chaindash.
Le CSV et les traces tick par tick vont dans tests/chaindashes/ChainDash/results/ (goto_chaindash_manuel_*.csv).

Communication : avant chaque state setting, ce script ecrit ChainDash/manual_target.json
(nom, pose de depart, cible). GoToBot surveille ce fichier. Aucun autre script ne l'ecrit.

Conventions (RLBot) :
  - uu, uu/s, radians ; rotation = (pitch, yaw, roll) ;
  - yaw 0 = nez vers +x, yaw +pi/2 = nez vers +y ;
  - angle de cible en DEGRES par rapport au nez : + = a droite, - = a gauche.
"""

import json
import math
import os
import time

from rlbot.setup_manager import SetupManager
from rlbot.utils.game_state_util import (
    GameState,
    BallState,
    CarState,
    Physics,
    Vector3,
    Rotator,
)

CAR_INDEX = 0          # match a une seule voiture : GoToBot
ONGROUNDHEIGHT = 17.01
BALLGROUND = 93.15

# Depart par defaut : cote bleu, nez vers +y -> jusqu'a ~6000 uu de terrain degage devant.
START = (0.0, -3000.0)
YAW_UP = math.pi / 2   # nez vers +y

# Balle garee dans un coin, loin des trajectoires.
BALL_PARK = (3500.0, 4500.0)

HERE = os.path.dirname(os.path.abspath(__file__))
TARGET_FILE = os.path.join(HERE, "ChainDash", "manual_target.json")


class Depart:
    """Un depart : pose de la voiture + cible. Construit par lance() ou pose()."""

    def __init__(self, location, rotation, velocity, angular_velocity, target, boost):
        self.location = tuple(location)
        self.rotation = tuple(rotation)          # (pitch, yaw, roll)
        self.velocity = tuple(velocity)
        self.angular_velocity = tuple(angular_velocity)
        self.target = tuple(target)
        self.boost = boost

    def game_state(self):
        return GameState(
            ball=BallState(physics=Physics(
                location=Vector3(BALL_PARK[0], BALL_PARK[1], BALLGROUND),
                velocity=Vector3(0, 0, 0),
                angular_velocity=Vector3(0, 0, 0),
            )),
            cars={
                CAR_INDEX: CarState(
                    physics=Physics(
                        location=Vector3(*self.location),
                        rotation=Rotator(*self.rotation),
                        velocity=Vector3(*self.velocity),
                        angular_velocity=Vector3(*self.angular_velocity),
                    ),
                    boost_amount=self.boost,
                    jumped=False,
                    double_jumped=False,
                ),
            },
        )


def lance(v0, angle=0, dist=2000, boost=100, start=START, yaw=YAW_UP, drift=0,
          z=ONGROUNDHEIGHT, vz=0, pitch=0, roll=0, angular_velocity=(0, 0, 0)):
    """Depart lance.

    v0    : vitesse au sol (uu/s), dans l'axe du nez (+ drift degres si glissade).
    angle : cible a `angle` degres du nez (+ = droite, - = gauche), a `dist` uu du depart.
    z, vz, pitch, roll, angular_velocity : pour un atterrissage ou un rebond (pitch/roll en DEGRES).
    """
    heading = yaw + math.radians(drift)
    to_target = yaw + math.radians(angle)
    sx, sy = start
    return Depart(
        location=(sx, sy, z),
        rotation=(math.radians(pitch), yaw, math.radians(roll)),
        velocity=(math.cos(heading) * v0, math.sin(heading) * v0, vz),
        angular_velocity=angular_velocity,
        target=(sx + math.cos(to_target) * dist, sy + math.sin(to_target) * dist, ONGROUNDHEIGHT),
        boost=boost,
    )


def pose(location, rotation, velocity, angular_velocity, target, boost=100):
    """Pose EXACTE (par ex. copiee d'un depart de scenarios_moving.json ou d'une trace).

    location/velocity/angular_velocity/target : (x, y, z). rotation : (pitch, yaw, roll) en radians.
    """
    return Depart(location, rotation, velocity, angular_velocity, target, boost)


TEST_STATES = [
    # ===== LIGNE DROITE, SELON v0 =====
    # Cible exactement dans l'axe du nez, voiture posee a plat : le cas le plus simple.
    ("L0  arret, cible droite",       lance(0)),
    ("L1  v0=500, cible droite",      lance(500)),
    ("L2  v0=1000, cible droite",     lance(1000)),
    ("L3  v0=1500, cible droite",     lance(1500)),
    ("L4  v0=2000, cible droite",     lance(2000)),
    ("L5  v0=2200, cible droite",     lance(2200)),

    # ===== CIBLE DE BIAIS =====
    ("A0  v0=1500, cible +10 deg",    lance(1500, angle=10)),
    ("A1  v0=1500, cible -10 deg",    lance(1500, angle=-10)),
    ("A2  v0=1500, cible +20 deg",    lance(1500, angle=20)),
    ("A3  v0=1500, cible -20 deg",    lance(1500, angle=-20)),
    ("A4  v0=1500, cible +40 deg",    lance(1500, angle=40)),

    # ===== DISTANCE =====
    ("D0  v0=1500, 1000 uu",          lance(1500, dist=1000)),
    ("D1  v0=1500, 3000 uu",          lance(1500, dist=3000)),
    ("D2  v0=1500, 5000 uu",          lance(1500, dist=5000)),

    # ===== SANS BOOST =====
    ("B0  v0=1500, boost 0",          lance(1500, boost=0)),

    # ===== ATTERRISSAGE / REBOND =====
    ("R0  atterrissage z=40 vz=-300", lance(1500, z=40, vz=-300)),
    ("R1  rebond z=20 vz=+50",        lance(1500, z=20, vz=50)),

    # ===== POSE EXACTE (exemple : lance-02-sol de scenarios_moving.json) =====
    ("P0  lance-02-sol",
     pose(location=(1223.85, 619.39, 17.01), rotation=(0.0, -1.00283, 0.0),
          velocity=(802.56, -1193.4, 0.0), angular_velocity=(0.0, 0.0, 0.0),
          target=(1748.84, -1222.14, 17.01), boost=87.6)),
]


def announce(name, depart):
    """Ecrit la cible pour GoToBot (ecriture atomique : GoToBot ne lit jamais un fichier a moitie)."""
    data = {
        "seq": time.time_ns(),
        "name": name.split()[0],
        "location": depart.location,
        "rotation": depart.rotation,
        "velocity": depart.velocity,
        "boost": depart.boost,
        "target": depart.target,
    }
    tmp = TARGET_FILE + ".tmp"
    with open(tmp, "w", encoding="utf-8") as f:
        json.dump(data, f)
    os.replace(tmp, TARGET_FILE)


def main():
    sm = SetupManager()
    sm.connect_to_game()

    print(f"Connecte. {len(TEST_STATES)} departs. GoToBot doit tourner avec --manual.")
    print("Laisse chaque course FINIR (ligne [GOTO] cote GoToBot) avant de lancer la suivante.\n")

    last = None
    while True:
        for index, (name, _) in enumerate(TEST_STATES):
            print(f"  [{index:2}] {name}")
        choice = input("\nNumero du depart (r = rejouer le dernier, Entree pour quitter) : ").strip().lower()
        if choice == "":
            break
        if choice == "r":
            if last is None:
                print("Aucun depart joue.\n")
                continue
            name, depart = last
        else:
            try:
                name, depart = TEST_STATES[int(choice)]
            except (ValueError, IndexError):
                print("Choix invalide.\n")
                continue
        announce(name, depart)
        sm.game_interface.set_game_state(depart.game_state())
        last = (name, depart)
        print(f"-> {name}  cible {tuple(round(c) for c in depart.target)}\n")


if __name__ == "__main__":
    main()
