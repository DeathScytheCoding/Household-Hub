#!/usr/bin/env python3
"""Record which source, base images, and parts lists the CI images came from."""

import argparse
import datetime as dt
import hashlib
import json
import os
import re
import subprocess
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent


def image(name: str) -> dict:
    """Return the name, ID and source commit of a built image."""
    info = json.loads(
        subprocess.run(["docker", "image", "inspect", name], check=True, capture_output=True, text=True).stdout
    )[0]
    return {
        "name": name,
        "id": info["Id"],
        "layers": info["RootFS"]["Layers"],
        "revision": (info["Config"].get("Labels") or {}).get("org.opencontainers.image.revision"),
    }


def main() -> None:
    """Write the build record, after checking that the images match this commit and use pinned base images."""
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--image", action="append", required=True)
    parser.add_argument("--sbom", type=Path, action="append", required=True)
    parser.add_argument("--output", type=Path, required=True)
    args = parser.parse_args()
    commit = subprocess.run(
        ["git", "-C", str(ROOT), "rev-parse", "HEAD"], check=True, capture_output=True, text=True
    ).stdout.strip()
    images = [image(name) for name in args.image]
    wrong = [i["name"] for i in images if i["revision"] != commit]
    if wrong:
        raise SystemExit(f"These images are not labeled with commit {commit}: {', '.join(wrong)}")
    bases = {}
    for dockerfile in ("Dockerfile", "Dockerfile.postgres"):
        bases[dockerfile] = re.findall(r"^FROM (\S+)", (ROOT / dockerfile).read_text(encoding="utf-8"), re.MULTILINE)
        if unpinned := [base for base in bases[dockerfile] if "@sha256:" not in base]:
            raise SystemExit(f"{dockerfile} uses base images without a digest: {', '.join(unpinned)}")
    server, repository, run = (os.environ.get(f"GITHUB_{name}") for name in ("SERVER_URL", "REPOSITORY", "RUN_ID"))
    args.output.write_text(
        json.dumps(
            {
                "commit": commit,
                "created": dt.datetime.now(dt.UTC).isoformat(timespec="seconds"),
                "workflow_run": f"{server}/{repository}/actions/runs/{run}" if run else None,
                "images": images,
                "base_images": bases,
                "parts_lists": {path.name: hashlib.sha256(path.read_bytes()).hexdigest() for path in args.sbom},
            },
            indent=2,
        )
        + "\n",
        encoding="utf-8",
    )
    print(f"Build record written: {args.output}")


if __name__ == "__main__":
    main()
