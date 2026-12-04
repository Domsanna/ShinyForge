/*
 * ShinyForge Link - a small Luma3DS sysmodule that lets ShinyForge control a 3DS over Wi-Fi.
 * Copyright (C) 2026 ShinyForge contributors. GPL-3.0-or-later (same licence as ShinyForge).
 *
 * Listens on TCP 4960. Every request gets a reply, so the computer always knows whether the 3DS did what it asked
 * (stock Rosalina only has fire-and-forget UDP input and the debugger, which pauses the game on every read).
 *
 *  - Input: the computer sends whole controller states or a list of timed steps (a macro). The 3DS passes them to
 *    Rosalina's InputRedirection locally every 16 ms, so Wi-Fi hiccups can't leave a button held or stretch a press.
 *    When the computer disconnects, everything is released.
 *  - Memory: read / write any process (default: the running game) by mapping its pages for a moment with Luma's
 *    svcMapProcessMemoryEx - the game never pauses. Frozen values are re-written about every 50 ms.
 *  - System: process list, battery / Wi-Fi status, clock get / set, reboot, power off, reboot straight into a title,
 *    keep the 3DS awake while the computer is connected.
 *  - Connection: the computer pings every few seconds; a computer that goes silent for CLIENT_IDLE_MS (Wi-Fi dropped,
 *    PC asleep) is dropped and every button released. When Wi-Fi goes away or the 3DS gets a new address, the network
 *    is restarted cleanly and the computer reconnects by itself.
 *  - Recording: while the player moves with the real 3DS, the input thread samples the game's HID shared memory every
 *    16 ms and keeps every change (buttons + circle pad), so ShinyForge can replay the movement exactly.
 *  - Startup never crashes the 3DS: if memory or a service isn't available the module simply exits.
 *
 * Calls follow Luma3DS's Rosalina (input_redirection.c, process_list.c, ntp.c, menus.c - GPL-3.0, LumaTeam).
 */
#include <3ds.h>
#include <string.h>
#include <stdlib.h>
#include <malloc.h>
#include <errno.h>
#include <sys/socket.h>
#include <netinet/in.h>
#include <arpa/inet.h>
#include <poll.h>
#include <unistd.h>
#include "csvc.h"

#define LINK_PORT     4960
#define IR_PORT       4950
#define PROTO_VERSION 4              /* 2: CMD_PING, idle timeout; 3: recording; 4: input re-sent every 250 ms (no backlog) */
#define MAGIC         0x314C4653u      /* "SFL1" */
#define HEAP_SIZE     0x60000
#define SOC_SIZE      0x40000
#define MAP_WINDOW    0x0C000000u      /* free address in our process where another process's pages are mapped */
#define MAX_PAYLOAD   0x9000
#define MAX_IO        0x8000
#define MAX_FREEZES   64
#define MS_1900_TO_2000 3155673600000LL
#define CLIENT_IDLE_MS  15000          /* no request for this long = the computer is gone */
#define WIFI_CHECK_MS   1000
#define MAX_REC         3000           /* recorded input changes (12 bytes each; one reply holds 3000) */

enum
{
    CMD_HELLO = 0x01, CMD_SET_STATE = 0x02, CMD_MACRO = 0x03, CMD_RELEASE = 0x04, CMD_STATUS = 0x05, CMD_PING = 0x06,
    CMD_PROCESSES = 0x10, CMD_READ = 0x11, CMD_WRITE = 0x12, CMD_REGIONS = 0x13, CMD_FREEZE = 0x14, CMD_UNFREEZE = 0x15,
    CMD_REBOOT = 0x20, CMD_POWER_OFF = 0x21, CMD_GET_TIME = 0x22, CMD_SET_TIME = 0x23, CMD_REBOOT_TO_TITLE = 0x24,
    CMD_SLEEP_POLICY = 0x25,
    CMD_REC_START = 0x30, CMD_REC_STOP = 0x31,
};

#define ERR_BAD_REQUEST   ((s32)0xE0000001)
#define ERR_NO_GAME       ((s32)0xE0000002)
#define ERR_BAD_ADDRESS   ((s32)0xE0000003)
#define ERR_TOO_MANY      ((s32)0xE0000004)
#define ERR_UNKNOWN_CMD   ((s32)0xE0000005)

/* ------------------------------------------------------------------ process setup (sysmodule, not an app) */
extern char *fake_heap_start, *fake_heap_end;
extern u32 __ctru_heap, __ctru_linear_heap;
u32 __ctru_heap_size = HEAP_SIZE, __ctru_linear_heap_size = 0;
static bool g_acOk;

void __system_allocateHeaps(void)
{
    u32 tmp = 0;
    __ctru_heap = 0x08000000;
    // Not enough free system memory: leave the heap empty, so main() sees malloc fail and exits quietly (no crash screen).
    if (R_FAILED(svcControlMemory(&tmp, __ctru_heap, 0, __ctru_heap_size, MEMOP_ALLOC, MEMPERM_READ | MEMPERM_WRITE)))
        __ctru_heap_size = 0;
    __ctru_linear_heap = 0;
    fake_heap_start = (char *)__ctru_heap;
    fake_heap_end = fake_heap_start + __ctru_heap_size;
}

void __appInit(void)
{
    Result r;
    for (r = 0xD88007FA; r == (Result)0xD88007FA; svcSleepThread(500 * 1000LL))
    {
        r = srvInit();
        if (R_FAILED(r) && r != (Result)0xD88007FA) svcExitProcess();   // no srv: just stop, never svcBreak
    }
    g_acOk = R_SUCCEEDED(acInit());
}

void __appExit(void)
{
    if (g_acOk) acExit();
    srvExit();
}

/* ------------------------------------------------------------------ shared state */
static volatile bool g_exit, g_sleepRequested, g_netUp, g_denySleep = true;
static volatile int g_client = -1;
static u64 g_lastRequest;          /* when the client last sent something */
static LightLock g_inputLock, g_memLock;
static int g_udp = -1;
static struct sockaddr_in g_irAddr;
static u8 g_state[20];
static u64 g_lastChange, g_lastSend;
static const u8 NEUTRAL[20] = { 0xFF, 0x0F, 0, 0,  0, 0, 0, 0x02,  0xFF, 0xF7, 0x7F, 0,  0x81, 0, 0x80, 0x80,  0, 0, 0, 0 };

typedef struct { u32 pid, addr, len; u8 data[16]; } Freeze;
static Freeze g_freezes[MAX_FREEZES];
static int g_freezeCount;

static u32 *g_socBuf;

/* input recording: (u32 ms since start, u32 buttons, s16 circle x, s16 circle y) for every change */
typedef struct { u32 ms, buttons; s16 x, y; } RecSample;
static RecSample g_rec[MAX_REC];
static volatile bool g_recording;
static u32 g_recCount, g_recPid, g_recHid, g_recMaxMs;
static u64 g_recStart;
static bool g_recOverflow;

static u32 get32Raw(const u8 *p) { u32 v; memcpy(&v, p, 4); return v; }

/* ------------------------------------------------------------------ input (through Rosalina's InputRedirection) */
static void sendStateLocked(void)
{
    if (g_udp >= 0)
        sendto(g_udp, g_state, 20, 0, (struct sockaddr *)&g_irAddr, sizeof(g_irAddr));
    g_lastSend = osGetTime();
}

static void setState(const u8 *state)
{
    LightLock_Lock(&g_inputLock);
    memcpy(g_state, state, 20);
    g_lastChange = osGetTime();
    sendStateLocked();
    LightLock_Unlock(&g_inputLock);
}

static void releaseInput(void) { setState(NEUTRAL); }

/* Is Rosalina's InputRedirection running? It binds UDP 4950 on our own address, so our bind fails if it is. */
static bool inputRedirectionOn(void)
{
    int s = socket(AF_INET, SOCK_DGRAM, 0);
    if (s < 0) return false;
    struct sockaddr_in a = { 0 };
    a.sin_family = AF_INET;
    a.sin_port = htons(IR_PORT);
    a.sin_addr.s_addr = gethostid();
    bool on = bind(s, (struct sockaddr *)&a, sizeof(a)) != 0;
    close(s);
    return on;
}

/* ------------------------------------------------------------------ processes and memory */
static u32 runningGame(u64 *tidOut)
{
    u32 pids[0x40];
    s32 n = 0;
    if (R_FAILED(svcGetProcessList(&n, pids, 0x40))) return 0;
    for (s32 i = 0; i < n; i++)
    {
        Handle h;
        if (R_FAILED(svcOpenProcess(&h, pids[i]))) continue;
        s64 tid = 0;
        svcGetProcessInfo(&tid, h, 0x10001);
        svcCloseHandle(h);
        u32 hi = (u32)((u64)tid >> 32);
        if (hi == 0x00040000 || hi == 0x00040002) // games / demos (Virtual Console included)
        {
            if (tidOut) *tidOut = (u64)tid;
            return pids[i];
        }
    }
    return 0;
}

static Result openTarget(u32 pid, Handle *h)
{
    if (pid == 0 && (pid = runningGame(NULL)) == 0) return ERR_NO_GAME;
    return svcOpenProcess(h, pid);
}

/* Reads or writes another process's memory without pausing it (maps up to 64 KB of its pages at MAP_WINDOW). */
static Result memAccess(u32 pid, u32 addr, u8 *buf, u32 len, bool write)
{
    Handle h;
    Result r = openTarget(pid, &h);
    if (R_FAILED(r)) return r;
    LightLock_Lock(&g_memLock);
    while (len > 0)
    {
        MemInfo mi;
        PageInfo pi;
        r = svcQueryProcessMemory(&mi, &pi, h, addr);
        if (R_FAILED(r)) break;
        if (mi.state == MEMSTATE_FREE || !(mi.perm & MEMPERM_READ)) { r = ERR_BAD_ADDRESS; break; }
        u32 end = mi.base_addr + mi.size;
        u32 chunk = len;
        if (chunk > end - addr) chunk = end - addr;
        if (chunk > 0x10000 - (addr & 0xFFF)) chunk = 0x10000 - (addr & 0xFFF);
        u32 base = addr & ~0xFFFu;
        u32 size = ((addr + chunk + 0xFFF) & ~0xFFFu) - base;
        r = svcMapProcessMemoryEx(CUR_PROCESS_HANDLE, MAP_WINDOW, h, base, size, 0);
        if (R_FAILED(r)) break;
        u8 *p = (u8 *)MAP_WINDOW + (addr - base);
        if (write)
        {
            memcpy(p, buf, chunk);
            if (mi.perm & MEMPERM_EXECUTE)
            {
                svcFlushEntireDataCache();
                svcInvalidateEntireInstructionCache();
            }
        }
        else memcpy(buf, p, chunk);
        svcUnmapProcessMemoryEx(CUR_PROCESS_HANDLE, MAP_WINDOW, size);
        addr += chunk; buf += chunk; len -= chunk;
    }
    LightLock_Unlock(&g_memLock);
    svcCloseHandle(h);
    return r;
}

static void applyFreezes(void)
{
    Freeze copy[MAX_FREEZES];
    int n;
    LightLock_Lock(&g_inputLock);
    n = g_freezeCount;
    memcpy(copy, g_freezes, sizeof(Freeze) * n);
    LightLock_Unlock(&g_inputLock);
    for (int i = 0; i < n; i++)
        memAccess(copy[i].pid, copy[i].addr, copy[i].data, copy[i].len, true);
}

/* One sample of the game's HID shared memory (libctru layout: s64 tick, s64 prev, u32 index at 0x10, then 8 pad
   entries of 0x10 bytes at 0x28: u32 held, u32 pressed, u32 released, s16 x, s16 y). */
static void recordTick(void)
{
    u8 hid[0xA8];
    if (R_FAILED(memAccess(g_recPid, g_recHid, hid, sizeof(hid), false))) return;
    u32 idx = get32Raw(hid + 0x10);
    if (idx > 7) return;
    const u8 *e = hid + 0x28 + idx * 0x10;
    RecSample smp;
    smp.ms = (u32)(osGetTime() - g_recStart);
    smp.buttons = get32Raw(e) & 0xFFF;
    memcpy(&smp.x, e + 12, 2);
    memcpy(&smp.y, e + 14, 2);
    // the circle pad jitters by a few units at rest: a dead zone and steps of 8 keep only real movement
    smp.x = (smp.x > -20 && smp.x < 20) ? 0 : (s16)(smp.x / 8 * 8);
    smp.y = (smp.y > -20 && smp.y < 20) ? 0 : (s16)(smp.y / 8 * 8);
    if (g_recCount > 0)
    {
        RecSample *last = &g_rec[g_recCount - 1];
        if (last->buttons == smp.buttons && last->x == smp.x && last->y == smp.y) goto done;
    }
    if (g_recCount < MAX_REC) g_rec[g_recCount++] = smp;
    else g_recOverflow = true;
done:
    if (smp.ms >= g_recMaxMs || g_recOverflow) g_recording = false;
}

/* Keeps re-sending the controller state to Rosalina - every 250 ms while something is held, and twice in the 0.4 s after
   the last change so a release always lands - and re-applies frozen values every 3rd tick. Every change is sent at once
   (setState). Not faster: Rosalina's InputRedirection takes in only a dozen or so packets a second, so re-sending every
   16 ms queued them up and a tilt or a release reached the game more than a second late (measured on a New 3DS). */
static void inputThread(void *arg)
{
    (void)arg;
    u32 tick = 0;
    while (!g_exit)
    {
        LightLock_Lock(&g_inputLock);
        u64 now = osGetTime();
        bool held = memcmp(g_state, NEUTRAL, 20) != 0;
        bool due = held ? now - g_lastSend >= 250 : (now - g_lastChange < 400 && now - g_lastSend >= 150);
        if (g_netUp && due) sendStateLocked();
        LightLock_Unlock(&g_inputLock);
        if (++tick % 3 == 0 && g_freezeCount > 0) applyFreezes();
        if (g_recording) recordTick();
        svcSleepThread(16 * 1000 * 1000LL);
    }
}

/* ------------------------------------------------------------------ requests */
static u8 g_in[MAX_PAYLOAD], g_out[MAX_PAYLOAD];

static bool recvAll(int s, void *buf, u32 len)
{
    u8 *p = buf;
    while (len > 0)
    {
        struct pollfd pfd = { s, POLLIN, 0 };
        if (poll(&pfd, 1, 5000) <= 0) return false;
        int n = recv(s, p, len, 0);
        if (n <= 0) return false;
        p += n; len -= n;
    }
    return true;
}

static bool sendAll(int s, const void *buf, u32 len)
{
    const u8 *p = buf;
    while (len > 0)
    {
        struct pollfd pfd = { s, POLLOUT, 0 };
        if (poll(&pfd, 1, 5000) <= 0) return false;   // a dead Wi-Fi link must not hang the network thread
        int n = send(s, p, len, 0);
        if (n <= 0) return false;
        p += n; len -= n;
    }
    return true;
}

static void put32(u8 *p, u32 v) { memcpy(p, &v, 4); }
static void put64(u8 *p, u64 v) { memcpy(p, &v, 8); }
static u32 get32(const u8 *p) { u32 v; memcpy(&v, p, 4); return v; }
static u64 get64(const u8 *p) { u64 v; memcpy(&v, p, 8); return v; }

static u8 batteryPercent(bool *charging)
{
    u8 level = 0, charge = 0;
    if (R_SUCCEEDED(mcuHwcInit()))
    {
        MCUHWC_GetBatteryLevel(&level);
        mcuHwcExit();
    }
    if (R_SUCCEEDED(ptmuInit()))
    {
        PTMU_GetBatteryChargeState(&charge);
        ptmuExit();
    }
    *charging = charge != 0;
    return level;
}

/* Runs one request; returns the result code and fills g_out / *outLen. pendingAction is done after the reply. */
static s32 handle(u16 cmd, const u8 *in, u32 len, u32 *outLen, int *pendingAction)
{
    *outLen = 0;
    switch (cmd)
    {
        case CMD_HELLO:
        case CMD_STATUS:
        {
            s64 luma = 0, n3ds = 0;
            svcGetSystemInfo(&luma, 0x10000, 0);
            bool isN3ds = svcGetSystemInfo(&n3ds, 0x10001, 0) == 0;
            u64 tid = 0;
            u32 pid = runningGame(&tid);
            bool charging;
            u8 battery = batteryPercent(&charging);
            put32(g_out + 0, PROTO_VERSION);
            put32(g_out + 4, (u32)luma);
            put32(g_out + 8, osGetKernelVersion());
            g_out[12] = isN3ds;
            g_out[13] = inputRedirectionOn();
            g_out[14] = battery;
            g_out[15] = charging;
            put64(g_out + 16, tid);
            put32(g_out + 24, pid);
            g_out[28] = osGetWifiStrength();
            g_out[29] = g_denySleep;
            g_out[30] = (u8)g_freezeCount;
            g_out[31] = 0;
            put64(g_out + 32, (u64)(osGetTime() - MS_1900_TO_2000));
            *outLen = 40;
            return 0;
        }
        case CMD_PING:
            return 0;
        case CMD_SET_STATE:
            if (len < 20) return ERR_BAD_REQUEST;
            setState(in);
            return 0;
        case CMD_RELEASE:
            releaseInput();
            return 0;
        case CMD_MACRO:
        {
            // u32 count, u32 flags (bit 0 = keep the last state), then count x (20-byte state, u32 milliseconds)
            if (len < 8) return ERR_BAD_REQUEST;
            u32 count = get32(in), flags = get32(in + 4);
            if (len < 8 + count * 24) return ERR_BAD_REQUEST;
            u64 total = 0;
            for (u32 i = 0; i < count; i++) total += get32(in + 8 + i * 24 + 20);
            if (total > 120000) return ERR_TOO_MANY;
            for (u32 i = 0; i < count && !g_exit && !g_sleepRequested; i++)
            {
                const u8 *step = in + 8 + i * 24;
                setState(step);
                u32 ms = get32(step + 20);
                u64 until = osGetTime() + ms;
                while (osGetTime() < until && !g_exit)
                {
                    u64 left = until - osGetTime();
                    svcSleepThread((left > 8 ? 8 : left) * 1000 * 1000LL);
                }
            }
            if (!(flags & 1)) releaseInput();
            return 0;
        }
        case CMD_PROCESSES:
        {
            u32 pids[0x40];
            s32 n = 0;
            svcGetProcessList(&n, pids, 0x40);
            u32 count = 0;
            for (s32 i = 0; i < n; i++)
            {
                Handle h;
                if (R_FAILED(svcOpenProcess(&h, pids[i]))) continue;
                s64 name = 0, tid = 0;
                svcGetProcessInfo(&name, h, 0x10000);
                svcGetProcessInfo(&tid, h, 0x10001);
                svcCloseHandle(h);
                u8 *e = g_out + 4 + count * 20;
                put32(e, pids[i]);
                memcpy(e + 4, &name, 8);
                put64(e + 12, (u64)tid);
                count++;
            }
            put32(g_out, count);
            *outLen = 4 + count * 20;
            return 0;
        }
        case CMD_READ:
        {
            if (len < 12) return ERR_BAD_REQUEST;
            u32 pid = get32(in), addr = get32(in + 4), size = get32(in + 8);
            if (size > MAX_IO) return ERR_TOO_MANY;
            Result r = memAccess(pid, addr, g_out, size, false);
            if (R_SUCCEEDED(r)) *outLen = size;
            return r;
        }
        case CMD_WRITE:
        {
            if (len < 8 || len - 8 > MAX_IO) return ERR_BAD_REQUEST;
            return memAccess(get32(in), get32(in + 4), (u8 *)in + 8, len - 8, true);
        }
        case CMD_REGIONS:
        {
            if (len < 4) return ERR_BAD_REQUEST;
            Handle h;
            Result r = openTarget(get32(in), &h);
            if (R_FAILED(r)) return r;
            u32 count = 0, addr = 0;
            while (count < (MAX_PAYLOAD - 4) / 16)
            {
                MemInfo mi;
                PageInfo pi;
                if (R_FAILED(svcQueryProcessMemory(&mi, &pi, h, addr))) break;
                if (mi.state != MEMSTATE_FREE)
                {
                    u8 *e = g_out + 4 + count * 16;
                    put32(e, mi.base_addr); put32(e + 4, mi.size); put32(e + 8, mi.perm); put32(e + 12, mi.state);
                    count++;
                }
                u32 next = mi.base_addr + mi.size;
                if (next <= addr) break;   // wrapped around the 4 GB address space
                addr = next;
            }
            svcCloseHandle(h);
            put32(g_out, count);
            *outLen = 4 + count * 16;
            return 0;
        }
        case CMD_FREEZE:
        {
            // u32 pid (0 = the running game), u32 address, bytes (1..16)
            if (len < 9 || len - 8 > 16) return ERR_BAD_REQUEST;
            LightLock_Lock(&g_inputLock);
            s32 r = 0;
            int i;
            u32 addr = get32(in + 4);
            for (i = 0; i < g_freezeCount && g_freezes[i].addr != addr; i++) { }
            if (i == MAX_FREEZES) r = ERR_TOO_MANY;
            else
            {
                g_freezes[i].pid = get32(in);
                g_freezes[i].addr = addr;
                g_freezes[i].len = len - 8;
                memcpy(g_freezes[i].data, in + 8, len - 8);
                if (i == g_freezeCount) g_freezeCount++;
            }
            LightLock_Unlock(&g_inputLock);
            return r;
        }
        case CMD_UNFREEZE:
        {
            // u32 address (0 = every frozen value)
            u32 addr = len >= 4 ? get32(in) : 0;
            LightLock_Lock(&g_inputLock);
            if (addr == 0) g_freezeCount = 0;
            else
                for (int i = 0; i < g_freezeCount; i++)
                    if (g_freezes[i].addr == addr) { g_freezes[i] = g_freezes[--g_freezeCount]; break; }
            LightLock_Unlock(&g_inputLock);
            return 0;
        }
        case CMD_GET_TIME:
            put64(g_out, (u64)(osGetTime() - MS_1900_TO_2000));
            *outLen = 8;
            return 0;
        case CMD_SET_TIME:
        {
            // s64 milliseconds since 2000-01-01 (the 3DS's user clock, as in Rosalina's "set time" without RTC sync)
            if (len < 8) return ERR_BAD_REQUEST;
            s64 ms = (s64)get64(in);
            Result r = ptmSysmInit();
            if (R_FAILED(r)) return r;
            r = PTMSYSM_SetUserTime(ms);
            if (R_SUCCEEDED(r) && R_SUCCEEDED(ptmSetsInit()))
            {
                r = PTMSETS_SetSystemTime(ms);
                ptmSetsExit();
            }
            ptmSysmExit();
            return r;
        }
        case CMD_REBOOT: *pendingAction = CMD_REBOOT; return 0;
        case CMD_POWER_OFF: *pendingAction = CMD_POWER_OFF; return 0;
        case CMD_REBOOT_TO_TITLE:
        {
            // u64 title id, u8 media type (0 NAND, 1 SD, 2 game card)
            if (len < 9) return ERR_BAD_REQUEST;
            Result r = nsInit();
            if (R_FAILED(r)) return r;
            releaseInput();
            r = NS_RebootToTitle(in[8], get64(in), 0);
            nsExit();
            return r;
        }
        case CMD_REC_START:
        {
            // u32 pid (0 = the running game), u32 address of the game's HID shared memory page, u32 max milliseconds
            if (len < 12) return ERR_BAD_REQUEST;
            u32 pid = get32(in);
            if (pid == 0 && (pid = runningGame(NULL)) == 0) return ERR_NO_GAME;
            g_recording = false;
            g_recPid = pid;
            g_recHid = get32(in + 4);
            g_recMaxMs = get32(in + 8) ? get32(in + 8) : 120000;
            g_recCount = 0;
            g_recOverflow = false;
            g_recStart = osGetTime();
            u8 probe[0x28];
            Result r = memAccess(pid, g_recHid, probe, sizeof(probe), false);
            if (R_FAILED(r)) return r;
            releaseInput();          // our own input neutral, so Rosalina passes the real buttons through
            g_recording = true;
            return 0;
        }
        case CMD_REC_STOP:
        {
            // reply: u32 count, u32 flags (bit 0 = buffer full, bit 1 = still running when stopped), u32 total ms, samples
            bool wasRunning = g_recording;
            g_recording = false;
            svcSleepThread(20 * 1000 * 1000LL);   // let a running tick finish
            u32 n = g_recCount;
            if (n > (MAX_PAYLOAD - 12) / sizeof(RecSample)) n = (MAX_PAYLOAD - 12) / sizeof(RecSample);
            put32(g_out, n);
            put32(g_out + 4, (g_recOverflow ? 1 : 0) | (wasRunning ? 2 : 0));
            put32(g_out + 8, (u32)(osGetTime() - g_recStart));
            memcpy(g_out + 12, g_rec, n * sizeof(RecSample));
            *outLen = 12 + n * sizeof(RecSample);
            return 0;
        }
        case CMD_SLEEP_POLICY:
            if (len < 1) return ERR_BAD_REQUEST;
            g_denySleep = in[0] != 0;
            return 0;
        default:
            return ERR_UNKNOWN_CMD;
    }
}

static void doPending(int action)
{
    releaseInput();
    if (action == CMD_REBOOT)
    {
        if (R_SUCCEEDED(ptmSysmInit())) { PTMSYSM_RebootAsync(0); ptmSysmExit(); }
    }
    else if (action == CMD_POWER_OFF)
    {
        // a soft shutdown through the HOME Menu (like holding POWER), else a plain power off
        if (R_FAILED(srvPublishToSubscriber(0x203, 0)) && R_SUCCEEDED(ptmSysmInit()))
        {
            PTMSYSM_ShutdownAsync(0);
            ptmSysmExit();
        }
    }
}

/* One request from the client: 16-byte header (magic, u16 cmd, u16 flags, u32 seq, u32 length) + payload.
   Reply: magic, u16 cmd, u16 0, u32 seq, s32 result, u32 length + payload. False = drop the client. */
static bool serveRequest(int s)
{
    u8 h[16];
    if (!recvAll(s, h, 16) || get32(h) != MAGIC) return false;
    u16 cmd = h[4] | h[5] << 8;
    u32 seq = get32(h + 8), len = get32(h + 12);
    if (len > MAX_PAYLOAD || !recvAll(s, g_in, len)) return false;
    u32 outLen = 0;
    int pending = 0;
    s32 result = handle(cmd, g_in, len, &outLen, &pending);
    u8 r[20];
    put32(r, MAGIC);
    r[4] = cmd & 0xFF; r[5] = cmd >> 8; r[6] = r[7] = 0;
    put32(r + 8, seq);
    put32(r + 12, (u32)result);
    put32(r + 16, outLen);
    bool ok = sendAll(s, r, 20) && (outLen == 0 || sendAll(s, g_out, outLen));
    g_lastRequest = osGetTime();
    if (pending) doPending(pending);
    return ok;
}

static void dropClient(void)
{
    if (g_client >= 0) { close(g_client); g_client = -1; }
    releaseInput();   // a lost computer never leaves a button held
}

static void serve(void)
{
    int ls = socket(AF_INET, SOCK_STREAM, IPPROTO_IP);
    if (ls < 0) return;
    struct sockaddr_in a = { 0 };
    a.sin_family = AF_INET;
    a.sin_port = htons(LINK_PORT);
    a.sin_addr.s_addr = INADDR_ANY;
    if (bind(ls, (struct sockaddr *)&a, sizeof(a)) != 0 || listen(ls, 2) != 0) { close(ls); svcSleepThread(2000000000LL); return; }

    LightLock_Lock(&g_inputLock);
    g_udp = socket(AF_INET, SOCK_DGRAM, 0);
    memset(&g_irAddr, 0, sizeof(g_irAddr));
    g_irAddr.sin_family = AF_INET;
    g_irAddr.sin_port = htons(IR_PORT);
    g_irAddr.sin_addr.s_addr = gethostid();
    g_netUp = true;
    LightLock_Unlock(&g_inputLock);

    u64 nextWifiCheck = osGetTime() + WIFI_CHECK_MS;
    while (!g_exit && !g_sleepRequested)
    {
        u64 now = osGetTime();
        if (now >= nextWifiCheck)
        {
            nextWifiCheck = now + WIFI_CHECK_MS;
            u32 wifi = 0;
            if (R_FAILED(ACU_GetWifiStatus(&wifi)) || wifi == 0) break;        // Wi-Fi went away: restart the network
            if ((u32)gethostid() != g_irAddr.sin_addr.s_addr) break;          // new address (reconnected to Wi-Fi)
        }
        if (g_client >= 0 && now - g_lastRequest > CLIENT_IDLE_MS) dropClient();   // the computer went silent

        struct pollfd fds[2] = { { ls, POLLIN, 0 }, { g_client, POLLIN, 0 } };
        int n = g_client >= 0 ? 2 : 1;
        int pr = poll(fds, n, 100);
        if (pr < 0) break;
        if (fds[0].revents & POLLIN)
        {
            int c = accept(ls, NULL, NULL);
            if (c >= 0)
            {
                if (g_client >= 0) dropClient();   // the newest computer wins
                g_client = c;
                g_lastRequest = osGetTime();
            }
        }
        if (n == 2 && (fds[1].revents & (POLLIN | POLLHUP | POLLERR)) && !serveRequest(g_client))
            dropClient();
        if (fds[0].revents & (POLLERR | POLLHUP)) break;  // Wi-Fi went away
    }

    dropClient();
    LightLock_Lock(&g_inputLock);
    g_netUp = false;
    if (g_udp >= 0) close(g_udp);
    g_udp = -1;
    LightLock_Unlock(&g_inputLock);
    close(ls);
}

static void networkThread(void *arg)
{
    (void)arg;
    while (!g_exit)
    {
        u32 wifi = 0;
        if (g_sleepRequested || R_FAILED(ACU_GetWifiStatus(&wifi)) || wifi == 0)
        {
            svcSleepThread(1000 * 1000 * 1000LL);
            continue;
        }
        if (R_FAILED(socInit(g_socBuf, SOC_SIZE)))
        {
            svcSleepThread(2000 * 1000 * 1000LL);
            continue;
        }
        serve();
        socExit();
    }
}

/* ------------------------------------------------------------------ notifications (sleep / termination) */
static void onSleepNotification(u32 id)
{
    if (R_FAILED(ptmSysmInit())) return;
    s32 ack = ptmSysmGetNotificationAckValue(id);
    switch (id)
    {
        case PTMNOTIFID_SLEEP_REQUESTED:
            // keep the 3DS awake while ShinyForge is connected (closing the lid would stop a hunt)
            if (g_client >= 0 && g_denySleep) PTMSYSM_ReplyToSleepQuery(true);
            else { g_sleepRequested = true; PTMSYSM_ReplyToSleepQuery(false); }
            break;
        case PTMNOTIFID_GOING_TO_SLEEP:
        case PTMNOTIFID_SLEEP_ALLOWED:
            g_sleepRequested = true;
            for (int i = 0; i < 50 && g_netUp; i++) svcSleepThread(20 * 1000 * 1000LL); // let the network close
            PTMSYSM_NotifySleepPreparationComplete(ack);
            break;
        case PTMNOTIFID_FULLY_WAKING_UP:
        case PTMNOTIFID_HALF_AWAKE:
            PTMSYSM_NotifySleepPreparationComplete(ack);
            break;
        case PTMNOTIFID_SLEEP_DENIED:
        case PTMNOTIFID_FULLY_AWAKE:
            g_sleepRequested = false;
            break;
        default:
            break;
    }
    ptmSysmExit();
}

int main(void)
{
    LightLock_Init(&g_inputLock);
    LightLock_Init(&g_memLock);
    memcpy(g_state, NEUTRAL, 20);
    // Anything missing at startup: exit quietly. A crash screen here would only cost the user a reboot, but there's no
    // reason to show one - the launcher then says "Started, but it stopped again".
    if (!g_acOk) return 0;
    g_socBuf = memalign(0x1000, SOC_SIZE);
    if (!g_socBuf) return 0;

    Handle sem;
    if (R_FAILED(srvEnableNotification(&sem))) return 0;
    static const u32 notifs[] = { 0x100, PTMNOTIFID_SLEEP_REQUESTED, PTMNOTIFID_SLEEP_DENIED, PTMNOTIFID_SLEEP_ALLOWED,
                                  PTMNOTIFID_GOING_TO_SLEEP, PTMNOTIFID_FULLY_WAKING_UP, PTMNOTIFID_FULLY_AWAKE,
                                  PTMNOTIFID_HALF_AWAKE };
    for (u32 i = 0; i < sizeof(notifs) / sizeof(notifs[0]); i++) srvSubscribe(notifs[i]);

    Thread net = threadCreate(networkThread, NULL, 0x2000, 0x30, -2, false);
    Thread input = threadCreate(inputThread, NULL, 0x2000, 0x2C, -2, false);
    if (!net || !input)
    {
        g_exit = true;
        if (net) threadJoin(net, 3000000000LL);
        if (input) threadJoin(input, 1000000000LL);
        return 0;
    }

    while (!g_exit)
    {
        if (R_FAILED(svcWaitSynchronization(sem, -1LL))) break;
        u32 id = 0;
        if (R_FAILED(srvReceiveNotification(&id))) continue;
        if (id == 0x100) g_exit = true;    // terminate (pm / shutdown)
        else onSleepNotification(id);
    }

    g_exit = true;
    threadJoin(net, 3000000000LL);
    threadJoin(input, 1000000000LL);
    return 0;
}
