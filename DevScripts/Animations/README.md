# Character animations from video (mocap pipeline)

The character animations in `Assets/BlenderFiles/Characters.blend` are made from video of a person performing each move:

1. **Record** the move with a phone: see [RECORDING.md](RECORDING.md) for the setup and the shot list.
2. **GEM-X** (NVIDIA, run locally) turns the video into 3D motion of its SOMA body: a `motion.pt`.
3. **`gemx_export.py`** turns `motion.pt` into a plain `.npz` of joint transforms that Blender can read.
4. **`retarget_mocap.py`** (headless Blender) puts the motion on `CharacterArmature` and saves it under an existing action's name.
5. **`DevScripts/Characters/export_characters.py`** exports `Characters.fbx` as usual. Then in Unity run **Editor Tools → Animations → Build Controllers**.

Actions keep their names, so the battle styles, controllers and animation events keep working. Only the event timings (`normalizedTime` in `Assets/Resources/BattleStyles/*.json`) may need retuning to the new motion.

## GEM-X install

GEM-X lives outside the repo, in `C:\Users\Henrique\Tools\gem-x` (cloned from `github.com/NVlabs/GEM-X`). It has its own Python 3.13 environment in `.venv`, with PyTorch for CUDA 13, model weights in `weights/` (7.4 GB) and the SOMA body assets in `assets/soma/`. FFmpeg must be on the PATH (`C:\ffmpeg\ffmpeg-7.0.2-essentials_build\bin`).

**Licences:**
- The code is Apache 2.0, and the weights are under the NVIDIA Open Model License: "Models are commercially usable" and "NVIDIA claims no ownership rights in outputs". The motion it produces is yours to ship.
- SOMA is Apache 2.0.
- The person detector (`yolox_humanart.onnx`, from OpenMMLab) only runs locally and never ships. Its weight licence wasn't confirmed.

## Commands

From `C:\Users\Henrique\Tools\gem-x`, with `.venv\Scripts` and FFmpeg on the PATH:

```
gem-infer motion-video --task body --input walk.mp4 --config docs/configs/body_video_native77.yaml --device cuda --postprocess --soma-assets assets/soma --output walk_motion.pt
```

- Add `--start <s> --duration <s>` to use part of a longer video. A video may be at most 60 s.
- Add `--camera-mode static` when the phone didn't move.

```
.venv\Scripts\python.exe <repo>\DevScripts\Animations\gemx_export.py walk_motion.pt walk.npz --soma-assets assets/soma
```

Then from anywhere:

```
blender -b <repo>\Assets\BlenderFiles\Characters.blend --python <repo>\DevScripts\Animations\retarget_mocap.py -- --take walk.npz --action "Walk Forward" --mode loop --cycle-length 1.1 --out test.blend --report walk.json
```

- `--mode loop` is for locomotion. The travel is removed, and the cycle closest to `--cycle-length` seconds whose ends match best is picked and closed. The ends are compared on the pose relative to the hips, the ankles' placement and the travel velocity (GEM-X's `Root` joint is left out: it stays at the origin while the body travels). The cycle never contains a stretch where the hips stand still (the take's start or stop), and each foot must start exactly one swing in it.
- `--mode idle` is for standing loops. The cleanest stretch of `--cycle-length` seconds is picked and closed.
- `--mode oneshot` is for attacks, sheathe and the like. It uses `--start`/`--end` (seconds into the take), keeps the character on the spot, and retimes the move to `--duration` seconds.
- `--grip-from <action>` takes the finger, thumb and index pose from another action. The default is the action being replaced.
- `--start-pose <action>` / `--end-pose <action>` (one-shots) make the clip start or end exactly on that action's first frame, blended over `--start-blend` / `--end-blend` seconds (0.3 / 0.5).
- `--face clip|video` sets which way is forward. `clip` uses the stretch's own average hip facing, the default for loops and idles. `video` uses the whole video's facing while you stand still, the default for one-shots: every clip from one video faces the same way, and a twisting strike doesn't turn its own clip off centre (a big hook had turned its clip up to 20°).
- `--head-straight <0–1>` takes away that share of the head's turn away from straight ahead, so the eyes stay on the target while the body twists. It turns GEM-X's `Head` joint (and the joints above it) about the vertical, frame by frame. The unarmed attacks use 0.7.
- `--existing` (instead of `--take` and `--mode`) applies the foot planting and the pose blends to the action already in the file, keeping hand edits.
- `--out` saves a copy. Use `--in-place` only on a backed-up file.

The script prints a `RETARGET {...}` line and writes `--report`. It holds:
- the cycle it picked and how well the ends matched, plus `steps_per_foot` for loops (a `WARNING` is printed under 3);
- the stride speed of loops, in rig units per second, used later to match the walk speed in game;
- the foot contacts found;
- `ground_tilt_deg` and `levelled`, and with `--stride` the stride added per foot;
- `sole_lift` and `hips_drop`, the most a foot was raised out of the ground and the hips lowered so a planted foot reaches it;
- `feet_below_ground` and `planted_feet_above_ground`, measured on the finished action from the foot mesh (both should be about 0), and `sunk_raised`, what the last pass had to fix;
- `start_pose` / `end_pose`: blend frames, how far each foot moved and which feet stepped;
- `facing`, and with `--head-straight`, `head_turn_deg`: the head's largest turn from straight ahead, before and after;
- `max_step_deg`, the largest frame-to-frame rotation of each bone, keyed or (for the legs) evaluated, where a big value is a flip;
- `flips`, the bones over 25° in one frame, also printed as a `WARNING` line;
- `ik_miss`, how far the IK left an ankle from its target;
- `foot_miss_deg`, the worst angle between an evaluated `Foot` and the captured foot. Over 1° stops the script without saving.

`process_take.py` also checks the video before GEM-X runs, and warns when it is under 720 px, drops frames, or averages under 25 fps.

**Which file `process_take.py` reads and writes:**
- `--input` is the `.blend` the action is made in. The default is `Characters.blend`.
- `--blend` is where the result is saved, and it is required. If that file already exists, the new action is added to it: its other actions are kept, and an action with the same name is replaced. `--input` is only used to start a new output file. Giving the same file as `--input` saves into it.
- An existing output is backed up to `%TEMP%\mocap_backups` first.
- The run stops before GEM-X if Blender has the output open.

A humanoid monster's file works as the input too, because its `CharacterArmature` is a library override of the player's rig:

```
python DevScripts\Animations\process_take.py goblin_walk.mp4 --input Assets\BlenderFiles\Monsters\Goblin.blend --blend Assets\BlenderFiles\Monsters\Goblin.blend --action "Goblin Walk" --mode loop --cycle-length 1.1
```

- An `--action` the file doesn't have yet is made new, with a fake user.
- A new action's fingers stay at rest, unless `--grip-from` names an action in that file that has a grip (append one first if you need it).
- The feet are kept out of the ground by the monster's own foot mesh, so the goblin's longer feet are measured, not the player's.

## How the retarget works

- **Space:** SOMA is metres and Y up. The motion is turned to Z up, scaled by leg length (hip socket to ankle) to the rig, and turned so the character faces −Y. The ground is the median height of the lower ankle while it stands still.
- **Level ground:** GEM-X's floor can come out tilted (9° on a run take). A plane is fitted through the planted ankles (slower than 0.15 m/s, the lowest kept over three passes) and the take is turned level, along each horizontal axis over which they spread at least 0.3 m. A stance's width is enough for the sideways roll, which otherwise leans the whole body to one side (4.6° on an unsheathe take). Tilts over 15° are left alone.
- **Jitter:** an adaptive, zero-phase filter. Each joint is filtered with `--smooth-still` (default 4 frames, about a 1 Hz cutoff) while it is nearly still (under 20°/s, 0.1 m/s), with `--smooth` (default 1 frame) while it moves fast (over 90°/s, 0.5 m/s), and blended gradually in between. GEM-X's noise is broad-band (3–15 Hz), which a still idle shows and a fast swing hides.
- **FK bones:** the spine, neck, shoulders, arms and wrists take their SOMA joint's world rotation through a constant offset. The offset comes from SOMA's zero pose, with each SOMA segment aligned to the matching bone of the rig's rest pose, so A-pose and T-pose differences don't leak in.
- **Legs:** they stay on the rig's IK.
  - Feet first: `IK_KneeTarget` takes the scaled ankle position, on the ground. Each hip socket hangs above its ankle at the captured offset, scaled by that leg's own captured length, frame by frame, so every knee bends exactly as much as in the take. The Hips bone is then placed and turned so the rig's socket line lies between the two; the spine and arms keep their captured world rotations.
  - Planted feet are pinned while in contact, and targets stay within 99.9% of the leg's reach, so the stretchy IK never stretches.
  - Contacts: a foot is planted while it is slow (under 0.9 rig units/s) and near the ground. Loops and idles test the ankle's height; one-shots test the foot mesh's lowest point, so a foot on its toes with the heel up counts as planted.
  - Flat feet (`--flat-feet`, on by default): from landing to mid-contact the foot takes its rest angle (the sole flat on the ground) turned to the captured heading, with the ankle at its rest height. From mid-contact on, the heel lifts by the captured toe-down angle, pivoting about the ball of the foot (60% along the `Foot` bone); a contact that lasts to the end of a one-shot has no push-off and stays flat. A foot captured toe-down by more than 15° keeps part of that angle, all of it from 30° (tiptoe in a lunge). It eases in and out over 3 frames. This runs after the loop is closed, so closing it can't tilt or sink the feet.
  - Ground: the vertices weighted to each `Foot` bone (in `C3_Feet` and `C3_Boots_Simple`) are the sole. On every frame the ankle is raised if the sole's lowest point would go below its rest height. Then, through each contact, the hips sink as much as the planted foot needs to reach the ground (eased over 3 frames), instead of the IK pulling the foot up into the air. A last pass evaluates the finished action and raises any foot target still dipping into the ground.
  - Pose blends (`--start-pose`/`--end-pose`): every channel's difference to the pose at the clip's first or last frame is added back, weighted 1 there and fading to 0 (smootherstep) over the blend, so the captured motion continues underneath. Rotations use a slerped delta. A foot target that must move more than 0.08 rig units lifts in an arc (35% of its move, at most 0.25), and when both feet step, the farther one steps in the first 60% of the blend and the other in the last 60%.
  - Stride (`--stride n`, loops): each planted foot sweeps `n` leg lengths back under the body, at one ground speed for both feet. A cubic swing carries the foot forward again, leaving and landing at 30% of that speed. The heel lifts by up to 30° at push-off (the hips then sink as above). The poles move with half the offset.
  - Flips in the report: a leg or bone turning more than 25° in one frame, and twice as much as in the frames around it. A run's thighs turn about 25° per frame steadily, which is not a flip.
  - `IK_KneePole` goes in front of the knee, in the direction the knee points. That is measured on the take's own hip, knee and ankle. When the leg is nearly straight (knee angle over 155°, fully over 172°), the bend is too small to read, so the direction fades into the toes' direction. It never points behind the toes, and it is smoothed over time.
  - The foot angle goes into `IK_KneeTarget`'s rotation. `Foot` copies it Local/Local with Euler Y and Z inverted, and doesn't inherit the shin's rotation. So the target gets `copy(Foot_rest⁻¹ · foot)`, with the constraint's own inversion flags; the mapping is its own inverse. Every frame is then evaluated to check the result.
- **Held items:** `Item.L`/`Item.R` follow the wrist, so a held weapon stays in the palm.
- **Fingers:** they keep a grip pose, because video doesn't track fingers reliably.
- **Everything else** the old action keyed keeps its first-frame value.
- **Output:** 24 fps, linear keys on every frame.

## First-person clips (`make_fp.py`)

The `-FP` clips are made from the third-person clips, after those are done. The framing (where the arms and weapon sit in the camera) comes from the old hand-made FP idles, stored in [fp_reference.json](fp_reference.json), so the script runs on `Characters.blend` itself:

```
blender -b Assets\BlenderFiles\Characters.blend --python DevScripts\Animations\make_fp.py -- --in-place
blender -b Assets\BlenderFiles\Characters.blend --python DevScripts\Animations\make_fp.py -- --only "Attack 1 - Sword -FP" --out test.blend
```

`--make-ref` rebuilt `fp_reference.json` from a file that still had the old FP idles. It's only needed again to change the framing: hand-edit an FP idle's frame 0, run `--make-ref` on that file, then remake.

The game puts the FP armature 3.8 below the camera, looking along the character's forward (60° vertical view), and draws only the arms and torso. For each FP clip:

1. **The camera rides the chest.** Every frame, the whole body is moved so the chest, carrying the head, stays fixed under the camera. A twist of the torso turns the view with it.
2. **Framing.** Each arm gets a fixed turn per bone, so that at the battle style's reference pose (frame 0 of its third-person idle) it matches the old FP idle.
3. **FP arms by IK.** Each arm the old FP idle shows (the weapon arm, or both fists for Unarmed) is solved again every frame:
   - the hand starts from the old FP idle hand and makes a share of the third-person hand's movement and turn, measured from the third-person idle relative to the chest (`FOLLOW`: 0.8/0.85 for a weapon arm, 0.55/0.6 for a fist). The strike keeps its timing and direction, in a band the camera can show;
   - the hand is eased back inside a comfortable part of the view (`HAND_ACROSS`, `HAND_UP`) and distance (`HAND_DIST`), never cut off;
   - the elbow hangs down and out (`ELBOW_HINT`), so forearms rise into view from below instead of crossing it edge-on;
   - a held item keeps the old FP idle's grip in the hand on every frame, unsheathes included, so it can't turn around its handle even where the third-person clip does (as `Unsheathe - Pickaxe` does);
   - the old FP idle hand is first moved per style by `STYLE_PLACE` (pickaxe 8° higher; torch, carry torch and fists 0.2/0.2/0.15 farther from the camera) and Unarmed fists by `HAND_SPREAD` (0.12 further out). Every clip of the style follows, joins included;
   - `SWAY` keeps a share of the side-to-side sway (0.5 for `Idle - Torch -FP` and `Carry Hold - Torch -FP`).
3b. **Weapon attacks (`SWING`, sword and pickaxe).** The swing is taken as the camera would see the third-person one: the hand's and the weapon tip's view angles from the third-person idle, scaled per style (sword 0.68 across, 0.66 up; pickaxe 0.55 across, 0.35 up and 0.2 farther while swinging) around the FP idle. The weapon is turned so its tip shows there, pointing away from the camera rather than at it, and the tip is softly kept inside the view (`SWING_TIP`). A slash crosses the screen instead of staying in its corner.
4. **Unsheathe/draw and sheathe/stow.** Steps 2 and 3 ease in after the grab, or out before the put-away. The end of an unsheathe (start of a sheathe) is then blended onto the new FP idle's first frame, so the clips join exactly even where the third-person clips don't.
5. **Runs.** `Run Forward - * -FP` and `Carry Run - Torch -FP` have no third-person counterpart. The arms hold the style's FP idle pose, placed so that at a full run's wider view (`BaseMovePreset` adds 15° to the 60°: `RUN_FOV`) they show where the idle shows at 60°, instead of drifting to the middle. The hands bob with the steps of `Run Forward`'s hips (`RUN_BOB`: sway across, bob up, and the weapon tip lagging two frames so the weapon rocks). Unarmed fists rise in turn with each arm's run swing (`RUN_PUMP`). `Run Forward` doesn't close exactly, so its gap is spread over the cycle and the FP loops are seamless.
6. **Extra joins.** Clips in `JOIN_END` (`Attack 1 - Torch -FP`) also end blended onto the style's FP idle first frame.

7. **Designed clips (`path`).** In a throw, the third-person hand goes behind the head, where the camera can't see it. So the right arm of `Action - StartingThrow -FP` and `Action - Throw -FP` isn't taken from it: it follows the keys in `FP_PATHS` (place in the view, direction of the fingers and the palm, how closed the hand is), with the timing of the third-person clip. The turn of the hand around the forearm is spread over the whole arm (`TWIST_SPREAD`), and the fingers must stay close to the direction of the forearm, or the wrist looks wrung. While aiming, the hand stays at the right edge of the view, out of the way of the throw's path, which `ThrowAimLine.cs` draws from the item in it (`HAND_RIGHT`, `HAND_DOWN`): change both together. Everything else holds `PATH_BODY`, the pose with no arm in view. These clips don't need an older FP clip: the script creates them.

Each FP clip keeps its third-person clip's length, so the two animators stay in step. Every FP clip is rewritten whole, so hand edits to an FP clip are lost on the next run. Edit the third-person clip (or the constants above) instead, and run the script again. The exception is `HAND_MADE`: FP clips now animated by hand (the three sword attacks), which a run without `--only` leaves alone. Naming one in `--only` remakes it from its third-person clip, losing the hand animation.

The report line per clip gives:
- `hand_moved`: how far each kept hand gets from its FP idle place;
- `join_gap_deg`: the bones the unsheathe or sheathe join had to turn most. A large value means the third-person clip ends away from its idle.

## Steadying hand-animated FP clips (`fp_steady.py`)

FP clips animated by hand in Blender tend to wobble: the arm bones turn a little on every frame, the hand and weapon jump between keys, and the weapon slides in the grip when `Item` is keyed. `fp_steady.py` keeps the hand's path as you drew it and rebuilds the weapon arm around it. Run it after editing one of its clips, with Blender closed:

```
blender -b Assets\BlenderFiles\Characters.blend --python DevScripts\Animations\fp_steady.py -- --in-place
blender -b Assets\BlenderFiles\Characters.blend --python DevScripts\Animations\fp_steady.py -- --only "Attack 2 - Sword -FP" --out test.blend
```

The clips are the `STEADY` table at the top of the script, done in its order. Per clip:
- `side`: the weapon arm; `idle`: the FP idle the arm is rebuilt from.
- `start`, `end`: the pose the first / last frame is pinned to: `None`, `'idle'` (the FP idle's first frame), or `(clip, frame)`. `Attack 2 - Sword -FP` starts on `('Attack 1 - Sword -FP', 18)`: the game moves on to Attack 2 when the attack input lands between 48% and 80% of Attack 1 (`PlayerActionController`), with a 0.1 s crossfade, so it starts where Attack 1 is halfway through.
- `blade`: keys `(frame, direction)`. A direction is a name from `BLADE` (`ne`: up and to the right on screen; `nw`: up and to the left; `fwd`: straight ahead, raised 35°), `'idle'` (the FP idle's weapon), or `'start'` / `'end'` (the pinned pose's weapon). A direction can also be `('aim', across, up)`: the weapon turned so its tip (`TIP_LENGTH` along it) shows at that point of the screen, in view angles as for `path`, seen from where the hand is on that frame. The weapon holds a direction between two keys with the same name and turns between different ones. To change when it turns, move the key frames; to change an angle, edit `BLADE` (right, up, away from the camera) or the `aim` points.
- `path` (optional): a designed hand path instead of the animated one, as keys `(frame, (across, up, distance))`: view angles in degrees from the screen's centre (across + to the right, up + upwards) and the distance from the camera, or `'start'` / `'end'`. The keys are joined by a monotone cubic (no overshoot). Where the arm can't reach that far, the hand comes nearer the camera along the same line of sight, so it still shows at those angles (`REACH`: within 95% of the arm's full stretch). In `Attack 2 - Sword -FP` (a draw cut, from the user's sketch) the hand rises to just below the screen's centre, left of it, with the sword level and pointing left, its tip at the left edge (frames 5–8). It then crosses to the right edge (frames 9–14) while `aim` keys keep the sword level and trailing behind it, so the tip ends near the centre. The wrist turns as far as it needs to (up to about 70° from the idle's).
- `lower` (optional): keys `(frame, degrees)`: how far the hand path is lowered on screen, eased between keys. Attack 3's slash ends 10° lower (frame 14), easing in from frame 5 and out by frame 24.

For each clip, on the weapon arm only:
1. **Hand path.** The animated wrist path, smoothed more where the hand moves slowly than in a strike (`PATH_SIGMA`, `PATH_SPEED`), or the designed `path`; then lowered by `lower`. The shoulder keeps its keys, lightly smoothed (`SHOULDER_SIGMA`).
2. **Weapon.** Follows the keyed directions, with an eased turn between keys. It keeps the FP idle's grip on every frame, so it can't slide or turn in the hand.
3. **Arm.** Two-bone IK from the FP idle's arm. On each frame the elbow swings around the shoulder-to-wrist line, and the weapon rolls about its own length, to where the wrist bends least. The elbow stays near where you posed it (`ELBOW_KEEP`) and the roll near the keyed one (`ROLL_KEEP`), and both are smoothed over time (`ELBOW_SIGMA`). Half the hand's twist goes into the forearm (`TWIST_SHARE`). The thumb's base (`HandJoint`) follows the hand.
4. **Joins.** At a pinned end, the path, the shoulder, the elbow, the weapon's roll and the hand's fingers ease onto the pinned pose over `JOIN_FRAMES` frames, so the clip meets it exactly.

Every other bone (the other arm, the torso; the fingers away from pinned ends) keeps its keys. Quaternion keys of the whole clip are also made sign-continuous, so Unity can't spin a bone the long way between two keys.

**Running it again is safe.** Each clip keeps, as properties of its action, the animation it was rebuilt from (`fp_steady_source`: wrist, shoulder, elbow; `fp_steady_fingers`) and the wrist path it wrote (`fp_steady_wrist`). While the clip's wrist is still where the script wrote it, the next run starts from that kept animation and gives the same clip. Once you move the hand in the clip, the edited clip becomes the new source. If you edit a clip that has `lower`, the edit already includes the lowering, which is then applied again: take it out of the table or reduce it.

The report line per clip gives:
- `source`: the clip as it is, or the animation kept from the last run;
- `wrist_miss`: how far the hand path was out of the arm's reach (it stops at full stretch);
- `wrist_bend_deg`: the largest bend of the wrist away from the FP idle's wrist;
- `max_step_deg`: the largest per-frame turn of each arm bone and its frame (the strike);
- `quaternion_keys_flipped`: keys whose sign was flipped to keep the quaternions continuous.

### Third-person clips in `fp_steady.py`

A clip with `space='body'` is a third-person clip: its `path` keys are `(right, forward, height)` from the body's centre line and the floor, and a weapon key can be `('dir', right, up, forward)`. A hand out of reach comes nearer the shoulder, and the elbow bends as a hinge (the upper arm turns about its length instead of the forearm twisting), which big arm moves need. `elbow` keys `(frame, (right, forward, up))` set the side the elbow points to from the shoulder; the elbow follows them exactly and only the weapon's roll in the hand is searched. `elbow='animated'` instead keeps the elbow exactly where the clip already has it, frame by frame, unsmoothed, so a captured strike keeps its own arm motion and only the weapon is re-aimed; with no `path`, the hand keeps its animated path too. `elbow_keep` overrides `ELBOW_KEEP` for one clip. Keep each elbow key well across the shoulder-to-hand line, and keep the hand away from the shoulder joint, or the arm folds and its bend plane spins. `FP_STEADY_DEBUG=1` prints the elbow, the roll and the wrist bend on every frame.

`Attack X - Pickaxe` is built this way as an overhead strike: raised in front of the right shoulder, cocked with the elbow up and the head hanging behind the shoulders (frame 8), whipped over the top and brought down in front, striking at waist height at frame 12. Run `tp_edit.py` on it first (below).

The three third-person sword attacks (`Attack 1/2/3 - Sword`) are built this way too, with `elbow='animated'` and no `path`: the arm keeps its captured motion and only the sword's direction is keyed, because the capture only gave the wrist and the blade went through the head and the body. Attacks 1 and 3 raise the sword upright over the right shoulder, swing it over and down to point ahead and to the left, hold it there through the follow-through, and recover ahead and up into `Idle - Sword`. Attack 2 sweeps up from a guard pointing ahead and holds it high on the right. Run `tp_edit.py` on them first (below), then `fp_steady.py --only "Attack 1 - Sword,Attack 2 - Sword,Attack 3 - Sword"`. The FP sword attacks are hand-edited: never name them in `--only`.

## Editing hand-made third-person clips (`tp_edit.py`)

`tp_edit.py` changes third-person clips in place and keeps their animation. Run it with Blender closed:

```
blender -b Assets\BlenderFiles\Characters.blend --python DevScripts\Animations\tp_edit.py -- --in-place
blender -b Assets\BlenderFiles\Characters.blend --python DevScripts\Animations\tp_edit.py -- --only "Sheathe - Sword" --out test.blend
```

Its `EDITS` table gives, per clip (clips are edited in the table's order, so a clip that others end on comes before them):
- `arm_out`: (degrees, share). The right upper arm turns that far out from the body, about the body's forward axis, on every frame, and the forearm turns back by that share of it, so the hand moves out with the elbow without tilting the item as much. Applied once per clip (`tp_edit_arm_out` on the action).
- `start`, `end`: the clip begins / ends exactly on the first frame of that action. The difference fades in over the first 0.3 s / last 0.5 s, on top of the clip's own motion, and a foot that has to move steps instead of sliding (`blend_pose` from `retarget_mocap.py`).
- `hold`: the share of the clip before which the weapon arm (the torso and the right arm, which carry the hand relative to the belt) must not move. Every weapon Sheathe moves the weapon to the belt at 0.8 of the clip, and every weapon Unsheathe from the belt to the hand at 0.2, so these bones only ease into the end pose after that (and never over more than the last 0.5 s).
- `grab`: (share, turned), for an Unsheathe. At that share of the clip the item moves from the belt (`BeltStraight.R`) to the hand, so the `normalizedTime` of the clip's `AN_SwitchAttachmentAnchorBehaviour` in the battle style must be the same share. There the right arm is nudged (fading over 5 frames either side) so `Item.R` sits exactly on the belt bone, and `Item.R` takes the belt bone's rotation: the hand takes the item by the hilt as it hangs, with no jump or flip. From there the item turns in the hand into the clip's own grip, reached at `turned` of the clip. Applied once per clip (`tp_edit_grab` on the action).
- `grip`: `Item.R`, the bone the held item hangs from, takes that action's first-frame pose on every frame, so the item sits in the hand the way that clip holds it. Use it when a clip holds the item turned differently from the clip it ends on: blending the end alone would spin the item in the hand. Before an Unsheathe takes the item from the belt it is not on `Item.R`, so nothing shows there.
- `twist`: the share of the torso's twist (Hips, LowerTorso, UpperTorso, about the vertical) that is kept. Applied once per clip (`tp_edit_twist` on the action).

Current edits: `Unsheathe - Sword` takes the sword at frame 10 of 24 (0.417, where the hand passes the hilt; `BASE_Sword.json` matches) and turns it into the grip by frame 18; `Idle - Sword` holds the right arm 12 degrees further out (forearm 6 back), and the three sword attacks end on it (Attack 1 also starts on it); `Attack 1 - Torch` ends on `Idle - Torch`; the four Sheathes end on `Idle` (Sword, Pickaxe and Torch hold the arm until 0.8); the four Unsheathes end on their weapon's idle (`Idle - Sword`, `Idle - Unarmed`, `Idle - Pickaxe`, `Idle - Torch`), and `Unsheathe - Pickaxe` takes the grip of `Idle - Pickaxe` (the mocap held the pickaxe turned about 150 degrees around its handle); `Attack X - Pickaxe` keeps 30% of its twist and starts and ends on `Idle - Pickaxe`. For the pickaxe and the three sword attacks, run `fp_steady.py --only` on them afterwards (above). An end already on its pose is left alone, so running it again changes nothing.

## Laying a fall down on the floor (`lie_down.py`)

Falls are recorded onto a mattress, so a converted death stops propped at an angle with its feet planted. `lie_down.py` carries the fall through to the floor and keeps the motion before it. Run it with Blender closed, after converting the take:
```
blender -b goblin_review.blend --python DevScripts\Animations\lie_down.py -- --action "Goblin Death" --in-place
blender -b characters_review.blend --python DevScripts\Animations\lie_down.py -- --action "Player Death" --meshes "C3_Head,C3_Face,C3_Torso,C3_Legs,C3_Feet,C3_Top_Gloves,C3_Ears_Human,C3_Ears_Elven,C3_Ears_Orcish" --in-place
```
- **Where the fall begins and lands:** the fall begins where the hips start their drop into the landing, so a lean or a stagger before it is kept as captured: going back from their fastest drop, it is the last frame they sink faster than 0.2 of their height per second. It hits the ground 0.45 s later. Set them with `--fall-start` and `--land` (frames).
- **The lying pose:** the rig's rest A pose, turned to lie the way the clip falls (face up or down, from the chest on the last frame, or `--face`), with the feet where they were planted. It is relaxed and fitted to the evaluated mesh, so nothing goes through the floor and nothing floats:
  - the back rests on the floor
  - the legs roll outward, the knees bend a little, the feet point, and the heels (or the backs of the legs) touch the floor
  - the arms keep the A pose with a slight elbow bend, turned down until the hands (or the backs of the arms) touch the floor
  - the neck bends forward until the head rests on the floor, then the head turns to the side (`--head-turn`) until an ear meets it
- **The blend:** the body topples over the feet, speeding up like a fall. The feet lift and swing into place, and the arms and the head settle a few frames after the impact. An arm or the head that would go through the floor on the way settles sooner instead (never snapping), and anything else lifts the body on that frame. The held items follow the hands.
- **Modular characters:** the pose is fitted to the shown meshes, or to `--meshes`. For the player, name the body, the gloves and every ear variant, and leave out hair and horns: they vary per character and may touch the floor.
- **A big, blocky head** (`--straight-head`): bending the neck to clear the floor leaves such a head propped up and tilted. This mode lines it up with the spine in clips that are already laid down, and changes nothing else. The head straightens during the fall and is flat when the body lands. The back of the head sinks a little into the floor (`head_sink`). It was applied to `Player Death` and `Player Fallen` on 2026-12-28. Run it again if `Player Death` is laid down again:
```
blender -b Assets\BlenderFiles\Characters.blend --python DevScripts\Animations\lie_down.py -- --action "Player Death,Player Fallen" --straight-head --in-place
```
- **Once per clip:** the action is marked `lie_down`, and a second run is refused. To redo it, convert the take again with `process_take.py --reuse`.

## Straightening twisted legs (`straight_knees.py`)

When a knee points far to the side of its toes, the leg looks twisted, because the mesh turns between the hip, the knee and the ankle. `straight_knees.py` turns the knees of the named clips towards the toes. Only the knee poles (`IK_KneePole.L/R`) change: the hips, feet and arms stay as they are. It also works on a monster file, like `Assets\BlenderFiles\Monsters\Goblin.blend`, where it changes the monster's own clips. Run it with Blender closed:
```
blender -b Assets\BlenderFiles\Characters.blend --python DevScripts\Animations\straight_knees.py -- --clips "Idle,Sheathe - Sword" --report
blender -b Assets\BlenderFiles\Characters.blend --python DevScripts\Animations\straight_knees.py -- --clips "Idle,Sheathe - Sword"
```
- **`--report`** only prints the angles. Without it, the file is backed up to `%TEMP%\character_backups` and saved.
- **Clips that blend into each other** must be changed together. `Idle`, the four `Sheathe` clips, `Unsheathe - Torch`, `Carry Draw - Torch` and `Carry Stow - Torch` share the idle pose and were corrected on 2026-12-27. Every goblin clip except `Goblin Fallen` (already straight) was corrected on 2026-12-28.
- **Afterwards**, export the FBX and run **Editor Tools > Animations > Build Controllers**.
- Combat stances turn the knees and the feet outward together. That is natural, so leave them.

## Checking the key reduction of the character clips (`check_clip_reduction.py`)

Blender bakes every take with a key on every frame. `Characters.fbx` is imported with Keyframe Reduction (`Assets/Scripts/Editor/CharacterImportSettings.cs`: 0.05° rotation, 0.5% position and scale error, constant scale curves removed), so Unity drops the keys it can rebuild within those errors. Keep the rotation error low: an idle's joints only turn a few degrees, and without those turns the legs don't keep the feet planted while the hips sway, so the whole character slides over the ground. The same happens, before Unity even reads the file, when the FBX is exported from Blender's window with **Simplify** above 0 (see `SOPs/add_new_character_model.md`). Errors add up along a bone chain, so after changing those settings, measure what moved:
1. Copy `Assets/Resources/AnimationClips/*.anim` to a folder outside `Assets`. Build Controllers deletes that folder and it isn't in git.
2. Change the settings, let Unity reimport the FBX and run **Editor Tools > Animations > Build Controllers**.
3. Compare (plain Python, no Blender):
```
python -I DevScripts\Animations\check_clip_reduction.py --before <backup folder>
python -I DevScripts\Animations\check_clip_reduction.py --before <backup folder> --only "Sword" --bones
```
For every clip it samples both versions on each frame of the original, the way Unity evaluates keys (Hermite from the key slopes, quaternions normalized), runs the bones' forward kinematics and reports how far every end effector moved: hands, held items (`Item.L/R`), feet, the neck and the anchors items are put away on (belt and back). A held item must meet its anchor at the grab and put-away events, or it pops. Errors are given as a percent of the skeleton height (from the A-Pose clip) and in mm on a 1.8 m character. Clips with an end effector over `--limit` (default 0.5%, about 9 mm) are flagged and the script exits with 1. A curve the reduction removed although it changed over time is reported too. If clips are flagged, lower `ROTATION_ERROR` (then `POSITION_ERROR`) in `CharacterImportSettings` and repeat.

**Clips played backwards (`reverse_clip.py`).** `Action - EndingThrow` and its `-FP` version are the `StartingThrow` clips backwards. Run it after changing any clip it reverses (`REVERSED`), and after `make_fp.py`:

```
blender -b Assets\BlenderFiles\Characters.blend --python DevScripts\Animations\reverse_clip.py -- --in-place
```

`make_fp.py`, `fp_steady.py`, `retarget_mocap.py`, `tp_edit.py` and `lie_down.py` read poses by playing frames, so they switch the armature to Pose Position while they run and put back the file's setting (Pose or Rest Position) before saving.
