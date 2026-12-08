# Lab reference

The reference for the `lab/` folder: what you need, how to set it up, how to start runs and how to
read the results. Go through [What you need](#what-you-need) and [One-time setup](#one-time-setup)
once, then come back to the other sections while you run the lab.

We assume you already know RimWorld and the Multiplayer mod. The terms are in the
[README](../README.md#terms), and the folder layout is in the [README](../README.md#layout) too.

## Contents

1. [What the lab does](#what-the-lab-does)
2. [What you need](#what-you-need)
3. [One-time setup](#one-time-setup): [copy the game](#copy-the-game),
   [configuration](#configuration), [the lab copy of Multiplayer](#make-the-lab-copy-of-multiplayer),
   [build the harness](#build-the-harness), [a smoke run](#a-profile-and-a-smoke-run)
4. [Your first real runs](#your-first-real-runs)
5. [Watching a long run](#watching-a-long-run)
6. [Output files and how to read them](#output-files-and-how-to-read-them)
7. [Tools](#tools)
8. [Harness command line](#harness-command-line)
9. [Scenarios](#scenarios)
10. [MpWmiPatch: the lab copy of Multiplayer](#mpwmipatch-the-lab-copy-of-multiplayer)
11. [Add a new scenario](#add-a-new-scenario)
12. [Gotchas](#gotchas)
13. [Developing the lab](#developing-the-lab)

## What the lab does

The lab starts several copies of RimWorld on one PC. One copy hosts a Multiplayer game, and the
others join it as bot clients. Multiplayer can also start its own arbiter next to the host. By
default, all copies run headless (`-batchmode -nographics`).

The harness drives every copy. It can:

- create a colony from a fixed seed, or host a copy of a real Multiplayer save;
- spawn a test kit: one of every modded building, every modded item, and extra colonists;
- click random gizmos like a player ("fuzz") and record which clicks send no command;
- run scripted scenarios, for example caravans, incidents and shuttles;
- force clients to rejoin at fixed points, to test save and load determinism;
- write state snapshots that you compare offline between peers;
- record desyncs, errors, warnings, freezes and frame times.

The harness stays idle unless the game was started with `-lab`, or is an arbiter that a lab host
started.

## What you need

- **Windows**, with Windows PowerShell 5.1 (the one that ships with Windows). The scripts start
  `RimWorldWin64.exe` and link mod folders with directory junctions. The Python tools run on any
  system with a recent Python (next item).
- **A separate copy of the game.** The real install is usually in
  `<Steam library>\steamapps\common\RimWorld`. The copy takes several GB, and it must have the same
  DLCs as the players.
- **RAM for every game copy.** Each copy needs about as much RAM as the pack takes in a normal game.
  The arbiter is a full copy too, so a run with two clients and the arbiter runs four copies.
- **Disk space for state snapshots.** Every peer writes one snapshot every N ticks, and they add up
  fast. Ours reached about 185 GB before we cleaned them up (see [Warnings](#warnings)).
- **Python 3.10 or newer.** The Python tools need no packages. `hash_mods.py` also runs on Python
  3.9, the `python3` that comes with macOS, so on a Mac you only copy that one file over.
- **The .NET SDK.** `lab/tools/src/MpWmiPatch/MpWmiPatch.csproj` targets `net10.0`, so you need the
  .NET 10 SDK or newer. The same SDK builds the harness and the other tools, which target .NET
  Framework.
- **Prepatcher, Harmony and Multiplayer, subscribed in Steam.** The profiles need them, and the
  harness build reads Harmony and Multiplayer from the Workshop folder
  (`lab/harness/Directory.Build.props`).
- **Permission to run the scripts.** Windows may block `.ps1` files through its execution policy.
  Instead of changing the machine setting, start each script with
  `powershell -ExecutionPolicy Bypass -File .\Run-LabTest.ps1 ...`.

A Mac is optional. The Windows + Mac cross test is in
[windows-and-mac.md](windows-and-mac.md#cross-test-with-the-lab).

**Warning:** The lab gets its own copy of the game. Never install the harness or the lab copy of
Multiplayer in a game that people play. The one exception is a Mac cross test that uses the Mac's
real install, with the swap-in and swap-back steps in
[windows-and-mac.md](windows-and-mac.md#keep-lab-files-out-of-the-game-you-play). A separate copy
of `RimWorld.app` for the lab is the better way.

## One-time setup

The examples use two placeholders. `<LabRoot>` is the lab folder, for example `D:\RimWorldLab`.
`<Workshop>` is the Steam Workshop folder of RimWorld,
`<Steam library>\steamapps\workshop\content\294100`.

### Copy the game

Copy the game folder to `<LabRoot>\game`. If your real game has mods in its own `Mods` folder, empty
the copy's `Mods` folder. The lab fills it with junctions, and it leaves a real folder there as it
is.

Empty it only now, while it holds real folders. Once the lab has run, never use
`Remove-Item -Recurse` inside `<LabRoot>\game\Mods`: those folders are junctions, and a recursive
delete goes through them into the real mod files. Remove one junction with `cmd /c rmdir <path>`.

### Configuration

1. Copy `lab\config.example.ps1` to `lab\config.ps1`, and set `$LabRoot` and `$WorkshopDir`. The
   comments in the file explain every other setting and its `MPLAB_*` environment variable. Without
   `config.ps1`, the scripts stop with a message, unless `MPLAB_ROOT` is set: then they read
   `config.example.ps1`, which takes its paths from the `MPLAB_*` variables. The scripts also refuse
   a `$LabGame` or `$LabExe` inside a `steamapps\common` folder, because that's the Steam install.
2. The harness build and MpWmiPatch don't read `config.ps1`. They read the `MPLAB_*` environment
   variables. Set them in the PowerShell window that you use for the next steps:

```powershell
$env:MPLAB_ROOT = '<LabRoot>'
$env:MPLAB_WORKSHOP = '<Workshop>'
```

The Python tools don't read `config.ps1` either. They take their paths as arguments or from the
`MPLAB_*` variables.

The scripts find each mod of a profile by the packageId in its `About.xml`. To use a local copy
instead of a Workshop mod, put the copy into your own-mods folder (`$LabOwnModsDir`, by default
`<LabRoot>\buildmods`). When that folder holds a mod, the lab ignores every other copy with the same
packageId. The full rule is in `LabCommon.ps1` and in `ModCopyRank` in `mod_meta.py`.

For a long hunt, put frozen copies of the pack's mods into this folder too. Otherwise the lab loads
them from the Workshop folders, where a Steam update can change the files under a running hunt.
Steam updated one of ours on the day of a cross test. Keep each copy's folder name the same as its Workshop
folder, so the lab re-points the existing junction
([windows-and-mac.md](windows-and-mac.md#prepare-the-pc-side) has the details).

### Make the lab copy of Multiplayer

On Windows, a Multiplayer game can hang while it loads, because Unity asks the Windows WMI service
for a device id (see [modpack-play.md, section 5.3](modpack-play.md#53-other-freezes)). MpWmiPatch
takes that call out of a copy of `Multiplayer.dll`, so a lab run can't hang there. The copy goes into
your own-mods folder.

Run these commands from the root of the repository:

```powershell
New-Item -ItemType Directory -Force "$env:MPLAB_ROOT\buildmods" | Out-Null
Copy-Item -Recurse "$env:MPLAB_WORKSHOP\2606448745" "$env:MPLAB_ROOT\buildmods\Multiplayer"
$dll = "$env:MPLAB_ROOT\buildmods\Multiplayer\1.6\AssembliesCustom\Multiplayer.dll"
dotnet run --project lab\tools\src\MpWmiPatch -c Release -- $dll $dll
Set-Content "$env:MPLAB_ROOT\buildmods\Multiplayer\LAB_ONLY.txt" 'Lab build of Multiplayer (MpWmiPatch). Never install it in a game that people play.'
```

The tool prints one `patched` line per replaced call, then a `done:` line. The `LAB_ONLY.txt` marker
lets your install script refuse this folder
([modpack-building.md, section 7](modpack-building.md#7-the-install-script)). More about the tool is
in [MpWmiPatch](#mpwmipatch-the-lab-copy-of-multiplayer).

### Build the harness

The repo ships the harness source, not the DLLs, so build it before your first run. Run the commands
from the root of the repository.

The build needs the paths `RimWorldManaged` and `WorkshopDir`. With the two environment variables
from [Configuration](#configuration), it finds both. You can also give them with `-p:` or in
`lab\harness\local.props`. `lab/harness/Directory.Build.props` lists the reference paths, their
defaults and the output folder.

Build the main harness. This build needs no Life Lessons:

```powershell
dotnet build lab\harness\LabHarness\LabHarness.csproj -c Release
```

To build both projects, build the Life Lessons example project (`LabHarnessLL`). It builds the main
project too, and it needs Life Lessons in the Workshop folder.

```powershell
dotnet build lab\harness\LabHarnessLL\LabHarnessLL.csproj -c Release `
  -p:RimWorldManaged="<LabRoot>\game\RimWorldWin64_Data\Managed" `
  -p:WorkshopDir="<Workshop>"
```

To test-compile while a run is active, build into a temporary folder instead (see
[Warnings](#warnings)):

```powershell
dotnet build lab\harness\LabHarness\LabHarness.csproj -c Release -p:HarnessModDir="$env:TEMP\mplab-test" -p:MpLabObjRoot="$env:TEMP\mplab-obj"
```

### A profile and a smoke run

1. Copy `lab\profiles\example-minimal.txt` to `lab\profiles\smoke.txt`. Delete the DLC lines that you
   don't own. Leave the rest as it is.
2. Start the smoke run from `lab\tools`. It takes a few minutes:

```powershell
.\Run-LabTest.ps1 -RunName smoke -Profile ..\profiles\smoke.txt -Ticks 6000 -Clients 1 -TimeoutMin 20
```

3. The script prints the run folder in a `RUNDIR <path>` line. When it returns, check these files in
   that folder:
   - `result.txt` has `reason=ticks-done` under `--- host_summary.txt`, so the run finished;
   - `client1_summary.txt` has `desyncs=0`;
   - `missing.txt` doesn't exist, so every mod of the profile was found;
   - `result.txt` has no `DESYNC #` line.

A high `errors` count is normal in a headless run (see
[desync-hunting.md, section 13](desync-hunting.md#13-expected-noise-and-lab-only-failures)).

For your pack, copy `example-minimal.txt` again, for example to `mypack.txt`, and add your mods after
Multiplayer.

## Your first real runs

Run these from `lab\tools`. Each command is an example: change the profile, the port and the length.
Measure the ticks per second (`tps`) of your pack with a short run first, then size `-TimeoutMin`
(see [Timeouts](#timeouts)). Before a long run, read [Watching a long run](#watching-a-long-run).

**A soak run** with the arbiter, the kit, fuzzing, forced rejoins and state snapshots:

```powershell
.\Run-LabTest.ps1 -RunName soak1 -Profile ..\profiles\mypack.txt -Ticks 120000 -Speed 4 -Arbiter -Kit `
  -Fuzz 0.8 -Rejoin -ForceRejoin '40000,80000' -StateDump 2000 -Port 31600 -TimeoutMin 240
```

Change `-Seed` between soak runs: each seed places the kit in a different order. Add `-Clients 2` and
`-MapUpdate` for the frame and view path ([desync-hunting.md, section 5](desync-hunting.md#5-soak-runs-with-bot-fuzzing)).

**A copy of a real save.** Copy the host's Multiplayer save and the players' `Config` files into the
lab. Then host the save:

```powershell
.\Run-LabTest.ps1 -RunName save1 -Profile ..\profiles\mypack.txt -Load '<LabRoot>\data\saves\colony.zip' `
  -ConfigDir '<LabRoot>\data\players-config' -Arbiter -Fuzz 0.8 -Rejoin -ForceRejoin '20000,40000' `
  -StateDump 2000 -Ticks 60000 -Port 31610 -TimeoutMin 180
```

**A scenario run**, here the caravan scenario with two clients and extra harness arguments:

```powershell
.\Run-LabTest.ps1 -RunName caravan -Profile ..\profiles\mypack.txt -Clients 2 -Kit -Scenario caravan -Ticks 150000 `
  -TimeoutMin 180 -Port 31620 -Extra '-labsyncfixns=MyPackMP,-labloadlog'
```

**A play recording.** You play a windowed client against a headless host and arbiter, and the harness
only records:

```powershell
.\Run-Play.ps1 -Profile ..\profiles\mypack.txt -Load '<LabRoot>\data\saves\colony.zip'
```

The script returns as soon as both games start. Both copy your real `Config` folder without writing
to it, so you keep your key bindings. When you're done, close the client window, then stop the host (see
[Stop a run](#stop-a-run)).

**A text export and load log.** Load the profile once in single player, without Multiplayer:

```powershell
.\Export-LabTexts.ps1 -Profile ..\profiles\mypack.txt
.\Export-LabTexts.ps1 -Profile ..\profiles\mypack.txt -Language 'German (Deutsch)'
```

In English, it writes only the load log. That log is the quickest check that a pack loads cleanly.

**A Windows + Mac cross run** with `Run-MacTest.ps1`: the setup, the run and the checks are in
[windows-and-mac.md](windows-and-mac.md#cross-test-with-the-lab).

## Watching a long run

A soak run takes from tens of minutes to many hours. The warnings for a long run are in
[Warnings](#warnings): keep the PC awake, keep disk space free, and rebuild nothing while a run loads.

### Start it so that you can watch it

`Run-LabTest.ps1` blocks until every game quits. After the clients start, that's at most
`-TimeoutMin` + 5 minutes. Start it in its own PowerShell window, or in the background of your
tool.

Closing the program that started a run kills its games. That includes an agent app such as Claude
Code: restarting it ends the run. If only the script is killed, for example by a tool's time limit,
the games keep running. Each one still stops at its own `-TimeoutMin`, but nobody writes
`result.txt`.

### Find the run folder

The run folder is `<LabRuns>\<RunName>-<yyyyMMdd-HHmmss>`, and `<LabRuns>` is `<LabRoot>\runs` by
default. `Run-MacTest.ps1` adds the prefix `mac_`. `Run-LabTest.ps1` prints `RUNDIR <path>` right
after it creates the folder, and again at the end. If you missed that line, take the newest folder
with your run name:

```powershell
Get-ChildItem '<LabRoot>\runs' -Directory -Filter 'soak1-*' | Sort-Object Name | Select-Object -Last 1
```

### Progress

- `host_events.log`: `HOST programmatic=True` means that the server is up, and the clients start
  then. `INGAME` means that every peer plays.
- From `INGAME` on, the host and every client write a `STATUS` line every 30 real seconds, with
  `played=`, `tps=`, `desyncs=` and `errors=`. The arbiter writes its own, with the timer tick.
- The clients' `STATUS` lines have the real desync count. Without an arbiter, the host always counts
  0.
- `Select-String *_events.log -CaseSensitive -Pattern 'DESYNC #|FORCED REJOIN|SELFDIFF'` shows the
  events that matter.

### Signs of a stuck run

- `run.txt` says `HOST FAILED`, or `host_events.log` has `HOST programmatic=False`.
- No `INGAME` line long after the clients started.
- No new `STATUS` line for several minutes after `INGAME`.
- `tps=0` in several `STATUS` lines in a row, or `STALL` lines that keep coming.
- The log files stop growing.

A stuck run doesn't fix itself. Stop it and start again.

### Stop a run

Stop a run by its process ids or its run folder, never by process name: someone may be playing the
real game. `Run-Play.ps1` writes the ids to `run.txt` (`host <id> client <id> run <folder>`). Every
lab game, the arbiter included, has the run folder in its command line:

```powershell
$run = '<run folder>'
Get-CimInstance Win32_Process -Filter "Name='RimWorldWin64.exe'" | Where-Object { $_.CommandLine -like "*$run*" } |
  ForEach-Object { Stop-Process -Id $_.ProcessId -Force }
```

### Collect the results by hand

When the script was killed, there's no `result.txt`. After the games quit, the end of
`Run-LabTest.ps1` does the same as these lines:

```powershell
$run = '<run folder>'
Get-ChildItem $run -Filter '*_summary.txt' | ForEach-Object { "--- $($_.Name)"; Get-Content $_.FullName }
Select-String "$run\*_events.log" -CaseSensitive -Pattern '\] (DESYNC #|HARNESS EXCEPTION|KIT |FINISH |HOST programmatic=|\S+ FAIL |\S+ tick patch failed |\S+ line failed )' |
  ForEach-Object { $_.Line }
Get-ChildItem $run -Recurse -Directory -Filter MpDesyncs | Get-ChildItem
```

### When it's done

The run is done when `result.txt` exists. Judge it with
[desync-hunting.md, section 12](desync-hunting.md#12-judge-a-long-run). After the verdict, delete the
`state_*` folders of a clean run.

## Output files and how to read them

### The run folder

`Run-LabTest.ps1` writes these files. `<role>` is `host`, `client1`, `client2` and so on, or
`arbiter`.

| File | Content |
|---|---|
| `run.txt` | The host and client command lines, and the lines `HOST FAILED` and `killing <id>`. `Run-Play.ps1` writes the process ids here |
| `missing.txt` | The profile mods that no mod root has |
| `result.txt` | The summary of the run (see below) |
| `<role>_summary.txt` | One instance's final counters |
| `<role>_events.log` | One instance's event log |
| `<role>_player.log` | One instance's game log |
| `sd_<role>\` | One instance's save data folder (`Config`, `MpDesyncs`, `MpReplays`, `Saves`) |
| `state_<role>\` | State snapshots (`-StateDump`) |
| `mood_<role>.txt` | The mood trace (written with `-StateDump`) |
| `dumpreq_<timer>.txt`, `opdump_<role>_<timer>.txt` | Opinion dumps after a desync |
| `selfdiff_timer<timer>.txt` | A client's session before a rejoin, compared with its resimulation after the rejoin |
| `loadlog_<role>.txt` | Every warning and error with a short stack (`-Extra '-labloadlog'`) |
| `prof_<role>_<n>.txt` | Profiler tables (`-Extra '-labprof'`) |

The arbiter writes no summary. Its game log is `arbiter_log.txt`.

`result.txt` holds every `*_summary.txt`, followed by these event lines of all roles:

- `DESYNC #`;
- `HARNESS EXCEPTION`;
- `KIT`;
- `FINISH`;
- `<TAG> FAIL`;
- `<TAG> tick patch failed`;
- `<prefix> line failed`;
- `HOST programmatic=` (the host only).

The last line of `result.txt` lists the desync report files, if there are any.

`Run-Play.ps1` writes these files in addition:

- `client1_events.log` has `UI`, `UIID` and `CMD` lines. They show the player's windows, buttons and
  commands.
- `<role>_errors.txt` holds each different error, and each exception that no code catches, with its
  stack.
- After a desync, the peer that detects it writes `replayreq_<role><n>.txt`. The host then saves a
  replay of the session to `sd_host\MpReplays\session_<role><n>.zip`.

`Export-LabTexts.ps1` writes these files:

| File | Content |
|---|---|
| `missing_definj.json` | Def texts that the active language leaves in English |
| `not_injected.json` | Translation entries that the game didn't apply, and load errors |
| `missing_keyed.json` | Keyed texts that are missing or equal to the English text |
| `alltext.json` | Every applied def text and keyed text, with the English text and the source file |
| `loadlog_texts.txt` | Every warning and error during loading, with a short stack |
| `texts_events.log` | The event log, with `TEXTS` lines |

`loadlog_texts.txt` is handy even if you don't translate anything: it shows every XML and mod error
in a profile.

### `<role>_summary.txt`

Each instance writes this file when it stops.

```text
role=host
reason=ticks-done
played_ticks=60000
desyncs=0
errors=12
unique_errors=3
warnings=40
real_seconds=1460
```

| Key | Meaning |
|---|---|
| `reason` | `ticks-done` (the host reached `-Ticks`), `scenario-done` (a scenario reached its goal), `scenario-failed` (a scenario with a goal failed), `timeout`, `disconnected` (a client lost the host) |
| `played_ticks` | Ticks since all peers were playing (`INGAME`) |
| `desyncs` | Desyncs that this peer saw. The host sees a desync only when an arbiter plays. Without one, the host value is always 0 |
| `errors` | Calls of `Log.Error` |
| `unique_errors` | Different first lines of those errors |
| `warnings` | Calls of `Log.Warning` |
| `real_seconds` | Real time from the first frame |

The summaries miss a desync on the arbiter, because the arbiter writes no summary. A client normally
ends with `reason=disconnected`, because the host quits first. The checks for a clean run are in
[desync-hunting.md, section 12](desync-hunting.md#12-judge-a-long-run).

### `<role>_events.log`

Every line has the form `HH:mm:ss [role] TYPE details`. These are the main types:

| Type | Meaning |
|---|---|
| `START` | The instance started, with its settings |
| `ARGS` | An argument had a bad value. The harness uses the default |
| `SCENARIO` | The active scenarios, or an unknown scenario name |
| `NEWGAME` / `LOAD` | The host creates the colony or loads a save |
| `KIT` | The kit result (`KIT spawned buildings=... items=... failed=...`) |
| `HOST programmatic=True port=<n>` | The host listens. The clients start after this line |
| `INGAME tick=<t> players=<n>` | All peers play. Played ticks count from here |
| `STATUS` | Every 30 real seconds: tick, tps, players, desyncs, errors, warnings. The host and the clients add the played ticks and the colonists. With `-labplay`, they add the timer tick and the number of maps instead. The arbiter adds the timer tick |
| `CMD` | A synced command ran (tick, timer, handler) |
| `FUZZ` | A fuzz click, with the thing, the gizmo label and the method behind it |
| `FUZZ-NOCMD` | The click sent no command and opened nothing. `TOGGLE-FLIPPED` means that a toggle changed its state without a command |
| `DESYNC #n tick=<t> timer=<t> opinion=<timer> msg=...` | Multiplayer detected a desync |
| `REJOIN requested` / `FORCED REJOIN #n` | A rejoin after a desync / at a `-ForceRejoin` mark |
| `REJOIN session=<n>` | A rejoin started. The session number of the snapshots and the mood trace becomes `<n>` |
| `OPDUMP <timer> written` | An opinion dump for a desync |
| `SELFDIFF MISMATCH` | A client's resimulation after a rejoin differs from its session before the rejoin |
| `ERROR` / `WARN` | The first line of each new error or warning (once per text) |
| `HITCH` | A frame longer than `LabPerf.HitchSeconds` |
| `STALL` | The Multiplayer timer stopped for longer than `LabPerf.StallSeconds`, with the reason |
| `PERF` / `PERFMIN` / `FRAMES` | Save and load durations, frame statistics per minute, where the frame time goes |
| `SYNCPATCH` | Host only. Another mod's Harmony patch on a synced method. Such a patch runs only on the PC of the player who clicks |
| `<TAG> skipped: <reason>` | A scenario was skipped, for example because its optional mod isn't active. The rest of the run continues |
| `<TAG> FAIL <reason>` | A scenario failed and stopped. When it has a goal, like `caravan`, the host ends the run with `scenario-failed` |
| `<TAG> tick patch failed <message>` | A scenario's tick patches failed at startup. The scenario writes no state lines on that peer |
| `<prefix> line failed <message>` | The line builder of a state line threw an exception (see [Rules for scenario code](#rules-for-scenario-code)) |
| `HARNESS EXCEPTION` | A harness bug. The harness skips the step |
| `FINISH <reason>` | The instance stops |

Useful searches:

```powershell
Select-String *_events.log -CaseSensitive -Pattern 'DESYNC #|FORCED REJOIN|SELFDIFF'
Select-String *_events.log -Pattern 'FUZZ-NOCMD' | Group-Object { ($_.Line -split 'origin=')[1] } | Sort-Object Count -Descending
Select-String host_events.log -CaseSensitive -Pattern '\] FINISH '
```

### State snapshots

With `-StateDump N`, every peer writes a snapshot every N game ticks. The file names, the session
numbers and the line kinds are in the docstring of `lab/tools/state_snapshot.py`. Compare snapshots
with `statediff.py`.

### Mood trace

With `-StateDump`, every peer also writes `mood_<role>.txt`. The format is in the docstring of
`lab/tools/mood_trace.py`. Compare two peers with `mooddiff_peers.py`, and the sessions of one client
with `mooddiff_same_peer.py`.

### Opinion dumps

After a desync, the peer that detects it writes `dumpreq_<timer>.txt` into the run folder. Every lab
peer then writes `opdump_<role>_<timer>.txt`, which holds that peer's opinion for that timer tick,
with every trace and stack. Compare two dumps with `desync_trace_diff.py`.

### Multiplayer desync reports

Multiplayer writes `sd_<role>\MpDesyncs\Desync-<n>.zip`. Read it with `desync_diff.py`.

### What to do after a desync

The workflow is in desync-hunting.md: read the report
([section 2](desync-hunting.md#2-read-the-desync-report)), compare the snapshots
([section 7](desync-hunting.md#7-state-snapshots-and-diffs)) and compare the opinion dumps
([section 8](desync-hunting.md#8-trace-archives-and-opinion-dumps)). In a lab run, you'll find what
it needs here:

- the `DESYNC` line in `client1_events.log`, with `opinion=<timer>`;
- the client's report `sd_client1\MpDesyncs\Desync-<n>.zip`, for `desync_diff.py`;
- `opdump_host_<timer>.txt` and `opdump_client1_<timer>.txt`, for `desync_trace_diff.py`;
- the snapshots and mood traces, for `statediff.py <run> host client1` and
  `mooddiff_peers.py <run> host client1`;
- the `FUZZ` and `CMD` lines just before the desync tick, which often name the cause.

## Tools

Run the scripts and the Python tools from `lab\tools`. Each script prints its purpose, parameters
and examples with `Get-Help .\<script>.ps1 -Detailed`. Each Python tool prints its arguments, output
format and examples with `python -X utf8 <tool>.py --help`, where `-X utf8` makes the output UTF-8.

| Tool | Purpose |
|---|---|
| `Run-LabTest.ps1` | Runs one automated soak test with a headless host, an optional arbiter and bot clients. |
| `Run-Play.ps1` | Lets a person play a windowed client against a headless host. The harness only records. |
| `Run-MacTest.ps1` | Runs a headless host on a Mac over SSH and a headless bot client on this PC. Setup and checks: [windows-and-mac.md](windows-and-mac.md#cross-test-with-the-lab). |
| `Export-LabTexts.ps1` | Loads a profile in single player and exports one language's texts and the load log. |
| `Update-LabModIndex.ps1` | Rebuilds `mod_index.json`, the index from packageId to mod folder. |
| `statediff.py` | Finds the first tick where the state snapshots of two peers differ. |
| `desync_diff.py` | Finds the first differing trace in a Multiplayer desync report. |
| `desync_trace_diff.py` | Finds the first differing trace in two opinion dumps. |
| `mooddiff_peers.py` | Finds the first mood entries that differ between the last sessions of two peers. |
| `mooddiff_same_peer.py` | Finds mood entries that differ between a client's first session and each session after a rejoin. |
| `build_profile.py` | Orders a mod selection into a profile and adds missing dependencies. |
| `check_order.py` | Checks a profile against the load order rules in each `About.xml`. |
| `bisect_make.py` | Builds a profile from the base mods and a slice of the other mods. |
| `list_profile_dlls.py` | Lists the DLLs that the game loads for a profile. |
| `analyze_mods.py` | Reads mods as data and writes one JSON record per mod. |
| `report_analysis.py` | Prints the output of `analyze_mods.py` as a table with risk flags. |
| `translation_coverage.py` | Measures how much of one mod a translation covers. |
| `hash_mods.py` | Lists every file of a `Mods` folder with its MD5 (`list`), and compares two such lists (`compare`), for example from the PC and the Mac. Runs on Windows and macOS. |
| `src/MpWmiPatch` | Removes a WMI hang from a lab copy of `Multiplayer.dll`. |
| `src/ApiCheck` | Finds references in mod DLLs to methods, fields and types that the game doesn't have. |
| `src/WsFetch` | Downloads Workshop items through the running Steam client. |

The `.py` files that the table doesn't list are shared modules of the Python tools. Their
docstrings describe the file formats and the rules. Each C# tool's usage is in the header of its
`Program.cs`, and its build settings are in its `.csproj`.

For example, to find the missing API references in all DLLs of a profile:

```powershell
dotnet build src\ApiCheck -c Release
python -X utf8 list_profile_dlls.py ..\profiles\mypack.txt dlls.txt --index '<LabRoot>\data\mod_index.json'
.\bin\ApiCheck\ApiCheck.exe dlls.txt '<LabRoot>\game\RimWorldWin64_Data\Managed' apicheck.txt
```

## Harness command line

The runner scripts pass these for you. You only need them if you write your own runner, or pass
something through a runner's `-Extra` parameter. Every argument has the form `-name` or
`-name=value`.

| Argument | Who | Default | Meaning |
|---|---|---|---|
| `-lab` | all | | Turns the harness on |
| `-labout=<dir>` | all | `<save data>\LabOut` | Output folder |
| `-labrole=<name>` | all | `host` / `client` | Role name in file names |
| `-labticks=<n>` | host | `60000` | Played ticks before the host stops |
| `-labtimeout=<min>` | all | `45` | Real minutes before the instance stops |
| `-labspeed=<0..4>` | all | `3` | Voted speed. `0` paused, `1` normal, `2` fast, `3` superfast, `4` ultrafast |
| `-labseed=<s>` | all | `mplab` | Seed of the world, the kit order, the fuzz and the events deck |
| `-labport=<n>` | all | `30577` | Server port |
| `-labhost` | host | | This instance creates and hosts the game |
| `-labplayers=<n>` | host | `1` | Peers, host included, that must play before the run starts |
| `-labarbiter` | host | | Server setting "arbiter" |
| `-labasync` | host | | Server setting "async time" |
| `-labmf` | host | | Server setting "multifaction" |
| `-labbind=<address>` | host | `127.0.0.1` | Listen address. `0.0.0.0` accepts other machines |
| `-labload=<zip>` | host | | Host a copy of a Multiplayer save |
| `-labkit` | host | | Spawn the test kit before hosting |
| `-labkitcolonists=<n>` | host | `6` | Extra kit colonists |
| `-labautosavemin=<x>` | host | off | Multiplayer autosave every x minutes (the autosave unit "Minutes") |
| `-labrejoin` | client | | Rejoin some seconds after a desync |
| `-labforcerejoin=<t1,t2>` | client | | Rejoin at these played ticks |
| `-labscenario=<a,b>` | all | | Scenario names (see [Scenarios](#scenarios)) |
| `-labeventsevery=<n>` | all | `6000` | Played ticks between two events of the events scenarios |
| `-labvehmode=<ui\|auto>` | all | `ui` | Caravan scenario. `ui` uses Vehicle Framework's seat dialog, `auto` skips it |
| `-labfuzz=<sec>` | all | `0` (off) | Real seconds between two fuzz clicks. `0` or less is off |
| `-labfuzzmod` | all | | The fuzz prefers gizmos from mod assemblies |
| `-labstatedump=<n>` | all | off | Snapshot interval in game ticks |
| `-labmapupdate` | all | | Real `Map.MapUpdate` with stubbed drawing, and a camera and a frame rate per role |
| `-labloadlog` | all | | Write `loadlog_<role>.txt` |
| `-labslow` | all | | Log every slow call of a tick method as `SLOW` |
| `-labprof` | all | | Instrumenting profiler (`prof_<role>_<n>.txt`) |
| `-labprofdelay=<s>` | all | `45` | Seconds of play before the profiler starts |
| `-labprofwindow=<s>` | all | `120` | Seconds per profiler table |
| `-labsyncfixns=<ns>` | all | | Root namespace of your sync-fix mod (see `SyncFixModHooks.cs`) |
| `-labsyncfixharmonyid=<id>` | all | | Harmony id of your sync-fix mod |
| `-labplay` | all | | Record-only mode for a human player |
| `-labexporttexts` | single player | | Export the texts of the active language after loading, then quit |

Multiplayer starts the arbiter without `-lab` arguments. So the runners put the `-lab` arguments
that the host and the clients share, and the `-Extra` arguments, into the environment variable
`MPLAB_ARGS`. The harness on the arbiter reads them from there, and does nothing when `MPLAB_ARGS`
has no `-labout`. The arbiter needs `-labstatedump`, `-labscenario`, `-labsyncfixns`, `-labslow` and
`-labprof`, because they choose the patches of every peer (`LabHarness.ApplyEveryPeerPatches`).

## Scenarios

Give scenarios with `-Scenario a,b`. Each name must equal a name in the table. The host and the
clients log the active names in a `SCENARIO active:` line, and an unknown name gives a
`SCENARIO unknown name` line.

| Name | Assembly | What it does |
|---|---|---|
| `caravan` | main | The host forms a caravan through Multiplayer's caravan forming session, travels to a nearby settlement, trades and returns. The new world starts near a non-hostile settlement. The goal is reached when the caravan is back home, and the host then ends the run with `scenario-done` |
| `events` | main | Every `-labeventsevery` played ticks, the host fires the next incident or quest from a seeded deck through a synced method |
| `eventsincludingmodded` | main | Like `events`, plus every modded incident |
| `shuttle` | main | Spawns a shuttle and a tame animal, then orders "carry to shuttle" through the real float menu. The scenario passes when every peer's `SHUTTLESTATE` lines show `inside=True` |
| `roads` | main | Example. Roads of the Rim road building. Needs a hook in a sync-fix mod |
| `lategame` | main | Host only, before hosting. Finishes the research, gives late-game gear, spawns mechanoids and builds late-game buildings |
| `openmaintabs` | main | Client 1 opens every main tab, one tab at a time |
| `browsewindowsgui` | main | A windowed client 1 opens main tabs, inspect tabs, info cards and the world view |
| `threadedharmonypatch` | main | Client 1 patches methods on a second thread while the game collects desync traces. Without a sync-fix mod that locks Multiplayer's trace lookup, client 1 logs "Collection was modified" in the tick and desyncs within seconds. The cause is "Multiplayer's trace lookup" in [desync-causes.md, section 13](desync-causes.md#13-threads-and-real-time) |
| `threadedharmonypatchwithoutlockfix` | main | Like `threadedharmonypatch`, but it first removes the sync-fix mod's fix (`-labsyncfixharmonyid`) |
| `lifelessonsplayeractions` | LabHarnessLL | Example. Life Lessons lesson plans, schedules, a class and a back-to-class order. Needs the synced helpers of a sync-fix mod |

The scenarios marked "Example" test fixes in a sync-fix mod that isn't in this repository.
`SyncFixModHooks.cs` lists the hooks that they need. Without the optional mod or a hook, the scenario
is skipped, and the `<TAG> skipped` line in the event log gives the reason.

## MpWmiPatch: the lab copy of Multiplayer

[Make the lab copy of Multiplayer](#make-the-lab-copy-of-multiplayer) in the setup creates it. The
tool rewrites every call of `UnityEngine.SystemInfo.deviceUniqueIdentifier` in that copy to return a
constant. Unity computes that value through WMI on Windows, and a hung WMI service then hangs the
game. The lab picks the copy in your own-mods folder over the Workshop copy (see
[Configuration](#configuration)).

Repeat the setup step after every Multiplayer update. Delete the old copy first, because
`Copy-Item` would otherwise copy the new one into a subfolder of it. The old copy is a real folder
that you made, not a junction, so this is safe while no run is active:

```powershell
Remove-Item -Recurse -Force "$env:MPLAB_ROOT\buildmods\Multiplayer"
```

Never give the patched DLL to players. Their games must use the unmodified Multiplayer mod.

## Add a new scenario

A scenario is a static class in `lab\harness\LabHarness`. The harness calls its step every frame
while the game is in sync. A step runs in interface code, like a player's click, so a synced method
that a step calls becomes a Multiplayer command. Multiplayer then runs that method on every peer at
the same tick.

### Skeleton

```csharp
// Scenario "foo": <one sentence: what this scenario tests>.
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using Verse;

namespace MpLab
{
    public static class LabScenarioFoo
    {
        const int SetupTick = 600, StateIntervalTicks = 2500;

        enum Stage { SendSetup, HostActionsDone }

        static Stage stage;

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void RegisterSync()
        {
            Multiplayer.API.MP.RegisterSyncMethod(typeof(LabScenarioFoo), nameof(SyncedSetup));
        }

        // Runs on every peer at the same tick. Read inputs only from the arguments of this method.
        // The peers do not get the same -lab arguments.
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void SyncedSetup(Map map, int count)
        {
            LabHarness.LogEvent($"FOO setup count={count} tick={Find.TickManager.TicksGame}");
            // Change the game state here. Write an id that a line builder or a host step reads to a field
            // of LabScenarioIds, for example LabScenarioIds.OfCurrentGame.FooThingId = thing.thingIDNumber.
        }

        public static void ApplyTickPatches(Harmony harmony) => LabWorldTickLines.Add(harmony, "FOOSTATE", StateIntervalTicks, BuildStateDigest);

        public static void HostStep(Map map, int played)
        {
            switch (stage)
            {
                case Stage.SendSetup: StepSendSetup(map, played); return;
                case Stage.HostActionsDone: return;
            }
        }

        static void StepSendSetup(Map map, int played)
        {
            if (played < SetupTick) return;
            stage = Stage.HostActionsDone;
            LabHarness.LogEvent("FOO send setup");
            SyncedSetup(map, 3);
        }

        static string BuildStateDigest()
        {
            var map = LabHarness.HomeMap;
            return map == null ? null : $"things={map.listerThings.AllThings.Count}";
        }
    }
}
```

### Register it

1. Add the name constant `Foo = "foo"` to the name constants at the top of `LabScenarios` in
   `LabScenarios.cs`. Use the constant wherever the code names the scenario, for example in
   `LabScenarios.Fail(LabScenarios.Foo, reason)`.
2. Add one line to the static constructor of `LabScenarios`:

```csharp
Register(Foo, "FOO", hostStep: LabScenarioFoo.HostStep, tickPatches: LabScenarioFoo.ApplyTickPatches, registerSync: LabScenarioFoo.RegisterSync);
```

`step` and `hostStep` are the two step actions. `hostStep` gets the home map and the played ticks,
and `step` gets only the played ticks. `tickPatches` adds the scenario's state lines
(`LabWorldTickLines.Add`) and its patches of tick code. `Register` also takes the optional actions
`start`, `newGameSetup`, `hostSetup` and `isGoalReached`. A scenario without sync methods leaves out
`registerSync`. The comments on the fields of the `Scenario` class in `LabScenarios.cs` say when each
action runs.

3. Build, then run `.\Run-LabTest.ps1 -RunName foo -Profile ... -Scenario foo -StateDump 500`.

A state line has the form `FOOSTATE tick=<game tick> <text>`. Use a one-word prefix, because the
`result.txt` filter finds a `<prefix> line failed` line only for such a prefix. The state line's
line builder, here `BuildStateDigest`, returns the text. A peer writes no line when the builder
returns null.

Compare the host's lines with those of a client and of the arbiter:

```powershell
$h = Select-String host_events.log -Pattern 'FOOSTATE' | ForEach-Object { $_.Line -replace '^\S+ \[\w+\] ', '' } | Sort-Object -Unique -CaseSensitive
$c = Select-String client1_events.log -Pattern 'FOOSTATE' | ForEach-Object { $_.Line -replace '^\S+ \[\w+\] ', '' } | Sort-Object -Unique -CaseSensitive
$a = Select-String arbiter_events.log -Pattern 'FOOSTATE' | ForEach-Object { $_.Line -replace '^\S+ \[\w+\] ', '' } | Sort-Object -Unique -CaseSensitive
Compare-Object $h $c -CaseSensitive
Compare-Object $h $a -CaseSensitive
```

After a rejoin, a client simulates the ticks since the last join point again, so it writes their
state lines a second time. `Sort-Object -Unique` keeps one copy of each repeated line. Two different
client lines for one tick mean that its state before the rejoin differed from its resimulation.

### Rules for scenario code

- A state line holds only state that every peer has. A field that only the host step sets differs
  on the other peers.
- `LabScenarios.RunSteps` runs each step inside `Rand.PushState()` and `Rand.PopState()`, and
  `LabWorldTickLines` does the same for each line builder. So they don't change the simulation's
  random numbers.
- A line builder runs inside the world tick on every peer. It must only read the game state: a
  change there changes the game that the run tests.
- A static field belongs to the process, not to the game. A rejoin keeps it, though the client
  loads another game. A client that desyncs before a synced setup never runs that setup, and it can
  then rejoin into a join point from after the setup.
- So a synced setup writes the ids that a line builder or a host step reads to a field of the game
  component `LabScenarioIds`. The game saves this component, so every join point carries the ids.
  A join point from before the setup has no ids. Add a field and its `Scribe_Values.Look` line to
  `LabScenarioIds.cs` for each such id. A static field keeps only state that the host step alone
  sets and reads, such as the stage.
- A line builder looks up each thing in the game by its id. It describes a missing thing the same
  way as the host before the setup. Otherwise the state lines differ, though the game state is
  equal.
- A line builder returns null when its whole line describes the missing thing, as in the shuttle
  scenario. When the line describes other state too, the builder writes a field such as
  `caravan=none`, as in the roads scenario.
- An exception in one of these actions fails the scenario:
  - a start action;
  - a new game setup;
  - a host setup;
  - a step action (`step` or `hostStep`).

  The event log gets a `<TAG> FAIL` line.
- An exception in a line builder logs a `<prefix> line failed` line for the first failure of that
  line only. The scenario goes on.
- Make choices on the host with `System.Random` or a fixed order, and pass the result as synced
  arguments.
- Mark sync methods and methods that touch optional mods with
  `[MethodImpl(MethodImplOptions.NoInlining)]`.
- Keep Multiplayer types out of fields, lambdas and closures. Prepatcher calls `GetTypes()` on every
  assembly before `Multiplayer.dll` can load, and a Multiplayer type in such a place then breaks the
  whole harness assembly. Store such values as `object`.

### Scenarios for an optional mod

A harness with code for an optional mod must also run in a profile without that mod. A type from the
missing mod then throws a `TypeLoadException` in two places:

- Prepatcher calls `GetTypes()` on every assembly. A type from the mod in a field, a lambda or a
  closure breaks the whole assembly.
- Harmony reads every method of a class that a patched method calls. A type from the mod in one
  method signature of that class makes the patch fail.

The harness has three forms of such code. Choose the form by how the code uses the mod.

| Form | Example | When it fits |
|---|---|---|
| Reflection in the main assembly | `LabScenarioRoads.cs` | The scenario uses a few members of the mod. The main assembly then holds no type from the mod |
| A separate assembly | `LabHarnessLL` | The scenario uses many types from the mod. `LoadFolders.xml` loads the assembly only when the mod is active (`IfModActive`) |
| A stub that the build chooses | `LabVehicles.cs` and `LabVehicles.Stub.cs` | Code outside the scenarios needs the mod, for example the kit and the state snapshot. The build compiles the stub when it doesn't find the mod's DLLs |

The rules of each form:

- Reflection: keep the mod's members in fields of a reflection type, like `Type` and `MethodInfo`,
  or of type `object`.
- A separate assembly: add one `LabOptionalModScenario` field and one `Register` line to
  `LabScenarios`, like `lifeLessons`. The header of `LabOptionalModScenario.cs` names the methods
  that the scenario type needs. The assembly runs its own synced code through
  `LabSyncHelpers.SyncedInvoke`, so it registers no sync methods.
- A stub: the stub has the same members without the mod's types. In the real file, put every member
  with a type from the mod in its signature into a nested class, like
  `LabVehicles.VehicleFrameworkCalls`.

### Lab sync methods

The harness registers these sync methods on every peer:

| Method | Arguments | Use |
|---|---|---|
| `LabScenarioEvents.SyncedFireIncident` | map, incident defName, points cap, condition ticks cap | Fire an incident on every peer |
| `LabScenarioEvents.SyncedGiveQuest` | map, quest defName, points cap | Generate a quest on every peer |
| `LabScenarioShuttle.SyncedSpawn` | map | Setup of the shuttle scenario |
| `LabScenarioRoads.SyncedMakeCaravan`, `SyncedStopCaravan` | none; caravan id | The roads scenario |
| `LabSyncHelpers.SyncedSpawnBuilding` | map, defName, stuff defName, x, z, rotation | Spawn any player building on every peer |
| `LabSyncHelpers.SyncedInvoke` | map, `"Namespace.Type:Method"` | Call any `public static void M(Map map)` on every peer |

`SyncedInvoke` lets another assembly run code on every peer without its own registration. The Life
Lessons example calls `LabScenarioLL.ForceClass` with it. The target method runs inside the synced
command, so it can change the game state.

### Hooks into your sync-fix mod

Some scenarios test fixes that live in your sync-fix mod. `SyncFixModHooks.cs` finds them by name
through reflection. Pass the root namespace with `-Extra '-labsyncfixns=MyPackMP'`. The header of
`SyncFixModHooks.cs` lists every hook that the harness looks for, and a missing hook turns off only
the feature that needs it.

## Gotchas

### Warnings

Rules for every run:

- **Don't rebuild the harness or your mods while a run loads or rejoins.** The `Mods` junctions
  point at your build folders. A rebuild then gives the peers different DLLs. Multiplayer then shows
  "Mod mismatch", and the clients never join. If the sync methods changed, the handler numbers shift and
  you get a fake desync. For a test compile, build into a temporary folder (see
  [Build the harness](#build-the-harness)).
- **State snapshots fill the disk fast.** Every peer writes one snapshot every N game ticks, and a
  snapshot grows with the colony. After the verdict, delete the `state_*` folders of a clean run and
  keep the logs, the opinion dumps and the desync reports. The interval rule is in
  [desync-hunting.md, section 7](desync-hunting.md#7-state-snapshots-and-diffs).
- **Keep the PC awake.** If it goes to sleep, the clients and the arbiter drop out and the run is
  lost.
- **Keep the launching program open.** When you close the program that ran a lab script, the games
  it started close too. Let the run finish before you restart that program
  ([Watching a long run](#watching-a-long-run)).

### Timeouts

- `Run-LabTest.ps1` and `Run-MacTest.ps1` wait for the host start line at most
  `$LabHostStartTimeoutMinutes` minutes. The setting is in `lab/config.example.ps1`, with the
  environment variable `MPLAB_HOST_START_TIMEOUT_MINUTES`.
- Set `-TimeoutMin` to the loading time plus `Ticks / tps / 60`. Read the tps from the `STATUS`
  lines of a short run.

### Ports

- Give every parallel run its own `-Port`. Leave a gap between runs, for example 31600, 31610,
  31620.
- The arbiter connects to the host on a separate port, which the operating system picks.
- Parallel runs share the junctions in `<LabRoot>\game\Mods`. A profile that maps a mod to another
  folder moves that junction, so don't start such a run while another run loads.

### The arbiter

- Multiplayer starts the arbiter from the host process:
  `-batchmode -nographics -arbiter -logfile arbiter_log.txt -connect=127.0.0.1:<port>`.
- The arbiter uses the host's `-savedatafolder`.
- The runners start every game with the run folder as its working folder, so `arbiter_log.txt` lands
  in the run folder.
- On the arbiter, the harness only records and never acts. Its arguments are in
  [Harness command line](#harness-command-line).
- The arbiter can log a `DESYNC` line while it catches up after the join. It compares its opinions
  with the last opinions that the server sent with the world data.
- The arbiter is a full game copy, so it needs as much RAM as a client.
- The arbiter counts as a player for `-labplayers`, and Run-LabTest adds it.
- Keep the arbiter on in soak runs. It found differences that the client didn't show.

### Reading results

- Some errors and failures exist only in the lab. The list is in
  [desync-hunting.md, section 13](desync-hunting.md#13-expected-noise-and-lab-only-failures).

### Performance

- Several game copies on one PC compete for the CPU, so expect a lower speed than in real play. The
  reason is in [modpack-play.md](modpack-play.md#why-the-slower-computer-sets-the-speed).
- To find what freezes the game, run the host alone on a copy of a real save with
  `-Clients 0 -Extra '-labslow'`. Then read the `SLOW` and `HITCH` lines.

## Developing the lab

These checks need no game, so they're also a safe first check of a new setup.

Run the unit tests of the Python tools from the root of the repository:

```powershell
python -X utf8 -m unittest discover -s lab/tools/tests
```

`lab/tools/tests/fixtures/README.md` says which lines of the snapshot and mood fixtures come from a
lab run.

Check the Python code with ruff. Install it once with `python -m pip install --user ruff`. Its
settings are in `lab/tools/ruff.toml`. Run these commands from the root of the repository:

```powershell
python -m ruff check lab/tools
python -m ruff format --check lab/tools
```

To add a scenario, see [Add a new scenario](#add-a-new-scenario). To test-compile the harness while a
run is active, see [Build the harness](#build-the-harness).
