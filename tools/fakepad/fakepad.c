// fakepad: an XInput DLL with one scripted controller, for the test rig (tools/rig.sh). It is installed next to the
// rig's copy of Sable.exe as xinput1_4.dll, xinput1_3.dll and xinput9_1_0.dll, so the game sees this pad and nothing
// outside the rig does (no uinput device).
//
// The state comes as UDP text packets on 127.0.0.1:47777 (FAKEPAD_PORT): "lx ly rx ry lt rt buttons", sticks -1..1,
// triggers 0..1, buttons = bit mask in the order of BUTTONS below. Same format as the old tools/vpad.py. The sticks
// are centred when no packet arrives for 0.3 s. Without FAKEPAD=1 in the environment no controller is connected.
#include <winsock2.h>
#include <windows.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

typedef struct { WORD buttons; BYTE lt, rt; SHORT lx, ly, rx, ry; } PAD;
typedef struct { DWORD packet; PAD pad; } STATE;
typedef struct { BYTE type, subtype; WORD flags; PAD pad; WORD lmotor, rmotor; } CAPS;

// A B X Y LB RB Back Start LS RS Up Down Left Right
static const WORD BUTTONS[] = { 0x1000, 0x2000, 0x4000, 0x8000, 0x0100, 0x0200, 0x0020, 0x0010, 0x0040, 0x0080, 1, 2, 4, 8 };

static STATE local_state;
static STATE *state = &local_state;   // shared between the copies of this DLL in the process
static volatile LONG started;
static int connected;

static SHORT axis(double v) { return (SHORT)((v < -1 ? -1 : v > 1 ? 1 : v) * 32767); }
static BYTE trigger(double v) { return (BYTE)((v < 0 ? 0 : v > 1 ? 1 : v) * 255); }

static void apply(const PAD *p)
{
    if (memcmp(&state->pad, p, sizeof *p) == 0) return;
    state->pad = *p;
    state->packet++;
}

static DWORD WINAPI receive(void *unused)
{
    (void)unused;
    WSADATA wsa;
    if (WSAStartup(MAKEWORD(2, 2), &wsa)) return 0;
    const char *port = getenv("FAKEPAD_PORT");
    struct sockaddr_in a = { 0 };
    a.sin_family = AF_INET;
    a.sin_addr.s_addr = htonl(INADDR_LOOPBACK);
    a.sin_port = htons((u_short)(port ? atoi(port) : 47777));
    SOCKET s = socket(AF_INET, SOCK_DGRAM, 0);
    // The second copy of the DLL can't bind: it only reads what the first one receives.
    if (s == INVALID_SOCKET || bind(s, (struct sockaddr *)&a, sizeof a)) return 0;
    DWORD timeout = 300;
    setsockopt(s, SOL_SOCKET, SO_RCVTIMEO, (const char *)&timeout, sizeof timeout);
    char buf[256];
    for (;;)
    {
        int n = recv(s, buf, sizeof buf - 1, 0);
        PAD p = { 0 };
        if (n > 0)
        {
            buf[n] = 0;
            double v[6] = { 0 };
            char *at = buf;
            for (int i = 0; i < 6; i++) v[i] = strtod(at, &at);
            unsigned long mask = strtoul(at, NULL, 10);
            for (unsigned i = 0; i < sizeof BUTTONS / sizeof *BUTTONS; i++) if (mask >> i & 1) p.buttons |= BUTTONS[i];
            p.lx = axis(v[0]); p.ly = axis(v[1]); p.rx = axis(v[2]); p.ry = axis(v[3]);
            p.lt = trigger(v[4]); p.rt = trigger(v[5]);
        }
        else if (WSAGetLastError() != WSAETIMEDOUT) Sleep(50);
        apply(&p);
    }
}

static int ready(DWORD user)
{
    if (InterlockedCompareExchange(&started, 1, 0) == 0)
    {
        const char *on = getenv("FAKEPAD");
        if (on && *on == '1')
        {
            HANDLE m = CreateFileMappingA(INVALID_HANDLE_VALUE, NULL, PAGE_READWRITE, 0, sizeof(STATE), "Local\\fakepad");
            STATE *shared = m ? MapViewOfFile(m, FILE_MAP_ALL_ACCESS, 0, 0, sizeof(STATE)) : NULL;
            if (shared) state = shared;
            connected = 1;
            CloseHandle(CreateThread(NULL, 0, receive, NULL, 0, NULL));
        }
    }
    return user == 0 && connected;
}

DWORD WINAPI XInputGetState(DWORD user, STATE *out)
{
    if (!ready(user)) return ERROR_DEVICE_NOT_CONNECTED;
    *out = *state;
    return ERROR_SUCCESS;
}

DWORD WINAPI XInputGetStateEx(DWORD user, STATE *out) { return XInputGetState(user, out); }

DWORD WINAPI XInputSetState(DWORD user, void *vibration)
{
    (void)vibration;
    return ready(user) ? ERROR_SUCCESS : ERROR_DEVICE_NOT_CONNECTED;
}

DWORD WINAPI XInputGetCapabilities(DWORD user, DWORD flags, CAPS *out)
{
    (void)flags;
    if (!ready(user)) return ERROR_DEVICE_NOT_CONNECTED;
    CAPS c = { 1, 1, 0, { 0xF3FF, 255, 255, 0x7FC0, 0x7FC0, 0x7FC0, 0x7FC0 }, 0xFFFF, 0xFFFF };
    *out = c;
    return ERROR_SUCCESS;
}

DWORD WINAPI XInputGetBatteryInformation(DWORD user, BYTE type, BYTE *info)
{
    (void)type;
    if (!ready(user)) return ERROR_DEVICE_NOT_CONNECTED;
    info[0] = 1; info[1] = 3;   // wired, full
    return ERROR_SUCCESS;
}

DWORD WINAPI XInputGetKeystroke(DWORD user, DWORD reserved, void *key)
{
    (void)reserved; (void)key;
    return ready(user) ? ERROR_EMPTY : ERROR_DEVICE_NOT_CONNECTED;
}

DWORD WINAPI XInputGetDSoundAudioDeviceGuids(DWORD user, GUID *render, GUID *capture)
{
    if (!ready(user)) return ERROR_DEVICE_NOT_CONNECTED;
    memset(render, 0, sizeof *render); memset(capture, 0, sizeof *capture);
    return ERROR_SUCCESS;
}

void WINAPI XInputEnable(BOOL enable) { (void)enable; }
