using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;

// One method or field reference that does not resolve, or an assembly or type that does not load.
public sealed class ApiProblem
{
    public string AssemblyPath, ExceptionType, Message, Member;

    public ApiProblem(string assemblyPath, Exception exception, string member)
    {
        AssemblyPath = assemblyPath;
        ExceptionType = exception.GetType().Name;
        Message = exception.Message;
        Member = member;
    }
}

// Static API check: resolves every method and field reference in every method body of each mod assembly against the
// assemblies of the game and of the other mods, reflection-only. A reference that does not resolve is a call that throws
// MissingMethodException or MissingFieldException at runtime on this game version.
public static class ApiCheck
{
    const BindingFlags DeclaredMembers = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
    const int TypeLoadErrorsReported = 3;
    static readonly Dictionary<short, OpCode> opCodes = new Dictionary<short, OpCode>();
    static readonly List<string> searchDirs = new List<string>();

    static ApiCheck()
    {
        foreach (var field in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static)) { var opCode = (OpCode)field.GetValue(null); opCodes[opCode.Value] = opCode; }
        AppDomain.CurrentDomain.ReflectionOnlyAssemblyResolve += (sender, args) =>
        {
            var name = new AssemblyName(args.Name).Name;
            foreach (var dir in searchDirs) { var path = Path.Combine(dir, name + ".dll"); if (File.Exists(path)) return Assembly.ReflectionOnlyLoadFrom(path); }
            // An assembly that is not in the global cache stays unresolved, and its references show as problems.
            try { return Assembly.ReflectionOnlyLoad(args.Name); } catch (Exception) { }
            return null;
        };
    }

    /// <summary>Returns every problem of the assemblies, in assembly order.</summary>
    public static List<ApiProblem> Run(string[] assemblyPaths, string[] dirs)
    {
        searchDirs.Clear(); searchDirs.AddRange(dirs);
        var problems = new List<ApiProblem>();
        foreach (var path in assemblyPaths)
        {
            Assembly assembly;
            try { assembly = Assembly.ReflectionOnlyLoadFrom(path); }
            catch (Exception e) { problems.Add(new ApiProblem(path, e, "(assembly load)")); continue; }
            problems.AddRange(CheckAssembly(path, assembly));
        }
        return problems;
    }

    static List<ApiProblem> CheckAssembly(string path, Assembly assembly)
    {
        var problems = new List<ApiProblem>();
        Type[] types;
        try { types = assembly.GetTypes(); }
        catch (ReflectionTypeLoadException e)
        {
            types = e.Types.Where(t => t != null).ToArray();
            foreach (var loaderException in e.LoaderExceptions.Take(TypeLoadErrorsReported)) problems.Add(new ApiProblem(path, loaderException, "(type load)"));
        }
        foreach (var type in types)
        {
            MethodBase[] methods;
            // A type whose members do not load has no bodies to check. Its load error is already a type load problem.
            try { methods = type.GetMethods(DeclaredMembers).Cast<MethodBase>().Concat(type.GetConstructors(DeclaredMembers)).ToArray(); } catch (Exception) { continue; }
            foreach (var method in methods)
                foreach (var exception in ListUnresolvedReferences(method, assembly.ManifestModule))
                    problems.Add(new ApiProblem(path, exception, type.FullName + "." + method.Name));
        }
        return problems;
    }

    // Walks the IL of one method body and returns the exception of every method or field reference that does not resolve.
    static List<Exception> ListUnresolvedReferences(MethodBase method, Module module)
    {
        var failures = new List<Exception>();
        MethodBody body;
        // A method without a readable body has nothing to check.
        try { body = method.GetMethodBody(); } catch (Exception) { return failures; }
        if (body == null) return failures;
        var il = body.GetILAsByteArray();
        Type[] typeGenericArguments = null, methodGenericArguments = null;
        // Without the generic arguments the resolve below still runs, and an unresolved reference shows as a problem.
        try { typeGenericArguments = method.DeclaringType.IsGenericType ? method.DeclaringType.GetGenericArguments() : null; } catch (Exception) { }
        try { methodGenericArguments = method.IsGenericMethod ? method.GetGenericArguments() : null; } catch (Exception) { }
        int position = 0;
        while (position < il.Length)
        {
            short value = il[position++];
            if (value == 0xFE) value = (short)(0xFE00 | il[position++]);
            if (!opCodes.TryGetValue(value, out var opCode)) break;
            int token = ReadOperandToken(opCode.OperandType, il, ref position);
            if (opCode.OperandType != OperandType.InlineMethod && opCode.OperandType != OperandType.InlineField) continue;
            try
            {
                if (opCode.OperandType == OperandType.InlineMethod) module.ResolveMethod(token, typeGenericArguments, methodGenericArguments);
                else module.ResolveField(token, typeGenericArguments, methodGenericArguments);
            }
            catch (Exception e) { failures.Add(e); }
        }
        return failures;
    }

    // Moves past the operand of one instruction. Returns the metadata token of a 4-byte token operand, else 0.
    static int ReadOperandToken(OperandType operandType, byte[] il, ref int position)
    {
        switch (operandType)
        {
            case OperandType.InlineNone: return 0;
            case OperandType.ShortInlineBrTarget: case OperandType.ShortInlineI: case OperandType.ShortInlineVar: position += 1; return 0;
            case OperandType.InlineVar: position += 2; return 0;
            case OperandType.InlineI8: case OperandType.InlineR: position += 8; return 0;
            case OperandType.InlineSwitch: int targets = BitConverter.ToInt32(il, position); position += 4 + 4 * targets; return 0;
            default: int token = BitConverter.ToInt32(il, position); position += 4; return token;
        }
    }
}
