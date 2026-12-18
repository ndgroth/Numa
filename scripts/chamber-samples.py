"""Synthesize Numa's original chamber sample bank. Run with NumPy and FFmpeg."""
from pathlib import Path
import subprocess
import numpy as np

RATE = 24000
OUT = Path(__file__).resolve().parents[1] / "src/Numa.Application/SoundAssets/numa-chamber-v1.mp3"
TAU = np.pi * 2
rng = np.random.default_rng(625179)


def noise(t, centre, width):
    hz = np.fft.rfftfreq(len(t), 1/RATE)
    shape = np.exp(-.5*((hz-centre)/width)**2) * np.minimum(1, hz/90)
    samples = np.fft.irfft(np.fft.rfft(rng.standard_normal(len(t))) * shape, n=len(t))
    return samples/samples.std()


def piano(t, hz):
    # A muted hammer strikes two slightly out-of-tune stiff strings. The
    # soundboard favours low modes and the upper partials die away first.
    y = .37*noise(t, 1380, 620)*np.exp(-165*t)
    for partial in range(1, 21):
        f = hz*partial*np.sqrt(1+.00022*partial**2)
        if f > RATE*.42:
            break
        sustain = np.exp(-t*(.36+.043*partial**1.63))
        amp = np.sin(np.pi*partial/7)*sustain/partial**1.72
        for unison in (1, 1.00128):
            y += amp*np.sin(TAU*f*unison*t)
    return y


def bow(t, hz):
    # Three bows with independent vibrato, noisy friction and body modes.
    y = .038*noise(t, 1700, 830)
    for cents in (-5, 0, 7):
        f = hz*2**(cents/1200)
        vibrato = np.sin(TAU*rng.uniform(4.5, 5.3)*t+rng.uniform(0, TAU))
        phase = TAU*f*t + .00059*f*vibrato*(1-np.exp(-2*t))
        line = np.zeros_like(y)
        for k in range(1, 28):
            mode = .48 + np.exp(-((f*k-285)/80)**2) + .43*np.exp(-((f*k-510)/120)**2)
            line += np.sin(phase*k)*mode*np.sin(np.pi*k/8)/k**1.34
        y += line*(1+.07*np.sin(TAU*.67*t+cents))
    return y


def glass(t, hz):
    y = .019*noise(t, 2420, 800)
    for ratio, amp in [(1, 1), (1.0019, .26), (2.68, .14), (3.99, .053), (5.38, .021)]:
        y += amp*np.sin(TAU*hz*ratio*t)*np.exp(-.019*ratio*t)
    return y


def drum(t, hz):
    y = .23*noise(t, 480, 360)*np.exp(-80*t)
    for ratio, amp in [(1, 1), (1.594, .45), (2.136, .26), (2.296, .17), (2.656, .1)]:
        phase = TAU*hz*ratio*(t+.021*(1-np.exp(-31*t)))
        y += amp*np.sin(phase)*np.exp((-5.7*ratio)*t)
    return y


def sample(instrument, midi, seconds):
    t = np.arange(round(seconds*RATE)) / RATE
    y = instrument(t, 440*2**((midi-69)/12))
    y *= np.clip(t/.004, 0, 1)*np.clip((seconds-t)/.09, 0, 1)
    return y * min(.90/np.max(np.abs(y)), .25/np.sqrt(np.mean(y[:RATE//2]**2)))


if __name__ == "__main__":
    # Contiguous mono sections, in the same order as reading-music.js.
    sections = [(piano, [52, 57, 62, 67, 72], 4), (bow, [35, 41, 47, 53, 59], 7.25),
                (glass, [66, 72], 8.75), (drum, [38], 1)]
    pcm = np.concatenate([sample(fn, note, length) for fn, notes, length in sections for note in notes])
    subprocess.run(["ffmpeg", "-v", "error", "-f", "f32le", "-ar", str(RATE), "-ac", "1",
                    "-i", "pipe:0", "-map_metadata", "-1", "-c:a", "libmp3lame", "-b:a", "80k",
                    "-y", str(OUT)], input=pcm.astype("<f4").tobytes(), check=True)
