import json
import os
import sys
import unicodedata
from contextlib import redirect_stdout
from pathlib import Path


def alignment_chars(text):
    for index, original in enumerate(text):
        for char in unicodedata.normalize("NFKC", original):
            if char.isalnum() or char == "'":
                yield char, index


def subtitle_lines(text, words, start_ms, end_ms):
    text = text.strip()
    if not text or end_ms <= start_ms:
        return []

    fallback = [{"startMs": start_ms, "endMs": end_ms, "text": text, "needsReview": True}]
    indexed = list(alignment_chars(text))
    normalized = "".join(char for char, _ in indexed)
    boundaries = []
    offset = 0
    for word in words:
        token = "".join(char for char, _ in alignment_chars(word.text))
        if not token or not normalized.startswith(token, offset):
            return fallback
        boundaries.append(indexed[offset][1])
        offset += len(token)
    if not words or offset != len(indexed):
        return fallback

    lines = []
    first = 0
    text_start = 0
    for index, word in enumerate(words):
        last = index + 1 == len(words)
        text_end = len(text) if last else boundaries[index + 1]
        line = text[text_start:text_end].strip()
        if not last:
            pause = words[index + 1].start_time - word.end_time
            tail = text[boundaries[index]:text_end]
            if (pause < 0.7 and len(line) < 32 and word.end_time - words[first].start_time < 7
                    and not any(char in tail for char in "。！？!?\n")):
                continue
        begin = max(start_ms, start_ms + round(words[first].start_time * 1000))
        end = min(end_ms, start_ms + round(word.end_time * 1000))
        if end <= begin or (lines and begin < lines[-1]["endMs"]):
            return fallback
        lines.append({"startMs": begin, "endMs": end, "text": line, "needsReview": False})
        first = index + 1
        text_start = text_end
    return lines


def main(video_path, model_path, *clip, device):
    import av
    import numpy as np
    from recognize import SAMPLE_RATE, decode_clip

    start_ms = 0
    if clip:
        start_ms, end_ms = map(int, clip)
    else:
        with av.open(video_path) as media:
            if not media.streams.audio:
                return
            stream = media.streams.audio[0]
            duration = (media.duration / av.time_base if media.duration else
                        float(stream.duration * stream.time_base) if stream.duration else 0)
        end_ms = round(duration * 1000)
    if end_ms > start_ms:
        audio = decode_clip(video_path, start_ms / 1000, end_ms / 1000)
    elif clip:
        return
    else:
        from faster_whisper.audio import decode_audio
        audio = decode_audio(video_path, sampling_rate=SAMPLE_RATE)
    if not np.any(audio):
        return

    import torch
    from qwen_asr import Qwen3ASRModel
    from qwen_asr.inference.utils import split_audio_into_chunks

    torch.set_num_threads(min(6, os.cpu_count() or 1))
    if device == "cuda" and not torch.cuda.is_available():
        raise RuntimeError("CUDA 不可用。请检查 NVIDIA 驱动和 PyTorch CUDA 运行库。")
    dtype = torch.float16 if device == "cuda" and not torch.cuda.is_bf16_supported() else torch.bfloat16
    model = Qwen3ASRModel.from_pretrained(
        model_path, dtype=dtype, device_map=device, local_files_only=True,
        forced_aligner=str(Path(model_path).with_name("Qwen3-ForcedAligner-0.6B")),
        forced_aligner_kwargs={"dtype": torch.bfloat16, "device_map": "cpu", "local_files_only": True},
        max_inference_batch_size=1, max_new_tokens=512,
    )
    for chunk, offset in split_audio_into_chunks(audio, SAMPLE_RATE, max_chunk_sec=25):
        if not np.any(chunk):
            continue
        begin = start_ms + round(offset * 1000)
        end = min(start_ms + round(len(audio) * 1000 / SAMPLE_RATE),
                  begin + round(len(chunk) * 1000 / SAMPLE_RATE))
        if len(chunk) < SAMPLE_RATE // 2:
            chunk = np.pad(chunk, (0, SAMPLE_RATE // 2 - len(chunk)))
        result = model.transcribe(audio=(chunk, SAMPLE_RATE), language="Japanese", return_time_stamps=True)[0]
        words = result.time_stamps.items if result.time_stamps is not None else []
        yield from subtitle_lines(result.text, words, begin, end)


if __name__ == "__main__":
    sys.stdout.reconfigure(encoding="utf-8")
    sys.stderr.reconfigure(encoding="utf-8")
    sys.path.insert(0, str(Path(__file__).resolve().with_name("QwenPackages")))
    device = os.environ.get("KOECUE_SPEECH_DEVICE", "cpu")
    protocol = sys.stdout
    try:
        with redirect_stdout(sys.stderr):
            for line in main(*sys.argv[1:], device=device):
                print(json.dumps(line, ensure_ascii=False), file=protocol, flush=True)
    except (OSError, RuntimeError, ValueError) as error:
        if device != "cuda" or not any(part in str(error).lower() for part in ("cuda", "cublas", "cudnn")):
            raise
        print(str(error), file=sys.stderr)
        sys.exit(3)
