"""The optional fast RTX 4090 profile: recorded voice step, full speed, saved settings."""
import importlib.util
import json
from pathlib import Path
import subprocess
import sys
import tempfile
import time
import unittest

from alex_service import ROOT, run_helper
from full_speed import request_full_speed
from higgs_service import HiggsVoice
from speech_reuse import SpeechReuse

try:
    import torch
    CUDA = torch.cuda.is_available()
except ImportError:
    CUDA = False


class FastProfileTests(unittest.TestCase):
    def test_fast_profile_changes_only_the_intended_settings(self):
        safe = json.loads((ROOT/'services/config.rtx4090.json').read_text(encoding='utf-8-sig'))
        fast = json.loads((ROOT/'services/config.rtx4090-fast.json').read_text(encoding='utf-8-sig'))
        changed = {key: fast.get(key) for key in {*safe, *fast} if safe.get(key) != fast.get(key)}
        self.assertEqual(changed, dict(dialogue_model='gemma', llm_gpu_layers=99,
            llm_model_path='.cache/models/gemma4-12b-qat/gemma-4-12b-it-qat-q4_0.gguf',
            higgs_continuous_streaming=True, higgs_graph_decode=True, request_full_speed=True,
            higgs_release_unused_vram=True, lip_sync_timeout_seconds=5,
            hardware_profile='rtx4090-fast'))
        catalog = json.loads((ROOT/'services/dialogue-models.json').read_text(encoding='utf-8'))['models']
        self.assertEqual(next(m for m in catalog if m['id'] == 'gemma')['model_path'], fast['llm_model_path'])

    def test_speech_modes_are_exclusive_in_every_optimization_choice(self):
        spec = importlib.util.spec_from_file_location('optimization_settings', ROOT/'tools/optimization-settings.py')
        settings = importlib.util.module_from_spec(spec); spec.loader.exec_module(settings)
        for name, profile in settings.PROFILES.items():
            self.assertFalse(profile.get('higgs_sentence_streaming') and profile.get('higgs_continuous_streaming'), name)
            self.assertEqual('higgs_sentence_streaming' in profile, 'higgs_continuous_streaming' in profile, name)

    def test_recorded_step_is_refused_for_quantized_speech(self):
        with self.assertRaisesRegex(ValueError, 'BF16'):
            HiggsVoice(dict(higgs_graph_decode=True, higgs_quantization='nf4'))

    def test_saved_speech_is_not_shared_between_decoders(self):
        with tempfile.TemporaryDirectory() as folder:
            root = Path(folder)
            (root/'voices').mkdir()
            (root/'voices/reference.wav').write_bytes(b'audio')
            (root/'voices/reference.json').write_text('{"text":"words"}')
            segment = dict(text='Zdravo.', emotion='neutral')
            keys = {SpeechReuse(root, dict(tts_provider='higgs', higgs_graph_decode=value), None).key(segment)
                    for value in (False, True)}
        self.assertEqual(len(keys), 2)

    @unittest.skipUnless(sys.platform == 'win32', 'Windows scheduling request')
    def test_full_speed_request_reaches_own_and_child_processes_only(self):
        self.assertTrue(request_full_speed())
        child = subprocess.Popen([sys.executable, '-c', 'input()'], stdin=subprocess.PIPE,
                                 creationflags=subprocess.CREATE_NO_WINDOW)
        try:
            self.assertTrue(request_full_speed(child.pid))
        finally:
            child.communicate(b'\n')
        self.assertFalse(request_full_speed(0xFFFFFFF0))

    def test_helper_program_returns_output_reports_failure_and_cannot_hold_up_a_reply(self):
        for full_speed in (False, True):
            result = run_helper([sys.executable, '-X', 'utf8', '-c', 'print("\\u010dujem")'], 20, full_speed)
            self.assertEqual(result.stdout.strip(), '\u010dujem')
            with self.assertRaises(subprocess.CalledProcessError):
                run_helper([sys.executable, '-c', 'raise SystemExit(3)'], 20, full_speed)
            started = time.monotonic()
            with self.assertRaises(subprocess.TimeoutExpired):
                run_helper([sys.executable, '-c', 'import time;time.sleep(30)'], 1, full_speed)
            self.assertLess(time.monotonic()-started, 10)


@unittest.skipUnless(CUDA, 'Requires PyTorch and an NVIDIA GPU')
class RecordedStepTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        from transformers import Qwen3Config
        from transformers.models.qwen3.modeling_qwen3 import Qwen3Model
        spec = importlib.util.spec_from_file_location('higgs_graph_test_port', Path(__file__).with_name('higgs_decode.py'))
        port = importlib.util.module_from_spec(spec)
        sys.modules['higgs_graph_test_port'] = port

        class State:
            def __init__(self, num_codebooks):
                self.generation_done = False
                self.steps = 0
        cls.seen = []

        def sample(logits, state, **_):
            # Varied codes, identical for both decoders; keep the logits to compare.
            cls.seen.append(logits.clone())
            state.steps += 1
            return (logits.argmax(-1)+state.steps*7) % 32
        port._SamplerState = State
        port._sampler_step = sample
        port.apply_delay_pattern = port.reverse_delay_pattern = lambda codes: codes
        torch.manual_seed(3)

        class Embedding(torch.nn.Module):
            def __init__(self):
                super().__init__()
                self.weight = torch.nn.Parameter(torch.randn(4*32, 64))
            def forward(self, codes):
                return torch.nn.functional.embedding(codes+torch.arange(4, device=codes.device)*32, self.weight).sum(-2)

        class Tiny(torch.nn.Module):
            num_codebooks = 4
            device = torch.device('cuda')
            def __init__(self):
                super().__init__()
                self.model = Qwen3Model(Qwen3Config(vocab_size=64, hidden_size=64, intermediate_size=128,
                    num_hidden_layers=3, num_attention_heads=4, num_key_value_heads=2, head_dim=16))
                self.audio_embedding = Embedding()
            def audio_head(self, hidden):
                return torch.nn.functional.linear(hidden, self.audio_embedding.weight).reshape(-1, 4, 32)
            def _build_prompt_ids(self, tokenizer, text, **_):
                return [ord(c) % 64 for c in text]
            def _prefill_embeds(self, prompt, delayed):
                return self.model.embed_tokens(torch.tensor(prompt, device='cuda'))[None]
            def _decode_codes(self, codes):
                return codes.cpu()
        Tiny.__module__ = 'higgs_graph_test_port'
        cls.model = Tiny().cuda().eval()

    def test_recorded_step_matches_the_ordinary_loop_across_clips(self):
        from higgs_decode import HiggsDecoder
        from higgs_graph import HiggsGraphDecoder
        ordinary, recorded = HiggsDecoder(self.model), HiggsGraphDecoder(self.model, 1024)
        # A long clip first: leftovers in the reused cache must not affect a shorter one.
        for text in ('A much longer first sentence that fills more of the cache.', 'Short.', 'Another one.'):
            self.seen.clear()
            expected = ordinary.generate(text, None, max_new_tokens=60)
            actual = recorded.generate(text, None, max_new_tokens=60)
            self.assertTrue(recorded.last_metrics['graph'])
            self.assertTrue(torch.equal(expected, actual), text)
            self.assertGreater(len({tuple(row.tolist()) for row in expected}), 10)
            self.assertEqual(len(self.seen), 120)
            torch.testing.assert_close(torch.stack(self.seen[:60]), torch.stack(self.seen[60:]), atol=1e-3, rtol=1e-3)

    def test_clip_beyond_the_fixed_cache_uses_the_ordinary_loop(self):
        from higgs_graph import HiggsGraphDecoder
        recorded = HiggsGraphDecoder(self.model, 1024)
        self.assertEqual(len(recorded.generate('x'*1000, None, max_new_tokens=40)), 40)
        self.assertFalse(recorded.last_metrics['graph'])
        with self.assertRaises(ValueError):
            HiggsGraphDecoder(self.model, 100)


if __name__ == '__main__':
    unittest.main()
