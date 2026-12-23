# Improvement plan for v0.7

Written 22 December 2026, on branch `improve/v0.7` (from GitHub `main`, v0.6.2).

## Which engine

**Decision: stay on Unity.** The things that looked wrong in the game come from
our own code and settings, not from Unity, and they can all be fixed there.

| | Unity (now) | Unreal 5.8 | HTML / WebXR | Own engine |
|---|---|---|---|---|
| PC VR through Quest Link | Works | Works, untested with our app | Works through a desktop browser | Has to be written on OpenXR |
| Our MetaHumans | Working, with recorded faces, tears and clothes | Best quality, but the bodies, faces and clothes must be set up again | Every character must be converted and the face system rewritten | Same, plus a renderer |
| Baked room lighting | Working | Good | Possible, more manual work | Has to be written |
| AI services | Working | Basic connection already made in `unreal/` | Easy (HTTP), but the service blocks browser requests today | Easy |
| GPU memory next to the AI models | Fits, with little to spare | Usually needs more | Similar or less | Depends on us |
| What we would redo | Nothing | Movement, contact, tears, menu, name entry, logs, player hands | Nearly all 5,800 lines of game code | Everything |

- **Unreal** is the only switch that could look better. We already have a partial
  port, and it is missing most of the character work. It makes sense only if photo
  realism becomes the main goal and there are months for it.
- **HTML** is good for reaching people without an install. The AI still needs a PC
  with a large GPU, so a web version would not remove the install here.
- **No engine** means writing VR rendering, animation and physics ourselves, with
  no benefit for the students.

## What was wrong

1. **Movement.** Nods, looking away, wincing and wiping tears were sent to code that
   looks for the old character's bone names. On the MetaHumans it found none and did
   nothing. Eye contact was switched off for them. Only Ivan had body gestures. The
   recorded angry, crying and afraid faces repeated without a pause.
2. **Picture.** Edge smoothing (MSAA) was off, which shimmers in a headset. Shadow
   detail was spread over 50 m in a 6 m room. The walls were almost black.
3. **Room.** Few objects, three identical pictures, flat untextured rug and curtains,
   an empty grey window. Nothing could be picked up.
4. **Notes.** There was a notebook on the desk, but no way to write in it.
5. **Menu.** Eight pages, with technical switches next to everyday ones.

## Work

- [x] **1. Movement.** The model's chosen gestures work on all four characters. Eye
  contact, listening nods, glances away, and gestures for Alex, Nikola and Stefan.
  Pauses between gestures and recorded faces. One setting: Calm / Natural / Lively.
- [x] **2. Room and light.** New floor, wall and rug textures, a window with a garden and
  daylight, bookcase, floor lamp, clock, radiator and different pictures. All of it is
  generated when the room loads, in about 1.5 seconds. Edge smoothing and tighter shadows.
- [x] **3. Objects to hold.** Mug, ball, book, sand timer, clipboard and pen.
- [x] **4. Notes.** Written, dictated or typed, and saved with the session log.
- [x] **5. Menu.** Session, Clients, Notes, Settings. Technical options are under Advanced.
- [x] **6. Walking in and out.** A real doorway with a hallway behind it. Clients walk in and sit
  down before they speak, and walk out when the session ends in anger or fear.

- [x] **7. Light, skin and graphics settings.** A new light bake that includes all the furniture, with soft
  shadows and brighter daylight. New skin and eye shading, folds on the shirts, and a Graphics
  page with four presets. See [graphics settings](GRAPHICS_SETTINGS.md).

Not done:

- **Curtain and chair fabric** still use the old surfaces.
- **Recorded walking.** The walk is calculated, not motion-captured, so it is a little plainer
  than an actor's.

## Checks

| Check | Result |
|---|---|
| Local service tests | 241 run, none failed |
| Unity editor tests | 22 passed |
| Coming in and leaving: Alex, Nikola, Stefan, Ivan (`--walk-check`) | Passed; planted feet slide less than 1 mm |
| A whole conversation that ends in a walk-out, then a new one (`--walk-conversation-check`) | Passed |
| Movement, 54 s each: Alex, Nikola, Stefan, Ivan | Passed |
| Objects, notes and menu (`--interaction-check`) | Passed |
| Menu, descriptions, name prompt, room, colour styles, skin and player hands | Passed |
| Drawing load at 2600 x 2600 per eye, RTX 5090 | 11.1 ms per frame before and after; GPU use 32% to 34%, memory +134 MB. Measured before step 7 |
| Memory after step 7 | Graphics memory unchanged (909 to 913 MB); main memory about 480 MB lower. One run each |
| Frame rate after step 7, High, 2600 x 2600 per eye, RTX 5090 | Both versions usually hold the 90 per second target. GPU use in the quieter runs: 41% to 43% before, 41% to 48% after. Approximate: other programs were using the card, and disturbed runs of both versions reached 85% or more |
| Low and Ultra in the same test | GPU use 28% and 52%, one run each. The test fixes resolution and edge smoothing, so the real difference is larger |

Needs a person with the headset: comfort, reach, controller feel, writing by hand,
dictating a note with the real speech service, and a steady frame rate on the
university RTX 4090.
