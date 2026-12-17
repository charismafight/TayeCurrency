"""Select live Web/API changes from a verified deployed baseline."""
import argparse
import os
from pathlib import Path
import re
import subprocess


def git(repo, *args):
    return subprocess.check_output(["git", "-C", os.fspath(repo), *args])


def targets(paths):
    web = api = False
    for path in paths:
        path = path.casefold()
        if path in {
            "global.json", "directory.build.props", "directory.build.targets",
            "directory.packages.props", "nuget.config",
        }:
            api = True
        elif path.startswith(("taye.webapi/", "taye.shared/")):
            relative = path.split("/", 1)[1]
            if relative not in {"readme.md", "changelog.md"} and not relative.startswith(("docs/", "test/", "tests/")):
                api = True
        elif path.startswith("taye-web/"):
            relative = path.split("/", 1)[1]
            if relative not in {"readme.md", "changelog.md", "capacitor.config.ts", ".env.example", ".env.android"} and not relative.startswith(
                ("android/", "tests/", "docs/", ".env.android."),
            ):
                web = True
    return web, api


def changed_paths(repo, base, head):
    for sha in (base, head):
        if not re.fullmatch(r"[0-9a-f]{40}", sha) or sha == "0" * 40:
            raise ValueError("A concrete baseline and candidate commit are required.")
        if git(repo, "rev-parse", "--verify", f"{sha}^{{commit}}").decode().strip() != sha:
            raise ValueError("Baseline and candidate must identify commits exactly.")
    try:
        git(repo, "merge-base", "--is-ancestor", base, head)
    except subprocess.CalledProcessError as exc:
        raise ValueError("The deployed baseline is not an ancestor; bootstrap both from the current main head.") from exc
    names = git(repo, "diff", "--no-ext-diff", "--no-renames", "--name-only", "-z", base, head, "--")
    return [path.decode("utf-8", "surrogateescape") for path in names.split(b"\0") if path]


def changes(repo, base, head):
    return targets(changed_paths(repo, base, head))


def build_checks(paths, web, api):
    paths = [path.casefold() for path in paths]
    return {
        "check_web": web or any(p.startswith("taye-web/tests/") for p in paths),
        "check_api": api or any(p.startswith("taye.webapi.tests/") for p in paths),
        "check_android": any(p.startswith(("taye-web/android/", "taye-web/.env.android")) or p == "taye-web/capacitor.config.ts" for p in paths),
    }


def live_changes(repo, head, status):
    deployed = {}
    for line in status.splitlines():
        if not re.fullmatch(r"(web|api)=(?:[0-9a-f]{40}|absent)", line):
            raise ValueError("Invalid production status; refusing to guess the deployed baseline.")
        key, value = line.split("=", 1)
        if key in deployed:
            raise ValueError("Duplicate production status key.")
        deployed[key] = value
    if set(deployed) != {"web", "api"} or "absent" in deployed.values():
        raise ValueError("Missing deployed baseline; run the reviewed one-time 'full' bootstrap on main.")
    web_paths = changed_paths(repo, deployed["web"], head)
    api_paths = changed_paths(repo, deployed["api"], head)
    return targets(web_paths)[0], targets(api_paths)[1], set(web_paths + api_paths)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("head")
    baseline = parser.add_mutually_exclusive_group(required=True)
    baseline.add_argument("--base")
    baseline.add_argument("--host-status", type=Path)
    parser.add_argument("--repo", default=".")
    args = parser.parse_args()
    try:
        if args.host_status:
            web, api, paths = live_changes(args.repo, args.head, args.host_status.read_text(encoding="ascii"))
        else:
            paths = changed_paths(args.repo, args.base, args.head)
            web, api = targets(paths)
    except (ValueError, OSError, subprocess.CalledProcessError) as exc:
        parser.error(str(exc))
    for key, enabled in {"web": web, "api": api, **build_checks(paths, web, api)}.items():
        print(f"{key}={str(enabled).lower()}")


if __name__ == "__main__":
    main()
