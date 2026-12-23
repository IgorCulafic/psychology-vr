# Faster replies: the "RTX 4090 fast" profile

22 December 2026. The wait before a client answers comes almost entirely from the AI
models, not from the game's graphics. This page describes an optional profile that
shortens it. The existing profiles are unchanged and the default is still **RTX 4090**.

## Turn it on

1. Close the game.
2. Run **Hardware Profiles.cmd** and choose **2**. Your previous settings are backed up.
3. Start the game as usual. The first start may download Gemma QAT Q4 (6.5 GB) if the PC
   does not have it.

To go back, run **Hardware Profiles.cmd** again and choose **1**.

## Result on a real RTX 4090

i9-14900KF, RTX 4090 24 GB, SteamVR open, game closed. New replies, with saved speech
switched off. The time is from the student's finished sentence, as text, until the first speech
is ready to play.

| Settings | Replies | Median | Range |
|---|---:|---:|---:|
| As installed on that PC: Gemma Q4 with 32 layers on the GPU | 4 | 34.1 s | 28.9-87.7 s |
| RTX 4090 fast, speech made sentence by sentence (until 23 December) | 12 | 5.9 s | 4.6-6.6 s |
| RTX 4090 fast, speech in one go (now) | 32 | **5.3 s** | 4.2-11.3 s |

The 11.3-second reply was a dialogue answer that took 7.8 s instead of about 3.5 s. This happened
about once in 30 replies, with speech playing no part in it.

Speech recognition comes on top: a 6-second recording took 5.4 s before and 3.0 s now.

### In the game itself

Version 0.7 on the RTX 5090 PC, two 2400 x 2400 views, no headset, with speech recognition
running during part of the test. The first words were heard after 6.2-8.7 s over six replies.
95% of frames took 11.2 ms or less, with the game capped at 90 frames per second. An earlier run
had one 20-second reply, caused by a lip-sync stall; the lip-sync change below was made for it.

## What changed

| Change | Effect | Applies to |
|---|---|---|
| Whole dialogue model on the GPU (Gemma QAT Q4, all layers) | Text on the 4090: 14.9 s to 3.2 s | Fast profile |
| Recorded voice step (`higgs_graph_decode`) | Voice steps on the RTX 5090 PC: about 21 to 71 per second; 25 are needed for real time | Fast profile |
| The whole reply is spoken in one go and handed over at its pauses (`higgs_continuous_streaming`) | First words sooner, with the approved flow; see below | Fast profile |
| Full speed for hidden programs (`request_full_speed`) | Windows no longer slows the AI programs down | Fast profile |
| Lip sync limited to 5 s (`lip_sync_timeout_seconds`) | One stall of 10.7 s was seen while the PC was busy; the mouth then follows the loudness of the voice for that clip | Fast profile |
| Unused GPU memory returned after each clip (`higgs_release_unused_vram`) | About 1 GB less GPU memory, no slower | Fast profile |
| Clips that never end are stopped early | Avoids the longest waits; see below | All cloned-voice profiles |

### One performance, handed over in parts

The first version of this profile made every sentence separately. The voice started afresh each
time, and the pitch jumped: people heard it as a different voice after each sentence. Now the
model speaks the whole reply once. While it is still speaking, `services/speech_stream.py`
finds pauses in the finished audio and hands over the part before each pause.

| 12 replies, 36 sentence changes | Whole reply | Sentence by sentence | One go, in parts |
|---|---:|---:|---:|
| Pitch rise at a new sentence, semitones | 1.93 | 3.11 | 1.94 |
| Pause between sentences | 0.57 s | 0.36 s | 0.57 s |
| Difference in tone between sentences | 34.3 | 40.4 | 34.3 |

- The parts joined together are the same audio as the whole reply. Only loud peaks differ: they are
  lowered on their own instead of turning the whole reply down.
- Late parts on the 4090: 4 of 84 joins waited more than 0.3 s, at most 1.1 s. Sentence by sentence
  it was 4 of 14, at most 1.7 s. A slow moment on the PC can still cause a longer wait.
- The game adds about 0.1 s of silence when it starts the next clip. The same amount is taken out
  of the pause before that clip.
- The worker does not know exactly which words a part contains. It judges from the pauses, the
  punctuation and the speaking speed. On 32 replies it had not been tuned on, about 1 join in 10 put some words,
  usually one to six, in the neighbouring part. The speech is right; the subtitle changes early or late,
  and the record of an interrupted reply can be wrong by those words.
- If the voice falls silent for 2.4 s in the middle, the parts already handed over stay and only the
  missing words are made again.
- Only the recorded voice step (below) is fast enough for this to help much.

### Recorded voice step

The voice model makes speech in small steps, 25 for each second of audio. Every step used to
send thousands of small commands from the processor, and the graphics card was idle about
70% of the time. `services/higgs_graph.py` records one step at startup (a CUDA graph) and
replays it. The weights, BF16 precision and sampling are the same.

- In full precision, the recorded and ordinary steps agree to 0.00006 and always choose the same
  sound. In BF16, rounding differs slightly, so a clip can differ in length or intonation.
- Eight lines read back by Whisper: 7 of 64 words wrong with the recorded step, 8 of 64 with
  the ordinary one.
- If recording fails, the log shows `graph_decode_unavailable` and the ordinary method is used.

### Clips that never end

The voice model sometimes misses its ending and continues in silence until the 36-second limit.
The clip was then rejected and made again. In one real session on the 4090, this caused waits
of 55 and 82 seconds for the voice alone. A clip is now stopped once it is far longer than its text could need:
3 seconds plus 0.2 seconds per character, where the slowest normal clip measured needed 0.107.
In a separate test of 96 clips per method, neither the ordinary nor the recorded step did this.

## Still to check

- **Listen to all four clients** in the game. To wait for each whole reply instead, choose **12** in
  **Optimization Settings.cmd**; **14** returns to this method.
- **Replies that change mood halfway.** The second mood uses another recording of the same person,
  so a change of voice there is expected. It has not been measured.
- **Montenegrin quality of Q4 compared with Q8**, judged by a fluent speaker.
- **A session in the headset on the 4090. Memory will be tight.** The AI programs and
  desktop used 19.7 GB there. On the RTX 5090 PC the game added up to 4.1 GB at 2400 x 2400 per
  eye in a test that keeps more picture buffers than a headset is likely to. Together that is at most about
  23.8 of 24.0 GB. If replies become slow only while the headset is
  on, lower the headset resolution and close other programs first.
