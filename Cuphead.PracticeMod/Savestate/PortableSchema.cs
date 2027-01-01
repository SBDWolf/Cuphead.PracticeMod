using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;

namespace BepInEx.CupheadPracticeMod.Savestate;

internal sealed class PortableCompatibilityException : IOException {
    internal PortableCompatibilityException(string message, Exception cause = null) : base(message, cause) { }
}

// One table per slot. Only types serialized field-by-field need layout checks.
// Scene scripts and plain graph objects use different field selection rules.
internal sealed class PortableSchema {
    private const BindingFlags Declared = BindingFlags.DeclaredOnly | BindingFlags.Public | BindingFlags.NonPublic;
    private static readonly FieldInfo[] Empty = new FieldInfo[0];
    private readonly Dictionary<Type, int> ids = new Dictionary<Type, int>();
    private readonly List<Type> types = new List<Type>();
    private readonly Dictionary<Type, FieldInfo[]> fields = new Dictionary<Type, FieldInfo[]>();
    private readonly Dictionary<Type, FieldInfo[]> components = new Dictionary<Type, FieldInfo[]>();
    private readonly List<FieldInfo> statics = new List<FieldInfo>();
    private readonly List<MethodInfo> methods = new List<MethodInfo>();
    private readonly Dictionary<MethodInfo, int> methodIds = new Dictionary<MethodInfo, int>();

    internal Type TypeAt(int index) => types[index];
    internal MethodInfo MethodAt(int index) => methods[index];
    internal FieldInfo StaticAt(int index) => statics[index];

    internal int Id(Type type) {
        if (!ids.TryGetValue(type, out int index)) {
            ids.Add(type, index = types.Count);
            types.Add(type);
        }
        return index;
    }

    internal int AddStatic(FieldInfo field) {
        Id(field.DeclaringType);
        statics.Add(field);
        return statics.Count - 1;
    }

    internal int MethodId(MethodInfo method) {
        if (!methodIds.TryGetValue(method, out int index)) {
            Id(method.DeclaringType);
            methodIds.Add(method, index = methods.Count);
            methods.Add(method);
        }
        return index;
    }

    internal int ComponentId(Type type) {
        ComponentFields(type);
        return Id(type);
    }

    internal FieldInfo[] ComponentFields(Type type) {
        if (!components.TryGetValue(type, out var result))
            components[type] = result = PortableSnapshot.RestoreScriptFields(type)
                ? FieldDumper.GetInstanceFields(type) : Empty;
        return result;
    }

    internal FieldInfo[] Fields(Type type) {
        if (!fields.TryGetValue(type, out var result)) {
            var list = new List<FieldInfo>();
            for (Type t = type; t != null && t != typeof(object); t = t.BaseType)
                foreach (var field in t.GetFields(Declared | BindingFlags.Instance))
                    if (!field.FieldType.IsPointer) list.Add(field);
            fields[type] = result = list.ToArray();
        }
        return result;
    }

    // Cache only per-type layout digests, never captured objects. Keeping a
    // complete copy of every inherited field name per slot costs hundreds of KiB.
    private static readonly Dictionary<Type, string> ComponentLayouts = new Dictionary<Type, string>();
    private static readonly Dictionary<Type, string> GraphLayouts = new Dictionary<Type, string>();

    private static string Layout(Type type, FieldInfo[] layout, bool component) {
        var cache = component ? ComponentLayouts : GraphLayouts;
        if (cache.TryGetValue(type, out string digest)) return digest;
        using (var stream = new MemoryStream())
        using (var writer = new BinaryWriter(stream))
        using (var hash = SHA256.Create()) {
            foreach (var field in layout) {
                writer.Write(PortableTypeName.Write(field.DeclaringType));
                writer.Write(field.Name);
                writer.Write(PortableTypeName.Write(field.FieldType));
            }
            return cache[type] = Convert.ToBase64String(hash.ComputeHash(stream.ToArray()));
        }
    }

    private static string Signature(MethodInfo method) {
        var parameters = method.GetParameters();
        string[] names = Array.ConvertAll(parameters, p => PortableTypeName.Write(p.ParameterType));
        return (method.IsStatic ? "static " : "instance ") + PortableTypeName.Write(method.ReturnType)
            + "(" + string.Join(";", names) + ")";
    }

    private static bool GuardIterator(Type type) =>
        type.Assembly == typeof(PortableSchema).Assembly && typeof(IEnumerator).IsAssignableFrom(type)
        && FieldDumper.IsCompilerGeneratedIterator(type);

    internal void Write(BinaryWriter w) {
        w.Write(types.Count);
        foreach (Type type in types) {
            w.Write(PortableTypeName.Write(type));
            w.Write(components.TryGetValue(type, out var scripts) ? Layout(type, scripts, true) : "");
            w.Write(fields.TryGetValue(type, out var plain) ? Layout(type, plain, false) : "");
            w.Write(plain != null && GuardIterator(type) ? PortableIterator.Code(type) : "");
        }
        w.Write(statics.Count);
        foreach (var field in statics) {
            w.Write(ids[field.DeclaringType]);
            w.Write(field.Name);
            w.Write(PortableTypeName.Write(field.FieldType));
        }
        w.Write(methods.Count);
        foreach (var method in methods) {
            w.Write(ids[method.DeclaringType]);
            w.Write(method.Name);
            Type[] args = method.IsGenericMethod ? method.GetGenericArguments() : Type.EmptyTypes;
            w.Write(args.Length);
            foreach (var arg in args) w.Write(PortableTypeName.Write(arg));
            w.Write(Signature(method));
        }
    }

    internal static PortableSchema Read(BinaryReader r) {
        var schema = new PortableSchema();
        try {
            int count = r.ReadInt32();
            for (int i = 0; i < count; i++) {
                Type type = PortableTypeName.Read(r.ReadString());
                schema.types.Add(type);
                string scripts = r.ReadString();
                string plain = r.ReadString();
                if (scripts.Length != 0 && scripts != Layout(type, schema.ComponentFields(type), true))
                    throw new IOException("Changed component fields on " + type);
                if (plain.Length != 0 && plain != Layout(type, schema.Fields(type), false))
                    throw new IOException("Changed object fields on " + type);
                if (r.ReadString() != (plain.Length != 0 && GuardIterator(type) ? PortableIterator.Code(type) : ""))
                    throw new IOException("Changed coroutine " + type);
            }
            count = r.ReadInt32();
            for (int i = 0; i < count; i++) {
                Type owner = schema.TypeAt(r.ReadInt32());
                string name = r.ReadString();
                var field = owner.GetField(name, Declared | BindingFlags.Static);
                if (field == null || !PortableSnapshot.GameplayStatic(field) ||
                    r.ReadString() != PortableTypeName.Write(field.FieldType))
                    throw new IOException("Changed static " + owner + "." + name);
                schema.statics.Add(field);
            }
            count = r.ReadInt32();
            for (int i = 0; i < count; i++)
                schema.methods.Add(ReadMethod(r, schema.TypeAt(r.ReadInt32())));
            return schema;
        } catch (Exception e) {
            throw new PortableCompatibilityException("Savestate incompatible with this mod build (see log)", e);
        }
    }

    private static MethodInfo ReadMethod(BinaryReader r, Type owner) {
        string name = r.ReadString();
        int arity = r.ReadInt32();
        if (arity < 0 || arity > ushort.MaxValue) throw new IOException("Invalid callback arity");
        var args = new Type[arity];
        for (int i = 0; i < args.Length; i++) args[i] = PortableTypeName.Read(r.ReadString());
        string signature = r.ReadString();
        foreach (var candidate in owner.GetMethods(Declared | BindingFlags.Instance | BindingFlags.Static)) {
            if (candidate.Name != name || candidate.GetGenericArguments().Length != arity) continue;
            MethodInfo method = candidate;
            if (arity != 0) {
                try { method = candidate.MakeGenericMethod(args); }
                catch (ArgumentException) { continue; }
            }
            if (Signature(method) == signature) return method;
        }
        throw new MissingMethodException(owner.FullName, name);
    }
}
