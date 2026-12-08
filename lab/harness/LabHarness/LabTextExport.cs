// -labexporttexts: after loading, writes the translation files of the active language to <labout>, then the game quits.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using Verse;

namespace MpLab
{
    public static class LabTextExport
    {
        public static void Run(string dir)
        {
            Directory.CreateDirectory(dir);
            var active = LanguageDatabase.activeLanguage;
            var english = LanguageDatabase.defaultLanguage;
            if (active == english)
            {
                LabHarness.LogEvent("TEXTS the active language is the default language. Set -Language to export a translation.");
                return;
            }
            try
            {
                WriteMissingDefInjections(dir, active);
                WriteNotInjected(dir, active);
                // The default language loads its keyed texts only when it is active.
                try { english.LoadData(); } catch (Exception e) { LabHarness.LogEvent("TEXTS English load failed " + e.Message); }
                WriteMissingKeyed(dir, active, english);
                WriteAllTexts(dir, active, english);
            }
            catch (Exception e) { LabHarness.LogEvent("TEXTS export failed " + e); }
        }

        // missing_definj.json: def texts that the active language leaves in English.
        static void WriteMissingDefInjections(string dir, LoadedLanguage active)
        {
            // Key "<def type>|<normalized path>" -> the English text that an applied injection replaced.
            var englishByPath = new Dictionary<string, string>();
            foreach (var package in active.defInjections)
                foreach (var pair in package.injections)
                    if (pair.Value.injected) englishByPath[package.defType.FullName + "|" + pair.Value.normalizedPath] = pair.Value.replacedString;
            var missing = new List<object>();
            foreach (var defType in GenDefDatabase.AllDefTypesWithDatabases()) AddMissingDefInjections(defType, englishByPath, missing);
            File.WriteAllText(Path.Combine(dir, "missing_definj.json"), ToJson(missing));
            LabHarness.LogEvent($"TEXTS missing def injections={missing.Count}");
        }

        // Adds a JSON object for each def text of this def type that the active language leaves in English.
        static void AddMissingDefInjections(Type defType, Dictionary<string, string> englishByPath, List<object> missing)
        {
            DefInjectionUtility.ForEachPossibleDefInjection(defType, (string suggestedPath, string normalizedPath, bool isCollection, string currentValue,
                IEnumerable<string> currentValues, bool translationAllowed, bool fullListTranslationAllowed, FieldInfo field, Def def) =>
            {
                if (!translationAllowed) return;
                if (isCollection && englishByPath.ContainsKey(defType.FullName + "|" + normalizedPath)) return;
                var values = isCollection ? (currentValues ?? Enumerable.Empty<string>()).ToList() : new List<string> { currentValue };
                for (int i = 0; i < values.Count; i++)
                {
                    string value = values[i];
                    string itemPath = isCollection ? normalizedPath + "." + i : normalizedPath;
                    if (!IsUntranslated(englishByPath, defType.FullName + "|" + itemPath, value)) continue;
                    if (!value.Any(char.IsLetter) || !DefInjectionUtility.ShouldCheckMissingInjection(value, field, def)) continue;
                    missing.Add(NewJsonObject("type", defType.FullName, "path", isCollection ? itemPath : suggestedPath, "norm", normalizedPath, "text", value,
                        "must", HasMustTranslate(field), "def", def.defName, "mod", def.modContentPack?.PackageId, "generated", def.generated));
                }
            });
        }

        // Untranslated: no applied injection, or an injection that keeps the English text.
        static bool IsUntranslated(Dictionary<string, string> englishByPath, string key, string current) =>
            !englishByPath.TryGetValue(key, out string englishText) || englishText == current;

        static bool HasMustTranslate(FieldInfo field)
        {
            // A field of an unloadable attribute type throws here. Such a field then counts as not "must translate".
            try { return field.GetCustomAttributes(true).Any(attribute => attribute.GetType().Name.StartsWith("MustTranslate")); }
            catch (Exception) { return false; }
        }

        // not_injected.json: translation entries that the game did not apply, and load errors.
        // "uniqueName" is true for a file named "<LoadFolder>__<name>.xml". RimWorld keeps one file per relative path
        // across load folders, so a unique name keeps one file from hiding another.
        static void WriteNotInjected(string dir, LoadedLanguage active)
        {
            var notInjected = new List<object>();
            int total = 0;
            foreach (var package in active.defInjections)
            {
                foreach (var pair in package.injections)
                {
                    total++;
                    if (pair.Value.injected) continue;
                    notInjected.Add(NewJsonObject("type", package.defType.FullName, "path", pair.Key, "file", pair.Value.fileSource, "uniqueName", (pair.Value.fileSource ?? "").Contains("__")));
                }
                foreach (var error in package.loadErrors) notInjected.Add(NewJsonObject("type", package.defType.FullName, "error", error));
            }
            foreach (var error in active.loadErrors) notInjected.Add(NewJsonObject("error", error));
            File.WriteAllText(Path.Combine(dir, "not_injected.json"), ToJson(notInjected));
            LabHarness.LogEvent($"TEXTS injections total={total} bad={notInjected.Count}");
        }

        // missing_keyed.json: keyed texts that are missing, placeholders, or equal to the English text.
        static void WriteMissingKeyed(string dir, LoadedLanguage active, LoadedLanguage english)
        {
            var missing = new List<object>();
            foreach (var pair in english.keyedReplacements)
            {
                string englishText = pair.Value.value;
                string translated = active.keyedReplacements.TryGetValue(pair.Key, out var replacement) && !replacement.isPlaceholder ? replacement.value : null;
                if (translated != null && translated != englishText) continue;
                if (englishText == null || !englishText.Any(char.IsLetter)) continue;
                missing.Add(NewJsonObject("key", pair.Key, "en", englishText, "translated", translated, "file", pair.Value.fileSourceFullPath));
            }
            File.WriteAllText(Path.Combine(dir, "missing_keyed.json"), ToJson(missing));
            LabHarness.LogEvent($"TEXTS missing keyed={missing.Count} lang={active.folderName}");
        }

        static void WriteAllTexts(string dir, LoadedLanguage active, LoadedLanguage english)
        {
            var all = new List<object>();
            foreach (var package in active.defInjections)
            {
                foreach (var pair in package.injections)
                {
                    var injection = pair.Value;
                    if (!injection.injected) continue;
                    var def = GenDefDatabase.GetDefSilentFail(package.defType, pair.Key.Split('.')[0], false);
                    object englishText = injection.IsFullListInjection ? (object)injection.replacedList?.ToList() : injection.replacedString;
                    object translated = injection.IsFullListInjection ? (object)injection.fullListInjection : injection.injection;
                    all.Add(NewJsonObject("kind", "def", "type", package.defType.Name, "path", pair.Key, "en", englishText, "translated", translated, "file", injection.fileSource,
                        "defMod", def?.modContentPack?.PackageId, "ph", injection.isPlaceholder));
                }
            }
            foreach (var pair in active.keyedReplacements)
            {
                if (pair.Value.isPlaceholder) continue;
                english.keyedReplacements.TryGetValue(pair.Key, out var englishEntry);
                all.Add(NewJsonObject("kind", "keyed", "key", pair.Key, "en", englishEntry?.value, "translated", pair.Value.value, "file", pair.Value.fileSourceFullPath,
                    "enFile", englishEntry?.fileSourceFullPath));
            }
            File.WriteAllText(Path.Combine(dir, "alltext.json"), ToJson(all));
            LabHarness.LogEvent($"TEXTS alltext={all.Count}");
        }

        static string ToJson(object value)
        {
            if (value == null) return "null";
            if (value is string text)
            {
                var json = new StringBuilder("\"");
                foreach (char character in text)
                {
                    if (character == '"' || character == '\\') json.Append('\\').Append(character);
                    else if (character < 32) json.Append("\\u").Append(((int)character).ToString("x4"));
                    else json.Append(character);
                }
                return json.Append('"').ToString();
            }
            if (value is bool flag) return flag ? "true" : "false";
            if (value is int || value is long || value is byte) return value.ToString();
            if (value is float number) return number.ToString("R", CultureInfo.InvariantCulture);
            if (value is IDictionary<string, object> fields) return "{" + string.Join(",", fields.Select(field => ToJson(field.Key) + ":" + ToJson(field.Value))) + "}";
            if (value is IEnumerable items) return "[" + string.Join(",", items.Cast<object>().Select(ToJson)) + "]";
            return ToJson(value.ToString());
        }

        static Dictionary<string, object> NewJsonObject(params object[] keysAndValues)
        {
            var fields = new Dictionary<string, object>();
            for (int i = 0; i < keysAndValues.Length; i += 2) fields[(string)keysAndValues[i]] = keysAndValues[i + 1];
            return fields;
        }
    }
}
