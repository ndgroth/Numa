"""Find separated events in decoded Foley without altering the source recording.

Intervals are suggestions for additional clips. A long pause alone does not
establish that a performer recorded independent takes.
"""
import re

import numpy as np


# Reject continuous sources even if a recording has quiet patches. Match the
# full path so a category folder can protect otherwise opaque filenames.
_CONTINUOUS = re.compile(
    r"(?:^|[^a-z])(?:amb[a-z]*|atmos[a-z]*|loops?|wind[a-z]*|rain[a-z]*|weather|"
    r"storms?|thun[a-z]*|waves?|watrwave|surf|firecrkl|room[ _-]?tone|traffic|"
    r"crowd[a-z]*|wall[a]?|drones?|music|soundscape[a-z]*|field[ _-]?recordings?)"
    r"(?:$|[^a-z])", re.I)


def _event_intervals(peaks, length_ms):
    # 10 ms peak windows. A gap must stay below both -50 dBFS and -42 dB
    # relative to the strongest event for at least 650 ms.
    peak = int(peaks.max())
    if peak < 256:
        return []
    active = np.flatnonzero(peaks > min(103, peak / 126))
    gaps = np.flatnonzero(np.diff(active) > 65)
    if not 1 <= len(gaps) <= 31:
        return []
    events = []
    for run in np.split(active, gaps + 1):
        begin, end = int(run[0]), int(run[-1]) + 1
        # Reject the entire suggestion if it includes a stray click, a
        # low-level tail or a sustained passage rather than discrete events.
        if len(run) < 3 or end - begin > 1200 or peaks[begin:end].max() < peak / 16:
            return []
        events.append((max(0, begin * 10 - 120), min(length_ms, end * 10 + 220)))
    return events


def split_candidates(pcm, name, *, loop=False, rate=48000, channels=2):
    """Return non-overlapping (start_ms, end_ms) intervals for interleaved s16le.

    The exclusive end is clamped to the last complete millisecond. An empty
    result means keep only the original. Peak detection uses all channels,
    including antiphase stereo and event tails present in a single channel.
    """
    if rate <= 0 or rate % 100 or channels <= 0 or len(pcm) % (2 * channels):
        raise ValueError("Expected complete PCM frames and a rate divisible by 100")
    length_ms = len(pcm) * 1000 // (2 * channels * rate)
    if loop or _CONTINUOUS.search(str(name)) or length_ms < 700:
        return []
    raw = np.frombuffer(pcm, dtype="<i2")
    starts = np.arange(0, len(raw), (rate // 100) * channels)
    high = np.maximum.reduceat(raw, starts).astype(np.int32)
    low = np.minimum.reduceat(raw, starts).astype(np.int32)
    return _event_intervals(np.maximum(high, -low), length_ms)
