"""Offline tests. No Playwright, application, account or network is required."""
from collections import defaultdict
from unittest import TestCase, main
from unittest.mock import MagicMock

from disposable_readers import DisposableReaders


ORIGIN = "http://127.0.0.1:5088"


def page_fixture(browser, *, status=302):
    page = MagicMock()
    page.context.browser = browser
    page.goto.side_effect = lambda url: setattr(page, "url", url)
    fields = defaultdict(MagicMock)
    fields["form.account-form[method=post]"].get_attribute.side_effect = lambda _: page.url.removeprefix(ORIGIN)
    page.locator.side_effect = fields.__getitem__
    page.expect_response.return_value.__enter__.return_value.value.status = status
    return page


class DisposableReaderChecks(TestCase):
    def test_failure_after_registration_cleans_generated_reader_in_fresh_context(self):
        browser = MagicMock()
        original, cleanup = page_fixture(browser), page_fixture(browser)
        browser.new_context.return_value.__enter__.return_value.new_page.return_value = cleanup
        with self.assertRaisesRegex(RuntimeError, "shelf"):
            with DisposableReaders() as readers:
                login, password = readers.register(original, ORIGIN, "Diagnostics")
                raise RuntimeError("shelf")
        self.assertRegex(login, r"^diagnostics-[a-f0-9]{32}@example\.test$")
        self.assertEqual(original.goto.call_count, 1)
        browser.new_context.assert_called_once_with()
        self.assertEqual([call.args[0] for call in cleanup.goto.call_args_list],
                         [ORIGIN + "/account/sign-in", ORIGIN + "/account/delete"])
        self.assertTrue(cleanup.locator("input[name=email]").fill.call_args.args == (login,))
        self.assertTrue([call.args[0] for call in cleanup.locator("input[name=password]").fill.call_args_list]
                        == [password, password])
        cleanup.locator("input[name=confirm]").fill.assert_called_once_with("DELETE")

    def test_no_registration_or_rejected_registration_never_schedules_deletion(self):
        browser = MagicMock()
        with DisposableReaders():
            pass
        for status in (200, 400, 429):
            with self.assertRaises(AssertionError), DisposableReaders() as readers:
                readers.register(page_fixture(browser, status=status), ORIGIN, "Bookshelf")
        browser.new_context.assert_not_called()

    def test_failed_authentication_never_reaches_delete(self):
        browser = MagicMock()
        original, cleanup = page_fixture(browser), page_fixture(browser, status=200)
        browser.new_context.return_value.__enter__.return_value.new_page.return_value = cleanup
        original.url = ORIGIN + "/account/register?next=tv"
        with self.assertRaisesRegex(AssertionError, "Sign in"), DisposableReaders() as readers:
            login, _ = readers.register(original, ORIGIN, "River", profile=True)
        self.assertRegex(login, r"^River[a-f0-9]{12}$")
        cleanup.goto.assert_called_once_with(ORIGIN + "/account/sign-in?next=tv")
        cleanup.locator("input[name=confirm]").fill.assert_not_called()

    def test_one_failed_cleanup_still_attempts_the_other_fresh_account(self):
        browser = MagicMock()
        failed, successful = page_fixture(browser), page_fixture(browser)
        contexts = [MagicMock(), MagicMock()]
        browser.new_context.side_effect = contexts
        contexts[0].__enter__.return_value.new_page.return_value = failed
        contexts[1].__enter__.return_value.new_page.return_value = successful
        failed.locator("input[name=password]").fill.side_effect = RuntimeError("sensitive fixture")
        with self.assertRaises(AssertionError) as fault, DisposableReaders() as readers:
            first, _ = readers.register(page_fixture(browser), ORIGIN, "Shared")
            second, _ = readers.register(page_fixture(browser), ORIGIN, "Shared")
        self.assertNotIn("sensitive fixture", str(fault.exception))
        self.assertNotEqual(first, second)
        self.assertTrue(failed.locator("input[name=email]").fill.call_args.args == (second,))
        self.assertTrue(successful.locator("input[name=email]").fill.call_args.args == (first,))
        failed.locator("input[name=confirm]").fill.assert_not_called()
        successful.locator("input[name=confirm]").fill.assert_called_once_with("DELETE")

    def test_nonlocal_target_or_existing_identity_is_rejected(self):
        browser = MagicMock()
        page = page_fixture(browser)
        for base, label in [("https://example.test", "Test"), (ORIGIN, "someone@example.test"),
                            ("http://impostor@localhost", "Test")]:
            with self.assertRaises(ValueError), DisposableReaders() as readers:
                readers.register(page, base, label)
        page.goto.assert_not_called()
        browser.new_context.assert_not_called()


if __name__ == "__main__":
    main()
