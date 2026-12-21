"""Run with python -m unittest discover -s tests -p test_foley_segments.py."""
from pathlib import Path
import sys
import unittest

import numpy as np

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "scripts"))
from foley_segments import split_candidates


class EventTests(unittest.TestCase):
    def setUp(self):
        # A pair of 100 ms bursts with an 800 ms pause and low-level room noise.
        self.rate = 12000
        self.mono = np.full(12000 * 2, 20, dtype="<i2")
        self.mono[2400:3600] = 9000
        self.mono[13200:14400] = -32768

    def split(self, name="Latch sequence.wav", loop=False):
        return split_candidates(self.mono.tobytes(), name, rate=self.rate, channels=1, loop=loop)

    def test_padded_cuts_and_full_scale_negative_peak(self):
        self.assertEqual(self.split(), [(80, 520), (980, 1420)])

    def test_one_sided_stereo_event(self):
        stereo = np.zeros((96000, 2), dtype="<i2")
        stereo[:, 1] = self.mono.repeat(4)
        self.assertEqual(split_candidates(stereo.tobytes(), "Bell.wav"), self.split())

    def test_pause_filled_by_other_channel(self):
        stereo = np.zeros((96000, 2), dtype="<i2")
        stereo[:, 0] = self.mono.repeat(4)
        stereo[14400:52800, 1] = 500
        self.assertEqual(split_candidates(stereo.tobytes(), "Bell.wav"), [])

    def test_single_event_with_long_padding(self):
        self.mono[:12000] = 0
        self.assertEqual(self.split(), [])

    def test_protect_ambience_and_loops(self):
        for name in ("Ambience/rural.wav", "WINDInt_Gust.wav", "Weather/thunder.wav", "room tone.wav"):
            self.assertEqual(self.split(name), [])
        self.assertEqual(self.split(loop=True), [])

    def test_ignore_click_and_short_gaps(self):
        self.mono[2400:3599] = 0
        self.assertEqual(self.split(), [])
        self.mono[2400:13200:3000] = 6000
        self.assertEqual(self.split(), [])

    def test_zero_and_truncated_pcm(self):
        self.assertEqual(split_candidates(b"", "empty.wav"), [])
        self.assertEqual(split_candidates(bytes(192000), "silent.wav"), [])
        with self.assertRaises(ValueError):
            split_candidates(b"abc", "truncated.wav")

    def test_periodic_events_are_bounded(self):
        self.mono = np.tile(self.mono, 25)
        self.assertEqual(self.split(), [])


if __name__ == "__main__":
    unittest.main()
