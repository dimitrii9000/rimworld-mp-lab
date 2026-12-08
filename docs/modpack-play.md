# Play the modpack

How to play a large RimWorld modpack in [Multiplayer](https://github.com/rwmt/Multiplayer) once it's
built: the rules for a session, the checklist before each game, and what to do on a desync or a
freeze. It assumes a Windows PC and an Apple Silicon Mac playing together; the Mac notes are in
[section 6](#6-the-mac). That's how our own pack is played (**Real play**).

If you haven't built the pack yet, start with [modpack-building.md](modpack-building.md). For the
PC and Mac pair (setup, file checks, network and a cross test with the lab), see
[windows-and-mac.md](windows-and-mac.md).

Before your first game, your sync-fix mod needs the fixes in
[Fixes every pack needs](modpack-building.md#fixes-every-pack-needs), including the two a Mac needs.
After that, this guide is only about playing. Terms and evidence tags are in the
[README](../README.md#terms).

When a desync happens, [desync-hunting.md](desync-hunting.md) takes you from the saved files to a
cause. [lab-reference.md](lab-reference.md) has the lab commands, such as the slow-call profiler, and
[modpack-translations-and-logs.md](modpack-translations-and-logs.md) covers the start-up error log.

## Rules during a session

A few rules hold for every session:

- Both computers run the same files and the same settings. Don't update mods or change mod settings
  on one machine only; update both at the same time, between sessions.
- If a mismatch window opens on join, don't click "Connect anyway". Find the difference first.
- Don't rebuild or copy your sync-fix mod while a game is loading or running (see
  [After a rebuild of your sync-fix mod](modpack-building.md#after-a-rebuild-of-your-sync-fix-mod)).
- Don't restart during play. Keep a list of problems and fix several of them together after the
  session. Restart only when the game can't continue, and tell the other player before you close it.

## 1. Choose the host

Let the machine with more RAM host. A host that runs short of RAM starts swapping, and then the game
keeps stopping for both players (**Real play**, **Lab**).

We learned this in our first game, which a 16 GB Mac hosted. It used 3.3 of its 4 GB of swap, with
about 8 GB of compressed memory (**Real play**). In a lab run, the Mac host had single frames of 71
and 422 seconds (**Lab**). So we recommend hosting from the PC, which had about twice the RAM.

On the Mac, close the browser and other large programs before you play.

### Why the slower computer sets the speed

The slowest player sets the game speed for both of you (**Lab**). At speed 3, Multiplayer moves the
game 6 ticks for each frame. Each player reports their frame time to the server, which paces
everyone to the slowest player. So at 30 frames per second on the slowest machine, the game runs at
about 180 ticks per second. In a big colony the game is limited by one CPU core, which is why the
total CPU load can look low even when the game is slow.

### Server settings

Use the settings the lab tested:

- Async time: off.
- Multifaction: off.
- Arbiter: off, which is the default. The arbiter is a third game instance: it costs RAM and adds a
  freeze at each join point.
- LAN or direct connection: whichever your network needs.

## 2. Before-game checklist

[windows-and-mac.md](windows-and-mac.md#checklist-before-a-session) explains the Mac items of this
list in more detail.

Both computers:

- [ ] Same game version. Compare `Version.txt` in the game folder.
- [ ] Same DLC files. Update DLCs through Steam on both machines.
- [ ] Same mod files: the hash lists of all mod files are equal on both machines, with 0 differences
  (`hash_mods.py`, see below).
- [ ] Same `ModsConfig.xml`, with the same mods in the same order.
- [ ] Same frozen mod configs.
- [ ] Multiplayer is the original Workshop build.

Setup:

- [ ] Each player has a different player name in the Multiplayer settings. Two equal names may be
  refused.
- [ ] Both machines are on the same network, or the host's port is open.
- [ ] The host's firewall lets the game in. When the PC hosts, that's Windows Firewall; when the Mac
  hosts, macOS must accept incoming connections for RimWorld.
- [ ] The Mac runs the native macOS build of the game (see [The Mac](#6-the-mac)).
- [ ] Large programs are closed on the machine with less RAM.

The host:

- [ ] Load the colony. For a new colony, start it in single player and wait for the map. To continue
  a Multiplayer game, load its save from the `MpReplays` folder.
- [ ] Open the menu and host a server.

On join:

- [ ] No "Files match: False" and no window that says the mod settings differ. If one shows up, stop
  and find the difference (see [Rules during a session](#rules-during-a-session)).

To make the hash lists, run `hash_mods.py` on each machine and compare the two lists on either
machine. On the PC, run it from the repo folder. On the Mac, copy that one file over and run it with
`python3`; it needs Python 3.9 or newer, so the `python3` of macOS is fine. It writes paths in the
same form on Windows and macOS, so the lists compare cleanly (details in
[windows-and-mac.md](windows-and-mac.md#check-that-the-files-match)):

```text
python -X utf8 lab\tools\hash_mods.py list "<Steam library>\steamapps\common\RimWorld\Mods" --out pc.txt
python3 -X utf8 hash_mods.py list /Applications/RimWorld.app/Mods --out mac.txt
python -X utf8 lab\tools\hash_mods.py compare pc.txt mac.txt
```

`compare` prints the files that exist on one side only or differ, and exits with 1 when anything
differs. Hash every mod, not only the ones you changed. We once updated only our own mods, and 16
third-party mods on the Mac stayed on old versions (**Real play**).

In the first session after a pack update, save more often.

## 3. When a desync happens

Multiplayer opens a desync window on the client that sees the desync. When it happens:

1. Don't close the game.
2. Wait about 10 seconds. Multiplayer writes the desync report about 5 seconds after the window opens.
3. Optionally, click **Save** in the desync window to save a replay of the game.
4. Click **Try resync** in the desync window. The client rejoins.
5. Write down what each player did just before the desync.
6. After the session, collect the files listed in
   [Collect logs from both computers](#8-collect-logs-from-both-computers): the desync report, the
   replay, the host's last autosave and both logs. Copy both `Player.log` files before anyone starts
   the game again, because the game keeps only the last two.

Then follow [desync-hunting.md](desync-hunting.md). A desync report from the Mac has no stack traces,
but the one from the Windows PC still has them (see [6.1](#61-desync-traces-on-arm)).

## 4. Rejoin

Rejoin in the game first: it's much faster than restarting a large pack.

A rejoin loads the save from the last join point and simulates the ticks since then again, faster
than real time (see [Rejoin](../README.md#terms)). Rejoins are also where many desyncs start,
because the client replays those ticks right after a fresh load, while the host ran them only once.
Caches that the game doesn't reset on load, state that a mod doesn't save, and work on background
threads all show up only then ([desync-causes.md](desync-causes.md) has the details). If a desync
follows a rejoin, write that down for whoever fixes the pack.

The checked Multiplayer version also has three join and rejoin bugs with tested fix patterns. Your
sync-fix mod needs them, in every player's game (see
[Fixes every pack needs](modpack-building.md#fixes-every-pack-needs)).

Restart only when the same desync comes back at every join. We had this with a Hospitality guest
cache that differed between the host and the joining player. The desync came back as long as guests
were on the map. That kind of desync needs a fix in your sync-fix mod (see
[desync-causes.md, section 7](desync-causes.md#7-static-state-that-survives-a-reload)). So stop the
session, keep the files from [section 8](#8-collect-logs-from-both-computers), and fix it before you
play on.

## 5. Freezes and their causes

A freeze stops the game for both players. To find the cause of a new one, run the host alone in the
lab on your newest save, with the slow-call profiler on (see
[lab-reference.md](lab-reference.md#performance)).

### 5.1 Vehicle Framework world path grid

**Symptom:** the game freezes for both players once per in-game day, and longer after a load.

**Cause** (**Code**, the freeze measured in the **Lab**): once a day, Vehicle Framework recalculates
its world path grid for every vehicle type and every world tile. In single player it does this on a
background thread. In Multiplayer, that result would arrive after a different number of ticks on
each machine, which is a desync. So a sync-fix mod has to run the work inside the tick on every
machine, and that's the freeze. [desync-causes.md, section 13](desync-causes.md#13-threads-and-real-time)
explains the thread mechanism.

**What to do** (in your sync-fix mod): run the recalculation on all CPU cores inside the same tick,
and check that its result equals the original code's result. Follow the rules for a speed rewrite in
[modpack-building.md](modpack-building.md#6-a-separate-sync-fix-mod-for-fixes). Our fix removed the
daily freeze and kept the results bit-identical (**Lab**, on a real colony save). In our colony the
daily freeze went from 8.1 to 0.14 seconds, and from 17 to 0.37 seconds after a load. A 70,000-tick
run with a host and a client had 0 desyncs.

### 5.2 Host autosave

**Symptom:** a freeze for both players when the host autosaves, which is once per in-game day by
default.

**Cause** (**Code**, measured in the **Lab**): the autosave runs inside a "long event" on the host.
While the host is in a long event, the server freezes the game for all players. Inside that event,
Multiplayer builds the save in memory and then compresses it into a zip file on disk.

**What to do** (in your sync-fix mod): write the zip file in the background after the game
continues. Building the save in memory still pauses everyone, so the freeze gets shorter but doesn't
go away (**Lab**). In our colony it went from about 1.9 to about 1.6 seconds.

### 5.3 Other freezes

| Freeze | Cause | What to do |
|---|---|---|
| The game stops often. | The host doesn't have enough RAM. | Let the machine with more RAM host (see [section 1](#1-choose-the-host)). |
| A short pause, sometimes. | A storyteller event starts. | Nothing. This is normal. |
| The game hangs while it loads, after the line "Player's username" in the log. | The Windows WMI service hangs: Multiplayer asks Unity for a device id, and Unity asks WMI (**Lab**). | Restart Windows. |

Dubs Performance Analyzer is a debug tool: keep its debug log off, and don't open its window in a
Multiplayer game.

## 6. The Mac

On an Apple Silicon Mac, use the native macOS build of the game. CrossOver couldn't run our pack
(**Lab**; details in [What works](windows-and-mac.md#what-works)).

During play, that's most of what the Mac player needs: the native build, the browser and other large
programs closed, and the notes below. The fixes, the setup and the cross test with the lab are in
[windows-and-mac.md](windows-and-mac.md).

### 6.1 Desync traces on ARM

Multiplayer's desync traces fail on an ARM64 processor (see
[desync-causes.md, section 14](desync-causes.md#14-exceptions-on-one-computer-only)). Without a fix, the
pack doesn't work in Multiplayer on an Apple Silicon Mac (**Lab**). The fix turns these traces off on
ARM64 only, and Multiplayer still compares random states, maps and commands (see
[The two fixes a Mac needs](windows-and-mac.md#the-two-fixes-a-mac-needs)).

So a desync report from the Mac has no stack traces, while a report from the Windows PC still has
them.

With that fix, a Mac host and a Windows client ran 30,000 and 120,000 ticks over the network.
Every state snapshot matched on both sides: 0 desyncs (**Lab**).

### 6.2 The `MpMacCompatibility` window

On ARM processors, the Multiplayer server browser opens a message box that shows only the key
`MpMacCompatibility`. The Workshop build has no text for that key in any language. The box warns
about the trace problem from [6.1](#61-desync-traces-on-arm), and the player has to close it each
time. A sync-fix mod can close it right after it opens (**Code**). That fix is optional, and we
haven't seen it run on a Mac yet.

### 6.3 Settings files

Windows and macOS write settings files with different line endings. Without the line-ending fix in
your sync-fix mod, every join shows a false "mod settings differ" window. See
[modpack-building.md](modpack-building.md#43-line-endings-between-windows-and-macos).

## 7. Do not restart during play

A large pack takes many minutes to load, for both players. So keep a list of problems and fix them
together after the session, as [Rules during a session](#rules-during-a-session) says.

## 8. Collect logs from both computers

After a session with a problem, collect these files from both machines. This is the one list of files
to keep for each desync.

**Warning:** The game moves `Player.log` to `Player-prev.log` at the next start, and one more start
deletes it. Copy the logs before you start the game again.

| File | Where | Why |
|---|---|---|
| `Player.log`, `Player-prev.log` | Both computers (paths below) | Errors and exceptions on each side. |
| Desync report (`.zip`) | `MpDesyncs` | Traces and state of both sides at the desync. |
| Replay (`.zip`) | `MpReplays` | The game and the commands. The lab can play it again. |
| Last host autosave (`Autosave-N.zip`) | `MpReplays` on the host | A start point for a lab run near the desync. |

The folders are in these places:

| File | Windows | macOS |
|---|---|---|
| `Player.log`, `Player-prev.log` | `%USERPROFILE%\AppData\LocalLow\Ludeon Studios\RimWorld by Ludeon Studios\` | `~/Library/Logs/Ludeon Studios/RimWorld by Ludeon Studios/` |
| `MpDesyncs\` | next to `Config` | next to `Config` |
| `MpReplays\` | next to `Config` | next to `Config` |
| `Config\` | `%USERPROFILE%\AppData\LocalLow\Ludeon Studios\RimWorld by Ludeon Studios\Config` | `~/Library/Application Support/RimWorld/Config` |

For each problem, also write down:

- the in-game date and time, or the tick;
- which player saw it, host or client;
- what each player did just before;
- a screenshot of any error window or mismatch window.

For a mod mismatch, also send `ModsConfig.xml` and a hash list of the `Mods` folder (from
`hash_mods.py`, see [section 2](#2-before-game-checklist)) from both computers.

### Checklist after a session with a problem

- [ ] `Player.log` from both computers, copied before the next start.
- [ ] The desync report from `MpDesyncs`.
- [ ] The replay from `MpReplays`.
- [ ] The last host autosave from `MpReplays` on the host.
- [ ] Notes: time, player, actions.
