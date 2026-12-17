from hashlib import sha256
import json
from pathlib import Path
from tempfile import TemporaryDirectory
import unittest
from zipfile import ZipFile

from package_candidate import package
from prepare_apk import HTTPS_ROOT, SIGNER, current_code, verified_identity


class PackageCandidateTests(unittest.TestCase):
    def setUp(self):
        temporary = TemporaryDirectory()
        self.addCleanup(temporary.cleanup)
        self.root = Path(temporary.name)
        self.api = self.root / "api"
        self.web = self.root / "web"
        self.api.mkdir()
        self.web.mkdir()
        for name in ("Taye.WebAPI.dll", "Taye.Shared.dll", "Taye.WebAPI.deps.json", "Taye.WebAPI.runtimeconfig.json"):
            (self.api / name).write_bytes(b"synthetic")
        (self.web / "assets").mkdir()
        (self.web / "assets/index.js").write_bytes(b"synthetic web asset")
        (self.web / "index.html").write_text(f'<script src="/_taye_release/{"a" * 40}/assets/index.js"></script>', encoding="utf-8")
        self.schema = self.root / "schema"
        self.schema.mkdir()
        (self.schema / "20261217111111_Test.cs").write_text("synthetic migration")

    def test_opaque_builds_same_inputs_same_zip_without_private_files(self):
        for name in ("appsettings.json", "appsettings.Production.json", "db.sqlite", "debug.pdb", "secret.pfx"):
            (self.api / name).write_bytes(b"not public")
        (self.api / "wwwroot" / "star-images").mkdir(parents=True)
        (self.api / "wwwroot" / "star-images" / "not-public.jpg").write_bytes(b"not public")
        out, another = self.root / "one.zip", self.root / "two.zip"
        first = package(self.api, self.web, out, "a" * 40, schema_root=self.schema)
        self.assertEqual(first, package(self.api, self.web, another, "a" * 40, schema_root=self.schema))
        self.assertEqual(first, sha256(out.read_bytes()).hexdigest())
        self.assertEqual((self.root / "one.zip.sha256").read_text().strip(), f"{first}  one.zip")
        with ZipFile(out) as zf:
            manifest = json.loads(zf.read("taye-release.json"))
            self.assertEqual(manifest["gitCommit"], "a" * 40)
            self.assertEqual(len(manifest["files"]), 6)
            for name, expected in manifest["files"].items():
                self.assertEqual(sha256(zf.read(name)).hexdigest(), expected)
            self.assertEqual(set(zf.namelist()), {*manifest["files"], "taye-release.json"})

    def test_fails_if_web_accidentally_copies_photo_dir(self):
        (self.web / "star-images").mkdir()
        (self.web / "star-images" / "synthetic.jpg").write_bytes(b"not public")
        out = self.root / "out.zip"
        with self.assertRaisesRegex(ValueError, "非公开"):
            package(self.api, self.web, out, "a" * 40, schema_root=self.schema)
        self.assertFalse(out.exists())

    def test_rejects_nested_apk_and_database_backup_in_web(self):
        for name in ("unexpected.apk", "backup.dump"):
            extra = self.web / name
            extra.write_bytes(b"never a Web asset")
            with self.assertRaisesRegex(ValueError, "允许清单"):
                package(self.api, self.web, self.root / "out.zip", "a" * 40, schema_root=self.schema)
            extra.unlink()

    def test_refuses_overwrite_or_wrong_commit(self):
        target = self.root / "out.zip"
        with self.assertRaises(ValueError):
            package(self.api, self.web, target, "untracked-branch")
        target.write_bytes(b"keep me")
        with self.assertRaises(FileExistsError):
            package(self.api, self.web, target, "a" * 40)
        self.assertEqual(target.read_bytes(), b"keep me")


class ApkCandidateTests(unittest.TestCase):
    def test_verified_known_identity(self):
        output = f"Signer #1 certificate SHA-256 digest: {SIGNER}\n"
        badge = "package: name='fun.taye.web' versionCode='4' versionName='1.2'\n"
        self.assertEqual(verified_identity(output, badge), (4, "1.2"))
        self.assertEqual(verified_identity(output.replace("Signer #1", "V2 Signer:"), badge), (4, "1.2"))
        with self.assertRaisesRegex(ValueError, "唯一签名"):
            verified_identity(output + f"Signer #2 certificate SHA-256 digest: {'b' * 64}\n", badge)
        with self.assertRaisesRegex(ValueError, "版本名称"):
            verified_identity(output, badge.replace("1.2", "🪐" * 41))
        with self.assertRaisesRegex(ValueError, "包名"):
            verified_identity(output, badge.replace("fun.taye.web", "bad.test"))

    def test_current_manifest_requires_canonical_https(self):
        item = {"versionCode": 3, "sha256": "a" * 64, "url": f"{HTTPS_ROOT}/taye-3.apk"}
        self.assertEqual(current_code(item), 3)
        for url in (item["url"].replace("https:", "http:"), item["url"] + "?q=1",
                    item["url"].replace("taye-3.apk", "taye-4.apk")):
            with self.subTest(url=url), self.assertRaises(ValueError):
                current_code({**item, "url": url})


if __name__ == "__main__":
    unittest.main()
