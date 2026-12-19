#!/usr/bin/env python3
"""Keep the app's display version, README, and release notes on the same release."""
from __future__ import annotations

import re
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
PROJECT = ROOT / "src" / "ForeverExiled.App" / "ForeverExiled.App.csproj"
VIEW_MODEL = ROOT / "src" / "ForeverExiled.App" / "ViewModels" / "MainViewModel.cs"
README = ROOT / "README.md"


def version_number(version: str) -> int:
    major, minor = (int(part) for part in version.split("."))
    return major * 1000 + minor


def main() -> int:
    failures: list[str] = []
    project = PROJECT.read_text(encoding="utf-8")
    view_model = VIEW_MODEL.read_text(encoding="utf-8")
    readme = README.read_text(encoding="utf-8")

    display = re.search(r"<ApplicationDisplayVersion>([^<]+)</ApplicationDisplayVersion>", project)
    build = re.search(r"<ApplicationVersion>([^<]+)</ApplicationVersion>", project)
    if display is None or build is None:
        failures.append("project: ApplicationDisplayVersion or ApplicationVersion is missing")
        current = None
    else:
        current = display.group(1).strip()
        if not re.fullmatch(r"\d+\.\d{3}", current):
            failures.append(f"project: display version {current!r} must use the v1.000 format")
        elif not build.group(1).strip().isdigit() or int(build.group(1)) != version_number(current):
            failures.append(f"project: ApplicationVersion must match display version {current}")

    notes = re.findall(
        r'new AppVersionChange\("v(\d+\.\d{3})",\s*"([^"]*)"\)', view_model)
    if not notes:
        failures.append("MainViewModel.cs: no AppVersionChange release notes found")
    else:
        versions = [version_number(version) for version, _ in notes]
        if len(versions) != len(set(versions)):
            failures.append("MainViewModel.cs: duplicate release-note versions")
        if versions != sorted(versions, reverse=True):
            failures.append("MainViewModel.cs: release notes must be newest first")
        for version, summary in notes:
            if len(summary.strip()) < 12 or len(summary) > 120:
                failures.append(f"MainViewModel.cs: v{version} needs a concise, informative summary")

        if current is not None and notes[0][0] != current:
            failures.append(f"MainViewModel.cs: newest release note is v{notes[0][0]}, expected v{current}")

    stated = re.search(r"top-right label is the app version \(`v(\d+\.\d{3})` for this source revision\)", readme)
    if current is not None and (stated is None or stated.group(1) != current):
        actual = stated.group(1) if stated is not None else "missing"
        failures.append(f"README.md: stated app version is {actual}, expected v{current}")

    if failures:
        print(f"{len(failures)} release-note problem(s):")
        for failure in failures:
            print("  " + failure)
        return 1

    print(f"release notes: v{current} matches the project and README; {len(notes)} entries newest first")
    return 0


if __name__ == "__main__":
    sys.exit(main())
