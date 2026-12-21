"""Check CUDA cache discovery and isolation without loading any audio or DLLs."""
import hashlib
import json
import os
from pathlib import Path
import sys
from tempfile import TemporaryDirectory

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "engine"))
from hq_gpu import acceleration_cache, compatible_cache

with TemporaryDirectory() as folder:
    local = Path(folder)
    data = local / "Packages" / "DesigritLabs.Sunno_keem9te2jkvxm" / "LocalCache" / "Local" / "Sunno"
    cuda = data / "cuda" / "nvidia"
    cuda.mkdir(parents=True)
    expected = b"matching"
    manifest = local / "manifest.json"
    manifest.write_text(json.dumps({"files": [
        dict(path=name, size=len(expected), sha256=hashlib.sha256(expected).hexdigest())
        for name in ("first.dll", "second.dll")
    ]}), encoding="utf-8")
    (cuda / "first.dll").write_bytes(expected)
    assert compatible_cache(local, manifest) is None
    (cuda / ".payload-complete").touch()
    assert compatible_cache(local, manifest) is None
    (cuda / "second.dll").write_bytes(b"mismatch")
    assert compatible_cache(local, manifest) is None
    (cuda / "second.dll").write_bytes(expected)
    assert compatible_cache(local, manifest) == data
    os.environ["LOCALAPPDATA"] = str(local)
    os.environ["Sunno_DATA_DIR"] = str(local / "HQ" / "Speech")
    try:
        with acceleration_cache(manifest):
            assert os.environ["Sunno_DATA_DIR"] == str(data)
            raise OSError("startup failure")
    except OSError:
        pass
    assert os.environ["Sunno_DATA_DIR"] == str(local / "HQ" / "Speech")
    data.rename(local / "Sunno")
    assert compatible_cache(local, manifest) == local / "Sunno"
    (local / "Sunno" / "cuda" / "nvidia" / ".payload-complete").unlink()
    assert compatible_cache(local, manifest) is None
print("CUDA cache validation and data isolation passed.")
