import pathlib
import subprocess
import tempfile
import unittest

from classify_release import build_checks, changes, live_changes, targets


class TargetsTest(unittest.TestCase):
    def setUp(self):
        directory = tempfile.TemporaryDirectory()
        self.addCleanup(directory.cleanup)
        self.repo = pathlib.Path(directory.name)
        self.git("init", "-q")
        self.git("config", "user.email", "fixture@example.invalid")
        self.git("config", "user.name", "CI fixture")
        self.git("config", "commit.gpgSign", "false")
        self.base = self.commit({"README.md": "start", "taye-web/src/old.ts": "fixture"})

    def git(self, *args):
        return subprocess.check_output(["git", "-C", str(self.repo), *args], text=True).strip()

    def commit(self, files):
        for name, content in files.items():
            path = self.repo / name
            if content is None:
                path.unlink()
            else:
                path.parent.mkdir(parents=True, exist_ok=True)
                path.write_text(content, encoding="utf-8")
        self.git("add", "-A")
        self.git("commit", "-qm", "fixture")
        return self.git("rev-parse", "HEAD")

    def test_web_only(self):
        sha = self.commit({"taye-web/src/App.vue": "template"})
        self.assertEqual(changes(self.repo, self.base, sha), (True, False))

    def test_api_and_shared_only(self):
        sha = self.commit({"Taye.Shared/Contract.cs": "shared", "global.json": "{}"})
        self.assertEqual(changes(self.repo, self.base, sha), (False, True))

    def test_cumulative_changes_cover_a_skipped_push(self):
        intermediate = self.commit({"taye-web/src/App.vue": "template"})
        sha = self.commit({"Taye.WebAPI/Feature.cs": "backend"})
        self.assertEqual(changes(self.repo, intermediate, sha), (False, True))
        self.assertEqual(changes(self.repo, self.base, sha), (True, True))

    def test_apk_and_docs_and_tests_only(self):
        sha = self.commit({
            "taye-web/android/app/build.gradle": "apk",
            "taye-web/capacitor.config.ts": "config",
            "taye-web/README.md": "docs",
            "docs/guide.md": "more docs",
            "Taye.WebAPI.Tests/Example.cs": "test",
            "taye-web/tests/browser/records.test.mjs": "fixture",
        })
        self.assertEqual(changes(self.repo, self.base, sha), (False, False))

    def test_web_deletion(self):
        sha = self.commit({"taye-web/src/old.ts": None})
        self.assertEqual(changes(self.repo, self.base, sha), (True, False))

    def test_move_from_web_to_api_counts_both(self):
        sha = self.commit({"taye-web/src/old.ts": None, "Taye.WebAPI/old.ts": "fixture"})
        self.assertEqual(changes(self.repo, self.base, sha), (True, True))

    def test_absent_or_non_ancestor_baseline_refused(self):
        other = self.commit({"README.md": "alternate"})
        self.git("checkout", "-q", "--detach", self.base)
        head = self.commit({"README.md": "different history"})
        for baseline in ("0" * 40, "HEAD", other):
            with self.subTest(baseline=baseline), self.assertRaises(ValueError):
                changes(self.repo, baseline, head)

    def test_only_related_checks_on_tests_and_apk_changes(self):
        self.assertEqual(build_checks(["Taye.WebAPI.Tests/Only.cs"], False, False), {
            "check_web": False, "check_api": True, "check_android": False,
        })
        self.assertEqual(build_checks(["taye-web/android/app/build.gradle"], False, False), {
            "check_web": False, "check_api": False, "check_android": True,
        })

    def test_live_baselines_reconcile_partial_deploy_then_revert(self):
        first = self.commit({"taye-web/src/old.ts": "changed", "Taye.WebAPI/Feature.cs": "api"})
        head = self.commit({"taye-web/src/old.ts": "fixture"})
        web, api, _ = live_changes(self.repo, head, f"web={first}\napi={self.base}\n")
        self.assertEqual((web, api), (True, True))
        self.assertEqual(changes(self.repo, self.base, head), (False, True))

    def test_live_baseline_refuses_missing_malformed_and_duplicates(self):
        for status in ("", f"web=absent\napi={self.base}\n", f"web={self.base}\nweb={self.base}\n"):
            with self.subTest(status=status), self.assertRaises(ValueError):
                live_changes(self.repo, self.base, status)

    def test_web_assets_not_treated_as_docs(self):
        self.assertEqual(targets(["taye-web/public/credits.md"]), (True, False))


if __name__ == "__main__":
    unittest.main()
