# Notes and desk objects

## Objects

The desk holds a mug, stress ball, book, sand timer, clipboard and pen.

| | Headset | Desktop |
|---|---|---|
| Pick up | Close the hand (grip) on the object | Hold the left mouse button |
| Put down or throw | Open the hand | Release the button |
| Move closer or further | Move the hand | Mouse wheel |
| Bring the clipboard closer | Pick it up | N |

An object that can be picked up gets brighter when the hand is close, and the
controller gives a short pulse. Objects can be passed between hands. Anything that
falls out of reach returns to its place after three seconds.

## Notes

There are three ways to take a note during a conversation:

- **Write:** pick up the pen and write on the clipboard. The trigger erases. Touch the
  arrows at the bottom of the page to turn it; there are six pages. On desktop, press N
  and write with the left mouse button; hold Shift to erase.
- **Dictate:** hold **left Y** (desktop: **B**) and speak. The client does not hear it.
- **Type:** on the Notes page of the menu, desktop only.

Notes can be taken while the client is preparing a reply. They are saved with the session log
(see [session logging](SESSION_LOGGING.md)) and never sent to the client. Handwriting
is saved about three seconds after the pen stops. A new conversation starts with an
empty clipboard.

## Check

`--interaction-check` drives simulated hands through picking up, lifting, dropping,
throwing, writing, erasing and turning the page, saves notes to the service, and takes a
picture of every menu page. It fails if any menu text does not fit.

```powershell
./unity/Builds/Windows/AlexPrototype.exe --desktop --interaction-check --capture-path D:\AI\Psychology_VR\docs\generated\interaction
```

How the grip, reach and handwriting feel still needs a headset test.
