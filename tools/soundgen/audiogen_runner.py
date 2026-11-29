"""tools/soundgen's helper for the local AudioGen model (T-813).

  probe      prints one line of JSON: {"package": "<audiocraft version>" or null, "model": true/false}
  generate   reads {"model": ..., "jobs": [{"prompt", "seconds", "seed", "output"}]} from standard input and writes each job as a 16-bit WAV file

It installs and downloads nothing. soundgen starts it with HF_HUB_OFFLINE=1 and TRANSFORMERS_OFFLINE=1, and it sets them again itself, so the model
libraries only read what is already on this PC. The WAV files are written with the standard library, so ffmpeg is not needed here.
"""

import importlib.metadata
import importlib.util
import json
import os
import sys
import wave
from pathlib import Path

os.environ["HF_HUB_OFFLINE"] = "1"
os.environ["TRANSFORMERS_OFFLINE"] = "1"


def package_version():
    if importlib.util.find_spec("audiocraft") is None:
        return None
    try:
        return importlib.metadata.version("audiocraft")
    except importlib.metadata.PackageNotFoundError:
        return "unknown"


def hub_folder():
    if os.environ.get("HF_HUB_CACHE"):
        return Path(os.environ["HF_HUB_CACHE"])
    home = os.environ.get("HF_HOME") or str(Path.home() / ".cache" / "huggingface")
    return Path(home) / "hub"


def cached(repository, *files):
    snapshots = hub_folder() / ("models--" + repository.replace("/", "--")) / "snapshots"
    if not snapshots.is_dir():
        return False
    return any(all((snapshot / name).is_file() for name in files) for snapshot in snapshots.iterdir())


def model_present():
    # The model's two files, and the T5 text encoder it reads prompts with.
    has_model = cached("facebook/audiogen-medium", "state_dict.bin", "compression_state_dict.bin")
    has_encoder = cached("t5-large", "config.json") or cached("google-t5/t5-large", "config.json")
    return has_model and has_encoder


def generate(request):
    import torch
    from audiocraft.models import AudioGen

    model = AudioGen.get_pretrained(request["model"])
    for job in request["jobs"]:
        torch.manual_seed(job["seed"])
        model.set_generation_params(duration=job["seconds"])
        audio = model.generate([job["prompt"]])[0].cpu().clamp(-1, 1)  # channels x samples
        samples = (audio.transpose(0, 1).contiguous() * 32767).to(torch.int16).numpy().astype("<i2")
        with wave.open(job["output"], "wb") as out:
            out.setnchannels(audio.shape[0])
            out.setsampwidth(2)
            out.setframerate(model.sample_rate)
            out.writeframes(samples.tobytes())
        print("made " + job["output"], flush=True)


if __name__ == "__main__":
    command = sys.argv[1] if len(sys.argv) > 1 else ""
    if command == "probe":
        print(json.dumps({"package": package_version(), "model": model_present()}))
    elif command == "generate":
        generate(json.load(sys.stdin))
    else:
        sys.exit("usage: audiogen_runner.py probe | generate")
