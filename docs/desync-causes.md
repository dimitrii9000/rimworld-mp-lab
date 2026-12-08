# Desync causes

The desync causes we've found in a big modded Multiplayer game, grouped into 17 mechanisms. Each one
comes with symptoms, real examples, how we know (the evidence tag) and a fix pattern. The mechanisms
are general, so they apply to other packs too.

The examples come from one pack: about 180 mods with all DLCs, played between a Windows PC and an
Apple Silicon Mac.

Use this page to:

- recognize a desync report (start with [Find your section by symptom](#find-your-section-by-symptom));
- audit a mod before you add it to a pack (the [checklist](#checklist-for-a-mod-audit) at the end
  lists what to search for);
- write a fix in your sync-fix mod.

Two short parts follow the 17 mechanisms.
[Not desyncs, but broken in Multiplayer](#not-desyncs-but-broken-in-multiplayer) lists problems
that break features without a desync, and [When a mod cannot be fixed](#when-a-mod-cannot-be-fixed)
lists the ways out.

The workflow that finds and proves a cause is in [desync-hunting.md](desync-hunting.md), and the lab
is in [lab-reference.md](lab-reference.md). Terms and evidence tags are explained in the
[README](../README.md#terms) ([evidence levels](../README.md#evidence-levels)).

## Contents

- [How Multiplayer detects a desync](#how-multiplayer-detects-a-desync)
- [Find your section by symptom](#find-your-section-by-symptom)
- [1. Interface code writes simulation state](#1-interface-code-writes-simulation-state)
- [2. Simulation work in per-frame update code](#2-simulation-work-in-per-frame-update-code)
- [3. Simulation reads the viewed map, dev mode or god mode](#3-simulation-reads-the-viewed-map-dev-mode-or-god-mode)
- [4. Unsynced player actions](#4-unsynced-player-actions)
- [5. Actions with two parts where only one part is synced](#5-actions-with-two-parts-where-only-one-part-is-synced)
- [6. Other mods' patches on synced methods](#6-other-mods-patches-on-synced-methods)
- [7. Static state that survives a reload](#7-static-state-that-survives-a-reload)
- [8. State that is not saved or is re-rolled on load](#8-state-that-is-not-saved-or-is-re-rolled-on-load)
- [9. Collection order and object hashes](#9-collection-order-and-object-hashes)
- [10. Rand and other random sources outside the synced stream](#10-rand-and-other-random-sources-outside-the-synced-stream)
- [11. References that Multiplayer cannot resolve](#11-references-that-multiplayer-cannot-resolve)
- [12. Shared ID counters used by interface code](#12-shared-id-counters-used-by-interface-code)
- [13. Threads and real time](#13-threads-and-real-time)
- [14. Exceptions on one computer only](#14-exceptions-on-one-computer-only)
- [15. Different call paths into the simulation](#15-different-call-paths-into-the-simulation)
- [16. Mod settings, configs and builds that differ between computers](#16-mod-settings-configs-and-builds-that-differ-between-computers)
- [17. Multiplayer bugs around joins and rejoins](#17-multiplayer-bugs-around-joins-and-rejoins)
- [Not desyncs, but broken in Multiplayer](#not-desyncs-but-broken-in-multiplayer)
- [When a mod cannot be fixed](#when-a-mod-cannot-be-fixed)
- [Checklist for a mod audit](#checklist-for-a-mod-audit)

## How Multiplayer detects a desync

Every peer runs the same simulation from the same save and the same commands. For each tick range,
every peer records an opinion (see [Terms](../README.md#terms)), and the peers exchange their
opinions through the server. Without an arbiter, each client compares its own opinions with the
host's, so only a client detects and counts a desync. When an arbiter plays, the host and the
clients compare their opinions with the arbiter's.

A difference opens a desync window with a message. These are the messages we saw:

- "Wrong random state on map N" or a world state message;
- "Random state from commands doesn't match";
- "Trace hashes don't match".

The window then writes a desync report (`MpDesyncs/*.zip`) with the local and the host traces.

This has three consequences:

- Multiplayer sees only state that changes a `Rand` call or a traced ID counter. A thing in a
  different cell stays invisible until it changes a random roll.
- So the desync shows up later than the cause, often hundreds or thousands of ticks later.
- The trace hash includes the call stack. A different caller for the same `Rand` call is a
  desync, even when the game state is equal (section 15).

## Find your section by symptom

Look at the desync report and both players' logs, then go down this list. Each match points at
the sections to read first. Write down every candidate, not just the first one that fits.
[desync-hunting.md, section 3](desync-hunting.md#3-name-the-candidate-mechanisms) asks the same
questions as part of the workflow.

| What you see | Sections |
|---|---|
| "Trace hashes don't match" while the random states match, or the first differing trace is a `GetNextID` call | [12](#12-shared-id-counters-used-by-interface-code), [15](#15-different-call-paths-into-the-simulation) |
| "Random state from commands doesn't match" | [17](#17-multiplayer-bugs-around-joins-and-rejoins) (command order after a join) |
| "Wrong random state on map N" or a world state message | the rows below |
| A player clicked something just before | [4](#4-unsynced-player-actions), [5](#5-actions-with-two-parts-where-only-one-part-is-synced), [6](#6-other-mods-patches-on-synced-methods), [12](#12-shared-id-counters-used-by-interface-code) |
| A join, a rejoin or a load happened before | [7](#7-static-state-that-survives-a-reload), [8](#8-state-that-is-not-saved-or-is-re-rolled-on-load), [9](#9-collection-order-and-object-hashes), [17](#17-multiplayer-bugs-around-joins-and-rejoins); also [2](#2-simulation-work-in-per-frame-update-code) and [13](#13-threads-and-real-time), because a peer that catches up runs many ticks per frame |
| The players looked at different maps, or the trace points at visual code (motes, flecks, effects) | [3](#3-simulation-reads-the-viewed-map-dev-mode-or-god-mode), [10](#10-rand-and-other-random-sources-outside-the-synced-stream) |
| A tab, an inspect pane or an alert was open on one side | [1](#1-interface-code-writes-simulation-state) |
| One log has an exception that the other doesn't have | [14](#14-exceptions-on-one-computer-only), [13](#13-threads-and-real-time) |
| The players have very different frame rates | [2](#2-simulation-work-in-per-frame-update-code), [13](#13-threads-and-real-time) |
| The computers differ in operating system or CPU (a Windows PC and a Mac) | [14](#14-exceptions-on-one-computer-only), [16](#16-mod-settings-configs-and-builds-that-differ-between-computers), and [windows-and-mac.md](windows-and-mac.md#the-two-fixes-a-mac-needs) |
| An order "does nothing" on every peer, but nothing desyncs | [5](#5-actions-with-two-parts-where-only-one-part-is-synced), [11](#11-references-that-multiplayer-cannot-resolve), [Not desyncs](#not-desyncs-but-broken-in-multiplayer) |

---

## 1. Interface code writes simulation state

Interface code runs on one peer. When it writes a value that the simulation later reads, that
peer diverges.

**Mechanism.** A player opens a tab or selects a thing, or an alert checks itself. The interface
code calls a getter or a helper that fills a cache, sets a flag or creates an object. Only that
player's peer has the new value. When a later tick reads the value, the result differs from the
other peers.

**Symptoms.**

- The desync depends on what a player looked at, so it is rare in lab runs without a screen.
- The state diff shows a cached value, a flag or a position that differs on one peer.
- The difference can be tiny. In one case a mood level differed by exactly one mood step.

**Examples.**

- **Vanilla, mood alerts.** `Alert_TatteredApparel` and `Alert_UnhappyNudity` call
  `ThoughtHandler.GetMoodThoughtsFor`. That reaches
  `SituationalThoughtHandler.AppendMoodThoughts(ThoughtDef, List<Thought>)`, which recalculates and
  adds new thoughts to `cachedThoughts`, a cache that the simulation updates only every 150 ticks.
  The thought counted one mood sample early on one peer, so the mood level stayed different and a
  later mental break roll differed. `Need_Mood.CurInstantLevel` read from the interface also filled
  the per-tick mood cache. **Lab.** One desync and mood differences in four more runs. The mood
  trace showed an instant mood difference of exactly -0.03 ("ratty apparel", -3). After the fix, a
  240,000-tick run had all snapshots and mood values equal.
- **Vanilla, `PawnFlyer`.** Jump packs, stun knockback and modded leaps set `Position` only in
  `RecomputePosition()`, which vanilla calls from `DrawPos`, not from the tick. Each peer draws only
  what its camera shows, so the flyer was in different cells on different peers. **Lab.** The state
  diff found a `PawnFlyer_Stun` one cell apart on host, client and arbiter, and Multiplayer didn't
  report it.
- **Vanilla Odyssey and Anomaly getters.** `Zone_Fishing.RecheckPausedDueToResourceCount` runs from
  the inspect string and `ITab_Fishing`. `CompGravshipThruster` recalculates blocking from its
  inspect string. The `Room.Vacuum` getter stores into its field. `HediffSet.BleedRateTotal` fills
  `cachedBleedRate`. `Comp_AtmosphericHeater.TargetTemperature` creates a map condition. **Code.**
- **Fortified Features Framework, `CompOverseer`.** `CompGetGizmosExtra` generates a dummy pawn when
  a player selects an overseer without one, and pawn generation uses `Rand` and new IDs. **Code.**
- **Hospitality, relation caches.** The guest tab and the pawn table refresh
  `RelationsCacheSet.TryUpdate`, `RelationUtility.GetRelationInfo` and `GuestUtility.IsRelated`.
  That shifts the refresh phase that recruitment and friendship rolls read. **Code.**

**Fix pattern.**

- Skip the write in the interface. The simulation still runs it.
- Or save the field before the getter and restore it after the getter.
- Or move the write into the tick (for `PawnFlyer`, a postfix on `TickInterval` that calls
  `RecomputePosition`).

```csharp
// Skip a state-changing method in interface code only.
[HarmonyPatch(typeof(SomeComp), nameof(SomeComp.RecalculateCache))]
static class SomeComp_RecalculateCache_Guard
{
    static bool Prefix() => !(MP.IsInMultiplayer && MP.InInterface);
}

// Keep a getter usable in the interface, but restore the field it writes.
[HarmonyPatch(typeof(SomeThing), nameof(SomeThing.CachedValue), MethodType.Getter)]
static class SomeThing_CachedValue_Restore
{
    static void Prefix(SomeThing __instance, out float? __state) =>
        __state = MP.IsInMultiplayer && MP.InInterface ? __instance.cache : (float?)null;

    static void Postfix(SomeThing __instance, float? __state)
    {
        if (__state.HasValue) __instance.cache = __state.Value;
    }
}
```

---

## 2. Simulation work in per-frame update code

Some mods do simulation work in `MapComponentUpdate`, `WorldComponentUpdate`,
`GameComponentUpdate` or in `DrawPos`. These run once per rendered frame, not once per tick.

**Mechanism.** Each peer draws frames at its own rate, and a peer that catches up after a rejoin
runs many ticks per frame. So the per-frame work lands on different ticks on different peers, and
the simulation reads its result at different times.

**Symptoms.**

- Desyncs after rejoins or with players at very different frame rates.
- Lab runs without a screen often skip this code. The lab's `-MapUpdate` mode runs it.

**Examples.**

- **Rimatomics.** Research steps completed from `WorldComponentUpdate` by a frame counter. **Code.**
- **Vehicle Framework, regions.** `VehiclePathingSystem.MapComponentUpdate` rebuilt one owner's
  dirty vehicle regions per frame. **Code.**
- **Vehicle Framework, `VehiclePawn.DrawPos`.** The simulation read `DrawPos` for turret location,
  projectile origin and shot reports. `DrawPos` included the frame-driven tweener and the recoil
  that advances only on screen. **Code.**
- **Research Reinvented.** After a research change, the per-frame `GameComponentUpdate` regenerated
  opportunities (new IDs, canceled prototypes) before the next tick. **Code.**

**Fix pattern.**

1. In Multiplayer, switch the frame path off.
2. Run the same work at a fixed point of the simulation: a `WorldComponentTick` every N ticks, or a
   postfix after every map tick.
3. Where the simulation reads a draw position, return a value that depends only on tick state.
4. Defer dialogs that the moved code opens to the next frame.

---

## 3. Simulation reads the viewed map, dev mode or god mode

`Find.CurrentMap` is the map that the local player looks at. `Prefs.DevMode` and
`DebugSettings.godMode` are per-player settings. Simulation code must not read them.

**Mechanism.** A tick or a world command calls `Find.CurrentMap`. Multiplayer sets the current map
for map commands only, and doesn't change it in a world tick or a map tick. So two players who
look at different maps get different results.

**Symptoms.**

- Desyncs only when players look at different maps (a caravan map, a quest map, the world view).
- On the world view `Find.CurrentMap` can be null on one peer.

**Examples.**

- **VFE Props, `Building_SubstractsSilver`.** `SpawnSetup` checked and removed silver on
  `Find.CurrentMap`, not on the prop's map, so one peer could despawn the prop for "no silver". The
  same bug exists in single player when you place a prop on a map you don't view. **Lab.** The bot's
  "click without command" list led to it. In the same mod, `Utils.CostCalculator` returns 0 when
  `Prefs.DevMode` is on. **Code.**
- **VEF, `ExpandableProjectile.UpdateRateTicks`.** Flamethrowers and beam weapons tick every tick on
  `Find.CurrentMap` and slower elsewhere, so damage timing differs when players view different maps.
  **Code.** Found by an IL scan for camera-dependent update rates.
- **Alpha Crafts, `WorldComponent_ArtisanTradingQuests`.** The world tick calls
  `CanRun(slate, Find.CurrentMap)`, and `CanRun` draws `Rand`. **Code.**
- **Vanilla Events Expanded `DeepSnow.Destroy`, Replace Stuff `FogUtil.IsUnderFog`, Vehicle
  Framework arrival workers and `CrashSite.ReinforcementsArrived`.** All read the viewed map from
  simulation code. **Code.**
- **Roads of the Rim, `DoSomeWork`.** It finishes a road leg immediately when
  `DebugSettings.godMode` is on. **Code.**

**Fix pattern.**

- Replace `Find.CurrentMap` with the thing's own map (`this.Map`).
- For code without an owner, set `Current.Game.CurrentMap` to the right map around the call.
- For a world tick that needs "a map", choose a map that is the same on every peer, for example
  the player home map with the lowest `uniqueID`.
- Use `Prefs.DevMode && !MP.IsInMultiplayer` for dev-mode shortcuts.

```csharp
// Transpiler: Find.CurrentMap -> this.Map, inside an instance method of a Thing.
static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> code)
{
    var currentMap = AccessTools.PropertyGetter(typeof(Find), nameof(Find.CurrentMap));
    var thingMap = AccessTools.PropertyGetter(typeof(Thing), nameof(Thing.Map));
    foreach (var ci in code)
    {
        if (ci.Calls(currentMap))
        {
            yield return new CodeInstruction(OpCodes.Ldarg_0).MoveLabelsFrom(ci);
            yield return new CodeInstruction(OpCodes.Callvirt, thingMap);
        }
        else yield return ci;
    }
}
```

---

## 4. Unsynced player actions

A gizmo, float menu option, dialog button or window changes game state directly. Multiplayer does
not know about it, so only the clicking peer changes.

**Mechanism.** The player clicks, and the action writes a field, spawns a thing or starts a job in
interface code. No command goes to the server, so the other peers keep the old state until a tick
reads it.

**Symptoms.**

- A desync soon after a click on a modded building or pawn.
- The lab's fuzz bot logs a `FUZZ-NOCMD` line for such a click (see
  [desync-hunting.md, section 5](desync-hunting.md#5-soak-runs-with-bot-fuzzing)).
- After a rejoin the client resimulates the ticks without the click, so its resimulation differs
  from its session before the rejoin.

**Examples.**

- **RimFridge.** The "max items per cell" and "forbid animals" buttons changed the fridge only on
  the clicking peer, and haulers chose different cells. **Lab.** Desync in a fuzz run.
- **VFE Spacer, mechanite repair shelf.** The "auto-forbid" toggle flipped `shouldAutoForbid`
  locally. **Lab.** The client's resimulation after a rejoin had no click, and it diverged from the
  session before the rejoin.
- **Dubs Bad Hygiene, wash bucket and water trough.** The "auto refill" toggle flipped
  `allowAutoRefuel` locally. **Lab.** Found by `FUZZ-NOCMD TOGGLE-FLIPPED`.
- **VFE Deserters, "Deserter network" window.** Every purchase spent intel and spawned shuttles,
  raids or quests on the clicking peer only. **Code.**
- **Vehicle Framework, form caravan dialog.** The seat dialog wrote `CaravanHelper.assignedSeats`, a
  static that simulation code also reads. In Multiplayer the vehicle went through the vanilla
  caravan lord job. **Before/after.** The caravan scenario desynced before the fix and passed after.

**Fix pattern.**

- Register the method that the action calls: `MP.RegisterSyncMethod`.
- For a gizmo lambda, use `MP.RegisterSyncMethodLambda` or `MP.RegisterSyncDelegate`.
- Find lambdas by what their IL does (for example "stores to field X"), not by the compiler
  ordinal. Ordinals change when the mod changes.
- When the action uses local UI state (a shopping cart, a seat list), move the state change into a
  static synced method. Pass the UI state as arguments (IDs and counts).
- Validate the arguments again inside the synced method, because the game can change between the
  click and the execution.
- Register every sync handler on every peer, in the same order, at startup. Multiplayer numbers
  handlers by registration order ([section 16](#16-mod-settings-configs-and-builds-that-differ-between-computers)).

```csharp
[StaticConstructorOnStartup]
static class FooSync
{
    static FooSync()
    {
        if (!MP.enabled) return;
        // a public method that the gizmo calls
        MP.RegisterSyncMethod(typeof(Building_Foo), nameof(Building_Foo.SetMaxItems));
        // the first lambda in GetGizmos (prefer finding it by its IL)
        MP.RegisterSyncMethodLambda(typeof(Building_Foo), nameof(Building_Foo.GetGizmos), 0);
        // a synced static method that replaces a whole UI action
        MP.RegisterSyncMethod(typeof(FooSync), nameof(SyncedBuy)).CancelIfAnyArgNull();
    }

    // UI state travels as arguments. Re-check everything at execution time.
    static void SyncedBuy(Map map, List<ThingDef> items, List<int> counts) { /* ... */ }
}
```

---

## 5. Actions with two parts where only one part is synced

The action has two steps, and Multiplayer syncs only one of them because it already handles that
call. The other step runs only on the clicking peer.

**Mechanism.** The player clicks a float menu option or a button. Step A (not synced) changes state
on the clicking peer, then step B (synced, for example `TryTakeOrderedJob`) runs on every peer. On
the other peers step B runs without step A, so it fails or does something else.

**Symptoms.**

- Often no desync: the order "does nothing", or the job ends immediately on every peer.
- Sometimes a desync later, when a tick reads the state that step A left on one peer.

**Examples.**

- **Royalty, "Carry X to shuttle".** `FloatMenuOptionProvider_CarryToShuttle` first calls
  `TransporterUtility.InitiateLoading` (not synced), then orders a `HaulToTransporter` job
  (synced). On the other peer loading wasn't started, so the job failed for everyone. **Control.**
  With the fix the animal was loaded on host and client. Without it, the animal was never loaded.
- **Dubs Mint Menus, research queue "X" button.** It wrote `ResearchManager.currentProj = null`
  locally, then called the synced `RollQueue`. **Code.**
- **Misc. Robots, recharge call.** The pawn table wrote `SpawnRobotAfterRecharge = true`
  immediately on the clicking peer, and the synced command came later. **Code.**
- **Vehicle Framework, multi-pawn boarding.** The float menu action set boarding assignments and
  reservations locally. Only the inner `TryTakeOrderedJob` was synced. **Code.**
- **VFE Deserters.** `Quest.Accept` is synced, but the intel spend and the replacement quest
  generation around it weren't. **Code.**

**Fix pattern.**

1. Put both steps into one static method.
2. Register it as a sync method.
3. In interface code, call it and skip the original action.

```csharp
static bool Prefix(Pawn hauler, Pawn animal, CompShuttle shuttle)
{
    if (!MP.IsInMultiplayer || !MP.InInterface) return true;
    SyncedCarry(hauler, animal, shuttle); // registered sync method: one command
    return false;
}

static void SyncedCarry(Pawn hauler, Pawn animal, CompShuttle shuttle)
{
    // step A and step B, in the original order, on every peer
}
```

---

## 6. Other mods' patches on synced methods

Multiplayer syncs a method by inserting "send command and return" at the start of the method body.
Other mods' Harmony prefixes and postfixes are outside that body.

**Mechanism.** A player clicks, and the interface calls the synced method. Other mods' prefixes
run first, on the clicking peer only. Then Multiplayer's stub sends the command and returns, and
other mods' postfixes run, again on the clicking peer only. When the command executes, all patches
run again on every peer. If a `bool` prefix returns false, the stub never runs and no command is
sent at all.

**Symptoms.**

- A desync right after a click on a vanilla action that Multiplayer does sync.
- Double effects on the clicking peer (a dialog that opens twice, an extra command).

**Examples.**

- **Life Lessons, postfix on `Pawn_DraftController.set_Drafted`.** It removes a drafted teacher or
  student from the class lord. On the clicking peer this ran in the interface, so the lord gave out
  new jobs on that peer only. **Before/after.** A fuzz run desynced a few thousand ticks in, right
  after a draft during a lesson. The same seed with the fix ran 120,000 ticks clean.
- **Multiplayer Compatibility, VFE Security concealed turrets.** Its own prefix on the synced
  `CompConcealed.StartTransition` did the work and returned false, so the turret deployed on the
  clicking peer only. **Before/after.** Two runs desynced after the bot pressed the button. The same
  seed with the fix ran clean, and the same click sent a command.
- **Vehicle Framework, `WorldSelector.AutoOrderToTileNow`.** For a vehicle caravan, its prefix
  started the path itself and returned false, so only the clicking player's caravan moved. **Code.**
- **Several mods on `ResearchManager.FinishProject`.** VFE Tribals, VEF quest chains, Dubs Mint
  Menus, Research Reinvented and Fortified Features Framework have postfixes on this method. They
  ran on the clicking peer for the dev "finish research" button. **Code.**
- **Life Lessons, `CreateSurgeryBill` prefix.** It showed its dialog on the issuer in the interface
  and again on every peer at execution. **Code.**

**How to find them.** The lab harness logs `SYNCPATCH` lines on the host, one for each foreign
patch on a synced method. Review each one.

**Fix pattern.** Patch the foreign patch method itself and skip it in interface code. A skipped
`bool` prefix must return true so that the Multiplayer stub runs.

```csharp
static void GuardForeignPatch(Harmony h, MethodInfo foreignPatch)
{
    string guard = foreignPatch.ReturnType == typeof(bool) ? nameof(SkipBool) : nameof(SkipVoid);
    h.Patch(foreignPatch, prefix: new HarmonyMethod(typeof(Guards), guard) { priority = Priority.First });
}

public static bool SkipVoid() => !(MP.IsInMultiplayer && MP.InInterface);

public static bool SkipBool(ref bool __result)
{
    if (!(MP.IsInMultiplayer && MP.InInterface)) return true;
    __result = true;  // let the original method (Multiplayer's stub) run
    return false;
}
```

---

## 7. Static state that survives a reload

Static fields keep their values when a game is loaded in the same process. Multiplayer reloads in
the same process at every join point and at every rejoin, but a joining player loads in a fresh
process.

**Mechanism.** While the host plays, a static list or cache fills with objects of this game. When
a player joins, every connected peer saves and reloads in the same process, and the statics keep
the old objects. The joining peer starts with empty statics. The old objects still report
`Spawned`, and `Thing.Map` resolves through the map index, so they act on the new map with the
same index. Host and joiner then make different decisions from these statics.

**Symptoms.**

- A desync soon after a join or a rejoin, never before the first one.
- A job or an action that exists on one peer only (a "ghost" target).
- A rejoined client's resimulation differs from its own session before the rejoin.

**Examples.**

- **Vanilla, per-tick caches.** `IncidentWorker.lastCheckCanRunTick` remembers "can run" for tick
  T. A rejoining client reached tick T again and reused the old answer, so it skipped two `Rand`
  calls in `TryFindShipChunkDropCell` and ship chunks fell elsewhere. **Before/after.** A map
  desynced in three of three runs. After this fix and the power net fix in section 9, it ran
  120,000 ticks with three rejoins clean. Similar caches are `QuestScriptDef.lastCheckCanRunTick`,
  `Fire.lastFireCountUpdateTick`, `LargeBuildingCellFinder.lastCalculatedCandidatesTick`,
  `Region.cachedSafeTemperatureRanges` and `GravshipUtility.lastCachedEngineTick`.
- **Hospitality, guest lookup during load.** `IsGuest()` looks in a static array of map
  components. A fresh process found nothing there during map load and dropped the guest's Joy need,
  while the host's reload found the previous component and kept the need. **Real play.** "Wrong
  random state on map 1" with a guest reading a book.
- **VFE Tribals, `LargeFire`.** A static `HashSet` of fires was never cleared. After a join point
  the host offered a colonist a job on a pre-reload fire that the clients never saw. **Lab.**
- **Fortified Features Framework.** `CompShieldingDevice.cache` kept stale twins, and an
  incident-blocking device was picked from it by `RandomElement`. The sensor-door count doubled
  with each reload. **Code.** Found by an audit of static collections.
- **LWM's Deep Storage, `MapComponentDS`.** A per-cell capacity cache wasn't saved and depended on
  each peer's UI history. After a rejoin the client started empty, and the host kept stale entries.
  **Lab.** The client self-comparison found a hauler that chose another cell in the resimulation.

**Fix pattern.**

- Clear the statics in prefixes on `Game.LoadGame` and `Game.InitNewGame`.
- Set "computed at tick" stamps to -1, a value that never equals `TicksGame`.
- When the state matters, save it with the game (section 8) and restore it after load.

```csharp
[HarmonyPatch(typeof(Game), nameof(Game.LoadGame))]
static class ResetStatics_Load { static void Prefix() => ResetStatics.Run(); }

[HarmonyPatch(typeof(Game), nameof(Game.InitNewGame))]
static class ResetStatics_New { static void Prefix() => ResetStatics.Run(); }

static class ResetStatics
{
    public static void Run()
    {
        SomeMod.Cache.Clear();
        SomeMod.lastComputedTick = -1;   // never equals TicksGame
    }
}
```

---

## 8. State that is not saved or is re-rolled on load

A joining or rejoining peer gets the game from a save, and anything that the save doesn't hold is
recomputed. If the recomputed value differs from the live value, the peers diverge.

**Mechanism.** A field lives only in memory, or a spawn method rolls a new random value. The host
keeps the live value, while a joining peer loads the save and computes a new one. The two values
differ from the first tick after the join.

**Symptoms.**

- A desync after a join or a rejoin while a specific activity runs (fishing, treatment, training).
- Timers that end at different ticks on host and client.

**Examples.**

- **Vanilla Fishing Expanded, `JobDriver_Fish`.** `fishingSkill` (catch duration) and the captured
  rotation (catch cell) weren't saved, and `MakeNewToils` also turned the pawn during loading.
  **Code.** A lab run with forced rejoins during fishing passed after the fix.
- **MedPod.** Treatment progress wasn't saved, only `allowGuests`, so a joining player loaded every
  running pod as idle. Some values live in statics shared by all pods. **Code.**
- **Values re-rolled on spawn.** VWE Non-Lethal `Gas_TearGas.SpawnSetup` re-rolls `destroyTick`,
  and VQE Ancients `CompKickablePower.PostSpawnSetup` re-rolls its countdown. Both also run on the
  re-spawn after a load. **Code.**
- **Flickable Storage, `GlobalStorageTracker.cull()`.** It runs on every save and drops the state
  of a storage that shares its cell with a stockpile. In Multiplayer only the host saves, so the
  host reset such storages and the clients didn't. **Lab.** Haulers chose different cells right
  after the bot flicked storages.
- **Cut plants before building.** The mode toggle lives in a static that is never saved, so a
  joining player got the default mode. **Code.**

**Fix pattern.**

- Save the field: a postfix on `ExposeData` with `Scribe_Values.Look`.
- For a value rolled in `SpawnSetup`, keep the loaded value when `respawningAfterLoad` is true.
- For statics, add a `GameComponent` that saves and restores them.
- Test with forced rejoins in the middle of the activity.

```csharp
[HarmonyPatch(typeof(JobDriver_Foo), nameof(JobDriver_Foo.ExposeData))]
static class JobDriver_Foo_Save
{
    static void Postfix(JobDriver_Foo __instance) =>
        Scribe_Values.Look(ref __instance.unsavedField, "mp_unsavedField", 0);
}
```

---

## 9. Collection order and object hashes

The simulation picks from a list or a set with `RandomElement`, or takes the first match. When the
order differs between peers, the same random value selects a different item.

**Mechanism.** On the host, a list's order follows the game's history (connections, rebuilds,
removals). On a peer that loaded the save, it follows the save's spawn order. So `RandomElement`
with the same `Rand` state returns a different item.

In the game's Mono runtime, `Dictionary` and `HashSet` enumerate in slot order, not hash order.
Slot order matches insertion order until something is removed. A later add then reuses the freed
slot, so the order depends on the whole add and remove history.

**Symptoms.**

- A desync after a join or a rejoin, in code that chooses "one of several".
- The state diff shows the same items in a different order.

**Examples.**

- **Vanilla, `PowerNet`.** It switches a random consumer on or off with `RandomElement()` over
  `powerComps` and shuffles `batteryComps`. The list order differed between the host and a peer
  that loaded the save. **Before/after.** Seen on the same map as the incident cache in section 7.
- **Pick Up And Haul.** Hauled items live in a `HashSet`. Unloading sorts by category and def with a
  stable sort, so equal defs keep the set's order. A joiner builds the set in one pass, while the
  host's set has a long history. **Lab.** Divergence a few hundred ticks after rejoins.
- **More Faction Interaction, `MapComponent_GoodWillTrader.NextFactionInteraction`.** It seeds
  `Rand.PushState(faction.loadID ^ faction.GetHashCode())`. `Faction` doesn't override
  `GetHashCode`, so the value is an object identity hash. **Code.**
- **VEF powered and heated terrain.** The tick phase came from an object identity hash. **Code.**
- **Vehicle Framework, `CanReachBiggestMapEdgeRoom`.** On a tie it took the first room of a
  concurrent set, so the result depended on room IDs and on the computer's core count. **Code.**

**Fix pattern.**

- Sort before you pick, by `thingIDNumber` (then by a second stable key).
- Rebuild a `HashSet` in ID order before the code enumerates it. A cleared set enumerates in
  insertion order.
- Replace `GetHashCode()` of runtime objects with a hash of a saved ID (`loadID`, position).
- Break ties by position.

```csharp
// Postfix after the net is rebuilt: same order on every peer.
static void Postfix(PowerNet __instance)
{
    if (!MP.IsInMultiplayer) return;
    __instance.powerComps.SortBy(c => c.parent.thingIDNumber);
    __instance.batteryComps.SortBy(c => c.parent.thingIDNumber);
}
```

---

## 10. Rand and other random sources outside the synced stream

Multiplayer seeds `Verse.Rand` identically on every peer inside ticks and commands. Any extra
`Rand` call on one peer shifts that peer's stream, and other random sources are never in sync.

**Mechanism.** Code calls `Rand` only when a condition is true on this peer (the camera sees the
spot, the game is loading). That advances this peer's `Rand` stream but not the other peers'
streams, so every later random roll differs.

**Symptoms.**

- "Wrong random state on map N" with a trace that points at visual code (motes, flecks, effects).
- The desync depends on where the camera is.

**Examples.**

- **Fortified Features Framework, `CompCastFlecker.BurstFleck`.** Turret and mortar muzzle dust drew
  `Rand` only when `GenView.ShouldSpawnMotesAt` was true. So every shot shifted the map stream on
  the peer that looked at it. **Code.** It matches a report that mortars desync when enemies are on
  the map.
- **VEF projectiles.** `Rand` was drawn inside `ShouldSpawnMotesAt` gates during the tick. **Code.**
- **Blood Animations.** Bullet casings are thrown only where `ShouldSpawnMotesAt` is true, and the
  casing mote uses `Rand`. **Code.** We also turned off the blood and casing filth option after
  desyncs, and we don't know their exact cause.
- **Vanilla Food Variety Expanded.** Diet generation (`RandomElement`, `InRandomOrder`) also ran at
  load time in `FinalizeInit`, when the `Rand` state isn't the host's. **Code.**
- **Life Lessons, `LessonPlan`.** A field initializer used `UnityEngine.Random` for the plan color.
  **Code.**

**Fix pattern.**

- Isolate view-dependent randomness with `Rand.PushState()` and `Rand.PopState()`. Keep the
  simulation's own rolls outside the pushed block.
- Seed randomness that runs at load time per object (`Rand.PushState(pawn.thingIDNumber)`).
- Derive "random" cosmetic values from a stable ID.
- In lab and test code, use `System.Random`. Never touch `Verse.Rand` from a test driver.

```csharp
if (GenView.ShouldSpawnMotesAt(pos, map))
{
    Rand.PushState();          // the stream continues from here, and is restored after
    try { SpawnCasingMote(pos, map); }
    finally { Rand.PopState(); }
}
```

---

## 11. References that Multiplayer cannot resolve

Multiplayer writes command arguments by reference and resolves them on each peer through its own
registry (`ScribeUtil.sharedCrossRefs`) and through sync workers. A reference that it can't
resolve arrives as null.

**Mechanism.** A synced command carries an object, for example a `Job` with `job.lord`. When the
object's type isn't in the registry, or the sync worker sends only part of it, every peer receives
null or a copy. The command then fails the same way on every peer, or it does something other than
intended.

**Symptoms.**

- Usually no desync: the order "does nothing" on every peer.
- The log shows "Could not resolve reference to object with loadID ..." or a null reference in the
  first toil of a job.

**Examples.**

- **Lords in synced jobs.** `Lord` objects aren't in `sharedCrossRefs`. Life Lessons' "rejoin
  class" order built an `AttendClass` job whose first toil called `job.lord.AddPawn`. The lord was
  null on every peer ("Could not resolve reference to object with loadID Lord_58"), so the student
  stood and walked away. The same error hit a `GiveToPawn` job. **Control.** With the fix the student
  returned to the lesson and the snapshots matched. Without it, the same error as in real play.
- **VFE Empire, hierarchy "Invite".** Multiplayer Compatibility attaches a thing-ID transform to the
  field path `CS$<>8__locals1/pawn`. In the current VFE Empire the field is one closure deeper, so
  the registration threw at startup and the invited noble went through the default `Thing`
  serializer. **Code.** The startup error is real. The "arrives as null" result comes from reading
  the serializer.
- **Multiplayer Compatibility, Vehicle Framework arrival actions.** The sync worker sent only the
  type name. "Attack settlement" and "land at site" arrived without `arrivalModeDef`, and the
  aircraft never landed. **Code.**
- **Sensible Bed Ownership.** Multiplayer Compatibility syncs its `TryUnassignPawn` prefixes. On
  execution Multiplayer passes a deserialized copy of a `ref` list argument, not the bed's own
  list, and the mod then threw on every peer. **Lab.**
- **Life Lessons, `PioneeringComp`.** It is a `ThingComp` subclass that isn't in
  `parent.AllComps`, and Multiplayer's implicit comp worker throws on it. **Code.**

**Fix pattern.**

- Register the missing type in `sharedCrossRefs` when it is created and after load, and unregister
  it when it is removed. The registry is internal, so use reflection.
- Write a `SyncWorker` that sends a stable ID and resolves it on read. Read exactly what the writer
  wrote, even when resolution fails.
- Fix the field path of a sync delegate when a mod changes its closures.

```csharp
// Lords: keep them resolvable in Multiplayer's registry (reflection, no compile-time reference).
var getShared = AccessTools.PropertyGetter(AccessTools.TypeByName("Multiplayer.Client.ScribeUtil"), "sharedCrossRefs");
// postfix LordManager.AddLord     -> ((LoadedObjectDirectory)getShared.Invoke(null, null)).RegisterLoaded(lord)
// prefix  LordManager.RemoveLord  -> Unregister(lord)
// prefix  MapDeiniter.Deinit      -> Unregister every lord of the map
// postfix ScribeLoader.FinalizeLoading (game load) -> RegisterLoaded every lord of every map

// Custom types: sync by a stable ID.
MP.RegisterSyncWorker<LessonPlan>(SyncPlan);
static void SyncPlan(SyncWorker sw, ref LessonPlan plan)
{
    if (sw.isWriting) sw.Write(plan.id);
    else { int id = sw.Read<int>(); plan = Data.Plans.FirstOrDefault(p => p.id == id); }
}
```

---

## 12. Shared ID counters used by interface code

`UniqueIDsManager` holds shared counters for things, pawns, messages, letters and more, and
Multiplayer traces `GetNextID`. When one peer takes an ID that the others don't take, the counters
diverge.

**Mechanism.** Code on one peer only creates a historical message, a letter, a pawn or a thing. Its
constructor takes the next shared ID on that peer, so the counters differ and the trace hash differs
at the next check.

**Symptoms.**

- "Trace hashes don't match" or a random state message right after an action, even when all `Rand`
  states still match.
- The first differing trace entry is a `GetNextID` call.

**Examples.**

- **Multiplayer and vanilla, cave plant warning.** Choosing a cave plant or a plant that dies in
  light for a lit growing zone is synced. But Multiplayer runs
  `Command_SetPlantToGrow.WarnAsAppropriate` only for the clicking player. The warning is a
  historical message, so it took a message ID on that peer only. **Before/after.** A fuzz run
  desynced at about tick 14,000 after the bot chose a mushroom. The same map and seed with the fix
  ran 120,000 ticks clean.
- **Vanilla duplicate-message check.** `Messages.Message(string, ...)` skips a message whose text and
  targets equal a message still on screen. Messages stay on screen for 13 seconds of real time, per
  peer, so one peer took the ID and the other didn't. We saw it with MedPod's "treatment complete"
  for the same patient. **Lab.** All `Rand` states matched, and only the message ID differed. It
  depends on real time, so a repeat without the fix didn't hit it again.
- **Numbers.** Opening the table generates pawns in interface code (`AncientSoldier`, `Thrumbo`) to
  build stat lists. Their relatives became world pawns on that peer and ticked in the world.
  **Real play and control.** It caused a desync in our first real game. On a copy of the real save,
  a desync came after the fifth opening. With the fix, 60 openings were clean.
- **Fortified Features Framework, camouflage and ladar notices.** Simulation code chose a letter or
  a message by `RealTime.LastRealTime > lastNotified + 60`, and letters and messages take different
  shared IDs. **Code.** Found by a scan for real-time APIs in simulation code.
- **Research Reinvented.** Interface calls generated research opportunities and bumped the
  opportunity ID counter. **Code.**

**Fix pattern.**

- A warning that only the clicking player sees must be non-historical (`historical: false`).
  Multiplayer gives non-historical messages a local negative ID.
- In simulation code, always construct the `Message`, then call `Messages.Message(Message, bool)`.
  That overload still drops duplicates for display.
- Never generate pawns or things in interface code. If a mod does, prevent relatives and world pawns
  for those pawns.
- Base simulation decisions on game ticks, not on real time.

---

## 13. Threads and real time

Every peer must get every result on the same tick. Work on another thread, or work timed by real
seconds, lands on a tick that depends on the machine.

**Mechanism.** A tick starts work on a background thread, or schedules it after N real seconds. The
result arrives after a number of ticks that depends on CPU speed, core count and frame rate. A peer
that catches up after a rejoin runs many ticks per second, so its result arrives at a very
different tick.

**Symptoms.**

- Desyncs right after a rejoin, more often the more content of one framework the pack has.
- Exceptions inside `Rand` or in a world tick on one peer only.

**Examples.**

- **Vehicle Framework, pathing threads.** It computed path grids, region updates and path requests
  on a dedicated thread per map and in tasks. Multiplayer Compatibility moved some entry points to
  the main thread, but not all. **Before/after and bisection.** With more vehicle mods every rejoin
  run desynced (5 of 5). With threads off in Multiplayer, 0 desyncs. Removing vehicle mods one at a
  time didn't stop it, so the cause was the framework.
- **Vehicle Framework, world path grid.** `WorldVehiclePathGrid` recalculated all world grids with
  `Task.Run` on the first tick after load and once per day. **Code.** Running it inside the tick
  removes the desync but freezes the game (see
  [The world path grid freeze](#the-world-path-grid-freeze) below).
- **Vehicle Framework, spawn and paratroopers.** `VehiclePawn.SpawnSetup` queued its position claim
  to the main thread, which raced with an asynchronous load. A failed paratrooper drop waited
  4000 ms of real time and then used `Rand`. **Code.**
- **Multiplayer's trace lookup.** The desync tracer runs inside `Rand`. It enumerated Harmony's
  shared dictionary of originals without Harmony's lock. A mod that patched on another thread
  made it throw "Collection was modified" inside `Rand` on one peer. **Real play and control.** One
  real desync in a caravan world tick. A lab scenario that patches from a background thread
  reproduced it without the fix and not with it.

**Fix pattern.**

- In Multiplayer, run the work synchronously in the tick that started it.
- Replace real-time delays with tick delays, or run the delayed body immediately.
- Parallel work inside one tick is fine if the result doesn't depend on thread timing. Each worker
  writes its own slice and reads only data that nothing writes during the pass. Check it against the
  original sequential result (see [The world path grid freeze](#the-world-path-grid-freeze)).
- Take the same lock as the writer when you enumerate a shared collection.
- Work that only reads a finished snapshot and touches no game state can move off the tick (see
  [The host autosave freeze](#the-host-autosave-freeze)).

### The world path grid freeze

Running threaded work synchronously removes the desync, but it can cost a lot of time. Vehicle Framework's
world path grid is the case we measured.

Once per in-game day, and on the first tick after a load, Vehicle Framework recalculates the path
grid of every vehicle type on every world tile. In single player it does this on a background
thread. In Multiplayer that result would arrive after a different number of ticks on each computer.
So our sync-fix mod ran the work inside the tick, on every peer (**Code**). Our colony's world has 73
vehicle types and 295,732 tiles. There the pass froze the game for both players for 8.1 s once per
day and 17 s after a load (**Lab**).

Our fix keeps the work inside the tick, so every peer still gets the result on the same tick. It
makes the pass much faster:

- Vehicle types with equal pathing inputs get equal grids. The inputs are the impassable flags, the
  river, biome, hilliness and road cost tables, and the winter cost setting. The fix computes each
  distinct set of inputs once and copies the grid to the other vehicle types.
- The tiles are split into chunks that run on all CPU cores inside the tick (`Parallel.For`). Each
  chunk writes only its own slice of its own array. It reads only data that nothing writes during
  the pass: the world grid, the defs, the settings and the previous day's winter values. So the
  result doesn't depend on thread timing. A tile whose calculation throws becomes impassable, the
  same way on every peer.
- Vehicle Framework's own cost function allocates memory on every call, and Mono's allocator takes
  one global lock. So calling that function from many threads was barely faster than from one
  (**Lab**). Instead, the fix reads each tile's inputs once and repeats Vehicle Framework's formula on
  them, operation by operation.
- Vehicle Framework rebuilds a grid owner's reachability regions after each vehicle type whose
  passability changed. The last rebuild always sees the owner's final grid. So rebuilding each
  affected owner once, after all grids are done, gives the same regions. The owners run in
  parallel, each with its own state.
- The winter values are updated after the grids, as in Vehicle Framework.

The copied formula is a speed rewrite of another mod's method, so it follows the rules in
[modpack-building.md, section 6](modpack-building.md#6-a-separate-sync-fix-mod-for-fixes). It runs
only with the exact Vehicle Framework assemblies it was checked against (by MVID), and only while
no other mod patches the methods involved. Otherwise it calls Vehicle Framework's own function,
which gives the same result more slowly. A lab-only command-line switch runs Vehicle Framework's
original sequential pass from the same starting state. It compares the grids, the winter values
and the regions bit for bit. It also repeats the fast pass, so equal results show that thread
timing doesn't matter.

With the fix, the pass took 0.14 s per day and 0.37 s after a load. The results were bit-identical
to the original (**Lab**, on our real colony save). A 70,000-tick run with a host and a
client had 0 desyncs (**Lab**).

### The host autosave freeze

The Multiplayer host autosaves once per in-game day by default. The save runs inside a "long event"
on the host. While the host is in a long event, the server freezes the game for all players. Inside
that event Multiplayer builds the save in memory, then compresses it into a zip file on disk
(**Code**; we measured the freeze in the **Lab**).

Only the first part has to stay in the event, because the game's save code must run on the main
thread. A fix can compress and write the zip on a worker thread after the game continues. That
can't desync, because the worker reads only the finished in-memory save and touches no game state.
The details that matter:

- Multiplayer stamps the save with the current timer tick while it writes the zip. On the worker
  thread, use the tick captured when the save was built, not a later one, so the stamp matches the
  saved state.
- Write to a temporary file and replace the old autosave only when the write is complete, as
  Multiplayer does. An interrupted write then never damages the previous autosave.
- Make the next save and quitting the game wait for an unfinished write. If the previous write was
  still running, choose the autosave slot again after it ends. The unfinished file's old date can
  make its slot look like the oldest.
- Post the "saved" message and any error from the main thread (through Multiplayer's main-thread
  queue), as a non-historical message ([section 12](#12-shared-id-counters-used-by-interface-code)).
- Keep manual saves and desync replays on the original path.

The in-memory part of the save is still a freeze (**Lab**).

---

## 14. Exceptions on one computer only

An exception inside a tick cuts the rest of that step short. If it happens on one peer only, that
peer skips work that the others do.

**Symptoms.**

- One peer's log has an exception that the other log doesn't have.
- The first differing trace comes right after the exception.

**Examples.**

- **Multiplayer's trace lookup.** "Collection was modified" inside `Rand` (section 13). **Real play and control.**
- **Native ARM (Apple Silicon).** Multiplayer's trace code reads x64 machine code from the stack, so
  on a native ARM build every trace threw "Unknown function header" inside `Rand`. **Lab.**
  Cross-platform runs with traces switched off on ARM were clean. Multiplayer skips the trace
  comparison when one side has no traces, and it still compares random states, maps and commands.

**Every pack needs this ARM fix** on the checked versions when a player uses an Apple Silicon Mac.
Without it, the pack doesn't work in Multiplayer on the Mac (**Lab**). The fix is in
[windows-and-mac.md](windows-and-mac.md#the-two-fixes-a-mac-needs), our PC and Mac test runs are in
[What works](windows-and-mac.md#what-works), and
[modpack-building.md](modpack-building.md#fixes-every-pack-needs) lists it with the other baseline
fixes.

**Exceptions on every peer aren't desyncs.** They break features, so treat them as normal bugs.
Examples:

- an unworn VEF shield armor that threw on every tick (`CompShieldBubble.Reset` dereferenced the
  missing wearer);
- Rimatomics "dump shells" on an empty weapon;
- Sensible Bed Ownership on an unspawned bed.

---

## 15. Different call paths into the simulation

The trace hash includes the call stack of each `Rand` call. The same game state reached through a
different caller looks like a desync.

**Mechanism.** A patch runs simulation steps from its own code, or one stack frame deeper than
Multiplayer does. The `Rand` calls are the same, but their stacks differ, so Multiplayer reports
"Trace hashes don't match".

**Examples.**

- **A frame-pacing patch in our own sync-fix mod.** It ran extra simulation steps per frame. One
  version called the tick from its own postfix. Another version ran a due command on an extra step,
  one stack frame deeper than on the other peer. The fix lets commands run only where unpatched
  Multiplayer runs them. **Control.** Without the fix, concurrent fuzz runs desynced after six
  commands. With the fix, 269 commands gave 0 desyncs.
- **Instrumenting profilers.** They add frames to every stack, so in a profiled run only the random
  states can be compared. **Lab.**

**Fix pattern.**

- Keep the exact unpatched call chain for anything that can call `Rand`.
- Run extra steps inside Multiplayer's own loop, never from a new caller.
- Run commands only from the same place as unpatched Multiplayer.

---

## 16. Mod settings, configs and builds that differ between computers

Every peer must run the same code with the same data, and mod settings are part of that data.

**Examples.**

- **Line endings.** Windows and macOS write settings files with different line endings. So identical
  settings counted as different between the PC and the Mac. **Lab.** The fix is in
  [modpack-building.md, section 4.3](modpack-building.md#43-line-endings-between-windows-and-macos),
  and the Mac setup in [windows-and-mac.md](windows-and-mac.md#the-two-fixes-a-mac-needs).
- **Settings that feed the simulation.** Roads of the Rim costs, Vanilla Fishing Expanded catch
  multipliers, Deep Storage capacity rules, RimFridge limits. OgreStack re-splits stacks on save, and
  No Burn Metal and LightsOut rewrite defs when you tick a box. **Code.**
- **Settings that are empty until a tab opens.** RunAndGun's weapon lists stay empty until someone
  opens its settings tab, and an empty list makes every weapon "heavy". **Code.** Fill them from defs,
  the same way on every peer.
- **Different builds of a sync-fix mod.** Multiplayer numbers sync handlers by registration order.
  A host with an older build and clients with a newer build had shifted numbers. The same
  command meant "assign teacher" on one peer and "create plan" on another. **Lab.** The game diverged
  tens of thousands of ticks later.

**Fix pattern.**

- Ship the whole `Mods` folder and the `Config` folder as one identical copy to every player (see
  [modpack-building.md, section 3](modpack-building.md#3-freeze-exact-mod-copies)).
- Lock settings windows that change the simulation while in a Multiplayer game.
- Register sync handlers unconditionally, in a fixed order, on every peer. Don't register them
  based on a setting, a scenario or a command-line flag.
- Normalize text before you compare or hash configs.

**Translations.** We found no desync caused by translated text, but language packs are mod files,
so keep them identical anyway.

---

## 17. Multiplayer bugs around joins and rejoins

These are bugs in Multiplayer itself, in the checked version (see the
[README](../README.md#scope)). They hit any pack, and all three have tested fix patterns.
**Every pack on the checked versions needs these fixes** in its sync-fix mod.
[modpack-building.md](modpack-building.md#fixes-every-pack-needs) lists them with the other baseline
fixes.

- **Command order after a join.** With `consistentCommandOrder` every peer runs all commands from
  one queue in arrival order. The join data, however, stores map commands per map, and a joiner
  loaded them into per-map queues. So commands on the same timer tick ran in a different order on
  the joiner. This happens when the server waits for a joining player while the other player keeps
  clicking. The desync message is "Random state from commands doesn't match". **Control.**
  Reproduced with Core and Multiplayer only: it desynced without the fix and not with it. Your
  sync-fix mod needs to store every command in the join data's global list, in arrival order.
  The client needs the same rule for commands that arrive while it's still loading. Without it, a
  rejoining client runs them out of order or loses some. **Control.** Under a burst of commands
  during the rejoin, every load without the fix lost commands and most desynced; with the fix, no
  load lost a command or desynced. So the fix must be in the host's game and in every client's game.
- **Server drops a rejoining player.** The server switches the connection to its loading state
  immediately. The client still sends frame-time and cursor packets for a few frames. The
  server has no handler for them and disconnects the player. **Lab.** Your sync-fix mod needs to
  keep the connection open from the rejoin request until the loading ends.
- **Lost desync report.** The desync window writes the report about 5 seconds after it opens, so
  clicking "Try resync" before that loses the report. **Real play.** A fix can write the report
  before the rejoin starts. The harness's `LabPlay.cs` shows this pattern in a prefix on
  `Rejoiner.DoRejoin`. Without such a fix, wait until the report exists before you click "Try
  resync".

---

## Not desyncs, but broken in Multiplayer

These don't cause a desync, but they still break the game for players.

- **Multiplayer Compatibility patches for old mod versions.** A patch that throws in its
  `LatePatch` skips the rest of that method. The Hospitality patch threw on a removed field, so its
  cache clearing and its guest tab fix were never applied.
- **Dialogs opened in the simulation.** They open on every peer. A synced "confirm" must close them
  everywhere, and a second confirm from another player must do nothing.
- **Delegates in persistent dialogs.** Multiplayer saves an open negotiation dialog with its option
  delegates. On load it doesn't restore the link from a nested closure to its outer closure.
  Use a flat closure.

---

## When a mod cannot be fixed

- Switch off the feature in the mod's config, and lock the setting (Blood Animations casing filth).
- Switch off one event whose state isn't saved (an event that would desync a player who joins
  during it).
- Limit the mod to the moments when it's safe, or keep it for single player only (see Map Preview in
  [modpack-building.md](modpack-building.md#14-mods-that-need-extra-work)).
- Drop the mod.

---

## Checklist for a mod audit

Search the mod's assemblies for these patterns. Each hit is a candidate, not a bug, so read the code
around it.

1. `Find.CurrentMap`, `Find.Selector`, `Find.CameraDriver`, `Prefs.DevMode`,
   `DebugSettings.godMode` in tick or command code.
2. `ShouldSpawnMotesAt`, `InViewOf` or other camera checks around `Rand` calls.
3. Overrides of `UpdateRateTicks` that read the camera or the current map.
4. Writes in getters, inspect strings, `ITab.FillTab`, gizmo construction, alerts and tooltips.
5. Simulation work in `MapComponentUpdate`, `WorldComponentUpdate`, `GameComponentUpdate` or
   `DrawPos`.
6. Gizmo and float menu actions that change state without a sync registration.
7. Harmony patches on methods that Multiplayer syncs (vanilla commands such as `set_Drafted`,
   `TryTakeOrderedJob`, `AutoOrderToTileNow`).
8. Static fields and static collections that hold game objects. Check that they reset on load.
9. Fields that `ExposeData` doesn't save. Values rolled in `SpawnSetup`.
10. `RandomElement`, `First` or `Take` over lists or sets whose order depends on history.
11. `GetHashCode()` of runtime objects used as a seed or a key for decisions.
12. `UnityEngine.Random`, `System.Random`, `DateTime.Now`, `Time.realtimeSinceStartup`,
    `Time.frameCount`, `Time.deltaTime`, `Environment.TickCount` in simulation code.
13. `Task.Run`, `ThreadPool`, `new Thread`, main-thread queues and debouncers.
14. Historical messages, letters and pawn generation in interface code.
15. Custom types in synced arguments without a sync worker. `Lord` references in jobs.
16. Settings that the simulation reads.
