"""Record one Higgs decode step as a CUDA graph and replay it for every frame.

The ordinary loop launches several thousand small GPU operations per frame from
Python, so the processor, not the graphics card, sets the speed. Here the
transformer step is recorded once; each later frame is a single launch.

Weights, BF16 precision, reference handling, stopping rules and the sampler are
unchanged. Sampling still runs in the pinned port, outside the recording, so the
seeded random stream is used in the same order. Attention runs over a fixed-size
masked cache instead of a growing one, which can alter the last bits of a logit
and therefore, occasionally, a sampled code.
"""
import time

from higgs_decode import HiggsDecoder


class GraphStep:
    """A fixed-size key/value cache and the recorded single-frame step over it."""

    def __init__(self, model, capacity):
        import torch
        from transformers import StaticCache
        layers = getattr(model.model.config, 'layer_types', None) or ['full_attention']
        if set(layers) != {'full_attention'}:
            raise ValueError('Graph decoding needs ordinary full attention in every layer')
        self.model = model
        self.capacity = capacity
        self.slots = torch.arange(capacity, device=model.device)
        self.cache = StaticCache(config=model.model.config, max_cache_len=capacity)
        self.codes = torch.zeros(model.num_codebooks, dtype=torch.long, device=model.device)
        self.position = torch.zeros(1, dtype=torch.long, device=model.device)
        self.dtype = model.audio_embedding.weight.dtype
        self.prefill(torch.zeros(1, 8, model.audio_embedding.weight.shape[1],
                                 dtype=self.dtype, device=model.device))
        # Warm up kernels and library workspaces on a side stream before the
        # recording, as the PyTorch CUDA graph notes require.
        stream = torch.cuda.Stream()
        stream.wait_stream(torch.cuda.current_stream())
        with torch.cuda.stream(stream):
            for _ in range(3):
                self._step()
        torch.cuda.current_stream().wait_stream(stream)
        torch.cuda.synchronize()
        self.graph = torch.cuda.CUDAGraph()
        with torch.cuda.graph(self.graph, stream=stream):
            self.logits = self._step()

    def _forward(self, embeds, positions):
        # An explicit mask hides the unused part of the fixed-size cache.
        mask = (self.slots[None, :] <= positions[:, None])[None, None]
        return self.model.model(inputs_embeds=embeds, attention_mask={'full_attention': mask},
            position_ids=positions[None], past_key_values=self.cache, use_cache=True).last_hidden_state

    def _step(self):
        embeds = self.model.audio_embedding(self.codes[None])[:, None].to(self.dtype)
        hidden = self._forward(embeds, self.position)
        self.position.add_(1)
        return self.model.audio_head(hidden[:, -1]).float()[0]

    def prefill(self, embeds):
        """Start a clip. Stale entries are masked now and overwritten before use."""
        length = embeds.shape[1]
        for layer in self.cache.layers:
            if layer.is_initialized:
                layer.cumulative_length.zero_()
        hidden = self._forward(embeds, self.slots[:length])
        self.position.fill_(length)
        return self.model.audio_head(hidden[:, -1]).float()[0]

    def advance(self, codes):
        # The logits tensor is overwritten by the next replay.
        self.codes.copy_(codes)
        self.graph.replay()
        return self.logits


class HiggsGraphDecoder(HiggsDecoder):
    """Drop-in decoder; clips that do not fit the fixed cache use the normal loop."""

    def __init__(self, model, capacity=2048):
        super().__init__(model)
        import torch
        if isinstance(capacity, bool) or not isinstance(capacity, int) or not 1024 <= capacity <= 8192:
            raise ValueError('higgs_graph_cache_tokens must be 1024-8192')
        self.capacity = capacity
        with torch.inference_mode():
            self.step = GraphStep(model, capacity)

    def generate(self, text, tokenizer, *, reference_codes=None, reference_text=None,
                 max_new_tokens=900, temperature=1., top_p=None, top_k=None, progress=None):
        import torch
        model, port = self.model, self.port
        start = time.perf_counter()
        with torch.inference_mode():
            delayed = (None if reference_codes is None else
                       port.apply_delay_pattern(reference_codes.to(torch.long)))
            prompt = model._build_prompt_ids(tokenizer, text,
                num_ref_tokens=0 if delayed is None else delayed.shape[0],
                reference_text=reference_text)
            if len(prompt) + max_new_tokens > self.capacity:
                audio = super().generate(text, tokenizer, reference_codes=reference_codes,
                    reference_text=reference_text, max_new_tokens=max_new_tokens,
                    temperature=temperature, top_p=top_p, top_k=top_k, progress=progress)
                self.last_metrics['graph'] = False
                return audio
            logits = self.step.prefill(model._prefill_embeds(prompt, delayed).to(self.step.dtype))
            state = port._SamplerState(num_codebooks=model.num_codebooks)
            rows = []
            torch.cuda.synchronize(model.device)
            prefill_end = time.perf_counter()
            for _ in range(max_new_tokens):
                codes = port._sampler_step(logits, state,
                    temperature=temperature, top_p=top_p, top_k=top_k)
                if state.generation_done:
                    break
                rows.append(codes)
                if progress is not None and progress(rows) is False:
                    break
                logits = self.step.advance(codes)
            torch.cuda.synchronize(model.device)
            decode_end = time.perf_counter()
            if len(rows) < model.num_codebooks:
                audio = torch.zeros(0, dtype=torch.float32)
            else:
                audio = model._decode_codes(port.reverse_delay_pattern(torch.stack(rows)))
            self.last_metrics = dict(frames=len(rows), stopped=bool(state.generation_done), graph=True,
                prefill_seconds=round(prefill_end-start, 4),
                decode_seconds=round(decode_end-prefill_end, 4),
                codec_seconds=round(time.perf_counter()-decode_end, 4))
            return audio
