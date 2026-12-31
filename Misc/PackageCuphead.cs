// Compiled by MSBuild on the build host, independently of the mod's net35 target.
using System;
using System.IO;
using System.IO.Compression;
using System.Text;
using Microsoft.Build.Framework;
using Microsoft.Build.Utilities;

public sealed class PackageCuphead : Task
{
    [Required] public string Root { get; set; }
    [Required] public string Game { get; set; }
    [Required] public string Version { get; set; }
    [Required] public string Plugin { get; set; }

    public override bool Execute()
    {
        Directory.CreateDirectory(Path.Combine(Root, "out"));
        Package("Windows");
        Package("PluginsOnly");
        if (Game != "1.0") Package("macOS");
        return true;
    }

    private void Package(string platform)
    {
        bool mac = platform == "macOS";
        bool x64 = Game == "1.3+";
        string loader = Path.Combine(Root, "BepInEx", mac ? "BepInEx_unix" : x64 ? "BepInEx_x64" : "BepInEx_x86");
        string folder = Path.Combine(Root, "out", platform + "_Cuphead_v" + Game);
        string archive = Path.Combine(Root, "out", $"Cuphead_v{Game}_PracticeMode_v{Version}_{platform}.zip");
        string temp = Path.ChangeExtension(archive, ".tmp");
        const string plugins = "BepInEx/plugins/";
        const string recording = "BepInEx/recording/";

        // Remove superseded helpers from older unpacked builds.
        if (Directory.Exists(Path.Combine(folder, recording)))
            foreach (string old in new[] { "recorder.exe", "recorder-macos", "capture.dylib", "Go-LICENSE.txt" })
                File.Delete(Path.Combine(folder, recording + old));

        using (var stream = File.Create(temp))
        {
            long directory;
            using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, true))
            {
                void Add(string name, string source = null)
                {
                    bool script = name == "run_bepinex.sh";
                    source = source ?? Path.Combine(loader, name);
                    byte[] data = script ? Encoding.UTF8.GetBytes(File.ReadAllText(source).Replace("\r\n", "\n"))
                                         : File.ReadAllBytes(source);
                    string dest = Path.Combine(folder, name);
                    Directory.CreateDirectory(Path.GetDirectoryName(dest));
                    File.WriteAllBytes(dest, data);
                    var entry = zip.CreateEntry(name);
                    entry.LastWriteTime = new DateTimeOffset(1980, 1, 1, 0, 0, 0, TimeSpan.Zero);
                    using (var output = entry.Open()) output.Write(data, 0, data.Length);
                }

                if (mac)
                {
                    Add("run_bepinex.sh"); // Must be first for the Unix permission marker below.
                    Add("libdoorstop.dylib");
                    Add(".doorstop_version");
                    Add("changelog.txt");
                }
                else
                {
                    string capture = x64 ? "capture64.dll" : "capture32.dll";
                    Add(recording + capture, Path.Combine(Root, "Recorder", "native", capture));
                    if (platform == "Windows")
                    {
                        Add("winhttp.dll");
                        Add("doorstop_config.ini");
                        Add("Cuphead_Vanilla.bat");
                    }
                }
                Add("steam_appid.txt", Path.Combine(Root, "Misc", "steam_appid.txt"));
                Add(plugins + "ConfigurationManager.dll");
                Add(plugins + Path.GetFileName(Plugin), Plugin);
                if (platform != "PluginsOnly")
                {
                    string pdb = Path.ChangeExtension(Plugin, ".pdb");
                    if (File.Exists(pdb)) Add(plugins + Path.GetFileName(pdb), pdb);
                    string[] core = Directory.GetFiles(Path.Combine(loader, "BepInEx/core"));
                    Array.Sort(core, StringComparer.Ordinal);
                    foreach (string path in core)
                        if (Path.GetExtension(path) == ".dll" || Path.GetExtension(path) == ".xml")
                            Add("BepInEx/core/" + Path.GetFileName(path), path);
                }
                directory = stream.Position;
            }
            if (mac)
            {
                // ZipArchive writes the central directory on Dispose. Windows sets the
                // creator OS to DOS, so Unix extractors ignore the launcher's mode.
                stream.Position = directory;
                if (new BinaryReader(stream).ReadUInt32() != 0x02014b50)
                    throw new InvalidDataException("Missing ZIP central directory.");
                stream.Position = directory + 5;
                stream.WriteByte(3); // Unix
                stream.Position = directory + 40; // high word of external attributes
                stream.WriteByte(0xed);
                stream.WriteByte(0x81); // regular file, 0755
            }
        }
        if (File.Exists(archive)) File.Replace(temp, archive, null);
        else File.Move(temp, archive);
        Log.LogMessage(MessageImportance.High, "Created " + archive);
    }
}
