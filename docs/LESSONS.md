# Lessons (shared by every game)

Mistakes we made while setting up automation, and what to do instead. The `qa-onboard` skill reads this file
first. Lessons about one game only go in that game's `Automation/Projects/<Game>/LESSONS.md`.

Format, one block per lesson:

```
## L-<number> <short title>
When: <the situation where this applies>
Do: <what to do>
Why: <what went wrong before, in one or two lines>
Guard: <the check in the tools that now catches it, or "none yet">
Learned on: <game>, <date>
```

---

## L-001 Run the code checks after editing a game map
When: you changed `game_map.json`.
Do: run the code checks (`Invoke-UnitTests`) before building, so the adapter code is generated again.
Why: a build made right after a map edit lacked the new display, and the Live Check said the feature did not exist.
Guard: `Build-QA` refuses to build when a game map is newer than its generated code.
Learned on: Dino Doku, 2026-10-22.

## L-002 Judge each tracking event once
When: the game sends an event through more than one path (for example Firebase and a second analytics SDK).
Do: judge only the copy the specs describe (the Firebase path); ignore the others.
Why: every game rule row appeared twice, because each event was recorded once per path.
Guard: `EventValidator.IsJudged` filters before rules see the event.
Learned on: Dino Doku, 2026-10-22.

## L-003 Read the screen a little after the action
When: a game rule compares a value on screen before and after a tap.
Do: take the "before" reading from a short history, and allow the screen time to redraw (DrawLagSec, 0.6 s).
Why: values drawn a frame or two late were reported as "nothing changed".
Guard: GameRulesEngine look history.
Learned on: Dino Doku, 2026-10-22.

## L-004 Overlapping actions must not be judged against each other
When: the player taps again before the first action has settled.
Do: freeze or cut the first action's window; one event belongs to one action only.
Why: two quick taps produced false failures and one event was counted for two actions.
Guard: GameRulesEngine frozen/cut entries and used-events list.
Learned on: Dino Doku, 2026-10-22.

## L-005 A win clears the level's save
When: the action that ends a level is judged.
Do: judge it on screen only; do not expect the save to hold the new value.
Why: the last fossil of a level always "failed" the save check, but the game clears the level save on a win by design.
Guard: the levelEnded moment in GameRulesEngine.
Learned on: Dino Doku, 2026-10-22.

## L-006 First-play tutorials block taps
When: driving a fresh install on a phone or emulator.
Do: play level 1 (the tutorial) first, or mark tutorials done from the Cheat Panel, before jumping to a later level.
Why: a forced tutorial at a later level swallowed every scripted tap.
Guard: none yet.
Learned on: Dino Doku, 2026-10-22.

## L-007 Shell edits on Windows
When: editing files from Git Bash or PowerShell 5.1.
Do: use the editor tools for multi-line edits; never use `&` in awk `sub`/`gsub` replacements; keep `.ps1` strings ASCII;
no apostrophes inside single-quoted PowerShell strings; run scripts with `-ExecutionPolicy Bypass`.
Why: awk silently garbled lines and turned `\n` into real newlines inside C# strings; PowerShell failed to parse.
Guard: none yet.
Learned on: Dino Doku, 2026-10-22.

## L-008 Feature ids must not clash with save keys
When: naming a display or feature in the game map.
Do: give features their own names (for example `tutorial.mistake`), not the game's pref key.
Why: a feature named like the pref key `tut.mistake` was resolved to the wrong thing.
Guard: none yet.
Learned on: Dino Doku, 2026-10-22.

## L-009 Keep the QA Tool fast
When: adding a QA Tool page, a server call or a job step.
Do: draw the page from what is already loaded and fetch only that page's data; keep slow results (report lists, file
hashes, spec fingerprints, sizes) cached and keyed by the file's time or text, so unchanged files are not read again.
Time each new call (it should stay well under 0.3 s warm).
Why: every page switch waited for 3-4 server calls of about 0.5 s each, and the phone check spent 4 s recomputing
fingerprints of files that had not changed; buttons felt slow.
Guard: none yet (measure with the browser's fetch timings).
Learned on: Dino Doku, 2026-10-23.

## L-010 A fresh clone's first Unity open writes editor files
When: installing the kit into a game that was just cloned (no Library folder yet).
Do: treat untracked `<folder>.sln`, `.slnx` and `*.csproj` at the project root like `.vsconfig`: editor noise, not a
game change. Keep them in the game repo's `.git\info\exclude`.
Why: in the installation rehearsal Unity wrote `Dino-Rehearsal.slnx`, and the build refused: "game-owned files are already
modified".
Guard: `Test-QAIdeNoise` (ProjectLib) in every game-change check (build, code checks, SELF, R0.8, restore, QA Tool);
`Add-QAGitExclude` lists the patterns.
Learned on: Dino Doku installation rehearsal, 2026-10-26.

## L-011 Say which copy of a game is open
When: the same game is added twice (a second clone, a rehearsal, another branch).
Do: name the second one after its folder in the project list, and show that name in the QA Tool's header; the folder
check says when the kit already has the game's automation and what Add will do with it.
Why: in the rehearsal both entries read "Dino Doku", the header did not say which copy was open, and the Add button said
"Add and set up" although the kit's stored copy would be used.
Guard: Add-QAKitProject names a second copy "<Title> (<folder>)"; the folder check returns `stored`.
Learned on: Dino Doku installation rehearsal, 2026-10-26.

## L-012 Kit checks must not carry one game's facts
When: you write or change a check in the kit (`unity\_Automation\Kit`).
Do: let the check read the game's own data (game map, bindings, specs, the scan) and plant its control there. Facts
about one game (its event names, levels, rules) go in that game's tests under `Assets\_Automation\<Game>\UnitTests`.
Why: kit 0.1.0's scanner checks named Dino Doku's events and planted on Dino Doku's Play button, so any other game
would fail its first code checks for reasons it could not fix.
Guard: the blank-project proof (a new Unity project with only the kit and a three-class game compiles); a control
with nothing to plant says so in words.
Learned on: Dino Doku (kit 0.2.0 review), 2026-12-04.

## L-013 PowerShell: assign a returned array before filtering it
When: you call a kit function that returns rows (`Test-QAGameFolder`, `Test-QAPc` and the like) and filter or count them.
Do: assign first, then filter: `$rows = Test-QAPc $v; $rows | Where-Object { ... }`. Never `@(Test-QAPc $v)` and
never pipe the call itself.
Why: these functions return `, $rows.ToArray()`, one array as one object. Piped or wrapped, the whole array arrives as
a single item: the Add a game guard never refused a folder, and the onboarding helpers printed `System.Object[]`.
Guard: `Add-QAKitProject` and the qa-onboard helpers assign first; none yet for new code.
Learned on: Dino Doku (qa-onboard helpers), 2026-12-04.

## L-014 "Not there" must not stop the run
When: the kit reads something a game may not have (an IAP catalog, level files, Adjust, an IAP receipt service).
Do: treat null or empty as "this game has none", skip it, and say so where a person reads it.
Why: an empty IAP catalog binding stopped the whole scan (`Path.Combine` with null), and a game without Adjust could
never pass CONTRACT-ENV-001.
Guard: kit 0.2.0: the asset scanner skips empty `IapCatalog`, `LevelsFolder` and `ChaptersFolder`; a null
`EnvExpectations.AdjustSandbox` or `IapReceiptDev` is not checked.
Learned on: Dino Doku (kit 0.2.0 review), 2026-12-04.

## L-015 The installed kit makes the build profiles
When: a new game's first code checks, or the kit's profile code changed.
Do: run the code checks (or SELF): they make the two build profiles from the installed kit when they are missing or
older than the kit's stamp. Do not copy profiles from another game.
Why: kit 0.1.0 made the profiles only in a test build, so a new game could not run its first code checks.
Guard: `Update-QABuildProfiles` runs first in `Invoke-UnitTests.ps1` and `Invoke-EditorSelfTest.ps1`.
Learned on: Dino Doku (kit 0.2.0), 2026-12-04.

## L-016 A new Unity project is not a studio game
When: you try the kit on a project made with `Unity -createProject` (a proof, a sample), or a package row in the
game facts is GAP.
Do: check the three packages the kit needs before the first compile: Newtonsoft JSON, the Test Framework and uGUI.
Use the versions of a game that works (Dino Doku: 3.2.2, 1.6.0, 2.0.0). In a real game, adding one is a game change:
ask the developers.
Why: the blank-project proof of kit 0.2.0 first failed with 195 `error CS0234` in the console plugin. `-createProject`
makes a project without uGUI and the Test Framework, unlike Unity Hub's templates.
Guard: `Get-GameFacts` has a READY or GAP row for each of the three, linking `kit-gaps.md#newtonsoft`,
`#test-framework` and `#ugui`.
Learned on: a blank Unity 6000.4.11f1 project (kit 0.2.0 proof), 2026-12-04.

## L-017 A check that proves itself must skip what the game does not have
When: you write or change a kit check that plants a control or asks for a kind of fact (products, levels, scenarios).
Do: plant only where the game has a row of that kind, and mark the rest NOT RUN without counting it. Ask only for the
kinds of fact the game's bindings bind. Try the change on a game that lacks the feature, not only on Dino Doku.
Why: Dino Doku has every kind of row, so UNIT-SCAN-001 passed there. On a blank game it crashed, because the planted
"event not in the code" assumed a tracking plan, and a game without IAP or level files could never have passed it.
Guard: `tools\Test-KitOnBlankProject.ps1` runs the kit's checks on a sample game with no prefabs, tracking calls or
expected results, and fails on any crash-like failure; UNIT-SCAN-001 on Dino Doku still catches every control.
Learned on: a blank Unity 6000.4.11f1 project (kit 0.2.0 proof), 2026-12-04.
