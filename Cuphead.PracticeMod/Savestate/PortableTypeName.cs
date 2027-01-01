using System;
using System.Text.RegularExpressions;

namespace BepInEx.CupheadPracticeMod.Savestate;

// Script Engine renames the loaded DLL to Cuphead.PracticeMod-<ticks>.
// Normalize only assembly names, including those inside generic arguments.
// Versions also change on release, including inside nested generic types.
internal static class PortableTypeName {
    private const string Stable = ", Cuphead.PracticeMod";
    private static readonly string Loaded = ", " + typeof(PortableTypeName).Assembly.FullName;
    private static readonly Regex ModAssembly = new Regex(@", Cuphead\.PracticeMod(?=\]|$)");

    internal static string Write(Type type) => type.AssemblyQualifiedName.Replace(Loaded, Stable);

    internal static Type Read(string name) {
        if (name.IndexOf(Stable, StringComparison.Ordinal) >= 0)
            name = ModAssembly.Replace(name, Loaded);
        return Type.GetType(name, true);
    }
}
