using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.Serialization;
using UnityEngine;
using Object = UnityEngine.Object;

namespace BepInEx.CupheadPracticeMod.Savestate;

// Type and callback IDs index the authenticated snapshot's prevalidated schema.
// Object references are numbered before descending into fields.
internal sealed class PortableGraph {
    private readonly PortableSchema schema;
    private readonly Dictionary<object, int> written = new Dictionary<object, int>(FieldDumper.RefComparer);
    private readonly List<object> read = new List<object>();
    private readonly PortableScene scene;
    private readonly BinaryWriter output;
    private readonly BinaryReader input;
    internal readonly List<Coroutine> Handles = new List<Coroutine>();

    // Even an identity token can reach Unity through a callback during restore.
    // A real, short-lived ticket is safe to stop. A fabricated wrapper isn't.
    private static IEnumerator Ticket() { yield return null; }

    internal PortableGraph(PortableScene scene, PortableSchema schema, BinaryWriter output = null, BinaryReader input = null) {
        this.scene = scene;
        this.schema = schema;
        this.output = output;
        this.input = input;
    }

    private void WriteType(Type type) => output.Write(schema.Id(type));
    private Type ReadType() => schema.TypeAt(input.ReadInt32());

    private enum Kind : byte {
        Null, Reference, Native, Handle, Scalar, Array, Dictionary, Callback, RuntimeType, Fields, Current, Input
    }

    internal void Write(object value) {
        if (value == null || value is Object native && native == null) {
            output.Write((byte)Kind.Null);
            return;
        }
        Type t = value.GetType();
        if (value is Rewired.Player player) {
            output.Write((byte)Kind.Input);
            output.Write(player.id);
            return;
        }
        if (value is Type runtime) {
            output.Write((byte)Kind.RuntimeType);
            WriteType(runtime);
            return;
        }
        if (value is IntPtr || value is UIntPtr || value is PlayerData ||
            (!t.IsArray && !(value is Object) && !(value is Delegate) &&
             (FieldDumper.TypeNamespaceStartsWith(t, "Rewired") || value is MemberInfo ||
              value is System.IO.Stream || value is UnityEngine.AsyncOperation ||
              FieldDumper.TypeNamespaceStartsWith(t, "System.Threading")))) {
            output.Write((byte)Kind.Current);
            return;
        }
        if (!t.IsValueType) {
            if (written.TryGetValue(value, out int id)) {
                output.Write((byte)Kind.Reference);
                output.Write(id);
                return;
            }
            written.Add(value, written.Count);
        }
        Kind kind = value is Object ? Kind.Native : value is Coroutine ? Kind.Handle :
            t.IsPrimitive || t.IsEnum || value is string || value is decimal ? Kind.Scalar :
            value is Array ? Kind.Array : value is IDictionary ? Kind.Dictionary :
            value is Delegate ? Kind.Callback : Kind.Fields;
        output.Write((byte)kind);
        WriteType(t);
        switch (kind) {
            case Kind.Native: scene.WriteReference(output, (Object)value); break;
            case Kind.Handle: break;
            case Kind.Scalar:
                if (value is float f) output.Write(f);
                else if (value is double d) output.Write(d);
                else if (value is int i) output.Write(i);
                else if (value is bool b) output.Write(b);
                else if (value is char c) output.Write((ushort)c);
                else output.Write(Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture));
                break;
            case Kind.Array:
                var array = (Array)value;
                for (int j = 0; j < array.Rank; j++) output.Write(array.GetLength(j));
                foreach (object item in array) Write(item);
                break;
            case Kind.Dictionary:
                var map = (IDictionary)value;
                output.Write(map.Count);
                foreach (DictionaryEntry pair in map) {
                    Write(pair.Key);
                    Write(pair.Value);
                }
                break;
            case Kind.Callback:
                var calls = ((Delegate)value).GetInvocationList();
                output.Write(calls.Length);
                foreach (var call in calls) {
                    output.Write(schema.MethodId(call.Method));
                    Write(call.Target);
                }
                break;
            default:
                foreach (var field in schema.Fields(t)) Write(field.GetValue(value));
                break;
        }
    }

    internal object Read(object current = null) {
        var kind = (Kind)input.ReadByte();
        switch (kind) {
            case Kind.Null: return null;
            case Kind.Current: return current;
            case Kind.Input: return Rewired.ReInput.players.GetPlayer(input.ReadInt32());
            case Kind.Reference: return read[input.ReadInt32()];
            case Kind.RuntimeType: return ReadType();
        }
        Type t = ReadType();
        int id = read.Count;
        if (!t.IsValueType) read.Add(null);
        object value;
        switch (kind) {
            case Kind.Native: value = scene.ReadReference(input, t); break;
            case Kind.Handle:
                var ticket = Plugin.Instance.StartCoroutine(Ticket());
                Handles.Add(ticket);
                value = ticket;
                break;
            case Kind.Scalar:
                if (t == typeof(float)) return input.ReadSingle();
                if (t == typeof(double)) return input.ReadDouble();
                if (t == typeof(int)) return input.ReadInt32();
                if (t == typeof(bool)) return input.ReadBoolean();
                if (t == typeof(char)) return (char)input.ReadUInt16();
                string text = input.ReadString();
                value = t.IsEnum ? Enum.Parse(t, text) : Convert.ChangeType(text, t, System.Globalization.CultureInfo.InvariantCulture);
                break;
            case Kind.Array:
                int[] lengths = new int[t.GetArrayRank()];
                for (int j = 0; j < lengths.Length; j++) lengths[j] = input.ReadInt32();
                Array array = Array.CreateInstance(t.GetElementType(), lengths);
                read[id] = value = array;
                int[] indices = new int[lengths.Length];
                for (int j = 0; j < array.Length; j++) {
                    array.SetValue(Read(), indices);
                    for (int k = indices.Length - 1; k >= 0; k--) {
                        if (++indices[k] < lengths[k]) break;
                        indices[k] = 0;
                    }
                }
                break;
            case Kind.Dictionary:
                // Rehash keys against their new object identities.
                var map = (IDictionary)Activator.CreateInstance(t, true);
                read[id] = value = map;
                int count = input.ReadInt32();
                for (int j = 0; j < count; j++) {
                    object key = Read();
                    object item = Read();
                    if (key != null) map[key] = item;
                }
                break;
            case Kind.Callback:
                Delegate callbacks = null;
                int n = input.ReadInt32();
                for (int j = 0; j < n; j++) {
                    var method = schema.MethodAt(input.ReadInt32());
                    object target = Read();
                    // A destroyed Unity target may have been serialized as null.
                    if (target == null && !method.IsStatic) continue;
                    callbacks = Delegate.Combine(callbacks, Delegate.CreateDelegate(t, target, method, true));
                }
                value = callbacks;
                break;
            case Kind.Fields:
                value = FormatterServices.GetUninitializedObject(t);
                if (!t.IsValueType) read[id] = value;
                foreach (var field in schema.Fields(t)) field.SetValue(value, Read());
                break;
            default: throw new IOException("Unknown savestate value");
        }
        if (!t.IsValueType) read[id] = value;
        return value;
    }
}
