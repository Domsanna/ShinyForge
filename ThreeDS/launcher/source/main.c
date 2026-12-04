/*
 * ShinyForge Link launcher (Homebrew Launcher app). Starts the ShinyForge Link sysmodule so ShinyForge can control
 * this 3DS over Wi-Fi, then returns to the Homebrew Launcher. Run it once after every boot.
 *
 * The sysmodule is not installed: Luma3DS's loader reads it from /luma/sysmodules/000401300F5F0102.cxi when Luma's
 * "Enable loading external FIRMs and modules" option is on. Nothing is launched unless that option is on and the file
 * is there, because without them Luma's loader would fall back to the system and could crash (see sflink/Makefile).
 * Copyright (C) 2026 ShinyForge contributors. GPL-3.0-or-later.
 */
#include <3ds.h>
#include <stdio.h>
#include <string.h>

#define SFLINK_TID   0x000401300F5F0102ULL   /* must end in 02: Luma's pm panics on other sysmodule ids */
#define SFLINK_CXI   "sdmc:/luma/sysmodules/000401300F5F0102.cxi"
#define LUMA_CFG_EXT_MODULES 1               /* bit of Luma's config: "Enable loading external FIRMs and modules" */

static bool linkRunning(void)
{
    u32 pids[0x40];
    s32 n = 0;
    if (R_FAILED(svcGetProcessList(&n, pids, 0x40))) return false;
    for (s32 i = 0; i < n; i++)
    {
        Handle h;
        if (R_FAILED(svcOpenProcess(&h, pids[i]))) continue;
        s64 tid = 0;
        svcGetProcessInfo(&tid, h, 0x10001);
        svcCloseHandle(h);
        if ((u64)tid == SFLINK_TID) return true;
    }
    return false;
}

/* Luma3DS version as major * 100 + minor, or -1 when this isn't Luma3DS (its kernel extension answers 0x10000). */
static int lumaVersion(void)
{
    s64 v = 0;
    if (R_FAILED(svcGetSystemInfo(&v, 0x10000, 0))) return -1;
    return (int)(((u32)v >> 24) * 100 + (((u32)v >> 16) & 0xFF));
}

/* 1 = on, 0 = off, -1 = couldn't tell (not Luma, or a Luma that doesn't expose it) */
static int externalModulesOn(void)
{
    s64 cfg = 0;
    if (R_FAILED(svcGetSystemInfo(&cfg, 0x10000, 3))) return -1;
    return (cfg >> LUMA_CFG_EXT_MODULES) & 1;
}

static bool cxiPresent(void)
{
    FILE *f = fopen(SFLINK_CXI, "rb");
    if (!f) return false;
    fclose(f);
    return true;
}

/* Returns true when it is safe to ask pm to start the Link; prints why not otherwise. */
static bool readyToStart(void)
{
    if (!cxiPresent())
    {
        printf("ShinyForge Link isn't on the SD card.\nCopy luma/sysmodules/000401300F5F0102.cxi\n"
               "(ShinyForge: 3DS controller ->\n\"Put ShinyForge Link on the SD card...\").\n");
        return false;
    }
    // Luma's loader reads /luma/sysmodules/<title id>.cxi since 13.0; older ones would look for an installed title.
    int luma = lumaVersion();
    if (luma < 0)
    {
        printf("This isn't Luma3DS (or a very old one).\nShinyForge Link needs Luma3DS 13.0\nor newer. Nothing was started.\n");
        return false;
    }
    if (luma < 1300)
    {
        printf("Luma3DS %d.%d is too old - ShinyForge\nLink needs 13.0 or newer. Update Luma\n(boot.firm). Nothing was started.\n",
               luma / 100, luma % 100);
        return false;
    }
    int ext = externalModulesOn();
    if (ext < 0)
    {
        printf("Couldn't read Luma's settings, so\nnothing was started (to be safe).\nCheck that \"Enable loading external\nFIRMs and modules\" is on.\n");
        return false;
    }
    if (ext == 0)
    {
        printf("Turn on this Luma3DS option first:\n"
               "  \"Enable loading external FIRMs\n   and modules\"\n"
               "Hold SELECT while turning the 3DS on\nto open Luma's settings, tick it,\npress START to save.\n");
        return false;
    }
    return true;
}

static Result startLink(void)
{
    FS_ProgramInfo info = { 0 };
    info.programId = SFLINK_TID;
    info.mediaType = MEDIATYPE_NAND;
    return PMAPP_LaunchTitle(&info, 0);
}

static void tryStart(void)
{
    if (!readyToStart()) return;
    Result r = startLink();
    if (R_FAILED(r))
    {
        printf("Couldn't start ShinyForge Link\n(0x%08lX).\n", r);
        return;
    }
    for (int i = 0; i < 20 && !linkRunning(); i++) svcSleepThread(100000000LL);
    printf(linkRunning() ? "Started. ShinyForge can now connect\n(TCP port 4960).\n" : "Started, but it stopped again.\n");
}

int main(void)
{
    gfxInitDefault();
    consoleInit(GFX_TOP, NULL);
    printf("\x1b[1;1HShinyForge Link\n===============\n\n");

    Result r = pmAppInit();
    if (R_FAILED(r))
        printf("Couldn't open pm:app (0x%08lX).\nIs this Luma3DS?\n", r);
    else if (linkRunning())
        printf("ShinyForge Link is already running.\n");
    else
        tryStart();

    printf("\nFor buttons: Rosalina menu (L+Down+Select)\n-> InputRedirection must be on.\n"
           "For the lid: ShinyForge keeps the 3DS awake\nwhile it is connected.\n\n"
           "A: start   X: stop   START: exit\n");

    while (aptMainLoop())
    {
        hidScanInput();
        u32 k = hidKeysDown();
        if (k & KEY_START) break;
        if ((k & KEY_A) && R_SUCCEEDED(r))
        {
            if (linkRunning()) printf("Already running.\n");
            else tryStart();
        }
        if ((k & KEY_X) && R_SUCCEEDED(r))
        {
            Result s = PMAPP_TerminateTitle(SFLINK_TID, 2000000000LL);
            printf(R_SUCCEEDED(s) ? "Stopped.\n" : "Stop failed (0x%08lX).\n", s);
        }
        gfxFlushBuffers();
        gfxSwapBuffers();
        gspWaitForVBlank();
    }

    if (R_SUCCEEDED(r)) pmAppExit();
    gfxExit();
    return 0;
}
