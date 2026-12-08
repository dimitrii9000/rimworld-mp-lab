// Usage: ApiCheck.exe <dll list> <game Managed dir> <report.txt>
//   dll list: lines "<packageId><TAB><dll path>" (list_profile_dlls.py writes this format)
// Writes <report.txt>.raw.txt (every unresolved reference) and <report.txt> (only real API mismatches against
// game, Unity or mod types, grouped by assembly). An empty report means no missing methods, fields or types.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

static class Program
{
    // The exception types of a missing method, field, type or assembly.
    static readonly string[] RealProblemTypes = { nameof(MissingMethodException), nameof(MissingFieldException), nameof(TypeLoadException), nameof(FileNotFoundException), nameof(FileLoadException) };
    const int MessageMaxChars = 260, MembersShown = 4;

    static int Main(string[] args)
    {
        if (args.Length != 3) { Console.WriteLine("usage: ApiCheck <dll list> <game Managed dir> <report.txt>"); return 2; }
        System.Threading.Thread.CurrentThread.CurrentUICulture = new System.Globalization.CultureInfo("en-US");
        System.Threading.Thread.CurrentThread.CurrentCulture = new System.Globalization.CultureInfo("en-US");
        var lines = File.ReadAllLines(args[0]).Where(l => l.Contains("\t")).ToArray();
        var paths = lines.Select(l => l.Split('\t')[1]).ToArray();
        var dirs = new[] { args[1] }.Concat(paths.Select(Path.GetDirectoryName).Distinct()).ToArray();
        var problems = ApiCheck.Run(paths, dirs);
        File.WriteAllText(args[2] + ".raw.txt", FormatReport(paths, problems, listCleanAssemblies: true));
        File.WriteAllText(args[2], FormatReport(paths, problems.Where(IsRealProblem).ToList(), listCleanAssemblies: false));
        return 0;
    }

    // A reference into System is not a mod problem. The exception names its target assembly only in the message text.
    static bool IsRealProblem(ApiProblem problem) =>
        RealProblemTypes.Contains(problem.ExceptionType)
        && !Regex.IsMatch(problem.Message, @"not found: '?[^']*\bSystem\.|from assembly '(mscorlib|System)")
        && !problem.Message.Contains("already loaded");

    // One "ASM <path> problems=<n>" header per assembly, then one line per distinct problem with up to four members.
    // The raw report also lists the assemblies without a problem, so that it shows what was checked.
    static string FormatReport(string[] paths, List<ApiProblem> problems, bool listCleanAssemblies)
    {
        var sb = new StringBuilder();
        foreach (var path in paths)
        {
            var byText = new SortedDictionary<string, List<string>>(StringComparer.Ordinal);
            foreach (var problem in problems.Where(p => p.AssemblyPath == path))
            {
                string text = problem.ExceptionType + ": " + problem.Message;
                if (text.Length > MessageMaxChars) text = text.Substring(0, MessageMaxChars);
                if (!byText.TryGetValue(text, out var members)) byText[text] = members = new List<string>();
                if (!members.Contains(problem.Member)) members.Add(problem.Member);
            }
            if (!listCleanAssemblies && byText.Count == 0) continue;
            sb.AppendLine($"ASM {path} problems={byText.Count}");
            foreach (var entry in byText)
                sb.AppendLine($"  {entry.Key}  <= {string.Join(", ", entry.Value.Take(MembersShown))}{(entry.Value.Count > MembersShown ? " ..." : "")}");
        }
        return sb.ToString();
    }
}
