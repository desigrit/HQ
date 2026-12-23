"""CI-only audio endpoint. Keep Sunno's worker, capture manager and pipeline intact."""
import os
import time
import wave
from pathlib import Path

import numpy as np
from .native_audio import *  # Keep the rest of the pinned Core Audio interface.
from .config import FRAME_SAMPLES

if os.environ.get("GITHUB_ACTIONS") != "true":
    raise RuntimeError("Sample audio requires the isolated Windows workflow.")


def default_endpoint_id(kind):
    # Both the capture worker and the manager's default-device polling must
    # see the same endpoint or the manager restarts the file every two seconds.
    return "ci"


def list_endpoints(kind):
    return [dict(loopback=True, is_default_output=True, name="Windows sample", index=0, endpoint_id="ci")]


class EndpointStream:
    capture_rate = 16000
    capture_channels = 1

    def __init__(self, endpoint_id, kind):
        assert endpoint_id == "ci" and kind == "loopback"

    def __enter__(self):
        return self

    def __exit__(self, *_):
        pass

    def frames(self, running):
        audio = [np.zeros(16000, dtype=np.float32)]
        for path in sorted(Path.cwd().glob("phrase-*.wav")):
            with wave.open(str(path), "rb") as f:
                assert (f.getframerate(), f.getsampwidth(), f.getnchannels()) == (16000, 2, 1)
                data = np.frombuffer(f.readframes(f.getnframes()), dtype="<i2")
                audio.extend([data.astype(np.float32) / 32768, np.zeros(32000, dtype=np.float32)])
        assert len(audio) == 13
        pcm = np.concatenate(audio)
        start = time.monotonic()
        offset = 0
        silence = np.zeros(FRAME_SAMPLES, dtype=np.float32)
        while running():
            time.sleep(max(0, start + offset / 16000 - time.monotonic()))
            end = offset + FRAME_SAMPLES
            yield pcm[offset:end] if end <= len(pcm) else silence
            offset = end
