"""Offline checks. No connection to a reader."""
import runpy
from itertools import product
from pathlib import Path
from unittest.mock import Mock
from types import SimpleNamespace
from cryptography.hazmat.primitives.asymmetric import ed25519, ec

api = runpy.run_path(str(Path(__file__).with_name("PivAdmin.py")))
change = api["change"]
scope = change.__globals__
scope["get_pivman_data"] = lambda s: SimpleNamespace(has_stored_key=False,has_derived_key=False)
for algo, slot_id in product(("ED25519","ECCP256"),("9A","9C","9D","9E")):
    s = Mock(version=(5,7,0))
    s.get_management_key_metadata.return_value = SimpleNamespace(default_value=True,key_type=SimpleNamespace(key_len=24))
    slot = dict(stamp="same",cert=False,algo="")
    scope["inspect_slot"] = lambda *_: slot
    request = dict(op="create",factory=True,slot=slot_id,stamp="same",cn="Test SSH",algo=algo,pin="ONCE",touch="NEVER")
    private = ed25519.Ed25519PrivateKey.generate() if algo=="ED25519" else ec.generate_private_key(ec.SECP256R1())
    s.generate_key.return_value = private.public_key()
    s.sign.side_effect = lambda _,k,data,h,p: private.sign(data) if h is None else private.sign(data,ec.ECDSA(h))
    s.get_certificate.side_effect = lambda _: s.put_certificate.call_args.args[1]
    def apply():
        return change(s,request,'0'*6,'','')
    slot["cert"] = True
    assert apply()=="changed"
    slot.update(cert=False,algo=algo)
    assert apply()=="changed"
    s.generate_key.assert_not_called()
    slot.update(algo="")
    assert apply()=="ok"
    s.put_certificate.side_effect=RuntimeError()
    assert apply()=="partial"
    slot.update(algo=algo,cert=True)
    request.update(op="delete",stamp="other")
    assert apply()=="changed"
    s.delete_key.assert_not_called()
    request.update(stamp="same")
    assert apply()=="ok"
    s.delete_key.assert_called_once_with(api["SLOT"](int(slot_id,16)))
    s.delete_certificate.assert_called_once()
# Exercise the official pivman metadata helper against an in-memory object store.
from yubikit.core.smartcard import ApduError
from ykman.piv import get_pivman_data, get_pivman_protected_data, pivman_set_mgm_key
scope["get_pivman_data"] = get_pivman_data

class FakeCard:
    version = (5,7,0)
    def __init__(self):
        self.objects = {}
        self.kind = api["MANAGEMENT_KEY_TYPE"].AES192
        self.key = api["DEFAULT_MANAGEMENT_KEY"]
        self.writes = self.checks = 0

    def get_object(self, obj):
        if obj not in self.objects:
            raise ApduError(b"",0x6a82)
        return self.objects[obj]

    def put_object(self, obj, val):
        if val:
            self.objects[obj] = val
        else:
            self.objects.pop(obj,None)

    def get_management_key_metadata(self):
        return SimpleNamespace(default_value=self.writes==0,key_type=self.kind,
                               touch_policy=api["TOUCH_POLICY"].NEVER)

    def verify_pin(self, code):
        self.checks += 1
        assert code == "0"*6

    def authenticate(self, key):
        assert self.key == key

    def set_management_key(self, kind, value, touch):
        assert len(value) == kind.key_len and not touch
        self.key,self.kind = value,kind
        self.writes += 1

for kind, stored, protect in product(api["MANAGEMENT_KEY_TYPE"],(False,True),(False,True)):
    card = FakeCard()
    if stored:
        pivman_set_mgm_key(card,bytes(range(24)),card.kind,False,True)
    req = dict(op="management",current=card.kind.name,stored=stored,factory=not stored,
               protect=protect,algorithm=kind.name)
    before = card.writes
    new = bytes(range(1,kind.key_len+1))
    assert change(card,req,"0"*6,"00","") == "format"
    assert change(card,dict(req,stored=not stored),"0"*6,new.hex(),"") == "changed"
    if stored or protect:
        assert change(card,req,"",new.hex(),"") == "format"
    assert card.writes == before and not card.checks
    assert change(card,req,"0"*6,new.hex(),"") == "ok"
    assert card.key == new and card.kind == kind and card.writes == before+1
    assert get_pivman_data(card).has_stored_key == protect
    assert get_pivman_protected_data(card).key == (new if protect else None)
print("Offline PIV tests passed: 4 slots, 16 management transitions")
