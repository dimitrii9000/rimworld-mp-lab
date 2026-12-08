# rimworld-mp-lab

Tools and guides for running a big RimWorld modpack in [Multiplayer](https://github.com/rwmt/Multiplayer)
without desyncs.

The lab starts a Multiplayer host and bot clients on one PC, plays a colony for hours, and points to
the first tick where two games disagree. The guides cover the rest: building a pack that stays in
sync, playing it on Windows and Mac together, and tracking a desync down to its cause.

Everything here comes from one real pack: about 180 mods with all five DLCs on RimWorld 1.6, played
between a Windows PC and an Apple Silicon Mac. The guides describe the desyncs we traced along the
way, with their causes and fixes.

Working with an AI coding agent such as Claude Code or Codex? Point it at [AGENTS.md](AGENTS.md).
It has the plan, the ground rules and what to check at each stage.

## What's inside

**The lab.** It starts a Multiplayer host and bot clients on one PC, without game windows. A small
test-only mod, the *harness*, plays the colony, clicks buttons like a player, forces clients to
rejoin and compares the game state of every peer. With it you can:

- run soak tests, where a host and bots play the same colony for many in-game days;
- find the first tick where the state of two peers differs;
- prove a cause by running the same test with your fix on and off;
- test one feature in a scenario, for example a caravan, incidents, a shuttle or a late-game colony;
- check that a Mac and a Windows PC simulate the same game;
- export every translated text of the game, and every warning and error of the start-up log.

**The guides.**

| Guide | Read it when |
|---|---|
| [modpack-building.md](docs/modpack-building.md) | You choose mods and build a pack for two or more players. |
| [modpack-play.md](docs/modpack-play.md) | You play the pack and want to know what to do on a desync or a freeze. |
| [windows-and-mac.md](docs/windows-and-mac.md) | Your group mixes Windows and Mac. |
| [modpack-translations-and-logs.md](docs/modpack-translations-and-logs.md) | The error log opens at start-up, or you play in a language other than English. |
| [desync-hunting.md](docs/desync-hunting.md) | You have a desync and want to find and prove its cause. |
| [desync-causes.md](docs/desync-causes.md) | You want the known desync causes and how to fix each one. |
| [lab-reference.md](docs/lab-reference.md) | You set up and run the lab, and read its results. |

## Where to start

- **You want to build a pack and play it.** Start with
  [modpack-building.md](docs/modpack-building.md). You'll write a few small mods of your own,
  including a C# one for the sync fixes. The lab is optional, but it catches problems before your
  friends do.
- **You play on Windows and a Mac.** Read [windows-and-mac.md](docs/windows-and-mac.md) before the
  first session. A Mac needs two fixes in your sync-fix mod. Without the first one it can't play a
  pack like this at all, and without the second every join shows a false "mod settings differ"
  window.
- **You have a desync.** Go to [desync-hunting.md](docs/desync-hunting.md). The first steps need only
  Python and the desync report.
- **You want to run the lab.** Follow [What you need](docs/lab-reference.md#what-you-need) and
  [One-time setup](docs/lab-reference.md#one-time-setup) in the lab reference. Setup ends with a short
  smoke run.

The lab works in its own copy of the game, never in the one you play;
[What you need](docs/lab-reference.md#what-you-need) explains why.

## Background

Most of this was built by an AI coding agent, Claude Code, over about three weeks. We chose the mods;
the agent checked them for Multiplayer problems, wrote the sync fixes and built the lab to test them.
Then it ran close to 300 simulations of the pack
in Multiplayer, mostly overnight, about 228 in-game days in total. We're sharing the result so that
you and your own agent don't have to start from zero.

## Layout

- `AGENTS.md`: the guide for AI coding agents.
- `docs/`: the guides.
- `lab/harness/`: the source of the harness, the test-only mod that drives each game instance.
- `lab/tools/`: PowerShell scripts that start test runs, and Python scripts that read the results.
- `lab/profiles/`: mod lists in load order. One run uses one profile.
- `lab/official_package_ids.txt`: the packageIds of Core and the DLCs.
- `lab/config.example.ps1`: the paths of your lab for the PowerShell scripts. Copy it to
  `lab/config.ps1` and edit it.

## Scope

We tested the lab and the guides with RimWorld 1.6 and Multiplayer 0.11.5, and the guides call these
"the checked versions". On newer versions, check the known bugs again.

The examples name the mods and methods where we found each problem, but the mechanisms are general.

We wrote three mods of our own for that pack: a sync-fix mod, an integration mod and a translation
mod (see [Terms](#terms)). They aren't in this repo, because they're tied to our mod list. Instead,
the guides describe each fix as a mechanism and a fix pattern, so you can write it into your own
sync-fix mod.

## Terms

These words come up all over the guides.

### Pack terms

| Term | Meaning |
|---|---|
| Pack | The full list of mods, their files, their settings and the load order. |
| Profile | A text file with one packageId per line, in load order. `lab/profiles/example-minimal.txt` shows the format. |
| Frozen copy | A copy of a mod that you put in the game's own `Mods` folder, so Steam never updates it. |
| Sync-fix mod | Your own C# mod with Harmony patches, which change the code of the game and of other mods. It holds the sync fixes and the bug fixes for other mods. |
| Integration mod | Your own XML mod. It holds rebalance patches and links between mods. |
| Translation mod | Your own mod with the pack's texts in your language. It loads last. |
| Lab | The test lab in this repo. It runs a host and bot clients and compares their game state. |
| Harness | The test-only mod in `lab/harness`. It drives every game instance of a lab run. |

### Multiplayer terms

| Term | Meaning |
|---|---|
| Peer | One running copy of the game in a Multiplayer session: the host, a client or the arbiter. |
| Arbiter | An optional hidden extra copy of the game that Multiplayer starts on the host PC. It only simulates. |
| Simulation | The game logic: code that runs in a game tick or in a synced command. It runs on every peer, in the same order. |
| Interface code | Code that draws what one player sees: windows, buttons (gizmos), right-click menus (float menus), inspect texts, alerts and tooltips. It runs only on that player's computer, once per frame, outside ticks and commands. For modders: `MP.InInterface` is true there. |
| Synced command | A player action that Multiplayer sends to the server. Every peer runs it on the same tick. |
| Join point | A save that the server takes when a player joins. At a join point, every connected peer saves and reloads the game without restarting it. |
| Rejoin | A client unloads its game, loads the last join point and simulates the ticks since then again. We call that second pass the *resimulation*. Multiplayer offers a rejoin after a desync. |
| Opinion | A fingerprint that each peer records for a range of ticks. Multiplayer compares the peers' opinions to detect a desync. It holds the `Rand` states of the world and of each map, and a trace of `Rand` calls with their call stacks. |
| Timer tick | Multiplayer's own tick counter, which isn't the game tick. Opinions and the `<timer>` in lab file names use it. |

A few mod families go by their short names:

- **VEF**: Vanilla Expanded Framework.
- **VFE**: Vanilla Factions Expanded, for example VFE Empire.
- **VWE**: Vanilla Weapons Expanded.
- **VQE**: Vanilla Quests Expanded.

## Evidence levels

Each claim in the guides carries a tag that says how we know it. Some carry two.

- **Control.** A lab run with the fix switched off failed, and the same run with the fix passed.
- **Before/after.** A run on one seed failed, and the same seed and scenario passed after the fix.
- **Lab.** A lab run showed it. For a fix, later runs with the fix were clean, but without a direct
  comparison.
- **Real play.** We saw it in a real game between the Windows PC and the Mac, or in a test session
  against a lab host.
- **Code.** We found it by reading the code or with a static scan, but didn't reproduce it as a
  failure.

A "Code" example is a real code path. It isn't proof that the path fails often in play.

## License

[MIT](LICENSE).
