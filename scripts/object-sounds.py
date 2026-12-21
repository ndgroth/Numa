"""Rebuild Numa's object and device Foley with NumPy and FFmpeg.

The models below use filtered noise and resonators, with no voice samples.
"""
from pathlib import Path
from runpy import run_path
import subprocess
import numpy as np

foley = run_path(str(Path(__file__).with_name("foley-sounds.py")))
RATE, ROOT, rng, clock, noise, hit, tone = (foley[k] for k in (
    "RATE", "ROOT", "rng", "clock", "turbulence", "ripple", "resonance"))
tau = 2*np.pi


def impacts(t, times, modes, decay, bite=.22):
    bed = noise(t, 2950, 1700)
    y = np.zeros_like(t)
    for at in times:
        attack = bite*bed*hit(t, at, .0023)
        ringing = sum(tone(t, f*rng.uniform(.993, 1.007), at, decay, f*.02)/(i+1)
                      for i, f in enumerate(modes))
        y += (attack+ringing)*rng.uniform(.63, 1.0)
    return y


def device(name):
    if name == "typing":
        t = clock(1.62)
        start = np.array([.055, .153, .248, .354, .563, .635, .749, .86, 1.04, 1.21, 1.286, 1.383])
        return (impacts(t, start, [315, 744, 1900], .012, .48) +
                .39*impacts(t, start+rng.uniform(.03, .061, len(start)), [710, 1510], .009))
    if name == "phonebuzz":
        t = clock(1.05)
        strength = sum(np.exp(-((t-at)/.139)**6) for at in (.23, .674))
        phase = tau*np.cumsum(120+26*strength)/RATE
        return strength*(np.sin(phase)+.58*np.sin(phase*2)+.16*noise(t, 535, 330))
    if name == "phonering":
        t = clock(2.42)
        trill = (.8+.2*np.sin(tau*18*t))*sum(np.exp(-((t-at)/.25)**8) for at in (.36, 1.05, 2.01))
        return trill*(np.sin(tau*t*439)+np.sin(tau*t*481)+.25*np.sin(tau*t*878))
    if name == "notification":
        t = clock(.95)
        return tone(t, 740, .04, .095)+tone(t, 1109, .164, .138)+.21*tone(t, 2218, .164, .082)
    if name == "liftchime":
        t = clock(1.69)
        return tone(t, 954, .04, .33)+.36*tone(t, 1921, .04, .22)+.27*tone(t, 3220, .04, .075)
    t = clock(.37)
    return impacts(t, [.032, .086], [408, 1305, 2650], .012, .58)+.23*tone(t, 156, .089, .031)


def contact(name):
    t = clock(1.36)
    if name == "tabletap":
        # A fingertip excites the surface of a solid board just once.
        return impacts(t, [.046], [289, 673, 1230], .022, .31)
    if name == "doorknock":
        # Two knuckle strikes with lower, longer resonance from the door panel.
        return (impacts(t, [.05, .264], [127, 224, 371], .056, .12)
                + .47*impacts(t, [.048, .262], [415, 902, 1600], .013, .36))
    if name == "mallet":
        return impacts(t, [.077, .57, 1.042], [237, 398, 490], .052, .13)
    if name == "ceramic":
        return impacts(t, [.044, .108], [1827, 2682, 4405], .131, .13)
    if name == "cutlery":
        return impacts(t, [.078, .132, .338, .836, 1.02], [1202, 2165, 3093], .08, .11)
    if name == "objectdrop":
        return impacts(t, [.09, .308, .456, .55, .631], [228, 548], .031)*np.exp(-3.83*t)
    if name == "glassbreak":
        shards = sum(impacts(t, rng.exponential(.174, 13)+.112,
                             [rng.uniform(1450, 5360), rng.uniform(4200, 8200)], .063)
                     for _ in range(7))
        return (impacts(t, [.075], [207, 450, 1185], .045)+
                .48*noise(t, 3520, 2760)*hit(t, .126, .032)+.58*shards*np.exp(-2.44*t))
    if name == "receipt":
        flutter = sum(hit(t, at, rng.uniform(.002, .025)) for at in rng.uniform(.04, 1.21, 51))
        return flutter*(.7*noise(t, 3620, 1624)+noise(t, 836, 490))
    if name == "squeak":
        friction = hit(t, .13, .023)+.59*hit(t, .219, .039)
        pitch = 392+243*friction+16*noise(t, 71, 23)
        return friction*(np.sin(tau*np.cumsum(pitch)/RATE)+.35*noise(t, 2382, 1625))
    return (impacts(t, [.052, .329], [173, 586, 921], .037)+
            .2*noise(t, 1671, 773)*hit(t, .206, .065))


def outdoors(name):
    t = clock(3.43)
    if name == "gravel":
        return (noise(t, 534, 316)+.72*noise(t, 3400, 1982)*(rng.random(t.size)**9)*5)*(
            hit(t, .671, .245)+.84*hit(t, 1.43, .32)+.33*hit(t, 2.21, .381))
    if name in ("departure", "passingcar"):
        truck = name == "departure"
        pitch = 57+46*hit(t, 1.14, .54) if truck else 93-19*np.tanh((t-1.42)*2)
        phase = tau*np.cumsum(pitch)/RATE
        engine = sum(np.sin(phase*k)/k for k in [1, 2, 3, 5, 8])
        tires = .45*noise(t, 433, 302)+.19*noise(t, 1575, 1131)
        return ((engine+tires)*np.minimum(1, t*4)*np.exp(-.32*t*t) if truck else
                (.24*engine+tires)*hit(t, 1.42, .494))
    if name == "vacuum":
        return (noise(t, 360, 232)+.53*noise(t, 1862, 920)+.38*np.sin(tau*242*t)+
                .24*np.sin(tau*881*t))*(.8+.16*np.sin(6*t))*np.minimum(1, t*6)*np.minimum(1, (t[-1]-t)*4)
    if name == "hotair":
        return (noise(t, 542, 422)+.38*noise(t, 2850, 1230))*hit(t, .53, .231)
    if name == "raindrops":
        return impacts(t, rng.uniform(.08, 3.2, 61), [676, 1363], .011, .38)+.08*noise(t, 3479, 2066)
    water = noise(t, 685, 389)+.55*noise(t, 2982, 1330)
    if name == "downpipe":
        return water*(.86+.12*noise(t, 8, 4))+.83*noise(t, 203, 57)
    return water*np.minimum(1, t*6)*np.minimum(1, np.maximum(0, 2.1-t)*3)*(.64+.13*noise(t, 14, 8))


def small_bell(name):
    t = clock(2.1)
    if name == "windowtap":
        return impacts(t, [.05, .176], [286, 606, 1087], .025, .09)
    times = [.058, .324, .59] if name == "handbelltriple" else [.058]
    return sum(tone(t, f, onset, decay)*amp for onset in times
               for f, decay, amp in [(1569, .34, 1), (1580, .3, .46), (3024, .18, .38), (4369, .078, .22)])


def household(name):
    t = clock(2.42)
    if name == "lamp":
        mains = tau*120*t+.007*np.cumsum(noise(t, 12, 8))/RATE
        return (.51*np.sin(mains)+np.sin(2*mains)+.13*np.sin(4*mains)+
                .029*noise(t, 1460, 742))*np.sin(np.pi*t/t[-1])**.34
    if name == "leather":
        pitch = 117+28*noise(t, 12, 7)+49*hit(t, .317, .137)
        phase = tau*np.cumsum(pitch)/RATE
        return (np.sin(phase)+.61*np.sin(phase*2)+.18*noise(t, 1285, 556))*(
            hit(t, .182, .051)+.65*hit(t, .364, .063))*(.86+.33*noise(t, 38, 21))
    if name == "dripping":
        return sum(tone(t, hz, at, .021, -hz*.48)+.18*noise(t, 2500, 1241)*hit(t, at, .009)
                   for at, hz in [(.04, 1104), (.57, 986), (1.387, 1137), (2.03, 1106)])
    if name == "papertap":
        return (impacts(t, [.085, .317], [214, 583], .023, .26)+
                .25*noise(t, 3621, 2029)*(hit(t, .089, .028)+hit(t, .317, .029)))
    if name == "metaltap":
        return impacts(t, [.06, .105], [947, 1824, 2771], .056, .135)
    if name == "penciltap":
        return impacts(t, [.05, .232, .478, .655], [470, 951, 1392], .018, .22)
    if name == "thud":
        return impacts(t, [.06], [83, 143, 233], .067, .055)+.16*noise(t, 512, 231)*hit(t, .093, .032)
    if name == "creaksnap":
        return impacts(t, [.041, .093], [420, 562, 852], .017, .61)+.18*noise(t, 1361, 765)*hit(t, .06, .017)
    if name == "threebeeps":
        return sum(tone(t, 686, at, .072) for at in [.051, .279, .501])
    if name == "busytone":
        return (np.sin(tau*480*t)+np.sin(tau*620*t))*sum(np.exp(-((t-at)/.18)**10) for at in [.31, 1.21])
    if name == "clockchime":
        return sum(tone(t, hz, .115+.442*i, .215)+.29*tone(t, 2.21*hz, .115+.442*i, .135)
                   for i, hz in enumerate([659, 523, 587, 392]))
    return sum(impacts(t, rng.uniform(.088, 2.31, 13), [rng.uniform(610, 1280)], .016, .58)
               for _ in range(5))*np.sin(np.pi*t/t[-1])**.71


def encode(name, y):
    n = round(.026*RATE)
    y[:n] *= np.linspace(0, 1, n)
    y[-n:] *= np.linspace(1, 0, n)
    y *= min(.45/max(np.abs(y)), .039/np.sqrt(np.mean(y*y)))
    stop = np.flatnonzero(abs(y) > .00003)[-1]+round(.064*RATE)
    subprocess.run(["ffmpeg", "-v", "error", "-f", "f32le", "-ar", str(RATE), "-ac", "1",
                    "-i", "pipe:0", "-map_metadata", "-1", "-c:a", "libmp3lame", "-b:a", "112k",
                    "-y", str(ROOT / f"{name}-1.mp3")], input=y[:stop].astype("<f4").tobytes(), check=True)


if __name__ == "__main__":
    for method, names in [
        (device, "typing phonebuzz phonering notification liftchime switchclick"),
        (contact, "mallet ceramic cutlery objectdrop glassbreak receipt squeak pivot"),
        (outdoors, "gravel departure passingcar vacuum hotair raindrops downpipe rinse"),
        (small_bell, "handbell handbelltriple windowtap"),
        (household, "lamp leather dripping papertap metaltap penciltap thud creaksnap threebeeps busytone clockchime applause"),
        (contact, "tabletap doorknock"),
    ]:
        for key in names.split():
            encode(key, method(key))
