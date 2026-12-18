"""Rebuild Numa's original household effects with Python, NumPy and FFmpeg."""
from pathlib import Path
import subprocess
import numpy as np

RATE = 44100
OUT = Path(__file__).resolve().parents[1] / "src/Numa.Application/SoundAssets"
rng = np.random.default_rng(9521)


def noise(t, centre, width):
    """Broad resonance from a housing or a length of pipe."""
    hz = np.fft.rfftfreq(len(t), 1 / RATE)
    shape = np.exp(-.5 * ((hz - centre) / width)**2) * np.minimum(1, hz / 85)
    samples = np.fft.irfft(np.fft.rfft(rng.standard_normal(len(t))) * shape, n=len(t))
    return samples / samples.std()


def envelope(t, rise, fall):
    return np.sin(np.minimum(1, np.minimum(t / rise, (t[-1] - t) / fall)) * np.pi/2)**2


def write(name, samples, rms):
    samples *= min(rms / np.sqrt(np.mean(samples**2)), .49 / np.max(abs(samples)))
    subprocess.run(["ffmpeg", "-v", "error", "-f", "f32le", "-ar", str(RATE), "-ac", "1",
                    "-i", "pipe:0", "-map_metadata", "-1", "-c:a", "libmp3lame", "-b:a", "128k",
                    "-y", str(OUT / (name + ".mp3"))], input=samples.astype("<f4").tobytes(), check=True)


def compressor():
    t = np.arange(7 * RATE) / RATE
    shaft = 2*np.pi*59.4*t + .11*np.sin(2*np.pi*.56*t)
    motor = .46*np.sin(shaft) + .71*np.sin(2*shaft) + .19*np.sin(3*shaft) + .12*np.sin(4*shaft)
    air = .14*noise(t, 290, 95) + .052*noise(t, 885, 300)
    body = .085*noise(t, 148, 9) + .16*np.sin(2*np.pi*120*t)
    write("refrigerator-1", (motor + air + body) * envelope(t, .35, 1.1), .036)


def pipes(take, pitch):
    t = np.arange(6 * RATE) / RATE
    flow = .52*noise(t, 245*pitch, 100) + .26*noise(t, 680, 285) + .085*noise(t, 1460, 330)
    resonance = .31*noise(t, 310*pitch, 13) + .155*noise(t, 825*pitch, 27)
    pressure = .86 + .07*np.sin(2*np.pi*.44*t) + .05*np.sin(2*np.pi*1.03*t)
    y = (flow + resonance) * pressure * envelope(t, .47, 1.24)
    # Muted thermal ticks in the wall.
    for time in (.19, .62, 1.57, 3.14):
        dt = np.maximum(0, t - time*rng.uniform(.91, 1.09))
        y += .72*np.sin(2*np.pi*590*pitch*dt)*np.exp(-45*dt)
    write(f"pipes-{take}", y, .039)


def ice():
    t = np.arange(RATE) / RATE
    y = np.zeros_like(t)
    for time, gain in ((.035, .85), (.087, .4), (.154, 1), (.214, .51), (.315, .29), (.445, .13)):
        dt = t[t >= time] - time
        pitch = rng.uniform(.87, 1.13)
        impact = .37*noise(dt, 1980, 1220)*np.exp(-260*dt)
        for hz, amplitude, decay in ((275, .44, 37), (482, .32, 49), (1375, .47, 71), (2920, .26, 107)):
            impact += amplitude*np.sin(2*np.pi*hz*pitch*dt)*np.exp(-decay*dt)
        y[-len(dt):] += gain * impact * envelope(dt, .0005, .01)
    write("icebin-1", y, .046)


if __name__ == "__main__":
    compressor()
    pipes(1, .95)
    pipes(2, 1.09)
    ice()
