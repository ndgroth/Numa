"""Rebuild Numa's quiet Foley clips with Python, NumPy and FFmpeg.
Original acoustic models only. No human recordings or voice data are used.
"""
from pathlib import Path
import subprocess
import numpy as np

RATE = 32000
PI = np.pi
ROOT = Path(__file__).resolve().parents[1] / "src/Numa.Application/SoundAssets"
rng = np.random.default_rng(746351)


def clock(seconds):
    return np.arange(round(seconds*RATE)) / RATE


def turbulence(t, centre, span):
    hz = np.fft.rfftfreq(len(t), 1/RATE)
    response = np.exp(-.5*((hz-centre)/span)**2)*np.minimum(hz/140,1)
    y = np.fft.irfft(np.fft.rfft(rng.standard_normal(len(t)))*response, n=len(t))
    return y / np.std(y)


def ripple(t, centre, width):
    return np.exp(-.5*((t-centre)/width)**2)


def resonance(t, hz, at, duration, glide=0):
    dt = np.maximum(0,t-at)
    phase = 2*PI*(hz*dt + glide*duration*(1-np.exp(-dt/duration)))
    return np.sin(phase)*np.exp(-dt/duration)*np.minimum(1,dt/.002)


def air(out=False):
    t = clock(1.09 if out else .75)
    progress = t/t[-1]
    pressure = (1-progress)**1.85 * np.minimum(1,progress/.18) if out else np.sin(PI*progress)**1.45
    pressure *= .94 + .055*turbulence(t,14,9)
    # A shift between soft palate and lip turbulence is audible as the mouth opens.
    low = turbulence(t,rng.uniform(490,605),148) + .36*turbulence(t,995,201)
    high = turbulence(t,rng.uniform(1700,2200),530) + .42*turbulence(t,3800,1030)
    y = (.32+progress*.5)*low + (.85-.62*progress)*high
    if out:
        f0 = rng.uniform(142,195)
        y += .62*resonance(t,f0,.058,.24,34) + .19*resonance(t,2*f0,.062,.23,68)
    return y*pressure


def swallow():
    t = clock(.49)
    low = turbulence(t,352,90)
    high = turbulence(t,1075,293)
    y = np.zeros_like(t)
    for at, amp, tone in [(.067,.51,550),(.134,1,349),(.25,.55,485),(.312,.21,550)]:
        at += rng.uniform(-.012,.012)
        y += amp*((.61*low+.30*high)*ripple(t,at,.012) +
                  .81*resonance(t,tone,at,.028,-115) + .68*resonance(t,185,at,.041,53))
    return y


def fabric():
    t = clock(.77)
    speed = ripple(t,.18,.071)+.74*ripple(t,.42,.099)+.26*ripple(t,.63,.04)
    fibres = rng.random(len(t))**8*turbulence(t,3480,1980)
    y = (.52*turbulence(t,975,545)+fibres+.4*turbulence(t,330,183))*speed
    return y*(.85+.22*turbulence(t,25,18))


def chair():
    t = clock(.95)
    y = .37*turbulence(t,173,68)*ripple(t,.16,.052)
    # Upholstery compresses first, then the joint bears the load.
    for hz, amplitude in [(88,1),(182,.73),(375,.32)]:
        y += amplitude*resonance(t,hz,.144,.073,22)
    pitch = rng.uniform(181,215)+59*np.sin(t*7.7) + 2.4*turbulence(t,44,21)
    phase = 2*PI*np.cumsum(pitch)/RATE
    wood = .7*np.sin(phase)+.35*np.sin(2*phase)+.16*np.sin(3*phase)
    return y + wood*(ripple(t,.278,.043)+.55*ripple(t,.48,.081))*(.8+.23*turbulence(t,31,16))


def stepstop():
    t = clock(.64)
    heel = sum(resonance(t,hz,.039,.037) for hz in (116,282,509))
    toe = .58*resonance(t,146,.115,.038) + .44*turbulence(t,457,209)*ripple(t,.128,.021)
    slide = (.37*turbulence(t,1570,845)+.18*turbulence(t,303,167))*ripple(t,.202,.064)
    return heel + toe + slide*(.88+.20*turbulence(t,35,22))


if __name__ == "__main__":
    for name, make in [("inhale",air),("sigh",lambda:air(True)),("swallow",swallow),
                       ("fabric",fabric),("chair",chair),("stepstop",stepstop)]:
        for take in [1,2]:
            y = make()
            n = round(.012*RATE)
            y[:n] *= np.linspace(0,1,n)
            y[-n:] *= np.linspace(1,0,n)
            y *= min(.45/max(np.abs(y)), .043/np.sqrt(np.mean(y*y)))
            subprocess.run(["ffmpeg","-v","error","-f","f32le","-ar",str(RATE),"-ac","1","-i","pipe:0",
                            "-map_metadata","-1","-c:a","libmp3lame","-b:a","112k","-y",
                            str(ROOT / f"{name}-{take}.mp3")],input=y.astype("<f4").tobytes(),check=True)
