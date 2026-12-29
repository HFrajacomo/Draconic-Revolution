# [SOP] Adding a New Menu Stage

## Overview

A **stage** is a set of blocks shown behind a menu, with its own sun, sky and camera view. How it works is in [Menu_Stages.md](../Game%20Details/Menu_Stages.md). Stages only exist on the Client.

---

## Adding a stage

### Step 1: Create its file

Copy a stage of `Assets/Resources/UI/Stages/` to `<codename>.json` in the same folder. Every field has a comment that says what it does.

- `BASE_CharacterCreation`: one chunk, with every block placed by hand.
- `BASE_Menu_Plains`: 3x3 chunks of land under the sky. `BASE_Menu_Hell_Plains` also has a liquid, and `BASE_Menu_Caverns` a ceiling and torches.

**For the Main Menu**, name it `BASE_Menu_<Biome>` and write the codename of the biome in `biome`. A biome can only have one stage.

### Step 2: Make the land

Each part is placed over the ones before it: `terrain`, `liquid`, `ceiling`, `structures`, `blocks` and `grass`. Leave out the ones you don't need.

- `size` is in chunks, from 1x1 to 5x5. x and z go from 0 to 16 * size - 1, and y from 0 to 63.
- `blocks` is a list of boxes, placed in order. Fill the big parts first, then carve and decorate with smaller boxes.
- Put a `flats` under the character, so the ground there is always level.
- Blocks are centered on whole numbers, so something standing on a block at y 0 is at y 0.5.
- `BASE_Air` removes blocks.
- Animated Objects can't be used, and grass blades only come from `grass`.

See it in the browser while you change it: run `python DevScripts/MenuStages/pack_menu_stages.py` after each change. The blocks and the camera are exact. The light, sky, fog and flames are only close to the game's.

### Step 3: Frame it

- `target` is the point to look at, and `targetScreen` is where it's drawn. Use it to keep the subject away from the menu's panels.
- `distance` must be more than 1.
- Make sure the edge of the stage never shows: walls, hills or the `rim` behind the subject should be taller than the camera. The fog is the one of the game, and doesn't hide it.
- In the Main Menu, the options cover the right third of the screen.
- A stage with the character needs `yaw` 0, since the character always faces -Z.
- `views` are optional closer looks at the character, for menus that ask for them. In Character Creation, name them after the parts: `face`, `hair`, `headgear`, `clothes`, `legs` or `footgear`.

### Step 4: Light it

The sky, sun, fog and color grading are the ones the biome has in a world, so there is nothing to tune. Stages have no moon. In `light`:

- `time` is the minute of the day. 600 (10:00), the one of every stage, lights the character from the front, with the day colors of the sky. Before 06:00 the sky has its sunrise colors, and from 18:00 on the sun sets in front of the camera, with the character against the light.
- `height` is how high the character's feet would be in a world, from the bottom of the layer. The sea is at 60 on the Surface, and the lava of Hell at 136. It sets how dense the fog is: lower is denser.
- `shadowDistance` should reach the end of the land that is seen.
- `ambience` is only for stages without a `biome`.

For caves, Hell and the Core, set the `layer`. No sky light comes in there, so the light must come from blocks that give it in the game: `BASE_Torch`, `BASE_Lava` and `BASE_Sunstone`. Never add other lights.

- Place torches in `blocks`. Their `state` is the side where the block that holds them is: 0 X+, 1 Z-, 2 X-, 3 Z+. A wall that faces the camera needs 3.
- Put torches 1 or 2 blocks away from the character, at both sides, or it will be black. The stages of caves hang them on two posts of rock.
- A torch only lights the 11 blocks around it, so a cave needs about 12 of them.

### Step 5: Register it

Add the codename to `Assets/Resources/UI/Stages/STAGE_LIST.txt`.

### Step 6: Give it to a menu

Stages with a `biome` skip this step: the Main Menu finds them by itself.

In the Menu scene, write the codename in the **Stage** field of the menu's component, and set the **Render Mode** of its Canvas to Screen Space - Overlay, or the color grading of the biome will change the colors of the menu. If the menu has an opaque `BackGround` image, turn it off, or it will cover the stage.

---

## Testing

1. Play from the `Loader` scene. Wrong values are logged as `[Menu Stage <codename>]`.
2. Open the menu, and change the Game view to 16:10 and 21:9 to check the framing.
3. Go to another menu and come back.
4. For the stage of a biome, write the biome's codename in `biome` of `%APPDATA%/DraconicRevolution/last_session.json` and start the game. The file exists after leaving a world once.

A new Client build is needed. The Server doesn't use stages.
