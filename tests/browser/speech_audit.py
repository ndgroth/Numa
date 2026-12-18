"""Exercise a generated speech audit locally using its real recording directory."""

import hashlib
import json
from pathlib import Path
import sys
from playwright.sync_api import expect, sync_playwright


def main():
    report = Path(sys.argv[1]).resolve()
    data = json.loads(report.with_suffix(".json").read_text("utf-8"))
    ready = [t for t in data["takes"] if t["file"]]
    assert ready and data["summary"]["ready"] == len(ready)
    assert len(set(t["key"] for t in data["takes"])) == data["summary"]["unique"]
    assert sum(len(t["uses"]) for t in data["takes"]) == data["summary"]["occurrences"]
    with sync_playwright() as pw:
        browser = pw.chromium.launch()
        page = browser.new_page(viewport={"width": 375, "height": 720})
        errors = []
        page.on("pageerror", lambda e: errors.append(str(e)))
        page.on("request", lambda r: None if r.url.startswith("file:") else errors.append(r.url))
        page.goto(report.as_uri())
        expect(page.get_by_role("heading", level=1)).to_have_text("Speech review")
        page.locator("#filter").select_option("ready")
        assert page.locator("article").count() == min(16, len(ready))
        if len(ready) > 16:
            page.locator("#next").click()
            assert "17" in page.locator("#position").text_content()
            page.locator("#prev").click()
        first = ready[0]
        page.locator("#search").fill(first["key"])
        expect(page.locator("article")).to_have_count(1)
        assert page.evaluate("document.documentElement.scrollWidth <= innerWidth")
        assert hashlib.sha256((report.parent / first["file"]).read_bytes()).hexdigest() == first["sha256"]
        assert page.locator("audio").first.evaluate("async a => { await a.play(); a.pause(); return a.duration > 0 }")
        page.locator("article select").select_option("retake")
        with page.expect_download() as save:
            page.locator("#save").click()
        result = json.loads(save.value.path().read_text("utf-8"))
        assert result["rows"] == [dict(key=first["key"], sha256=first["sha256"], uses=first["uses"], decision="retake")]
        page.reload()
        page.locator("#filter").select_option("ready")
        page.locator("#search").fill(first["key"])
        expect(page.locator("article select")).to_have_value("retake")
        if data.get("recognizer"):
            assert data["summary"]["recognized"] == sum("listening" in t for t in ready)
            if data["summary"]["retakes"]:
                page.locator("#search").fill("")
                page.locator("#filter").select_option("alternatives")
                candidate = next(t for t in ready if t.get("listening", {}).get("candidates"))
                take = candidate["listening"]["candidates"][0]
                wav = report.parent / take["file"]
                assert "retakes" in wav.parts and hashlib.sha256(wav.read_bytes()).hexdigest() == take["sha256"]
                page.locator("article details summary").first.click()
                assert page.locator("article details audio").first.evaluate("async a => { await a.play(); a.pause(); return a.duration > 0 }")
                expect(page.locator("article details").first).to_contain_text(take["heard"]["text"])
        if data["summary"]["missing"]:
            page.locator("#search").fill("")
            page.locator("#filter").select_option("Missing recording")
            assert not page.locator("audio").count()
        assert not errors, errors
        browser.close()
        print("Passed speech audit deduplication, navigation, playback, review export and local storage.")


if __name__ == "__main__":
    main()
