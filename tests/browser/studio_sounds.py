"""Run with Numa.BookStudio.dll, a loopback numa_reader_test port, an edition directory and optional cue.

Requires psql, Playwright Chromium and a test login for numa_reader_app.
The host runs without provider keys. The selected edition is read only.
"""

from contextlib import contextmanager
import hashlib
import json
import os
from pathlib import Path
import secrets
import socket
import subprocess
import sys
import tempfile
import time
import urllib.request
import uuid

from playwright.sync_api import expect, sync_playwright


ROOT = Path(__file__).resolve().parents[2]
STUDIO = ROOT / "src/Numa.BookStudio"
ASSETS = ROOT / "src/Numa.Application/SoundAssets"


def manuscript(workspace, edition, cue):
    source_bytes = (edition / "book.json").read_bytes()
    book = json.loads(source_bytes)
    opening = [scene for scene in book["scenes"] if scene.get("chapter") == 1 and scene.get("passage")]
    matches = [(scene, sound["cue"]) for scene in opening for sound in scene.get("passageSounds") or []]
    if cue is None:
        cue = next((name for _, name in matches if name.isascii() and name.isalnum()
                    and (ASSETS / f"{name}-1.mp3").is_file()), None)
    if not cue or not cue.isascii() or not cue.isalnum():
        raise ValueError("Supply an opening cue with a bundled recording")
    scene = next((item for item, name in matches if name == cue), opening[0])
    key = uuid.uuid4()
    folder = workspace / key.hex
    folder.mkdir()
    project = dict(id=str(key), title=book["title"], author=book["author"], bookId=book["id"], edition=book["edition"],
                   period="", viewpoints="", pdf="book.json", pages=1, chapters=1, paragraphs=1,
                   created="2026-01-01T00:00:00+00:00")
    paragraph = dict(id="p1", page=1, endPage=1, text=scene["passage"])
    source = dict(fileName="book.json", sha256=hashlib.sha256(source_bytes).hexdigest(), pageCount=1, warnings=[],
                  chapters=[dict(number=1, title=scene["title"], paragraphs=[paragraph])])
    (folder / "project.json").write_text(json.dumps(project), encoding="utf-8")
    (folder / "source.json").write_text(json.dumps(source), encoding="utf-8")
    return key, cue, (ASSETS / f"{cue}-1.mp3").read_bytes()


@contextmanager
def host(dll, port, workspace):
    with socket.socket() as sock:
        sock.bind(("127.0.0.1", 0))
        base = f"http://127.0.0.1:{sock.getsockname()[1]}"
    inherited = {key: value for key, value in os.environ.items()
                 if not key.upper().startswith(("NUMA__", "ELEVENLABS_", "OPENROUTER_"))}
    env = dict(inherited, ASPNETCORE_ENVIRONMENT="Production", DOTNET_ENVIRONMENT="Production",
               Numa__Studio__Path=str(workspace), Numa__Studio__PlaytestBook="", Numa__Data__Path=str(workspace),
               Numa__Ai__Enabled="false", OPENROUTER_API_KEY="", Numa__Ai__ApiKey="",
               Numa__Ai__Tasks__SoundEffects__Enabled="false", ELEVENLABS_API_KEY="",
               Numa__Ai__Tasks__SoundEffects__ApiKey="", Logging__LogLevel__Default="Warning",
               Numa__Database__ConnectionString=f"Host=127.0.0.1;Port={port};Database=numa_reader_test;Username=numa_reader_app")
    process = subprocess.Popen(["dotnet", str(dll), "--urls", base, "--contentRoot", str(STUDIO)],
                               cwd=STUDIO, env=env, creationflags=getattr(subprocess, "CREATE_NO_WINDOW", 0))
    try:
        for _ in range(90):
            if process.poll() is not None:
                raise RuntimeError("The test Studio host exited")
            try:
                with urllib.request.urlopen(base + "/Sounds", timeout=3):
                    break
            except OSError:
                time.sleep(.25)
        else:
            raise RuntimeError("The test Studio host did not start")
        yield base
    finally:
        if process.poll() is None:
            process.terminate()
            process.wait(timeout=10)


@contextmanager
def candidate(port, cue, sample):
    # A legacy recording has no duration or loop metadata. It must still be reviewable.
    command = ["psql", "-X", "-w", "-q", "-v", "ON_ERROR_STOP=1", "-h", "127.0.0.1", "-p", str(port),
               "-U", "numa_reader_app", "-d", "numa_reader_test", "-f", "-"]
    context = secrets.token_hex(32)
    prompt = f"Opening cue {cue} {context[:12]}"
    seed = f"""
        BEGIN;
        INSERT INTO numa_reader.generated_sound_prompts(context_hash, prompt)
        VALUES (decode('{context}','hex'), '{prompt}');
        INSERT INTO numa_reader.generated_sounds(recording_id,context_hash,prompt_revision,prompt,model,content_hash,content)
        VALUES (decode('{secrets.token_hex(32)}','hex'),decode('{context}','hex'),1,'{prompt}','test',
                decode('{hashlib.sha256(sample).hexdigest()}','hex'),decode('{sample.hex()}','hex'));
        COMMIT;
    """
    subprocess.run(command, input=seed, text=True, check=True, timeout=15)
    try:
        yield prompt
    finally:
        remove = f"DELETE FROM numa_reader.generated_sound_prompts WHERE context_hash=decode('{context}','hex');"
        subprocess.run(command, input=remove, text=True, check=True, timeout=15)


def exercise(page, base, book, cue, sample, prompt):
    page.goto(base + "/Sounds")
    expect(page.get_by_role("button", name="Generate clip")).to_be_disabled()
    expect(page.locator("select[name=seconds] option[value='8']")).to_contain_text("320 credits")
    page.get_by_role("button", name="Refresh balance").click()
    expect(page.get_by_role("status")).to_contain_text("Balance unavailable")
    limit = page.locator("input[name=limit]")
    original = limit.input_value()

    def set_budget(value):
        limit.fill(value)
        with page.expect_navigation():
            page.get_by_role("button", name="Save limit").click()
        page.reload()
        expect(limit).to_have_value(value)

    try:
        set_budget("400")
        expect(page.get_by_role("progressbar")).to_have_attribute("max", "400")
        set_budget("0")
        expect(page.get_by_text("New generation paused")).to_be_visible()
    finally:
        page.goto(base + "/Sounds")
        set_budget(original)

    clip = page.locator("article.sound-clip").filter(has_text=prompt)
    expect(clip).to_have_count(1)
    assert page.evaluate("document.documentElement.scrollWidth <= window.innerWidth")
    preview = clip.locator("audio")
    assert page.request.get(preview.evaluate("a => a.src")).status == 404
    assert preview.evaluate("async a => { await a.play(); a.pause(); return a.duration > 0 }")
    page.goto(f"{base}/Sounds?id={book}&approvedOnly=true")
    expect(clip).to_have_count(0)
    page.goto(f"{base}/Sounds?id={book}")
    expect(clip.locator("select[name=cue]")).to_have_count(0)
    clip.get_by_text("Edit keywords", exact=True).click()
    clip.locator("input[name=keywords]").fill("metal keyring")
    clip.get_by_role("button", name="Save keywords").click()
    expect(clip.locator(".foley-keywords")).to_have_text("metal keyring")
    # A direct form submission must also respect the review gate.
    approval = clip.locator('form[action*="handler=Approve"]')
    blocked = page.request.post(f"{base}/Sounds?id={book}&handler=Assign", form={
        "__RequestVerificationToken": approval.locator("input[name=__RequestVerificationToken]").input_value(),
        "clipId": approval.locator("input[name=clipId]").input_value(), "cue": cue, "chapter": "1",
    }, max_redirects=0)
    assert blocked.status == 200 and "Choose an approved recording" in blocked.text()
    clip.get_by_role("button", name="Approve", exact=True).click()
    expect(clip.get_by_role("button", name="Approve", exact=True)).to_have_count(0)
    page.locator("textarea[name=prompt]").fill("metal keys")
    page.get_by_role("button", name="Find layers").click()
    expect(page.locator(".foley-layer")).to_contain_text(prompt)
    expect(page.locator("textarea[name=prompt]")).to_have_value("metal keys")

    def assign(chapter):
        clip.get_by_text("Assign to book", exact=True).click()
        clip.locator("select[name=cue]").select_option(cue)
        clip.locator("input[name=chapter]").fill(chapter)
        with page.expect_navigation():
            clip.get_by_role("button", name="Assign recording", exact=True).click()

    project = f"{base}/manuscripts/{book}"
    for chapter, name in [("1", f"chapter-1-{cue}.mp3"), ("", f"{cue}.mp3")]:
        page.goto(project)
        page.get_by_role("link", name="Open sound library").click()
        assign(chapter)
        page.goto(project)
        audio = page.get_by_label(f"Listen to {name}", exact=True)
        expect(audio).to_be_visible()
        url = audio.evaluate("a => a.src")
        assert page.request.get(url).body() == sample
        page.get_by_role("link", name="Open sound library").click()
        assign(chapter)
        expect(page.get_by_role("alert")).to_contain_text("already uses " + name)
        page.goto(project)
        assert audio.evaluate("a => a.src") == url, "An unconfirmed replacement changed the recording revision"
    expect(page.locator("form.recordings audio")).to_have_count(2)


def main():
    dll = Path(sys.argv[1]).resolve(strict=True)
    port = int(sys.argv[2])
    edition = Path(sys.argv[3]).resolve(strict=True)
    if not 1024 <= port <= 65535:
        raise ValueError("Supply the local Numa test database port")
    with tempfile.TemporaryDirectory(prefix="numa-sounds-ui-") as directory, sync_playwright() as pw:
        workspace = Path(directory)
        book, cue, sample = manuscript(workspace, edition, sys.argv[4] if len(sys.argv) > 4 else None)
        with host(dll, port, workspace) as base, candidate(port, cue, sample) as prompt:
            browser = pw.chromium.launch()
            page = browser.new_page(viewport={"width": 390, "height": 844})
            errors = []
            page.on("pageerror", lambda error: errors.append(str(error)))
            exercise(page, base, book, cue, sample, prompt)
            assert not errors, errors
            browser.close()
    print(f"Passed sound budget changes, protected audition, approval, chapter and book assignment of {cue}, and replacement protection.")


if __name__ == "__main__":
    main()
