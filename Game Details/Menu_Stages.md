# Menu Stages

A **stage** is a small set of blocks shown behind a menu, with its own sun, sky and camera view. Character Creation uses one: the character stands on planks in front of a ruined Stone Brick wall. Stages only exist on the Client.

To make or change one, see [add_new_menu_stage.md](../SOPs/add_new_menu_stage.md).

## How it works

```
Loader scene   MenuStageLoader reads and checks every stage of STAGE_LIST
Menu scene     MenuManager.ChangeMenu -> MenuStageHandler.Show(menu.GetStage()) -> menu.Enable()
```

| Class | What it does |
|---|---|
| `MenuStageProfile` | The data of a stage, read from `Resources/UI/Stages/<codename>.json` |
| `MenuStageLoader` | Loads the stages and logs `[Menu Stage <codename>]` errors for wrong values |
| `MenuStage` | One built stage: places the blocks, calculates the light and builds the mesh |
| `MenuStageHandler` | In the Menu scene. Shows and hides stages, and owns the sun, the volume and the camera view |

- **Which stage a menu shows** is the `Stage` field of the menu's Inspector (`Menu.stage`). Empty shows none. Two menus with the same stage keep it on screen when going from one to the other.
- **Building:** the first time a stage is shown, its chunk is built in that same frame, by the same light code and `ChunkBuildSlot` as the chunks of the world. After that it's only turned on and off, until the Menu scene closes.
- **`IChunkProvider`** is how the chunk pipeline asks for the chunks around the one it builds. `ChunkLoader` implements it in game. `MenuStage` implements it with its chunk and one chunk of air, which stands for all 8 neighbors.
- **Scale and place:** 1 unit is 1 block, and the chunk is in the Surface layer, so its blocks start at height 768 in the scene. `MenuStage.ToScene` converts stage positions.

## Camera

There is a single camera, the menu's. The menus' canvases are Screen Space - Camera, 1 unit in front of it, so they follow it and stay in front of the stage. Nothing in a stage can be closer than that.

`FrameCamera` moves the camera sideways until the target is drawn at `targetScreen`. It's calculated from the aspect ratio, and again when the window changes, so the character stays beside the panel on any monitor. Hiding the stage puts the camera back where the scene has it.

**Views** are closer looks at the actor, in the optional `views` of the stage. `MenuStageHandler.SetView(name)` moves the camera to one smoothly, and to its normal place if the stage has no view with that name. Character Creation asks for the view of the open part (`face`, `footgear`...).

## Light

- The colors of the sky and the color and brightness of the sun come from an **ambient profile**, like in game. The stage places the sun itself, so it can light the character from the front.
- The stage's volume only overrides the sky tints and the shadow distance. **Exposure and color grading are the Menu scene's** (`MenuVolume`), because they are drawn over the UI too: changing them for a stage would change the colors of the menu.
- The size of the sun's shadow map follows the Shadows option.
- Voxel light globals outlive the Game scene. `ShaderLoader.ResetVoxelGlobals` clears them when a stage is shown, or a player who left the game inside a cave would see that cave's light in the menu. A new global of the voxel shaders must be reset there.

## Limits

- One chunk per stage.
- No Foliage (grass blades) and no Animated Objects: their renderers need a game session. The loader refuses them.
- No fire, particles or realtime lights. Blocks that give light only give their voxel light.
- `CharacterBuilderMenu` turns the character to -Z in the scene, so it only faces cameras with `yaw` 0.
