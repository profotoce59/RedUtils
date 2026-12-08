"""Serveur d'inference Necto pour le banc Duel (Duel/Necto.cs).

Le banc construit lui-meme l'observation de Necto (portage de necto_obs.py) et n'appelle ce
processus que pour le reseau : il lui envoie des lots d'observations sur stdin, recoit les actions
sur stdout. Le calcul de l'action reprend agent.py (beta = 1 : meilleure action, deterministe).

Protocole binaire, petit-boutiste :
  au demarrage   -> b"NECT"
  requete        <- int32 B, int32 L, puis B x (32 + L*24 + L) float32 : q, kv, mask
  reponse        -> B x 8 float32 : throttle, steer, pitch, yaw, roll, jump, boost, handbrake
  B = 0          <- fin

Chaque observation passe seule dans le reseau (lot de 1, comme dans RLBot) : en lot, les sorties
different de ~1e-5, ce qui suffit a changer un argmax sur une egalite.

Usage : python -I necto_server.py <chemin de necto-model.pt>
"""
import struct
import sys

import numpy as np
import torch


def main():
    model_path = sys.argv[1]
    with open(model_path, "rb") as f:
        actor = torch.jit.load(f)
    torch.set_num_threads(1)

    stdin = sys.stdin.buffer
    stdout = sys.stdout.buffer

    def read_exact(n):
        buf = bytearray()
        while len(buf) < n:
            chunk = stdin.read(n - len(buf))
            if not chunk:
                raise EOFError
            buf += chunk
        return bytes(buf)

    stdout.write(b"NECT")
    stdout.flush()

    while True:
        try:
            b, l = struct.unpack("<ii", read_exact(8))
        except EOFError:
            return
        if b <= 0:
            return
        per = 32 + l * 24 + l
        data = np.frombuffer(read_exact(b * per * 4), dtype="<f4").reshape(b, per)
        out = np.zeros((b, 8), dtype="<f4")
        with torch.no_grad():
            for i in range(b):
                row = data[i]
                q = torch.from_numpy(row[:32].reshape(1, 1, 32).copy())
                kv = torch.from_numpy(row[32:32 + l * 24].reshape(1, l, 24).copy())
                mask = torch.from_numpy(row[32 + l * 24:].reshape(1, l).copy())
                heads, _ = actor((q, kv, mask))
                # agent.py, beta == 1 : tetes completees a -inf, argmax par tete.
                max_shape = max(h.shape[-1] for h in heads)
                logits = torch.stack([
                    h if h.shape[-1] == max_shape
                    else torch.nn.functional.pad(h, pad=(0, max_shape - h.shape[-1]), value=float("-inf"))
                    for h in heads
                ]).swapdims(0, 1).squeeze()
                a = torch.argmax(logits, dim=-1).numpy().reshape(5).astype(np.int64)
                a[0] -= 1
                a[1] -= 1
                out[i, 0] = a[0]                 # throttle
                out[i, 1] = a[1]                 # steer
                out[i, 2] = a[0]                 # pitch
                out[i, 3] = a[1] * (1 - a[4])    # yaw
                out[i, 4] = a[1] * a[4]          # roll
                out[i, 5] = a[2]                 # jump
                out[i, 6] = a[3]                 # boost
                out[i, 7] = a[4]                 # handbrake
        stdout.write(out.tobytes())
        stdout.flush()


if __name__ == "__main__":
    main()
