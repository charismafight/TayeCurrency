import io
import json
import os
from pathlib import Path
from tempfile import TemporaryDirectory
import unittest
from zipfile import ZipFile

from package_candidate import package, schema_contract, sha256_file
from taye_promote import DeploymentError, Promotion, Request, Reverted, Services, parse_request, read_control


class FakeService:
    def __init__(self, index):
        self.index, self.calls, self.fail_check = index, [], None
        self.runtime_owner = None

    def verify_layout(self, target):
        pass

    def health(self, expected):
        self.calls.append("health")
        if sha256_file(self.index) != expected:
            raise RuntimeError("wrong served index")
        if self.fail_check and self.fail_check():
            self.fail_check = None
            raise RuntimeError("synthetic health fault")

    def stop(self):
        self.calls.append("stop")

    def start(self):
        self.calls.append("start")


class PromoteTests(unittest.TestCase):
    def setUp(self):
        temporary = TemporaryDirectory()
        self.addCleanup(temporary.cleanup)
        self.root = Path(temporary.name)
        self.app = self.root / "app"
        self.web = self.app / "wwwroot"
        self.state = self.root / "state"
        self.state.mkdir()
        self.web.mkdir(parents=True)
        self.index = self.web / "index.html"
        self.index.write_bytes(b"old homepage")
        self.photos = self.web / "star-images"
        self.photos.mkdir()
        (self.photos / "fake.jpg").write_bytes(b"old protected photo")
        self.config = self.app / "appsettings.Production.json"
        self.config.write_bytes(b"private config unchanged")
        self.schema = self.root / "approved.json"
        self.sources = self.root / "migrations"
        self.sources.mkdir()
        (self.sources / "20261217111111_Test.cs").write_text("synthetic schema")
        for name in ("api", "web"):
            (self.state / f"{name}.json").write_text('{"run":0,"commit":null}', encoding="utf-8")
        self.service = FakeService(self.index)
        self.promote = Promotion(self.app, self.state, self.schema, self.service)

    def candidate(self, kind, commit, number):
        source = self.root / f"{kind}-{number}"
        source.mkdir()
        if kind == "web":
            (source / "assets").mkdir()
            (source / "assets/main.js").write_text(f"public resource for {commit}")
            (source / "index.html").write_text(f'<script src="/_taye_release/{commit}/assets/main.js"></script>')
        else:
            for name in ("Taye.WebAPI.dll", "Taye.Shared.dll", "Taye.WebAPI.deps.json", "Taye.WebAPI.runtimeconfig.json"):
                (source / name).write_text(f"synthetic runtime {name}")
            for name in ("Taye.WebAPI.dll", "Taye.Shared.dll", "Taye.WebAPI.deps.json"):
                (self.app / name).write_text("old runtime")
        release = self.root / f"{kind}-{number}.zip"
        digest = package(source if kind == "api" else None, source if kind == "web" else None,
                         release, commit, kind, self.sources if kind == "api" else None)
        return Request(kind, commit, digest, number), release.read_bytes()

    def approved(self, rollback=True):
        fingerprint, migrations = schema_contract(self.sources)
        self.schema.write_text(json.dumps({"schemaFingerprint": fingerprint, "migrationIds": migrations,
                                           "rollbackCompatibleSchemaFingerprint": fingerprint if rollback else ""}))

    def test_web_only_versioned_atomic_and_independent(self):
        request, payload = self.candidate("web", "a" * 40, 4)
        self.promote.run(request, io.BytesIO(payload))
        self.assertNotIn("stop", self.service.calls)
        self.assertIn(request.commit.encode(), self.index.read_bytes())
        self.assertTrue((self.web / "_taye_release" / request.commit / "assets/main.js").is_file())
        self.assertFalse((self.state / "pending.json").exists())
        self.assertEqual(read_control(self.state / "web.json")["run"], 4)
        self.assertEqual(read_control(self.state / "api.json")["run"], 0)
        self.assertEqual((self.photos / "fake.jpg").read_bytes(), b"old protected photo")
        self.promote.run(request, io.BytesIO(payload))
        old, old_payload = self.candidate("web", "b" * 40, 3)
        with self.assertRaisesRegex(DeploymentError, "旧执行"):
            self.promote.run(old, io.BytesIO(old_payload))
        self.assertIn(request.commit.encode(), self.index.read_bytes())

    def test_web_failed_probe_rolls_back_index_keeps_prior_assets(self):
        good, payload = self.candidate("web", "a" * 40, 1)
        self.promote.run(good, io.BytesIO(payload))
        request, payload = self.candidate("web", "b" * 40, 2)
        self.service.fail_check = lambda: request.commit.encode() in self.index.read_bytes()
        with self.assertRaises(Reverted):
            self.promote.run(request, io.BytesIO(payload))
        self.assertIn(good.commit.encode(), self.index.read_bytes())
        self.assertTrue((self.web / "_taye_release" / good.commit / "assets/main.js").is_file())
        self.assertFalse((self.state / "pending.json").exists())
        self.assertEqual(read_control(self.state / "web.json")["commit"], good.commit)

    def test_api_missing_or_pending_schema_does_not_stop(self):
        request, payload = self.candidate("api", "a" * 40, 1)
        with self.assertRaises(DeploymentError):
            self.promote.run(request, io.BytesIO(payload))
        self.approved(rollback=False)
        with self.assertRaisesRegex(DeploymentError, "尚未批准"):
            self.promote.run(request, io.BytesIO(payload))
        self.assertEqual(self.service.calls, [])
        self.assertEqual((self.app / "Taye.WebAPI.dll").read_text(), "old runtime")

    def test_api_only_restart_and_health_rollback(self):
        self.approved()
        request, payload = self.candidate("api", "b" * 40, 2)
        self.service.fail_check = lambda: "synthetic" in (self.app / "Taye.WebAPI.dll").read_text()
        with self.assertRaises(Reverted):
            self.promote.run(request, io.BytesIO(payload))
        self.assertEqual((self.app / "Taye.WebAPI.dll").read_text(), "old runtime")
        self.assertFalse((self.app / "Taye.WebAPI.runtimeconfig.json").exists())
        self.assertFalse((self.state / "pending.json").exists())
        self.service.calls.clear()
        self.promote.run(request, io.BytesIO(payload))
        self.assertEqual(self.service.calls.count("stop"), 1)
        self.assertEqual(self.service.calls.count("start"), 1)
        self.assertEqual(self.index.read_bytes(), b"old homepage")
        self.assertEqual((self.photos / "fake.jpg").read_bytes(), b"old protected photo")
        self.assertEqual(self.config.read_bytes(), b"private config unchanged")
        self.assertEqual(read_control(self.state / "api.json")["gitCommit"] if "gitCommit" in read_control(self.state / "api.json")
                         else read_control(self.state / "api.json")["commit"], request.commit)

    def test_invalid_path_digest_pending_before_any_mutation(self):
        bad_zip = self.root / "evil.zip"
        with ZipFile(bad_zip, "w") as zf:
            zf.writestr("../star-images/fake.jpg", b"evil")
        request = Request("web", "a" * 40, sha256_file(bad_zip), 1)
        with self.assertRaises(DeploymentError):
            self.promote.run(request, io.BytesIO(bad_zip.read_bytes()))
        valid, payload = self.candidate("web", "b" * 40, 2)
        with self.assertRaisesRegex(DeploymentError, "SHA-256"):
            self.promote.run(valid, io.BytesIO(payload + b"tamper"))
        (self.state / "pending.json").write_text("{}")
        with self.assertRaisesRegex(DeploymentError, "未决"):
            self.promote.run(valid, io.BytesIO(payload))
        self.assertEqual(self.service.calls, [])
        self.assertEqual((self.photos / "fake.jpg").read_bytes(), b"old protected photo")

    def test_root_service_is_never_eligible_for_api_promotion(self):
        instance = Services(self.state)
        with self.assertRaisesRegex(DeploymentError, "非 root 服务"):
            instance.verify_service_identity(lambda key: "root")

    def test_forced_request_is_shape_checked(self):
        a, h = "a" * 40, "b" * 64
        self.assertEqual(parse_request(f"promote web {a} {h} 19"), Request("web", a, h, 19))
        for item in ("bash", f"promote web {a} {h} 0", f"promote web {a} {h} 1;id", f"promote both {a} {h} 1"):
            with self.subTest(item=item), self.assertRaises(DeploymentError):
                parse_request(item)


if __name__ == "__main__":
    unittest.main()
