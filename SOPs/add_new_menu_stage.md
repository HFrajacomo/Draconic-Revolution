# [SOP] Adding a New Menu Stage

## Overview

A **stage** is a set of blocks shown behind a menu, with its own sun, sky and camera view. How it works is in [Menu_Stages.md](../Game%20Details/Menu_Stages.md). Stages only exist on the Client.

---

## Adding a stage

### Step 1: Create its file

Copy `Assets/Resources/UI/Stages/BASE_CharacterCreation.json` to `<codename>.json` in the same folder. Every field has a comment that says what it does.

### Step 2: Place the blocks

`blocks` is a list of boxes, placed in order. Fill the big parts first, then carve and decorate with smaller boxes.

- A stage is one chunk: x and z from 0 to 15, y from 0 to 255.
- Blocks are centered on whole numbers, so something standing on a block at y 0 is at y 0.5.
- `BASE_Air` removes blocks.
- Grass blades and other Foliage, and Animated Objects, can't be used.

### Step 3: Frame it

- `target` is the point to look at, and `targetScreen` is where it's drawn. Use it to keep the subject away from the menu's panels.
- `distance` must be more than 1.
- Make sure the edge of the chunk never shows: walls and hills behind the subject should be taller than the camera.
- A stage with the character needs `yaw` 0, since the character always faces -Z.
- `views` are optional closer looks at the character, for menus that ask for them. In Character Creation, name them after the parts: `face`, `hair`, `headgear`, `clothes`, `legs` or `footgear`.

### Step 4: Light it

Pick an `ambience` and a `time` for the colors, then place the sun with `sunRotation`. With `yaw` 0, a direction between -60 and 60 lights the side the camera sees. A low sun makes longer shadows.

### Step 5: Register it

Add the codename to `Assets/Resources/UI/Stages/STAGE_LIST.txt`.

### Step 6: Give it to a menu

In the Menu scene, write the codename in the **Stage** field of the menu's component. If the menu has an opaque `BackGround` image, turn it off, or it will cover the stage.

---

## Testing

1. Play from the `Loader` scene. Wrong values are logged as `[Menu Stage <codename>]`.
2. Open the menu, and change the Game view to 16:10 and 21:9 to check the framing.
3. Go to another menu and come back.

A new Client build is needed. The Server doesn't use stages.
