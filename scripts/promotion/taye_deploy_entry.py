#!/usr/bin/python3
"""Forced SSH entry for the explicitly provisioned non-root deployment account."""
import os
import re
import shutil
import subprocess
import sys


def main():
    message = os.environ.get("SSH_ORIGINAL_COMMAND", "")
    if message != "status" and not re.fullmatch(r"promote (api|web) [0-9a-f]{40} [0-9a-f]{64} [1-9][0-9]{0,11}", message):
        print("拒绝非发布 SSH 命令", file=sys.stderr)
        return 2
    # sudo 调用固定且没有用户参数；命令元数据仅作为接收器 stdin 首行。
    with subprocess.Popen(["/usr/bin/sudo", "-n", "--", "/usr/local/libexec/taye-promote"],
                          stdin=subprocess.PIPE) as child:
        try:
            child.stdin.write((message + "\n").encode("ascii"))
            if message != "status":
                shutil.copyfileobj(sys.stdin.buffer, child.stdin, 1024 * 1024)
        except BrokenPipeError:
            pass
        finally:
            try:
                child.stdin.close()
            except BrokenPipeError:
                pass
        return child.wait()


if __name__ == "__main__":
    sys.exit(main())
