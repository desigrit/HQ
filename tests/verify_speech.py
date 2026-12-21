"""Send synthesized speech through Sunno's real VAD + ASR in Windows CI."""
import os
import sys
import wave
from pathlib import Path

if os.environ.get("GITHUB_ACTIONS") != "true":
    raise SystemExit("This check runs on a Windows runner.")
sys.path.insert(0, str(Path("artifacts/win-x64/backend").resolve()))
import hq_speech as hq
import numpy as np
from server.config import FRAME_SAMPLES

with wave.open("speech.wav", "rb") as f:
    assert (f.getframerate(), f.getsampwidth(), f.getnchannels()) == (16000, 2, 1)
    audio = np.frombuffer(f.readframes(f.getnframes()), dtype="<i2").astype("float32") / 32768

try:
    hq.load("not-in-catalog")
    raise AssertionError("An invalid model was accepted")
except ValueError:
    pass
config, engine = hq.load("small")
assert config.model_size == "small"
frames = np.pad(audio, (16000, 24000))
finals = []


def on_caption(event):
    if event["type"] == "final":
        finals.append(event["text"])


pipeline = hq.CaptionPipeline(config, engine, on_caption)
try:
    pipeline.run(frames[i:i+FRAME_SAMPLES] for i in range(0, len(frames)-FRAME_SAMPLES, FRAME_SAMPLES))
    assert pipeline.drain(45)
    assert "weather" in " ".join(finals).lower(), finals
    print("Synthetic speech recognized by Whisper Small", file=hq.out)
finally:
    pipeline.close()
