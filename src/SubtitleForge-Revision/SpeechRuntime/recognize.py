import json
import os
import sys

import av
import numpy as np


SAMPLE_RATE = 16000


def decode_clip(video_path, start, end):
    audio = np.zeros(round((end - start) * SAMPLE_RATE), dtype=np.float32)
    with av.open(video_path) as media:
        if not media.streams.audio:
            return audio[:0]
        stream = media.streams.audio[0]
        origin = float(media.start_time or 0) / av.time_base
        media.seek(max(0, int((origin + start - 0.25) / stream.time_base)), stream=stream)
        resampler = av.AudioResampler(format="flt", layout="mono", rate=SAMPLE_RATE)
        copied = False

        def copy_samples(frames):
            nonlocal copied
            for frame in frames:
                if frame.time is None:
                    continue
                offset = round((frame.time - origin - start) * SAMPLE_RATE)
                samples = frame.to_ndarray().reshape(-1)
                first = max(0, -offset)
                stop = min(len(samples), len(audio) - offset)
                if stop > first:
                    audio[offset + first:offset + stop] = samples[first:stop]
                    copied = True

        for frame in media.decode(stream):
            if frame.time is not None and frame.time >= origin + end:
                break
            copy_samples(resampler.resample(frame))
        copy_samples(resampler.resample(None))
    return audio if copied else audio[:0]


def main(video_path, model_path, *clip, device="cpu"):
    from faster_whisper import WhisperModel

    sys.stdout.reconfigure(encoding="utf-8")
    sys.stderr.reconfigure(encoding="utf-8")
    start_ms = 0
    audio = video_path
    if clip:
        start_ms, end_ms = map(int, clip)
        audio = decode_clip(video_path, start_ms / 1000, end_ms / 1000)
        if audio.size == 0:
            return
    else:
        with av.open(video_path) as media:
            if not media.streams.audio:
                return

    model = WhisperModel(
        model_path,
        device=device,
        compute_type="int8_float16" if device == "cuda" else "int8",
        cpu_threads=min(6, os.cpu_count() or 1),
        local_files_only=True,
    )
    segments, _ = model.transcribe(
        audio,
        language="ja",
        beam_size=3,
        vad_filter=not clip,
        word_timestamps=bool(clip),
        condition_on_previous_text=False,
    )
    for segment in segments:
        words = segment.words
        print(json.dumps({
            "startMs": start_ms + round((words[0].start if words else segment.start) * 1000),
            "endMs": start_ms + round((words[-1].end if words else segment.end) * 1000),
            "text": segment.text.strip(),
            "needsReview": bool(segment.avg_logprob < -1 or segment.no_speech_prob > 0.55),
        }, ensure_ascii=False), flush=True)


if __name__ == "__main__":
    device = os.environ.get("KOECUE_SPEECH_DEVICE", "cpu")
    try:
        main(*sys.argv[1:], device=device)
    except (RuntimeError, ValueError) as error:
        diagnostic = str(error).lower()
        if device != "cuda" or not any(
            marker in diagnostic for marker in (
                "cuda failed", "cuda error", "cuda driver", "cuda device", "with cuda",
                "cublas", "cudnn", "int8_float16",
            )
        ):
            raise
        print(str(error), file=sys.stderr)
        sys.exit(3)
