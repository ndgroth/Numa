"""Exercise password recovery on a loopback reader with local code delivery and profiles."""
import hashlib
from pathlib import Path
import re
import sys
import time
from urllib.parse import urlsplit
from uuid import uuid4

from playwright.sync_api import expect, sync_playwright

from first_reader import LAPTOP, PHONE, credentials, fits
from startup_login import check_login_layout, picker


def submit(page, label):
    with page.expect_response(lambda r: r.request.is_navigation_request() and r.request.method == "POST") as result:
        page.get_by_role("button", name=label, exact=True).click()
    return result.value.status


def open_recovery(page, origin, suffix):
    link = page.get_by_role("link", name="Forgot password?", exact=True)
    target = "/account/forgot-password" + suffix
    expect(link).to_have_attribute("href", target)
    expect(link).to_be_in_viewport(ratio=1)
    fits(page)
    link.click()
    expect(page).to_have_url(origin + target)
    expect(page.locator("form[method=post]")).to_have_attribute("action", target)
    expect(page.get_by_role("button", name="Get reset code")).to_be_visible()
    fits(page)


def change_password(page, origin, email, path, password):
    page.locator("input[name=email]").fill(email)
    submit(page, "Get reset code")
    expect(page).to_have_url(origin + "/account/forgot-password?next=tv")
    expect(page.locator("form[method=post]")).to_have_attribute("action", "/account/reset-password?next=tv")
    expect(page.locator("main")).to_contain_text(path.name)
    check_login_layout(page)
    # Delivery is queued, even on a local reader.
    deadline = time.monotonic() + 21
    while not path.is_file() and time.monotonic() < deadline:
        time.sleep(.1)
    match = re.search(r"^Numa password reset code: ([a-zA-Z0-9]{16})$", path.read_text(encoding="utf-8-sig"), re.M)
    if not match:
        raise AssertionError("The temporary reader's local reset code was missing.")
    code = match.group(1)
    assert code not in page.content() and code not in page.url
    for confirmation in (uuid4().hex, password):
        page.locator("input[name=code]").fill(code)
        page.locator("input[name=password]").fill(password)
        page.locator("input[name=confirmPassword]").fill(confirmation)
        submit(page, "Reset password")
        if confirmation != password:
            expect(page.get_by_role("alert")).to_contain_text("do not match")
    expect(page).to_have_url(origin + "/account/sign-in?next=tv&status=reset")
    expect(page.get_by_role("status")).to_contain_text("Password updated")
    expect(page.locator("form[method=post]")).to_have_attribute("action", "/account/sign-in?next=tv")
    assert not path.exists(), "The used local reset code was retained."


def check_revocation(previous, origin):
    # The original device has both an active session and a remembered profile.
    previous.goto(origin + "/account/delete")
    profiles = previous.locator("main.profile-picker")
    expect(profiles).to_be_visible()
    tile = profiles.locator("button.profile-tile")
    if tile.count():
        tile.click()
    expect(profiles).to_be_visible()
    expect(tile).to_have_count(0)


def delete_fixture(browser, origin, email, passwords):
    # Reauthenticate in an empty context, including if a check failed mid-reset.
    with browser.new_context() as context:
        page = context.new_page()
        for password in passwords:
            page.goto(origin + "/account/sign-in")
            credentials(page, email, password)
            if submit(page, "Sign in") in (302, 303):
                page.goto(origin + "/account/delete")
                page.locator("input[name=confirm]").fill("DELETE")
                page.get_by_label("Password", exact=True).fill(password)
                submit(page, "Delete your account")
                picker(page, 0)
                return
        raise AssertionError(f"Unable to clean up temporary reader {email}")


def run(browser, origin):
    page = browser.new_page(viewport=PHONE)
    page.goto(origin + "/account/sign-in")
    open_recovery(page, origin, "")
    page.set_viewport_size({"width": 1920, "height": 1080})
    page.goto(origin + "/?tv=1")
    picker(page, 0, tv=True).locator(".profile-sign-in").click()
    check_login_layout(page)
    page.get_by_label("Password", exact=True).focus()
    page.keyboard.press("ArrowDown")
    expect(page.get_by_role("button", name="Sign in", exact=True)).to_be_focused()
    open_recovery(page, origin, "?next=tv")
    # Stop before creating an account or requesting a code if the reader uses email.
    expect(page.locator("main")).to_contain_text("on the PC running Numa")

    email = f"reset-{uuid4().hex}@example.test"
    old, new = uuid4().hex, uuid4().hex
    tag = hashlib.sha256(email.encode()).hexdigest()[:12]
    path = Path(__file__).resolve().parents[2] / "local/credentials" / f"numa-reset-{tag}.txt"
    if path.exists() or path.is_symlink():
        raise AssertionError("Expected an unused temporary recovery file.")
    previous = browser.new_page(viewport=LAPTOP)
    previous.goto(origin + "/account/register")
    previous.get_by_label("First and last name").fill("Reset Check")
    credentials(previous, email, old)
    previous.get_by_label("Confirm password").fill(old)
    previous.get_by_label("Country").select_option("FR")
    if submit(previous, "Create your account") not in (302, 303):
        raise AssertionError("Could not register the temporary reader.")
    try:
        previous.goto(origin + "/profiles")
        picker(previous, 1)
        previous.goto(origin + "/account/delete")
        expect(previous.locator("input[name=confirm]")).to_be_visible()
        change_password(page, origin, email, path, new)
        check_revocation(previous, origin)
        for password in (old, new):
            page.get_by_label("Username or email", exact=True).fill(email)
            page.get_by_label("Password", exact=True).fill(password)
            submit(page, "Sign in")
            if password == old:
                expect(page.get_by_role("alert")).to_contain_text("incorrect")
        expect(page.locator(".home-shelf")).to_be_visible(timeout=15000)
    finally:
        try:
            delete_fixture(browser, origin, email, (new, old))
        finally:
            path.unlink(missing_ok=True)


if __name__ == "__main__":
    address = urlsplit(sys.argv[1] if len(sys.argv) == 2 else "")
    if (address.scheme not in ("http", "https") or address.hostname not in ("localhost", "127.0.0.1", "::1")
            or address.username is not None or address.path not in ("", "/") or address.query or address.fragment):
        raise SystemExit("Pass a loopback reader origin with local code delivery and profiles enabled.")
    with sync_playwright() as pw:
        engine = pw.chromium.launch()
        run(engine, f"{address.scheme}://{address.netloc}")
        engine.close()
    print("Password recovery, TV navigation, session and profile revocation, and new sign-in passed.")
