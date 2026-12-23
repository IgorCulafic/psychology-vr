import io
import json
import threading
import unittest
import wave
from unittest.mock import Mock
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
import base64

import numpy as np

from alex_service import Bridge, ROOT
from performance_contract import TIMING_DEFAULTS
from speech_stream import (JOIN, PartCutter, break_points, continuous_part, join_wavs, level_limit, trim_start,
                           write_wav)

RATE = 24000
TEXT = 'Kuća je sada previše tiha. I dalje postavim dva tanjira za večeru. Onda se sjetim i sklonim jedan.'


def tone(seconds, level=.3):
    return level * np.sin(2 * np.pi * 150 * np.arange(round(seconds * RATE)) / RATE).astype(np.float32)


def quiet(seconds):
    return np.zeros(round(seconds * RATE), dtype=np.float32)


def wav(samples):
    output = io.BytesIO()
    with wave.open(output, 'wb') as target:
        target.setnchannels(1); target.setsampwidth(2); target.setframerate(RATE)
        target.writeframes((np.clip(samples, -1, 1) * 32767).astype('<i2').tobytes())
    return output.getvalue()


def play(cutter, audio):
    """Deliver a finished clip frame by frame, as the voice model would."""
    size = RATE // 25
    for count in range(1, len(audio) // size + 1):
        if cutter.frames(range(count)) is False:
            return count
    return None


class PartCutterTests(unittest.TestCase):
    def cutter(self, audio, text=TEXT, speed=16.):
        parts = []
        size = RATE // 25
        def decode(rows):
            return audio[rows[0] * size:(rows[-1] + 1) * size]
        return PartCutter(text, speed, RATE, decode, lambda t, a: parts.append((t, a))), parts

    def performance(self):
        return np.concatenate([tone(1.6), quiet(.5), tone(2.4), quiet(.5), tone(2.1), quiet(.2)])

    def test_parts_join_to_exactly_the_same_performance(self):
        audio = self.performance()
        cutter, parts = self.cutter(audio)
        play(cutter, audio)
        rest = cutter.finish(audio)
        joined = np.concatenate([a for _, a in parts] + [rest])
        np.testing.assert_array_equal(joined, audio)
        self.assertEqual([t for t, _ in parts] + [cutter.rest().strip()],
            ['Kuća je sada previše tiha.', 'I dalje postavim dva tanjira za večeru.', 'Onda se sjetim i sklonim jedan.'])
        for _, part in parts:
            # Both sides of every cut are silent.
            self.assertEqual(float(np.abs(part[-100:]).max()), 0)

    def test_first_part_is_ready_before_the_second_sentence_ends(self):
        audio = self.performance()
        cutter, parts = self.cutter(audio)
        for count in range(1, len(audio) // 960 + 1):
            cutter.frames(range(count))
            if parts: break
        self.assertLess(count / 25, 2.8)

    def test_a_pause_that_fits_no_punctuation_is_not_a_cut(self):
        audio = np.concatenate([tone(.9), quiet(.4), tone(5), quiet(.2)])
        cutter, parts = self.cutter(audio, 'Ujutro jedva ustanem iz kreveta i onda dugo gledam kroz prozor bez ijedne misli o poslu.')
        play(cutter, audio)
        self.assertEqual(parts, [])

    def test_short_reply_stays_whole(self):
        audio = np.concatenate([tone(.9), quiet(.4), tone(.8)])
        cutter, parts = self.cutter(audio, 'Ne znam baš. Možda sutra.')
        play(cutter, audio)
        self.assertEqual(parts, [])
        self.assertEqual(len(cutter.finish(audio)), len(audio))

    def test_endless_silence_stops_generation(self):
        audio = np.concatenate([tone(1.6), quiet(20)])
        cutter, parts = self.cutter(audio)
        stopped = play(cutter, audio)
        self.assertTrue(cutter.lost)
        self.assertLess(stopped / 25, 6)

    def test_abbreviations_and_decimals_are_not_breaks(self):
        text = 'Bio sam kod dr. Petrovića u 3,5 sata. Pomoglo mi je, hvala.'
        self.assertEqual([text[:end].strip()[-6:] for end, _ in break_points(text)], [' sata.', 'mi je,'])
        self.assertEqual([sentence for _, sentence in break_points(text)], [True, False])

    def test_loud_moment_is_lowered_without_changing_the_rest(self):
        audio = np.concatenate([tone(1, .5), tone(.2, 1.4), tone(1, .5)])
        result = level_limit(audio, RATE)
        self.assertLessEqual(float(np.abs(result).max()), .981)
        np.testing.assert_allclose(result[:RATE * 9 // 10], audio[:RATE * 9 // 10], atol=1e-6)
        same = tone(1, .5)
        self.assertIs(level_limit(same, RATE), same)

    def test_trim_only_removes_silence(self):
        data = wav(np.concatenate([quiet(.3), tone(1)]))
        with wave.open(io.BytesIO(trim_start(data))) as clip:
            self.assertAlmostEqual(clip.getnframes() / RATE, 1.3 - JOIN, places=3)
        tight = wav(tone(1))
        self.assertEqual(trim_start(tight), tight)

    def test_gesture_moves_to_the_part_that_contains_it(self):
        segment = dict(text='Prva rečenica je ovo. Druga dolazi odmah.', emotion='sad', intensity=.5, gesture='sigh',
            gesture_at=.7, pause_before_seconds=.3, hold_after_seconds=.4, transition_seconds=.4)
        first = continuous_part(segment, 'Prva rečenica je ovo.', True, False)
        last = continuous_part(segment, 'Druga dolazi odmah.', False, True)
        self.assertEqual((first['gesture'], first['pause_before_seconds'], first['hold_after_seconds']), ('none', .3, 0.))
        self.assertEqual((last['gesture'], last['pause_before_seconds'], last['hold_after_seconds']), ('sigh', 0., .4))
        self.assertTrue(0 < last['gesture_at'] < .6)
        self.assertEqual(segment['gesture'], 'sigh')


class ContinuousWorkerTests(unittest.TestCase):
    """The worker with a stand-in for the voice model."""

    def worker(self, *takes):
        from higgs_service import HiggsVoice
        voice = HiggsVoice.__new__(HiggsVoice)
        voice.config, voice.rate, voice.lock = {}, RATE, threading.Lock()
        voice.decoder = Mock(decode_rows=lambda rows: takes[min(len(self.rendered), len(takes)) - 1]
                             [rows[0] * 960:(rows[-1] + 1) * 960])
        voice.speaking_rate = lambda *a: 16.
        self.rendered = []
        def render(part, retry, progress=None):
            self.rendered.append((part['text'], retry))
            take = takes[min(len(self.rendered), len(takes)) - 1]
            if progress:
                for count in range(1, len(take) // 960 + 1):
                    if progress(range(count)) is False: return take[:count * 960]
            return take
        def run(cancelled=lambda: False):
            parts = []
            voice.stream_parts(dict(text=TEXT, emotion='sad', intensity=.5, gesture='none', **TIMING_DEFAULTS), None, None, render, lambda samples: samples,
                lambda *part: parts.append(part), 0, None, cancelled)
            return parts
        return run

    def setUp(self):
        self.good = np.concatenate([tone(1.6), quiet(.5), tone(2.4), quiet(.5), tone(2.1), quiet(.2)])

    def test_one_generation_makes_all_parts(self):
        parts = self.worker(self.good)()
        self.assertEqual(self.rendered, [(TEXT, False)])
        self.assertEqual([p[2] for p in parts], [False, False, True])
        self.assertEqual(' '.join(p[0] for p in parts), TEXT)
        np.testing.assert_array_equal(np.concatenate([p[1] for p in parts]), self.good)

    def test_lost_generation_keeps_the_parts_and_makes_only_the_missing_words(self):
        lost = np.concatenate([tone(1.6), quiet(.5), tone(2.4), quiet(20)])
        parts = self.worker(lost, np.concatenate([tone(2.1), quiet(.2)]))()
        self.assertEqual(' '.join(p[0] for p in parts), TEXT)
        self.assertEqual(self.rendered[1][0], parts[-1][0])
        self.assertEqual(sum(p[2] for p in parts), 1)

    def test_empty_generation_is_made_again_in_full(self):
        parts = self.worker(np.zeros(0, dtype=np.float32), self.good)()
        # The other seed, and again in parts so that nobody waits for all of it.
        self.assertEqual(self.rendered, [(TEXT, False), (TEXT, True)])
        self.assertEqual(len(parts), 3)
        self.assertEqual(' '.join(p[0] for p in parts), TEXT)

    def test_two_failed_generations_use_the_checked_path(self):
        nothing = np.zeros(0, dtype=np.float32)
        parts = self.worker(nothing, nothing, self.good)()
        self.assertEqual(self.rendered, [(TEXT, False), (TEXT, True), (TEXT, False)])
        self.assertEqual([(p[0], p[2]) for p in parts], [(TEXT, True)])
        # Speech that never works is an error, not a silent reply.
        with self.assertRaises(ValueError):
            self.worker(nothing)()

    def test_stopped_reply_ends_the_generation(self):
        with self.assertRaises(ConnectionAbortedError):
            self.worker(self.good)(lambda: True)


class ContinuousBridgeTests(unittest.TestCase):
    """The bridge against a small stand-in for the voice worker."""

    def setUp(self):
        test = self
        self.reply = []
        self.closed = threading.Event()
        class Handler(BaseHTTPRequestHandler):
            def do_POST(self):
                body = json.loads(self.rfile.read(int(self.headers['Content-Length'])))
                test.requests.append((self.path, body))
                self.send_response(200); self.end_headers()
                try:
                    for line in test.reply:
                        if callable(line): line = line()
                        self.wfile.write(line); self.wfile.flush()
                except OSError:
                    test.closed.set()
            def log_message(self, *args): pass
        self.requests = []
        self.server = ThreadingHTTPServer(('127.0.0.1', 0), Handler)
        threading.Thread(target=self.server.serve_forever, daemon=True).start()
        config = json.loads((ROOT / 'services/config.example.json').read_text())
        config.update(tts_provider='higgs', higgs_continuous_streaming=True, lip_sync_provider='audio_envelope',
            conversation_language='cnr', speech_cache_enabled=False, recorded_speech_enabled=False,
            higgs_url=f'http://127.0.0.1:{self.server.server_port}/synthesize')
        self.bridge = Bridge(config)

    def tearDown(self):
        self.server.shutdown(); self.server.server_close()

    def line(self, text, seconds, final):
        return json.dumps(dict(text=text, audio=base64.b64encode(wav(np.concatenate([quiet(.2), tone(seconds)]))).decode(),
            final=final)).encode() + b'\n'

    def speak(self):
        key = self.bridge.new_session('nikola-bereavement')['session_id']
        self.bridge.generate = lambda *a, **k: [dict(text='Prva rečenica. Druga rečenica.', emotion='angry', intensity=.6)]
        turn = self.bridge.start_stream(key, 'Kako ste?')['turn_id']
        for _ in range(500):
            status = self.bridge.poll_stream(key, turn)
            if status['done']: break
            threading.Event().wait(.02)
        return key, turn, status

    def test_parts_become_ordered_segments_and_enter_history(self):
        self.reply = [self.line('Prva rečenica.', 1, False), self.line('Druga rečenica.', 1.2, True)]
        key, turn, status = self.speak()
        self.assertIsNone(status['error'])
        self.assertEqual([s['text'] for s in status['segments']], ['Prva rečenica.', 'Druga rečenica.'])
        self.assertEqual([p for p, _ in self.requests], ['/synthesize_stream'])
        # The whole beat was requested once, not sentence by sentence.
        self.assertEqual(self.requests[0][1]['segment']['text'], 'Prva rečenica. Druga rečenica.')
        self.assertAlmostEqual(status['segments'][1]['audio_duration_seconds'], 1.4 - JOIN, places=2)
        self.bridge.finish_stream(key, turn, 2)
        self.assertIn('Druga rečenica.', json.dumps(json.loads(self.bridge.sessions[key].history[-1]['content']), ensure_ascii=False))

    def test_failure_after_the_first_part_keeps_what_was_ready(self):
        self.reply = [self.line('Prva rečenica.', 1, False), b'{"error":"Higgs generation failed: RuntimeError"}\n']
        _, _, status = self.speak()
        self.assertEqual([s['text'] for s in status['segments']], ['Prva rečenica.'])
        self.assertTrue(status['error'])

    def test_cut_connection_is_an_error_not_a_complete_reply(self):
        self.reply = [self.line('Prva rečenica.', 1, False)]
        _, _, status = self.speak()
        self.assertTrue(status['error'])

    def test_whole_reply_endpoint_is_used_when_the_setting_is_off(self):
        self.bridge.config['higgs_continuous_streaming'] = False
        self.reply = [wav(tone(1))]
        _, _, status = self.speak()
        self.assertIsNone(status['error'])
        self.assertEqual([p for p, _ in self.requests], ['/synthesize'])


if __name__ == '__main__':
    unittest.main()
