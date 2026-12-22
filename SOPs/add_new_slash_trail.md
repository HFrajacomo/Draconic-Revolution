# Adding a Slash Trail

A slash trail is the ribbon a blade leaves while it swings. How the system works is in [Game Details/Slash_Trails.md](../Game%20Details/Slash_Trails.md). This SOP covers four jobs: painting a new look, adding trails to a player battle style, adding them to a monster, and tuning them.

## 1. A new look (profile)

1. **Paint the strip:** a 32 × 8 PNG in `Assets/Resources/VFX/Trails/Textures/<Name>.png`.
   - X goes from the blade (left, the newest part of the trail) to the end of the tail (right). Y goes from the blade's base (bottom row) to its tip (top row).
   - Use 3 to 4 palette colours. Keep them desaturated, except for magic and fire. Make the top row the brightest: it's the blade's edge glint.
   - Use alpha only in hard steps (255, 170, 85, 0), with no anti-aliasing. The strip's alpha is the trail's fade.
   - Toward the right, let the trail eat away from the base side, so the tail ends as a thin crescent along the tip. That's the classic slash silhouette.
   - The placeholders in that folder are made by `python DevScripts/VFX/make_trail_placeholders.py`. Run it to start from one (add your profile to its `PROFILES`). It never overwrites a strip that already exists.
2. **Import settings:** Point filter, Clamp, no mipmaps, no compression, and Alpha Is Transparency. The script writes these into the `.meta`. Otherwise set them in the Inspector.
3. **Profile:** add `Assets/Resources/VFX/Trails/<Name>.json`, with a header comment and a comment on every field:

```json
{
	"texture": "VFX/Trails/Textures/<Name>",	// Strip under Resources
	"tint": "#FFFFFF",						// Multiplies the strip
	"brightness": 1.0,						// Multiplies the tint
	"lifetime": 0.18,						// Seconds each sample lives: how long the tail is
	"maxSeconds": 1.0,						// Stops by itself after this long
	"emissive": false,						// true: glows in the dark (fire, magic)
	"widthScale": 1.0						// Part of the blade covered, from the tip
}
```

4. **Register it:** add `<Name>` on its own line in `Assets/Resources/VFX/Trails/TRAIL_LIST.txt`. Profiles that aren't listed are never loaded.

## 2. Trails on a player battle style

Add two events to every `Attack N` state that swings, in the Third Person style (`BASE_Sword.json`) **and** its First Person copy (`BASE_Sword-FP.json`). A First Person state without events needs an `"events": [...]` list after its `clip`.

```json
{
	"type": "AN_SlashTrailStartBehaviour",
	"json": "{\"normalizedTime\": 0.25, \"trailName\": \"Weapon\", \"anchor\": \"BASE_CHARACTER_HAND_RIGHT\", \"useAttachment\": true, \"profile\": \"Steel\"}"
},
{
	"type": "AN_SlashTrailStopBehaviour",
	"json": "{\"normalizedTime\": 0.5, \"trailName\": \"Weapon\"}"
}
```

- **Weapons** (`useAttachment: true`) need no points: they're found from the weapon's mesh. To set them by hand, give `baseX/Y/Z` and `tipX/Y/Z` in blocks along the weapon's axes. `baseFraction` (default 0.35) moves the automatic base toward the grip.
- **Fists and other bones** (`useAttachment: false`) need `baseX/Y/Z` and `tipX/Y/Z`, in blocks along the bone's axes.
- Put the start a little before the style's `AN_AttackHitBehaviour` and the stop a little after it.
- Clips shared by several states only take the events of the first state that has events, so give them all the same events.

## 3. Trails on a monster

In the entity's `model` (`Assets/Resources/Entities/<Entity>.json`), add a `trails` list:

```json
"trails": [
	{
		"state": "Attack 1",                        // Animator state of the action (MOBANIM)
		"start": 0.25,                              // Fraction of its clip where it starts
		"end": 0.5,                                 // Fraction of its clip where it stops
		"anchor": "BASE_CHARACTER_HAND_RIGHT",      // Anchor of the animation set's anchors.json whose bone it follows
		"baseOffset": {"x": 0.0, "y": 0.0, "z": 0.0},   // Base, in blocks along the bone's axes
		"tipOffset": {"x": 0.0, "y": 0.25, "z": 0.0},   // Tip, in blocks along the bone's axes
		"profile": "Claw"                           // Profile of TRAIL_LIST.txt
	}
]
```

The AI Editor shows and validates `trails` in the model form.

## 4. Tuning

1. Turn on Debug Mode and type `SeeTrailPoints true` in the console.
2. Swing, or let the monster attack. Magenta segments show the base and tip of every sample, and the finished trail stays frozen for 3 s.
3. Move the points until the segments sit along the blade, claws or fist for the whole swing. Move `normalizedTime` (or `start`/`end`) until the trail covers the arc that matters.
4. `SeeTrailPoints false` hides them again.
