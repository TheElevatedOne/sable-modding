# Run inside qrenderdoc (via qrd.sh): finds the game's RenderDoc target among all layer-enabled processes,
# captures one frame, writes the capture path (and target list) to /tmp/sable-runs/rd-capture.txt, exits.
import os, time
import renderdoc as rd
out = "/tmp/sable-runs/rd-capture.txt"
log = []
def done(msg):
    open(out, "w").write("\n".join(log + [msg]) + "\n"); os._exit(0)
targets = []
want = int(os.environ.get("GAME_PID", "0"))
for _ in range(20):
    for ident in range(38920, 38960):
        if any(t[0] == ident for t in targets): continue
        tc = rd.CreateTargetControl("localhost", ident, "claude", True)
        if not tc: continue
        name = tc.GetTarget(); pid = tc.GetPID(); api = tc.GetAPI()
        log.append("target %d: %s pid %d api %s" % (ident, name, pid, api))
        targets.append((ident, name, api, tc, pid))
    if any(t[4] == want for t in targets): break
    time.sleep(2)
if not targets: done("ERROR no target")
pick = [t for t in targets if t[4] == want] or [t for t in targets if t[2]] or targets
for t in targets:
    if t not in pick: t[3].Shutdown()
ident, name, api, tc, pid = pick[0]
log.append("capturing %s" % name)
tc.TriggerCapture(1)
t0 = time.time()
while time.time() - t0 < 120:
    msg = tc.ReceiveMessage(None)
    if msg.type == rd.TargetControlMessageType.NewCapture:
        done(msg.newCapture.path)
    if msg.type == rd.TargetControlMessageType.Disconnected:
        done("ERROR disconnected")
    time.sleep(0.05)
done("ERROR timeout")
