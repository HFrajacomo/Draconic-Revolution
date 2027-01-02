# Character Creation

The three screens that create a character, drawn as the journal of the inventory. Appearance shows a closed journal beside the character, who stands on a [menu stage](Menu_Stages.md). Skills and Religion open the book, over a plain backdrop. They only exist on the Client.

## The steps

| Step | Class | Finished when |
|---|---|---|
| Appearance | `CharacterCreationMenu` | It has a name |
| Skills | `CharacterCreationStatusMenu` | It has a Main and a Secondary skill, and the 10 points are spent |
| Religion | `CharacterCreationReligionMenu` | It has a religion and an alignment |

- **Tabs** open a step if the ones before it are finished. Finished steps have a check mark.
- **Next** is always clickable. If something is missing, it opens that step, says what it is and blinks a border around the place.
- **Leaving** (Back on Appearance) and **Create** forget every choice of the three steps.

### Appearance

- The page has a row of parts. General has the name, race, gender, skin and what the race adds to the attributes. The other parts have a picture of each model.
- **Color buttons** only show for colors that paint something of the chosen model: `ModelInfo.usesPrimary` and `usesSecondary`, read from the channels of its texture. Hair always has its Primary, because it also paints the eyebrows.
- **Clothes of a skill** are always there, with the icon of their skill. They're dimmed until it's the Main or the Secondary skill, and clicking one says so. Taking the skill away in the Skills step also takes the clothes off, with a message, and swapping Main and Secondary keeps them. Each gender only sees its own cut.
- The camera moves closer to the open part, if the stage has a [view](Menu_Stages.md#camera) with its name.
- Dragging over the right half of the screen turns the character.
- With Debug Mode on, a Debug button creates a default character and enters the world.

### Skills

- Clicking a skill reads about it. The buttons beside its name make it the Main or the Secondary one, or take the role away.
- The Main skill gives its bonuses twice, and the Secondary once. The two numbers beside each attribute are those.
- Hovering a skill while a role is free, or a role button, shows how every attribute would change.
- **(+3)** beside a value is the points spent on it. The value already includes them.

### Religion

Undead can only be Lawful with Inquisition, and Chaotic with Necrocism. What they can't choose is dimmed, and clicking it blinks the line that says why. Choosing something that ends a valid pair clears the other choice.

## Code

Everything is in [Assets/Scripts/UI/CharacterCreation/](../Assets/Scripts/UI/CharacterCreation/), except the three menus, which are in `UI/Menus/`.

| Class | What it does |
|---|---|
| `CharacterCreationStep` | Base of the three menus: builds the pages and goes from step to step |
| `CreationShell` | What the screens share: the tabs, Back and Next, over a `JournalShell` (the journal, its backdrop, the message and the blinking border), which the [journal menus](Journal_Menus.md) use too |
| `CreationArt` | Sizes of the page, and the pieces only these screens use. The others come from `JournalArt` |
| `CreationOption` | Anything that can be clicked. Its look is a `CreationOptionStyle` |
| `CreationDescription` | A long text that wraps, shrinks to 75%, and only then scrolls |
| `CharacterLook` | Race, gender, skin, models and colors of the character, with their defaults |
| `AppearancePage` | The page of the Appearance step |
| `CharacterPictures` | Takes the pictures of the models |

- **The scene has no pages.** Each menu only has an empty Canvas (`mainObject`) and the list of steps. The pages are built in code when the step is first opened, and again if the UI theme or the language changed since.
- **A step writes its page once per frame at most**, and only after `Changed` (the player chose something) or `MarkDirty`.
- **A step that changes another** finds it with `FindStep`: the race limits the religions (`OnRaceChanged`), and the skills limit the clothes (`OnSkillsChanged`, `IsLocked` and `HasSkill`).
- **Choices live in the menus**, and are given to `CharacterCreationData` whenever a step is left. `CharacterCreationData.CommitCharacter` creates the character from there.

## Pictures of the models

A second character stands 60 blocks behind the menu's camera. For each picture it puts the model on, and a camera that only draws when told to takes the picture one frame later. The background is a color no model has, which is then cut out.

- They show the skin and the colors the player chose, and only the ones that changed are taken again. The old picture stays until the new one is ready.
- Parts of the head are shown on the head. The others are shown alone.
- They are taken while their part is open, one every frame or two. The rest of the time nothing runs.
- How close each part is framed is in `CharacterPictures.FRAMES`.

## Changing it

- **A new model** needs nothing here: its picture and its color buttons are automatic. See [add_new_character_model.md](../SOPs/add_new_character_model.md).
- **The clothes of a skill** are models with that skill in the `Skill` column of their db file. See [Clothes of a skill](../SOPs/add_new_character_model.md#clothes-of-a-skill).
- **A new skill, religion or race** needs its texts in `character.json`. Religions and races also go in the lists at the top of `CharacterCreationReligionMenu` and `AppearancePage`. The skill list has 3 columns of 7, so a 22nd skill needs a new layout.
- **A new step** is a `CharacterCreationStep` on a menu of the scene, added to `Steps` in all of them, with its `MenuID`.
- **Colors** come from the [UI theme](../SOPs/add_new_ui_theme.md). `points` and `alert` are only used here.
