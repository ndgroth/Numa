"""Own only accounts registered by this run on a disposable loopback reader."""
from contextlib import ExitStack
from urllib.parse import urlsplit
from uuid import uuid4


def _form(page, base, path):
    if page.url != base + path or page.locator("form.account-form[method=post]").get_attribute("action") != path:
        raise AssertionError("Unexpected temporary reader form.")


def _secret(field, password):
    try:
        field.fill(password)
    except Exception:
        # A Playwright error can include the value passed to fill().
        raise AssertionError("Unable to fill the temporary password field.") from None


def _submit(page, label, *, registering=False):
    url = page.url
    with page.expect_response(lambda r: r.url == url and r.request.is_navigation_request()
                              and r.request.method == "POST") as response:
        # Arm cleanup on the registration redirect, before loading the shelf.
        page.get_by_role("button", name=label, exact=True).click(no_wait_after=registering)
    if response.value.status not in (302, 303):
        raise AssertionError(f"Temporary reader operation failed: {label}.")


def _delete(browser, base, login, password):
    # The test may have closed its page or switched profiles. Never submit
    # deletion in the test's current session, even after an assertion failure.
    with browser.new_context() as context:
        page = context.new_page()
        path = "/account/sign-in" + ("" if "@" in login else "?next=tv")
        page.goto(base + path)
        _form(page, base, path)
        page.locator("input[name=email]").fill(login)
        _secret(page.locator("input[name=password]"), password)
        _submit(page, "Sign in")
        page.goto(base + "/account/delete")
        _form(page, base, "/account/delete")
        page.locator("input[name=confirm]").fill("DELETE")
        _secret(page.locator("input[name=password]"), password)
        _submit(page, "Delete your account")


class DisposableReaders(ExitStack):
    """Keep generated credentials in memory only, until just before browser close."""

    def register(self, page, base, purpose, *, profile=False, name=None):
        base = base.rstrip("/")
        origin = urlsplit(base)
        if (origin.scheme not in ("http", "https") or origin.hostname not in ("localhost", "127.0.0.1", "::1")
                or origin.username is not None or origin.path or origin.query or origin.fragment):
            raise ValueError("A disposable loopback reader origin is required.")
        if not purpose.isascii() or not purpose.isalpha():
            raise ValueError("A simple test label is required.")
        if profile:
            path = "/account/register?" + urlsplit(page.url).query
            if path not in {f"/account/register?next={target}" for target in ("home", "tv", "library", "uploads")}:
                raise ValueError("Expected the temporary profile picker.")
            login = purpose + uuid4().hex[:12]
        else:
            path = "/account/register"
            page.goto(base + path)
            login = f"{purpose.lower()}-{uuid4().hex}@example.test"
        _form(page, base, path)
        if not profile:
            page.get_by_label("First and last name").fill(name or purpose + " Reader")
        password = uuid4().hex
        page.get_by_label("Username or email" if profile else "Email", exact=True).fill(login)
        _secret(page.get_by_label("Password", exact=True), password)
        _secret(page.get_by_label("Confirm password"), password)
        page.get_by_label("Country").select_option("FR")
        _submit(page, "Create profile" if profile else "Create your account", registering=True)
        self.callback(_delete, page.context.browser, base, login, password)
        return login, password
