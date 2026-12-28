# Color Picker

The page that picks a color. Character Creation uses it for the primary and secondary colors of clothes, hair and face. It only exists on the Client.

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

Skin doesn't use it: skin only goes between the tones of the race (`ColorPickerLerp`).

## Code

| File | What it does |
|---|---|
| [ColorPicker.cs](../Assets/Scripts/UI/ColorPicker/ColorPicker.cs) | Builds the page and holds the color |
| [ColorPickerArea.cs](../Assets/Scripts/UI/ColorPicker/ColorPickerArea.cs) | Reports where the square and the bar are pressed |
| [ColorText.cs](../Assets/Scripts/UI/ColorPicker/ColorText.cs) | Writes and reads colors as text |
| [ColorPickerPreview.cs](../Assets/Scripts/UI/Util/Tools/ColorPickerPreview.cs) | The Primary and Secondary boxes of Character Creation, which open it |

- **Hue is kept apart from the color.** Greys have no hue and black has no saturation, so a picker that only kept the color would jump to red after touching them.
- **Colors have 8 bits per channel**, so the numbers shown are exactly the color. RGB and hex values are kept as typed, never calculated again from the hue, saturation and value. Colors that the picker doesn't change keep the value they had.
- **Look:** the page takes its pictures and colors from the [UI theme](../SOPs/add_new_ui_theme.md), and is built again when it's opened after the theme changed. The square and the bar are small textures drawn by code.
- **Cost:** nothing while closed. While open, only changes cost something. A new hue draws the 190x190 square again.
- **On screen, colors look a bit different** than the same hex in another program, because the Menu scene's color grading is drawn over the UI. The character gets the same grading.

## Using it in another menu

1. Add an inactive object of 960x680 to the menu, with the `ColorPicker` component.
2. Open it:

```csharp
// The key of its title, the current color, what to do with every new color and, if needed, what to do when it closes
this.picker.Open("character.appearance.primary_color", color, newColor => SetColor(newColor), OnPickerClosed);
```

3. Call `Close` when the menu closes. It does nothing if the picker isn't open.

Opening it while it's open for something else closes that first, so `onClose` is always called once for every `Open`.
