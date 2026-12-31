"""Check all release archives after building the four configurations."""
import struct
from pathlib import Path
import unittest
from xml.etree import ElementTree
from zipfile import ZipFile

from package import ROOT, OUT, PLUGINS, RECORDER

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
                    manager = PLUGINS + "ConfigurationManager.dll"
                    self.assertIn(manager, names)
                    helpers = [RECORDER + "Go-LICENSE.txt"]
                    if platform != "macOS":
                        helpers.append(RECORDER + "recorder.exe")
                        capture = RECORDER + ("capture64.dll" if game == "1.3+" else "capture32.dll")
                        helpers.append(capture)
                        dll = z.read(capture)
                        machine = struct.unpack_from("<H", dll, struct.unpack_from("<I", dll, 60)[0]+4)[0]
                        self.assertEqual(machine, 0x8664 if game == "1.3+" else 0x14C)
                    if platform != "Windows" and game != "1.0":
                        mac = RECORDER + "recorder-macos"
                        helpers.append(mac)
                        helpers.append(RECORDER + "capture.dylib")
                        self.assertEqual(z.read(RECORDER + "capture.dylib")[:8], bytes.fromhex("cafebabe00000002"))
                        self.assertTrue(z.getinfo(mac).external_attr >> 16 & 0o111)
                        self.assertEqual(z.read(mac)[:8], bytes.fromhex("cafebabe00000002"))
                    for helper in helpers:
                        self.assertEqual(z.read(helper), (ROOT / "obj" / "recording" / Path(helper).name).read_bytes())
                    self.assertFalse(any(name.lower().endswith(("/ffmpeg", "/ffmpeg.exe")) for name in names))
                    if platform == "PluginsOnly":
                        self.assertCountEqual(names, [manager, PLUGINS + PLUGIN] + helpers)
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
                        self.assertTrue(script.external_attr >> 16 & 0o111)
                        self.assertNotIn(b"\r", z.read(script))


if __name__ == "__main__":
    unittest.main()
