# SmoothVNC test stub - Copyright (c) 2026 Pradyumna DP. MIT License.
# Minimal fake macOS Screen Sharing server: tests ARD (security type 30) auth.
import socket, struct, hashlib, secrets, sys
from cryptography.hazmat.primitives.ciphers import Cipher, algorithms, modes
P = int("FFFFFFFFFFFFFFFFC90FDAA22168C234C4C6628B80DC1CD129024E088A67CC74020BBEA63B139B22514A08798E3404DDEF9519B3CD3A431B302B0A6DF25F14374FE1356D6D51C245E485B576625E7EC6F44C42E9A637ED6B0BFF5CB6F406B7EDEE386BFB5A899FA5AE9F24117C4B1FE649286651ECE65381FFFFFFFFFFFFFFFF", 16)
KL = 128
s = socket.socket(); s.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
s.bind(("127.0.0.1", 5960)); s.listen(1)
print("listening", flush=True)
c, _ = s.accept()
def rx(n):
    b = b""
    while len(b) < n:
        d = c.recv(n - len(b)); assert d, "closed"; b += d
    return b
c.sendall(b"RFB 003.889\n"); print("client version", rx(12))
c.sendall(bytes([2, 30, 2])); print("chosen", rx(1)[0])
priv = secrets.randbelow(P); pub = pow(2, priv, P)
c.sendall(struct.pack(">HH", 2, KL) + P.to_bytes(KL, "big") + pub.to_bytes(KL, "big"))
ct = rx(128); cpub = int.from_bytes(rx(KL), "big")
key = hashlib.md5(pow(cpub, priv, P).to_bytes(KL, "big")).digest()
d = Cipher(algorithms.AES(key), modes.ECB()).decryptor(); pt = d.update(ct) + d.finalize()
user = pt[:64].split(b"\0")[0].decode(); pw = pt[64:].split(b"\0")[0].decode()
print("got", user, pw)
ok = (user, pw) == ("m1", "p@ss wörd")
c.sendall(struct.pack(">I", 0 if ok else 1))
if not ok:
    c.sendall(struct.pack(">I", 14) + b"bad user/pass!"); sys.exit(1)
rx(1)
c.sendall(struct.pack(">HH", 4, 2) + bytes(16) + struct.pack(">I", 3) + b"Mac")
rx(20)  # SetPixelFormat
hdr = rx(4); rx(struct.unpack(">H", hdr[2:])[0] * 4)  # SetEncodings
rx(10)
c.sendall(struct.pack(">BxH", 0, 1) + struct.pack(">HHHHi", 0, 0, 4, 2, 0) + bytes([0, 0, 255, 0] * 8))
c.sendall(struct.pack(">BxxxI", 3, 5) + b"mac!!")
import time; time.sleep(2)
