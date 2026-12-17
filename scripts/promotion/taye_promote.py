#!/usr/bin/python3
"""Trusted Linux receiver. Install locally as root; never run a downloaded copy."""

from dataclasses import dataclass
import hashlib
import json
import os
from pathlib import Path
import re
import secrets
import shutil
import stat
import subprocess
import sys
import tempfile
import time
from zipfile import BadZipFile, ZipFile

from package_candidate import (DIGEST_PATTERN, MIGRATION_PATTERN, REQUIRED, SHA_PATTERN,
                               allowed_member, sha256_file, verify_web_index, web_namespace)


STORAGE = Path("/var/lib/taye-promotion")
APP = Path("/var/www/taye-secure-r1")
SCHEMA = Path("/etc/taye-promotion/approved-api.json")
UNIT = "taye-secure.service"
HOST = "taye.kind-knowledge.top"
PORT = 40443
MAX_ZIP = 192 * 1024 * 1024
MAX_UNPACKED = 512 * 1024 * 1024
MAX_MEMBERS = 4096
BUF = 1024 * 1024


class DeploymentError(Exception):
    pass


@dataclass(frozen=True)
class Request:
    target: str
    commit: str
    archive_sha: str
    run: int


def parse_request(line):
    if not isinstance(line, str):
        raise DeploymentError("非法发布请求")
    match = re.fullmatch(rf"promote (api|web) ({SHA_PATTERN}) ({DIGEST_PATTERN}) ([1-9][0-9]{{0,11}})", line)
    if not match:
        raise DeploymentError("非法发布请求")
    return Request(*match.groups()[:3], int(match.group(4)))


def object_from_json(body):
    def unique(pairs):
        result = {}
        for key, value in pairs:
            if key in result:
                raise DeploymentError("JSON 含重复字段")
            result[key] = value
        return result
    result = json.loads(body, object_pairs_hook=unique)
    if not isinstance(result, dict):
        raise DeploymentError("JSON 字段类型错误")
    return result


def read_control(path):
    if path.is_symlink() or not path.is_file() or path.stat().st_size > 65536:
        raise DeploymentError("缺少安全的主机控制文件")
    return object_from_json(path.read_bytes())


def sync_directory(path):
    if os.name == "posix":
        fd = os.open(path, os.O_RDONLY | os.O_DIRECTORY)
        try:
            os.fsync(fd)
        finally:
            os.close(fd)


def write_atomic(path, body, mode, owner=None, posix_acl=None):
    if path.is_symlink() or (path.exists() and not path.is_file()):
        raise DeploymentError("目标不是安全普通文件")
    fd, name = tempfile.mkstemp(prefix=".taye-write-", dir=path.parent)
    try:
        with os.fdopen(fd, "wb") as target:
            if os.name == "posix":
                if owner is not None:
                    os.fchown(target.fileno(), *owner)
                os.fchmod(target.fileno(), mode)
                if posix_acl is not None:
                    os.setxattr(target.fileno(), "system.posix_acl_access", posix_acl)
            target.write(body)
            target.flush()
            os.fsync(target.fileno())
        os.replace(name, path)
        sync_directory(path.parent)
    finally:
        if os.path.exists(name):
            os.unlink(name)


def write_json(path, value):
    write_atomic(path, (json.dumps(value, sort_keys=True) + "\n").encode(), 0o600)


def receive_into(stream, output, digest):
    h, size = hashlib.sha256(), 0
    with output.open("xb") as dest:
        while chunk := stream.read(BUF):
            size += len(chunk)
            if size > MAX_ZIP:
                raise DeploymentError("候选压缩包超过限制")
            h.update(chunk)
            dest.write(chunk)
    if size <= 0 or h.hexdigest() != digest:
        raise DeploymentError("候选整体 SHA-256 不符")


def unpack_verified(archive, dest, request):
    with ZipFile(archive) as zf:
        members = zf.infolist()
        names = [i.filename for i in members]
        if (len(names) > MAX_MEMBERS or len({n.casefold() for n in names}) != len(names)
                or sum(i.file_size for i in members) > MAX_UNPACKED):
            raise DeploymentError("候选 ZIP 路径重复或超过限制")
        for member in members:
            kind = stat.S_IFMT(member.external_attr >> 16)
            if member.is_dir() or kind not in (0, stat.S_IFREG):
                raise DeploymentError("候选 ZIP 包含不允许的文件类型")
            if member.filename != "taye-release.json" and not allowed_member(member.filename, request.target):
                raise DeploymentError("候选 ZIP 含不在范围内的路径")
        info = zf.getinfo("taye-release.json")
        if info.file_size > 1024 * 1024:
            raise DeploymentError("候选清单过大")
        manifest = object_from_json(zf.read(info))
        checked = manifest.get("files")
        if (manifest.get("schemaVersion") != 2 or manifest.get("gitCommit") != request.commit
                or manifest.get("components") != [request.target] or not isinstance(checked, dict)
                or set(checked) != set(names) - {"taye-release.json"}
                or not REQUIRED[request.target].issubset(checked)
                or any(not isinstance(x, str) or not re.fullmatch(DIGEST_PATTERN, x) for x in checked.values())):
            raise DeploymentError("候选清单和目标范围不匹配")
        for name, expected in checked.items():
            target = dest / name
            target.parent.mkdir(parents=True, exist_ok=True)
            h = hashlib.sha256()
            with zf.open(name) as s, target.open("xb") as output:
                while chunk := s.read(BUF):
                    h.update(chunk)
                    output.write(chunk)
            if h.hexdigest() != expected:
                raise DeploymentError("候选内部文件 SHA-256 不符")
        if request.target == "web":
            if manifest.get("webNamespace") != web_namespace(request.commit):
                raise DeploymentError("Web 版本化目录不匹配")
            verify_web_index((dest / "web/index.html").read_bytes(), checked, request.commit)
        return manifest


def checked_root(path, mode_private=False):
    if path.resolve() != path or path.is_symlink():
        raise DeploymentError("主机路径不得是链接")
    mode = path.stat()
    if mode.st_uid != 0 or mode.st_mode & (0o077 if mode_private else 0o022):
        raise DeploymentError("主机控制文件需由 root 独占或不可写")


def safe_target(root, name):
    path = root / name
    if path.resolve().is_relative_to(root) and all(not p.is_symlink() for p in (path, *path.parents) if p != root):
        return path
    raise DeploymentError("安装目标不是预期路径")


def file_access(path):
    info = path.stat()
    acl = None
    if hasattr(os, "listxattr") and "system.posix_acl_access" in os.listxattr(path, follow_symlinks=False):
        acl = os.getxattr(path, "system.posix_acl_access", follow_symlinks=False)
    return stat.S_IMODE(info.st_mode), (info.st_uid, info.st_gid), acl


def ensure_api_directory(root, path, owner):
    for directory in reversed([p for p in (path, *path.parents) if p != root and p.is_relative_to(root)]):
        if directory.is_dir() and not directory.is_symlink():
            continue
        if directory.exists() or directory.is_symlink():
            raise DeploymentError("API 目录不是安全真实目录")
        directory.mkdir(mode=0o750)
        if owner is not None and os.name == "posix":
            os.chown(directory, *owner)


class Services:
    RUNTIME_USER = "taye-runtime"

    def __init__(self, state_dir):
        self.state_dir = state_dir
        self.runtime_owner = None

    def verify_layout(self, target):
        def unit_property(prop):
            return subprocess.check_output(["/usr/bin/systemctl", "show", UNIT, "-p", prop, "--value"],
                                           stdin=subprocess.DEVNULL, text=True, timeout=8).strip()
        working = unit_property("WorkingDirectory")
        command = unit_property("ExecStart")
        expected = f"argv[]=/usr/bin/dotnet {APP}/Taye.WebAPI.dll ;"
        if working != str(APP) or expected not in command or unit_property("ActiveState") != "active":
            raise DeploymentError("活动 systemd 服务不是预期的 Taye 安全实例")
        listeners = subprocess.check_output(["/usr/bin/ss", "-H", "-ltn", "sport = :40000"],
                                           stdin=subprocess.DEVNULL, text=True, timeout=8)
        addresses = [line.split()[3] for line in listeners.splitlines() if len(line.split()) >= 5]
        if addresses != ["127.0.0.1:40000"]:
            raise DeploymentError("Taye API 未严格绑定至预期的 IPv4 回环端口")
        if target == "api":
            self.runtime_owner = self.verify_service_identity(unit_property)

    def verify_service_identity(self, unit_property):
        expected = self.RUNTIME_USER
        if unit_property("User") != expected or unit_property("Group") != expected:
            raise DeploymentError("API 自动部署要求已启用 taye-runtime 非 root 服务；未触碰服务")
        import grp
        import pwd
        user, group = pwd.getpwnam(expected), grp.getgrnam(expected)
        pid = unit_property("MainPID")
        if user.pw_uid <= 0 or group.gr_gid <= 0 or not re.fullmatch(r"[1-9][0-9]*", pid):
            raise DeploymentError("API 非 root 进程身份无效")
        proc_status = {}
        for line in (Path("/proc") / pid / "status").read_text().splitlines():
            if ":" in line:
                key, value = line.split(":", 1)
                proc_status[key] = value.split()
        expected_uid, expected_gid = str(user.pw_uid), str(group.gr_gid)
        if (proc_status.get("Uid") != [expected_uid] * 4
                or proc_status.get("Gid") != [expected_gid] * 4
                or proc_status.get("CapEff") != ["0000000000000000"]
                or proc_status.get("NoNewPrivs") != ["1"]
                or any(unit_property(k) != v for k, v in {
                    "ProtectSystem": "strict", "ProtectHome": "yes", "PrivateTmp": "yes",
                    "NoNewPrivileges": "yes", "CapabilityBoundingSet": "", "AmbientCapabilities": "",
                }.items())):
            raise DeploymentError("API 进程身份或既有隔离设置不满足自动部署")
        return 0, group.gr_gid

    def control(self, action):
        if action not in ("stop", "start"):
            raise DeploymentError("未知服务动作")
        subprocess.run(["/usr/bin/systemctl", action, UNIT], stdin=subprocess.DEVNULL,
                       stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL, check=True, timeout=30)

    def stop(self):
        self.control("stop")

    def start(self):
        self.control("start")

    def status(self, route, destination, limit):
        # 仍以真正域名验证证书与 Caddy 路由；独立公网链路另由发布者监控。
        p = subprocess.run(["/usr/bin/curl", "--silent", "--show-error", "--noproxy", "*",
                            "--proto", "=https", "--max-redirs", "0", "--max-time", "6",
                            "--max-filesize", str(limit), "--resolve", f"{HOST}:{PORT}:127.0.0.1",
                            "--output", str(destination), "--write-out", "%{http_code}",
                            f"https://{HOST}:{PORT}{route}"], stdin=subprocess.DEVNULL,
                           capture_output=True, check=True, text=True, timeout=8)
        return p.stdout

    def health(self, index_digest):
        if not Path("/usr/bin/curl").is_file():
            raise DeploymentError("缺少 TLS 验证工具")
        with tempfile.TemporaryDirectory(prefix="probe-", dir=self.state_dir) as tmp:
            p = Path(tmp) / "response"
            for trial in range(8):
                try:
                    code = self.status("/", p, 1024 * 1024)
                    if code != "200" or sha256_file(p) != index_digest:
                        raise DeploymentError("首页版本探针未通过")
                    if self.status("/api/taye-promotion-nonexistent", p, 65536) != "401":
                        raise DeploymentError("API 匿名保护未通过")
                    if self.status("/star-images/taye-promotion-synthetic.jpg", p, 65536) != "401":
                        raise DeploymentError("照片匿名保护未通过")
                    return
                except (subprocess.SubprocessError, OSError, DeploymentError):
                    if trial == 7:
                        raise DeploymentError("HTTPS 版本或家庭鉴权未通过") from None
                    time.sleep(0.5)


class Promotion:
    def __init__(self, app, storage, schema, services):
        self.app, self.storage, self.schema, self.services = app, storage, schema, services
        self.web = app / "wwwroot"
        self.index = self.web / "index.html"
        self.journal = storage / "pending.json"

    def state(self, request):
        state = read_control(self.storage / f"{request.target}.json")
        if (type(state.get("run")) is not int or state["run"] < 0
                or (state["run"] and (not isinstance(state.get("commit"), str)
                                      or not re.fullmatch(SHA_PATTERN, state["commit"])
                                      or not isinstance(state.get("archiveSha"), str)
                                      or not re.fullmatch(DIGEST_PATTERN, state["archiveSha"])))):
            raise DeploymentError("部署状态无效")
        if request.run < state["run"]:
            raise DeploymentError("拒绝可能覆盖较新版本的旧执行")
        same = state.get("commit") == request.commit and state.get("archiveSha") == request.archive_sha
        if (request.run == state["run"] and not same) or (state.get("commit") == request.commit and not same):
            raise DeploymentError("相同执行号/提交出现不同候选")
        return same

    def ensure_schema(self, manifest):
        approved = read_control(self.schema)
        fp = manifest.get("schemaFingerprint")
        ids = manifest.get("migrationIds")
        if (not isinstance(fp, str) or not re.fullmatch(DIGEST_PATTERN, fp)
                or not isinstance(ids, list) or not ids or ids != sorted(set(ids))
                or any(not re.fullmatch(MIGRATION_PATTERN, s) for s in ids)
                or approved.get("schemaFingerprint") != fp or approved.get("migrationIds") != ids
                or approved.get("rollbackCompatibleSchemaFingerprint") != fp):
            raise DeploymentError("API 数据库迁移基线/回退兼容尚未批准；未触碰服务")

    def record(self, request, manifest):
        state = {"run": request.run, "commit": request.commit, "archiveSha": request.archive_sha}
        if request.target == "api":
            state["schemaFingerprint"] = manifest["schemaFingerprint"]
        write_json(self.storage / f"{request.target}.json", state)

    def run(self, request, upload):
        if self.journal.exists() or self.journal.is_symlink():
            raise DeploymentError("有未决切换；人工核对后才能发布")
        same = self.state(request)
        if self.index.is_symlink() or not self.index.is_file():
            raise DeploymentError("生产首页未就绪")
        self.services.verify_layout(request.target)
        before = sha256_file(self.index)
        with tempfile.TemporaryDirectory(prefix="incoming-", dir=self.storage) as d:
            d = Path(d)
            zipfile = d / "candidate.zip"
            receive_into(upload, zipfile, request.archive_sha)
            manifest = unpack_verified(zipfile, d, request)
            if request.target == "api":
                self.ensure_schema(manifest)
            wanted = manifest["files"]["web/index.html"] if request.target == "web" else before
            if same:
                self.services.health(wanted)
                self.record(request, manifest)
                return
            self.services.health(before)
            snapshot = self.storage / f"before-{request.target}-{request.run}-{secrets.token_hex(6)}"
            snapshot.mkdir(mode=0o700)
            write_json(self.journal, {"target": request.target, "run": request.run, "commit": request.commit,
                                       "snapshot": snapshot.name, "priorIndex": before})
            try:
                if request.target == "web":
                    self.promote_web(request, manifest, d / "web", snapshot, before)
                else:
                    self.promote_api(manifest, d / "api", snapshot, before)
                try:
                    self.record(request, manifest)
                except Exception as exc:
                    raise DeploymentError("已切换但无法保存发布状态；暂停后续部署，人工核对") from exc
            except Reverted:
                self.journal.unlink()
                sync_directory(self.storage)
                raise
            self.journal.unlink()
            sync_directory(self.storage)

    def promote_web(self, request, manifest, candidate, snapshot, before):
        root = safe_target(self.web, "_taye_release")
        root.mkdir(mode=0o755, exist_ok=True)
        target = safe_target(root, request.commit)
        if not target.exists():
            temp = Path(tempfile.mkdtemp(prefix=".stage-", dir=root))
            try:
                for file in candidate.rglob("*"):
                    if file.is_file() and file.name != "index.html":
                        dest = temp / file.relative_to(candidate)
                        dest.parent.mkdir(parents=True, exist_ok=True)
                        dest.write_bytes(file.read_bytes())
                        dest.chmod(0o644)
                temp.chmod(0o755)
                temp.rename(target)
                sync_directory(root)
            finally:
                if temp.exists():
                    shutil.rmtree(temp)
        for name, sha in manifest["files"].items():
            if name != "web/index.html":
                location = safe_target(target, name[len("web/"):])
                if not location.is_file() or sha256_file(location) != sha:
                    raise DeploymentError("Web 不变资源目录内容冲突")
        old = self.index.read_bytes()
        prior_access = file_access(self.index)
        shutil.copyfile(self.index, snapshot / "index.html")
        try:
            write_atomic(self.index, (candidate / "index.html").read_bytes(), *prior_access)
            self.services.health(manifest["files"]["web/index.html"])
        except Exception as exc:
            write_atomic(self.index, old, *prior_access)
            self.services.health(before)
            raise Reverted("Web 切换失败，已回到原首页") from exc

    def promote_api(self, manifest, candidate, snapshot, before):
        paths = sorted(name[len("api/"):] for name in manifest["files"])
        absent, prior = [], {}
        for name in paths:
            target = safe_target(self.app, name)
            if target.exists():
                if not target.is_file():
                    raise DeploymentError("API 目标不是普通文件")
                dest = snapshot / name
                dest.parent.mkdir(parents=True, exist_ok=True)
                shutil.copy2(target, dest)
                mode, owner, acl = file_access(target)
                if self.services.runtime_owner is not None and (owner != self.services.runtime_owner or not mode & 0o040):
                    raise DeploymentError("现有 API 文件权限不符合已批准的运行账号")
                prior[name] = {"mode": mode, "owner": list(owner), "acl": None if acl is None else acl.hex()}
            else:
                absent.append(name)
        write_json(snapshot / "taye-before.json", {"absent": absent, "files": paths, "prior": prior})
        self.ensure_schema(manifest)
        try:
            self.services.stop()
            self.ensure_schema(manifest)
            for name in paths:
                target = safe_target(self.app, name)
                ensure_api_directory(self.app, target.parent, self.services.runtime_owner)
                previous = prior.get(name)
                owner = self.services.runtime_owner
                acl = bytes.fromhex(previous["acl"]) if previous and previous["acl"] is not None else None
                write_atomic(target, (candidate / name).read_bytes(), 0o640, owner, acl)
            self.services.start()
            self.services.health(before)
            self.services.verify_layout("api")
        except Exception as exc:
            # 先确认主机仍认可相同数据库结构，才能恢复旧 API 文件并启动。
            self.services.stop()
            self.ensure_schema(manifest)
            for name in paths:
                target = safe_target(self.app, name)
                if name in absent:
                    target.unlink(missing_ok=True)
                else:
                    original = snapshot / name
                    metadata = prior[name]
                    acl = bytes.fromhex(metadata["acl"]) if metadata["acl"] is not None else None
                    write_atomic(target, original.read_bytes(), metadata["mode"], metadata["owner"], acl)
            self.services.start()
            self.services.health(before)
            self.services.verify_layout("api")
            raise Reverted("API 切换失败，已恢复先前兼容的文件") from exc


class Reverted(DeploymentError):
    pass


def reported_status(storage):
    if (storage / "pending.json").exists() or (storage / "pending.json").is_symlink():
        raise DeploymentError("有未决切换；状态必须由受控运维核对")
    lines = []
    for target in ("web", "api"):
        path = storage / f"{target}.json"
        checked_root(path, True)
        state = read_control(path)
        run, commit = state.get("run"), state.get("commit")
        if type(run) is not int or run < 0:
            raise DeploymentError("部署状态无效")
        if run == 0 and commit is None:
            commit = "absent"
        elif not isinstance(commit, str) or not re.fullmatch(SHA_PATTERN, commit):
            raise DeploymentError("部署状态无效")
        lines.append(f"{target}={commit}")
    return "\n".join(lines)


def main():
    import fcntl
    os.umask(0o022)
    if os.getuid() != 0 or len(sys.argv) != 1:
        raise DeploymentError("仅允许受控本机接收器调用")
    for path, private in ((STORAGE, True), (APP, False), (APP / "wwwroot", False)):
        checked_root(path, private)
    line = sys.stdin.buffer.readline(200)
    if not line.endswith(b"\n"):
        raise DeploymentError("发布请求过长或缺失")
    message = line[:-1].decode("ascii")
    request = None if message == "status" else parse_request(message)
    if request is not None:
        checked_root(STORAGE / f"{request.target}.json", True)
        if request.target == "api":
            checked_root(SCHEMA.parent, True)
            checked_root(SCHEMA, True)
    mutex = STORAGE / "promotion.lock"
    fd = os.open(mutex, os.O_CREAT | os.O_RDWR | os.O_NOFOLLOW, 0o600)
    try:
        fcntl.flock(fd, fcntl.LOCK_EX | fcntl.LOCK_NB)
        if request is None:
            print(reported_status(STORAGE))
        else:
            Promotion(APP, STORAGE, SCHEMA, Services(STORAGE)).run(request, sys.stdin.buffer)
            print(f"{request.target} {request.commit} verified")
    finally:
        os.close(fd)


if __name__ == "__main__":
    try:
        main()
    except (DeploymentError, ValueError, OSError, KeyError, TypeError, UnicodeError, BadZipFile, subprocess.SubprocessError) as problem:
        print(str(problem) if isinstance(problem, DeploymentError) else "拒绝发布；由受控运维审查私有阶段状态", file=sys.stderr)
        sys.exit(1)
