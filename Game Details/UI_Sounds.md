# UI Sounds

The buttons of the Menu scene make a sound: `ui_back` for the ones that go back, cancel or say no, and `ui_confirm` for all the others, for toggles (checkboxes, skills, religions) and for the options of dropdowns. Opening a dropdown, text fields and sliders are silent on purpose, and so are buttons that do nothing when clicked, like the tabs of Options, which open on hover.

## Data

- **`Resources/Audio/UI_SOUNDS.json`**: the two sounds, their volumes and `backButtons`, the names of the objects that use `backSound`. Every parameter is explained in the file.
- **`Resources/Audio/SOUNDS_LIST.json`**: each sound is a normal `SFX_CLIP`.
- **Files**: `StreamingAssets/Audio/sfx_clip/`. They're synthesized by `DevScripts/Audio/make_ui_sfx.py`, without recordings. Running it overwrites them.

They follow the 2D SFX slider. Like the other sliders, it acts when leaving Options.

## How it works

1. `MenuManager.Start` calls `UIClickSound.AddToScene`, which loads both clips and adds a `UIClickSound` to every `Toggle`, to every `Button` whose On Click () calls something, and to the images that work as buttons (an `EventTrigger` with a Pointer Click). Hidden menus are included.
2. The options of dropdowns are created later, but they're copies of an object of the scene, so they come with the component.
3. Buttons that get their action from code (`onClick.AddListener`), like worlds, their arrows and character items, get it with `UIClickSound.AddTo`, because Unity can't tell that they have an action.
4. A left click, Enter or a gamepad button on it plays the sound with `AudioTrackSFX2D`. Disabled buttons are silent.

It doesn't use `onValueChanged`, because the menus also change toggles from code when they open.

**A new button** needs nothing if its action is set in the Inspector. If its action comes from code, call `UIClickSound.AddTo(button.gameObject)` next to the `AddListener`. If it goes back, give its object one of the names in `backButtons`, or add its name there.

**Entering a world:** the Blank scene has no camera, so `Redirector` adds an `AudioListener` to it. Without one, the sound of the last click would be cut.

## Cost

One pass over the Menu scene when it starts. After that, only the selected button runs a check per frame.

## Check

`python DevScripts/Audio/check_ui_sounds.py` checks the names, the files, the volumes and that the `backButtons` exist.
