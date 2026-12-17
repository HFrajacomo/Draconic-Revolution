# Admin Console

The Admin Console is a semi-transparent overlay with every log of the game and a command line. It covers 80% of the screen and works in the Menu and in the Game.

- It only opens in **Debug Mode** (Options → Admin → Debug Mode, `Configurations.DEBUG_MODE`). Turning Debug Mode off closes it.
- Typing `'` opens it. The console looks for the typed character, not a key position, so it works on any keyboard layout. It doesn't open while another input field is being typed in.
- ESC closes it.
- Logs are white, warnings are yellow and errors are red. Exceptions and asserts count as errors, and errors show their stack trace below them.
- In a **singleplayer** world it also shows the logs of the local Server, tagged `[Server]`. Multiplayer servers never send their logs.

## Classes

| Class | Role |
|---|---|
| [ConsoleLog](../Assets/Scripts/UI/Console/ConsoleLog.cs) | Captures every log of the process into a ring buffer. Static and thread-safe |
| [ConsoleLogEntry](../Assets/Scripts/UI/Console/ConsoleLogEntry.cs) | A line of the console. Also holds the `ConsoleEntryType` enum |
| [AdminConsole](../Assets/Scripts/UI/Console/AdminConsole.cs) | The overlay: opening, closing, the output rows and the command line |
| [ConsoleCommands](../Assets/Scripts/UI/Console/ConsoleCommands.cs) | Runs typed commands |
| [ServerLogForwarder](../Assets/Scripts/Networking/ServerLogForwarder.cs) | Sends the logs of a local Server to its player |

## Log capture

`ConsoleLog` hooks `Application.logMessageReceivedThreaded` before the first scene loads, because jobs and network IO threads also log. It runs in the Client and in local Servers (started with `-Local`). Dedicated Servers capture nothing. A process is a Server when its build index 1 is the Server scene, the same test `GameLoader` uses.

- It keeps the last `MAX_ENTRIES` (1000) entries. Messages and stack traces longer than `MAX_TEXT_CHARS` (4096) are cut.
- A log equal to the newest entry (same type, source, message and stack trace) only raises its repeat count, shown as `(xN)`. A log that happens every frame therefore takes a single line and doesn't push out the rest of the history. Typed commands are never merged.
- Every entry has an `id`, given when it's created, and a `sequence`, which changes whenever the entry changes. Readers call `ConsoleLog.Read(lastSequence, list)` to get everything that changed since their last read. A merged repeat comes back with the same `id`.

## The overlay

`AdminConsole` creates itself after the first scene loads (`RuntimeInitializeOnLoadMethod`), with `DontDestroyOnLoad`. It is never created in Servers or in batch mode.

- It builds its whole UI from code (uGUI and TMP) on its own Screen Space Overlay Canvas (sortingOrder 1000), so no scene or prefab holds it. The Canvas isn't part of `mainHUD` or `gameUI`, so the HUD toggle (F1) and `PlayerRaycast.HideGameUI` don't hide it.
- A full-screen invisible Image blocks clicks on the menus behind the console.
- **Output**: one `TextMeshProUGUI` row per entry, plus a row for each error's stack trace, inside a `ScrollRect`. There are at most `MAX_ROWS` (500) rows, and once they are all used the oldest row is reused. Rows have rich text and escape sequences turned off, so logs show exactly what was logged. New entries scroll the view down only if it was already at the bottom.
- **Cost**: rows are only updated while the console is open. On open, and then every frame, it reads the entries that changed. While closed, the console only checks whether `Keyboard.current` changed.
- **Command line**: a `TMP_InputField`. Enter runs the command, and Up/Down browse the last `MAX_HISTORY` (50) commands. If anything takes the focus away, it gets it back.

### Input while open

- Every active `PlayerInput` (`PlayerInput.all`) is deactivated, so typing never reaches gameplay, the hotbar, the HUD toggle or `CloseUI`. PlayerInputs that become active while the console is open (like the player's, once the world loads) are deactivated too.
- Closing reactivates them and restores the cursor and the selected UI object.
- `MainControllerManager` listens to `AdminConsole.onToggled`. On open it calls `ReleaseHeldInputs`, because button actions send no message when they are cancelled, and a key held while opening would otherwise stay held.
- `MouseLook` doesn't turn the camera while `AdminConsole.IsOpen()`.
- A scene change closes the console without restoring the old state, since the new scene sets its own cursor and the old PlayerInputs no longer exist.

## Server logs (singleplayer)

1. Right after `SENDCLIENTINFO`, a singleplayer Client (`World.isClient`) in Debug Mode sends `REQUESTSERVERLOGS`.
2. Only local Servers have a `ServerLogForwarder`, so dedicated Servers ignore the request. The forwarder subscribes the player.
3. Every `Server.LateTick`, it reads the new entries of the Server's `ConsoleLog` and sends them in `SERVERLOG` messages of up to 64 KB. The first tick includes the backlog captured since the Server started, which covers the Loader scene and world loading.
   - It sends at most 128 entries per frame and nothing while the player has more than `NET_STREAM_MAX_PENDING_BYTES` unsent.
   - Repeats of an entry already sent only send how many new repeats there are.
   - If the Server's ring buffer dropped entries before they were sent, it sends a warning with the number of dropped entries.
4. The Client adds the entries with `ConsoleLog.AddRemote`, which merges repeats the same way as local logs.

The layout of both messages is in [Networking](Networking.md#message-layouts).

## Adding commands

`ConsoleCommands.Execute(line)` receives the trimmed line and returns a `ConsoleCommandResult`. `Ok` messages are shown in white and `Fail` messages in red. For now no command exists, and every line answers "Invalid command".
