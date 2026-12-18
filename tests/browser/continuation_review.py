"""Synthetic, disposable check of the blind comparison CLI and its paired reader form."""

import json
import random
import subprocess
import sys
import tempfile
import uuid
from pathlib import Path

from playwright.sync_api import sync_playwright

sys.path.insert(0, str(Path(__file__).resolve().parents[2] / "scripts"))
import blind_comparison as trial


def ledger():
    rows = []
    for lang in trial.LANGUAGES:
        for speaker in range(trial.SPEAKERS):
            for i in range(trial.PER_SPEAKER):
                code = f"{lang}-{speaker}-{i}"
                rows.append(dict(id=code, language=lang, speaker=f"private-{speaker}", status="accepted",
                                 context=f"{code} </script><script>throw 1</script>", action="A door closes.",
                                 human="First prose.", generated="Second prose.",
                                 factsCorrect=True, viewpointCorrect=True))
        for status in ("unattempted", "fallback"):
            rows.append(dict(id=lang + status, language=lang, speaker="private-0", status=status))
    return dict(version=1, synthetic=True, heldOut=True, authorization="fixture only", samples=rows)


def check_browser(forms):
    with sync_playwright() as pw:
        browser = pw.chromium.launch()
        # The existing pilot loads the same template with a single candidate
        # and a required action choice before the three ratings.
        original = dict(pack="pilot", items=[dict(id="item", language="en", context="A door.",
                                                 request="Close it.", approved="It closes.", candidate="It shuts.",
                                                 options=["Open", "Close"])])
        pilot = forms / "pilot.html"
        pilot.write_text(trial.TEMPLATE.read_text(encoding="utf-8").replace("/*CARDS*/", json.dumps(original)),
                         encoding="utf-8")
        page = browser.new_page(offline=True)
        page.goto(pilot.as_uri())
        assert page.locator(".choices button").count() == 3 and not page.locator(".scale").count()
        page.locator(".choices button").first.click()
        assert page.locator(".scale").count() == 3
        page.close()
        for lang in trial.LANGUAGES:
            page = browser.new_page(viewport={"width": 390, "height": 844}, offline=True)
            errors = []
            page.on("pageerror", lambda e: errors.append(str(e)))
            page.goto(next(forms.glob(lang + "-*.html")).as_uri())
            assert page.locator("html").get_attribute("lang") == lang
            assert page.evaluate("document.body.scrollWidth <= window.innerWidth")
            assert page.locator("article").count() == 3
            assert page.locator(".next").is_disabled()
            for scale in page.locator(".scale").all():
                scale.locator("button").first.click()
            page.locator(".next").click()
            page.reload()
            assert page.locator("#counter").inner_text() == f"1 / {trial.PAIRS}" and not errors
            page.close()
        browser.close()


def check():
    with tempfile.TemporaryDirectory() as work:
        root = Path(work)
        path, out, replies = root / "ledger.json", root / "pack", root / "responses"
        data = ledger()
        replies.mkdir()

        def run(action, *extra, code):
            path.write_text(json.dumps(data))
            result = subprocess.run([sys.executable, "-B", trial.__file__, action, path, out, *extra],
                                    text=True, capture_output=True, timeout=40)
            assert result.returncode == code, (result.stderr, result.stdout)
            return json.loads(result.stdout) if result.stdout else None

        data["samples"][0]["factsCorrect"] = False
        assert run("prepare", code=1)["counts"]["en"]["errors"] == 1 and not out.exists()
        data["samples"][0]["factsCorrect"] = True
        data["samples"][-1]["generated"] = "Excluded response"
        assert run("prepare", code=1) is None and not out.exists()
        del data["samples"][-1]["generated"]
        report = run("prepare", code=0)
        assert report["counts"]["en"] == dict(eligible=34, attempted=33, fallback=1, accepted=32,
                                              acceptanceRate=32/33, errors=0)
        assert run("score", replies, code=1) is None
        check_browser(out / "forms")
        seed = trial.read(out / "private-key.json")["seed"]
        groups, _, _ = trial.inventory(data)
        rng = random.Random(42)
        for index, (lang, public, answers) in enumerate(trial.assignments(groups, seed)):
            body = (out / "forms" / f'{lang}-{public["pack"]}.html').read_text(encoding="utf-8")
            assert all(secret not in body for secret in ("private-", "fixture only", seed, '"generated"'))
            assert sum(side for _, side in answers.values()) == trial.PAIRS // 2
            response = dict(pack=public["pack"], rater=str(uuid.uuid4()), answers=[])
            for item in public["items"]:
                i, side = answers[item["id"]]
                assert item["pair"][side] == "First prose."
                # French guesses vary only by reader. Repeated votes cannot
                # supply the precision of independent votes on each passage.
                hit = rng.randrange(2) if lang == "en" else index % 2
                ratings = [dict(voice=4, continuity=4, dialogue=4) for _ in range(2)]
                if lang == "fr":
                    ratings[1 - side]["dialogue"] = 2
                response["answers"].append(dict(id=item["id"], ratings=ratings,
                                                origin="AB"[side if hit else 1 - side]))
            file = replies / f"{index}.json"
            file.write_text(json.dumps(response))
        report = run("score", replies, "--independent", code=1)
        fr = report["results"]["fr"]
        assert report["status"] == "descriptive only" and fr["originAccuracy"]["mean"] == .5
        assert fr["originAccuracy"]["ci95"][0] < .4 and not fr["originAccuracy"]["passed"]
        assert fr["dialogue"]["mean"] == -2 and not fr["dialogue"]["passed"]
        assert report["results"]["en"]["originAccuracy"]["passed"]
        file.write_text((replies / "0.json").read_text())
        assert run("score", replies, code=1) is None
        response["answers"][0]["ratings"][0]["voice"] = 6
        file.write_text(json.dumps(response))
        assert run("score", replies, code=1) is None
        data["samples"][0]["context"] = "A different context."
        assert run("score", replies, code=1) is None


if __name__ == "__main__":
    check()
    print("Passed paired blinding, review forms, accounting, crossed intervals and invalid input checks.")
