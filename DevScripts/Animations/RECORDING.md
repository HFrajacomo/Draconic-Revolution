# Recording character animations

The character animations come from phone video of a person performing each move. This guide covers the whole process:

1. [Filming](#setup): how to record takes that come out clean.
2. [From video to animation](#from-video-to-animation): turning a video into an action of `Characters.blend`, step by step.
3. [Shot list](#shot-list-third-person): every animation, and what to perform for it.

Technical details of the scripts are in [README.md](README.md).

## Setup

- **Camera:** a phone on a tripod or a stack of books, **not hand-held**. Put it at hip height, 3–4 m away, so your whole body fits in the frame for the entire move, including raised arms and steps. Leave some margin around you.
- **Angle:** about 45° from your front. For attacks, also record a second take from the side (90°). Video from a single angle can't see depth well, so a side take helps when a swing goes towards the camera.
- **Light:** bright and even. Daylight or several lamps, no strong backlight.
- **Clothes:** fitted clothes that contrast with the background, with no long coat or skirt hiding the knees. Shoes or bare feet: loose sandals and flip-flops make the feet harder to read. Tie long hair back.
- **Feet in frame:** leave a margin of floor below your feet at all times. Feet touching the edge of the picture come out poorly.
- **Space:** clear floor with nothing between you and the camera. Nobody else may be in the frame: GEM-X follows the biggest person it sees.
- **Video:** 1080p at a **constant** 30 or 60 fps: turn off the camera's auto or "smooth" frame rate. Each take may be up to **60 seconds** long, and several moves can go in one video (the pipeline trims them).
- **Use the phone's original file.** Copy it by cable, or share it in original quality. Never send it through a messaging app or use a screen recording: those shrink the picture and drop frames, which makes the motion shaky. `process_take.py` checks this and prints a `WARNING` when a video looks like a compressed copy.
- **Start in place.** Get into position before you press record, or trim the walk-in away. It wastes part of the 60 s, and a turn at the start can confuse the cycle search.
- **Props:** hold something with the length and grip of the real item, because it changes how the arm moves.
  - Sword (BastardSword): a broom handle about 1 m long, gripped in the right hand.
  - Pickaxe: the same broom handle, gripped near the end like a pick.
  - Torch: a stick about 50 cm long.

  Props aren't tracked: their angle in the game comes from your wrist.

## General rules

- **Start and end every take standing still for one second**, in the pose the clip starts from. The pipeline uses the still part to find the ground and your height.
- **Right-handed.** All weapons are held in the right hand and hang on the **right hip**. The carried torch is held in the **left** hand.
- **Facing:** perform every move facing the direction the character faces in the game, with the camera at 45° from it. Don't turn around during a take unless the move turns.
- **Loops** (idles, walks, runs): perform at least **4 full cycles** at a steady pace. Walk and run along a **straight line** through the frame, and keep it up for 4 cycles. Side steps too: keep facing the same way and don't let the feet cross. The pipeline removes the travel and picks the cleanest cycle. It never uses your first and last step (the start and stop), so with only 2 steps per foot there's barely one usable cycle left.
- **One-shots** (attacks, sheathe and unsheathe, draw and stow): start and end in the idle of that weapon. Do **3 or more repetitions** with a short pause between them, so the cleanest one can be picked.
- **Speed:** perform at the speed the move should look in the game. The pipeline can retime a one-shot to the duration the game needs. It's listed below as **Target**, from the current clips.

## From video to animation

### What happens to a video

GEM-X is a command-line program: you give it a video file and it writes the 3D motion of the person in it. Two more steps turn that motion into an animation:

| Step | Program | Input | Output |
|---|---|---|---|
| 1 | `gem-infer` (GEM-X) | `walk.mp4` | `walk_motion.pt`, the 3D motion |
| 2 | `gemx_export.py` | `walk_motion.pt` | `walk.npz`, the motion in a form Blender can read |
| 3 | `retarget_mocap.py` (in Blender) | `walk.npz` | the action, saved in a `.blend` |

You don't run these yourself. **`process_take.py` runs all three with one command.** You give it the video and say which action it becomes.

GEM-X is installed in `C:\Users\Henrique\Tools\gem-x`, and `process_take.py` already knows where it is, and where Blender and FFmpeg are.

### Step 1: put the videos in a folder

Copy the videos from the phone into a folder outside the repo, for example `C:\Users\Henrique\Mocap\`. Give each video a short name without spaces, such as `idle.mp4`, `walk_forward.mp4` or `sword_combo.mp4`.

The results are written next to each video:

| File | What it is |
|---|---|
| `walk_forward_motion.pt` | GEM-X's motion. It's kept, so a retry with other settings skips GEM-X (see `--reuse` below). |
| `walk_forward.npz` | The motion for Blender. |
| `walk_forward_report.json` | The report of the last conversion (see Step 4). |

### Step 2: make a review copy of `Characters.blend`

Try new animations on a copy first, never directly on `Characters.blend`. In PowerShell:

```powershell
Copy-Item "C:\Users\Henrique\Desktop\Draconic-Revolution\Assets\BlenderFiles\Characters.blend" "C:\Users\Henrique\Mocap\review.blend"
```

Every conversion below saves into `review.blend`, so you can try all your takes there and look at them together.

### Step 3: convert a video

Open PowerShell in the repo folder (`C:\Users\Henrique\Desktop\Draconic-Revolution`) and run `process_take.py` with:
- the video;
- `--action`, the action it replaces, named exactly as in the shot list;
- `--mode` and its timing, both taken from the shot list (see the table below);
- `--blend` and `--in-place`, so the result is saved into the review copy.

| Kind of animation | Options | Example |
|---|---|---|
| Walk, run, air loop | `--mode loop --cycle-length <Target>` | `Walk Forward`: `--mode loop --cycle-length 1.1` |
| Standing idle loop | `--mode idle --cycle-length <Target>` | `Idle`: `--mode idle --cycle-length 3.3` |
| Attack, sheathe, draw (one-shot) | `--mode oneshot --start <s> --end <s> --duration <Target>` | `Attack 1 - Sword`: `--mode oneshot --start 4.2 --end 5.6 --duration 1.2` |

**Examples:**

```powershell
python DevScripts\Animations\process_take.py C:\Users\Henrique\Mocap\idle.mp4 --action "Idle" --mode idle --cycle-length 3.3 --blend C:\Users\Henrique\Mocap\review.blend --in-place

python DevScripts\Animations\process_take.py C:\Users\Henrique\Mocap\walk_forward.mp4 --action "Walk Forward" --mode loop --cycle-length 1.1 --blend C:\Users\Henrique\Mocap\review.blend --in-place

python DevScripts\Animations\process_take.py C:\Users\Henrique\Mocap\sword_combo.mp4 --action "Attack 1 - Sword" --mode oneshot --start 4.2 --end 5.6 --duration 1.2 --blend C:\Users\Henrique\Mocap\review.blend --in-place
```

**Loops and idles** need no times. The pipeline searches the whole video for the cleanest cycle close to `--cycle-length` seconds, removes the walking travel and makes the loop seamless. For walks and runs it skips the parts where you stand still and only takes a stretch in which each foot steps exactly once, so a start or stop at the ends of the video is fine.

**One-shots** need the moment the move happens:
1. Play the video in any player.
2. Note the second where the move starts from the idle pose (`--start`) and where it's back in the idle pose (`--end`).
3. `--duration` then speeds the move up or slows it down to the length the game needs. Leave it out to keep your own speed.

**Several animations from one video** (like the sword combo): GEM-X needs to run only once. Run the first command as usual, then add `--reuse` to the others, so they reuse the `_motion.pt` and take seconds instead of minutes:

```powershell
python DevScripts\Animations\process_take.py C:\Users\Henrique\Mocap\sword_combo.mp4 --reuse --action "Attack 2 - Sword" --mode oneshot --start 5.6 --end 6.9 --duration 1.2 --blend C:\Users\Henrique\Mocap\review.blend --in-place
```

**Other options:**

| Option | What it does |
|---|---|
| `--static-camera` | The phone didn't move at all, which helps GEM-X. Use it whenever the phone was on a stand. |
| `--video-start <s> --video-duration <s>` | Makes GEM-X process only part of the video, for example a long video, or one with walking in and out of the frame. Then `--start` and `--end` count from `--video-start`, not from the start of the video. |
| `--smooth <n>` | Jitter filter on fast-moving joints (default `1`). Try `0.5` if fast swings look softened. |
| `--smooth-still <n>` | Jitter filter on nearly still joints (default `4`). Each joint switches gradually between the two by its speed, so an idle loses GEM-X's tremor while a swing keeps its snap. Try `6` if a still pose still trembles, or `2` if slow moves look too smooth. |
| `--stride <n>` | Loops: lengthens the stride, for a walk or run performed nearly on the spot (a small room). Each planted foot sweeps `n` leg lengths under the body: it lands ahead of the hips and pushes off behind them, and the swing carries it forward again. The hips sink where a planted foot needs it, and the heel rolls up at push-off. A run is about `0.8`. |
| `--duration <s>` | Loops: retimes one cycle to `s` seconds, for example a quicker step rate for a run (`Run Forward`: `--duration 0.66`). One-shots: retimes the move. |
| `--no-flat-feet` | Keeps the captured foot angles while a foot is planted. By default each planted foot lands flat (sole parallel to the ground) and stays flat until mid-contact, then the heel lifts as captured. A foot captured clearly on its toes (heel up by more than about 20°, as the back foot of a lunge) keeps that angle, pivoting on the ball of the foot. |
| `--start-pose "<action>"`, `--end-pose "<action>"` | One-shots: the clip starts and/or ends exactly on the first frame of that action, for example `--end-pose "Idle - Sword"` so an attack ends in the sword idle. The difference fades over `--start-blend` / `--end-blend` seconds (default `0.3` / `0.5`) on top of the captured motion, so the move keeps going through the blend. A foot that has to move more than a little takes a small lifted step there instead of sliding; when both feet move, they step one after the other. |
| `--face clip` or `--face video` | Which way is forward. One-shots use `video` by default: the way you face while standing still in the whole video, so every clip from one video faces the same way and a twisting punch doesn't turn its own clip. `clip` uses the stretch's own average, the default for loops. | The clip comes out turned compared with the others from the same video: try the other setting. |
| `--head-straight 0.7` | Takes away that share (0 to 1) of the head's turn away from straight ahead, so the head stays on the target while the body twists. Default 0: as captured. | The head looks off to the side during an attack. |
| `--grip-from "<action>"` | Takes the finger pose from another action, for example `--grip-from "Idle - Sword"` for a pose that holds the sword. By default it's the replaced action's own grip. |

**Time:** GEM-X takes a few minutes per video. Longer videos take longer, because the step that finds you in each frame runs on the CPU. The Blender step takes under a minute.

### Step 4: read the result

At the end, the command prints a `RETARGET {...}` line, which is also saved in `<video>_report.json`. The useful parts:

| Field | Meaning | What to look for |
|---|---|---|
| `steps_per_foot` | Walks and runs: how many steps each foot takes in the part of the video used. The command prints a `WARNING` under 3. | 3 or more. The first and last are the start and stop, so 2 leaves a single cycle. |
| `cycle_frames`, `cycle_seconds` | Loops: the stretch of the video it picked (in 30 fps frames) and its length | A length close to `--cycle-length`. A walk keeps your own pace, so a slower walk gives a longer cycle. |
| `seam_before_close` | Loops: how far the end of the cycle was from its start, before it was made seamless | Under about `0.1` is clean. Higher means no good cycle was found: perform more steady cycles. |
| `stride_speed` | Walks and runs: how fast the walk travels, in rig units per second | Kept for matching the walking speed in game later |
| `max_step_deg` | The largest turn of each bone between two frames, legs included | Under about `1` for an idle, up to about `20` for fast moves |
| `flips` | Bones that turn more than 25° in one frame. The command also prints a `WARNING` line naming them. | Should be empty `[]` |
| `ik_miss` | How far a foot missed its target | Should be about `0` |
| `foot_miss_deg` | How far the feet in the result point from the captured feet, in degrees | Under `1`. Above that, the command stops without saving: the rig's foot setup changed. |
| `turned_deg` | How much the motion was turned to face forward | Just information |
| `ground_tilt_deg`, `levelled` | How tilted GEM-X's floor came out, and whether it was levelled. It's measured along each direction your planted feet cover at least 0.3 m, so a normal stance is enough to level the sideways roll; standing with feet together, it can't be measured. | Just information. Over 15° is left alone (more likely a real slope). A body leaning to one side with `levelled: false` means the floor couldn't be measured: stand with your feet a little apart. |
| `stride_extra` | With `--stride`: how much stride was added to each foot, in rig units | Just information |
| `sole_lift`, `hips_drop` | How far a foot was raised at most so its toe or heel stays out of the ground, and how far the hips sank at most so a planted foot can reach the ground, in rig units | Just information. A big `hips_drop` means the capture stood higher than the rig's legs allow: the knees bend more. |
| `feet_below_ground`, `planted_feet_above_ground` | Checked on the finished animation: the deepest any foot goes into the ground, and the highest a planted foot hangs above it, in rig units (steps into a `--start-pose`/`--end-pose` don't count) | Both about `0` |
| `start_pose`, `end_pose` | With `--start-pose`/`--end-pose`: the blend length in frames, how far each foot had to move, and which feet stepped | Just information |
| `facing`, `head_turn_deg` | Which way was taken as forward; with `--head-straight`, the head's largest turn from straight ahead before and after | Just information |

### Step 5: look at it in Blender

1. Open `C:\Users\Henrique\Mocap\review.blend` in Blender.
2. Select `CharacterArmature` and go to the **Animation** workspace.
3. In the Dope Sheet, switch to the **Action Editor** and pick the action, for example `Walk Forward`. If Blender asks for a slot, pick `OBCharacterArmature`.
4. Set the timeline's **End** frame to the action's last frame, which is `frames` in the report, and press **Space** to play.

Loops should play without a visible jump at the seam, and feet should stay planted while on the ground.

If something looks wrong, convert again with other settings, adding `--reuse` so GEM-X doesn't run again. Or film it again. Close `review.blend` in Blender before converting into it again.

**Fixing an animation you've already edited by hand.** Converting again from the video throws your edits away. `--existing` works on the action as it is in the file instead: it plants the feet (no sinking, no floating) and blends `--start-pose`/`--end-pose`, and leaves everything else as you made it. Channels it doesn't change keep their keys; the feet, the hips and the channels the blends touch get a key on every frame. It runs in Blender directly, with Blender closed:

```powershell
& "C:\Program Files\Blender Foundation\Blender 5.1\blender.exe" -b C:\Users\Henrique\Desktop\Mocap\review.blend --python DevScripts\Animations\retarget_mocap.py -- --existing --action "Attack 1 - Sword" --start-pose "Idle - Sword" --end-pose "Idle - Sword" --in-place
```

Run it once per action, and only once on the same action: a second run blends again on top of the first.

### Step 6: put it in the game

When you're happy with an animation:

1. **Close Blender.** Nothing may have `Characters.blend` open.
2. **Back it up:**

   ```powershell
   Copy-Item "Assets\BlenderFiles\Characters.blend" "C:\Users\Henrique\Mocap\Characters_backup.blend"
   ```

3. **Run the same command again** with `--reuse` and without `--blend`. Without `--blend` it writes into the real `Characters.blend`:

   ```powershell
   python DevScripts\Animations\process_take.py C:\Users\Henrique\Mocap\walk_forward.mp4 --reuse --action "Walk Forward" --mode loop --cycle-length 1.1 --in-place
   ```

4. **Export the FBX**, as after any change to `Characters.blend`:

   ```powershell
   & "C:\Program Files\Blender Foundation\Blender 5.1\blender.exe" -b Assets\BlenderFiles\Characters.blend --python DevScripts\Characters\export_characters.py
   ```

5. **In Unity:** let `Characters.fbx` reimport, then run **Editor Tools → Animations → Build Controllers**.
6. **Sheathe, unsheathe and attacks:** check the event timings in `Assets/Resources/BattleStyles/*.json` in game. These are the moment the weapon moves between the hand and the hip, and the lunge of attacks (see the Switch and Hit columns below). A new motion may need its `normalizedTime` adjusted.
7. **Builds:** a Client and a Server build are needed, because the animations in Resources changed.

### When something goes wrong

| Problem | Fix |
|---|---|
| The command failed after GEM-X had finished | GEM-X's result (`<video>_motion.pt`) is already saved next to the video. Fix the option and run the same command again with `--reuse` added: it skips GEM-X and takes seconds. |
| GEM-X says the clip is too long | It processes at most 60 s. Add `--video-start` and `--video-duration` to pick the part with the move. |
| It followed someone else, or a reflection | Film again with only you in the frame, or cut the part with them out using `--video-start`/`--video-duration`. |
| `The take is too short for a ... cycle` | The video has fewer than about 1.5 cycles. Film more cycles, or lower `--cycle-length`. |
| The walk slides or the loop jumps | Film a longer, steadier walk on flat ground, with the camera fixed (`--static-camera`). |
| `No full cycle of steady motion in the take` | Walks and runs need one step of each foot, without stopping, inside 0.6-1.5 times `--cycle-length`. Film more steps, or widen `--start`/`--end` or `--cycle-length`. |
| `WARNING: the take has only ... steps per foot` | The loop came from the one cycle between the start and the stop, and may still carry some of either (a turn, a slowdown). Film 4 or more steps for a steadier loop. |
| An arm or leg twists or flips in one frame | `flips` in the report names the bone. The video hid that limb (behind the body, out of frame): use the side take, or film again from a clearer angle. |
| The motion stutters or shakes | Look for the video check's `WARNING` at the start of the command. Use the phone's original file at a constant 30 fps (see Setup). |
| `The feet came out ... degrees off the capture` | The foot or `IK_KneeTarget` constraints in `Characters.blend` were changed. The retarget needs `Foot.*` to copy `IK_KneeTarget.*` (Local/Local) without inheriting the shin's rotation. |
| `No action named ...` | `--action` must match the action name exactly, including spaces and capitals, as in the shot list. |
| The command can't find GEM-X, Blender or FFmpeg | The paths are at the top of `process_take.py`. Update them if something was moved. |

## Shot list (third person)

Each line is one action in `Characters.blend`, and the new motion replaces the old one under the same name. The first-person (`-FP`) clips are built from the same takes later, so they don't need their own recordings.

### Locomotion and air

These play on the **legs only** while a weapon is drawn: the upper body plays the weapon's idle at the same time. So keep the arms relaxed and avoid big upper-body motion that only makes sense with free arms.

| Action | Type | Target | What to perform |
|---|---|---|---|
| `Idle` | loop | 3.3 s | Relaxed standing, weapon on the hip, arms hanging. Small weight shifts and breathing, no fidgeting that draws attention. |
| `Walk Forward` | loop | 1.1 s per cycle | Calm walk. |
| `Run Forward` | loop | 0.55 s per cycle | Jog or run, arms swinging. If you run nearly on the spot, add `--stride 0.8 --duration 0.66`. |
| `Walk Backward` | loop | 1.1 s per cycle | Walking backwards, facing the same way. |
| `Walk Left` | loop | 1.1 s per cycle | Side steps to your left, still facing forward. |
| `Walk Right` | loop | 1.1 s per cycle | Side steps to your right, still facing forward. |
| `Going Up` | loop | 1.1 s | The rising part of a jump: jump in place a few times. The pipeline keeps only the airborne part. |
| `Falling` | loop | 1.7 s | Falling, arms out for balance. Hard to film: jump off a low, safe step, or hold the pose with your knees bent. |

### Weapon idles

| Action | Type | Target | What to perform |
|---|---|---|---|
| `Idle - Sword` | loop | 3.3 s | Ready stance holding the sword (broom handle) in the right hand. |
| `Idle - Pickaxe` | loop | 3.3 s | Holding the pickaxe in the right hand, relaxed. |
| `Idle - Torch` | loop | 3.3 s | Holding the torch forward in the right hand, raised to light the way. |
| `Idle - Unarmed` | loop | 1.7 s | Fists up, fighting stance. |

### Attacks

Momentum (a short lunge) is added by the game at the moment listed under **Hit**. Plan the swing so that it starts at about that point.

| Action | Type | Target | Hit | What to perform |
|---|---|---|---|---|
| `Attack 1 - Sword` | one-shot | 1.2 s | 23 % | First swing of the 3-hit combo, from the sword idle. |
| `Attack 2 - Sword` | one-shot | 1.2 s | 25 % | Second swing, flowing from the end of the first. |
| `Attack 3 - Sword` | one-shot | 1.2 s | 33 % | Third and strongest swing, ends back in the idle. |

Convert the sword attacks with `--end-pose "Idle - Sword"` (and the first also with `--start-pose "Idle - Sword"`), so each ends exactly in the sword idle the game returns to. Convert `Idle - Sword` first. The same goes for every weapon, for example `--end-pose "Idle - Unarmed"` for the unarmed attacks. Add `--head-straight 0.7` to keep the head on the target.
| `Attack 1 - Unarmed` | one-shot | 0.85 s | 5 % | First punch of the combo, from the fighting stance. |
| `Attack 2 - Unarmed` | one-shot | 0.85 s | 9 % | Second punch, other hand. |
| `Attack 3 - Unarmed` | one-shot | 0.85 s | 10 % | Third, strongest punch. |
| `Attack X - Pickaxe` | one-shot | 1.3 s | 20 % | An overhead pick strike at the ground in front, as when mining. This one clip is used for all 3 combo hits. |
| `Attack 1 - Torch` | one-shot | 1.3 s | 23 % | A swing with the torch. |

Record the three sword attacks as **one continuous combo** (1, 2, 3, back to idle), repeated a few times. The pipeline cuts it into three clips, so each swing flows into the next.

| Action | Type | Target | What to perform |
|---|---|---|---|
| `Action - StartingThrow` | one-shot | 0.8 s | Raise the right arm from the plain standing idle, as if about to throw a small stone, and hold it there. The game stays on the last frame while the player aims. |
| `Action - Throw` | one-shot | 1.4 s | An overhand throw of a small stone with the right hand, at chest height ahead of you. Start with the arm raised, as `Action - StartingThrow` ends, and end in the plain standing idle, with empty hands. At least 3 repetitions, standing still for a second between them. |

Both are in `Characters.blend`, and play when a player aims and throws an item, like a pebble. `Action - StartingThrow` starts on the first frame of `Idle`, and `Action - Throw` starts on its last frame and ends on `Idle`, so they join exactly. If you replace `Action - Throw`, two things must follow it:
- `releaseSeconds`, the moment the item leaves the hand (frame 11 now), in `BASE_PebbleThrow.json`. Its `cooldownSeconds` is the length of the clip.
- The first-person clip, designed by hand in `FP_PATHS` of `make_fp.py`, which must let go at the same frame.

`Action - EndingThrow`, which lowers the arm when the player stops aiming, isn't recorded: it's `Action - StartingThrow` backwards, made by `reverse_clip.py`. If you replace `Action - StartingThrow`, run that script again.

### Drawing and putting away

The game moves the item between the hand and the hip at the moment listed under **Switch**. The pipeline finds the moment your hand reaches the hip and updates that value, so just perform naturally.

| Action | Type | Target | Switch | What to perform |
|---|---|---|---|---|
| `Unsheathe - Sword` | one-shot | 0.65 s | 20 % | From the plain idle, draw the sword from the right hip into the sword idle. |
| `Sheathe - Sword` | one-shot | 0.65 s | 80 % | From the sword idle, put the sword back on the right hip and end in the plain idle. |
| `Unsheathe - Pickaxe` | one-shot | 0.7 s | 20 % | The same for the pickaxe. |
| `Sheathe - Pickaxe` | one-shot | 0.7 s | 80 % | The same for the pickaxe. |
| `Unsheathe - Torch` | one-shot | 0.7 s | 20 % | Take the torch from the right hip and raise it into the torch idle. |
| `Sheathe - Torch` | one-shot | 0.7 s | 80 % | Lower the torch back to the right hip. |
| `Unsheathe - Unarmed` | one-shot | 0.3 s | – | From the plain idle, raise the fists into the fighting stance. |
| `Sheathe - Unarmed` | one-shot | 0.55 s | – | Lower the fists back to the plain idle. |

### Carrying a torch in the left hand

These play on the **left arm only**, over any other animation. So only the left arm's motion matters. Perform them standing in the plain idle.

| Action | Type | Target | What to perform |
|---|---|---|---|
| `Carry Draw - Torch` | one-shot | 0.7 s | Take a torch from the left hip and hold it up in front, to the left. |
| `Carry Hold - Torch` | loop | 3.3 s | Hold the torch up in the left hand (a light idle of the arm). |
| `Carry Stow - Torch` | one-shot | 0.7 s | Put the torch back on the left hip. |

`0APose` is the bind pose and isn't recorded.

## Phase 1 test takes

For the first test, record only:
1. `Idle`: 15 seconds of standing.
2. `Walk Forward`: walk across the frame and back, 4 or more cycles each way.
3. `Attack 1 - Sword`: 3 repetitions, plus one take from the side.

Then convert them into the review copy, following [From video to animation](#from-video-to-animation):

```powershell
python DevScripts\Animations\process_take.py C:\Users\Henrique\Mocap\idle.mp4 --static-camera --action "Idle" --mode idle --cycle-length 3.3 --blend C:\Users\Henrique\Mocap\review.blend --in-place
python DevScripts\Animations\process_take.py C:\Users\Henrique\Mocap\walk_forward.mp4 --static-camera --action "Walk Forward" --mode loop --cycle-length 1.1 --blend C:\Users\Henrique\Mocap\review.blend --in-place
python DevScripts\Animations\process_take.py C:\Users\Henrique\Mocap\sword_attack.mp4 --static-camera --action "Attack 1 - Sword" --mode oneshot --start <s> --end <s> --duration 1.2 --blend C:\Users\Henrique\Mocap\review.blend --in-place
```

For the attack, replace `<s>` with the seconds where your cleanest swing starts and ends.
