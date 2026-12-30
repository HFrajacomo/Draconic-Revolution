# UI Sounds

The buttons of the Menu scene make a sound: `ui_back` for the ones that go back, cancel or say no, and `ui_confirm` for all the others, for tabs and for checkboxes. Text fields and sliders are silent on purpose, and so are buttons that do nothing when clicked, like a dimmed arrow of Options.

The scene also has music: the theme of the game, in loop (see [Menu music](#menu-music)).

## Data

- **`Resources/Audio/UI_SOUNDS.json`**: the two sounds, their volumes and `backButtons`, the names of the objects that use `backSound`. Also the song of the menu, its volume and its fade time. Every parameter is explained in the file.
- **`Resources/Audio/SOUNDS_LIST.json`**: each click sound is a normal `SFX_CLIP`, and the song is a `MUSIC_CLIP`.
- **Files**: the clicks are in `StreamingAssets/Audio/sfx_clip/`. They're synthesized, without recordings. The song is in `StreamingAssets/Audio/music_clip/`.

The clicks follow the 2D SFX slider. Like the other volumes, it acts when Options is saved.

## How it works

1. `MenuManager.Start` calls `UIClickSound.AddToScene`, which loads both clips and adds a `UIClickSound` to every `Toggle`, to every `Button` whose On Click () calls something, and to the images that work as buttons (an `EventTrigger` with a Pointer Click). Hidden menus are included.
2. The options of a `Dropdown`, if a menu has one, are created later, but they're copies of an object of the scene, so they come with the component.
3. Buttons that get their action from code (`onClick.AddListener`), like everything in the menus built in code (`CreationOption`, tabs, checks), get it with `UIClickSound.AddTo`, because Unity can't tell that they have an action.
4. A left click, Enter or a gamepad button on it plays the sound with `AudioTrackSFX2D`. Disabled buttons are silent.

It doesn't use `onValueChanged`, because the menus also change toggles from code when they open.

**A new button** needs nothing if its action is set in the Inspector. If its action comes from code, call `UIClickSound.AddTo(button.gameObject)` next to the `AddListener`. If it goes back, give its object one of the names in `backButtons`, or add its name there.

**Entering a world:** the Blank scene has no camera, so `Redirector` adds an `AudioListener` to it. Without one, the sound of the last click would be cut.

## Menu music

`MenuMusic` plays `menuMusic` in loop while the Menu scene is open, whichever menu is showing.

1. `MenuManager.Start` calls `MenuMusic.Play`. The song starts as soon as its clip loads, which stays compressed in memory.
2. `MenuManager.OnDestroy` calls `MenuMusic.Stop` when the scene closes, and the song fades out in `menuMusicFadeTime` seconds. `MenuMusic` lives in the `AudioManager`'s object, which is kept between scenes, so the fade goes on in the Blank and Game scenes.
3. Coming back to the menu during the fade, like when a connection fails, brings the song back from where it is. After the fade, it starts from the beginning.

It follows the 2D Music slider while it's dragged. It has its own `AudioSource` instead of using `AudioTrackMusic2D`, so it never mixes with the biomes' music and its fade doesn't depend on the framerate.

## Cost

One pass over the Menu scene when it starts. After that, only the selected button runs a check per frame, and `MenuMusic` updates the volume of its source. It turns itself off after the fade, so it costs nothing inside a world.
