using System;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Threading;

namespace BepInEx.CupheadPracticeMod.Savestate;

internal static class SavestateFiles {
    private static string Root => Path.Combine(Paths.GameRootPath, "Savestates");
    private static string Config => Path.Combine(Paths.ConfigPath, "Cuphead.PracticeMod");
    private static string PrivateKey => Path.Combine(Config, "savestate.private");
    private static string TrustedKeys => Path.Combine(Config, "TrustedSavestateKeys");
    private static readonly object KeyLock = new();
    private const int SignatureBytes = 256;
    private const int FingerprintBytes = 32;
    private const int MaxFileBytes = 32 * 1024 * 1024;
    private const int MaxSnapshotBytes = 128 * 1024 * 1024;
    private static readonly byte[] DetachedMagic = System.Text.Encoding.ASCII.GetBytes("CPMSTATE2");
    private static readonly byte[] Magic = System.Text.Encoding.ASCII.GetBytes("CPMSTATE3");
    // Unity Mono generates exponent 17, while other providers use 65537.
    private static readonly byte[][] Exponents = { new byte[] { 17 }, new byte[] { 1, 0, 1 } };
    private static readonly int PayloadOffset = Magic.Length + 1 + SignatureBytes;

    // Both Die Houses use the same scene and Level ID. The F7 load override
    // sets CurrentMap before level initialization, just as a map entry does.
    internal static string SlotGroup(Levels level) {
        if (level != Levels.DiceGate) return level.ToString();
        switch (PlayerData.Data.CurrentMap) {
            case Scenes.scene_map_world_1: return "DiceGate_Isle1";
            case Scenes.scene_map_world_2: return "DiceGate_Isle2";
            default: throw new IOException("Unknown Die House island");
        }
    }

    private static string FileName(Levels level, int slot) =>
        Path.Combine(Path.Combine(Root, SlotGroup(level)), $"Slot{slot + 1:D3}.state");

    internal sealed class DuplicateSlotException : IOException {
        internal DuplicateSlotException(int slot) : base($"Multiple files for Slot {slot + 1}.\nKeep only one.") { }
    }

    // Filename metadata is local to this installation, outside the signed payload.
    internal sealed class SlotFile {
        internal readonly string FilePath, Name;
        private readonly long length;
        private readonly DateTime modified;

        internal SlotFile(string path, string name) {
            FilePath = path;
            Name = name;
            var info = new FileInfo(path);
            length = info.Length;
            modified = info.LastWriteTimeUtc;
        }

        internal bool Matches(SlotFile other) => other != null && FilePath == other.FilePath &&
            length == other.length && modified == other.modified;
    }

    internal static SlotFile Find(Levels level, int slot) {
        string path = FileName(level, slot);
        string directory = Path.GetDirectoryName(path);
        if (!Directory.Exists(directory)) return null;
        string plain = Path.GetFileName(path);
        // Keep old names readable. Both spellings refer to the same slot,
        // including for duplicate detection and replacement.
        string legacy = $"Slot{slot + 1}.state";
        SlotFile found = null;
        foreach (string candidate in Directory.GetFiles(directory)) {
            string file = Path.GetFileName(candidate);
            int split = file.LastIndexOf("__", StringComparison.Ordinal);
            string tail = split < 0 ? file : file.Substring(split + 2);
            if (!tail.Equals(plain, StringComparison.OrdinalIgnoreCase) &&
                !tail.Equals(legacy, StringComparison.OrdinalIgnoreCase)) continue;
            string name = split < 0 ? null : file.Substring(0, split).Trim();
            if (name == "") continue;
            if (found != null) throw new DuplicateSlotException(slot);
            found = new SlotFile(candidate, name);
        }
        return found;
    }

    private static string PublicName(byte[] fingerprint) =>
        "Savestate-" + BitConverter.ToString(fingerprint).Replace("-", "") + ".pub";

    private static string DisplayFingerprint(byte[] fingerprint) {
        string hex = BitConverter.ToString(fingerprint).Replace("-", "");
        var groups = new string[8];
        for (int i = 0; i < groups.Length; i++) groups[i] = hex.Substring(i * 8, 8);
        return string.Join(" ", groups, 0, 4) + "\n" + string.Join(" ", groups, 4, 4);
    }

    private static RSACryptoServiceProvider Provider() =>
        new RSACryptoServiceProvider(SignatureBytes * 8) { PersistKeyInCsp = false };

    // Key generation can take seconds on Unity Mono. Keep Unity and the snapshot
    // graph off the worker thread. Save retries any failed setup synchronously.
    // The optional callback runs on the worker thread. Only publish the public
    // fingerprint there, leaving any Unity UI updates to the main thread.
    internal static void Prepare(Action<string> onPrepared = null) {
        ThreadPool.QueueUserWorkItem(_ => {
            string fingerprint = null;
            try {
                Directory.CreateDirectory(TrustedKeys);
                EnsureKey();
                if (onPrepared == null) return;
                using (var rsa = Provider())
                using (var hash = new SHA256Managed()) {
                    rsa.ImportCspBlob(File.ReadAllBytes(PrivateKey));
                    fingerprint = DisplayFingerprint(hash.ComputeHash(rsa.ExportCspBlob(false)));
                }
            } catch (Exception e) {
                Plugin.Log.LogWarning("Savestate key setup failed: " + e.Message);
            }
            onPrepared?.Invoke(fingerprint);
        });
    }

    private static void EnsureKey() {
        lock (KeyLock) {
            if (File.Exists(PrivateKey)) return;
            Directory.CreateDirectory(Config);
            using (var rsa = Provider()) {
                byte[] key = rsa.ExportCspBlob(true);
                string temp = PrivateKey + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try {
                    File.WriteAllBytes(temp, key);
                    File.Move(temp, PrivateKey);
                } finally {
                    if (File.Exists(temp)) File.Delete(temp);
                }
            }
        }
    }

    internal static SlotFile Save(int slot, PortableSnapshot snapshot) {
        if (snapshot.Data.Length > MaxSnapshotBytes) throw new IOException("Savestate too large");
        string path = FileName(snapshot.LevelId, slot);
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        EnsureKey();
        string temp = path + ".tmp";
        try {
            using (var rsa = Provider())
            using (var hash = new SHA256Managed())
            using (var stream = new MemoryStream()) {
                rsa.ImportCspBlob(File.ReadAllBytes(PrivateKey));
                // Store only public parameters, never an arbitrary provider blob.
                RSAParameters key = rsa.ExportParameters(false);
                int exponent = Array.FindIndex(Exponents, e => BitConverter.ToString(e) == BitConverter.ToString(key.Exponent));
                if (key.Modulus.Length != SignatureBytes || exponent < 0)
                    throw new IOException("Unsupported signing key");
                stream.Write(Magic, 0, Magic.Length);
                stream.WriteByte((byte)exponent);
                stream.Write(key.Modulus, 0, key.Modulus.Length);
                using (var zip = new DeflateStream(stream, CompressionMode.Compress, true))
                    zip.Write(snapshot.Data, 0, snapshot.Data.Length);
                if (stream.Length + SignatureBytes > MaxFileBytes) throw new IOException("Savestate too large");
                byte[] data = stream.ToArray();
                byte[] signature = rsa.SignData(data, hash);
                using (var file = File.Create(temp)) {
                    file.Write(data, 0, data.Length);
                    file.Write(signature, 0, signature.Length);
                }
            }
            // Recheck after capture and signing. Never discard a named file
            // until the replacement is ready, and roll back a failed replace.
            SlotFile previous = Find(snapshot.LevelId, slot);
            if (previous == null) File.Move(temp, path);
            else if (previous.FilePath.Equals(path, StringComparison.OrdinalIgnoreCase)) {
                path = previous.FilePath;
                File.Replace(temp, path, null);
            } else {
                File.Move(previous.FilePath, path);
                try { File.Replace(temp, path, null); }
                catch {
                    File.Move(path, previous.FilePath);
                    throw;
                }
            }
            return new SlotFile(path, null);
        } finally {
            if (File.Exists(temp)) File.Delete(temp);
        }
    }

    // Verify the signature before asking for trust. Keep the exact verified bytes
    // until the user decides, without unpacking or resolving any game objects.
    private static void VerifyEmbedded(byte[] data, byte[] signature) {
        byte[] modulus = new byte[SignatureBytes];
        int exponent = data[Magic.Length];
        if (exponent >= Exponents.Length) throw new IOException("Unsupported signing key");
        Array.Copy(data, Magic.Length + 1, modulus, 0, modulus.Length);
        using (var rsa = Provider())
        using (var hash = new SHA256Managed()) {
            rsa.ImportParameters(new RSAParameters { Modulus = modulus, Exponent = Exponents[exponent] });
            if (rsa.KeySize != SignatureBytes * 8 || !rsa.VerifyData(data, hash, signature))
                throw new IOException("Invalid savestate signature");
            byte[] key = rsa.ExportCspBlob(false);
            byte[] fingerprint = hash.ComputeHash(key);
            string trusted = Path.Combine(TrustedKeys, PublicName(fingerprint));
            if (File.Exists(trusted)) {
                if (PublicName(hash.ComputeHash(File.ReadAllBytes(trusted))) != PublicName(fingerprint))
                    throw new IOException("Mismatched savestate public key");
                return;
            }
            if (File.Exists(PrivateKey)) {
                using (var local = Provider()) {
                    local.ImportCspBlob(File.ReadAllBytes(PrivateKey));
                    if (PublicName(hash.ComputeHash(local.ExportCspBlob(false))) == PublicName(fingerprint)) return;
                }
            }
            throw new UnknownSignerException(fingerprint, key, data);
        }
    }

    private static void VerifyDetached(byte[] data, byte[] signature, byte[] fingerprint) {
        using (var rsa = Provider())
        using (var hash = new SHA256Managed()) {
            string name = PublicName(fingerprint);
            string trusted = Path.Combine(TrustedKeys, name);
            if (File.Exists(trusted)) {
                byte[] key = File.ReadAllBytes(trusted);
                if (PublicName(hash.ComputeHash(key)) != name) throw new IOException("Mismatched savestate public key");
                rsa.ImportCspBlob(key);
                if (!rsa.PublicOnly) throw new IOException("Expected a public savestate key");
            } else {
                if (!File.Exists(PrivateKey)) throw new IOException("Old savestate requires " + name);
                rsa.ImportCspBlob(File.ReadAllBytes(PrivateKey));
                if (PublicName(hash.ComputeHash(rsa.ExportCspBlob(false))) != name)
                    throw new IOException("Old savestate requires " + name);
            }
            if (rsa.KeySize != SignatureBytes * 8 || !rsa.VerifyData(data, hash, signature))
                throw new IOException("Invalid savestate signature");
        }
    }

    internal sealed class UnknownSignerException : IOException {
        internal readonly string Fingerprint;
        private readonly byte[] key, data;
        private readonly string name;

        internal UnknownSignerException(byte[] fingerprint, byte[] key, byte[] data) : base("Unknown savestate signer") {
            Fingerprint = DisplayFingerprint(fingerprint);
            name = PublicName(fingerprint);
            this.key = key;
            this.data = data;
        }

        internal PortableSnapshot OpenApproved(Levels level) => Unpack(level, data, PayloadOffset);

        internal void Remember() {
            Directory.CreateDirectory(TrustedKeys);
            File.WriteAllBytes(Path.Combine(TrustedKeys, name), key);
        }
    }

    private static bool StartsWith(byte[] bytes, byte[] magic) {
        if (bytes.Length < magic.Length) return false;
        for (int i = 0; i < magic.Length; i++) if (bytes[i] != magic[i]) return false;
        return true;
    }

    // Older files remain local-only. Never accept another installation's secret.
    private static void VerifyLegacy(byte[] bytes) {
        string path = Path.Combine(Config, "savestate.key");
        if (!File.Exists(path)) throw new IOException("Old savestate requires its original installation");
        byte[] key = File.ReadAllBytes(path);
        if (key.Length != 32) throw new IOException("Invalid savestate key");
        using (var mac = new HMACSHA256(key)) {
            var tag = mac.ComputeHash(bytes, 32, bytes.Length - 32);
            int diff = 0;
            for (int i = 0; i < tag.Length; i++) diff |= tag[i] ^ bytes[i];
            if (diff != 0) throw new IOException("Invalid local savestate signature. Old files cannot be shared.");
        }
    }

    internal static PortableSnapshot Load(Levels level, SlotFile file) {
        byte[] bytes;
        using (var reader = new BinaryReader(File.OpenRead(file.FilePath))) {
            long length = reader.BaseStream.Length;
            if (length <= 32 || length > MaxFileBytes) throw new IOException("Invalid savestate size");
            bytes = reader.ReadBytes((int)length);
            if (bytes.Length != length) throw new IOException("Truncated savestate");
        }
        int offset = 32;
        bool embedded = StartsWith(bytes, Magic);
        if (embedded || StartsWith(bytes, DetachedMagic)) {
            offset = embedded ? PayloadOffset : DetachedMagic.Length + FingerprintBytes;
            if (bytes.Length <= offset + SignatureBytes) throw new IOException("Truncated savestate");
            byte[] signature = new byte[SignatureBytes];
            Array.Copy(bytes, bytes.Length - SignatureBytes, signature, 0, SignatureBytes);
            Array.Resize(ref bytes, bytes.Length - SignatureBytes);
            if (embedded) VerifyEmbedded(bytes, signature);
            else {
                byte[] fingerprint = new byte[FingerprintBytes];
                Array.Copy(bytes, DetachedMagic.Length, fingerprint, 0, FingerprintBytes);
                VerifyDetached(bytes, signature, fingerprint);
            }
        } else {
            VerifyLegacy(bytes);
        }
        return Unpack(level, bytes, offset);
    }

    private static PortableSnapshot Unpack(Levels level, byte[] bytes, int offset) {
        using (var stream = new MemoryStream(bytes, offset, bytes.Length - offset))
        using (var zip = new DeflateStream(stream, CompressionMode.Decompress))
        using (var output = new MemoryStream()) {
            var buffer = new byte[8192];
            int n;
            while ((n = zip.Read(buffer, 0, buffer.Length)) > 0) {
                if (output.Length + n > MaxSnapshotBytes) throw new IOException("Savestate too large");
                output.Write(buffer, 0, n);
            }
            var snapshot = new PortableSnapshot(output.ToArray());
            if (snapshot.LevelId != level) throw new IOException("Savestate belongs to another level");
            return snapshot;
        }
    }
}
