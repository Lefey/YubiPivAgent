import sys, json, re, hashlib
from datetime import datetime, timezone, timedelta
from ykman.piv import get_pivman_protected_data, pivman_set_mgm_key
from ykman.pcsc import list_devices, ScardSmartCardConnection
from smartcard.Exceptions import CardConnectionException
from ykman.device import read_info
from ykman.piv import generate_self_signed_certificate, get_pivman_data
from yubikit.core import InvalidPinError
from yubikit.core.smartcard import ApduError
from yubikit.piv import (PivSession, SLOT, KEY_TYPE, PIN_POLICY, TOUCH_POLICY,
                         MANAGEMENT_KEY_TYPE, DEFAULT_MANAGEMENT_KEY)
from smartcard.scard import SCardBeginTransaction, SCardEndTransaction, SCARD_RESET_CARD, SCARD_LEAVE_CARD
from cryptography.hazmat.primitives.serialization import Encoding

MANAGED_SLOTS = {format(n, "X"): SLOT(n) for n in (0x9a, 0x9c, 0x9d, 0x9e)}

def optional(call, absent):
    try:
        return call()
    except ApduError as e:
        if e.sw != absent:
            raise

def inspect_slot(s, slot):
    k = optional(lambda: s.get_slot_metadata(slot), 0x6a88)
    c = optional(lambda: s.get_certificate(slot), 0x6a82)
    der = c.public_bytes(Encoding.DER) if c else b''
    digest = hashlib.sha256((k.public_key_encoded if k else b'') + der).hexdigest()
    return dict(id=format(slot.value,'X'), stamp=digest, cert=bool(c),
                algo=k.key_type.name if k else '', pin=k.pin_policy.name if k else '',
                touch=k.touch_policy.name if k else '')

def info(s, serial):
    m = s.get_management_key_metadata()
    p = s.get_pin_metadata()
    u = s.get_puk_metadata()
    return dict(serial=str(serial), version=str(s.version), modern=s.version >= (5,7,0),
                aes=s.version >= (5,4,0), stored=get_pivman_data(s).has_stored_key, factory=m.default_value, mgmt=m.key_type.name,
                pin=p.attempts_remaining, puk=u.attempts_remaining,
                pinDefault=p.default_value, pukDefault=u.default_value,
                slots=[inspect_slot(s,slot) for slot in MANAGED_SLOTS.values()])

def change(s, r, old, new, mg):
    op = r['op']
    if op in ('PIN','PUK','unblock'):
        if not re.fullmatch('[0-9]{6,8}', new) or not re.fullmatch('[0-9]{6,8}',old):
            return 'format'
        if op != 'PUK' and get_pivman_data(s).has_derived_key:
            return 'protected'
        {'PIN':s.change_pin,'PUK':s.change_puk,'unblock':s.unblock_pin}[op](old,new)
        return 'ok'
    m = s.get_management_key_metadata()
    data = get_pivman_data(s)
    if data.has_derived_key:
        return 'protected'
    if op == 'management':
        if (data.has_stored_key != r['stored'] or m.default_value != r['factory']
                or m.key_type.name != r['current']):
            return 'changed'
        kind = MANAGEMENT_KEY_TYPE[r['algorithm']]
        if kind != MANAGEMENT_KEY_TYPE.TDES and s.version < (5,4,0):
            return 'format'
        protect = r['protect']
        if not isinstance(protect, bool) or len(new) != kind.key_len*2 or not re.fullmatch('[a-fA-F0-9]+',new):
            return 'format'
        if (protect or data.has_stored_key) and not re.fullmatch('[0-9]{6,8}',old):
            return 'format'
        replacement = bytes.fromhex(new)
        if replacement == DEFAULT_MANAGEMENT_KEY:
            return 'format'
    if data.has_stored_key:
        if not re.fullmatch('[0-9]{6,8}',old):
            return 'format'
        s.verify_pin(old)
        key = get_pivman_protected_data(s).key
    else:
        key = DEFAULT_MANAGEMENT_KEY if r['factory'] and m.default_value else bytes.fromhex(mg)
    if len(key) != m.key_type.key_len:
        return 'format'
    if op == 'management':
        if key == replacement and kind == m.key_type:
            return 'same'
        s.authenticate(key)
        if protect or data.has_stored_key:
            s.verify_pin(old)
        try:
            pivman_set_mgm_key(s,replacement,kind,m.touch_policy == TOUCH_POLICY.ALWAYS,protect)
            if s.get_management_key_metadata().key_type != kind or get_pivman_data(s).has_stored_key != protect:
                return 'partialManagement'
            if protect and get_pivman_protected_data(s).key != replacement:
                return 'partialManagement'
        except Exception:
            return 'partialManagement'
        return 'ok'
    if r['slot'] not in MANAGED_SLOTS:
        return 'changed'
    slot = MANAGED_SLOTS[r['slot']]
    state = inspect_slot(s,slot)
    if state['stamp'] != r['stamp']:
        return 'changed'
    if op == 'delete':
        if s.version < (5,7,0) or not state['algo']:
            return 'changed'
        s.authenticate(key)
        s.delete_key(slot)
        if state['cert']:
            try:
                s.delete_certificate(slot)
            except Exception:
                return 'partialDelete'
        return 'ok'
    if state['cert'] or op not in ('create','repair') or bool(state['algo']) != (op=='repair'):
        return 'changed'
    if not re.fullmatch(r'[\w .@-]{1,64}',r['cn']) or not re.fullmatch('[0-9]{6,8}',old):
        return 'format'
    s.authenticate(key)
    # Management authentication may clear the PIN verification state.
    s.verify_pin(old)
    if op == 'create':
        algo = KEY_TYPE[r['algo']]
        if algo not in (KEY_TYPE.ED25519,KEY_TYPE.ECCP256) or r['pin'] not in ('ONCE','ALWAYS') or r['touch'] not in ('NEVER','ALWAYS','CACHED'):
            return 'format'
        pub = s.generate_key(slot,algo,PIN_POLICY[r['pin']],TOUCH_POLICY[r['touch']])
    else:
        pub = s.get_slot_metadata(slot).public_key
    try:
        if (state["pin"] if op == "repair" else r["pin"]) == "ALWAYS":
            s.verify_pin(old)
        now = datetime.now(timezone.utc)
        cert = generate_self_signed_certificate(s,slot,pub,'CN='+r['cn'],now-timedelta(minutes=5),now+timedelta(days=3650))
        cert.verify_directly_issued_by(cert)
        s.put_certificate(slot,cert)
        if s.get_certificate(slot) != cert:
            return 'partial'
    except Exception:
        return 'partial'
    return 'ok'

def run(r, secrets):
    cards = []
    failed = False
    write = r['op'] != 'scan'
    for dev in list_devices():
        try:
            # Use shared PC/SC with a transaction. The ykman retry path may stop other agents.
            with ScardSmartCardConnection(dev.reader.createConnection()) as conn:
                raw = conn.connection
                while hasattr(raw, "component"):
                    raw = raw.component
                h = raw.hcard
                if SCardBeginTransaction(h):
                    raise RuntimeError()
                selected = False
                try:
                    serial = read_info(conn,dev.pid).serial
                    if not serial or (write and str(serial)!=r['serial']):
                        continue
                    selected = write
                    s = PivSession(conn)
                    if write:
                        return dict(result=change(s,r,*secrets))
                    cards.append(info(s,serial))
                finally:
                    SCardEndTransaction(h,SCARD_RESET_CARD if selected else SCARD_LEAVE_CARD)
        except CardConnectionException:
            if write:
                return dict(result='busy')
            failed = True
        except InvalidPinError as e:
            return dict(result='puk' if r['op'] in ('PUK','unblock') else 'pin', tries=e.attempts_remaining)
        except Exception:
            if write:
                raise
            failed = True
    return dict(result='changed' if write else 'scan',cards=cards,failed=failed)

if __name__ == '__main__':
    try:
        request = json.loads(sys.stdin.buffer.readline())
        values = [sys.stdin.buffer.readline().decode('ascii').rstrip('\r\n') for _ in range(3)]
        print(json.dumps(run(request,values)))
    except Exception:
        print('{"result":"error"}')
