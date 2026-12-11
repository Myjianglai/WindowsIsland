"""Build and open a local macOS .app using the project's installed .NET SDK."""
import argparse
import os
import platform
import plistlib
import shutil
import subprocess
from pathlib import Path


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--dotnet", default=shutil.which("dotnet") or "/tmp/island-sdk/dotnet/dotnet")
    parser.add_argument("--no-launch", action="store_true")
    parser.add_argument("--page", default="首页")
    args = parser.parse_args()
    if platform.system() != "Darwin":
        parser.error("This launcher requires macOS.")
    root = Path(__file__).resolve().parents[1]
    project = root / "src/Island.Mac/Island.Mac.csproj"
    app = root / "src/Island.Mac/bin/local/Island.app"
    content = app / "Contents"
    runtime = content / "MacOS"
    rid = "osx-arm64" if platform.machine() == "arm64" else "osx-x64"
    subprocess.run([args.dotnet, "publish", str(project), "-c", "Debug", "-r", rid,
                    "--self-contained", "true", "-o", str(runtime), "--nologo"], check=True)
    resources = content / "Resources"
    resources.mkdir(parents=True, exist_ok=True)
    shutil.copyfile(project.parent / "Island.png", resources / "Island.png")
    (content / "Info.plist").write_bytes(plistlib.dumps({
        "CFBundleExecutable": "IslandMac", "CFBundleIdentifier": "com.myjianglai.windowsisland.local",
        "CFBundleName": "Island", "CFBundleDisplayName": "灵动岛", "CFBundlePackageType": "APPL",
        "CFBundleVersion": "1", "CFBundleShortVersionString": "0.3.3", "LSUIElement": True,
        "NSHighResolutionCapable": True, "LSMinimumSystemVersion": "14.0",
        "NSAppleEventsUsageDescription": "灵动岛需要读取和控制 Apple Music、Spotify，或通过全局快捷键控制网易云音乐。"
    }))
    if not args.no_launch:
        subprocess.run(["/usr/bin/open", str(app), "--args", "--page", args.page], check=True)
    print(app)


if __name__ == "__main__":
    main()
