# Controls

The keys of the player's actions, picked in Options > Controls. Only the keyboard and the mouse are supported, and only the Client has them.

## Where everything is

| File | What it has |
|---|---|
| [KEYBINDS.json](../Assets/Resources/Controls/KEYBINDS.json) | The actions of the tab, in groups, and their default keys |
| [PlayerControls.inputactions](../Assets/Scripts/Controls/PlayerControls.inputactions) | The actions of the Input System, with two bindings for each one of the tab |
| `controls.cfg` | The keys the player picked, next to `config.cfg`. One line per action: `jump: <Keyboard>/space, none` |
| [KeyBinds](../Assets/Scripts/Controls/KeyBinds.cs) | Reads, changes and saves the keys, and gives them to the actions |
| [KeyNames](../Assets/Scripts/Controls/KeyNames.cs) | Which keys can be picked, and their names |
| [KeyCapture](../Assets/Scripts/Controls/KeyCapture.cs) | Waits for the next key |
| [OptionKeys](../Assets/Scripts/UI/Options/OptionKeys.cs), `KeySlot` | The row of an action in the tab, and each of its two keys |

`MainControllerManager.ApplyKeys` calls `KeyBinds.Apply` when a world opens and when Options is saved inside one. It receives the messages of the actions (`OnJump`, `OnDrop`...), except Close: [GameMenu](Game_Menu.md) listens to a copy of that action, because it must work while the player's input is off. That is the case in Settings, while dead, with the console open, and while typing in a text field of the journal (`MainControllerManager.SetTyping`). While typing, only Esc closes, even if Close has another key.

## Rules

- An action has up to two keys, and a key belongs to one action. Giving it to another one **takes it** from the first, and the menu says so. The only exception is an action with `sharesWith` in `KEYBINDS.json`, which can have the same key as the action named there, because they're never used at the same time: Serial Mining and Whole Stack, both Left Ctrl by default. An action without keys is written in the alert color, and its group gets a `!`.
- `KeyBinds` is loaded, saved and undone with `Configurations`, so Save and Cancel work like in the other tabs.
- In `controls.cfg`, an action without a line, or with a key that doesn't exist, uses its default key, unless another action has it.
- **Esc** cancels picking a key, so only Close, which has it by default, can use it.
- The Debug group is only shown in Debug Mode. Its actions and the `fixedBinds` (Numpad 1, 7 and 9) do nothing outside it.
- These aren't in the tab: the camera, the clicks inside the journal and menus, the `'` of the console, and the keys of `SkyDiagnostics`.

## Keyboard layouts

- A key is saved by its **position**, under the name it has on an American keyboard. `<Keyboard>/w` is the Z key of a French one, so the default movement is in the same place on every keyboard.
- Its name on the screen is the character it writes in the active layout of the system, and it changes when the player switches layouts. If the game's font doesn't have the character, such as a Cyrillic letter, the American one is shown.
- Keys that write nothing have a text in every language, `key.<name>`.
- AltGr also sends Left Ctrl in many layouts. `KeyCapture` waits a moment after Left Ctrl to tell them apart, but while playing AltGr still counts as both.
- Windows gives games five mouse buttons and the wheel. Other buttons work if the mouse's own software makes them send a key, such as F13 to F24.
- The Windows and media keys can't be picked.

## Held actions

Jump, Shifting (Run), Ctrl (Whole Stack) and SerialMining are **Value** actions without interactions. `PlayerInput` sends their message when the first of their keys goes down and when the last one goes up, and the handler reads `InputValue.isPressed`. A Button action only sends the first message.

Secondary Action (Use) acts when it's pressed but also shows the aim of throws while it's held, so it's a Button with `Press(behavior=2)`, which sends both messages.

## Showing a key in a text

`KeyBinds.GetKeyText(name)` gives the names of the keys of an action, such as "Left Ctrl / F", or an empty text if it has none. The description of the Serial Mining Prodigy uses it.

## Adding an action

1. Add the action to `PlayerControls.inputactions` with two bindings: its default key and an empty one. Use a Button with the Press interaction, or a Value for something held.
2. Write its `On<Action>` method in `MainControllerManager`.
3. Add it to a group of `KEYBINDS.json`, which explains every parameter. A group fits 11 actions.
4. Add `options.controls.<name>` and `options.controls.<name>.description` to `ui.json` in every language.

Unity writes `PlayerControls.cs` again by itself when the asset changes.
