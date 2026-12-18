"""Exercise anonymous, offline review and the scoring CLI without retaining test ratings."""
import json
from pathlib import Path
import subprocess
import sys
import tempfile
from playwright.sync_api import sync_playwright

executable, directory = Path(sys.argv[1]).resolve(), Path(sys.argv[2]).resolve()
with tempfile.TemporaryDirectory() as work, sync_playwright() as pw:
    browser = pw.chromium.launch(headless=True)
    for lang in ("en", "fr"):
        submissions = []
        def score(files):
            return subprocess.run(["dotnet", str(executable), "--score-ratings", str(directory), *files],
                                  capture_output=True, text=True, timeout=25)
        for voter in range(2):
            context = browser.new_context(accept_downloads=True, offline=True,
                                          viewport={"width": 375 if voter == 0 else 980, "height": 780})
            page = context.new_page()
            failures, requests = [], []
            page.on("pageerror", lambda e: failures.append(str(e)))
            page.on("request", lambda r: requests.append(r.url))
            page.goto((directory / f"review-{lang}.html").as_uri())
            assert "proposed" not in page.content() and "generated" not in page.content()
            for item in range(20):
                if item == 4:
                    page.reload()
                    assert page.locator("#counter").inner_text() == "4 / 20"
                assert page.evaluate("document.body.scrollWidth <= window.innerWidth")
                assert not page.locator(".scale").count()
                page.locator(".choices button").nth(voter).click()
                if page.locator(".scale").count():
                    assert page.locator(".next").is_disabled()
                    for row in page.locator(".scale").all():
                        row.locator("button").nth(voter + 2).click()
                    page.locator(".next").click()
            assert not failures and all(r.startswith("file:") for r in requests)
            with page.expect_download() as save:
                page.locator(".next").click()
            target = Path(work) / f"{lang}-{voter}.json"
            save.value.save_as(target)
            submissions.append(str(target))
            context.close()
        output = score(submissions)
        assert output.returncode == 0, output.stderr
        data = json.loads(output.stdout)
        assert sum(g["ratings"] for g in data) == 40
        assert all(g["reviewers"] == 2 and g["unanimousActionItems"] == 0 for g in data)
        assert all(g["voice"] == 3.5 for g in data if g["source"] != "abstention")
        assert score([submissions[0]] * 2).returncode != 0
        file = Path(submissions[0])
        modified = json.loads(file.read_text())
        modified["answers"][0]["choice"] = 9
        file.write_text(json.dumps(modified))
        assert score(submissions).returncode != 0
    browser.close()
print("Blind English and French review passed. Test ratings discarded.")
