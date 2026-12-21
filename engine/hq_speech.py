"""Private pipe adapter for Sunno. Only the model survives between sessions."""
import json
import sys
import threading
import time
from pathlib import Path

ROOT = Path(__file__).resolve().parent
sys.path.insert(0, str(ROOT))
out, sys.stdout = sys.stdout, sys.stderr
from hq_gpu import acceleration_cache

# Sunno registers CUDA when its server package is first imported. Resolve the
# device there too, then return to HQ's private data folder before any writes.
with acceleration_cache(ROOT / "server" / "cuda_manifest.json"):
    from server import cuda_setup, hardware
    DEVICE = hardware.resolve_device()

from server import models
from server.engine import create_engine
from server.pipeline import CaptionPipeline, SessionController
from server.config import Settings
from server.capture_target import AudioTarget
from server.capture import CaptureManager

lock = threading.Condition()
request = None
active = None
closing = False
DEFAULT_MODEL = "base"


def choices():
    return [m for m in models.catalog_for_platform() if models.auto_selectable(m["id"])]


def catalog():
    eligible = [m["id"] for m in choices()]
    recommended = hardware.default_model(eligible, DEVICE)
    for entry in choices():
        key = entry["id"]
        device = DEVICE if models.uses_cuda(key) else "cpu"
        yield dict(id=key, ready=models.is_available(key).available,
                   device=device, recommended=key == recommended, lag=hardware.estimated_lag_ms(key, device))


def control():
    global request, closing
    try:
        for line in sys.stdin:
            cmd = json.loads(line)
            with lock:
                if active is not None:
                    active.shutdown()
                request = cmd if cmd["source"] else None
                lock.notify()
    finally:
        with lock:
            closing = True
            if active is not None:
                active.shutdown()
            lock.notify()


def send(session, kind, text="", key=0):
    with lock:
        if request is not None and request["session"] == session:
            print(json.dumps(dict(session=session, kind=kind, text=text or "", key=key)), file=out, flush=True)


def load(model_id=DEFAULT_MODEL):
    if model_id not in {entry["id"] for entry in choices()}:
        raise ValueError("Unsupported speech model")
    name = next(item["name"] for item in choices() if item["id"] == model_id)

    def status(message):
        with lock:
            if request:
                send(request["session"], "status", message)

    if not models.is_available(model_id).available:
        status(f"Downloading {name}")
        previous = 0

        def progress(done, total):
            nonlocal previous
            if time.monotonic() - previous > .3 and total:
                previous = time.monotonic()
                status(f"Downloading {name}  {min(100, done * 100 // total)}%")

        models.download(model_id, progress)
    status(f"Preparing {name}")
    device = DEVICE if models.uses_cuda(model_id) else "cpu"
    config = Settings(model_size=model_id, language=None, device=device,
                      compute_type=hardware.compute_type_for(device),
                      enable_speakers=False, speaker_labels=False, use_context_prompt=False)
    try:
        engine = create_engine(config)
        engine.warmup()
    except Exception:
        if device == "cpu":
            raise
        config.device, config.compute_type = "cpu", hardware.compute_type_for("cpu")
        engine = create_engine(config)
        engine.warmup()
    return config, engine


def run(cmd, controller, config, engine):
    number = cmd["session"]
    send(number, "device", config.device)

    def emit(e):
        kind = e.get("type")
        if kind in ("partial", "final", "discard"):
            send(number, kind, e.get("text"), e.get("id", 0))
        elif kind == "input":
            label = "Listening" if e.get("running") else "Connecting to audio"
            if e.get("state") in ("recovering", "unavailable", "partial", "rejected", "failed"):
                label = "Check Windows audio devices and permissions"
            send(number, "status", label)
        elif kind == "error":
            send(number, "status", "Audio unavailable. Check the source.")

    target = AudioTarget(kind=cmd["source"], follow_default=True)
    cap = CaptureManager(target, controller, emit, config.model_size)
    pipeline = CaptionPipeline(config, engine, emit, should_run=lambda: controller.is_running)
    try:
        cap.run(pipeline)
    finally:
        pipeline.close()
        if hasattr(engine, "clear_context"):
            engine.clear_context()


def main():
    global active
    threading.Thread(target=control, daemon=True).start()
    model = None
    while True:
        with lock:
            lock.wait_for(lambda: request is not None or closing)
            if closing:
                return
            cmd = request
            active = SessionController(running=True)
        selected = cmd["model"]
        if model is None:
            model = load(selected)
        elif model[0].model_size != selected:
            raise ValueError("A model change requires a fresh process")
        if not active.is_shutdown:
            run(cmd, active, *model)
        with lock:
            active = None


if __name__ == "__main__":
    if "--catalog" in sys.argv:
        print(json.dumps(list(catalog())), file=out, flush=True)
    elif "--check" in sys.argv:
        assert any(entry["id"] == DEFAULT_MODEL for entry in choices())
        assert all(AudioTarget.from_dict(dict(kind=k, follow_default=True)).kind == k
                   for k in ("combined", "loopback", "microphone"))
        print("Sunno engine and three capture targets available", file=out)
    else:
        main()
