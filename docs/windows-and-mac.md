# Play and test on a Windows PC and a Mac

This page covers playing one pack on a Windows PC and an Apple Silicon Mac together. It has the two
fixes a Mac needs, how to set up both machines, and how to check they run the same files. If you run
the lab, it also shows how to cross-test them.

PC and Mac together works with the native macOS build of RimWorld: both machines simulate the same
game, and our own pack is played on this pair (**Lab**, **Real play**). If everyone in your group plays on Windows, you
can skip this page. Terms and evidence tags are in the [README](../README.md#terms).

## What works

- **The native macOS build on Apple Silicon works**, with two fixes in your sync-fix mod (see
  [The two fixes a Mac needs](#the-two-fixes-a-mac-needs)) (**Lab**, **Real play**).
- **CrossOver doesn't.** It couldn't run our pack (**Lab**). Under Rosetta the game gets a wrong
  Windows error code and stops while loading, and under FEX the methods Harmony patched fail. We
  stopped trying.
- **In our lab runs, both machines simulated the same game.** A Mac host and a Windows client ran
  30,000 and 120,000 ticks over the network. Their state snapshots were equal, 420 of 420 and 459 of
  459, with 0 desyncs (**Lab**). Floating-point math on ARM and x64 didn't diverge in those runs.
- **The cross test on our real colony was clean.** After the full file sync, we ran 60,000 ticks on a
  copy of our colony, with the bot clicking buttons and two forced rejoins. The run had 0 desyncs
  and 60 of 60 snapshot pairs equal (**Lab**).
- **Real play.** Our first session had 4 desyncs. We reproduced and fixed
  two causes. The Numbers table generated pawns in interface code (see
  [desync-causes.md, section 12](desync-causes.md#12-shared-id-counters-used-by-interface-code)).
  Multiplayer's trace lookup read Harmony's patch dictionary without a lock (see
  [section 13](desync-causes.md#13-threads-and-real-time)). Neither is specific to the Mac, and the
  other two desyncs left no direct evidence. The later sessions had no desyncs, though the Mac still
  ran 16 outdated mods in them (see [Same game, same DLC, same mods](#same-game-same-dlc-same-mods)).

## The two fixes a Mac needs

Put both into your own sync-fix mod. Without the first one, the pack doesn't work in Multiplayer on
an Apple Silicon Mac at all (**Lab**). Without the second, every join shows a false "mod settings
differ" window. They're also in the baseline list in
[Fixes every pack needs](modpack-building.md#fixes-every-pack-needs).

### 1. Desync traces on ARM

In short: a Multiplayer debugging feature fails on Apple Silicon, so you switch it off on the Mac.

To explain a desync, Multiplayer records the `Rand` calls of each tick with their call stacks (the
*opinion*, see [Terms](../README.md#terms)). Its deferred stack tracing reads x64 machine code from
the stack. On a native ARM build, every trace threw "Unknown function header" inside `Rand`
(**Lab**). An exception inside a tick cuts that step short, so the Mac skipped work that the PC did
(see [desync-causes.md, section 14](desync-causes.md#14-exceptions-on-one-computer-only)).

Fix pattern: turn these traces off on ARM64 only. Multiplayer still compares random states, maps and
commands, so it still detects desyncs. When one side has no traces, it skips the trace comparison.

On ARM, Multiplayer's server browser also opens a message box that shows only the key
`MpMacCompatibility`, because the Workshop build has no text for it in any language. It warns about
this same trace problem, and the player has to close it each time. Your sync-fix mod can close it
right after it opens (**Code**). That fix is optional, and we built it but haven't seen it run on a
Mac yet.

### 2. Line endings in settings files

The game writes mod settings files with CRLF line endings on Windows and with LF on macOS.
Multiplayer compares the files as raw text, so identical settings counted as different between the
two machines (**Lab**).

Fix pattern: change CRLF to LF before Multiplayer compares or sends the files. That removed the
failure (**Lab**). Details are in
[modpack-building.md, section 4.3](modpack-building.md#43-line-endings-between-windows-and-macos).

### Check that both fixes applied

Log one line per fix at start-up, as
[modpack-building.md, section 6](modpack-building.md#6-a-separate-sync-fix-mod-for-fixes) suggests
for every fix group. Before the first session, look for both lines in `Player.log` on each machine
(the paths are in [modpack-play.md, section 8](modpack-play.md#8-collect-logs-from-both-computers)).
On the PC, the ARM fix should report that it stayed off.

### What the ARM fix means for desync hunting

With a Mac in the session, the Mac records no traces, so Multiplayer skips the trace comparison.
"Trace hashes don't match" can't fire between the PC and the Mac, and the Mac's desync report has no
stacks. The PC's report still has its own traces, but the Mac side has nothing to compare them with,
so you won't get a first differing trace. The message type and the random states still tell you
whether the world or a map went wrong.

So lean on state snapshots instead. Reproduce the desync in the lab on a copy of the host's save
([desync-hunting.md, section 4](desync-hunting.md#4-reproduce-in-the-lab)), and compare the peers'
snapshots with `statediff.py` ([section 7](desync-hunting.md#7-state-snapshots-and-diffs)). Both
causes from our first session reproduced on Windows alone. For a cause that might depend on the
platform, the [cross test](#cross-test-with-the-lab) compares snapshots between the two machines.

## Set up the pair

### Same game, same DLC, same mods

- Use the same game version on both machines (compare `Version.txt`), and get the DLC files from
  Steam on both. See [modpack-building.md, section 3.1](modpack-building.md#31-game-version-and-dlcs).
- Run the native macOS build on the Mac. Its `Mods` folder sits inside the app, for example
  `/Applications/RimWorld.app/Mods`.
- Copy the whole frozen `Mods` set to the Mac, not only the mods you changed
  ([modpack-building.md, section 3](modpack-building.md#3-freeze-exact-mod-copies)).
- Use the original Workshop build of Multiplayer on both machines, never the lab copy.

We learned the "whole set" rule the hard way. Our update scripts copied only our own mods to the
Mac, so 16 third-party mods there stayed on old versions for days. Among them were RimHUD, Vanilla
Expanded Framework, Vanilla Cooking Expanded, Better Architect Menu, Rimsenal and VFE Security.
Multiplayer said "Files match: False" on join, and we clicked through it (**Real play**). After we
synced every mod file, the [cross test](#cross-test-with-the-lab) on our colony was clean.

### Same settings

- Copy the frozen `Config` set to the Mac too (see
  [modpack-building.md, section 4](modpack-building.md#4-identical-mod-settings)). A compare of
  the two `Config` folders showed why. The Mac ran Vehicle Framework's multithreading debug option at its
  default, on, while our frozen set has it off.
- A settings file that exists on one machine only can open the "mod settings differ" window at every
  connect. For us it was Dubs Performance Analyzer, whose settings only cover its own window. The
  file existed on the PC only, and the window opened at every connect (**Real play**).
- Multiplayer skips the configs of the mods on its ignore list, and Dubs Performance Analyzer isn't
  on it. Copy such a file to both machines, or add the mod to that list in your sync-fix mod. We did
  both.
- `Prefs.xml` and key bindings may differ between the machines (see
  [modpack-building.md, section 4.1](modpack-building.md#41-which-configs-matter)).

## Check that the files match

Hash every file of every mod on both machines and compare the full lists. After our full sync, all of
about 49,000 mod files matched.

`lab/tools/hash_mods.py` does this and needs no extra packages. On the PC, from the repo folder:

```powershell
python -X utf8 lab\tools\hash_mods.py list "<Steam library>\steamapps\common\RimWorld\Mods" --out pc.txt
```

On the Mac, copy that one file over and run it with `python3`. It needs Python 3.9 or newer, so the
`python3` of macOS is fine:

```bash
python3 -X utf8 hash_mods.py list /Applications/RimWorld.app/Mods --out mac.txt
```

Bring both lists to one machine and compare them:

```powershell
python -X utf8 lab\tools\hash_mods.py compare pc.txt mac.txt
```

`compare` prints the files that only one side has and the files that differ, and exits with 1 when
anything differs. Fix every line before you play. It hashes hidden files too, so a `.DS_Store` file
that Finder made on the Mac shows up as well. Mods that you play from a Steam subscription
aren't in `Mods`, so the lists don't cover them; freeze them first.

Each list holds one line per file: a relative path and an MD5 hash. macOS can store accented or
non-Latin letters in file names in a different but equivalent form (NFD, a base letter plus a
combining mark), while Windows uses NFC. Before we evened that out, identical files showed up as
false differences in our compare. So the tool writes every path in Unicode NFC, with forward
slashes, and the same file never looks different on the two machines.

If the join window says "Files match: False" or that the mod settings differ, stop and run the
compare. Don't click through it.

## Network and who hosts

- **Let the machine with more RAM host.** Our first game was hosted on a 16 GB Mac. It used 3.3 of
  its 4 GB of swap, with about 8 GB of compressed memory, and the game kept stopping for both of us
  (**Real play**). In a lab run, the Mac host had single frames of 71 and 422 seconds (**Lab**). So
  we recommend hosting from the PC, which had about twice the RAM.
- On the Mac, close the browser and other large programs before you play.
- The slower machine sets the game speed for both of you (see
  [modpack-play.md](modpack-play.md#why-the-slower-computer-sets-the-speed)).
- Keep the arbiter off, along with async time and multifaction (see
  [Server settings](modpack-play.md#server-settings)). The arbiter is a third game instance and needs
  as much RAM as a client.
- The host's firewall must let the game in, and the joining machine only connects out. When the PC
  hosts, allow RimWorld in Windows Firewall. When the Mac hosts, macOS must accept incoming
  connections for RimWorld. In our lab setup the Mac's firewall was off, and the Windows side needed
  no change because it only connected out (**Lab**).
- Both machines must be on the same network, or the host's port must be open to the other player.
  For a friend at home, see [When the Mac isn't on your network](#when-the-mac-isnt-on-your-network).

The logs and save folders of both systems are listed in
[modpack-play.md, section 8](modpack-play.md#8-collect-logs-from-both-computers).

## When the Mac isn't on your network

For the lab cross test below, the PC needs SSH access to the Mac and must reach it on the test port.
In practice, that means both machines are on the same local network. If the Mac is at a friend's
home, skip the cross test:

1. Put the [two fixes](#the-two-fixes-a-mac-needs) into your sync-fix mod and ship it with the pack.
2. Both of you make a hash list with `hash_mods.py` (see
   [Check that the files match](#check-that-the-files-match)). The Mac player runs the `python3`
   command and sends you `mac.txt`. Compare `Version.txt`, the DLC and the `Config` set as well.
3. Treat the first session as the test. Save more often, and after any problem collect every file
   from both machines (see [modpack-play.md, section 8](modpack-play.md#8-collect-logs-from-both-computers)).

Our cross tests show that the two platforms can simulate the same game, but they ran our pack, not
yours.

## Cross-test with the lab

This needs the lab (see [lab-reference.md](lab-reference.md)). If you only want to play, skip to the
[checklist](#checklist-before-a-session).

`lab/tools/Run-MacTest.ps1` answers one question: do the two machines simulate the same game? It
starts a headless host on the Mac over SSH and a headless bot client on the PC, which connects to the
Mac over your network. After the run, it copies the Mac's output back to the PC. The lab itself runs
only on Windows; the Mac is just the far end.

### Prepare the Mac once

1. Turn on Remote Login (SSH) on the Mac and set up key login from the PC. The script uses SSH's
   `BatchMode`, so it can't type a password.
2. In `lab\config.ps1`, set `$MacSsh` (`user@host`) and `$MacLanAddress`, or the environment
   variables `MPLAB_MAC_SSH` and `MPLAB_MAC_LAN_ADDRESS`. `$MacLabDir` (default `$HOME/rwlab`) must
   be a full path. `$MacAppDir` names the game the lab uses (see the next section), and `$MacExe`
   follows it unless you set it.
3. Put these into the `Mods` folder of that game, byte-identical to the PC's copies:
   - your profile's mods, the same copies the PC client loads;
   - your sync-fix mod with the ARM fix, the same build as on the PC;
   - the harness (`lab/harness/mod/MpLabHarness` with its built DLLs);
   - the lab copy of Multiplayer that the PC uses (see
     [MpWmiPatch](lab-reference.md#mpwmipatch-the-lab-copy-of-multiplayer)).
4. Create the save data folder `$MacLabDir/sd/Config` with a `ModsConfig.xml`, a `Prefs.xml` and
   your test configs (see below).
5. Let the Mac accept incoming connections on the test port (default 31600). The host listens on
   all network interfaces (`0.0.0.0`) instead of the lab's usual `127.0.0.1`.
6. To host a real save, copy its `.zip` (for example from `MpReplays`) into `$MacLabDir` and pass the
   file name with `-Load`.

Run-MacTest leaves the Mac's files to you. It doesn't copy or check any mods there, and it doesn't
write the Mac's `$MacLabDir/sd/Config/ModsConfig.xml` (it writes one only for the PC's client). On
the Mac it only edits `Prefs.xml` in that folder, setting every volume to 0, so the file must
already exist. Before it starts the host, it checks over SSH that both files are there, and stops
with a message if one is missing.

The host's mod settings come from the same `Config` folder, and Multiplayer compares them with the
client's. `ModsConfig.xml` must list the same mods in the same order as the PC client's, with the
harness last. Every DLC goes into `knownExpansions`, so that only the mod list turns a DLC on. For
the minimal example profile, it looks like this:

```xml
<?xml version="1.0" encoding="utf-8"?>
<ModsConfigData>
  <version>1.6.4871 rev590</version>
  <activeMods>
    <li>zetrith.prepatcher</li>
    <li>brrainz.harmony</li>
    <li>ludeon.rimworld</li>
    <li>ludeon.rimworld.royalty</li>
    <li>ludeon.rimworld.ideology</li>
    <li>ludeon.rimworld.biotech</li>
    <li>ludeon.rimworld.anomaly</li>
    <li>ludeon.rimworld.odyssey</li>
    <li>rwmt.multiplayer</li>
    <!-- your pack's mods, in profile order -->
    <li>mplab.harness</li>
  </activeMods>
  <knownExpansions>
    <li>ludeon.rimworld.royalty</li>
    <li>ludeon.rimworld.ideology</li>
    <li>ludeon.rimworld.biotech</li>
    <li>ludeon.rimworld.anomaly</li>
    <li>ludeon.rimworld.odyssey</li>
  </knownExpansions>
</ModsConfigData>
```

Use the text of your own `Version.txt` in `<version>`. The easiest way to get all three files right
is the PC client's folder. A run of `Run-LabTest.ps1` or `Run-MacTest.ps1` with the same profile
writes it to `sd_client1\Config` in the run folder, with your test configs from `$LabTestConfigDir`
and a muted `Prefs.xml`. Run-MacTest writes it before it contacts the Mac. Copy that folder to
`$MacLabDir/sd/Config`.

### Keep lab files out of the game you play

`$MacAppDir` defaults to `/Applications/RimWorld.app`, which on most Macs is the game you play. We
recommend a separate copy of `RimWorld.app` for the lab, with `$MacAppDir` set to it. The harness and
the lab Multiplayer then live only in that copy's `Mods` folder. It costs the disk space of a second
game copy. The lab host never touches the Mac's real `Config` folder either way, because it uses
`$MacLabDir/sd` as its save data folder.

We used the real install and swapped the lab files in and out. That's the one exception to the rule
of never putting lab files into a game people play. If you do the same:

1. Before the test, move the real Multiplayer folder out of `Mods` into a folder under
   `$MacLabDir`, if your real Multiplayer is a frozen copy there. Then move the lab copy of
   Multiplayer and the harness in.
2. After the test, move the lab copy and the harness back out, and the real Multiplayer back in.

**Warning:** Move, don't delete, and swap back after every test. A mod folder in `Mods` beats the
Steam copy with the same packageId, so a lab Multiplayer left behind silently replaces the real one
in your next game. Never keep two folders with the same packageId in `Mods`. The hash compare before
your next session catches a leftover.

### Prepare the PC side

The PC client loads its mods through junctions in `<LabRoot>\game\Mods`. They usually point at
Steam Workshop folders, and Steam can update those at any time; it updated one of ours on the day of
our cross test. The client must load the same frozen copies that the Mac has.

Put those copies into the own-mods folder (`$LabOwnModsDir`). When it holds a mod, the lab ignores
every other copy of that packageId (see [Configuration](lab-reference.md#configuration)). Keep each
copy's folder name the same as its Workshop folder, for example its numeric id. The lab then
re-points the existing junction `game\Mods\<folder>` at the copy. A copy under another name gets a
second junction, and the old junction to the Workshop folder stays next to it.

To go back to the Workshop versions after the test, remove the copies from the own-mods folder. The
next run re-points the junctions.

Don't rebuild your sync-fix mod or the harness while the test runs. The files then differ between
the machines, and the client leaves.

### Run it

From `lab\tools`:

```powershell
.\Run-MacTest.ps1 -Profile ..\profiles\mypack.txt -RunName cross1 -Ticks 30000
.\Run-MacTest.ps1 -Profile ..\profiles\mypack.txt -RunName colony -Load colony.zip -Fuzz 0.5
```

The defaults are 60,000 ticks, forced rejoins at 20,000 and 40,000 played ticks, and port 31600.
Each peer writes a state snapshot every 2,000 ticks and fuzzes a click every 0.8 seconds, and no
arbiter runs. The second line is close to our cross test on the real colony. Without `-Load`, the
host starts a new colony with the test kit and 8 extra colonists.

The script mutes the Mac's game, starts the host under `caffeinate` so the Mac doesn't sleep, and
checks the Mac's `host_events.log` every 15 seconds. It waits for the host's server at most
`$LabHostStartTimeoutMinutes` minutes (default 15). Then it starts the client, waits for it to quit,
and copies the Mac's output folder into the run folder `<LabRoot>\runs\mac_<RunName>-<time stamp>`.
For long runs, raise `-TimeoutMin` (default 120 real minutes, loading included).

During the run, keep the Mac light: no arbiter and nothing else big running. Keep the PC awake too.
If an old host still holds the port, pick another `-Port`; that happened to us once.

### Read the result

- `run.txt` in the run folder says `host up: True` when the host's server started. With `False`,
  the script stops before the client starts and copies nothing back. Read `host_player.log` in
  `$MacLabDir/out_<run folder name>` on the Mac.
- Without an arbiter, the host can't count desyncs, so read the client: `desyncs=` in
  `client1_summary.txt`, and the `DESYNC #` lines in `client1_events.log`.
- Compare the snapshots with
  `python -X utf8 statediff.py <run folder> host client1 --all-sessions`. It compares every host
  snapshot with the client's snapshots at the same tick, in any session, and counts the equal and
  the different pairs.
- A clean run has 0 desyncs and every pair equal, like our 60 of 60.
- Headless logs on both sides are full of texture-atlas and `DrawFieldEdges` errors. They come from
  running without graphics, so ignore them (see
  [desync-hunting.md, section 13](desync-hunting.md#13-expected-noise-and-lab-only-failures)).

Afterwards, swap the real Multiplayer back on the Mac if you used the real install.

## Checklist before a session

The general list is in [modpack-play.md, section 2](modpack-play.md#2-before-game-checklist). For the
PC and the Mac:

- [ ] Same `Version.txt` and the same DLC files on both machines, DLC from Steam.
- [ ] The Mac runs the native macOS build.
- [ ] `hash_mods.py compare` shows no differences over all mod files.
- [ ] Same `ModsConfig.xml` and the same frozen `Config` set on both machines.
- [ ] Multiplayer is the original Workshop build on both. No harness and no lab Multiplayer in
  either game.
- [ ] Your sync-fix mod has the ARM trace fix and the line-ending fix, and both start-up lines are
  in `Player.log` on both machines.
- [ ] The machine with more RAM hosts, and its firewall lets the game in.
- [ ] On the Mac, the browser and other large programs are closed.
- [ ] Arbiter, async time and multifaction are off.
- [ ] On join, there's no "Files match: False" and no "mod settings differ" window.
