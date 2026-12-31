"""Check all release archives after building the four configurations."""
import struct
from pathlib import Path
import unittest
from xml.etree import ElementTree
from zipfile import ZipFile

ROOT = Path(__file__).resolve().parents[1]
OUT = ROOT / "out"
PLUGINS = "BepInEx/plugins/"
RECORDER = "BepInEx/recording/"

PROJECT = ROOT / "Cuphead.PracticeMod"
VERSION = ElementTree.parse(PROJECT / "Cuphead.PracticeMod.csproj").findtext(".//Version")
PLUGIN = "Cuphead.PracticeMod.dll"


class Packages(unittest.TestCase):
    def test_releases(self):
        for game in ("1.0", "1.1", "1.2", "1.3+"):
            binary = (PROJECT / "bin" / game / "net35" / PLUGIN).read_bytes()
            for platform in ("Windows", "PluginsOnly", "macOS"):
                if game == "1.0" and platform == "macOS":
                    continue
                path = OUT / f"Cuphead_v{game}_PracticeMode_v{VERSION}_{platform}.zip"
                with self.subTest(archive=path.name), ZipFile(path) as z:
                    self.assertIsNone(z.testzip())
                    names = [entry.orig_filename for entry in z.infolist()]
                    self.assertEqual(len(names), len(set(n.casefold() for n in names)))
                    for name in names:
                        self.assertNotIn("\\", name)
                        self.assertNotIn("..", name.split("/"))
                        self.assertFalse(name.startswith("/"))
                    self.assertEqual(z.read(PLUGINS + PLUGIN), binary)
                    self.assertEqual(z.read("steam_appid.txt"), (ROOT / "Misc/steam_appid.txt").read_bytes())
                    manager = PLUGINS + "ConfigurationManager.dll"
                    self.assertIn(manager, names)
                    helpers = []
                    if platform != "macOS":
                        capture = RECORDER + ("capture64.dll" if game == "1.3+" else "capture32.dll")
                        helpers.append(capture)
                        dll = z.read(capture)
                        machine = struct.unpack_from("<H", dll, struct.unpack_from("<I", dll, 60)[0]+4)[0]
                        self.assertEqual(machine, 0x8664 if game == "1.3+" else 0x14C)
                    self.assertCountEqual([n for n in names if n.startswith(RECORDER)], helpers)
                    for helper in helpers:
                        self.assertEqual(z.read(helper), (ROOT / "Recorder" / "native" / Path(helper).name).read_bytes())
                    self.assertFalse(any(name.lower().endswith(("/ffmpeg", "/ffmpeg.exe")) for name in names))
                    if platform == "PluginsOnly":
                        self.assertCountEqual(names, ["steam_appid.txt", manager, PLUGINS + PLUGIN] + helpers)
                        continue
                    for dll in ("BepInEx", "BepInEx.Preloader", "0Harmony"):
                        self.assertIn("BepInEx/core/" + dll + ".dll", names)
                    if platform == "Windows":
                        self.assertIn("doorstop_config.ini", names)
                        dll = z.read("winhttp.dll")
                        offset = struct.unpack_from("<I", dll, 60)[0]
                        self.assertEqual(dll[offset:offset+4], b"PE\0\0")
                        machine = struct.unpack_from("<H", dll, offset + 4)[0]
                        self.assertEqual(machine, 0x8664 if game == "1.3+" else 0x14C)
                    else:
                        self.assertNotIn("winhttp.dll", names)
                        self.assertIn("libdoorstop.dylib", names)
                        script = z.getinfo("run_bepinex.sh")
                        self.assertEqual(script.create_system, 3)
                        self.assertTrue(script.external_attr >> 16 & 0o111)
                        self.assertNotIn(b"\r", z.read(script))


if __name__ == "__main__":
    unittest.main()
