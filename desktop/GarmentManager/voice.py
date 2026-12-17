"""Local speech worker. No audio upload or model download during recognition."""
import hashlib
import pathlib
import sys
import wave
import numpy as np
import whisper

audio, language, destination = sys.argv[1:]
model = pathlib.Path(__file__).with_name("base.pt")
digest = "ed3a0b6b1c0edf879ad9b11b1af5a0e6ab5db9205f891f668f8b0e6c6326e34e"
if model.with_name("small.pt").exists():
    model = model.with_name("small.pt")
    digest = "9ecf779972d90ba49c06d968637d720dd632c55bbf19d441fb42bf17a411e794"
with model.open("rb") as source:
    check = hashlib.file_digest(source, "sha256").hexdigest()
if check != digest:
    raise ValueError("Model checksum mismatch")
with wave.open(audio, "rb") as source:
    if (source.getframerate(), source.getnchannels(), source.getsampwidth()) != (16000, 1, 2):
        raise ValueError("Expected mono 16kHz PCM")
    samples = np.frombuffer(source.readframes(16000 * 30), dtype="<i2").astype(np.float32) / 32768
if not samples.size or np.max(np.abs(samples)) < 0.005:
    raise ValueError("No speech")
import torch
torch.set_num_threads(min(4,torch.get_num_threads()))
samples = samples - np.mean(samples)
samples = samples * min(5.0, 0.85 / max(0.001, float(np.max(np.abs(samples)))))
result = whisper.load_model(str(model), device="cpu").transcribe(
    samples, language=language, fp16=False, temperature=0, beam_size=4, condition_on_previous_text=False,
    initial_prompt="Formal pant Armani, black, blue, size, quantity, cash, UPI." if language=="en" else "फॉर्मल पैंट, काला, नीला, साइज, कैश, यूपीआई।")
if not result["segments"] or all(x["no_speech_prob"] > 0.7 for x in result["segments"]):
    raise ValueError("No confident speech")
pathlib.Path(destination).write_text(result["text"].strip(), encoding="utf-8")
