# Translations and the start-up log

This guide has two parts. [Part 2](#part-2-the-start-up-log) covers the start-up log and the error
window that pops up while the game loads, and it matters to every pack, English included.
[Part 1](#part-1-translations) covers translations and only matters if you play in another
language.

Most fixes here are code in your own sync-fix mod: the translation overrides (section 2), the
DefInjected filter (4), the grammar rule fix (5), the stem search (7) and the error downgrade (11).
Two tools need the lab: the text export (6.1) and the load log (9). Without the lab you can still
read `Player.log`, but it often lacks the callers' stacks.

Terms and evidence tags are explained in the [README](../README.md#terms). The pack itself, its own
mods and the load order are in [modpack-building.md](modpack-building.md). The lab commands for the
text export and the load log are in [lab-reference.md](lab-reference.md).

## Part 1. Translations

Skip this part if your pack is in English.

### 1. How RimWorld picks a translation

RimWorld reads the language folders of all active mods in load order and keeps the first value it
finds for each key (**Code**, **Lab**). A later value for the same key doesn't replace it. So a
translation mod that loads last can't fix another pack's text with a normal language file. That
takes code.

Don't edit the other pack's files either, because a Workshop update overwrites your edit. See
[modpack-building.md](modpack-building.md#6-a-separate-sync-fix-mod-for-fixes).

### 2. The override mechanism

Your sync-fix mod can replace keys after the game loads the language data and before it injects the
texts into defs.

#### 2.1 The files

Put the overrides in a folder that the game doesn't load by itself:

```
<translation mod>/Overrides/<language folder>/Keyed/*.xml
<translation mod>/Overrides/<language folder>/DefInjected/<DefType>/*.xml
```

The files use the normal RimWorld `LanguageData` format, and both computers get the same files, like
any other translation file. An override is text only and doesn't touch game state.

Write the English original as a comment above each key, so a reviewer can check the meaning without
starting the game.

#### 2.2 The code

Your sync-fix mod applies the override files right after the game loads the language data. Each key
goes into the `DefInjectionPackage` that already holds it, because several mods can share one short
def type name. Each Dubs mod, for example, has its own `DubsModOptions` def type.

A list field needs a list injection with `<li>` items, and a string field needs a plain value. A key
of the wrong kind doesn't apply, so take each key's kind from a text export of the running game.

A text export of the running game showed every override in place and no new untranslated keys
(**Lab**).

### 3. One language file per relative path

RimWorld loads only one file per relative path inside a mod (see
[modpack-building.md](modpack-building.md#23-one-file-per-relative-path)), and that rule hits
language files too. For example:

```
1.6/FishTraps/Languages/<Language>/Keyed/Keys.xml
1.6/MortarAccuracy/Languages/<Language>/Keyed/Keys.xml
```

Both files have the relative path `Languages/<Language>/Keyed/Keys.xml`, so only one of them loads.

It's easy to hit this when a build script writes files under their English names into one
translation mod. In our pack, a rebuild dropped the keyed texts of two mods this way.

To fix it, after each build of the translation mod:

1. Rename each language file to `<LoadFolder>__<name>.xml`.
2. Leave a file alone if its name already has `__`.
3. List all relative paths again, ignoring case.
4. Stop with an error if two files still have the same relative path.
5. Check the result with a text export of the running game.

### 4. A DefInjected folder that is not a def type

One bad folder name in any translation pack can stop the texts of other packs from being injected.

Here's why (**Code**, **Lab**). `LoadedLanguage` turns each `DefInjected` folder name into a type,
but it doesn't check that the type is a `Def`. A translation pack of Dire Raids (Continued) has a
folder `StoryTeller`, which resolves to the class `RimWorld.Storyteller`, and that isn't a `Def`.
`DefInjectionPackage.InjectIntoDefs` then calls `DefDatabase<T>` with that type and throws. The game
logs "Critical error while injecting translations into defs: Invalid generic arguments" at every
start. It also skips the packages that come after the bad one in the list.

Fix it in your sync-fix mod, before the injection. Remove each package whose type is null or not a
`Def`, and log one message with the names of the removed folders. Such a package could never apply
to a def anyway.

With this fix the error went away, and the text export showed no text that had turned back to
English (**Lab**).

### 5. Broken grammar rules in an official translation

An official translation can have broken grammar rules. One official translation of the Odyssey DLC
has broken rules in `NamerUniqueWeapon`, the rules that name unique weapons.

A rule key has the form `keyword_gender(p=weight)`, with the weight last (**Code**, **Lab**). The
official file has `weapon_noun(p=2)_mas`, with the weight before the gender suffix. It also glues
two rules into one line: an untranslated English rule, then the masculine rule. The game logs "Bad
string pass" for these rules. The grammar resolver then fails on a missing keyword and tries again
in English, so unique weapons get English names.

The fix in your sync-fix mod:

1. Read the rule list from the official DLC language file.
2. Change each `name(p=N)_gender` to `name_gender(p=N)`. For example, `weapon_noun(p=2)_mas` becomes
   `weapon_noun_mas(p=2)`.
3. Split the glued line. Keep the rule your language's grammar uses: in our case the masculine one,
   because that grammar uses only the gendered keywords.
4. Write the full corrected list as an override, as a list injection.

Don't edit the DLC files: a Steam update replaces them, and both computers must keep identical DLC
files.

### 6. A glossary-based audit of all texts

Use this audit when players report wrong or awkward texts. Typical problems:

- a wrong meaning, for example "power" translated as physical strength;
- casual words where the English is neutral;
- texts from an old version of the mod;
- untranslated English.

#### 6.1 Export every text from the running game

The lab's text export (`Export-LabTexts.ps1`) writes `alltext.json` with one record per text. It
covers every applied def text and every keyed text, as the player sees them. See
[lab-reference.md](lab-reference.md#the-run-folder) for the other files it writes.

| Field | Meaning |
|---|---|
| `kind` | `def` or `keyed`. |
| `type`, `path` | A def text's def type and injection path. |
| `key` | A keyed text's key. |
| `en` | The English original, as loaded in the game. |
| `translated` | The current translation in the active language. |
| `file` | The translation file that the game kept for the key. |
| `defMod` | The packageId of the mod that defines the def. |
| `ph` | True when the def text is a placeholder. |
| `enFile` | A keyed text's English file. |

For the audit, convert each record to one line with a single key, for example `type|path`.

An export from the running game beats a scan of the files. It shows which file the game kept for
each key, and the English text of the mod version you actually have installed.

#### 6.2 Write a glossary and a brief

Base the glossary on the game's official translation, using the vanilla English and translated
pairs from the export.

Each entry pairs an English term with the translation to use and the translations to avoid. For
example:

| English | Use | Don't use |
|---|---|---|
| power (electricity) | the word for electrical energy | a word for physical strength |
| power armor | the official term for the armor | a literal "armor of strength" |
| bill (at a workbench) | the word for a work order | the word for an invoice |
| proficiency (Life Lessons) | the term the mod's own translation uses | a near-synonym that reads like a job title |

Give the auditors these rules:

1. Keep the meaning of the English text. Don't add or change facts, numbers or conditions.
2. Watch for false friends: "plant" can be a power plant, "bench" a workbench, and "shell" a mortar
   shell.
3. Use the neutral style of the official translation.
4. Write labels in lower case, as the game does, and use the word a player would type into the build
   menu search.
5. Keep placeholders (`{0}`, `{PAWN_labelShort}`, `[PAWN_nameDef]`), tags, `\n` and rule syntax
   (`->`) exactly as they are.
6. Use one translation for each English term within a mod.
7. Leave a doubtful text as it is, and note it in the report.
8. Don't change a text that's correct but just "not how I would say it".

#### 6.3 Run the audit

1. Split the export into groups, for example by mod.
2. Give each auditor one group, the glossary and the brief.
3. Each auditor reads every entry in the group, not a sample.
4. Each auditor writes the fixes and a short report with examples.
5. For your own translation mod, change its source files and rebuild it.
6. For third-party packs, write the fixes into override files (see [2](#2-the-override-mechanism)).
7. Rename the language files (see [3](#3-one-language-file-per-relative-path)).
8. Install the result and make a new text export.
9. Check that each fix shows up in the new export.
10. Check that no count of untranslated keys is higher than in the export from before the audit.

The new export showed every third-party fix in place and no new untranslated strings (**Lab**).

### 7. Search by word stems

The game's search boxes use `QuickSearchFilter`, which only finds the typed text as an exact part of
the label. So a different word ending already breaks the search, even in English:

- The query "lectures" doesn't find "lecture podium".
- The query "tables" doesn't find "table".

In an inflected language, endings change far more often, and players hit this all the time.

Your sync-fix mod can add a postfix to `QuickSearchFilter.MatchImpl` that compares word stems when
the exact match fails. It removes one known ending from each word of the query, and the label
matches if it contains every stem. This worked in our pack's language (**Lab**).

The fix only changes the user interface, not game state, so it's safe in Multiplayer. Use the
endings of your own language.

Also give important objects labels that contain the word players search for. For example, the Life
Lessons teacher's desk got a translated label that contains the word for "lectures".

## Part 2. The start-up log

This part applies to every pack, whatever language you play in.

### 8. Why the error window opens

Any `Log.Error` call before `PlayDataLoader.Loaded` opens the debug log window (**Code**), and the
error also stays in the log for the player to open later.

A large pack can log many start-up errors, and most of them don't affect play. But the window makes
players think the pack is broken, and the real errors get lost among the harmless ones.

### 9. Capture every warning and error with its stack

`Player.log` has the messages, but often without the caller's stack. The lab's load log writes each
warning and each error with a short stack. See
[lab-reference.md](lab-reference.md#harness-command-line) for the `-labloadlog` switch.

**Warning:** If you write your own capture, don't patch `LogMessageQueue.Enqueue(LogMessage)`. The
game also uses another overload that doesn't call it, so the patch misses messages.

### 10. Separate real errors from noise

Sort each start-up error and warning into one of these groups.

| Group | Example | What to do |
|---|---|---|
| An outdated Multiplayer Compatibility patch | `MPCompat :: Exception loading aoba.fortress.industrial` | Check that your sync-fix mod covers the same function, then downgrade the message (see [11](#11-downgrade-known-covered-errors)). |
| A lab artifact | Many `TextureAtlas`, `UIRootUpdate` and `DrawFieldEdges` errors with `-nographics` | Ignore them in the lab, since they don't appear in a game with a screen. The other lab-only failures are in [desync-hunting.md](desync-hunting.md#13-expected-noise-and-lab-only-failures). |
| A missing optional reference in another mod | Muzzle Flash looks for VFE Security weapons that the current version doesn't have. | Ignore it, or remove the reference with an XML patch. |
| An old save | Items from a mod that the pack doesn't have | It goes away in newer saves. |
| A real bug | "Failed to find IncidentDef MFI_MysticalShaman" | Find out what code uses the missing def. |

A start-up error that looks harmless can still hide a real bug. Here's one we hit (**Lab**, **Real play**). A config turned off the event `MFI_MysticalShaman`, and
the start-up log showed a single error: "Failed to find IncidentDef". More Faction Interaction put
the missing event into its list as null. Later in the game, the event choice threw a
NullReferenceException at a fixed interval, and More Faction Interaction sent no faction events.
We fixed it in our sync-fix mod by dropping the null entry from that list. A 40,000-tick run on a
copy of our colony then had no such error and 0 desyncs (**Lab**).

So for each start-up error, find the code that logs it, and then the code that uses the missing
thing later.

### 11. Downgrade known, covered errors

When your sync-fix mod already covers a patch that failed, have it log that error as a plain message
with a note instead. The window then only opens for new errors.

The downgrade runs from a `Mod` constructor, so it also catches the errors of mods that loaded
earlier. When no other error remains, it also clears `EditWindow_Log.wantsToOpen`, so the window
doesn't open.

Rules for the list:

- Match exact text starts, not loose patterns.
- Add an entry only when your sync-fix mod replaces the failed patch.
- Keep a comment on each entry that names the fix covering it.
- Review the list after each update of Multiplayer Compatibility or of the mod in question. The old
  error can go away, and a new one can take its place.
- Let every other error open the window as before.

With the list in place, the full pack starts with 0 errors, apart from the lab artifacts (**Lab**).

### 12. Hotkey conflicts

When two key bindings share a default key, the game logs "Key binding conflict", and one key press
then does both actions.

Examples from our pack:

- The Life Lessons learning tab used F10, which also takes a screenshot.
- The Numbers tab used Z, which is also the map search.

Remove the default key from such mod tabs with an XML patch in your integration mod. Players can set
their own keys in the game's keyboard settings. Don't change the vanilla keys.

## 13. Checklists

### After each build of the translation mod

- [ ] Rename the language files, and check that no relative path appears twice.
- [ ] Rebuild the override files.
- [ ] Make a text export of the running game.
- [ ] Every fix shows up in the export.
- [ ] No count of untranslated keys is higher than before.
- [ ] Copy the translation mod to both computers.

### After a change to the mod list

- [ ] Start the game with the load log on.
- [ ] Sort each new error into a group from [section 10](#10-separate-real-errors-from-noise).
- [ ] For each real bug, find the code that uses the missing thing.
- [ ] Add a downgrade entry only for an error that your sync-fix mod covers.
- [ ] Check the log for "Key binding conflict".
- [ ] Check the log for "Critical error while injecting translations".
- [ ] Check the log for "Bad string pass".
