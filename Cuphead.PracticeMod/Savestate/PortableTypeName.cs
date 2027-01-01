using System;
using System.Text.RegularExpressions;

namespace BepInEx.CupheadPracticeMod.Savestate;

// Script Engine renames the loaded DLL to Cuphead.PracticeMod-<ticks>.
// Normalize only assembly names, including those inside generic arguments.
// PortableSnapshot checks the actual game and mod module IDs separately.
internal static class PortableTypeName {
    private const string Stable = "Cuphead.PracticeMod";
    private static readonly string Loaded = typeof(PortableTypeName).Assembly.GetName().Name;
    private static readonly string LoadedQualifier = ", " + Loaded + ", Version=";
    private static readonly Regex ModAssembly = new Regex(@", Cuphead\.PracticeMod(?:-[0-9]+)?(?=, Version=)");

    internal static string Write(Type type) {
        string name = type.AssemblyQualifiedName;
        return Loaded == Stable ? name : name.Replace(LoadedQualifier, ", " + Stable + ", Version=");
    }

    internal static Type Read(string name) {
        // Also recognize pre-fix files that still contain the writer's suffix.
        if (name.IndexOf(", " + Stable, StringComparison.Ordinal) >= 0)
            name = ModAssembly.Replace(name, ", " + Loaded);
        return Type.GetType(name, true);
    }
}
