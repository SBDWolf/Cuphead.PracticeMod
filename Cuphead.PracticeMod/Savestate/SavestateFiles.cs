using System;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;

namespace BepInEx.CupheadPracticeMod.Savestate;

internal static class SavestateFiles {
    private static string FileName(Levels level, int slot) {
        string root = Path.Combine(Paths.GameRootPath, "Savestates");
        return Path.Combine(Path.Combine(root, level.ToString()), "Slot" + (slot + 1) + ".state");
    }

    // Files describe executable callbacks. Authenticate before decompressing
    // or resolving any types. Never import a key from the savestate folder.
    private static byte[] Key(bool create) {
        string path = Path.Combine(Path.Combine(Paths.ConfigPath, "Cuphead.PracticeMod"), "savestate.key");
        if (create && !File.Exists(path)) {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            byte[] key = new byte[32];
            new RNGCryptoServiceProvider().GetBytes(key);
            using (var file = File.Open(path, FileMode.CreateNew, FileAccess.Write)) file.Write(key, 0, key.Length);
        }
        byte[] bytes = File.ReadAllBytes(path);
        if (bytes.Length != 32) throw new IOException("Invalid savestate key");
        return bytes;
    }

    internal static void Save(int slot, PortableSnapshot snapshot) {
        string path = FileName(snapshot.LevelId, slot);
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        string temp = path + ".tmp";
        try {
            using (var stream = new MemoryStream())
            using (var mac = new HMACSHA256(Key(true))) {
                using (var zip = new DeflateStream(stream, CompressionMode.Compress, true))
                    zip.Write(snapshot.Data, 0, snapshot.Data.Length);
                var data = stream.ToArray();
                var tag = mac.ComputeHash(data);
                using (var file = File.Create(temp)) {
                    file.Write(tag, 0, tag.Length);
                    file.Write(data, 0, data.Length);
                }
            }
            if (File.Exists(path)) File.Replace(temp, path, null);
            else File.Move(temp, path);
        } finally {
            if (File.Exists(temp)) File.Delete(temp);
        }
    }

    internal static PortableSnapshot Load(Levels level, int slot) {
        string path = FileName(level, slot);
        if (!File.Exists(path)) return null;
        byte[] bytes = File.ReadAllBytes(path);
        using (var mac = new HMACSHA256(Key(false))) {
            if (bytes.Length <= 32) throw new IOException("Truncated savestate");
            var tag = mac.ComputeHash(bytes, 32, bytes.Length - 32);
            int diff = 0;
            for (int i = 0; i < tag.Length; i++) diff |= tag[i] ^ bytes[i];
            if (diff != 0) throw new IOException("Invalid savestate signature");
        }
        using (var stream = new MemoryStream(bytes, 32, bytes.Length - 32))
        using (var zip = new DeflateStream(stream, CompressionMode.Decompress))
        using (var output = new MemoryStream()) {
            var buffer = new byte[8192];
            int n;
            while ((n = zip.Read(buffer, 0, buffer.Length)) > 0) output.Write(buffer, 0, n);
            var snapshot = new PortableSnapshot(output.ToArray());
            if (snapshot.LevelId != level) throw new IOException("Savestate belongs to another level");
            return snapshot;
        }
    }
}
