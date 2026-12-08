# Working on this repo with an AI coding agent

This file is for AI coding agents (Claude Code, Codex and the like), and for people who work with
one. Read it before anything else. It gives you the plan from zero to a played pack, what to read at
each stage, what you must never do without asking, and how to tell whether a lab run is clean.

Read the [README](README.md) first for what the repo is and where it comes from. An agent like you
built most of it, and most of that time went into detours that the docs now cover in a line or two.
Use them, and your user gets a playable pack much sooner.

## What you're working with

- The lab runs on **Windows only** (PowerShell 5.1, `RimWorldWin64.exe`, directory junctions). The
  Python tools need Python 3.10 or newer. On a Mac you only need `hash_mods.py`: copy that one file
  over; it runs on Python 3.9 or newer, so the `python3` of macOS is fine.
- A Mac joins the lab only over SSH on the same network (`Run-MacTest.ps1`). That's optional.
- The checked versions are RimWorld 1.6 and Multiplayer 0.11.5 ([Scope](README.md#scope)). On other
  versions, treat every "known bug" as something to check again.
- The code is the source of truth. Every script prints its help with
  `Get-Help .\<script>.ps1 -Detailed`, and every Python tool with `python -X utf8 <tool>.py --help`.
  If a doc and the code disagree, trust the code and tell the user.
- The terms (peer, arbiter, join point, opinion, sync-fix mod, ...) are in the
  [README](README.md#terms).

## Ground rules

### Ask first, every time

Get a clear yes from the user for each of these, for that exact step:

- Writing anything into the **real game folder** (usually
  `<Steam library>\steamapps\common\RimWorld`), its `Mods` folder, or the Mac's game. The lab works
  only in its own copy (`<LabRoot>\game`).
- Writing into the **real `Config` folder** (on Windows
  `%USERPROFILE%\AppData\LocalLow\Ludeon Studios\RimWorld by Ludeon Studios\Config`, on a Mac
  `~/Library/Application Support/RimWorld/Config`). `Run-Play.ps1` only reads it; keep it that way.
- Anything in the **Steam Workshop folder** beyond reading it, and subscribing, unsubscribing or
  downloading through the user's Steam account.
- Anything on **another player's computer**, even when you have SSH. It's someone else's machine.
- Installing software (Python, the .NET SDK, a decompiler), changing the PowerShell execution policy,
  power or sleep settings, firewall rules or router ports.
- Copying the whole game folder (it's several GB), or deleting anything outside `<LabRoot>\runs`.
- Restarting a game the user is playing. A large pack takes many minutes to load.

### Never

- Never put the harness (`mplab.harness`) or the lab copy of Multiplayer into a game that people
  play. A mod folder in the game's `Mods` beats the Steam copy with the same packageId, so a leftover
  lab Multiplayer silently replaces the real one. The one exception is a Mac cross test that uses the
  Mac's real install, with the swap-in and swap-back in
  [windows-and-mac.md](docs/windows-and-mac.md#keep-lab-files-out-of-the-game-you-play). A separate
  `RimWorld.app` copy for the lab is the better way.
- Never point `$LabGame` at the real game install. The lab makes junctions in `$LabGame\Mods`.
- Never `Remove-Item -Recurse` anything inside `<LabRoot>\game\Mods`. Those are junctions to the
  Workshop and to your own mod folders, and a recursive delete goes through them into the real files.
  Remove one junction with `cmd /c rmdir <path>`.
- Never rebuild or copy a mod DLL (the harness or the sync-fix mod) while a lab run loads, joins or
  rejoins. The peers then load different files, and you get a fake desync. Build into a temporary
  folder for a test compile ([Build the harness](docs/lab-reference.md#build-the-harness)).
- Never kill RimWorld by process name: the user may be playing. Stop only your own run's games:
  select them by the run folder in their command line (see
  [Stop a run](docs/lab-reference.md#stop-a-run)). `Run-LabTest.ps1` and `Run-MacTest.ps1` don't
  write process ids; `Run-Play.ps1` also writes them to `run.txt`.
- Never put personal data (names, user names, IPs, host names, private paths) into reports, commits
  or upstream pull requests.

## Look before you ask

Don't load the user with questions you can answer yourself. Look first, change nothing yet, and keep
what you find in a notes file outside the repo.

- **The game.** Find the RimWorld install: Steam's `steamapps\libraryfolders.vdf` lists the
  libraries. Read the game's `Version.txt`. The DLCs are the folders next to `Core` in its `Data`
  folder.
- **The mods.** Subscribed mods are in `<Steam library>\steamapps\workshop\content\294100`. The active
  mod list is in `ModsConfig.xml` and the game language in `Prefs.xml`, both in the `Config` folder.
- **This computer.** Check free disk space, RAM and CPU cores. The lab needs a second copy of the game
  plus run folders, and state snapshots can take tens of GB. Tell the user only if something won't
  fit.
- **Running games.** Before heavy work, check whether RimWorld is running. If it is, someone may be
  playing: wait, or ask. Never stop it.
- **Tools.** Python 3.10 or newer, and the .NET SDK to build the harness. Ask before you install
  anything.
- **The system.** The lab runs on Windows only. On a Mac or Linux, the guides and `hash_mods.py`
  still help, but tell the user the lab itself needs a Windows PC.

Then ask only what you can't see:

1. What pack do they want: a mod list, a Steam collection, or ideas for you to research?
2. Who plays, and on which computers? If someone plays on a Mac, read
   [windows-and-mac.md](docs/windows-and-mac.md). If nobody mentions a Mac, don't bring it up.

Before your first long lab run, tell the user how it works: runs take hours, often overnight, and the
PC must stay awake. Agree on when the lab may run.

## The stages

Each stage says what to read, what to do and how you know it's done. Don't skip stage 3: a fresh pack
hits known Multiplayer bugs on day one.

### Stage 1. Set up the lab

Read: [What you need](docs/lab-reference.md#what-you-need) and
[One-time setup](docs/lab-reference.md#one-time-setup) in the lab reference.

1. Check your tools without touching the game: `python -X utf8 -m unittest discover -s lab/tools/tests`
   from the repo root, and `Get-Help .\Run-LabTest.ps1 -Detailed` from `lab\tools`.
2. Copy `lab\config.example.ps1` to `lab\config.ps1` and set every path.
3. With the user's OK, copy the game to `<LabRoot>\game`. Check that `$LabGame` isn't the real
   install.
4. Make the lab copy of Multiplayer, build the harness, and run the smoke run.

Done when the smoke run's `result.txt` shows `reason=ticks-done` for the host, `client1_summary.txt`
shows `desyncs=0`, there's no `missing.txt`, and no `DESYNC #` line. Thousands of errors in a
headless run are normal (see [Expected noise](#expected-noise)).

### Stage 2. Choose the mods and the load order

Read: [modpack-building.md](docs/modpack-building.md), sections 1 and 2, and the
[mod audit checklist](docs/desync-causes.md#checklist-for-a-mod-audit).

1. Turn the wish list into packageIds. The mods must be downloaded first. Run
   `Update-LabModIndex.ps1` after new downloads.
2. Check the list against [Mods that need extra work](docs/modpack-building.md#14-mods-that-need-extra-work).
   No mod is incompatible for good, but some cost far more work. Tell the user what each one costs,
   and let them decide.
3. Run the static analysis, and read the code of the riskiest mods first: those with a DLL and no
   good compatibility rating.
4. Order the list with `build_profile.py` and check it with `check_order.py`.
5. Load the profile once with `Export-LabTexts.ps1`. Its load log lists every XML and mod error, in
   English too. Sort each error with
   [modpack-translations-and-logs.md, section 10](docs/modpack-translations-and-logs.md#10-separate-real-errors-from-noise).

Done when `check_order.py` reports no problems, no mod is missing, and every start-up error is
explained.

### Stage 3. Start the sync-fix mod with the baseline fixes

Read: [Fixes every pack needs](docs/modpack-building.md#fixes-every-pack-needs) and
[section 6](docs/modpack-building.md#6-a-separate-sync-fix-mod-for-fixes) of modpack-building.md,
and the desync-causes sections it links.

On the checked versions, every pack needs these fixes, and a Mac needs two more. Without the ARM
trace fix, a Mac can't play at all. The line-ending fix stops a false "mod settings differ" window at
every join. The fixes are described as patterns; write them in your user's own mod, and install it
in every player's game, because some fixes work on the host and some on the joining client. Give every fix a command-line switch that turns it off, so you can prove it with a control
run ([desync-hunting.md, section 11](docs/desync-hunting.md#11-prove-the-cause)).

Done when every fix has its off switch and the start-up log has one line per fix group. The evidence
for each fix ([Evidence levels](README.md#evidence-levels)) comes from the runs in stage 4.

### Stage 4. Hunt desyncs in the lab

Read: [desync-hunting.md](docs/desync-hunting.md), all of it, and
[Watching a long run](docs/lab-reference.md#watching-a-long-run).

Run soak runs with the test kit, fuzzing, forced rejoins and state snapshots, on several seeds. Then
scenario runs, and later runs on a copy of the players' real save. Measure the ticks per second with a
short run first, then size the timeout of the long ones.

For a long hunt, put frozen copies of the pack's mods into the own-mods folder (`$LabOwnModsDir`, see
[Configuration](docs/lab-reference.md#configuration)). The lab then uses them instead of the
Workshop folders, so a Steam update can't change the files under a run.

Done when [section 14](docs/desync-hunting.md#14-when-to-stop) of desync-hunting.md holds: every
desync has a named cause, every cause has a fix with an evidence level, and the regression set of
section 12 passes with the final build.

### Stage 5. Check the Mac

Skip this stage if nobody plays on a Mac. Otherwise read
[windows-and-mac.md](docs/windows-and-mac.md).

If the Mac is on the same network and its owner agrees, run the cross test
([Cross-test with the lab](docs/windows-and-mac.md#cross-test-with-the-lab)). It needs lab files in
the Mac's game, so plan the setup and the cleanup with the user. A separate `RimWorld.app` copy for
the lab is best; the real install with a swap and restore is the one exception to the
[Never](#never) rule. If the Mac is somewhere else, skip the
cross test, make sure the two Mac fixes are in, and treat the first session as the test.

Done when the cross test shows every snapshot equal and 0 desyncs, and the Mac's real game is back to
the normal Multiplayer, or when the user knows the Mac wasn't tested.

### Stage 6. Freeze the pack and install it on both machines

Read: [modpack-building.md](docs/modpack-building.md), sections 3, 4, 7, 8 and 9.

This repo has no install script for the real game, so you write one with the user:

- show a dry run first: what gets copied, moved aside, and written;
- back up `Mods` and `Config` with a time stamp, and move old folders aside instead of deleting them;
- refuse any folder with the lab marker file, and never install `mplab.harness`;
- hash **every** mod file on both machines with `lab/tools/hash_mods.py` (on the Mac, the one copied
  file) and compare the full lists, not only the folders you changed.

Done when the hash compare shows no differences, `Version.txt` and the DLC files match, and the
start-up log on both machines has no new errors.

### Stage 7. Play, collect, repeat

Read: [modpack-play.md](docs/modpack-play.md).

Go through the before-game checklist with the user. After a session with a problem, collect the
files from section 8 on both machines, then go back to stage 4 with the host's save and the players'
`Config` folder.

Done when the players say so. Until then, every new desync is one more loop.

## Watching long runs

A soak run takes from tens of minutes to many hours. Run it so that you can watch it, and don't wait
for a "task finished" notification: poll the files yourself.

- `Run-LabTest.ps1` blocks until every game quits. Start it in the background. If your tool kills
  the script, the games keep running, but nobody writes `result.txt`.
- The run folder is `<LabRoot>\runs\<RunName>-<yyyyMMdd-HHmmss>`. The script prints it in a
  `RUNDIR` line.
- `host_events.log`: `HOST programmatic=True` means the server is up, `INGAME` means every peer is
  playing, and then a `STATUS` line comes about every 30 real seconds with `played=`, `tps=`,
  `desyncs=` and `errors=`.
- The client's `STATUS` line has the real desync count. Without an arbiter, the host always counts 0.
- A run is stuck when `run.txt` says `HOST FAILED`, when no `STATUS` line comes for several minutes
  after `INGAME`, or when `tps=0` keeps repeating. It won't fix itself: stop its processes as in
  [Stop a run](docs/lab-reference.md#stop-a-run), and start again.
- The run is done when `result.txt` exists. Judge it with
  [desync-hunting.md, section 12](docs/desync-hunting.md#12-judge-a-long-run).

Keep in mind:

- If the program that started a run closes, its games close too. Restarting your agent app kills the
  run.
- Give every parallel run its own `-Port`.
- State snapshots fill the disk fast. After the verdict, delete the `state_*` folders of a clean run
  and keep the logs, dumps and desync reports.
- 60,000 ticks are one in-game day. Report game time in days. We once told the user "4 years" for 4
  in-game days; don't.

## Expected noise

These look alarming but aren't new bugs. The full table is in
[desync-hunting.md, section 13](docs/desync-hunting.md#13-expected-noise-and-lab-only-failures).

| You see | What it is |
|---|---|
| Thousands of `NullReferenceException`s from `TextureAtlas`, `UIRootUpdate` and `DrawFieldEdges` | A headless run has no graphics. Lab only. |
| Host summary `desyncs=0` | The host can't see desyncs without an arbiter. Read the clients. |
| Client summary `reason=disconnected` | Normal: the host quits first. |
| A desync in a `threadedharmonypatch` scenario | On purpose: these scenarios desync without the trace lookup fix. |
| "Mod mismatch", or a desync right after a rebuild | Mixed builds. Run again without touching files. |
| Desyncs after forced rejoins on a fresh pack | Real and known. Do stage 3 first. |
| "Random state from commands doesn't match" a few seconds after a join or a rejoin | The command-order fix from stage 3 is missing, or is in only one of the games. It must be in the host's and the client's game ([desync-causes.md, section 17](docs/desync-causes.md#17-multiplayer-bugs-around-joins-and-rejoins)). |

Don't wave a difference away because only the arbiter showed it. One "harmless" mood difference of
ours turned out to be a real desync.

## Reporting to the user

Keep it short, with numbers the user can check:

- what ran: profile, seed, length in in-game days, clients, arbiter, fuzz, rejoins, scenarios;
- the result: desyncs per peer, equal snapshots out of the total, new errors;
- the evidence level of each claim;
- what the runs did **not** cover (seasons, late game, most quests, the Mac, ...);
- what you need from the user next, if anything.

## Lessons from our own run

- Write down every candidate cause, and don't stop at the first plausible one. Prove the cause with
  a control run before you call it found.
- Poll long runs yourself. Our lab sat idle overnight twice, once stuck and once because the laptop
  went to sleep.
- Every file in a mod needs a unique relative path. RimWorld silently loaded only one of several
  files with the same path, and 94 of our patch files did nothing for days.
- Our test colony placed modded buildings until it ran out of space, so half of them were never
  tested. Check what the test kit actually covers.
- An update script that copied only our own mods left old versions of 16 other mods on the Mac.
  Multiplayer warned, and the warning was clicked through. Hash the whole `Mods` folder.
- One of our own sync fixes caused an 8-second daily freeze. Measure the cost of a fix, not only
  whether it fixes the desync.
