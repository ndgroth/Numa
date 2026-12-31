"""Print Numa's soundscape masters from a private production recipe.

Input paths are local verified Foley exports or dedicated field recordings.
Use a new output directory. No network, speech or music generation.
"""
from __future__ import annotations

import argparse
import hashlib
import json
import math
import os
from pathlib import Path
import random
import re
import subprocess
from concurrent.futures import ThreadPoolExecutor

import numpy as np

RATE = 24000


def safe(root: Path, relative: str) -> Path:
    path = (root / relative).resolve(strict=True)
    if not path.is_relative_to(root) or not path.is_file():
        raise ValueError(f"Outside the source folder: {relative}")
    return path


def digest(path: Path) -> str:
    with path.open('rb') as f:
        return hashlib.file_digest(f, 'sha256').hexdigest()


def ffmpeg(*args, data=None):
    cmd = ['ffmpeg', '-v', 'error', '-nostdin', '-xerror', '-threads', '1', *args]
    return subprocess.run(cmd, check=True, input=data, stdout=subprocess.PIPE,
                          creationflags=getattr(subprocess, 'CREATE_NO_WINDOW', 0)).stdout


def decode(path):
    raw = ffmpeg('-i', str(path), '-vn', '-t', '181', '-af', 'highpass=f=39',
                 '-ar', str(RATE), '-ac', '2', '-f', 'f32le', '-')
    samples = np.frombuffer(raw, '<f4').reshape(-1, 2)
    if len(samples) < RATE // 25 or not np.isfinite(samples).all() or rms(samples) < 1e-6:
        raise ValueError(f"Invalid signal: {path.name}")
    return samples


def rms(audio):
    return float(np.sqrt(np.mean(np.square(audio), dtype=np.float64)))


def level(x):
    return 20 * math.log10(max(float(x), 1e-9))


def swell(n, rng, interval=6):
    """Slow, nonperiodic intensity drift, with a different period in each layer."""
    points = max(3, round(n / RATE / interval))
    x = np.arange(n, dtype=np.float32) * ((points - 1) / n)
    v = np.array([rng.uniform(.68, 1.16) for _ in range(points)], dtype=np.float32)
    i = x.astype(np.int32)
    w = x - i.astype(np.float32)
    w *= w * (3 - 2 * w)
    return (v[i] + w * (v[i + 1] - v[i]))[:, None]


def continuous(samples, n, rng):
    """Overlap irregular length regions without reversing recognizable gestures."""
    a = samples / rms(samples)
    m = len(a)
    out = np.zeros((n, 2), np.float32)
    edge = min(3 * RATE, m // 6)
    angle = np.linspace(0, math.pi / 2, edge, dtype=np.float32)[:, None]
    fade_in, fade_out = np.sin(angle), np.cos(angle)
    cursor = 0
    while cursor < n:
        size = min(n - cursor, rng.randint(int(m * .68), m))
        start = rng.randrange(m - size + 1)
        dst = out[cursor:cursor + size]
        piece = a[start:start + size]
        k = min(edge, size) if cursor else 0
        if k:
            dst[:k] *= fade_out[:k]
            dst[:k] += piece[:k] * fade_in[:k]
        dst[k:] = piece[k:]
        if cursor + size == n:
            break
        cursor += size - edge
    return out * swell(n, rng, rng.uniform(4.5, 12.5))


def spatial(samples, angle, room, rng):
    # The direct signal and reflections arrive at different ears. Short delays
    # keep transients distinct from the soft, later return in resonant spaces.
    out = samples * np.array([math.sqrt(1 - angle), math.sqrt(1 + angle)], dtype=np.float32)
    if room:
        for i in range(5):
            delay = round((.008 + .015 * i + rng.uniform(0, .009)) * RATE * room)
            gain = .14 * min(room, 1.15) * (.66 ** i)
            if 0 < delay < len(samples):
                out[delay:] += samples[:-delay, ::-1] * gain
    return out


def render(job, cache, out):
    name = job['name']
    rng = random.Random(int.from_bytes(hashlib.sha256(name.encode()).digest()[:8]))
    loop = job['layer'] != 'detail'
    length = job['seconds']
    if not 1 <= length <= (180 if loop else 30):
        raise ValueError(name)
    seam = min(3 * RATE, length * RATE // 8) if loop else 0
    n = length * RATE + seam
    mix = np.zeros((n, 2), np.float32)
    for part in job['mix']:
        dry = np.load(cache / (part['source'] + '.npy'), mmap_mode='r')
        if part.get('continuous'):
            if not loop:
                raise ValueError('A detail cannot carry a continuous track')
            sample = continuous(dry, n, rng)
            at = 0
        else:
            at = int(part.get('at', 0) * RATE)
            if not 0 <= at < n:
                raise ValueError('Outside the mix')
            sample = dry[:n - at].copy()
            if np.max(np.abs(sample)) == 0:
                raise ValueError('Silent cut')
            k = min(len(sample) // 6, RATE // 30)
            if k:
                sample[-k:] *= np.linspace(1, 0, k, dtype=np.float32)[:, None]
            sample /= max(rms(sample), float(np.max(np.abs(sample))) / 6)
        cue = spatial(sample, part['pan'], job['room'], rng)
        mix[at:at + len(cue)] += cue * 10 ** (part['db'] / 20)
    if seam:
        a = np.linspace(0, math.pi / 2, seam, dtype=np.float32)[:, None]
        mix[:seam] = mix[-seam:] * np.cos(a) + mix[:seam] * np.sin(a)
        mix = mix[:-seam]
    else:
        mix[:72] *= np.linspace(0, 1, 72, dtype=np.float32)[:, None]
    # Give the browser headroom for simultaneously playing layers and speech.
    target = {'bed': -26, 'texture': -29, 'detail': -23}[job['layer']]
    mix *= min(10 ** (target / 20) / max(rms(mix), 1e-8), .74 / max(np.abs(mix).max(), 1e-8))
    path = out / (name + '.mp3')
    ffmpeg('-f', 'f32le', '-ar', str(RATE), '-ac', '2', '-i', '-', '-af',
           'lowpass=f=' + str(job['lowpass']), '-map_metadata', '-1', '-codec:a', 'libmp3lame',
           '-b:a', '96k', '-n', str(path), data=mix.tobytes())
    verify = decode(path)
    peak, avg = float(np.abs(verify).max()), rms(verify)
    jump = float(np.abs(verify[-1] - verify[0]).max()) if loop else 0
    if abs(len(verify) / RATE - length) > .12 or peak > .97 or avg < .0006 or jump > .19:
        raise ValueError(f"Check mix {name} peak {peak:.3f}, RMS {avg:.5f}, boundary {jump:.4f}")
    return dict(name=name, file=path.name, title=job['title'], seconds=length, loop=loop,
                keywords=job['keywords'], sha256=digest(path), source=job['category'],
                peakDb=round(level(peak), 2), rmsDb=round(level(avg), 2), seam=round(jump, 4))

def build(root, cache, out, workers):
    spec = json.loads((root / 'recipe.json').read_text(encoding='utf-8-sig'))
    if spec['version'] != 1 or not 1 <= len(spec['mixes']) <= 512:
        raise ValueError('Unknown or oversized soundscape recipe')
    names = [j['name'] for j in spec['mixes']]
    if len(set(names)) != len(names) or not all(re.fullmatch('[a-z0-9-]{2,64}', s) for s in names):
        raise ValueError('Every sound must have a unique lowercase slug')
    cache.mkdir(parents=True, exist_ok=True)
    out.mkdir(parents=True, exist_ok=False)

    def convert(source):
        if not re.fullmatch('[a-z0-9-]{1,64}', source):
            raise ValueError(source)
        item = spec['sources'][source]
        path = safe(root, item['file'])
        if digest(path) != item['sha256']:
            raise ValueError(f'Updated source: {source}')
        np.save(cache / (source + '.npy'), decode(path), allow_pickle=False)

    with ThreadPoolExecutor(max_workers=workers) as pool:
        list(pool.map(convert, spec['sources']))
        print('Checked source hashes and decoded', len(spec['sources']), flush=True)
        tracks = []
        for record in pool.map(lambda job: render(job, cache, out), spec['mixes']):
            tracks.append(record)
            if len(tracks) % 25 == 0:
                print('Mastered', len(tracks), flush=True)
    if len(set(t['sha256'] for t in tracks)) != len(tracks):
        raise ValueError('Identical master files')
    with (out / 'index.json').open('x', encoding='utf-8') as file:
        json.dump(dict(version=1, tracks=tracks), file, ensure_ascii=False, indent=2)
    print('Printed', len(tracks), 'stereo masters and verified the encoded signals.')


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('project', type=Path)
    parser.add_argument('cache', type=Path)
    parser.add_argument('output', type=Path)
    parser.add_argument('--workers', type=int, default=2, choices=range(1, 5))
    args = parser.parse_args()
    build(args.project.resolve(strict=True), args.cache, args.output, args.workers)
