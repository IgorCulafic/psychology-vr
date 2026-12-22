# Consultation menu

The game opens with a world-space menu. **Escape** on desktop or **right B** on Quest toggles it. Mouse clicks operate it on desktop; the right-controller ray and trigger operate the same buttons in VR. The ray is visible only while the menu is open.

The menu has four places, listed on the left:

- **Session:** the current client and last reply, typing and Send on desktop, Begin or Start again, Stop reply, Save session log, Change student.
- **Clients:** choose a person and one of their situations, then start a new conversation.
- **Notes:** your private notes and the clipboard pages. See [notes and objects](NOTES_AND_OBJECTS.md).
- **Settings:** five tabs. **Sound** has speech volume, microphone and subtitles. **Comfort** has recentre, client movement (Calm, Natural or Lively), whether the client walks in and out, and the desktop window and field of view. **Look** has colour style and brightness. **Graphics** has the quality presets and each part of the picture separately; see [graphics settings](GRAPHICS_SETTINGS.md). **Advanced** holds everything used only for setup and testing: dialogue model, reconnect, character preview, appearance, room detail, bounced lighting and skin shading.

**Hide descriptions** on the Clients page enables student view. It hides backstory summaries and teaching focus, and replaces descriptive situation titles with neutral case numbers on both the Clients and Session pages. Names, ages, portraits and navigation remain available. **Show descriptions** restores the information. The preference persists between launches; it does not change the AI's profile or hide dialogue the client actually speaks.

Volume, subtitles, microphone, movement, graphics and colour choices persist between launches. An appearance chosen under Advanced applies to the next conversation started from Clients.

Opening the menu pauses speech playback and blocks new speech input; a pending model request may finish preparing a reply and waits until the menu closes to play it. Opening while recording discards that partial recording. Closing resumes paused speech. Starting a new conversation cancels pending work and clears the old history instead of resuming it. Recenter also repositions an open menu in front of the player. A trigger already held while opening must be released and pressed again to select a button.

In the room, hold **Space / right A** to record and release to send. Desktop right-mouse look is disabled while the menu is open so it does not compete with menu input. **Left X** still recenters. VR text input does not open a virtual keyboard; use voice outside the menu.

The desk console and permanent desktop options panel have been removed. Subtitles remain in the room when enabled. Provider names and the character preview are inside Settings → Advanced.

Extending the character library is documented in `../characters/README.md`.

## Verification

The menu diagnostic runs against the local bridge and captures every page. It checks desktop UI raycasting/click handling, the controller-ray collider path, appearance switching, fresh scenario starts, speech pause/resume, hidden menu after starting, and saved settings. It restores volume/subtitle preferences after its checks.

```powershell
./tools/launch.ps1 -NoGame
./unity/Builds/Windows/AlexPrototype.exe --desktop --menu-preview --capture-path D:\AI\Psychology_VR\docs\generated\menu\preview.png -logFile D:\AI\Psychology_VR\docs\generated\menu-runtime.log
./tools/stop-services.ps1
```

Output is in `docs/generated/menu/`. The controller path is simulated in this diagnostic; actual Quest 3 interaction comfort still requires a headset test.
