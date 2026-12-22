#!/usr/bin/env python3
"""Build + package the FikaFixes bundle into a release zip.

Builds both halves of the mod and assembles the release zip users install:

  README.md                                       <- fika-fixes/README.md
  BepInEx/plugins/FikaFixes/                      <- client plugin dll + README.md + server_ip.json
  SPT_Runtime/user/mods/fika-fixes/               <- server mod (dll, config/, spawns/)
  SPT_Runtime/user/mods/fika-server/assets/...    <- fika-server locale files
  SPT_Runtime/user/sptappdata/files/quest/icon/   <- seasonal quest icons

Usage:
  python fika-fixes/packaging/build-release.py [--out NAME.zip] [--force] [--skip-build]

The version in the zip name comes from fika-fixes/src/FikaFixesMetadata.cs.
When bumping a release, update it there *and* the BepInPlugin string in
FikaFixes.Client/Plugin.cs (the script warns when the two disagree).
"""
import argparse
import fnmatch
import hashlib
import os
import re
import shutil
import subprocess
import sys
import zipfile

PACKAGING = os.path.dirname(os.path.abspath(__file__))
SERVER = os.path.dirname(PACKAGING)          # fika-fixes/
WORKSPACE = os.path.dirname(SERVER)          # workspace root
CLIENT = os.path.join(WORKSPACE, "FikaFixes.Client")
DEFAULT_SPT_CLIENT_PATH = r"C:\Users\Grady\Downloads\SPTarkov-5.0.0"

CLIENT_DLL = os.path.join(CLIENT, "bin", "Release", "FikaFixes.dll")
SERVER_DLL = os.path.join(SERVER, "bin", "Release", "FikaFixes", "FikaFixes.dll")
STAGE = os.path.join(SERVER, "bin", "package")


def log(msg):
    print(f"[pack] {msg}", flush=True)


def read_server_version():
    text = open(os.path.join(SERVER, "src", "FikaFixesMetadata.cs"), encoding="utf-8-sig").read()
    m = re.search(r'new SemanticVersioning\.Version\("([^"]+)"', text)
    if not m:
        sys.exit("could not read the mod version from src/FikaFixesMetadata.cs")
    return m.group(1)


def read_client_version():
    text = open(os.path.join(CLIENT, "Plugin.cs"), encoding="utf-8-sig").read()
    m = re.search(r'BepInPlugin\([^)]*?"([0-9]+\.[0-9]+\.[0-9]+)"\s*\)', text)
    return m.group(1) if m else None


def build(csproj, cwd, extra):
    cmd = ["dotnet", "build", csproj, "-c", "Release"] + extra
    log("run: " + " ".join(cmd))
    r = subprocess.run(cmd, cwd=cwd)
    if r.returncode != 0:
        sys.exit(f"build failed ({r.returncode}): {csproj}")


def copy_file(src, dst):
    os.makedirs(os.path.dirname(dst), exist_ok=True)
    shutil.copy2(src, dst)


def copy_tree(src_dir, dst_dir, pattern="*"):
    names = sorted(fnmatch.filter(os.listdir(src_dir), pattern))
    if not names:
        sys.exit(f"nothing to copy from {src_dir} (pattern {pattern})")
    for name in names:
        copy_file(os.path.join(src_dir, name), os.path.join(dst_dir, name))


def main():
    ap = argparse.ArgumentParser(description="Build + package FikaFixes.",
                                 formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--out", help="output zip path (default: fika-fixes-<version>.zip in the workspace root)")
    ap.add_argument("--force", action="store_true", help="overwrite the output zip if it already exists")
    ap.add_argument("--skip-build", action="store_true", help="do not run dotnet build; package the current bin/ outputs")
    ap.add_argument("--spt-client-path", default=os.environ.get("SPT_CLIENT_PATH", DEFAULT_SPT_CLIENT_PATH),
                    help="SPT client folder that contains BepInEx (core + interop) for the client build")
    args = ap.parse_args()

    version = read_server_version()
    cver = read_client_version()
    if cver and cver != version:
        log(f"WARNING: version mismatch - server metadata says {version}, client Plugin.cs says {cver}")

    if not args.skip_build:
        if not os.path.isfile(os.path.join(args.spt_client_path, "BepInEx", "core", "BepInEx.Core.dll")):
            sys.exit(f"'{args.spt_client_path}' does not look like an SPT client folder "
                     "(no BepInEx/core/BepInEx.Core.dll) - pass --spt-client-path")
        build(os.path.join(CLIENT, "FikaFixes.Client.csproj"), CLIENT,
              [f"-p:SPTClientPath={args.spt_client_path}"])
        build(os.path.join(SERVER, "FikaFixes.csproj"), SERVER, [])

    for p in (CLIENT_DLL, SERVER_DLL):
        if not os.path.isfile(p):
            sys.exit(f"missing build output: {p} (run without --skip-build)")

    if os.path.isdir(STAGE):
        shutil.rmtree(STAGE)
    os.makedirs(STAGE)

    files = [
        (os.path.join(SERVER, "README.md"), "README.md"),
        (CLIENT_DLL, "BepInEx/plugins/FikaFixes/FikaFixes.dll"),
        (os.path.join(CLIENT, "README.md"), "BepInEx/plugins/FikaFixes/README.md"),
        (SERVER_DLL, "SPT_Runtime/user/mods/fika-fixes/FikaFixes.dll"),
    ]
    trees = [
        (os.path.join(SERVER, "config"), "SPT_Runtime/user/mods/fika-fixes/config", "*.json"),
        (os.path.join(SERVER, "webapp"), "SPT_Runtime/user/mods/fika-fixes/webapp", "*.html"),
        (os.path.join(PACKAGING, "quest-icons"),
         "SPT_Runtime/user/sptappdata/files/quest/icon", "*.jpg"),
    ]

    for src, dst in files:
        if not os.path.isfile(src):
            sys.exit(f"missing file: {src}")
        copy_file(src, os.path.join(STAGE, *dst.split("/")))
    for src, dst, pat in trees:
        copy_tree(src, os.path.join(STAGE, *dst.split("/")), pat)

    out = args.out or f"fika-fixes-{version}.zip"
    if not os.path.isabs(out):
        out = os.path.join(WORKSPACE, out)
    if os.path.exists(out) and not args.force:
        sys.exit(f"{out} already exists (use --force to overwrite)")

    with zipfile.ZipFile(out, "w", zipfile.ZIP_DEFLATED) as z:
        for root, dirs, names in os.walk(STAGE):
            dirs.sort()
            names.sort()
            for d in dirs:
                arc = os.path.relpath(os.path.join(root, d), STAGE).replace(os.sep, "/")
                zi = zipfile.ZipInfo(arc + "/")
                zi.external_attr = 0o40775 << 16 | 0x10
                z.writestr(zi, b"")
            for n in names:
                full = os.path.join(root, n)
                arc = os.path.relpath(full, STAGE).replace(os.sep, "/")
                z.write(full, arc)

    with zipfile.ZipFile(out) as z:
        entries = [i.filename for i in z.infolist() if not i.filename.endswith("/")]
    sha = hashlib.sha256(open(out, "rb").read()).hexdigest()
    log(f"version {version}")
    log(f"packaged {len(entries)} files -> {out}")
    log(f"sha256 {sha}")
    for e in entries:
        log("  " + e)


if __name__ == "__main__":
    main()
