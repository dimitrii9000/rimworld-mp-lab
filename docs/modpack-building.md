# Build a modpack for Multiplayer

This guide shows how to build a large RimWorld modpack that stays in sync in
[Multiplayer](https://github.com/rwmt/Multiplayer) with Multiplayer Compatibility. Read it before you
install the pack, and come back to the [checklists](#9-checklists) each time you add a mod.

The steps assume two computers, a Windows PC and an Apple Silicon Mac. That's how our own pack is
played, and the examples come from it (see [Scope](../README.md#scope)). Terms like *profile*, *frozen copy* and *sync-fix mod*, and the evidence tags, are
explained in the [README](../README.md#terms).

## What you'll build

A pack is mostly third-party mods, plus three small mods of your own:

- a *sync-fix mod* in C# with Harmony, for the sync fixes and the bug fixes in other mods;
- an *integration mod* with XML patches, for rebalancing and links between mods;
- a *translation mod*, if you play in a language other than English.

This repo doesn't ship those mods, because ours are tied to our mod list. Instead, the docs describe
each fix as a mechanism and a fix pattern that you write into your own mod.
[Section 6](#6-a-separate-sync-fix-mod-for-fixes) explains how the three mods fit together.

The lab is optional. You can build and play a pack without it, but it catches desyncs before your
friends do. The checklists here assume a clean lab run per batch of mods. Without the lab, test each
batch in a short real session with a rejoin or two. Lab setup is in
[lab-reference.md](lab-reference.md#what-you-need).

Two rules apply the whole way through. Both machines run exactly the same mod files, down to the
byte, and the same mod settings. And you play from frozen copies, never from live Workshop
subscriptions ([section 3](#3-freeze-exact-mod-copies)).

If one of you plays on a Mac, read [windows-and-mac.md](windows-and-mac.md) too. It covers setting
up the pair, the two fixes a Mac needs, and how to check that both machines have the same files.

The sections, in the order you'll use them:

- [Start small, then grow](#start-small-then-grow): your first connected game, then the pack in batches.
- [Fixes every pack needs](#fixes-every-pack-needs): the baseline for your sync-fix mod.
- [1. Choose mods](#1-choose-mods): what to leave out, ratings, reading the code.
- [2. Load order and profiles](#2-load-order-and-profiles): one profile for the lab and the real game.
- [3. Freeze exact mod copies](#3-freeze-exact-mod-copies): no Steam updates mid-campaign.
- [4. Identical mod settings](#4-identical-mod-settings): which configs must match, and locks.
- [5. Rebalancing and bug fixing](#5-rebalancing-and-bug-fixing): keep the two apart.
- [6. A separate sync-fix mod for fixes](#6-a-separate-sync-fix-mod-for-fixes): your own mods.
- [7. The install script](#7-the-install-script): put the profile into the real game.
- [8. Update the other computer](#8-update-the-other-computer): copy changes and compare hashes.
- [9. Checklists](#9-checklists): add a mod, release a build, after a rebuild.

Related guides: [modpack-play.md](modpack-play.md) (playing, desyncs, freezes, logs),
[modpack-translations-and-logs.md](modpack-translations-and-logs.md) (translations and the start-up
log), [desync-hunting.md](desync-hunting.md) and [desync-causes.md](desync-causes.md) (finding and
fixing desyncs).

## Start small, then grow

Get one small game working on both machines before you build the big pack. Then every later problem
comes from something you added, and you know where to look.

1. Install the smallest pack on both machines: Prepatcher, Harmony, Core, the DLCs you both own,
   Multiplayer, and Multiplayer Compatibility. `lab/profiles/example-minimal.txt` is that list, with
   Multiplayer Compatibility commented out; uncomment it.
2. Check that `Version.txt` and the DLC files match ([3.1](#31-game-version-and-dlcs)).
3. Host on one machine, join from the other, and play a few in-game hours with a rejoin or two.
4. Add mods in batches of related mods, for example one framework and its add-ons.
5. After each batch, check the load order ([2.2](#22-the-order)) and the start-up log
   ([2.4](#24-check-that-the-pack-loads-cleanly)). If you use the lab, run a soak with rejoins and
   the button bot.

When a batch causes a desync, you have a short list of suspects. Start your sync-fix mod early, with
the [fixes every pack needs](#fixes-every-pack-needs), and add it to the pack after the first batch.

## Fixes every pack needs

These are code fixes for your sync-fix mod. If you're not a programmer, hand this list to your
agent. On the checked versions, a fresh pack hits most of them on day one (the list says which ones
apply only in some cases). Put them in before you hunt for anything new. Each link has the
mechanism and the fix pattern.

- **Multiplayer's join and rejoin bugs**: command order after a join (needed in the host's and
  every client's game), and the server dropping a rejoining player ([desync-causes.md, section 17](desync-causes.md#17-multiplayer-bugs-around-joins-and-rejoins)).
- **The lost desync report**: write it before the rejoin starts, or wait before you click "Try
  resync" ([desync-causes.md, section 17](desync-causes.md#17-multiplayer-bugs-around-joins-and-rejoins)).
- **Vanilla per-tick caches that survive a rejoin**, such as `IncidentWorker.lastCheckCanRunTick`
  ([desync-causes.md, section 7](desync-causes.md#7-static-state-that-survives-a-reload)).
- **The lock on Multiplayer's trace lookup**, for any pack with a mod that patches from a background
  thread ([desync-causes.md, section 13](desync-causes.md#13-threads-and-real-time)).
- **Locked settings windows** for mods whose settings change the simulation ([4.2](#42-lock-settings-that-change-the-simulation)).
- **Mac only: switch off Multiplayer's desync traces on Apple Silicon (ARM64).** Without this fix,
  the Mac can't play at all ([windows-and-mac.md](windows-and-mac.md#the-two-fixes-a-mac-needs)).
- **Mac only: make the line endings of settings files match** (Windows writes CRLF, macOS writes LF)
  before Multiplayer compares them. Without it, Multiplayer reports different mod settings at every
  join ([4.3](#43-line-endings-between-windows-and-macos)).
- **Mac only, optional: close the `MpMacCompatibility` box** that the server browser opens on ARM.
  We built this fix, but it's untested on a Mac
  ([windows-and-mac.md](windows-and-mac.md#the-two-fixes-a-mac-needs)).

## 1. Choose mods

Start with [1.4](#14-mods-that-need-extra-work): the mods that cost the most work in Multiplayer.
Then check the rest of your list with 1.1 and 1.3.

To read a mod's files, you need them on disk. Subscribe in Steam, or build `lab/tools/src/WsFetch`,
which downloads Workshop items through your running Steam client. It acts with your Steam account, so
an agent should ask before it runs it.

### 1.1 Check the Multiplayer compatibility data

For each mod, check three things:

1. Its rating in the community compatibility list, a shared spreadsheet that Multiplayer players keep
   up to date. It isn't part of the Multiplayer repo. Search the web for "RimWorld Multiplayer mod
   compatibility" to find the current copy.
2. Whether Multiplayer Compatibility has a patch for the mod's packageId.
3. Whether the mod's DLL references the Multiplayer API. Such a mod has its own sync code.

The list rates mods from 4 (works) through 3 (minor problems) and 2 (major problems) to 1 (doesn't
work).

Don't trust a rating or a patch on its own:

- A rating belongs to one Workshop item. A "Continued" fork or a remake has its own item and often no
  rating.
- A Multiplayer Compatibility patch can target an older version of the mod, and then it fails at
  start-up.
- Some unsafe code paths are in no list. You find them only in the code or in the lab.

For example, the Multiplayer Compatibility patch for Fortifications - Industrial looks for old type
names (**Lab**, from the start-up log). The patches for VFE Empire and Hospitality are in
[desync-causes.md, section 11](desync-causes.md#11-references-that-multiplayer-cannot-resolve) and
[Not desyncs, but broken in Multiplayer](desync-causes.md#not-desyncs-but-broken-in-multiplayer).
A patch that fails shows up in the start-up log once the pack loads ([2.4](#24-check-that-the-pack-loads-cleanly)).

### 1.2 Run the static analyzer

This step is optional. It helps most with a long mod list, and it needs Python.

`lab/tools/analyze_mods.py` reads mod files as data and writes one JSON record per mod, and
`lab/tools/report_analysis.py` prints these records as a table with risk flags. The `ModAnalysis`
class in `analyze_mods.py` lists a record's fields, and the `--help` of `report_analysis.py`
describes the flags.

The analyzer takes two optional inputs, which you make yourself:

- `--compat`: the compatibility list as a JSON list of `{"workshopId", "status", "notes"}`. Export
  it from the community compatibility list.
- `--mpcompat-ids`: a JSON list of the packageIds that Multiplayer Compatibility patches. Each patch
  module in the [Multiplayer Compatibility source](https://github.com/rwmt/Multiplayer-Compatibility)
  has an attribute `[MpCompatFor("<packageId>")]`. Collect these attributes from a local clone:

```powershell
Get-ChildItem <Multiplayer-Compatibility clone> -Recurse -Filter *.cs |
  Select-String -Pattern 'MpCompatFor\("([^"]+)"' -AllMatches |
  ForEach-Object { $_.Matches } | ForEach-Object { $_.Groups[1].Value.ToLower() } |
  Sort-Object -Unique | ConvertTo-Json | Set-Content mpcompat_ids.json -Encoding UTF8
```

Build this list again after each Multiplayer Compatibility update.

### 1.3 Read the mod code for unsynced actions

Every mod that has a DLL and no rating of 4 needs a code read. This is a job for a programmer or an
LLM agent, and for a big pack it's a lot of reading. Open each DLL in a .NET decompiler. On the
command line, `ilspycmd` works well: `ilspycmd -p -o <out folder> <mod>.dll` writes a C# project
you can search. It's a .NET tool, so it needs the .NET SDK.

Look for the patterns in the
[checklist at the end of desync-causes.md](desync-causes.md#checklist-for-a-mod-audit). Each one makes
the game state differ between the two machines, and [desync-causes.md](desync-causes.md) explains
each with examples and fix patterns.

An agent does this well. Give it the checklist and the decompiled code, and start with the riskiest
mods: a DLL, no good rating, and buttons, ticks or threads of its own.

The lab finds unsynced buttons too. Its bot clicks buttons and reports a click that sends no
Multiplayer command and opens no window (see
[desync-hunting.md, section 5](desync-hunting.md#5-soak-runs-with-bot-fuzzing)).

### 1.4 Mods that need extra work

No mod is incompatible for good. Every desync has a cause, and with the lab and
[desync-causes.md](desync-causes.md) you can find it and fix it in your sync-fix mod. Some mods just
cost far more work than others. We didn't take these on for our pack; read the table as a cost
estimate, not a ban list. Each reason comes from the compatibility list, the code or the lab.

| Mod | Why it costs more |
|---|---|
| Performance Fish, RocketMan, Performance Optimizer | Desyncs. They change how and when the simulation runs, often on other threads, so they're the hardest to fix. |
| Combat Extended, Yayo's Combat 3 | Desyncs from smoke. Yayo's Combat 3 also has a stated conflict with Life Lessons. |
| Vehicle Map Framework and its add-ons | Instant desync. |
| Smarter Construction, Allow Tool, Better Workbench Management, Pawn Editor | Unsynced actions, according to the compatibility list. |
| Loading Progress | Breaks the start of VFE Empire and VFE Deserters, and replaces Multiplayer's loading code. (**Lab**) |
| Expanded Materials - Metals | Its material button causes a desync. It also removes steel and plasteel from maps. |
| Work Tab, Colony Manager, Better Pawn Control | Low compatibility rating. |

Map Preview shows how a small fix can rescue a mod. It desyncs in Multiplayer: it generates map
previews on a background thread, and its seed reroll changes the map. Our sync-fix mod has a prefix
that turns its preview and toolbar off whenever `ProgramState` isn't `Entry`. So the preview and the
reroll work on the start-site page, before the game starts, and never during play. A lab run that
generated new maps during play and forced a rejoin was clean with it (**Lab**).

Without such a guard, use Map Preview in single player only:

1. The host picks the map in single player with Map Preview on.
2. The host saves the game.
3. The host turns Map Preview off.
4. The host starts the Multiplayer game from that save.

## 2. Load order and profiles

### 2.1 The profile file

Keep the load order in a profile file. One profile feeds both the lab and your install script, and
the lab runners add the harness to the end of the mod list themselves.

- Use the format of `lab/profiles/example-minimal.txt`.
- Keep separate profiles for separate uses:
  - the real game and the lab;
  - the lab without DLCs, if your lab has no DLCs;
  - single player with Map Preview, if you don't add the guard from [1.4](#14-mods-that-need-extra-work).

### 2.2 The order

1. Prepatcher, Harmony.
2. Core and the DLCs.
3. Multiplayer, then Multiplayer Compatibility.
4. Frameworks, for example Vanilla Expanded Framework and HugsLib.
5. Content mods.
6. Your sync-fix mod and your integration mod, after every mod that they patch.
7. Third-party translation packs.
8. Your translation mod, last.

Then check every rule in each `About.xml`:

- `loadAfter` and `loadBefore`, and their `ByVersion` lists for `v1.6`;
- `modDependencies`, which must be present and load earlier;
- `incompatibleWith`.

The lab has two tools for this. `lab/tools/build_profile.py` puts a mod list in an order that meets
these rules, and `lab/tools/check_order.py` reports each broken rule and each missing dependency.
Ship a profile only when the check reports 0 problems.

VFE Pirates must load after the VWE Laser module (**Code**), because some VFE Pirates warcaskets use
the lasers.

### 2.3 One file per relative path

This one cost us days. Inside one mod, RimWorld loads only one file for each relative path, even
when the files sit in different load folders. It skips the others silently. A relative path is the
path inside a load folder, such as `Patches/Research.xml`.

This applies to `Defs`, `Patches` and `Languages`. In our pack, many integration patch files had the
name `Patches/Research.xml` in different load folders, and only one of them loaded.

- Give each file a unique relative path, for example `Patches/<ModName>/Research.xml`.
- Check each patch's effect in the running game, not only in the files.

[modpack-translations-and-logs.md](modpack-translations-and-logs.md#3-one-language-file-per-relative-path)
has an example with language files.

### 2.4 Check that the pack loads cleanly

Load the profile once with the lab's `lab/tools/Export-LabTexts.ps1`. Despite its name, it's the best
"does the pack load cleanly" check, in English too. It loads the profile headless in single player
and writes `loadlog_texts.txt`: every warning and error of the load, each with a short stack. With
English as the language, it writes only that load log.

```powershell
.\Export-LabTexts.ps1 -RunName load-check -Profile ..\profiles\mypack.txt
```

These lines each mean that a Multiplayer Compatibility patch doesn't work:

- `MPCompat :: Exception loading`
- `Trying to patch ... but the method does not exist`
- `Could not execute post-long-event action`

Write your own fix for each, or drop the mod. Sort every other error with
[modpack-translations-and-logs.md, Part 2](modpack-translations-and-logs.md#10-separate-real-errors-from-noise).
Without the lab, read `Player.log` after a normal start instead (Part 2 says where to look).

## 3. Freeze exact mod copies

Steam updates Workshop mods at different times on each machine, and an update can break a patch that
targets an old method. So we don't play from live Workshop subscriptions. Don't let Steam update mods
during a campaign.

To make a frozen copy:

1. Subscribe to each mod once, on one computer, to get its files.
2. Copy each mod folder into the game's `Mods` folder.
3. Leave out `Source`, `.git`, `.vs`, `obj`, `bin` and `*.pdb`.
4. Write a manifest with each mod's packageId, folder name and source.
5. Copy the same folders to the other computer.
6. Compare a hash of every file on both machines ([section 8](#8-update-the-other-computer)).

A folder in `Mods` and a Steam subscription can have the same packageId. Then the game loads the
folder in `Mods` and adds `_steam` to the subscription's packageId (**Code**, **Lab**). Old
subscriptions of LWM Deep Storage and Hospitality got in the way of the new versions for us, and the
frozen copy fixed it.

For Multiplayer itself, freeze the normal Workshop build, never the patched copy the lab uses.

### 3.1 Game version and DLCs

- Use the same game version on both machines. Compare `Version.txt` in the game folder.
- Use the same DLC files on both machines. Different DLC builds give different defs.
- Get DLC files from Steam only.

We hit this once (**Lab**): one computer had DLC files from an older build whose `About.xml` had no
Steam app id, so Steam never updated them. The current game code expected an Odyssey terrain def
those files didn't have. Updating the DLCs through Steam on both machines fixed it.

## 4. Identical mod settings

### 4.1 Which configs matter

Multiplayer compares the host's and the joining player's mod settings files.

| Config | Must match | Note |
|---|---|---|
| `ModsConfig.xml` | Yes | Same mods, same order. |
| `Mod_<id>_<name>.xml` of a mod whose settings change the simulation | Yes | Also lock its settings window in Multiplayer. |
| `Mod_<id>_<name>.xml` of a mod whose settings change only the look | No, but copy it anyway | One copy is easier to check. |
| `Prefs.xml`, key bindings | No | Language and graphics may differ. |
| `ModFeatures/<id>_<name>.json` | No | Hint windows that a player dismissed. Copy it to stop the hints on both machines. |

Copy the whole frozen config set to both machines, including files you never edited. A mod with no
settings file runs with its defaults, and those can differ from your frozen value. We found Vehicle
Framework's multithreading debug option on, on the Mac only, when we compared the two `Config`
folders. And a settings file that exists on one machine only can open the "mod settings differ"
window at every connect (**Real play**). For us it was Dubs Performance Analyzer, whose settings only
affect its own window. Copy that file to both machines, or add the mod to Multiplayer's list
of ignored configs in your sync-fix mod.

Settings that change the simulation in our pack:

- stack sizes (OgreStack);
- helper and quality settings (MultiConstruction);
- event toggles (Vanilla Events Expanded, Dire Raids);
- storage settings (LWM Deep Storage, RimFridge);
- catch settings (Vanilla Fishing Expanded);
- weapon lists (RunAndGun, Simple Sidearms, Vanilla Expanded Framework's heavy weapons);
- forced-work settings (Achtung!);
- material and armor settings (No Burn Metal, Thick Armor, Mortar Accuracy).

### 4.2 Lock settings that change the simulation

A settings change in a running game applies only on the computer of the player who makes it. Some
mods also rebuild state when a setting changes; OgreStack, for example, rebuilds stacks on that
machine only.

So make these settings windows read-only in Multiplayer, in your sync-fix mod. To change such a
setting, change the frozen config file on both machines, then restart both games.

Some settings need a fixed value for determinism:

- MultiConstruction: helpers work at full speed, and the player who finishes the build sets the
  quality (**Code**). Other values use caches that aren't saved.
- Blood Animations: blood and casing filth off. We turned it off after desyncs, and we don't know the
  exact cause.

### 4.3 Line endings between Windows and macOS

Identical settings can fail the comparison between Windows and macOS. The game writes settings files
with CRLF line ends on Windows and with LF on macOS. Multiplayer compares the files as raw text, so it
reports different settings.

Fix it in your sync-fix mod: change CRLF to LF before Multiplayer compares or sends the files. This
fix removed the failure (**Lab**).

### 4.4 A good base

Start from a known config set, and turn off the events with known Multiplayer problems.

Turning off an event, or any other def (a game definition), can break a mod whose code looks for
it by name. That's how a turned-off event once broke More Faction Interaction (see
[modpack-translations-and-logs.md](modpack-translations-and-logs.md#10-separate-real-errors-from-noise)).
So after you turn off a def, search all mod DLLs for its name.

## 5. Rebalancing and bug fixing

Keep these two kinds of change apart.

| | Bug fix | Rebalance |
|---|---|---|
| Goal | Both machines compute the same result, or a broken feature works. | A feature costs or gives a different amount. |
| Where | Your sync-fix mod (C#). | Your integration mod (XML patches). |
| Upstream | Send it to the mod author or to the Multiplayer team. | Keep it in the pack. |
| Record | A comment on the fix: cause and evidence. | A "before, after, reason" file next to the patches. |

Keeping them apart pays off in three ways:

- a pull request to the mod author holds only the fix;
- during a desync hunt, you know which changes touch sync;
- whoever reviews the balance sees every number in one place.

When you rebalance:

- Change numbers in XML patches, not in the mod files.
- Look for "money printers", for example a crafted good that sells for far more than its inputs.
- Ask a second person to review the numbers without your notes.
- Change both machines at the same time.

Examples from our pack:

- Alpha Crafts counted slow, valuable crops twice in its yield multiplier, so we capped the multiplier.
- Glitter Tech ethanol from berries sold for a high price, so we lowered the price.

## 6. A separate sync-fix mod for fixes

Don't edit the files of other people's mods:

- A mod update overwrites your edit.
- Both machines then need your edited copy, and you can't use a clean download to check it.
- You can't send a clean fix upstream.

Put the fixes in mods of your own instead, three of them:

- the sync-fix mod, for C# fixes with Harmony;
- the integration mod, for XML patches;
- the translation mod, for texts.

Start the sync-fix mod with the [fixes every pack needs](#fixes-every-pack-needs).

### Rules for the sync-fix mod

- Find each target method by name. If the target is missing, log a warning and skip that fix.
- Never stop the game start because one fix fails.
- Log one line per fix group at start-up, for example "5/5 table actions synced". The log then
  proves which fixes applied, on both machines.
- Give each fix a switch that turns it off, so you can prove it with a control run
  ([desync-hunting.md, section 11](desync-hunting.md#11-prove-the-cause)).
- Lock the settings windows of mods whose settings change the simulation.

Send clean bug fixes upstream to Multiplayer and Multiplayer Compatibility, and keep pack-specific
changes in the pack.

### Advanced: call chains, serializers and speed rewrites

You need these rules once your fixes go beyond the baseline.

- Keep the original code's call chain. Multiplayer hashes stack traces, so a different caller gives a
  false desync report ("Trace hashes don't match").
- If a fix needs a new serializer for an existing synced command, attach it to that command instead
  of registering a new one. The command numbers then stay the same.

To rewrite another mod's method for speed:

1. Check the target mod's exact assembly, for example by its module version id (MVID).
2. Check that no other Harmony patch is on the target method.
3. If a check fails, call the original method.
4. Add a self-check switch that runs the original and the rewrite and checks that the results are
   bit-identical.
5. After any update of the target mod, run the self-check again and update the MVID.

## 7. The install script

This repo doesn't include an install script for the real game, so you'll write one for your pack.
Its job is to make the game folder match the profile. It's the one step that writes into the game
you play, so make it careful. It should show what it will do first, and move old files aside instead
of deleting them. If you don't write scripts, this is a good job for your agent
([AGENTS.md](../AGENTS.md), stage 6).

`lab/tools/LabCommon.ps1` is a good starting point. The functions in parentheses below already do
that step for the lab, and you write the rest.

1. Read the profile (`Read-LabProfile`).
2. For each packageId, find the source folder (`Update-LabModIndex`). Skip Core and the DLCs, which
   `lab/official_package_ids.txt` lists.
3. Refuse lab builds. Stop if the list holds `mplab.harness`, or if a source folder has your lab
   marker file `LAB_ONLY.txt`. Give every lab build such a marker. The lab copy of Multiplayer gets
   one in [setup](lab-reference.md#make-the-lab-copy-of-multiplayer).
4. Do a dry run first. Print every mod folder the script will copy, every folder it will move aside,
   and every config file it will write, then stop. Run it for real only after you've read that list.
5. Back up. Copy the whole current `Config` folder to a folder with a time stamp, and create a
   `Mods` backup folder with the same time stamp.
6. Move each folder in `Mods` that the profile replaces or no longer lists into that backup folder.
   Don't delete it.
7. Copy each mod into `Mods` with `robocopy /MIR`, leaving out source, `.git` and `*.pdb`.
8. Write a CSV manifest: packageId, folder, source.
9. Write the `Config` folder (`New-LabSaveData`). It copies the frozen configs and writes
   `ModsConfig.xml` in profile order, with every DLC in `knownExpansions`. Give it the profile's list
   from `Read-LabProfile`, not from `Install-LabProfileMods`, which adds the harness. It takes the
   game version from the lab copy's `Version.txt`, which must match the real game anyway (3.1).
10. For `Prefs.xml`, give it the language (`langFolderName`) and `resetModsConfigOnCrash` set to
    `False`. With `True`, a crash can reset the mod list.
11. Hash every mod file and compare with the other computer ([section 8](#8-update-the-other-computer)).

**Warning:** Never install the harness or a lab build of Multiplayer into the game you play. A folder
in `Mods` beats the Steam copy with the same packageId (section 3), so a leftover lab Multiplayer
silently replaces the real one. The one exception is a Mac cross test on the Mac's real install,
with the swap-in and swap-back steps in
[windows-and-mac.md](windows-and-mac.md#keep-lab-files-out-of-the-game-you-play). A separate copy
of `RimWorld.app` for the lab is the better way.

Default paths of the `Mods` folder:

| Windows | macOS |
|---|---|
| `<Steam library>\steamapps\common\RimWorld\Mods` | Inside the app bundle, for example `/Applications/RimWorld.app/Mods`. In Finder, right-click the app and choose Show Package Contents. |

The `Config` folder's paths are in
[modpack-play.md, section 8](modpack-play.md#8-collect-logs-from-both-computers).

After a change to your sync-fix mod, integration mod or translation mod, run the install script
again. A frozen copy doesn't follow your source folder.

## 8. Update the other computer

Update both machines before the next game. If the mod lists or files differ, Multiplayer shows a
mismatch window when you join. It offers "Connect anyway", but then the game can desync. Multiplayer
only refuses the join outright when the defs differ.

Mixed builds of your own sync-fix mod are the sneaky case (**Lab**). At start-up, Multiplayer numbers
each sync method in registration order, and a command sent over the network carries that number, not
the method's name. A new build that adds sync methods shifts the numbers of the later ones. With
the old build on one machine and the new one on the other, the same command calls different methods.
The game can then diverge many in-game hours later.
[desync-causes.md, section 16](desync-causes.md#16-mod-settings-configs-and-builds-that-differ-between-computers)
has the lab example.

To update the other computer:

1. Install the change on the first computer.
2. Pack the changed mod folders into one archive.
3. Copy the archive to the other computer.
4. On the other computer, close the game first. Never copy files while a game is loading or
   running.
5. Move the old mod folders to a backup folder. Don't delete them.
6. Unpack the archive into `Mods`.
7. Back up `ModsConfig.xml`.
8. Add each new mod to `ModsConfig.xml` at its place in the profile order.
9. Hash **every** mod file and the frozen configs on both machines, and compare the full lists.

On the Mac, `Mods` is inside the app bundle (section 7). You can do the Mac's steps by hand in
Finder and Terminal, or in a small shell script.

Hash everything, not only the folders you changed. Our update scripts copied only our own mods, and
the Mac kept old versions of 16 third-party mods. Multiplayer said "Files match: False" on join, and
we clicked through it (**Real play**). After we copied the full frozen set, all of about 49,000 mod
files matched.

`lab/tools/hash_mods.py` makes the lists. It needs no extra packages and runs on Windows and on
macOS with Python 3.9 or newer, so the `python3` that comes with macOS is fine. On the PC, run it
from the repo folder:

```powershell
python -X utf8 lab\tools\hash_mods.py list "<Steam library>\steamapps\common\RimWorld\Mods" --out pc.txt
python -X utf8 lab\tools\hash_mods.py list "<Config folder>" --out pc_config.txt
```

On the Mac, copy that one file over and run it with `python3`:

```bash
python3 -X utf8 hash_mods.py list /Applications/RimWorld.app/Mods --out mac.txt
python3 -X utf8 hash_mods.py list "$HOME/Library/Application Support/RimWorld/Config" --out mac_config.txt
```

Copy the Mac's lists to the PC, then compare each pair:

```powershell
python -X utf8 lab\tools\hash_mods.py compare pc.txt mac.txt
python -X utf8 lab\tools\hash_mods.py compare pc_config.txt mac_config.txt
```

`compare` prints the files that exist on one side only and the files that differ, and exits with 1
when anything differs. The mod lists must match exactly. In the `Config` lists, expect `Prefs.xml`,
the key bindings and `ModFeatures` to differ (4.1). A settings file that differs only in line endings
was saved again by the game on one machine, which is what 4.3's fix handles.

macOS can store accented or non-Latin letters in file names in a different but equivalent form. The
tool evens that out (it writes paths in Unicode NFC, with forward slashes), so the same file never
looks different on the two machines. [windows-and-mac.md](windows-and-mac.md#check-that-the-files-match)
has more on checking the pair.

The update is done when both comparisons show no differences, apart from the expected `Config` files.
If the profile changed a lot, run the full install on the other computer instead.

## 9. Checklists

### Add a mod

- [ ] The mod has a version for the pack's game version.
- [ ] You know its compatibility rating, or you know that it has none.
- [ ] You know whether Multiplayer Compatibility patches it, and whether that patch loads without errors.
- [ ] If it has a DLL, you read the code for the patterns in [1.3](#13-read-the-mod-code-for-unsynced-actions).
- [ ] Its settings are in the frozen configs. Settings that change the simulation are locked.
- [ ] The order check reports 0 problems.
- [ ] Its language files and patches have unique relative paths.
- [ ] The load check ([2.4](#24-check-that-the-pack-loads-cleanly)) shows no new errors.
- [ ] A lab run with rejoins and the button bot is clean. See [desync-hunting.md](desync-hunting.md).

### Release a pack build

- [ ] Both machines have the same game version and the same DLC files.
- [ ] Your sync-fix mod has the [fixes every pack needs](#fixes-every-pack-needs), and its start-up
      log lines show them on both machines.
- [ ] Multiplayer is the original Workshop build.
- [ ] No lab build is in `Mods`. The install script checks the marker files.
- [ ] The install script ran on both machines, or the update reported 0 differences.
- [ ] The full hash lists of `Mods` and the frozen configs match on both machines.
- [ ] The start-up log has no new errors. See [modpack-translations-and-logs.md](modpack-translations-and-logs.md).
- [ ] The rebalance files list every changed number.

### After a rebuild of your sync-fix mod

- [ ] Copy the new build to both machines before the next game. Mixed builds shift the sync method
      numbers ([section 8](#8-update-the-other-computer)).
- [ ] Don't copy it while a lab run or a game loads.
- [ ] Compare the file hashes on both machines.
