# Menu Stages

A **stage** is a small set of blocks shown behind a menu, with its own camera view and the sky its biome has in game. Character Creation uses one: the character stands on planks in front of a ruined Stone Brick wall. The [Main Menu](Main_Menu.md) has one for each biome. Stages only exist on the Client.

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
| `MenuStageBlocks` | Makes the blocks of a stage from its data |
| `MenuStage` | One built stage: its chunks, their light and meshes, its grass and the flames of its torches |
| `MenuStageHandler` | In the Menu scene. Shows and hides stages, and owns the camera view |
| `MenuStageSkybox` | The sky of the stage: a copy of the Game scene's Skybox and Sun, without a moon |

- **Which stage a menu shows** is the `Stage` field of the menu's Inspector (`Menu.stage`). Empty shows none. The Main Menu overrides `GetStage` to pick the stage of a biome. Two menus with the same stage keep it on screen when going from one to the other.
- **Building:** the first time a stage is shown, its chunks are built in that same frame, by the same light code and `ChunkBuildSlot` as the chunks of the world. After that it's only turned on and off, until the Menu scene closes. The time is logged.
- **`IChunkProvider`** is how the chunk pipeline asks for the chunks around the one it builds. `ChunkLoader` implements it in game. `MenuStage` implements it with its chunks and a single chunk of air, which stands for everything around them.
- **Scale and place:** 1 unit is 1 block, and the chunks are in the `layer` of the stage. A Surface stage starts at height 768 in the scene. `MenuStage.ToScene` converts stage positions.

## The land

A stage is 1x1 to 5x5 chunks (`size`). Its blocks are made in this order, and each part is placed over the ones before it:

1. `terrain`: a base height, plus roughness, hills and a rim that hides the end of the land, as no fog does it. `flats` level places, like the one under the character. `layers` and `patches` say which blocks it's made of, and `bands` are bands of rock between two heights, like the ones of the Badlands
2. `liquid`: fills the low parts, with a `shore` around it and a `cover` of patches over it, like sheets of ice
3. `ceiling`: a terrain upside down, for caves
4. `structures`: trees, bones, crystals and veins of `STRUCTURE_LIST`. They only replace what they can replace in the world
5. `blocks`: boxes placed by hand
6. `grass`: grass blades on the blocks it lists

The Client doesn't load structures for anything else, so `StructureLoader.GetForStage` loads only the ones a stage asks for.

**[stage.js](../DevScripts/MenuStages/stage.js) builds the same blocks in the browser**, to see a stage without Unity: `python DevScripts/MenuStages/pack_menu_stages.py`. It must give the same blocks as `MenuStageBlocks`, so change both together. The viewer's light, sky, fog and flames are only close to the game's.

## Stages of biomes

A stage with a `biome` is the one the Main Menu shows for it. A biome can only have one. Biomes without a stage show `BASE_Menu_Plains`, and the loader logs a warning with their names. The biome also gives the grass its colors.

## Camera

There is a single camera, the menu's. **The canvas of a menu with a stage must be Screen Space - Overlay**, like the ones in game: it's drawn over the finished image, so the exposure and the color grading of a biome don't change its colors. The canvases of the Main Menu and of the three steps of Character Creation are. The other menus are still Screen Space - Camera, and get the color grading of the Menu scene.

`FrameCamera` moves the camera sideways until the target is drawn at `targetScreen`. It's calculated from the aspect ratio, and again when the window changes, so the character stays beside the panel on any monitor. Hiding the stage puts the camera back where the scene has it.

**Views** are closer looks at the actor, in the optional `views` of the stage. `MenuStageHandler.SetView(name)` moves the camera to one smoothly, and to its normal place if the stage has no view with that name. Character Creation asks for the view of the open part (`face`, `footgear`...).

## Sky

A stage has **the sky its biome has in a world** (`MenuStageSkybox`). Only the sun's intensity, the clouds and the hour are the menu's own, so changing an ambient profile changes its stages too.

- **The volume is a copy of the Game scene's.** `MenuStageHandler.gameSkybox` is the profile of the `Skybox` object of the Game scene (`Sky and Fog Settings Profile 1`). It's copied when the first stage is shown, and only the copy is written, as `AmbientHandler` leaves the look of the last world in the asset. A change to that profile reaches the stages by itself.
- **`ShowVolume` writes every value `AmbientHandler` writes**: sky tints, stars, fog, white balance, gain, indirect light and exposure, with the player's Brightness. **A new value driven by `AmbientHandler` must be written there too**, or stages would show the one of the last world.
- **The sun** is a copy of the Game scene's `Sun`, with its lens flare, under `MenuStage` in the Menu scene. If it changes in one scene, change the other. `SkyLights` drives both with the same code. Over the Surface the stage's sun is at 6.2 lux instead of the 4 of a world (`MenuStageSkybox.SUN_INTENSITY`).
- **There is no moon**, on purpose: `SkyLights` gets none and skips everything about it. In a world, Hell and the Core are lit by the sun and the moon, so their stages are darker than the biome, and the Core's has no eclipse in its sky.
- **The ambience** is the one of the stage's `biome`. A stage without a biome names it in `light.ambience`, like Character Creation.
- **The sky's light is only rebuilt when it changes** (`StopSkyRebuilds`), which is when another stage is shown. It's the one setting of the Physically Based Sky that isn't the Game scene's: with its **Update Mode: Realtime**, stages blink. See *Blinking Menu Stages* in [Common_Development_Problems.md](Common_Development_Problems.md).
- **Time and weather stand still.** `light.time` is the minute of the day, and it moves the sun: it rises behind the camera, is over the character at noon and sets in front of the camera. All stages are at 10:00, when the sun lights the character from the front and the sky has its day colors. Hell, the Core and the caves have a sun that never moves, as in a world. Stages never have clouds: their weather is `SUNNY`.
- **ACES and the color adjustments** (contrast and saturation) come from the Game scene's profile, and `TurnOnColorGrading` makes sure they're on. Only stages have them: menus over a stage are overlays, and the menus without one use `MenuVolume`, which has neither.
- **`light.height`** is how high the character would be in a world, from the bottom of its layer. The game's fog gets thinner with the height, and stages are lower than real land, so without it the fog would be several times denser.
- **Caves:** the Cave Factor comes from the natural light where the character stands, so caves have the black fog, the limited exposure and the Dark Adaptation they have in a world.
- **The camera** only sees the volume of the stage, on the `TransparentFX` layer, so the pictures of Character Creation keep the look of the Menu scene. It draws with the Frame Settings of the player's camera and with the options of the Graphics tab (`GraphicsSettingsApplier.ApplyQuality`). Hiding the stage puts everything back.

## Light

- **Stages have no lights of their own.** Apart from the sky and the sun, only blocks that give light in a world do it here: lava, Sunstone and torches. Aura crystals glow, but light nothing around them.
- **Below the Surface no sky light comes in**, and the shaders dim the sun where a voxel has little light, as in game. Those stages need torches or lava, and a torch only lights the 11 blocks around it.
- **Torches** have their flame and their realtime light. `MenuStage` calls `OnStageBuild` on every object once its chunks are built. `VX_TorchBehaviour` answers with the same flame it has in a world (`MenuStage.AddFlame`), and `MenuStageHandler` gives its light to a `RealtimeLightHandler` that works without a `ChunkLoader` (`SetMenuCamera`). Their templates, `FireVFX_Static` and `Torch`, are copies of the Game scene's under the same names, so **change both scenes together**.
- **The character** gets the voxel light of the block it stands in (`EntityVoxelLight.SetFixedLight`), so it's as dark as the blocks around it. It needs a torch 1 or 2 blocks away to be seen in a cave.
- `light.shadowDistance` replaces the shadow distance of the game, so the shadows of a small stage are sharp.
- Voxel light globals outlive the Game scene. `ShaderLoader.ResetVoxelGlobals` clears them when a stage is shown, or a player who left the game inside a cave would see that cave's light in the menu. A new global of the voxel shaders must be reset there. `GlobalWindHandler.SetStillWeather` does the same for the wind and the rain, and leaves a light breeze.
- **Grass** is drawn by a `FoliageRenderer` that belongs to the stage. It ignores the Foliage Distance option, but follows Grass Shadows.

## Limits

- Blocks can only be placed up to y 63.
- No Animated Objects: their renderer needs a game session. The loader refuses them. Foliage can only be placed by `grass`.
- No particles, and no fire other than the one of torches. Another object with a flame needs `OnStageBuild` in its behaviour, and its templates in the Menu scene.
- `CharacterBuilderMenu` turns the character to -Z in the scene, so it only faces cameras with `yaw` 0.
