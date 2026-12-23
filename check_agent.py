"""Exercise the running Pageant endpoint. Pass --sign to request two local signatures."""
import base64
import ctypes
import hashlib
import mmap
import os
import secrets
import struct
import sys
import uuid
from ctypes import wintypes



def number(size):
    return struct.pack(">I", size)

def field(value):
    return number(len(value)) + value

def take(data):
    size, = struct.unpack(">I", data[:4])
    assert size <= len(data) - 4
    return data[4:4+size], data[4+size:]

class CopyData(ctypes.Structure):
    _fields_ = [("tag", ctypes.c_size_t), ("size", wintypes.DWORD), ("data", ctypes.c_void_p)]

user = ctypes.WinDLL("user32")
user.FindWindowW.argtypes = [wintypes.LPCWSTR, wintypes.LPCWSTR]
user.FindWindowW.restype = wintypes.HWND
user.SendMessageW.argtypes = [wintypes.HWND, wintypes.UINT, wintypes.WPARAM, ctypes.POINTER(CopyData)]
user.SendMessageW.restype = ctypes.c_ssize_t
window = user.FindWindowW("Pageant", "Pageant")
if not window:
    sys.exit("No Pageant window on this desktop.")

def request(payload):
    name = "PageantRequest" + uuid.uuid4().hex
    cname = ctypes.create_string_buffer(name.encode("ascii"))
    msg = CopyData(0x804e50ba, len(cname), ctypes.addressof(cname))
    with mmap.mmap(-1, 8192, tagname=name) as shared:
        shared.write(field(payload))
        if not user.SendMessageW(window, 0x4a, 0, ctypes.byref(msg)):
            raise RuntimeError("Pageant rejected the mapping.")
        shared.seek(0)
        size, = struct.unpack(">I", shared.read(4))
        assert size <= 8188
        return shared.read(size)

reply = request(bytes([11]))
assert reply[0] == 12, reply
num, = struct.unpack(">I", reply[1:5])
data = reply[5:]
keys = []
for _ in range(num):
    blob, data = take(data)
    name, data = take(data)
    print(name.decode(), "SHA256:" + base64.b64encode(hashlib.sha256(blob).digest()).decode().rstrip("="), flush=True)
    keys.append(blob)
assert not data
assert request(bytes([255])) == bytes([5])
if "--sign" in sys.argv:
    from cryptography.hazmat.primitives.asymmetric.ed25519 import Ed25519PublicKey
    if len(keys) != 1:
        sys.exit("Test expects one distinct Ed25519 key.")
    blob, = keys
    alg, parts = take(blob)
    pub, trailing = take(parts)
    assert alg == b"ssh-ed25519" and not trailing
    for index in range(2):
        challenge = b"YubiPivAgent local self-test " + secrets.token_bytes(32)
        reply = request(bytes([13]) + field(blob) + field(challenge) + number(0))
        assert reply[0] == 14, "Agent declined signature"
        wrapped, trailing = take(reply[1:])
        sigalg, parts = take(wrapped)
        sig, extra = take(parts)
        assert not trailing and not extra and sigalg == alg
        Ed25519PublicKey.from_public_bytes(pub).verify(sig, challenge)
        print("Verified hardware signature", index+1, flush=True)
