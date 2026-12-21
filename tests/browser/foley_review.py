"""After --foley-publication, pass Studio DLL, disposable test port and the Gold Rush edition folder."""

from contextlib import contextmanager
import json
from pathlib import Path
import subprocess
import sys
import tempfile

from playwright.sync_api import expect, sync_playwright
from studio_sounds import host


SCENE = "role.source-narrator.69"
KEY = "heels:2156"
BOOK = "gold-rush"
where = f"book_id='{BOOK}' AND scene_id='{SCENE}' AND event_key='{KEY}'"


def sql(port, query):
    command = ["psql", "-X", "-w", "-qAt", "-v", "ON_ERROR_STOP=1", "-h", "127.0.0.1",
               "-p", str(port), "-U", "numa_reader_app", "-d", "numa_reader_test", "-f", "-"]
    return subprocess.run(command, input=query, text=True, capture_output=True, check=True, timeout=15).stdout.strip()


def active(port):
    return sql(port, f"SELECT encode(convert_to(parts::text,'UTF8'),'hex') FROM numa_reader.sound_performances WHERE {where};")


@contextmanager
def pending(port, evidence):
    # Refuse any database other than the isolated one seeded by FoleyPublicationChecks.
    moved = sql(port, f"""
        WITH moved AS (
            DELETE FROM numa_reader.sound_performances
            WHERE {where} AND current_database()='numa_reader_test'
              AND (SELECT count(*) FROM numa_reader.book_editions)=1
              AND (SELECT count(*) FROM numa_reader.sound_performances WHERE book_id='{BOOK}')=318
              AND NOT EXISTS (SELECT FROM numa_reader.pending_sound_placements)
              AND NOT EXISTS (SELECT FROM numa_reader.generated_sounds
                              WHERE model <> 'test' OR prompt <> 'Bundled test tap' OR NOT approved)
            RETURNING *
        )
        INSERT INTO numa_reader.pending_sound_placements
            (book_id, origin_edition, origin_digest, target_edition, scene_id, event_key, parts, evidence, reason)
        SELECT e.book_id, e.edition, e.digest, e.edition, m.scene_id, m.event_key, m.parts,
            convert_from(decode('{evidence.encode().hex()}','hex'),'UTF8'), 'Check the crossing on the landing.'
        FROM moved m JOIN numa_reader.book_editions e USING (book_id, edition)
        RETURNING encode(convert_to(parts::text,'UTF8'),'hex');
    """)
    if not moved:
        raise RuntimeError("Run --foley-publication on the disposable Gold Rush database first.")
    parts = bytes.fromhex(moved)
    try:
        yield moved
    finally:
        # A confirmed dismissal intentionally leaves the slot empty. Restore
        # the test recording without overwriting a successful attachment.
        sql(port, f"""
            BEGIN;
            DELETE FROM numa_reader.pending_sound_placements WHERE {where};
            INSERT INTO numa_reader.sound_performances(book_id,edition,digest,scene_id,event_key,parts)
            SELECT book_id,edition,digest,'{SCENE}','{KEY}',convert_from(decode('{parts.hex()}','hex'),'UTF8')::jsonb
            FROM numa_reader.book_editions WHERE book_id='{BOOK}' ON CONFLICT DO NOTHING;
            COMMIT;
        """)
        assert active(port) == moved


def fits(page):
    assert page.evaluate("document.documentElement.scrollWidth <= window.innerWidth"), page.url


def exercise(page, base, port, evidence):
    url = base + "/FoleyReview"
    with pending(port, evidence) as original:
        page.goto(url)
        page.get_by_label("Published book ID").fill(BOOK)
        page.get_by_role("button", name="Open review").click()
        page.locator("aside a.foley-item").click()
        expect(page.locator("#placement blockquote")).to_have_text(evidence)
        fits(page)
        audio = page.locator("#placement audio")
        expect(audio).to_have_count(len(json.loads(bytes.fromhex(original))))
        assert audio.first.evaluate("async a => { await a.play(); a.pause(); return a.duration > 0 }")

        page.get_by_label("Chapter", exact=True).fill("69")
        page.get_by_label("Scene title, ID or viewpoint").fill(SCENE)
        page.get_by_role("button", name="Find scenes").click()
        fits(page)
        page.locator("#destination a.foley-item").filter(has_text=SCENE).click()
        expect(page.locator("input[name=targetScene]")).to_have_value(SCENE)
        page.locator("select[name=targetKey]").select_option(KEY)
        fits(page)
        page.get_by_role("button", name="Attach to published edition").click()
        expect(page.get_by_role("status")).to_contain_text("Attached the performance")
        expect(page.locator("aside")).to_contain_text("No sound placements need review")
        assert active(port) == original

    with pending(port, evidence):
        page.goto(url + "?bookId=" + BOOK)
        page.get_by_text("Dismiss this placement", exact=True).click()
        confirm = page.locator("input[name=confirmed]")
        expect(confirm).not_to_be_checked()
        # Bypass native form validation to exercise the server's confirmation check.
        with page.expect_navigation():
            confirm.evaluate("input => input.form.submit()")
        expect(page.get_by_role("alert")).to_contain_text("Confirm dismissal")
        page.get_by_text("Dismiss this placement", exact=True).click()
        confirm.check()
        fits(page)
        page.get_by_role("button", name="Confirm dismissal").click()
        expect(page.get_by_role("status")).to_contain_text("Placement dismissed")
        expect(page.locator("aside")).to_contain_text("No sound placements need review")
        assert not active(port)


def main():
    dll = Path(sys.argv[1]).resolve(strict=True)
    port = int(sys.argv[2])
    book = json.loads((Path(sys.argv[3]) / "book.json").read_bytes())
    if not 1024 <= port <= 65535 or book["id"] != BOOK:
        raise ValueError("Supply the local Numa test database port and the Gold Rush edition folder.")
    scene = next(s for s in book["scenes"] if s["id"] == SCENE)
    cue = next(c for c in scene["passageSounds"] if f"{c['cue']}:{c['start']}" == KEY)
    passage = scene["passage"].encode("utf-16-le")
    evidence = passage[2*cue["start"]:2*(cue["start"]+cue["length"])].decode("utf-16-le")
    with tempfile.TemporaryDirectory(prefix="numa-foley-review-") as directory, sync_playwright() as pw:
        with host(dll, port, Path(directory)) as base:
            browser = pw.chromium.launch(args=["--mute-audio"])
            page = browser.new_page(viewport={"width": 375, "height": 800})
            errors = []
            page.on("pageerror", lambda error: errors.append(str(error)))
            exercise(page, base, port, evidence)
            assert not errors, errors
            browser.close()
    print("Gold Rush Foley review passed for preview, scene search, attachment and confirmed dismissal.")


if __name__ == "__main__":
    main()
