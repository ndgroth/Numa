"""Use a private synthetic ZIP and isolated cache. No development audio is opened."""
import hashlib
import importlib.util
import io
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile
import unittest
import wave
import zipfile


_spec = importlib.util.spec_from_file_location("foley_import", Path(__file__).with_name("Import-Foley.py"))
importer = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(importer)


class ImportTests(unittest.TestCase):
    def setUp(self):
        area = tempfile.TemporaryDirectory()
        self.addCleanup(area.cleanup)
        root = Path(area.name)
        importer.DATA = root
        importer.CACHE = root / "cache"
        importer.DEFINITIONS = root / "policy"
        importer.DEFINITIONS.mkdir()
        self.policy = importer.DEFINITIONS / "packs.json"
        self.local = root / "SoundLibrary" / "foley-packs.v1.json"
        self.local.parent.mkdir()
        self.write(self.policy, {"version": 1, "packs": []})
        self.write(importer.DEFINITIONS / "local-only.json", {"version": 1, "sha256": ["b"*64]})
        self.write(importer.DEFINITIONS / "ucs-rules.json", self.rules("whistle"))
        audio = io.BytesIO()
        with wave.open(audio, "wb") as w:
            w.setparams((2, 2, 48000, 0, "NONE", "not compressed"))
            w.writeframes(b"\x10\x00\x10\x00"*4800)
        self.zip = root / "Railway.zip"
        self.member = "Steam/arrival.wav"
        with zipfile.ZipFile(self.zip, "w") as archive:
            archive.writestr(self.member, audio.getvalue())
        self.archive = dict(archive=self.zip.name, sha256=hashlib.sha256(self.zip.read_bytes()).hexdigest(),
                            recordings=1, members={self.member: {"keywords": "station platform"}})
        self.pack = dict(pack="Railway", licence="Private", archives=[self.archive])
        self.data = {"version": 1, "packs": [self.pack]}
        self.write(self.local, self.data)

    @staticmethod
    def write(path, data):
        path.write_text(json.dumps(data), encoding="utf-8")

    @staticmethod
    def rules(keyword):
        return dict(version=1, ucsVersion="8.2.1", folders=[],
                    general=[dict(catId="TRNHorn", keywords=[keyword])])

    @unittest.skipUnless(shutil.which("ffmpeg"), "FFmpeg needed for playback copies")
    def test_external_pack_and_metadata_only_reindex(self):
        self.write(self.local.with_name("ucs-rules.v1.json"), self.rules("arrival"))
        specs, edits = importer.load_packs()
        importer.prepare(specs)
        importer.index_packs(specs, edits)
        manifest = importer.CACHE / "catalogue.json"
        first = json.loads(manifest.read_text())["clips"][0]
        self.assertEqual(first["access"], "local")
        self.assertEqual(first["sourceFingerprint"], self.archive["sha256"])
        self.assertEqual(first["catId"], "TRNHorn")
        self.assertTrue(first["review"])
        self.assertIn("station platform", first["keywords"])
        ledger = importer.CACHE / (self.archive["sha256"] + ".json")
        before = ledger.read_bytes()
        self.data["clips"] = {first["id"]: {"keywords": "source:steam-2 steam locomotive", "catId": "TRNSteam"}}
        self.write(self.local, self.data)
        importer.index_packs(*importer.load_packs())
        second = json.loads(manifest.read_text())["clips"][0]
        self.assertEqual(ledger.read_bytes(), before)
        self.assertEqual(first["id"], second["id"])
        self.assertEqual(first["hash"], second["hash"])
        self.assertEqual(second["customKeywords"], "source:steam-2 steam locomotive")
        self.assertIn("source:steam-2 steam locomotive", second["keywords"])
        self.assertEqual(second["catId"], "TRNSteam")
        self.assertFalse(second["review"])
        self.assertEqual(second["access"], "local")

    def test_explicit_source_label_only(self):
        clip = {"pack": "Strings", "licence": "Private", "title": "source:forged"}
        ucs = importer.classify("MUSCStr_Viola.wav")
        importer.add_tags(clip, {"bext": "source:unverified"}, ucs, {"keywords": "source:viola bowed"})
        self.assertTrue(clip["keywords"].startswith("source:viola bowed "))
        self.assertNotIn("source:forged", clip["keywords"])
        self.assertNotIn("source:unverified", clip["keywords"])
        importer.add_tags(clip, {}, ucs, {})
        self.assertEqual(clip["keywords"], "MUSCStr MUSICAL STRINGED Strings Private source forged")

    def test_policy_binds_grant_to_fingerprint(self):
        self.pack.update(licence="CC0", access="cc0")
        self.write(self.local, self.data)
        with self.assertRaises(ValueError):
            importer.load_packs()
        self.local.unlink()
        self.write(self.policy, self.data)
        self.assertEqual(importer.load_packs()[0][0]["access"], "cc0")
        self.archive["sha256"] = "b"*64
        self.write(self.policy, self.data)
        with self.assertRaises(ValueError):
            importer.load_packs()

    def test_invalid_archive_or_overrides(self):
        for update in ({"archive": "../escaped.zip"}, {"sha256": "bad digest"},
                       {"recordings": True}, {"members": {self.member: {"access": "cc0"}}},
                       {"members": {self.member: {"catId": "not a CatID"}}}):
            with self.subTest(update=update), self.assertRaises(ValueError):
                self.pack["archives"] = [{**self.archive, **update}]
                self.write(self.local, self.data)
                importer.load_packs()
        self.local.write_text('{"version":1,"packs":[],"packs":[]}', encoding="utf-8")
        with self.assertRaises(ValueError):
            importer.load_packs()

    def test_hash_mismatch_does_not_index(self):
        self.archive.update(sha256="e"*64)
        self.write(self.local, self.data)
        with self.assertRaises(ValueError):
            importer.prepare(importer.load_packs()[0])
        self.assertFalse((importer.CACHE / "catalogue.json").exists())

    @unittest.skipUnless(shutil.which("ffmpeg"), "FFmpeg needed for playback copies")
    def test_loose_and_flat_ogg_sources_share_ledger_and_ignore_metadata_sidecars(self):
        nested = importer.DATA / "sources"
        nested.mkdir()
        loose = nested / "single.wav"
        with zipfile.ZipFile(self.zip) as old:
            loose.write_bytes(old.read(self.member))
        ogg = subprocess.check_output(["ffmpeg", "-v", "error", "-i", str(loose), "-f", "ogg", "pipe:1"])
        with zipfile.ZipFile(nested / "edition.zip", "w") as archive:
            archive.writestr("train.ogg", ogg)
            archive.writestr("__MACOSX/._train.ogg", b"metadata")
        self.pack["archives"] = [
            dict(archive="sources/" + path.name, sha256=hashlib.sha256(path.read_bytes()).hexdigest(), recordings=1)
            for path in (loose, nested / "edition.zip")
        ]
        self.pack["archives"][0]["members"] = {"single.wav": {"title": "Station loop"}}
        self.write(self.local, self.data)
        rules = self.rules("whistle")
        rules["folders"] = [dict(match=["railway"], rules=[dict(catId="TRNSteam", keywords=["train"])])]
        self.write(importer.DEFINITIONS / "ucs-rules.json", rules)
        specs, edits = importer.load_packs()
        importer.prepare(specs)
        importer.index_packs(specs, edits)
        manifest = importer.CACHE / "catalogue.json"
        first = manifest.read_bytes()
        wav, ogg = json.loads(first)["clips"]
        self.assertEqual(wav["member"], "single.wav")
        self.assertTrue(wav["loop"])
        self.assertEqual(ogg["member"], "train.ogg")
        self.assertEqual(ogg["catId"], "TRNSteam")
        self.assertTrue(ogg["review"])
        importer.prepare(specs)
        importer.index_packs(specs, edits)
        self.assertEqual(manifest.read_bytes(), first)
        self.pack["archives"][0]["members"]["single.wav"]["title"] = "Station arrival"
        self.write(self.local, self.data)
        importer.index_packs(*importer.load_packs())
        self.assertFalse(json.loads(manifest.read_bytes())["clips"][0]["loop"])
        self.pack["archives"][0]["recordings"] = 2
        self.write(self.local, self.data)
        with self.assertRaisesRegex(ValueError, "one recording"):
            importer.load_packs()

    def test_missing_local_zip_is_not_an_optional_default(self):
        self.zip.unlink()
        with self.assertRaisesRegex(ValueError, "Missing registered ZIP"):
            importer.available_archives(importer.load_packs()[0])
        self.pack.update(optional=True)
        self.write(self.local, self.data)
        with self.assertRaisesRegex(ValueError, "installation defaults"):
            importer.load_packs()

    @unittest.skipUnless(shutil.which("ffmpeg"), "FFmpeg needed for playback copies")
    def test_offline_ledger_retained_and_missing_clips_prevent_replacement(self):
        doc = b"s01: Train library"
        with zipfile.ZipFile(self.zip, "a") as z:
            z.writestr("CREDITS.txt", doc)
        self.archive.update(sha256=hashlib.sha256(self.zip.read_bytes()).hexdigest(),
                            creditsFile="CREDITS.txt", creditsSha256=hashlib.sha256(doc).hexdigest())
        self.write(self.local, self.data)
        specs, edits = importer.load_packs()
        importer.prepare(specs)
        importer.index_packs(specs, edits)
        catalogue = importer.CACHE / "catalogue.json"
        before = catalogue.read_bytes()
        self.zip.unlink()
        offline = importer.available_archives(specs)
        importer.prepare(offline)
        importer.index_packs(offline, edits)
        self.assertEqual(before, catalogue.read_bytes())
        with self.assertRaisesRegex(ValueError, "Restore missing recordings"):
            importer.index_packs([], {})
        self.assertEqual(before, catalogue.read_bytes())
        (importer.CACHE / (self.archive["sha256"] + ".json")).write_text("{}")
        with self.assertRaisesRegex(ValueError, "missing recording ledger"):
            importer.index_packs(offline, edits)
        self.assertEqual(before, catalogue.read_bytes())

    def test_reject_untrusted_rule_patterns(self):
        for keyword in ("a.*", "[ab]", "(foo)+"):
            self.write(self.local.with_name("ucs-rules.v1.json"), self.rules(keyword))
            with self.assertRaises(ValueError):
                importer.classification_rules()

    @unittest.skipUnless(shutil.which("ffmpeg"), "FFmpeg needed for playback copies")
    def test_installed_layout(self):
        app = importer.DATA / "installed"
        scripts = app / "scripts"
        scripts.mkdir(parents=True)
        for name in ("Import-Foley.py", "foley_ucs.py", "foley_segments.py", "ucs-v8.2.1.csv"):
            shutil.copyfile(Path(__file__).with_name(name), scripts / name)
        self.write(self.policy, {"version": 1, "packs": [
            dict(pack="Default", licence="Private", optional=True,
                 archives=[dict(archive="Optional.zip", sha256="d"*64, recordings=40)])]})
        shutil.copytree(importer.DEFINITIONS, app / "SoundData")
        for configured in (False, True):
            root = importer.DATA / ("alternate" if configured else "Numa")
            shutil.copytree(self.local.parent, root / "SoundLibrary")
            shutil.copy(self.zip, root)
            env = dict(os.environ, LOCALAPPDATA=str(importer.DATA),
                       Numa__Data__Path=str(root) if configured else "")
            for args in ([], ["--reindex"]):
                result = subprocess.run([sys.executable, "-B", "scripts/Import-Foley.py", *args],
                                        cwd=app, env=env, capture_output=True, check=True, timeout=30)
                self.assertIn(b"Skipping uninstalled default: Optional.zip", result.stdout)
            self.assertTrue((root / "local/foley-cache/catalogue.json").is_file())
            self.assertFalse((app / "local").exists())


if __name__ == "__main__":
    unittest.main()
