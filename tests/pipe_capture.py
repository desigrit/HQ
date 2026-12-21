"""Replace only audio hardware with a synthesized WAV in the isolated lifetime check."""
import os
import sys
import wave
from pathlib import Path

if os.environ.get("GITHUB_ACTIONS") != "true":
    raise SystemExit("Use the isolated Windows workflow for this check.")
sys.path.insert(0, str(Path(__file__).resolve().parent))
import adapter
import numpy as np
from server.config import FRAME_SAMPLES


class FileCapture:
    def __init__(self, target, controller, emit, model):
        self.control = controller
        Path("session.pid").write_text(str(os.getpid()), encoding="ascii")
        Path("session.model").write_text(model, encoding="ascii")

    def run(self, pipeline):
        with wave.open("speech.wav", "rb") as sample:
            data = np.frombuffer(sample.readframes(sample.getnframes()), dtype="<i2")
        audio = np.pad(data.astype("float32") / 32768, (16000, 24000))

        def frames():
            while self.control.is_running:
                for i in range(0, len(audio) - FRAME_SAMPLES, FRAME_SAMPLES):
                    if not self.control.is_running:
                        return
                    yield audio[i:i + FRAME_SAMPLES]
                    adapter.time.sleep(FRAME_SAMPLES / 16000)

        pipeline.run(frames())


adapter.CaptureManager = FileCapture
adapter.main()
