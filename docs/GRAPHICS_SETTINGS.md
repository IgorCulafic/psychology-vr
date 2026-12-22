# Graphics settings

**Settings → Graphics.** Pick a quality first. Each part can then be changed on its own; the game remembers every choice.

| | Low | Medium | High (start) | Ultra |
|---|---|---|---|---|
| Resolution | 85% | 100% | 120% | 140% |
| Edge smoothing | 2x | 4x | 4x | 8x |
| Shadows | Low | Medium | Medium | High |
| Contact shading | Off | Light | Full | Full |
| Reflections | Low | Medium | Medium | High |

- **Resolution** changes sharpness and costs the most. Lower it first if the picture stutters.
- **Edge smoothing** removes jagged and shimmering edges.
- **Shadows** sets how sharp the moving shadows of the client and objects are.
- **Contact shading** darkens the narrow gaps where things touch.
- **Reflections** sets the detail in shiny surfaces.
- **Show frame rate** displays the current speed. **Frame limit** (desktop only) is 60, 120 or none.

**Settings → Look** has brightness. **Settings → Comfort** has the desktop field of view.

## How the light works

Most of the room's light and shadow is calculated in advance and stored, so it costs almost nothing
while playing. Only the window, the sun and a soft light on the client are live, because people and
objects move through them. After changing a shape in `RoomDressing.cs` or moving furniture, run
`PsychologyVR.Editor.BounceLightingSetup.Bake` again. `PsychologyVR.Editor.GraphicsSetup.Apply`
creates the skin and eye materials and the three contact shading versions.

For checks, `--graphics 120,2,2,2,1` sets resolution, smoothing, shadows, contact shading and
reflections for one run without touching the saved choices.
