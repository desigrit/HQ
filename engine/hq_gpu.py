"""Let Sunno register its existing CUDA files while HQ keeps its own data directory."""
import hashlib
import json
import os
from contextlib import contextmanager
from pathlib import Path


def compatible_cache(local, manifest):
    try:
        files = json.loads(manifest.read_text(encoding="utf-8"))["files"]
    except (OSError, ValueError, KeyError):
        return None
    if not files:
        return None
    packaged = local / "Packages" / "DesigritLabs.Sunno_keem9te2jkvxm" / "LocalCache" / "Local" / "Sunno"
    for data in (packaged, local / "Sunno"):
        root = data / "cuda" / "nvidia"
        if not (root / ".payload-complete").is_file():
            continue
        try:
            # Match the exact build bundled with HQ before loading any external DLL.
            for item in files:
                path = root / item["path"]
                if path.stat().st_size != item["size"]:
                    break
                with path.open("rb") as stream:
                    if hashlib.file_digest(stream, "sha256").hexdigest() != item["sha256"]:
                        break
            else:
                return data
        except OSError:
            continue
    return None


@contextmanager
def acceleration_cache(manifest):
    # Only used at worker startup, before any capture or control threads exist.
    local = os.getenv("LOCALAPPDATA")
    cache = compatible_cache(Path(local), manifest) if local else None
    if not cache:
        yield
        return
    previous = os.environ.get("Sunno_DATA_DIR")
    os.environ["Sunno_DATA_DIR"] = str(cache)
    try:
        yield
    finally:
        if previous is None:
            del os.environ["Sunno_DATA_DIR"]
        else:
            os.environ["Sunno_DATA_DIR"] = previous
