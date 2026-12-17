"""校验已签名的 APK 并生成候选清单；不签名、不联网、不发布。"""

import argparse
import json
from pathlib import Path
import re
import shutil
import subprocess

from package_candidate import sha256_file


PACKAGE = "fun.taye.web"
HTTPS_ROOT = "https://taye.kind-knowledge.top:40443/updates"
SIGNER = "dc3a0beaf529b795fec5ae1c5331f7509cc81fbab05eb0422a7ab8161487d2ea"
MAX_APK = 128 * 1024 * 1024
MAX_VERSION = 2_100_000_000


def version_ok(value):
    return type(value) is int and 0 < value <= MAX_VERSION


def current_code(manifest):
    code = manifest["versionCode"]
    digest = manifest["sha256"]
    if not version_ok(code) or manifest["url"] != f"{HTTPS_ROOT}/taye-{code}.apk":
        raise ValueError("当前清单不是本项目的正式 HTTPS 更新清单")
    if not isinstance(digest, str) or not re.fullmatch(r"[0-9a-fA-F]{64}", digest):
        raise ValueError("当前清单没有有效 SHA-256")
    return code


def verified_identity(certificate_output, badging_output):
    signs = re.findall(r"^(?:Signer #\d+|V[1-4](?:\.\d+)? Signer(?: #\d+)?:) certificate SHA-256 digest:\s*([0-9a-fA-F]{64})\s*$",
                       certificate_output, re.MULTILINE)
    if [value.lower() for value in signs] != [SIGNER]:
        raise ValueError("APK 并非当前已安装版本使用的唯一签名")
    match = re.search(
        r"^package: name='([^']+)' versionCode='(\d+)' versionName='([^']+)'",
        badging_output, re.MULTILINE,
    )
    if match is None or match.group(1) != PACKAGE:
        raise ValueError("APK 包名不匹配")
    code = int(match.group(2))
    if not version_ok(code):
        raise ValueError("APK 版本码超出范围")
    label = match.group(3).strip()
    if not label or len(label.encode("utf-16-le")) // 2 > 80:
        raise ValueError("APK 版本名称不得为空或超过 80 个 UTF-16 字符")
    return code, label


def checked_output(tool, *arguments):
    tool = tool.resolve(strict=True)
    result = subprocess.run([str(tool), *map(str, arguments)], check=True, capture_output=True,
                            text=True, encoding="utf-8", errors="replace", timeout=90)
    return result.stdout


def prepare(apk, current, output, apksigner, aapt, notes, expected_sha256):
    previous = current_code(json.loads(current.read_text(encoding="utf-8-sig")))
    if not (0 < len(notes.encode("utf-16-le")) // 2 <= 500):
        raise ValueError("提供 1–500 字的更新说明")
    if apk.is_symlink() or not apk.is_file() or not (0 < apk.stat().st_size <= MAX_APK):
        raise ValueError("仅接收 ≤128 MiB 的普通 APK 文件")
    if not re.fullmatch(r"[0-9a-fA-F]{64}", expected_sha256):
        raise ValueError("请提供已批准的正式构建 SHA-256")
    # 创建一个全新的候选目录，验证副本而非可改动的来源。
    output.mkdir(parents=True, exist_ok=False)
    draft = output / "verified.candidate.apk"
    manifest_path = output / "latest.json"
    target = None
    try:
        shutil.copyfile(apk, draft)
        if not (0 < draft.stat().st_size <= MAX_APK):
            raise ValueError("候选文件大小越界")
        digest = sha256_file(draft)
        if digest != expected_sha256.lower():
            raise ValueError("APK 与正式构建记录 SHA-256 不符")
        signer_output = checked_output(apksigner, "verify", "--print-certs", draft)
        badging_output = checked_output(aapt, "dump", "badging", draft)
        code, label = verified_identity(signer_output, badging_output)
        if code <= previous:
            raise ValueError("新版本码必须严格大于当前公开版本")
        filename = f"taye-{code}.apk"
        target = output / filename
        draft.rename(target)
        manifest = {
            "versionCode": code, "versionName": label, "notes": notes,
            "url": f"{HTTPS_ROOT}/{filename}", "sha256": digest,
            "sizeBytes": target.stat().st_size,
        }
        with manifest_path.open("x", encoding="utf-8", newline="\n") as stream:
            json.dump(manifest, stream, ensure_ascii=False, indent=2)
            stream.write("\n")
        return manifest
    except Exception:
        for path in (draft, manifest_path, target):
            if path is not None and path.is_file():
                path.unlink()
        output.rmdir()
        raise


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    for argument in ("apk", "current", "output", "apksigner", "aapt"):
        parser.add_argument(f"--{argument}", required=True, type=Path)
    parser.add_argument("--notes", required=True)
    parser.add_argument("--expected-sha256", required=True)
    opts = parser.parse_args()
    candidate = prepare(opts.apk, opts.current, opts.output, opts.apksigner, opts.aapt, opts.notes, opts.expected_sha256)
    print(f"已校验候选 APK：{candidate['versionName']} / {candidate['versionCode']}，"
          f"SHA-256 {candidate['sha256']}；未发布。")


if __name__ == "__main__":
    main()
