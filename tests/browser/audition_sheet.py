"""Exercise the private audition sheet with a real local WAV and no server."""

import hashlib
import json
from pathlib import Path
import sys
import tempfile
import wave

from playwright.sync_api import expect, sync_playwright


def main():
    with tempfile.TemporaryDirectory() as scratch, sync_playwright() as pw:
        browser = pw.chromium.launch()
        page = browser.new_page(viewport={"width": 375, "height": 720})
        errors = []
        page.on("pageerror", lambda error: errors.append(str(error)))
        page.on("request", lambda r: None if r.url.startswith("file:") else errors.append(r.url))
        if sys.argv[1:]:
            path = Path(sys.argv[1]).resolve()
            page.goto(path.as_uri())
            rows = json.loads(page.locator("#data").text_content())["rows"]
            expect(page.locator("select")).to_have_count(len(rows))
            for row in rows:
                if row["sha256"]:
                    wav = path.parent / row["file"]
                    assert hashlib.sha256(wav.read_bytes()).hexdigest() == row["sha256"]
            expect(page.locator("audio").first).to_be_visible()
            assert page.locator("audio").first.evaluate("async a => { await a.play(); a.pause(); return a.duration > 0 }")

        folder = Path(scratch)
        src = Path(__file__).resolve().parents[2] / "src"
        template = (src / "Numa.Application/Speech/Review/AuditionTemplate.html").read_text("utf-8")
        template = template.replace("/*numa*/", (src / "Numa.Web/wwwroot/numa.css").read_text("utf-8"))
        sheet = folder / "review.html"
        recording = folder / "actor.wav"
        label = "Actor <label> & friends"
        rows = [dict(role="actor", name=label, file="actor.wav", take="one"),
                dict(role="pending", name="Pending", file="later.wav", sha256=None, take="two")]

        def write_sample(value):
            with wave.open(str(recording), "wb") as track:
                track.setparams((1, 2, 24000, 0, "NONE", ""))
                track.writeframes(value * 2400)
            rows[0]["sha256"] = hashlib.sha256(recording.read_bytes()).hexdigest()
            data = dict(book="test", title="Example", edition="1", chapter=1, rows=rows, filename="test")
            sheet.write_text(template.replace("<!--payload-->", json.dumps(data)), encoding="utf-8")

        write_sample(b"\0\0")
        page.goto(sheet.as_uri())
        choice = page.get_by_role("combobox", name="Decision for " + label)
        expect(choice).to_have_value("unreviewed")
        expect(page.get_by_role("combobox", name="Decision for Pending")).to_be_disabled()
        assert page.evaluate("document.documentElement.scrollWidth <= innerWidth")
        assert page.locator("audio").evaluate("async a => { await a.play(); a.pause(); return a.duration > 0 }")
        choice.select_option("approved")
        page.reload()
        expect(choice).to_have_value("approved")
        write_sample(b"\x01\0")
        page.reload()
        expect(choice).to_have_value("unreviewed")
        choice.select_option("retake")
        with page.expect_download() as save:
            page.get_by_role("button", name="Download review JSON").click()
        result = json.loads(save.value.path().read_text("utf-8"))
        assert [row["decision"] for row in result["rows"]] == ["retake", "missing"]
        assert result["rows"][0]["sha256"] == rows[0]["sha256"]
        page.add_init_script("Object.defineProperty(window,'localStorage',{get:()=>{throw new Error('disabled')}})")
        page.reload()
        expect(page.locator("#help")).to_contain_text("cannot save")
        choice.select_option("approved")
        expect(page.locator("#counts")).to_contain_text("1 approved")
        assert not errors, errors
        browser.close()
        print("Passed offline playback, digest-bound reviews, mobile width and JSON export.")


if __name__ == "__main__":
    main()
