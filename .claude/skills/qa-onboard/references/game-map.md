# The game map (game_map.json)

Contents: [What it is](#what-it-is) · [Rules for every entry](#rules-for-every-entry) · [Sections](#sections) ·
[Reading the code](#reading-the-code) · [After editing](#after-editing)

## What it is

`Automation\Projects\<Id>\game_map.json` (`schema` `qa-game-map/1.0`) says, in data, what the game is made of: its
screens, buttons, save data, unlocks, ads switch, Cheat Panel and the rest. The code checks:
- check that every entry exists in the code (UNIT-MAP-001);
- generate `Assets\_Automation\<Id>\Adapter\Generated\<Id>GameMap.g.cs` from it (UNIT-MAP-002), so the adapter reads
  names and paths as compile-time references. These survive obfuscation; strings looked up by reflection would not.

The map is the one place a moved button or a renamed screen is fixed. The full example is
`games\DinoDoku\Automation\Projects\DinoDoku\game_map.json` in the kit (about 120 entries).

## Rules for every entry

- `status`: `draft` when read from the code, `proven` once a test run or a person on the device proved it. Do not mark
  an entry proven because it compiles.
- `from`: the evidence, as `File.cs:line` in the game code, a prefab path, or the run that proved it.
- Ids are lower-case dotted words. Screens are `screen.*`, `popup.*` or `overlay.*`. Actions are `<screen word>.<button>`,
  for example `home.play` or `gameplay.hint`. Features are `booster.*`, `ads.*`, `guide.*` or `tut.*`.
- A feature id must never equal a save key name (lesson L-008).
- Type names are full names with the namespace (`Atom.MainMenuUI`). The generator writes `global::` plus the name.
- Member paths are static C# expressions the generated code can call (`Atom.SaveDataManager.Instance.UserData.Level`).
  Never use a string looked up at run time.

## Sections

| Section | Fields | What it means and how the kit uses it |
|---|---|---|
| `game`, `gameCode`, `uiController`, `home` | top-level strings | `game` is the id (the namespace `QA.Automation.<game>` and the class `<game>GameMap`). `gameCode` is the frozen commit. `uiController` is the full name of the screens' base class; empty means `UnityEngine.MonoBehaviour`. `home` is the Home screen id. |
| `env` | `firebaseProject`, `obfuscated`, status, from | The test build's analytics project: CONTRACT-ENV-001 checks the build uses it. `obfuscated` is true when the shipped game is obfuscated, so test builds must be too; leave it out if unknown, and the check is skipped. |
| `roles` | `play`, `gameplay`, `win`, `winExit`, `lose`, `loseRestart` | What the level templates play with: the Play action on Home, the gameplay screen, the win popup and its exit action, the lose popup and its restart action. |
| `screens[]` | `id`, `type`, `back`, `primary` | One per screen or popup: the UI controller type that is that screen, the action that leaves it (Go Home follows `back` links), and its main button path. |
| `actions[]` | `id`, `screen`, `path`, `method` | One per button the tests press. `path` is the button's GameObject path under the screen (an L-INPUT tap). `method` is the public, parameterless method on the screen type the button calls (an L-API call). |
| `state[]` | `key`, `path`, `type`, `when` | Save values the tests read (level, hearts, boosters...) as static member paths. `when` notes when a value exists. |
| `stored[]` | `id`, `type`, `pref`, `root`, `read` | How to read the save as written to storage, with the game's own reader. It lets a test tell "drawn" from "saved". |
| `prefs[]` | `key`, `value`, `constant` (where the game has one), `type`, `perLevel`, `default` | PlayerPrefs keys: tutorial flags, settings. `value` is the key string the game stores. Name the game's own constant where it has one: UNIT-MAP-001 then checks that the constant still equals `value`, so give both. |
| `unlocks[]` | `feature`, `constant`, `rule`, `screen`, `bar`, `lock`, `button`, `label`, `labelFormat`, `tutorial` | Each feature that unlocks at a level: the game constant with the level, and the screen objects that show it locked or usable. The Code Scanner and the unlock tests use it. |
| `ads` | `switch` (path, type), `toggle` (path), `cooldown` (constant) | How to read whether ads are on, the Cheat Panel's ads switch (unattended runs turn ads off with it), and the interstitial cooldown. |
| `cheatPanel` | `type`, `content`, `template`, `close` | The Cheat Panel's type (it must have a static `Instance`), the layout path the QA entry joins, a button to copy the look from, and how it closes. |
| `save` | `levelCount` | How many levels the game ships, including an end-of-content level if it has one. |
| `names` | id to words | The words testers read for features and state, shown on the QA screens. |
| `hooks[]` | `id`, `what`, `where` | Notes on adapter code the map cannot describe (fixtures, tutorials). Documentation only. |
| `knownBugs[]` | `expectation`, `finding`, `what`, `from` | Proven bugs by expectation id (as the Code Scanner names them, for example `tracking_plan:param:game_over.context`). A check that fails on one shows KNOWN, not a new failure. Written by people only. |
| `levelFacts[]` | `word`, `read`, `screen`, `claim` | The words a Level case or a Saved progress case may check: a state key, `picture.size`, or a popup and its claim button. |
| `displays[]` | `feature`, `name`, `screen`, `kind`, `path`, `zero`, `format`, `save`, `pref`, `icons`, `event` | Where each value of a game rule is drawn. `kind` is one of: number, text (`format` with `{n}`), fraction, icons, switch, shown, none. |
| `happenings[]` | `word`, `by`, `what`, `if`, `judgeOn`, `cancelOn`, `comeBack`, `eventMatch` | How the phone notices the "when" of a game rule. `by` is button (an action id), popup (a screen id), event (an event name) or cells. `cells` only knows Dino Doku's board words, fossil and wrong (`kit-gaps.md#rule-words`). |

`roles`, `env`, `cheatPanel`, `ads` and `save` are optional objects. Without them, the generated code leaves those
members out, and the tests that need them say so.

## Reading the code

Use the facts (`Get-GameFacts`) and the draft (`scan\game_map_draft.json`) first. Then confirm each entry in the code:

- **Screens:** the classes deriving from the UI base class (`class X : UIController`). The screen's prefab name usually
  matches. A popup is a screen too.
- **Actions:** in each screen's prefab, the Button components and their persistent OnClick targets. The method must be
  public on the screen type. Find the path by walking the prefab hierarchy from the screen's root object.
- **State:** the save class (from the facts: `SaveDataManager`, `UserData`, ...) and its fields. Take the static path the
  game itself uses (`X.Instance.UserData.Level`).
- **Prefs:** `PlayerPrefs.Set*` calls (`Get-GameFacts` counts them) and the constants class that names the keys.
- **Unlocks:** comparisons of the level with a constant near the screen code (`level < LEVEL_UNLOCK_X`), plus the locked
  and unlocked objects that switch.
- **Cheat Panel:** the class from the facts. Look for its layout group (the content path) and one plain button row.
- **Ads switch:** usually a field on the Cheat Panel or the ads manager that the game checks before showing an ad.

Every value you write is a claim about the frozen code. Put the file:line in `from`, so the tester and the next session
can check it.

## After editing

1. Run the code checks (lesson L-001). They check the map, write the draft and the comparison
   (`scan\game_map_check.md`), and rewrite the generated code when every entry resolves.
2. UNIT-MAP-001 red: the map points at something the code does not have. Read the NOT FOUND lines in
   `game_map_check.md`.
3. UNIT-MAP-002 red: the generated file is older than the map. The run that turns 001 green rewrites it. Commit the map
   and the generated file together.
4. A compile error in `<Id>GameMap.g.cs` (a wrong type or member name) stops Unity before the checks can rewrite it.
   Fix the map, then correct the same line in the generated file by hand so Unity compiles again. The next code checks
   rewrite the file exactly, and UNIT-MAP-002 shows any difference. Early on, while no adapter code uses the generated
   class, deleting the generated file also works.
