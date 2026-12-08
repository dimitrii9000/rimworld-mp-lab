# Desync hunting

This guide takes a desync from a real game to a cause that's reproduced, fixed and proven. It also
covers how to judge long lab runs and when to stop hunting.

It's for whoever looks after the pack's stability: a modder, a player who reads code, or an LLM agent
working for one of them. You don't need the lab to start. Steps 1 to 3, `desync_diff.py` (section 2)
and the static audits (section 10) need only the players' files and Python 3.10 or newer. From step 4
on you need the lab, a separate copy of the game on a Windows PC (see
[What you need](lab-reference.md#what-you-need)).

The known causes and their fixes live in [desync-causes.md](desync-causes.md), and the tool details
in [lab-reference.md](lab-reference.md). Here we just say which tool to reach for and when. Terms are
in the [README](../README.md#terms).

## Contents

- [The loop](#the-loop)
- [1. Collect evidence from a real game](#1-collect-evidence-from-a-real-game)
- [2. Read the desync report](#2-read-the-desync-report)
- [3. Name the candidate mechanisms](#3-name-the-candidate-mechanisms)
- [4. Reproduce in the lab](#4-reproduce-in-the-lab)
- [5. Soak runs with bot fuzzing](#5-soak-runs-with-bot-fuzzing)
- [6. Forced rejoins](#6-forced-rejoins)
- [7. State snapshots and diffs](#7-state-snapshots-and-diffs)
- [8. Trace archives and opinion dumps](#8-trace-archives-and-opinion-dumps)
- [9. Bisect the mod list](#9-bisect-the-mod-list)
- [10. Static audits](#10-static-audits)
- [11. Prove the cause](#11-prove-the-cause)
- [12. Judge a long run](#12-judge-a-long-run)
- [13. Expected noise and lab-only failures](#13-expected-noise-and-lab-only-failures)
- [14. When to stop](#14-when-to-stop)

## The loop

The workflow has nine steps, and the step numbers aren't section numbers: each step links to the
sections that cover it. Sections 1 to 4, 11, 12 and 14 walk through the steps in order. Sections 5
to 10 and 13 are the toolbox, the techniques you reach for inside steps 4 to 8.

1. Collect the evidence from the real game ([section 1](#1-collect-evidence-from-a-real-game)).
2. Read the desync report and find the first differing trace
   ([section 2](#2-read-the-desync-report)).
3. Name the candidate mechanisms ([section 3](#3-name-the-candidate-mechanisms)).
4. Reproduce the desync in the lab, on a copy of the real save if possible
   ([section 4](#4-reproduce-in-the-lab); tools in sections 5, 6 and 9).
5. Locate the first divergence with snapshots, self-comparison and trace dumps (sections
   [6](#6-forced-rejoins), [7](#7-state-snapshots-and-diffs) and
   [8](#8-trace-archives-and-opinion-dumps)).
6. Write the fix, using the fix pattern in [desync-causes.md](desync-causes.md) and a switch that
   turns it off ([section 11](#11-prove-the-cause)).
7. Prove the fix with a control run ([section 11](#11-prove-the-cause)).
8. Run the regression soaks on several seeds ([section 12](#12-judge-a-long-run); lab-only noise in
   [section 13](#13-expected-noise-and-lab-only-failures)).
9. Install the fix for the players, play and collect again
   ([section 14](#14-when-to-stop) and [modpack-play.md](modpack-play.md)).

Many causes never reach step 1. Soak runs (section 5) and static audits (section 10) find most of
them before the players do.

## 1. Collect evidence from a real game

Collect the files in [modpack-play.md, section 8](modpack-play.md#8-collect-logs-from-both-computers)
from both computers: the logs, the desync report, the replay, the host's last autosave and the
`Config` folder. The `Config` folder also holds the active mod list (`ModsConfig.xml`), which the lab
profile must match.

Ask the players what they did just before the desync, and which map each of them was looking at.

Tell the players to wait about 10 seconds before they click "Try resync" (see
[modpack-play.md](modpack-play.md#3-when-a-desync-happens)). An early click can lose the report.

## 2. Read the desync report

Start with `lab/tools/desync_diff.py`. It needs only Python, no lab and no game. From the repository
root, run it on the report zip or on its unpacked folder:

```powershell
python -X utf8 lab/tools/desync_diff.py <path>\MpDesyncs\Desync-00.zip
```

It prints the report summary and the first trace that differs between the host and the local side,
with both stacks. It also prints a signature of the top game frames, which groups desyncs across
runs. An optional second argument sets how many matching entries before the divergence it shows
(default 3). To see it work before you have a report of your own, run it on the test fixture
`lab/tools/tests/fixtures/desync_report`. The output starts like this (stacks shortened):

```text
###Tick Data###
Arbiter Connected And Playing|||False
Last Valid Tick - Local|||2821
Last Valid Tick - Arbiter|||False
###Version Data###

FIRST DIVERGENCE at trace #1 (tick 2941 local / 2941 host)
  local: 3434 MonitorLizard16620 HostBot's faction 23 747624631934863
  host : 3434 MonitorLizard16620 HostBot's faction 23 747620336967567
  local signature: Verse.AI.ThinkNode_PrioritySorter.TryIssueJobPackage <- Verse.AI.Pawn_JobTracker.DetermineNextJob
  host  signature: Verse.AI.ThinkNode_PrioritySorter.TryIssueJobPackage <- Verse.AI.Pawn_JobTracker.DetermineNextJob

--- local stack ---
at Verse.Rand.Range (int,int) [0x00017] in <61e4173561894da49d210260257b5097>:0
at Verse.AI.ThinkNode_PrioritySorter.TryIssueJobPackage (Verse.Pawn,Verse.AI.JobIssueParams) [0x0015b] in <...>:0
...
```

Two other endings are possible. "Host traces are not available" means the report has no host traces,
so the tool prints the local first desynced trace instead (see section 8). "No trace entry differs
within the common range" means the desync is in the random states of commands, or outside the traced
window.

Next, read the message type.

- "Wrong random state on map N" points at map simulation.
- A world state message points at world objects, world pawns or caravans.
- "Random state from commands doesn't match" points at commands, for example their order after a
  join.
- "Trace hashes don't match" with equal random states points at a shared ID counter or a different
  call stack.

**With a Mac in the session.** A Mac needs a fix that turns Multiplayer's desync traces off on ARM
(see [The two fixes a Mac needs](windows-and-mac.md#the-two-fixes-a-mac-needs)). When one side has no
traces, Multiplayer skips the trace comparison. So in a session between a PC and a Mac, "Trace hashes
don't match" can't fire, and a report from the Mac has no stacks. The Windows side's report still has
its own traces. Lean on the message type and on the lab's state snapshots (section 7).

Search both `Player.log` files for exceptions that only one side has. An exception inside a tick on
one peer cuts that step short. Look especially for exceptions with `Rand` in the stack.

The first differing trace shows where the difference became visible, which is rarely where it
started. Ask what state that roll read, and work backwards from there.

## 3. Name the candidate mechanisms

Rule out different files first. Every player must have a byte-identical copy of the pack, including
`Config` (see
[desync-causes.md, section 16](desync-causes.md#16-mod-settings-configs-and-builds-that-differ-between-computers)).
Compare both machines' files as in [Check that the files match](windows-and-mac.md#check-that-the-files-match).

Then answer these questions. Each "yes" points at sections of [desync-causes.md](desync-causes.md).

1. Did a player click something just before? (sections 4, 5, 6, 12)
2. Did a join, a rejoin or a load happen before? (sections 7, 8, 9, 17)
3. Did the players look at different maps? (section 3)
4. Was a tab, an inspect pane or an alert open on one side? (section 1)
5. Does one log have an exception that the other doesn't? (section 14)
6. Do the players have different frame rates, CPUs or operating systems? (sections 2, 13, 14, 16)
7. Is the difference only in an ID counter? (section 12)

Write down every candidate, and don't stop at the first plausible one.

## 4. Reproduce in the lab

The entry point is `Run-LabTest.ps1`. To reproduce a real desync:

1. Use the same mod profile as the players.
2. Load a copy of the host's save (`-Load`), and use the players' `Config` folder (`-ConfigDir`).
3. Repeat what the players did, with a scenario (`-Scenario`) or the bot.
4. Turn on snapshots (`-StateDump`) from the start.
5. Repeat the run. Many desyncs are rare or depend on timing.

To hunt without a real report, start a new colony with a fixed seed (`-Seed`) and the test kit
(`-Kit`). Each seed places the kit in a different order, so several seeds together cover the pack.

Scenarios drive one feature through the same synced paths a player uses. The list is in
[lab-reference.md](lab-reference.md#scenarios).

Some things only a human does well. For those, `Run-Play.ps1` starts a recording session: you play the
client yourself, and the harness records windows, clicks, gizmos, IDs that interface code takes, and
errors with stacks.

**Warning:** Never rebuild or replace a mod DLL while a lab run loads, joins or rejoins. The peers then
load different files, and you get "Mod mismatch" or a fake desync (see
[lab-reference.md](lab-reference.md#warnings)).

**Example.** One real desync came from opening the Numbers table. The lab reproduced it on a copy of
the real save (see
[desync-causes.md, section 12](desync-causes.md#12-shared-id-counters-used-by-interface-code)).

## 5. Soak runs with bot fuzzing

A soak run plays one colony for a long time while bots click. Turn on fuzzing with `-Fuzz`.

The bot selects a random player thing and presses the gizmo it has pressed least often. If a float
menu opens, the bot picks a random enabled option.

The bot logs every click with the origin method of the gizmo. Two detectors flag unsynced actions
right away, before any desync:

- `FUZZ-NOCMD`: the click sent no command and opened no window or targeter.
- `FUZZ-NOCMD TOGGLE-FLIPPED`: a toggle changed its state without a command. This is strong
  evidence of an unsynced action.

Review every new `FUZZ-NOCMD` origin. Most are interface-only, for example copy, select or go to
owner, but some are real bugs (see
[desync-causes.md, section 4](desync-causes.md#4-unsynced-player-actions)).

The settings that matter:

- **Mod gizmos only, or all gizmos (`-FuzzModOnly`).** Use both. Fuzzing vanilla gizmos found a bug
  in Multiplayer itself (see
  [desync-causes.md, section 12](desync-causes.md#12-shared-id-counters-used-by-interface-code)).
- **Frame and view path (`-MapUpdate`).** The host and the clients run the map update code like a
  real player. Each gets its own camera, zoom, frame rate, frame-time jitter and current map. Bugs
  from sections 1, 2 and 3 of [desync-causes.md](desync-causes.md) then become desyncs.
- **Two clients and the arbiter.** More peers give more independent comparisons.

Know the bot's limits. It doesn't use designators or targeting commands, doesn't click on the world
map, and doesn't click inside most windows. It also doesn't click while a client catches up after a
rejoin, because such a click reaches the server many seconds late. Cover those paths with scenarios
or with code reading.

## 6. Forced rejoins

A rejoin tests whether save and load give the same game. Use `-ForceRejoin` with a list of tick
marks at which client 1 rejoins. Add `-Rejoin` so that a client also rejoins after a desync and the
run continues.

After a rejoin, the client resimulates the ticks since the last join point (see
[Terms](../README.md#terms)). If the session before the rejoin and the resimulation differ, one of
three things happened: some state wasn't saved, was re-rolled on load, or survived the reload in a
static field.

The harness compares each client session's opinions with the opinions of its resimulation after the
next rejoin. It logs a mismatch as `SELFDIFF MISMATCH` with the timer. This self-comparison finds
causes that never reach the host.

Place rejoins in the middle of long activities, for example fishing, medical treatment, a caravan
on the road or a lesson. Several causes in [desync-causes.md](desync-causes.md) were state that
exists only during such an activity.

**Warning:** On plain Multiplayer, a forced rejoin can end in a desync a few hundred ticks later
(**Lab**), with the message "Random state from commands doesn't match". The known causes are vanilla
caches that survive the reload (see
[desync-causes.md, section 7](desync-causes.md#7-static-state-that-survives-a-reload)). Fix them in
your sync-fix mod ([Fixes every pack needs](modpack-building.md#fixes-every-pack-needs)) before you
trust rejoin results.

## 7. State snapshots and diffs

Multiplayer sees a difference only when it changes a random roll or a traced counter. Snapshots see
more.

With `-StateDump N`, every peer writes a plain-text snapshot every N ticks (see
[lab-reference.md](lab-reference.md#state-snapshots)). Each rejoin starts a new session with its own
snapshot files and mood trace lines.

`statediff.py` finds the first tick where two peers differ, or two sessions of one client (see its
`--help`).

With `-StateDump`, the harness also writes a mood trace of every pawn (see
[lab-reference.md](lab-reference.md#mood-trace)).

Choose the interval by the goal:

- a short interval (100 ticks) to locate a divergence;
- a long interval (2,000 ticks or more) for runs over one in-game day and for play sessions.

Snapshots use a lot of disk space (see [lab-reference.md](lab-reference.md#warnings)).

## 8. Trace archives and opinion dumps

Stock Multiplayer keeps the host's traces only while a client opinion still waits for them. During
and after a catch-up, the report then says "Host traces not available".

After a desync, every lab peer writes its full opinion for that timer tick (see
[lab-reference.md](lab-reference.md#opinion-dumps)). Compare two dumps with `desync_trace_diff.py`.

**Example.** Two full dumps found a vanilla cache that survived the reload (see
[desync-causes.md, section 7](desync-causes.md#7-static-state-that-survives-a-reload)).

## 9. Bisect the mod list

A profile is a list of packageIds in load order, and one run uses one profile.

`bisect_make.py` builds a profile from a base list plus a slice of the remaining mods, with their
dependencies. Run short runs with the same seed, fuzzing and rejoins on each slice, and record
"desync" or "clean" for each.

Rules:

- Keep a control profile of Core and Multiplayer only. A desync there is a bug in Multiplayer. We
  reproduced the Multiplayer bug "Command order after a join" with exactly this profile (see
  [desync-causes.md, section 17](desync-causes.md#17-multiplayer-bugs-around-joins-and-rejoins)).
- Bisection finds the set of mods that triggers the desync. It doesn't name the cause, so read the
  code next.
- A trigger can be innocent. In one bisection, two content mods triggered the desync, but it went
  through a storage mod that reset its state on save. After the storage fix, the run was clean with
  both content mods.
- When removing any single mod of a group doesn't help, suspect the shared framework. See
  the Vehicle Framework example in [desync-causes.md, section 13](desync-causes.md#13-threads-and-real-time).

## 10. Static audits

Many causes were found by scanning code before they caused a desync. This needs no lab: the static
analyzer is a Python tool (see
[modpack-building.md, section 1.2](modpack-building.md#12-run-the-static-analyzer)), and the rest is
reading decompiled code. Scan the mod assemblies with the
[checklist at the end of desync-causes.md](desync-causes.md#checklist-for-a-mod-audit). Each hit is a
candidate; read the decompiled code to confirm or drop it.

## 11. Prove the cause

We call a cause proven when all four of these hold:

1. A lab run without the fix shows the failure. It's the same failure as in the report, for example
   the same message, trace signature or log error.
2. The same run with the fix doesn't show it, and passes the point where the failure happened.
3. The mechanism is visible in the code. You can explain each step from the click or the tick to the
   different roll.
4. The fix changes nothing in single player, or the change in single player is intended.

The strongest evidence is a **control run**: build the fix with a command-line flag that turns it off,
then run the same seed and scenario twice, with and without the flag.

```csharp
internal static void Init(Harmony harmony)
{
    if (GenCommandLine.CommandLineArgPassed("mymodnolordfix"))
    {
        Log.Warning("[MyMod] lord fix disabled by command line (lab control run)");
        return;
    }
    // apply the patches
}
```

Pass the flag to the host and the clients with the `-Extra` parameter of `Run-LabTest.ps1`.

**Warning:** Multiplayer starts the arbiter itself, without your command-line arguments. The runners
pass `-Extra` to the arbiter only in an environment variable, and only the harness reads it (see
[lab-reference.md](lab-reference.md#harness-command-line)). If the flag changes which sync handlers are
registered, the arbiter's handler numbers differ from the other peers'. Run such control runs without
the arbiter, or keep the registration outside the flag.

Some causes won't repeat on demand. One message-ID desync depended on 13 seconds of real time, and a
rerun without the fix didn't hit it again. When that happens:

- keep the fix if the code proves the mechanism;
- label the evidence as "Lab", not "Control";
- watch for the same signature in later runs.

Write down the evidence level of every fix. The levels are defined in the
[README](../README.md#evidence-levels).

## 12. Judge a long run

A run is clean only when every item on this list holds.

1. **The host finished the run.** Its `host_summary.txt` has `reason=ticks-done` or
   `reason=scenario-done`.
2. **No desync on any peer.** No `*_events.log` file of any role has a `DESYNC #` line. The one
   exception is an arbiter `DESYNC` line during its catch-up right after it joins, when the clients
   agree (section 13). `Run-LabTest.ps1` copies these lines into `result.txt`.
3. **No desync reports** in any `MpDesyncs` folder of the run.
4. **Snapshots equal.** Count the equal snapshots and all snapshots for every client and the
   arbiter.
5. **Self-comparison clean** after every forced rejoin.
6. **Mood traces equal** on all peers.
7. **State lines equal** on all peers, for every scenario that writes them.
   [lab-reference.md](lab-reference.md#register-it) shows how to compare them.
8. **No new `FUZZ-NOCMD` origin**, or every new origin reviewed.
9. **No new errors in the logs.** Only the known lab-only failures of section 13 are allowed.
10. **The bot was alive.** It clicked during the whole run. An exception in the bot can stop it early.
11. **No scenario failure.** `result.txt` has no `<TAG> FAIL`, `<TAG> tick patch failed` or
    `<prefix> line failed` line. [lab-reference.md](lab-reference.md#the-run-folder) lists the lines
    of `result.txt`.
12. **The scenarios reached their goal**, for example the caravan came home, the road leg was built or
    the animal got into the shuttle.

Report a run with its evidence, for example "0 desyncs over 2.5 in-game days (150,000 ticks) with
fuzzing and two forced rejoins, 74 of 74 snapshots equal". Count game time in in-game days (60,000
ticks = one day).

A single clean run proves little. Run this regression set before you release a pack build. The
commands run from `lab\tools`. Replace `..\profiles\mypack.txt` with your profile, `MyPackMP` with
your sync-fix mod's root namespace, and `<minutes>` with the timeout from step 0.

0. **Measure the speed first.** Do a short run with the same profile and flags as the long one:

   ```powershell
   .\Run-LabTest.ps1 -RunName tps -Profile ..\profiles\mypack.txt -Ticks 12000 -Speed 4 -Arbiter -Kit -Fuzz 0.8 -StateDump 2000 -Port 31600
   ```

   Read `tps=` from the `STATUS` lines of `host_events.log`, and note how long loading took until the
   `INGAME` line. Then set `-TimeoutMin` to the loading time plus `Ticks / tps / 60` (see
   [Timeouts](lab-reference.md#timeouts)). For example, 120,000 ticks at 100 tps take 20 minutes of
   play. Leave a margin, because rejoins and a growing colony slow a run down.

1. **Several seeds with 120,000 ticks, fuzzing on all gizmos and three forced rejoins each.** Repeat
   with other `-Seed` values, each with its own `-RunName` and `-Port`:

   ```powershell
   .\Run-LabTest.ps1 -RunName soak-s1 -Profile ..\profiles\mypack.txt -Seed s1 -Ticks 120000 -Speed 4 -Arbiter -Kit `
     -Fuzz 0.8 -Rejoin -ForceRejoin '30000,60000,90000' -StateDump 2000 -TimeoutMin <minutes> -Port 31600
   ```

   Run the same seeds once more with `-FuzzModOnly` added.

2. **Long runs of 240,000 ticks:**

   ```powershell
   .\Run-LabTest.ps1 -RunName long-s1 -Profile ..\profiles\mypack.txt -Seed s1 -Ticks 240000 -Speed 4 -Arbiter -Kit `
     -Fuzz 0.8 -Rejoin -ForceRejoin '60000,120000,180000' -StateDump 2000 -TimeoutMin <minutes> -Port 31610
   ```

3. **Runs in `-MapUpdate` mode with two clients:**

   ```powershell
   .\Run-LabTest.ps1 -RunName mapupdate-s1 -Profile ..\profiles\mypack.txt -Seed s1 -Ticks 120000 -Clients 2 -MapUpdate `
     -Arbiter -Kit -Fuzz 0.8 -Rejoin -ForceRejoin '40000,80000' -StateDump 2000 -TimeoutMin <minutes> -Port 31620
   ```

4. **Caravan and vehicle runs that complete a full trip.** The run ends with `scenario-done` when the
   caravan is back home. With Vehicle Framework in the pack, the kit spawns vehicles, and the caravan
   takes one. Run it once with the default seat dialog (`-VehMode ui`) and once with `-VehMode auto`:

   ```powershell
   .\Run-LabTest.ps1 -RunName caravan -Profile ..\profiles\mypack.txt -Clients 2 -Kit -Scenario caravan -Ticks 150000 `
     -StateDump 2000 -TimeoutMin <minutes> -Port 31630 -Extra '-labsyncfixns=MyPackMP'
   ```

5. **Runs on copies of the players' real save**, with a copy of their `Config` folder:

   ```powershell
   .\Run-LabTest.ps1 -RunName realsave -Profile ..\profiles\mypack.txt -Load '<LabRoot>\data\saves\colony.zip' `
     -ConfigDir '<LabRoot>\data\players-config' -Ticks 60000 -Speed 4 -Arbiter -Fuzz 0.8 -Rejoin `
     -ForceRejoin '20000,40000' -StateDump 2000 -TimeoutMin <minutes> -Port 31640
   ```

   Here `colony.zip` is a copy of the host's save, and `players-config` a copy of the players'
   `Config` folder. Keep the quotes, because real paths often have spaces.

Run parallel runs in separate PowerShell windows, each with its own `-Port`. How to watch a long run
is in [Watching a long run](lab-reference.md#watching-a-long-run).

Also say what the runs didn't cover, for example seasons, aging, most quests or a late colony.

## 13. Expected noise and lab-only failures

Some failures only happen in the lab, and some lines look alarming but are normal. Learn to recognize
them before you chase them.

| You see | What it is | What to do |
|---|---|---|
| Many `NullReferenceException` errors from `TextureAtlas.TryInsertStatic`, and errors from `UIRootUpdate` and `DrawFieldEdges` | Headless instances have no graphics. These errors raise the `errors` counter. | Ignore them in headless runs. |
| The bot stops clicking because every `GetGizmos` call throws | A null icon without graphics can make every `GetGizmos` call throw. It's not a game bug, but it hides real bugs for the rest of the run. | Check that the bot was alive (section 12, item 10). |
| An exception on the arbiter only | A "make matching grow zone" button threw on the arbiter only, while the host and clients ran it identically. The arbiter is off by default in real play. | The bot skips that button. Check other cases the same way. |
| Snapshot lines that differ but aren't simulation | Local motes have negative IDs, and some frameworks number objects with per-process counters. | The comparison ignores the known cases (see `lab/tools/state_snapshot.py`). |
| Host summary `desyncs=0` in a run without an arbiter | The host sees a desync only when an arbiter plays. Without one, its value is always 0. | Read the clients' summaries and event logs. |
| Client summary `reason=disconnected` | Normal. The host quits first. | Judge the run by the host's `reason=` line. |
| A desync in the `threadedharmonypatch` scenario, or in `threadedharmonypatchwithoutlockfix` | On purpose. Without a sync-fix mod that locks Multiplayer's trace lookup, client 1 desyncs within seconds. The second scenario first removes that fix. | Expected without the lock fix (see [desync-causes.md, section 13](desync-causes.md#13-threads-and-real-time)). |
| A `DESYNC` line on the arbiter right after it joins | While it catches up, the arbiter compares its opinions with the last opinions the server sent with the world data. | Check whether the clients agree. |
| "Trace hashes don't match" in a `-labprof` run | The instrumenting profiler adds stack frames. Only random states count there. | Compare random states only (see [desync-causes.md, section 15](desync-causes.md#15-different-call-paths-into-the-simulation)). |
| "Mod mismatch", or a desync right after you rebuilt something | Mixed builds: a DLL changed while the run loaded (see the warning in section 4). | Run again without touching files. |
| A `FINISH` search that also hits other lines | A search without case matches other words, such as `FinishProject` in a `LATEGAME` line. | Search with `Select-String host_events.log -CaseSensitive -Pattern '\] FINISH '`. |
| Desyncs after forced rejoins on a fresh pack | Real, and known: vanilla caches that survive the reload, and Multiplayer's rejoin bugs (see section 6). | Add [Fixes every pack needs](modpack-building.md#fixes-every-pack-needs) first. |
| "Random state from commands doesn't match" a few seconds after a join or a rejoin | The command-order fix is missing, or is in only one of the games (see [desync-causes.md, section 17](desync-causes.md#17-multiplayer-bugs-around-joins-and-rejoins)). | Put the fix in the host's and every client's game. |
| Bot filters that miss in another language | Filters that compare English labels don't match in other languages. | Compare translation keys. |
| A run that stalls although the game is fine | The run stalled, not the game: a scenario waits for a caravan the bot cancelled, the PC went to sleep, or a parallel run changed shared mod links while another run loaded. | Fix the setup and run again. |

Signs of a real bug:

- the code shows the mechanism;
- the failure also happens on a copy of a real save, or with graphics;
- two independent peers (a client and the arbiter) both differ from the host.

Don't dismiss a difference because it showed up only on the arbiter. A mood difference that the
arbiter showed twice was the same real bug as a desync on a client (the mood alert cause).

## 14. When to stop

Don't stop while a known difference is unexplained. That includes differences Multiplayer didn't
report, and differences that went away after a few hundred ticks. One such "harmless" mood
difference was the trace of a real desync.

Stop hunting a pack version when:

1. every desync from real play and from the lab has a named cause;
2. every cause has a fix with a recorded evidence level;
3. the regression set (section 12) passes on all seeds with the final build;
4. every `FUZZ-NOCMD` origin is reviewed;
5. runs on a copy of the players' real save pass.

Then install the build for the players, play, and collect the next reports. Each new mod or mod
update starts the loop again for that mod.
