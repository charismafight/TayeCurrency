"""只打包候选；无网络、写入生产或签名权限。"""

import argparse
import hashlib
from html.parser import HTMLParser
import json
import re
from pathlib import Path
from zipfile import ZIP_DEFLATED, ZipFile, ZipInfo


FIXED_DATE = (1980, 1, 1, 0, 0, 0)
SHA_PATTERN = r"[0-9a-f]{40}"
DIGEST_PATTERN = r"[0-9a-f]{64}"
MIGRATION_PATTERN = r"\d{14}_[A-Za-z0-9_]+"
RESERVED = {"appsettings.json", "web.config", "star-images", "keys", "secrets",
            "node_modules", ".git", "bin", "obj", "ref"}
EXECUTABLE_SUFFIXES = {".dll", ".so", ".dylib", ".a"}
PRIVATE_SUFFIXES = {".env", ".pfx", ".p12", ".pem", ".key", ".keystore", ".jks",
                    ".pdb", ".db", ".sqlite", ".sqlite3", ".sql", ".dump", ".bak", ".apk",
                    ".aab", ".zip", ".tar", ".gz", ".7z", ".rar"}
RUNTIME_METADATA = {"Taye.WebAPI.deps.json", "Taye.WebAPI.runtimeconfig.json"}
WEB_ASSET_SUFFIXES = {".js", ".css", ".svg", ".png", ".jpg", ".jpeg", ".webp", ".woff",
                      ".woff2", ".ttf", ".ico"}
WEB_ROOT_FILES = {"index.html", "favicon.ico"}
REQUIRED = {
    "api": {"api/Taye.Shared.dll", "api/Taye.WebAPI.dll", "api/Taye.WebAPI.deps.json",
            "api/Taye.WebAPI.runtimeconfig.json"},
    "web": {"web/index.html"},
}


def allowed_member(name, kind):
    parts = name.split("/")
    if len(parts) < 2 or parts[0] != kind or any(not re.fullmatch(r"[A-Za-z0-9][A-Za-z0-9._-]*", p) for p in parts):
        return False
    relative = [p.lower() for p in parts[1:]]
    suffix = Path(parts[-1]).suffix.lower()
    if any(part in RESERVED or part.startswith("appsettings.") for part in relative) or suffix in PRIVATE_SUFFIXES:
        return False
    if kind == "api":
        if len(relative) == 1:
            return parts[-1] in RUNTIME_METADATA or suffix == ".dll"
        if relative[0] == "runtimes":
            return suffix in EXECUTABLE_SUFFIXES
        return len(relative) == 2 and parts[-1].endswith(".resources.dll")
    return (len(relative) == 1 and relative[0] in WEB_ROOT_FILES
            or len(relative) == 2 and relative[0] == "assets" and suffix in WEB_ASSET_SUFFIXES
            or len(relative) == 2 and relative[0] == "avatar" and bool(
                re.fullmatch(r"taye(?:_[1-9])?\.(?:svg|jpg|jpeg|png|webp)", relative[1])))


class IndexReferences(HTMLParser):
    def __init__(self):
        super().__init__()
        self.locations = []

    def handle_starttag(self, tag, attrs):
        if tag in ("script", "link", "img", "source", "base"):
            self.locations.extend(value for attr, value in attrs if attr in ("src", "href") and value)


def web_namespace(commit):
    return f"/_taye_release/{commit}/"


def verify_web_index(body, names, commit):
    parser = IndexReferences()
    parser.feed(body.decode("utf-8"))
    prefix = web_namespace(commit)
    if not any(loc.startswith(prefix + "assets/") and loc.endswith(".js") for loc in parser.locations):
        raise ValueError("Web 首页没有该提交的不变版本化脚本")
    if any(not loc.startswith(prefix) or "web/" + loc[len(prefix):] not in names for loc in parser.locations):
        raise ValueError("Web 首页存在归档外或非该版本的资源引用")


def release_files(root: Path, kind: str):
    if root.is_symlink() or not root.is_dir():
        raise ValueError(f"{kind} 输入必须是真实目录")
    for path in sorted(root.rglob("*"), key=lambda p: p.relative_to(root).as_posix()):
        rel = path.relative_to(root)
        if kind == "api" and rel.parts[0].lower() == "wwwroot":
            continue  # 不打包应用当前静态根或持久照片。
        if path.is_symlink():
            raise ValueError(f"{kind} 产物不允许符号链接：{rel}")
        if kind == "web" and rel.parts[0].lower() == "star-images":
            raise ValueError("Web 产物包含非公开持久化目录")
        if not path.is_file():
            continue
        name = f"{kind}/{rel.as_posix()}"
        if not allowed_member(name, kind):
            if kind == "web":
                raise ValueError(f"Web 产物不在公开资源允许清单：{rel}")
            continue
        yield name, path


def schema_contract(root):
    if root is None or root.is_symlink() or not root.is_dir():
        raise ValueError("API 需要 EF Migrations 源目录")
    migrations, digest = [], hashlib.sha256()
    for path in sorted(root.glob("*.cs"), key=lambda x: x.name):
        if path.is_symlink() or not path.is_file():
            raise ValueError("无效 EF Migration 文件")
        name = path.stem
        if re.fullmatch(MIGRATION_PATTERN, name):
            migrations.append(name)
        # 内容和文件名双重绑定，不因 Git checkout 的换行模式而变。
        sha = hashlib.sha256(path.read_text(encoding="utf-8-sig").encode("utf-8")).hexdigest()
        digest.update(f"{path.name}\t{sha}\n".encode("utf-8"))
    if not migrations:
        raise ValueError("未找到任何 EF Migration")
    return digest.hexdigest(), migrations


def write_entry(zf: ZipFile, name: str, data: bytes):
    entry = ZipInfo(name, date_time=FIXED_DATE)
    entry.compress_type = ZIP_DEFLATED
    entry.create_system = 3
    entry.external_attr = 0o100644 << 16
    zf.writestr(entry, data)


def sha256_file(path: Path):
    digest = hashlib.sha256()
    with path.open("rb") as stream:
        for chunk in iter(lambda: stream.read(1024 * 1024), b""):
            digest.update(chunk)
    return digest.hexdigest()


def package(api, web, output, commit, target="both", schema_root=None):
    if not re.fullmatch(SHA_PATTERN, commit):
        raise ValueError("需要 40 位 Git commit SHA")
    targets = ["api", "web"] if target == "both" else [target]
    if target not in ("both", "api", "web"):
        raise ValueError("无效打包范围")
    roots = {"api": api, "web": web}
    if any((roots[key] is None) != (key not in targets) for key in roots):
        raise ValueError("只提供打包范围对应的输出目录")
    if target == "both" and api.resolve() == web.resolve():
        raise ValueError("API 和 Web 必须分别构建")
    if any(roots[key].resolve() in output.resolve().parents for key in targets):
        raise ValueError("输出不得位于输入目录内")
    checksum = output.with_name(output.name + ".sha256")
    if output.exists() or checksum.exists() or output.is_symlink() or checksum.is_symlink():
        raise FileExistsError("不覆盖已有候选文件")
    file_list = [(name, path) for key in targets for name, path in release_files(roots[key], key)]
    names = {name for name, _ in file_list}
    if len({name.casefold() for name, _ in file_list}) != len(file_list):
        raise ValueError("归档存在跨平台大小写路径冲突")
    if any(not REQUIRED[key].issubset(names) for key in targets):
        raise ValueError("API 发布输出或 Web 构建不完整")
    manifest = {"schemaVersion": 2, "gitCommit": commit, "components": targets, "files": {}}
    if "api" in targets:
        manifest["schemaFingerprint"], manifest["migrationIds"] = schema_contract(schema_root)
    if "web" in targets:
        verify_web_index((web / "index.html").read_bytes(), names, commit)
        manifest["webNamespace"] = web_namespace(commit)
    output.parent.mkdir(parents=True, exist_ok=True)
    wrote_zip = wrote_sum = False
    try:
        with ZipFile(output, "x", compression=ZIP_DEFLATED) as zf:
            wrote_zip = True
            for name, path in file_list:
                body = path.read_bytes()
                manifest["files"][name] = hashlib.sha256(body).hexdigest()
                write_entry(zf, name, body)
            body = (json.dumps(manifest, ensure_ascii=False, sort_keys=True, indent=2) + "\n").encode("utf-8")
            write_entry(zf, "taye-release.json", body)
        digest = sha256_file(output)
        with checksum.open("x", encoding="ascii", newline="\n") as stream:
            wrote_sum = True
            stream.write(f"{digest}  {output.name}\n")
        return digest
    except Exception:
        if wrote_sum:
            checksum.unlink()
        if wrote_zip:
            output.unlink()
        raise


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--target", choices=("web", "api", "both"), default="both")
    parser.add_argument("--api", type=Path)
    parser.add_argument("--web", type=Path)
    parser.add_argument("--schema-root", type=Path)
    parser.add_argument("--output", required=True, type=Path)
    parser.add_argument("--commit", required=True)
    args = parser.parse_args()
    print(package(args.api, args.web, args.output, args.commit, args.target, args.schema_root))


if __name__ == "__main__":
    main()
