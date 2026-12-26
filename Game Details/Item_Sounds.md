# Item Sounds

A dropped item makes a sound when a player, or any other entity, picks it up.

## Data

- **`Resources/Audio/ITEM_SOUNDS.json`**: `pickupSounds`, their volume and pitch, and the settings of the player. Every parameter is explained in the file.
- **`Resources/Audio/SOUNDS_LIST.json`**: each sound is a normal `SFX_3D`, heard up to 16 blocks away (`MIDLOW`).
- **Files**: `StreamingAssets/Audio/sfx_3d/Items/`. They're synthesized by `DevScripts/Audio/make_combat_sfx.py` (`EXTRAS`), without recordings. Running it overwrites them.

They follow the 3D SFX slider.

## How it works

1. `AA_PickupItem` puts the item in the player's inventory. If anything was taken, even a part of the stack, it calls `DroppedItemAI.SendPickup(taker)`.
2. `SendPickup` sends `ITEMPICKUP` (type and code of the taker, position of the item) to the clients that have the item's chunk.
3. `ItemSoundPlayer.PlayPickup` (`cl.itemSounds`, owned by `ChunkLoader`) plays it. The local player hears its own pickups without a direction, and everyone else's come from the item.

The Server has to send it because clients only see the item being deleted, which also happens when it merges into another stack or gets old. Those are silent.

The sound starts when the item is taken, before it flies to the player (`PickupFlight`).

**Other entities:** an action that lets a monster or NPC take items only has to call `SendPickup` with that entity. Clients need nothing else.

## Cost

Nothing runs per frame. A pickup is one message of 22 bytes to the clients nearby and one AudioSource of a pool of its own (at most `maxVoices`, 8). Items an entity takes less than `minRepeatSeconds` after its last sound aren't heard.

## Check

`python DevScripts/Audio/check_item_sounds.py` checks the names, the files and the settings.
