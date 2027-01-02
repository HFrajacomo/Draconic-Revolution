# Admin Console

The Admin Console is a semi-transparent overlay with every log of the game and a command line. It covers 80% of the screen and works in the Menu and in the Game.

- It only opens in **Debug Mode** (Options → Admin → Debug Mode, `Configurations.DEBUG_MODE`). Turning Debug Mode off closes it.
- Typing `'` opens it. The console looks for the typed character, not a key position, so it works on any keyboard layout. It doesn't open while another input field is being typed in, or while Options > Controls waits for a key.
- ESC closes it.
- Logs are white, warnings are yellow and errors are red. Exceptions and asserts count as errors, and errors show their stack trace below them.
- In a **singleplayer** world it also shows the logs of the local Server, tagged `[Server]`. Multiplayer servers never send their logs.
- While a command is typed, a box above the command line suggests commands and values with their syntax. Tab completes, and any command followed by `-h` prints its help. See [Commands](#commands).

## Classes

| Class | Role |
|---|---|
| [ConsoleLog](../Assets/Scripts/UI/Console/ConsoleLog.cs) | Captures every log of the process into a ring buffer. Static and thread-safe |
| [ConsoleLogEntry](../Assets/Scripts/UI/Console/ConsoleLogEntry.cs) | A line of the console. Also holds the `ConsoleEntryType` enum |
| [AdminConsole](../Assets/Scripts/UI/Console/AdminConsole.cs) | The overlay: opening, closing, the output rows and the command line |
| [ConsoleCommands](../Assets/Scripts/UI/Console/ConsoleCommands.cs) | Registers the commands, runs typed lines on the Client and on the Server, handles `-h`, builds suggestions and completions |
| [ConsoleCommandResult](../Assets/Scripts/UI/Console/ConsoleCommandResult.cs) | Answer of a command: `Ok`, `Fail` or `Pending` (answered later by the Server) |
| [ConsoleCommand](../Assets/Scripts/UI/Console/Commands/ConsoleCommand.cs) | Base class of every command: name, description, parameters, validation, syntax and help |
| [ConsoleParameter](../Assets/Scripts/UI/Console/Commands/ConsoleParameter.cs) | A parameter of a command: name, description, the values it suggests (fixed, or from an `optionsProvider` asked while typing) and whether it's optional |
| [ConsoleSuggestion](../Assets/Scripts/UI/Console/Commands/ConsoleSuggestion.cs) | A row of the suggestion box |
| [ServerCommandContext](../Assets/Scripts/UI/Console/Commands/ServerCommandContext.cs) | What a Server command acts on: the `Server`, its `ChunkLoader_Server` and the AccountID of the player |
| [WeatherOverride](../Assets/Scripts/Ambientation/WeatherOverride.cs) | A weather forced by `SetWeather` |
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
- **Suggestion box**: drawn over the bottom of the output, right above the command line, with up to `MAX_SUGGESTION_ROWS` (8) rows. It's recomputed only when the text changes (`onValueChanged`), so it costs nothing per frame. Its rows use rich text, which is safe because they only show command definitions, never typed text. It never blocks the mouse.
  - **Tab** accepts the selected row: the word being typed is replaced and a space is added for the next parameter. Tab characters are never typed.
  - **Up/Down** move the selection while a row can be selected. On an empty line, or on a line just taken from the history (and not edited since), they keep browsing the history.

### Input while open

- Every active `PlayerInput` (`PlayerInput.all`) is deactivated, so typing never reaches gameplay, the hotbar or the HUD toggle. The Close key has an action of its own in [GameMenu](Game_Menu.md), which ignores it while the console is open. PlayerInputs that become active while the console is open (like the player's, once the world loads) are deactivated too.
- Closing reactivates them and restores the cursor and the selected UI object.
- `MainControllerManager` listens to `AdminConsole.onToggled`. On open it calls `ReleaseHeldInputs`, so a key held while opening doesn't stay held.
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

## Commands

| Command | Runs on | What it does |
|---|---|---|
| `Help` | Client | Lists every command with its syntax. Server commands are tagged `[Server]` |
| `SetTime <HH:MM>` | Server | Moves the clock of the current day, forwards or backwards |
| `SetWeather <WeatherState>` | Server | Forces `RAINY`, `OVERCAST`, `CLOUDY2`, `CLOUDY1` or `SUNNY` for 4 in-game hours. `NATURAL` ends it early |
| `Spawn <entity> [count]` | Server | Spawns 1 to 32 MOBs (names suggested from `ENTITY_LIST`) 3 blocks in front of the player, facing them |
| `Despawn <entity\|all> [radius]` | Server | Removes the MOBs of a kind, or all of them, within `radius` blocks of the player (32 if left out, at most 1024) |
| `Entities` | Server | Prints the entity counts per type (total and awake), the dormant MOBs, the MOBs per kind and the pathfinding statistics |
| `SpawnInfo` | Server | Prints natural spawning where the player stands: region, cell, the table of each category, the border blend, populations against caps, the estimated light and the attempts of the last minute. Changes nothing |
| `Damage <amount> [type] [element]` | Server | Damages the nearest living MOB within 16 blocks through the whole damage pipeline (type TRUE and element NONE if left out). See [Combat.md](Combat.md#console) |
| `Kill` | Server | Kills the nearest MOB within 16 blocks: it falls, lies and sinks into the ground like any killed MOB |
| `Die` | Server | Kills your own player: your inventory drops, the death screen shows and you respawn at the world spawn. Fails while `God` is on |
| `Health` | Server | Prints your health and poise as the Server has them |
| `Heal [amount]` | Server | Heals you (fully if left out), also while `God` is on |
| `God` | Server | Turns your invulnerability on or off: nothing can damage you. Monsters still chase you |
| `Invulnerable` | Server | Turns the invulnerability of the nearest MOB within 16 blocks on or off |
| `SeeHitArea <true\|false>` | Server | Shows (true) or hides (false) the volume of every attack executed within 128 blocks of you, for a moment: red when it hit, yellow when it missed, white cubes on the points hit. See [Combat.md](Combat.md#console) |
| `SeeTrailPoints <true\|false>` | Client | Shows (true) or hides (false) the base-to-tip segment of every sample of every slash trail (magenta), and keeps finished trails frozen for 3 s. See [Slash_Trails.md](Slash_Trails.md#tuning-seetrailpoints) |
| `ChunkCulling <on\|off>` | Client | Turns the hiding of chunks that can't be seen on or off, and prints how many chunks are shown, only casting shadows and hidden. See [Chunk_Renderer.md](Chunk_Renderer.md#chunk-visibility) |
| `SeeHitboxes <client\|both\|off>` | Server | Shows the hitbox of every MOB (green), other player (cyan) and dropped item (yellow) as a wireframe box where your client shows them. `both` also shows where the Server has them (magenta), within 48 blocks. See [SeeHitboxes](#seehitboxes) |
| `Give <item> <quantity>` | Server | Gives you items, by codename or name. What doesn't fit in the inventory drops on the ground |
| `Set_Level <skill> <level>` | Server | Sets the level of one of your skills, from 1 to 100, and the attributes it gives |
| `Rules` | Server | Lists the world's rules (`rules.cfg`) with their values and what they do |
| `SetRule <rule> <value>` | Server | Changes a world rule and saves `rules.cfg` at once, e.g. `SetRule mobVoxelDamage false`. See [World_Save.md](World_Save.md#world-rules) |

Parameters shown as `[name]` are optional and can be left out. Command names and values are case-insensitive. Any command followed by `-h` (anywhere in the line) prints its syntax, description, every parameter with its accepted values, and the `-h` flag itself. `-h` is handled by `ConsoleCommands` for every command, so commands never implement it.

### Running a line

1. `ConsoleCommands.Execute(line)` splits the line on spaces. The first word is the command, found by `ConsoleCommands.Find`. An unknown command answers "Invalid command".
2. With `-h`, the help is printed and nothing runs.
3. `ConsoleCommand.Validate` checks the number of arguments, then the command's own `ValidateArguments`. Before that, a command can join words into one argument (`GroupArguments`), for names with spaces. A wrong line prints the error and the usage.
4. Client commands run at once in `ExecuteClient`.
5. Server commands need a world: `ChunkLoader` registers its `Client` with `ConsoleCommands.SetClient` once the player spawned, and clears it when leaving. The line is sent in `CONSOLECOMMAND` (a command can change it first in `GetServerLine`, if it has something only the Client knows) and `Execute` returns `Pending`, which prints nothing. The Server answers with `CONSOLERESULT`, which is printed when it arrives.
6. On the Server, `ConsoleCommands.ExecuteOnServer` parses and validates the line again, since a Client can't be trusted, checks the player's permission, logs `[Console] <AccountID> ran: <line>` and runs `ExecuteServer`. An exception becomes a failed result and is logged.

Successful answers are shown in white and failures in red. Answers can have many lines.

### Permissions

Debug Mode is a Client option, so Servers don't trust it. `Server.IsAdmin(accountID)` decides who may run Server commands:

- **Singleplayer** (`-Local`): always allowed.
- **Dedicated Servers**: only the AccountIDs listed in the `admins=` line of `server.cfg`, separated by commas (for example `admins=123456789,987654321`). New `server.cfg` files have an empty `admins=` line. Entries that aren't numbers are ignored with a warning. Anyone else gets "Permission denied".

### Suggestions

`ConsoleCommands.GetSuggestions(line, list)` builds the rows from the command definitions:

- **First word**: every command whose name starts with it, shown as its syntax and description. Accepting one types the name.
- **After the name**: a row with the syntax, where the parameter being typed is highlighted and described. That row can't be selected. Below it come the parameter's `options` that start with the typed word, and `-h` at the first parameter.

`ConsoleCommands.Complete(line, suggestion)` replaces the word being typed with the suggestion and adds a space. Commands whose values have spaces override `FindTyped` and `AddSuggestions`, and their suggestions replace more than one word (`typedWords`).

### SetTime

`SetTime <HH:MM>` sets the clock of the current day. The hour is 0 to 23 and the minute is 00 to 59. Going back in time stays in the same day. The answer is "Time set to HH:MM (day N)".

- **Clock vs simulation**: the jump only moves the clock. `TimeOfDay.clockShiftTicks` sums every jump and is saved in the World Data File. `TimeOfDay.GetBUDTick()` returns the simulation tick (clock ticks minus the shift), which never jumps, so pending block updates (liquids, decay) keep their remaining delays. Chunk headers save the simulation time (`TimeOfDay.SimulationHeader`), so dropped items in unloaded chunks age by the real time that passed, not by the jump.
- **Server**: `Server.JumpToTime` moves the clock, shifts an active forced weather by the same number of minutes so it keeps its remaining duration, sends `SENDGAMETIME` to every player and saves the world.
- **Clients**: `TimeOfDay` snaps its continuous clock when the synced time is more than 5 minutes away and raises `onTimeJump`. `AmbientHandler.RefreshAfterTimeJump` then resamples the weather and fog, snaps the rain, runs every ambient phase at once and commits the sky with the sun and moon, so the whole sky, light, fog, clouds and flares change in the same frame. The wind already glides through clock snaps, and the HUD clock follows by itself.

### SetWeather

`SetWeather <WeatherState>` forces a state for `WeatherOverride.DURATION_MINUTES` (240, 4 in-game hours). The answer is "Weather forced to STATE until HH:MM (day N)".

- **State**: the Server keeps one `WeatherOverride` (state, start and end in absolute world minutes) in `ChunkLoader_Server`, saves it in the World Data File and sends it in `WEATHEROVERRIDE` to every player, and to each player that joins. Expired ones are dropped when the world is saved.
- **Blending**: `WeatherCast` pulls the weather noise towards the middle of the forced state's range in the weather spline. It eases in over 10 minutes (20 real seconds), holds, and eases out over 30 minutes after the end. The sky passes through the states in between instead of snapping, and the client eases smoothly within a minute (`minuteFraction`).
- **Rain**: the forced state keeps its natural chance of rain (RAINY always rains, OVERCAST and CLOUDY2 roll their usual chances).
- **Replacing**: forcing the state already forced renews it for 4 hours without easing in again. Forcing another state eases the old one out under the new one, so the weather goes from one to the other without going back to the natural weather first. `NATURAL` ends the forced weather now and eases out.

### Spawn, Despawn and Entities

These test the [Entity AI](Entity_AI.md) and will stay useful once monsters spawn naturally.

- **Spawn**: the MOBs are spread around the point 3 blocks in front of the player. Each one is placed on the first spot of its column, from 3 blocks above the player's feet to 8 below, where its hitbox fits (no solid or liquid voxels) on ground that adds to the collider. Spots with no room are skipped, and the answer says how many.
- **Despawn**: removes the MOBs and tells every client. Dropped items and players are never removed.
- **Entities**: "awake" entities are the ones in the active lists (see [Sleeping entities](Entity_AI.md#sleeping-entities)). Path statistics are the requests started in the last tick, the requests waiting, and the totals since the Server started: paths, failures, average nodes searched and average snapshot copy time.

### Give

`Give <item> <quantity>` works like picking the items up (`PlayerAI.TakeItems`): it fills stacks of the same item, then empty slots. What is left drops where the player is, in full stacks.

- **item**: a codename (`Give BASE_Iron_Ore 10`) or a name (`Give Iron Ore 10`), in English or in the player's language. The Client sends the codename, since the Server only knows the English names. Suggestions find both, and Tab writes the codename.
- **quantity**: from 1 to 64 full stacks of the item. That's 3200 for most of them, and 64 for the ones that don't stack.
- It fails while the player is dead.

### Set_Level

`Set_Level <skill> <level>` puts a skill at the start of a level, higher or lower (`Server.SetSkillLevel`). The attributes and the bars follow, as in a level up: see [Skills.md](Skills.md#attributes). Prodigies already taken stay, even if their requirements aren't met any more. A higher level also shows the EXP panel, with the EXP between both.

### SpawnInfo

Read-only view of [natural spawning](Entity_Spawning.md), for tuning tables:

- The layer, region and spawn cell of the player, and the number of active cells.
- Near a region border (closer than `blendBlocks`), the region across it and the share of attempts that use its tables.
- Per category: the region's table and its noise values (danger, wildness), the neighbour's table near a border, the MOBs of the category in the cell against `capPerCell`, the MOBs of each capped rule against its own cap, and the attempts and spawns of the last 60 seconds.
- The light estimate at the player's feet (natural and extra) and the Server's time, as the `Light` and `TimeOfDay` conditions see them.

### SeeHitboxes

`SeeHitboxes <client|both|off>` draws each entity's `hitbox` (its definition's, a box from the middle of the feet up, which is what combat and `WalkerBody` test) as a wireframe box. Your own player isn't drawn.

- **client**: [HitboxDisplay](../Assets/Scripts/AI/HitboxDisplay.cs) rebuilds the boxes every frame from the client's `EntityHandler.GetHitboxes`, at the positions the client shows: green MOBs, cyan players, yellow dropped items. They sit exactly on the models, which is what tuning a `hitbox` against a model needs. Entities out of render distance are left out. Nothing is sent after the command.
- **both**: also the boxes where the Server has them, in magenta. [HitboxViewers](../Assets/Scripts/AI/HitboxViewers.cs) sends them in `HITBOXES` every 2 entity ticks (20 per second), at the end of the tick, so they're the positions combat tested. Only the MOBs and dropped items of the chunks within 48 blocks (in the player's layer and the two next to it) and the other players within 48 blocks are sent, at most 1024. The gap between a magenta box and its coloured one is the client's interpolation lag. The magenta boxes go away when no `HITBOXES` came for a second.
- **off**: hides everything, and the Server stops sending.

It's a Server command so dedicated Servers only allow admins. The Server keeps the `both` viewers and answers with `HITBOXVIEW`, which turns the client's display on or off. Viewers that leave the world stop watching, and the display is destroyed with the scene. Every box is drawn in one mesh of lines (one submesh per colour, one draw call) with `Resources/Materials/DebugHitArea`, the `SeeHitArea` material, so boxes show through terrain and models.

### Adding a command

1. Create a class in `Assets/Scripts/UI/Console/Commands/` that extends `ConsoleCommand`. Pass its name, description, whether it runs on the Server, and its `ConsoleParameter`s (name, description and, optionally, the values to suggest and whether it may be left out) to the base constructor. Optional parameters come after every required one.
2. Check the values of the arguments in `ValidateArguments`. The number of arguments is already checked. This runs on the Client before sending and again on the Server.
3. Implement `ExecuteClient` or `ExecuteServer` and return `ConsoleCommandResult.Ok` or `Fail`.
4. Add an instance to `ConsoleCommands.COMMANDS`.

Server commands that change the world must also tell the players: usually a `NetCode` sent to every player, plus a case in `Client.HandleReceivedMessage`.
