using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Steamworks;

// Downloads many Steam Workshop items of RimWorld (app id 294100) through the running Steam client of the logged-in user.
// Steamworks API: https://partner.steamgames.com/doc/api/ISteamUGC
// Usage: WsFetch.exe <idsFile|id...> [--timeout-min N]   (ids file: one id per line, text after the id is ignored)
//        WsFetch.exe --dlc                               (lists the RimWorld DLC and whether this account owns them)
// Prints one line per item: "<id> OK <path> | <size> | <timestamp>" or "<id> FAIL <reason>".
static class Program
{
    const int DefaultTimeoutMinutes = 30, PollMs = 250, PendingLineEveryPolls = 40, MaxDlcNameChars = 512, MaxPathChars = 4096;

    static int Main(string[] args)
    {
        if (!SteamAPI.Init()) { Console.WriteLine("SteamAPI.Init failed (is Steam running and steam_appid.txt=294100 present?)"); return 2; }
        try
        {
            if (args.Length == 1 && args[0] == "--dlc") { ListDlc(); return 0; }
            var ids = ReadIds(args, out int timeoutMinutes);
            var pending = StartDownloads(ids);
            WaitForDownloads(pending, DateTime.UtcNow.AddMinutes(timeoutMinutes));
            foreach (var id in pending) Console.WriteLine($"{id} FAIL timeout state={SteamUGC.GetItemState(new PublishedFileId_t(id))}");
            return pending.Count == 0 ? 0 : 1;
        }
        finally { SteamAPI.Shutdown(); }
    }

    static void ListDlc()
    {
        int count = SteamApps.GetDLCCount();
        for (int i = 0; i < count; i++)
        {
            if (SteamApps.BGetDLCDataByIndex(i, out AppId_t app, out bool available, out string name, MaxDlcNameChars))
                Console.WriteLine($"{app.m_AppId} | {name} | owned={SteamApps.BIsSubscribedApp(app)} | installed={SteamApps.BIsDlcInstalled(app)}");
        }
    }

    // Returns the distinct ids of the arguments: ids, and ids files. lab/tools/analyze_mods.py reads the same ids file
    // format. Both split a line at white space and '|' and take the first part.
    static List<ulong> ReadIds(string[] args, out int timeoutMinutes)
    {
        timeoutMinutes = DefaultTimeoutMinutes;
        var ids = new List<ulong>();
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--timeout-min") { timeoutMinutes = int.Parse(args[++i]); continue; }
            if (File.Exists(args[i]))
                ids.AddRange(File.ReadAllLines(args[i]).Select(l => l.Trim()).Where(l => l.Length > 0 && char.IsDigit(l[0])).Select(l => ulong.Parse(l.Split(' ', '\t', '|')[0])));
            else ids.Add(ulong.Parse(args[i]));
        }
        return ids.Distinct().ToList();
    }

    // Reports the items that are ready and starts a download of each other item. Returns the ids that download.
    static HashSet<ulong> StartDownloads(List<ulong> ids)
    {
        var pending = new HashSet<ulong>();
        foreach (var id in ids)
        {
            var item = new PublishedFileId_t(id);
            if (IsItemReady(SteamUGC.GetItemState(item))) { Report(item); continue; }
            if (SteamUGC.DownloadItem(item, true)) pending.Add(id);
            else Console.WriteLine($"{id} FAIL DownloadItem=false");
        }
        return pending;
    }

    // Removes each item from pending when its download is done, until none is left or the deadline passes.
    static void WaitForDownloads(HashSet<ulong> pending, DateTime deadline)
    {
        int polls = 0;
        while (pending.Count > 0 && DateTime.UtcNow < deadline)
        {
            SteamAPI.RunCallbacks();
            foreach (var id in pending.ToList())
            {
                var item = new PublishedFileId_t(id);
                if (!IsItemReady(SteamUGC.GetItemState(item))) continue;
                Report(item);
                pending.Remove(id);
            }
            if (++polls % PendingLineEveryPolls == 0) Console.WriteLine($"# pending {pending.Count}");
            Thread.Sleep(PollMs);
        }
    }

    // An item is ready when it is installed and neither downloads nor waits for an update.
    static bool IsItemReady(uint itemState)
    {
        const uint busy = (uint)(EItemState.k_EItemStateDownloading | EItemState.k_EItemStateDownloadPending | EItemState.k_EItemStateNeedsUpdate);
        return (itemState & (uint)EItemState.k_EItemStateInstalled) != 0 && (itemState & busy) == 0;
    }

    static void Report(PublishedFileId_t item)
    {
        bool ok = SteamUGC.GetItemInstallInfo(item, out ulong size, out string path, MaxPathChars, out uint timestamp);
        Console.WriteLine(ok ? $"{item.m_PublishedFileId} OK {path} | {size} | {timestamp}" : $"{item.m_PublishedFileId} FAIL noinstallinfo");
    }
}
