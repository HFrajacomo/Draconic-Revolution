# Color Picker

Picks a color. Character Creation uses it for the primary and secondary colors of clothes, hair and face. It only exists on the Client.

## What it does

| Part | Use |
|---|---|
| Square | Saturation across, brightness up. The color changes while dragging |
| Bar | Hue |
| Before / Now | The color the picker was opened with, and the current one |
| Red, Green, Blue | 0 to 255 |
| Hue, Saturation, Value | 0 to 360, and 0 to 100 |
| Hex | `#RRGGBB`. Also takes every format of the table below |
| Copy, Paste | The system clipboard, so colors also go to and from other programs. **Ctrl+C** and **Ctrl+V** do the same while no field is being edited |
| Revert | Goes back to Before |
| Recent | The last 10 colors that were picked, for any part. Lost when the game closes |
| Done | Closes the picker, keeping the color |

Typed values apply on Enter, Tab (next field, or the previous one with Shift) or a click somewhere else. Numbers out of range are clamped, and a text that isn't a color is ignored.

| Colors it can read | Example |
|---|---|
| Hex, with or without `#` | `#928C46`, `928C46`, `#FFF` |
| Three numbers | `146, 140, 70` |
| CSS | `rgb(146, 140, 70)` |

Skin doesn't use it: skin only goes between the tones of the race.

## Code

| File | What it does |
|---|---|
| [ColorPicker.cs](../Assets/Scripts/UI/ColorPicker/ColorPicker.cs) | Builds the picker and holds the color |
| [ColorPickerArea.cs](../Assets/Scripts/UI/ColorPicker/ColorPickerArea.cs) | Reports where the square and the bar are pressed |
| [ColorText.cs](../Assets/Scripts/UI/ColorPicker/ColorText.cs) | Writes and reads colors as text |

- **Hue is kept apart from the color.** Greys have no hue and black has no saturation, so a picker that only kept the color would jump to red after touching them.
- **Colors have 8 bits per channel**, so the numbers shown are exactly the color. RGB and hex values are kept as typed, never calculated again from the hue, saturation and value. Colors that the picker doesn't change keep the value they had.
- **Look:** it takes its pictures and colors from the [UI theme](../SOPs/add_new_ui_theme.md) when it's created, and has no background: it's made to be over a page of the journal. The square and the bar are small textures drawn by code.
- **Cost:** nothing while closed. While open, only changes cost something. A new hue draws the 158x158 square again.
- **On screen, colors look a bit different** than the same hex in another program, because the Menu scene's color grading is drawn over the UI. The character gets the same grading.

## Using it in another menu

1. Create it on a page, where it takes 684x556 (`ColorPicker.SIZE`). It starts closed. A page that is built again after the theme changed creates another one.
2. Open it:

```csharp
this.picker = ColorPicker.Create(page, x, y);

// The key of its title, the current color, what to do with every new color and, if needed, what to do when it closes
this.picker.Open("character.appearance.primary_color", color, newColor => SetColor(newColor), OnPickerClosed);
```

3. Call `Close` when the menu closes. It does nothing if the picker isn't open.

Opening it while it's open for something else closes that first, so `onClose` is always called once for every `Open`.
