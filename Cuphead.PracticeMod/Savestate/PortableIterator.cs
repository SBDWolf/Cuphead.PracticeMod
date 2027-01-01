using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Reflection.Emit;
using System.Security.Cryptography;

namespace BepInEx.CupheadPracticeMod.Savestate;

// A saved state number is meaningful only for the corresponding MoveNext.
// Keep branch offsets and constants, but compare referenced members by name
// and signature so unrelated metadata renumbering doesn't invalidate a slot.
internal static class PortableIterator {
    private static readonly Dictionary<short, OperandType> Operands = new Dictionary<short, OperandType>();

    static PortableIterator() {
        foreach (var field in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            if (field.GetValue(null) is OpCode op) Operands[op.Value] = op.OperandType;
    }

    internal static string Code(Type type) {
        var method = type.GetMethod("MoveNext", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        var body = method.GetMethodBody();
        byte[] code = body.GetILAsByteArray();
        using (var stream = new MemoryStream())
        using (var writer = new BinaryWriter(stream))
        using (var hash = SHA256.Create()) {
            foreach (var local in body.LocalVariables) writer.Write(PortableTypeName.Write(local.LocalType));
            for (int i = 0; i < code.Length;) {
                short op = code[i++];
                if (op == 0xfe) op = unchecked((short)(0xfe00 | code[i++]));
                switch (Operands[op]) {
                    case OperandType.InlineNone: break;
                    case OperandType.ShortInlineBrTarget:
                    case OperandType.ShortInlineI:
                    case OperandType.ShortInlineVar: i++; break;
                    case OperandType.InlineVar: i += 2; break;
                    case OperandType.InlineI8:
                    case OperandType.InlineR: i += 8; break;
                    case OperandType.InlineSwitch: i += 4 * (1 + BitConverter.ToInt32(code, i)); break;
                    case OperandType.InlineField:
                    case OperandType.InlineMethod:
                    case OperandType.InlineTok:
                    case OperandType.InlineType:
                    case OperandType.InlineString:
                        int token = BitConverter.ToInt32(code, i);
                        if (Operands[op] == OperandType.InlineString) writer.Write(type.Module.ResolveString(token));
                        else {
                            var member = type.Module.ResolveMember(token, type.GetGenericArguments(), Type.EmptyTypes);
                            writer.Write(PortableTypeName.Write(member as Type ?? member.DeclaringType));
                            writer.Write(member.ToString());
                        }
                        Array.Clear(code, i, 4);
                        i += 4;
                        break;
                    default: i += 4; break;
                }
            }
            writer.Write(code);
            return Convert.ToBase64String(hash.ComputeHash(stream.ToArray()));
        }
    }
}
