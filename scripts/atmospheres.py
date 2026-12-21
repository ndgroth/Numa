"""Rebuild Numa's ambient mixes with Python, NumPy and FFmpeg. Use 1..4 to select a batch.
Sources are the credited CC0 clips and original Numa effects in SoundAssets.
One-shot events such as doors, steps, alarms and thunder stay on the reader's clock.
"""
from functools import lru_cache
from pathlib import Path
import subprocess
import sys
import numpy as np

ROOT = Path(__file__).resolve().parents[1] / "src/Numa.Application/SoundAssets"
RATE = 24000
# Low, high (Hz), air level, then source name, number of takes, gain and lowpass Hz.
BATCHES = [
    dict(
        manor=(65, 490, .38, ("room", 2, .85, 1800), ("ventilation", 2, .21, 320)),
        bedroom=(90, 380, .24, ("room", 2, .81, 900)),
        library=(85, 580, .29, ("room", 2, .82, 1300), ("ventilation", 2, .09, 440)),
        marblehall=(95, 750, .42, ("room", 2, .75, 2700), ("ventilation", 2, .36, 920)),
        kitchen=(70, 760, .34, ("room", 2, .70, 2200), ("ventilation", 2, .23, 860)),
    ),
    dict(
        pane=(220, 2900, .28, ("rain", 3, .65, 1800)),
        roof=(90, 2200, .41, ("rain", 3, .80, 4600)),
        squall=(65, 1000, .60, ("rain", 3, .89, 3100), ("wind", 2, .39, 1300)),
        shoreline=(100, 1600, .14, ("coast", 2, .89, 5700), ("wind", 2, .19, 1700)),
        garden=(180, 3700, .50, ("wind", 2, .58, 2800)),
    ),
    dict(
        hotellobby=(80, 750, .26, ("room", 2, .55, 1900), ("murmur", 3, .40, 1000)),
        restaurant=(80, 940, .33, ("room", 2, .28, 2700), ("murmur", 3, .66, 1450)),
        examination=(85, 1300, .30, ("ventilation", 2, .76, 1950), ("room", 2, .42, 1050)),
        hospitalhall=(65, 930, .40, ("ventilation", 2, .66, 1250), ("room", 2, .43, 2100)),
        boutique=(110, 1500, .22, ("ventilation", 2, .38, 2400), ("murmur", 3, .21, 890), ("room", 2, .58, 1800)),
    ),
    dict(
        carinterior=(45, 490, .64, ("road", 2, .58, 870)),
        residential=(90, 1200, .3, ("road", 2, .58, 2400), ("wind", 2, .24, 1150)),
        liftcar=(64, 570, .4, ("ventilation", 2, .6, 780)),
        nightcity=(60, 780, .4, ("road", 2, .86, 1450)),
        underground=(48, 390, .5, ("ventilation", 2, .46, 490), ("room", 2, .36, 800)),
    ),
]
# Longer substitutes for generic beds where the text doesn't establish a specific room.
NEUTRAL = dict(
    indoorair=(60, 670, .31, ("room", 2, .79, 2100)),
    ductair=(70, 730, .31, ("ventilation", 2, .83, 1500)),
)

def unit(x):
    return x / max(1e-8, np.mean(x*x)**.5)


@lru_cache(maxsize=64)
def sample(name, take, high):
    args = ["ffmpeg", "-v", "error", "-i", str(ROOT / f"{name}-{take}.mp3"),
            "-af", f"highpass=f=42,lowpass=f={high}", "-ac", "1", "-ar", str(RATE), "-f", "f32le", "-"]
    return unit(np.frombuffer(subprocess.check_output(args), dtype="<f4"))


def render(name, recipe, take):
    rng = np.random.default_rng(int.from_bytes(name.encode(), "little") + take)
    seconds = (68, 79)[take-1]
    n = RATE * seconds
    t = np.arange(n) / RATE
    low, high, air, *tracks = recipe

    def drift(period, depth):
        times = np.arange(-period, seconds+period, period)
        return np.interp(t, times, rng.uniform(1-depth, 1+depth, len(times)))

    def place(clip, pos, gain):
        left = max(0, -pos)
        right = min(len(clip), n-pos)
        if left < right:
            mix[pos+left:pos+right] += clip[left:right]*gain

    # Band-shaped turbulent air, with slow, non-periodic changes in pressure.
    f = np.fft.rfftfreq(n, 1/RATE)
    shape = np.minimum(1, f/low)**2 / (1 + (f/high)**3)
    mix = air * unit(np.fft.irfft(np.fft.rfft(rng.normal(size=n))*shape)) * drift(4, .38)
    for source, count, level, cutoff in tracks:
        pos = -RATE * 3
        last = 0
        while pos < n:
            which = rng.choice([i for i in range(1, count+1) if i != last])
            last = which
            clip = sample(source, which, cutoff)
            length = int(len(clip)*rng.uniform(.83, .98))
            begin = rng.integers(len(clip)-length+1)
            part = clip[begin:begin+length]
            speed = rng.uniform(.955, 1.045)
            piece = np.interp(np.arange(0, length, speed), np.arange(length), part)
            fade = min(RATE*2, len(piece)//3)
            ramp = np.sin(np.linspace(0, np.pi/2, fade))
            piece[:fade] *= ramp
            piece[-fade:] *= ramp[::-1]
            place(piece, pos, level*rng.uniform(.78, 1.04))
            pos += len(piece) - fade

    # Fans, insulated engine or refrigeration, with independent bearing harmonics.
    mains = dict(kitchen=59.6, examination=119, liftcar=74, underground=54,
                 ductair=93, hospitalhall=89, carinterior=67)
    if name in mains:
        movement = name in ("carinterior", "liftcar")
        phase = np.cumsum(drift(5, .20 if movement else .009)) * (2*np.pi*mains[name]/RATE)
        motor = np.sin(phase) + .43*np.sin(phase*2.008) + .16*np.sin(phase*3.012)
        power = drift(8, .83 if name in ("kitchen", "liftcar") else .33)
        mix += motor * power * (.36 if movement else .17)

    # Reflected, distant activity. No intelligible speech or foreground actions.
    details = dict(manor=("fabric", 2, .095, 600), marblehall=("shuffle", 1, .14, 880),
                   library=("paper", 3, .062, 1150), bedroom=("fabric", 2, .047, 520),
                   kitchen=("cutlery", 1, .075, 1170), restaurant=("cutlery", 1, .18, 2450),
                   hospitalhall=("shuffle", 1, .086, 890), boutique=("fabric", 2, .12, 1500),
                   residential=("passingcar", 1, .26, 1600), nightcity=("passingcar", 1, .18, 850))
    if name in details:
        source, count, gain, cutoff = details[name]
        gap = 7 if name == "restaurant" else 19
        for sec in np.arange(4, seconds-5, gap):
            pos = int((sec + rng.uniform(-2, 3))*RATE)
            clip = sample(source, rng.integers(1, count+1), cutoff)
            for echo in range(5):
                place(clip, pos + int(RATE*echo*.048), gain*(.45**echo))
    if name in ("pane", "roof", "squall"):
        # Vary drop density and resonance independently of the continuous rain.
        x = np.arange(int(.065*RATE))/RATE
        for pos in rng.integers(0, n, seconds*{"pane":9, "roof":48, "squall":23}[name]):
            freq = rng.uniform(700, 3000) if name=="pane" else rng.uniform(130, 940)
            drop = np.sin(2*np.pi*freq*x*(1+4*x))*np.exp(-x*rng.uniform(65, 210))
            place(drop, pos, rng.uniform(.1, 1.35))
    if name=="garden":
        if take==1:
            for sec in (6, 27, 49):
                place(sample("birds", rng.integers(1,4), 6200), sec*RATE, .19)
        else:
            chirp = np.sin(2*np.pi*3920*t)*np.sin(2*np.pi*14*t)**4
            mix += .048*chirp*drift(.65, 1)
    if name=="shoreline":
        x = np.arange(RATE)/RATE
        for sec in rng.uniform(5, seconds-3, 3):
            phase = np.cumsum(2*np.pi*(710 + 200*np.sin(np.pi*x) - 190*x)/RATE)
            place(np.sin(phase)*np.sin(np.pi*x)**4, int(sec*RATE), .078)

    mix *= drift(9, .54 if name=="squall" else .18)
    target = .052 if name in BATCHES[1] or name in ("nightcity","residential","carinterior") else .032
    mix = .57*np.tanh(unit(mix)*target/.57)
    ramp = np.linspace(0, 1, int(RATE*.035))
    mix[:len(ramp)] *= ramp
    mix[-len(ramp):] *= ramp[::-1]
    file = ROOT / f"atmo{name}-{take}.mp3"
    subprocess.run(["ffmpeg","-v","error","-y","-f","f32le","-ar",str(RATE),"-ac","1","-i","-",
                    "-b:a","48k","-map_metadata","-1",str(file)],input=mix.astype("<f4").tobytes(),check=True)
    print(file.name, seconds, file.stat().st_size, flush=True)


if __name__=="__main__":
    for number in map(int,sys.argv[1:] or range(1,5)):
        if number not in range(1,5):
            raise ValueError("Select batch 1, 2, 3 or 4")
        for key, spec in (BATCHES[number-1] | (NEUTRAL if number==1 else {})).items():
            for i in (1, 2):
                render(key, spec, i)
