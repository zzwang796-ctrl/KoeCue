import sys
import unittest
from pathlib import Path
from types import SimpleNamespace

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "SubtitleForge-Revision" / "SpeechRuntime"))
from recognize_qwen import subtitle_lines


def word(text, start, end):
    return SimpleNamespace(text=text, start_time=start, end_time=end)


class QwenSubtitleTests(unittest.TestCase):
    def test_preserves_japanese_punctuation_and_clip_offset(self):
        lines = subtitle_lines("駅です。次は？", [
            word("駅", 0.1, 0.3), word("です", 0.3, 0.7),
            word("次", 1.0, 1.3), word("は", 1.3, 1.9),
        ], 2300, 3900)
        self.assertEqual([(row["text"], row["startMs"], row["endMs"]) for row in lines],
                         [("駅です。", 2400, 3000), ("次は？", 3300, 3900)])
        self.assertTrue(all(not row["needsReview"] for row in lines))

    def test_splits_at_pauses_and_matches_normalized_words(self):
        lines = subtitle_lines("ＪＲ 駅前", [word("JR", 0, 0.4), word("駅前", 1.3, 1.7)], 0, 2000)
        self.assertEqual([row["text"] for row in lines], ["ＪＲ", "駅前"])

    def test_keeps_unaligned_text_for_review_and_ignores_empty_transcripts(self):
        lines = subtitle_lines("まってね。", [word("ね", 0.2, 0.3)], 550, 1250)
        self.assertEqual(lines, [{"startMs": 550, "endMs": 1250, "text": "まってね。", "needsReview": True}])
        self.assertEqual(subtitle_lines("", [], 0, 1000), [])


if __name__ == "__main__":
    unittest.main()
