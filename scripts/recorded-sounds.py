"""Rebuild Numa's surface mixes and short tap-water cuts from credited CC0 takes.

Run with Python 3 and FFmpeg. The source MP3s remain untouched. Each variant is
an edit of a real recording. No synthetic oscillators or network access.
"""
import subprocess
from pathlib import Path

ASSETS = Path(__file__).resolve().parents[1] / "src/Numa.Application/SoundAssets"
SURFACES = {
    # Short early reflections, warmer boards, or the damping of a soft floor.
    "stone": "highpass=f=82,treble=g=2:f=3300,aecho=0.86:0.88:19|37|59:0.21|0.11|0.055",
    "wood": "equalizer=f=315:t=q:w=1.2:g=3,treble=g=-2:f=3500,aecho=0.9:0.93:13|29:0.12|0.055",
    "soft": "lowpass=f=1050,treble=g=-5:f=1800,volume=0.87",
}


def render(name, sources, filters):
    command = ["ffmpeg", "-v", "error", "-y", "-nostdin"]
    for source in sources:
        command.extend(["-i", f"{source}.mp3"])
    command.extend(["-filter_complex", filters + ",alimiter=limit=0.76:level=0:latency=1",
                    "-map_metadata", "-1", "-ac", "1", "-ar", "44100", "-b:a", "112k", "-f", "mp3", "pipe:1"])
    data = subprocess.check_output(command, cwd=ASSETS)
    if not 1024 < len(data) < 100_000:
        raise ValueError(f"Unexpected recording length for {name}")
    (ASSETS / f"{name}.mp3").write_bytes(data)


def build():
    for surface, tone in SURFACES.items():
        for take in (1, 2):
            for kind in ("heels", "heeltap"):
                render(f"{surface}{kind}-{take}", [f"{kind}-{take}"], tone)
            # The three original wooden footfalls each contain one step.
            order = (1, 2, 3) if take == 1 else (3, 1, 2)
            delay, last = (445, 923) if take == 1 else (488, 949)
            render(f"{surface}steps-{take}", [f"footsteps-{i}" for i in order],
                   f"[1:a]adelay={delay}:all=1[b];[2:a]adelay={last}:all=1[c];"
                   f"[0:a][b][c]amix=inputs=3:normalize=0,{tone}")
    for take, start in enumerate((0.45, 3.2), 1):
        render(f"shortrinse-{take}", ["faucet-1"],
               f"atrim=start={start}:duration=1.55,asetpts=PTS-STARTPTS,"
               "afade=t=in:d=0.08,afade=t=out:st=1.34:d=0.21")
    # Keep the same bell timbre and original three-strike timing.
    render("recordedhandbelltriple-1", ["recordedhandbell-1"] * 3,
           "[1:a]adelay=266:all=1[b];[2:a]adelay=532:all=1[c];"
           "[0:a][b][c]amix=inputs=3:weights='0.85 0.78 0.9':normalize=0")


if __name__ == "__main__":
    build()
