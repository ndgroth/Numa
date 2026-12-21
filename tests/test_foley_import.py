import hashlib
import io
from pathlib import Path
import runpy
import sys
import tempfile
import unittest
from unittest.mock import patch
import wave
import zipfile

SCRIPTS = Path(__file__).resolve().parents[1] / "scripts"
sys.path.insert(0, str(SCRIPTS))
importer = runpy.run_path(str(SCRIPTS / "Import-Foley.py"))
convert = importer["convert_archive"]


class ReceiptTests(unittest.TestCase):
    def test_skip_repair_and_do_not_erase(self):
        pack = io.BytesIO()
        with zipfile.ZipFile(pack, "w") as archive:
            for i in (1, 2):
                out = io.BytesIO()
                with wave.open(out, "wb") as w:
                    w.setparams((2, 2, 48000, 0, "NONE", ""))
                    w.writeframes(bytes([i, 1, i, 2]) * 4800)
                archive.writestr(f"02_footsteps/boot_{i}_48kHz.wav", out.getvalue())
        digest = hashlib.sha256(pack.getvalue()).hexdigest()
        with tempfile.TemporaryDirectory() as temp, zipfile.ZipFile(pack) as z:
            folder = Path(temp)
            args = ("800-game-sound-effects.zip", digest, z, folder)
            self.assertEqual(convert(*args), 2)
            receipt = folder / (digest + ".json")
            before = receipt.read_bytes()
            with patch.object(z, "read", side_effect=AssertionError("re-read a converted member")):
                self.assertEqual(convert(*args), 0)
            self.assertEqual(receipt.read_bytes(), before)
            files = list(folder.glob("*.mp3"))
            self.assertEqual(len(files), 2)
            files[0].write_bytes(b"bad")
            self.assertEqual(convert(*args), 1)
            for path in files:
                self.assertTrue(importer["valid_mp3"](folder, path.stem))
            files[1].unlink()
            self.assertEqual(convert(*args), 1)
            self.assertEqual(convert(*args), 0)


if __name__ == "__main__":
    unittest.main()
