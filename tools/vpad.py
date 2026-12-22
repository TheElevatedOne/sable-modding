#!/usr/bin/env python3
# vpad.py: virtual Xbox 360 controller (uinput) fed by UDP from GliderProbe's route driver.
# Packet (text): "lx ly rx ry lt rt buttons" (sticks -1..1, triggers 0..1, buttons = bitmask, see BTN).
# Centres everything if no packet arrives for 0.3 s; exits when the game is gone for 60 s or on SIGTERM.
import signal, socket, subprocess, sys, time
from evdev import UInput, AbsInfo, ecodes as e

BTN = [e.BTN_A, e.BTN_B, e.BTN_X, e.BTN_Y, e.BTN_TL, e.BTN_TR, e.BTN_SELECT, e.BTN_START, e.BTN_THUMBL, e.BTN_THUMBR]
stick = AbsInfo(0, -32768, 32767, 16, 128, 0)
trig = AbsInfo(0, 0, 255, 0, 0, 0)
hat = AbsInfo(0, -1, 1, 0, 0, 0)
caps = {e.EV_KEY: BTN + [e.BTN_MODE],
        e.EV_ABS: [(e.ABS_X, stick), (e.ABS_Y, stick), (e.ABS_RX, stick), (e.ABS_RY, stick),
                   (e.ABS_Z, trig), (e.ABS_RZ, trig), (e.ABS_HAT0X, hat), (e.ABS_HAT0Y, hat)]}
ui = UInput(caps, name="Microsoft X-Box 360 pad", vendor=0x045e, product=0x028e, version=0x110, bustype=e.BUS_USB)
running = True
signal.signal(signal.SIGTERM, lambda *a: globals().__setitem__("running", False))

sock = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
sock.bind(("127.0.0.1", int(sys.argv[1]) if len(sys.argv) > 1 else 47777))
sock.settimeout(0.05)

def apply(lx=0, ly=0, rx=0, ry=0, lt=0, rt=0, buttons=0):
    s = lambda v: int(max(-1.0, min(1.0, v)) * 32767)
    t = lambda v: int(max(0.0, min(1.0, v)) * 255)
    ui.write(e.EV_ABS, e.ABS_X, s(lx)); ui.write(e.EV_ABS, e.ABS_Y, -s(ly))
    ui.write(e.EV_ABS, e.ABS_RX, s(rx)); ui.write(e.EV_ABS, e.ABS_RY, -s(ry))
    ui.write(e.EV_ABS, e.ABS_Z, t(lt)); ui.write(e.EV_ABS, e.ABS_RZ, t(rt))
    for i, code in enumerate(BTN): ui.write(e.EV_KEY, code, (buttons >> i) & 1)
    ui.syn()

last, seen, gone, packets = time.time(), False, 0.0, 0
centred = True
while running:
    try:
        data, _ = sock.recvfrom(256)
        v = data.decode().split()
        apply(*[float(x) for x in v[:6]], int(v[6]) if len(v) > 6 else 0)
        last, centred = time.time(), False
        packets += 1
        if packets % 2000 == 0: print("packets", packets, flush=True)
    except socket.timeout:
        if not centred and time.time() - last > 0.3: apply(); centred = True
        if time.time() - globals().get("checked", 0) < 2: continue
        globals()["checked"] = time.time()
        alive = subprocess.run(["pgrep", "-f", r"^S:.*Sable\.exe"], capture_output=True).returncode == 0
        if alive: seen, gone = True, 0.0
        elif seen:
            gone += 2
            if gone > 60: break
apply(); ui.close()
print("vpad closed, packets", packets)
