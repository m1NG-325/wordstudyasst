"""Read-only Windows Core Audio checks and process-tree loopback (Win 10 20348+)."""
import ctypes as c
import uuid, threading, time
from contextlib import contextmanager
from ctypes import wintypes as w

P=c.c_void_p
U=c.c_uint32
H=c.c_long
def guid(s):
    return (c.c_ubyte*16).from_buffer_copy(uuid.UUID(s).bytes_le)

def check(hr):
    if hr<0: raise OSError(f"Windows 音频接口错误 0x{hr & 0xffffffff:08X}")

def call(obj,index,*types):
    table=c.cast(obj,c.POINTER(c.POINTER(P))).contents
    return c.WINFUNCTYPE(H,P,*types)(table[index])

def release(obj):
    if obj: call(obj,2)(obj)

@contextmanager
def com():
    check(c.windll.ole32.CoInitializeEx(None,0))
    try: yield
    finally: c.windll.ole32.CoUninitialize()

def muted():
    with com():
        enum=P();device=P();vol=P()
        try:
            check(c.windll.ole32.CoCreateInstance(guid('bcde0395-e52f-467c-8e3d-c4579291692e'),None,1,guid('a95664d2-9614-4f35-a746-de8db63617e6'),c.byref(enum)))
            for role in (0,1):
                check(call(enum,4,U,U,P)(enum,0,role,c.byref(device)))
                check(call(device,3,P,U,P,P)(device,guid('5cdf2c82-841e-4546-9722-0cf74078229a'),23,None,c.byref(vol)))
                value=U()
                check(call(vol,15,P)(vol,c.byref(value)))
                if not value.value:return False
                release(vol);vol=P()
                release(device);device=P()
            return True
        finally:
            release(vol);release(device);release(enum)

class Variant(c.Structure):
    _fields_=[('vt',c.c_ushort),('reserved',c.c_ushort*3),('size',U),('blob',P)]

class Format(c.Structure):
    _pack_=2
    _fields_=[('tag',w.WORD),('channels',w.WORD),('rate',U),('bps',U),('align',w.WORD),('bits',w.WORD),('extra',w.WORD)]

_pending={}
def activate(pid):
    done=threading.Event()
    result=P();status=[]
    interfaces=[bytes(guid(s)) for s in ('00000000-0000-0000-c000-000000000046','41d949ab-9862-444a-80f6-c261334da5eb','94ea2b94-e9cc-49e0-c0ff-ee64ca8f5b90')]
    refs=[1]
    @c.WINFUNCTYPE(H,P,P,c.POINTER(P))
    def query(this,iid,out):
        if c.string_at(iid,16) not in interfaces:
            out[0]=None
            return -2147467262
        out[0]=this
        return add(this)
    @c.WINFUNCTYPE(U,P)
    def add(this):
        refs[0]+=1
        return refs[0]
    @c.WINFUNCTYPE(U,P)
    def drop(this):
        refs[0]-=1
        if not refs[0]:_pending.pop(this,None)
        return refs[0]
    @c.WINFUNCTYPE(H,P,P)
    def complete(this,op):
        hr=H()
        try:
            status.append(call(op,3,P,P)(op,c.byref(hr),c.byref(result)) or hr.value)
        finally: done.set()
        return 0
    table=(P*4)(*[c.cast(f,P) for f in (query,add,drop,complete)])
    handler=P(c.addressof(table))
    params=(U*3)(1,pid,0)
    variant=Variant(65,(c.c_ushort*3)(),12,c.addressof(params))
    operation=P()
    addr=c.addressof(handler)
    _pending[addr]=(handler,table,query,add,drop,complete,variant,params)
    try:
        check(c.windll.Mmdevapi.ActivateAudioInterfaceAsync('VAD\\Process_Loopback',guid('1cb9ad4c-dbfa-4c32-b178-c2f568a703b2'),c.byref(variant),c.byref(handler),c.byref(operation)))
        if not done.wait(3):raise TimeoutError('微信音频采集未就绪')
        check(status[0])
        return result
    finally:
        release(operation);drop(addr)

@contextmanager
def loopback(pid):
    with com():
        client=activate(pid);capture=P()
        try:
            fmt=Format(1,2,48000,192000,4,16,0)
            check(call(client,3,U,U,c.c_int64,c.c_int64,P,P)(client,0,0x20000|0x80000000,2000000,0,c.byref(fmt),None))
            check(call(client,14,P,P)(client,guid('c8adbd64-e71e-48a0-a4de-185c395cd317'),c.byref(capture)))
            check(call(client,10)(client))
            def read():
                buf=P();frames=U();flags=U()
                check(call(capture,3,P,P,P,P,P)(capture,c.byref(buf),c.byref(frames),c.byref(flags),None,None))
                if not frames.value:
                    time.sleep(.005)
                    return b''
                try:return bytes(frames.value*4) if flags.value&2 else c.string_at(buf,frames.value*4)
                finally:check(call(capture,4,U)(capture,frames))
            try:yield read
            finally:call(client,11)(client)
        finally:release(capture);release(client)

def sessions(endpoint=None):
    with com():
        enum=P();device=P();mgr=P();items=P()
        result=[]
        try:
            check(c.windll.ole32.CoCreateInstance(guid('bcde0395-e52f-467c-8e3d-c4579291692e'),None,1,guid('a95664d2-9614-4f35-a746-de8db63617e6'),c.byref(enum)))
            if endpoint:
                check(call(enum,5,c.c_wchar_p,P)(enum,endpoint,c.byref(device)))
            else:
                check(call(enum,4,U,U,P)(enum,0,1,c.byref(device)))
            check(call(device,3,P,U,P,P)(device,guid('77aa99a0-1bd6-484f-8bc7-2c654c9a9b6f'),23,None,c.byref(mgr)))
            check(call(mgr,5,P)(mgr,c.byref(items)))
            n=U()
            check(call(items,3,P)(items,c.byref(n)))
            for i in range(n.value):
                s=P();s2=P();vol=P()
                try:
                    check(call(items,4,U,P)(items,i,c.byref(s)))
                    check(call(s,0,P,P)(s,guid('bfb7ff88-7239-4fc9-8fa2-07c950be9c6d'),c.byref(s2)))
                    pid=U();mute=U();level=c.c_float()
                    check(call(s2,14,P)(s2,c.byref(pid)))
                    check(call(s,0,P,P)(s,guid('87ce5498-68d6-44e5-9215-6da47ef883d8'),c.byref(vol)))
                    check(call(vol,6,P)(vol,c.byref(mute)))
                    check(call(vol,4,P)(vol,c.byref(level)))
                    result.append((pid.value,mute.value,level.value))
                finally:release(vol);release(s2);release(s)
            return result
        finally:release(items);release(mgr);release(device);release(enum)

def virtual_outputs():
    import winreg
    key=r'SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\Render'
    with winreg.OpenKey(winreg.HKEY_LOCAL_MACHINE,key) as devices:
        for index in range(winreg.QueryInfoKey(devices)[0]):
            name=winreg.EnumKey(devices,index)
            try:
                with winreg.OpenKey(devices,name) as device:
                    if winreg.QueryValueEx(device,'DeviceState')[0]!=1:continue
                    with winreg.OpenKey(device,'Properties') as props:
                        driver=winreg.QueryValueEx(props,'{a8b865dd-2e3d-4094-ad97-e593a70c75d6},8')[0]
                        if driver.upper()==r'ROOT\STEAMSTREAMINGSPEAKERS':
                            yield '{0.0.0.00000000}.'+name
            except FileNotFoundError:continue

def preferred_outputs(pid):
    # Read the app-specific render override on Windows 11. Stale mixer
    # sessions alone are insufficient evidence of the route of a new stream.
    with com():
        api=c.windll.combase
        api.WindowsGetStringRawBuffer.restype=c.c_wchar_p
        name='Windows.Media.Internal.AudioPolicyConfig'
        h=P();factory=P()
        check(api.WindowsCreateString(name,len(name),c.byref(h)))
        try:
            check(api.RoGetActivationFactory(h,guid('ab3d4648-e242-459f-b02f-541c70306324'),c.byref(factory)))
            outputs=[]
            for role in (0,1):
                value=P()
                hr=call(factory,26,U,U,U,P)(factory,pid,0,role,c.byref(value))
                try:
                    if hr!=-2147023728:check(hr)
                    outputs.append(api.WindowsGetStringRawBuffer(value,None).lower() if value else '')
                finally:api.WindowsDeleteString(value)
            return outputs
        finally:
            release(factory)
            api.WindowsDeleteString(h)

def ensure_quiet(pid,hwnd=None):
    # Never switch endpoints, adjust mixer levels or mute other applications.
    # The first play can precede creation of the mixer session. Only allow
    # that case for the verified foreground window on muted default outputs.
    current=[(m,v) for i,m,v in sessions() if i==pid]
    routes=preferred_outputs(pid)
    if not any(routes) and muted():
        if current and all(not m and v>0 for m,v in current):return
        if not current and hwnd:
            owner=U()
            c.windll.user32.GetWindowThreadProcessId(P(hwnd),c.byref(owner))
            if owner.value==pid and c.windll.user32.GetForegroundWindow()==hwnd:return
    for endpoint in virtual_outputs():
        if not all('#'+endpoint.lower()+'#' in route for route in routes):continue
        routed=[(m,v) for i,m,v in sessions(endpoint) if i==pid]
        if all(not m and v>0 for m,v in routed) and all(m for m,v in current):return
    raise RuntimeError('未确认静默输出。请将系统输出静音并保留微信音量，或将微信单独输出到虚拟扬声器')
