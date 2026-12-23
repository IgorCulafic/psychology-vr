"""Hand over a reply at its own pauses while the rest is still being made.

The voice model makes the whole reply once, so intonation and pauses are those of
the approved whole-reply delivery. Restarting it for every sentence saves the same
time, but the pitch then jumps at each sentence (docs/FASTER_REPLIES.md).

Each part is cut inside a silence. The words of a part are estimated from the
speaking rate and punctuation; they serve subtitles and playback records.
"""
import io
import math
import re
import wave

import numpy as np

BLOCKS = 100            # Loudness blocks per second.
FRAMES = 25             # Voice model frames per second.
CHECK_EVERY = 8         # Frames between looks for a pause.
CONTEXT = 25            # Earlier frames decoded again so that the join is exact.
MARGIN = .12            # The newest audio still changes when later frames arrive.
QUIET = 31              # Decibels below the loudest moment. A breath in a pause counts as quiet.
MIN_PAUSE = .20
MIN_PART = .8           # Seconds of speech.
MIN_REST = .9
CERTAIN = .8            # Below this, wait: a later pause usually settles it.
# Any real silence can be a cut. When somebody is waiting for the first words, or much is
# ready, a hesitation inside a sentence will do; the text is then divided at the likeliest word.
WAITING = 2.            # Seconds of speech ready for the first part.
BACKLOG = 3.5           # The same for a later part.
SHORT_PAUSE = .17
JOIN = .10              # Silence that the game adds between two clips (measured: .06 to .24, typically .1).
LOST_AFTER = 2.4        # Silence this long means that the model lost its way; real pauses reached 1.7 s.
_ABBREVIATION = re.compile(r'(?:\b(?:dr|prof|mr|g|br|itd|npr)|\b[A-ZČĆŽŠĐ])\.$', re.I)


def speech_weight(text):
    """Characters as spoken: digits are read out as whole words."""
    return len(text) + 6 * sum(c.isdigit() for c in text)


def break_points(text):
    """[(end index, ends a sentence)] for each place where a speaker may pause."""
    points = []
    for match in re.finditer(r'(?<=[.!?…,;:–—])["”“»)]*\s+', text):
        before = text[:match.start()]
        if _ABBREVIATION.search(before):
            continue
        points.append((match.end(), before[-1:] in '.!?…'))
    return points


def level_limit(audio, rate, ceiling=.98):
    """Lower only the loudest moments, so that every part keeps the same volume."""
    audio = np.asarray(audio, dtype=np.float32)
    size = max(1, rate // 200)
    if not len(audio) or float(np.abs(audio).max()) <= ceiling:
        return audio
    blocks = np.abs(np.pad(audio, (0, -len(audio) % size))).reshape(-1, size).max(1)
    gain = np.minimum(1., ceiling / np.maximum(blocks, 1e-8))
    # Hold the lowest neighbouring gain, then smooth it: no clicks, never above the ceiling.
    held = np.lib.stride_tricks.sliding_window_view(np.pad(gain, 4, mode='edge'), 9).min(1)
    smooth = np.convolve(np.pad(held, 2, mode='edge'), np.ones(5) / 5, mode='valid')
    centres = (np.arange(len(smooth)) + .5) * size
    result = audio * np.interp(np.arange(len(audio)), centres, smooth).astype(np.float32)
    return np.clip(result, -ceiling, ceiling)


def soften(audio, rate, start, end):
    """A few milliseconds of fade where a part was cut, in case the pause holds a breath."""
    size = min(rate // 250, len(audio) // 2)
    if size and (start or end):
        audio = np.array(audio, dtype=np.float32)
        ramp = np.linspace(0, 1, size, dtype=np.float32)
        if start:
            audio[:size] *= ramp
        if end:
            audio[-size:] *= ramp[::-1]
    return audio


def loudness(audio, rate):
    size = rate // BLOCKS
    usable = np.asarray(audio, dtype=np.float32)[:len(audio) // size * size].reshape(-1, size)
    return 20 * np.log10(np.sqrt((usable.astype(np.float64) ** 2).mean(1)) + 1e-6)


def reference_rate(text, audio, rate):
    """Spoken characters per second in a reference recording, pauses excluded."""
    level = loudness(audio, rate)
    if not len(level):
        return 16.
    seconds = float((level > max(level.max() - QUIET, -55)).sum()) / BLOCKS
    return float(np.clip(speech_weight(text) / max(seconds, .5), 9, 26))


def continuous_part(segment, text, first, final):
    """Directions for one part. The gesture belongs to the part that contains its moment."""
    whole = segment['text']
    at = max(0, whole.find(text)) if text else len(whole)
    share = max(len(text), 1) / max(len(whole), 1)
    moment = (segment['gesture_at'] - at / max(len(whole), 1)) / share
    part = dict(segment, text=text)
    if not first:
        part.update(pause_before_seconds=0., transition_seconds=max(.65, segment['transition_seconds']))
    if not final:
        part['hold_after_seconds'] = 0.
    if 0 <= moment < 1 or (final and moment >= 1):
        part['gesture_at'] = min(.85, max(0., moment))
    else:
        part.update(gesture='none', gesture_at=0.)
    return part


def trim_start(data, seconds=JOIN, keep=.04):
    """The game needs a moment to start the next clip; take that out of the pause."""
    with wave.open(io.BytesIO(data)) as source:
        settings, samples = source.getparams(), source.readframes(source.getnframes())
    values = np.frombuffer(samples, dtype='<i2').astype(np.float32) / 32768
    level = loudness(values, settings.framerate)
    sounding = np.flatnonzero(level > max(level.max() - QUIET, -55)) if len(level) else []
    quiet = sounding[0] / BLOCKS if len(sounding) else 0
    drop = round(max(0, min(seconds, quiet - keep)) * settings.framerate)
    if not drop:
        return data
    values = soften(values[drop:], settings.framerate, True, False)
    return write_wav(settings, np.round(values * 32768).clip(-32768, 32767).astype('<i2').tobytes())


def write_wav(settings, samples):
    output = io.BytesIO()
    with wave.open(output, 'wb') as target:
        target.setparams(settings)
        target.writeframes(samples)
    return output.getvalue()


def join_wavs(parts):
    samples = []
    for data in parts:
        with wave.open(io.BytesIO(data)) as source:
            settings = source.getparams()
            samples.append(source.readframes(source.getnframes()))
    return write_wav(settings, b''.join(samples))


class PauseReader:
    """After which word does each pause come?

    A pause can follow any word, but is far likelier after punctuation or before a linking
    word. All pauses so far are weighed together, over a range of speaking speeds: how well
    their positions, their lengths and the marks spoken without a pause fit the text. One odd
    pause therefore cannot shift the words of every later part.
    Figures measured on 112 replies by the four clients; see docs/FASTER_REPLIES.md.
    """
    SPEEDS = np.geomspace(10, 28, 22)
    # Chance of a pause, its median length in seconds, spread of the length.
    SENTENCE, COMMA = (.97, .54, .38), (.78, .36, .38)
    LINK, SMALL_LINK, OTHER = (.25, .29, .43), (.06, .29, .43), (.02, .29, .43)
    LINKS = frozenset('ili jer koji koja koje koju kojih kad kada kako kao'.split())
    SMALL_LINKS = frozenset('da i a ne ni samo sve o u na što šta neki neka dok ako'.split())

    def __init__(self, text, characters_per_second):
        marks = dict(break_points(text))
        self.ends, kinds = [], []
        for match in re.finditer(r'\s+(?=(\w*))', text):
            if not text[:match.start()].strip():
                continue
            end, word = match.end(), match.group(1).lower()
            self.ends.append(end)
            kinds.append(self.SENTENCE if marks.get(end) else self.COMMA if end in marks else
                         self.LINK if word in self.LINKS else self.SMALL_LINK if word in self.SMALL_LINKS else self.OTHER)
        # The end of the reply is silent too; it is never a place to cut.
        self.ends.append(len(text))
        kinds.append(self.SENTENCE)
        self.marks = {i for i, end in enumerate(self.ends) if end in marks}
        self.weights = np.array([speech_weight(text[:end]) for end in self.ends], dtype=float)
        chance, self.median, self.spread = np.array(kinds).T
        # From the start (row 0) or word j - 1 to word k: expected seconds, and the chance
        # that everything in between is spoken without a pause.
        begin = np.concatenate(([0.], self.weights))
        expected = np.maximum(self.weights[None, :] - begin[:, None], 0)[:, :, None] / self.SPEEDS + .05
        deviation = np.sqrt(.12 ** 2 + (.12 * expected) ** 2)
        silent = np.concatenate(([0.], np.cumsum(np.log(1 - chance))))
        count = len(self.ends)
        later = np.arange(count)[None, :] >= np.arange(count + 1)[:, None]
        passed = np.exp(np.minimum(silent[None, :-1] - silent[:, None], 0)) * chance * later
        self.expected, self.deviation = expected, deviation
        self.moves = passed[:, :, None] / deviation
        prior = np.log(self.SPEEDS / (5.6 * characters_per_second ** .42)) / .11
        first = np.zeros((count + 1, len(self.SPEEDS)))
        first[0] = np.exp(-prior ** 2 / 2)
        self.states = [first / first.sum()]     # One per pause, after a start state.
        self.steps = []
        self.last = 0.

    def step(self, spoken, length, unfinished):
        z = np.log(length / self.median) / self.spread
        if unfinished:
            fit = np.array([.5 * math.erfc(v / math.sqrt(2)) for v in z])
        else:
            fit = np.exp(-z * z / 2) / self.spread
        return self.moves * np.exp(-((spoken - self.last - self.expected) / self.deviation) ** 2 / 2) * fit[None, :, None]

    def extend(self, spoken, length, unfinished=False):
        """Add a pause found after `spoken` seconds of speech. An unfinished one is only returned."""
        step = self.step(spoken, length, unfinished) + 1e-30
        state = np.zeros_like(self.states[0])
        state[1:] = np.einsum('js,jks->ks', self.states[-1], step)
        state /= state.sum()
        if unfinished:
            return self.states + [state], self.steps + [step]
        self.states.append(state)
        self.steps.append(step)
        self.last = spoken
        return self.states, self.steps

    @staticmethod
    def places(states, steps, pause):
        """How likely the pause is to follow each word, given everything heard so far."""
        after = np.ones_like(states[0])
        for step in reversed(steps[pause + 1:]):
            after = np.einsum('jks,ks->js', step, after[1:])
            after /= after.max()
        chance = (states[pause + 1] * after)[1:].sum(1)
        return chance / chance.sum()


class PartCutter:
    """Follows one generation. emit(text, audio) receives each finished part."""

    def __init__(self, text, characters_per_second, rate, decode, emit):
        self.text, self.rate, self.decode, self.emit = text, rate, decode, emit
        self.reader = PauseReader(text, characters_per_second)
        self.levels = np.zeros(0)
        self.pauses = []        # (first block, last block, seconds of speech before it)
        self.read = 0           # Blocks already searched for pauses.
        self.taken = 0          # Characters already handed over.
        self.start = 0          # First sample not yet handed over.
        self.spoken = 0.        # Seconds of speech already handed over.
        self.parts = 0
        self.lost = False
        self.next_check = round(FRAMES * MIN_PART) + CHECK_EVERY

    def rest(self):
        return self.text[self.taken:]

    def frames(self, rows):
        """Called after every new frame. False stops a generation that got lost."""
        if len(rows) < self.next_check:
            return True
        self.next_check = len(rows) + CHECK_EVERY
        known = len(self.levels)
        fresh = loudness(self.window(rows, known * self.rate // BLOCKS), self.rate)
        self.levels = np.concatenate((self.levels, fresh[:max(0, len(fresh) - round(MARGIN * BLOCKS))]))
        if not len(self.levels):
            return True
        active = self.levels > max(self.levels.max() - QUIET, -55)
        sounding = np.flatnonzero(active)
        if len(active) - (sounding[-1] + 1 if len(sounding) else 0) > LOST_AFTER * BLOCKS:
            self.lost = True
            return False
        readings, pauses = self.find_pauses(active)
        while self.cut(rows, readings, pauses):
            pass
        return True

    def window(self, rows, sample):
        """Audio from a sample up to the newest frame."""
        size = self.rate // FRAMES
        first = max(0, sample // size - CONTEXT)
        return self.decode(rows[first:])[sample - first * size:]

    def find_pauses(self, active):
        edges = np.flatnonzero(np.diff(np.concatenate(([1], active[self.read:].astype(np.int8), [1])))) + self.read
        readings, pauses = (self.reader.states, self.reader.steps), self.pauses
        for begin, end in edges.reshape(-1, 2):
            length = (end - begin) / BLOCKS
            spoken = float(active[:begin].sum()) / BLOCKS
            if end == len(active):
                if spoken and length >= MIN_PAUSE + .1:
                    readings = self.reader.extend(spoken, length, unfinished=True)
                    pauses = self.pauses + [(begin, end, spoken)]
                self.read = begin
                return readings, pauses
            if spoken and length >= .15:    # Shorter silences belong to consonants.
                readings = self.reader.extend(spoken, length)
                self.pauses.append((begin, end, spoken))
        self.read = len(active)
        return readings, pauses

    def cut(self, rows, readings, pauses):
        for index, (begin, end, spoken) in enumerate(pauses):
            length = (end - begin) / BLOCKS
            ready = spoken - self.spoken
            if begin * self.rate // BLOCKS <= self.start or length < SHORT_PAUSE or ready < MIN_PART:
                continue
            chance = self.reader.places(*readings, index)
            place = int(np.argmax(chance))
            if place == len(chance) - 1:
                continue
            if not (place in self.reader.marks and chance[place] >= CERTAIN and length >= MIN_PAUSE):
                if ready < (BACKLOG if self.parts else WAITING):
                    continue
                if chance[place] < .5:
                    # Unsure: the middle of what is possible.
                    place = min(int(np.searchsorted(np.cumsum(chance), .5)), len(chance) - 2)
            end_of_text = self.reader.ends[place]
            position = self.reader.weights[place]
            if end_of_text <= self.taken or (self.reader.weights[-1] - position) / 17 < MIN_REST:
                continue
            stop = self.quietest(begin, end)
            audio = self.window(rows, self.start)[:stop - self.start]
            text = self.text[self.taken:end_of_text].strip()
            self.start, self.taken, self.spoken = stop, end_of_text, spoken
            self.parts += 1
            self.emit(text, audio)
            return True
        return False

    def quietest(self, begin, end):
        """The sample in the middle of the quietest moment of a pause.

        Silence is left after the cut where possible, for trim_start to use.
        """
        inside = self.levels[begin + 2:max(begin + (end - begin) // 2, end - round((JOIN + .04) * BLOCKS))]
        smooth = np.convolve(inside, np.ones(5) / 5, mode='same') if len(inside) >= 5 else inside
        return round((begin + 2.5 + int(np.argmin(smooth))) * self.rate / BLOCKS)

    def finish(self, audio):
        """The remaining audio of the completed clip."""
        return np.asarray(audio, dtype=np.float32)[self.start:]
