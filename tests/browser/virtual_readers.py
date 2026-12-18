"""Run with the path to a built Numa.BookStudio.dll and Playwright Chromium installed."""
from pathlib import Path
from playwright.sync_api import expect, sync_playwright
import json
import os
import shutil
import socket
import subprocess
import sys
import tempfile
import time
import urllib.request
import uuid

ROOT = Path(__file__).resolve().parents[2]
STUDIO = ROOT / "src/Numa.BookStudio"
DATA = Path(os.environ.get("Numa__Data__Path") or ROOT.with_name("NumaData"))
FIXTURES = Path(os.environ.get("NUMA_TEST_FIXTURES") or DATA / "tests/Numa.Checks/Fixtures")


def save(path, data):
    path.write_text(json.dumps(data), encoding="utf-8")


def project(workspace):
    key = uuid.uuid4()
    source = "A quiet signal brings a ship to a silent station."
    evidence = dict(paragraphId="p1", quote=source)
    folder = workspace / key.hex
    edition = folder / "editions/test"
    shutil.copytree(FIXTURES / "station", edition)
    test_book = json.loads((edition / "book.json").read_text(encoding="utf-8-sig"))
    test_book.update(formatVersion=12, situations=[dict(id="reserve", subjectId="protagonist", label="Reserve",
                                                       initialValue=4, minimum=0, maximum=8)])
    next(s for s in test_book["scenes"] if s["id"] == "flight-deck")["actions"].append(
        dict(id="recharge",label="Restore reserve",passage="Two units return to the reserve.",
             situationChanges=[dict(situationId="reserve",delta=2)]))
    opening = next(s for s in test_book["scenes"] if s["id"] == "flight-deck")
    opening["actions"].append(dict(id="test-channel", label="Test the channel", passage="One beep."))
    save(edition / "book.json", test_book)
    report = edition / "authoring/playtest.json"
    report.parent.mkdir()
    book = dict(bookId="station-at-dawn", edition="1.0.0")
    save(folder / "project.json", dict(**book, id=str(key), title="Station at Dawn", author="Writer",
         period="", viewpoints="", pdf="Test.pdf", pages=1, chapters=1, paragraphs=1,
         created="2026-01-01T00:00:00+00:00", draft="test", build="test"))
    save(folder / "source.json", dict(fileName="Test.pdf", sha256="0" * 64, pageCount=1, warnings=[],
         chapters=[dict(number=1, title="Arrival", paragraphs=[dict(id="p1", page=1, endPage=1, text=source)])]))
    role = dict(id="lead", name="Lee", aliases=[], publicDescription="Visitor",
                motivation="", privateProfile="", evidence=[evidence])
    save(folder / "draft-test.json", dict(
         setting=dict(period="Future", place="Station", constraints=[], excludedTerms=[], evidence=[evidence]),
         cast=[role], scenes=[dict(order=1, chapter=1, viewpoint="lead", title="Arrival",
             location="Station", passage=source, present=[], traits=[], evidence=[evidence], details=[], choices=[],
             world=dict(senses=dict(rule=["hearing"], basis="source", evidence=evidence)))]))
    fields = """principalTurns characterScenes scenesWithPortableProps scenesWithStorage namedPossessions
        storyArcs relationshipStates emotionalResponses fixtureVariations pickupsPlayed storageActionsPlayed
        transfersPlayed emotionalResponsesPlayed fixtureChangesPlayed laterChoicesPlayed rewrittenCharacterScenes
        sourceBasedCharacterScenes characterPhases worldScenesPrepared socialScenesPrepared scenesWithWitnesses
        scenesWithConversation""".split()
    legacy = dict(**book, routesCompleted=2, scenesVisited=3, detailsByOrigin={}, socialNotesByKind={},
                  **dict.fromkeys(fields, 0))
    path = dict(id="source", strategy="Follow the source", scenario=None, startScene="flight-deck", status="passed",
                mode="offline", note=None, steps=[], failure=None)
    error = dict(code="contradiction", message="An item changed hands.", sceneId="landing", turn=8)
    steps = [dict(sceneId="dock", kind="custom", input=f"Observe signal {i+1}") for i in range(8)]
    failed = dict(path, id="explore", strategy="Explore", status="failed", failure=error, steps=steps)
    skipped = dict(path, id="live", status="skipped", mode="live", strategy="Live sampling", note="Model disabled.")
    readers = dict(**book, digest="0" * 128, paths=[path, failed, skipped],
                   pairs=[dict(left="source", right="explore", comparison="Track custody", failure=error)])
    save(report, dict(legacy, virtualReaders=readers))
    return key, report, readers, legacy


def exercise(url, report, readers, legacy):
    with sync_playwright() as pw:
        browser = pw.chromium.launch()
        page = browser.new_page(viewport={"width": 390, "height": 844},
                                permissions=["clipboard-read", "clipboard-write"])
        errors = []
        page.on("pageerror", lambda error: errors.append(str(error)))
        page.goto(url)
        page.get_by_text("Import playtest", exact=True).click()
        page.get_by_role("link", name="Review paths and comparisons").click()
        section = page.locator("#virtual-readers")
        expect(section).to_contain_text("2 of 3 paths tested")
        expect(section).to_contain_text("1 failed path and 1 failed comparison")
        expect(section.get_by_text("First failure at turn 8", exact=False).first).to_be_visible()
        expect(page.locator("#path-explore li")).to_have_count(5)
        page.get_by_role("link", name="Show all 8 steps").click()
        expect(page.locator("#path-explore li")).to_have_count(8)
        page.get_by_role("button", name="Copy replay command for explore").click()
        expect(section.get_by_text("Copied.")).to_be_visible()
        command = page.evaluate("navigator.clipboard.readText()")
        assert " -- replay " in command and command.endswith("'explore'")
        assert page.evaluate("document.documentElement.scrollWidth <= window.innerWidth")
        page.locator("#path-live summary").click()
        expect(page.get_by_text("Model disabled.")).to_be_visible()
        expect(page.locator("#path-live button")).to_have_count(0)
        page.get_by_role("link", name="Environments").click()
        expect(page.get_by_text("Available senses", exact=True)).to_have_count(1)
        page.set_viewport_size({"width": 1280, "height": 900})
        clean = dict(readers, paths=readers["paths"][:1], pairs=[])
        save(report, dict(legacy, virtualReaders=clean))
        page.goto(url + "/review")
        expect(section).to_contain_text("No issues found on the paths tested.")
        save(report, legacy)
        page.reload()
        expect(section).to_have_count(0)
        expect(page.get_by_role("heading", name="Saved playtest")).to_be_visible()
        page.set_viewport_size({"width": 390, "height": 844})
        page.goto(url + "/play")
        prompt = page.locator("form.prompt")
        prompt.locator("select[name=dialogueTarget]").select_option(label="Change environment")
        prompt.locator("input[name=request]").fill("The wind starts blowing")
        prompt.locator("button").click()
        page.get_by_text("Plans and time · Free · 0 saved", exact=True).click()
        revision = prompt.locator("input[name=revision]").input_value()
        page.get_by_role("button", name="Show follow-up actions", exact=True).click()
        expect(prompt.locator("input[name=revision]")).to_have_value(revision)
        expect(prompt.locator("input[name=request]")).to_have_value("")
        page.get_by_role("button", name="Listen for a lull in the wind (5 min)", exact=True).click()
        expect(prompt.locator("input[name=revision]")).to_have_value(str(int(revision) + 1))
        expect(page.get_by_text("The wind persists through the pause.", exact=False).first).to_be_visible()
        expect(page.get_by_role("button", name="Show follow-up actions")).to_have_count(0)
        page.get_by_role("button", name="Start again", exact=True).click()
        page.get_by_text("Current situation", exact=True).click()
        page.get_by_label("Correct Reserve", exact=False).fill("2")
        page.get_by_role("button", name="Save correction").click()
        page.get_by_text("Current situation", exact=True).click()
        expect(page.get_by_text("Reserve — 2", exact=True).first).to_be_visible()
        page.reload()
        page.get_by_text("Current situation", exact=True).click()
        expect(page.get_by_label("Correct Reserve · 2")).to_be_visible()
        page.locator("form.prompt input[name=request]").fill("goal: Reserve >= 4")
        page.locator("form.prompt button").click()
        page.get_by_text("Plans and time · Free · 1 saved", exact=True).click()
        route=page.locator("details").filter(has_text="Personal intention").get_by_role("button", name="Restore reserve", exact=True)
        expect(route.first).to_be_visible()
        route.first.click()
        page.get_by_text("Plans and time · Free · 0 saved",exact=True).click()
        page.get_by_text("What changed and why", exact=True).first.click()
        expect(page.get_by_text("Restore reserve → Reserve · 2 → 4",exact=True).first).to_be_visible()
        page.locator("form.prompt input[name=request]").fill("Pick up the sensor, then approach the station")
        page.locator("form.prompt button").click()
        expect(page.get_by_text("The sequence stopped here.", exact=False)).to_be_visible()
        expect(page.get_by_role("button", name="Next step · approach the station")).to_have_count(0)
        page.locator("form.prompt input[name=request]").fill("Listen for a signal? Then approach the station")
        page.locator("form.prompt button").click()
        expect(page.get_by_text("Did you mean this action?", exact=False)).to_be_visible()
        expect(page.locator("form.prompt input[name=request]")).to_have_value("Listen for a signal? Then approach the station")
        expect(page.get_by_text("The receiver stays quiet.", exact=True)).to_have_count(0)
        page.get_by_role("button", name="Listen for a signal; approach the station", exact=True).click()
        step = page.get_by_role("button", name="Next step · approach the station")
        expect(step).to_be_visible()
        expect(page.get_by_text("The receiver stays quiet.", exact=True)).to_be_visible()
        page.reload()
        expect(step).to_be_visible()
        assert page.evaluate("document.documentElement.scrollWidth <= window.innerWidth")
        step.click()
        expect(page.get_by_text("End of this route.", exact=True)).to_be_visible()
        expect(step).to_have_count(0)
        assert not errors, errors
        browser.close()


def main():
    dll = Path(sys.argv[1]).resolve(strict=True)
    with tempfile.TemporaryDirectory(prefix="numa-virtual-ui-") as directory:
        workspace = Path(directory)
        key, report, readers, legacy = project(workspace)
        with socket.socket() as sock:
            sock.bind(("127.0.0.1", 0))
            base = f"http://127.0.0.1:{sock.getsockname()[1]}"
        env = dict(os.environ, Numa__Studio__Path=directory, Numa__Studio__PlaytestBook="",
                   Numa__Ai__Enabled="false", OPENROUTER_API_KEY="", Numa__Ai__ApiKey="")
        proc = subprocess.Popen(["dotnet", str(dll), "--urls", base, "--contentRoot", str(STUDIO)],
                                cwd=STUDIO, env=env, creationflags=getattr(subprocess, "CREATE_NO_WINDOW", 0))
        try:
            for _ in range(90):
                if proc.poll() is not None:
                    raise RuntimeError("The isolated Studio host exited.")
                try:
                    with urllib.request.urlopen(base + "/studio.css", timeout=1):
                        break
                except OSError:
                    time.sleep(.25)
            exercise(f"{base}/manuscripts/{key}", report, readers, legacy)
        finally:
            if proc.poll() is None:
                proc.terminate()
                proc.wait(timeout=10)
        print("Studio playtest summaries, failure review, source details, follow-up actions and replay command passed.")


if __name__ == "__main__":
    main()
