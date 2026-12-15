# When a check fails or a tool refuses

Read the result files first: the code checks' `Automation\DebugLogs\unit\<time>\unit_report.md` and `scan\`, a phone
run's `Automation\DebugLogs\<run>\summary.md`, the proof's `Automation\DebugLogs\contract\contract_pc_<time>.json`, a
build's `Builds\QA\logs\*.log`. Then find the symptom below. Report each failure to the tester as: what was done,
expected, seen, whose fault (game, tool or by design), evidence, next step. When the fix is in the kit or the tools,
write the lesson (SKILL.md section 6).

Contents: [Tools refuse to start](#tools-refuse-to-start) · [Compile errors](#compile-errors) ·
[Code checks](#code-checks) · [Builds and the phone](#builds-and-the-phone) · [Phone runs](#phone-runs) ·
[The R0.8 proof](#the-r08-proof) · [The helpers](#the-helpers)

## Tools refuse to start

| You see | Why | Do |
|---|---|---|
| "Unity is open. Close Unity, then tap ... again. Nothing was changed." or "The project is open in another Unity instance" | the tools open the project in batch mode; two Unity copies on one project break the import | close Unity (save first); if none is open, an old Unity process still holds `Temp\UnityLockfile`: end it in Task Manager |
| "[QA][unit] game-owned files are modified; run Restore-ToolingFiles.ps1 first" | a game file differs from git: a tooling leftover (Unity rewrote a settings file) or a real game change | `git status` in the game. Tooling leftovers: `tools\Restore-ToolingFiles.ps1` puts them back. A real change: ask the tester; never commit it, never discard someone's work |
| "[QA][project] no profile for ..." or "... project profiles ...: name one with -Id" | `QA_PROJECT_ROOT` points at the wrong folder, or the game has two profiles | set `QA_PROJECT_ROOT` to the game folder; keep one profile, or pass `-Id` |
| "[QA][build] making the build profiles failed" | the profiles are made by the installed kit before a build or the code checks; Unity failed doing it | read the log it names; usually a compile error (next section) |
| a batch job waits forever | a dialog in batch mode (a package or license prompt), or adb waiting for a stale device | read the newest log in `Builds\QA\logs` or the unit folder; never start a second Unity job meanwhile |

## Compile errors

Search the Unity log for `error CS`. The first error is the one to fix.

| You see | Why | Do |
|---|---|---|
| `error CS` in `<Id>GameMap.g.cs` | the game map names a type or member the code does not have, and an older generated file was kept | fix the entry in `game_map.json`, then correct the same line in the generated file by hand so Unity compiles; the next code checks rewrite it exactly (UNIT-MAP-002 shows any difference). Early on, deleting the generated file also works |
| `error CS0246` naming `IngameDebugConsole` | the game has no In-game Debug Console | `kit-gaps.md#console` |
| `error CS0246` naming `Newtonsoft` or `NUnit` | a package is missing | `kit-gaps.md#newtonsoft`, `#test-framework` |
| `error CS0234` "`UI`" or "`EventSystems`" does not exist in `UnityEngine` | the game has no uGUI package | `kit-gaps.md#ugui` |
| `error CS0246` naming a game type in the adapter | the game's code is in an assembly the adapter cannot see, or the name is wrong | `kit-gaps.md#asmdef`; check the full name with the namespace |
| `error CS0117` "does not contain a definition for 'FirebaseProject'" or `'CheatPanel'` | the generated map leaves out sections the map does not have | add `env.firebaseProject` and `cheatPanel` to the map (S5 needs both), or drop those lines from the bootstrap |
| errors only in a normal (non-QA) build | an automation file lacks `#if QA_AUTOMATION` | wrap the whole file; the R0.8 proof's check 2 would catch this too |

## Code checks

| You see | Why | Do |
|---|---|---|
| "[QA][bindings] this game has no scanner bindings yet" (or unit-test bindings) | S2 not done | copy the stubs from `assets\bindings` (`ladder.md`, S2) |
| "[QA][bindings] this game has 2 ..." | two classes implement the contract (an old copy, a second game's files) | keep one; the message lists both full names |
| UNIT-MAP-001 fails | the map names something the code does not have | `scan\game_map_check.md`: each NOT FOUND line names the entry |
| UNIT-MAP-002 fails | the generated file is older than the map | the next run that passes UNIT-MAP-001 rewrites it; commit both together |
| a row is NOT FOUND with "no binding for this feature" or "for this screen" | the scanner bindings lack the unlock or the entry point | add it (`adapter.md`, scanner bindings) |
| "source parsed" fails | the scanner met code it cannot read (each UNPARSED line has file:line), or "source root not found" | a root not found: set `SourceRoots` and `PrefabRoots` in the scanner bindings to the game's code folders (S2). Unreadable code: a kit limit; note it, and if the scan needs that file, it is a kit fix |
| "spec ... not found at ...: this game has no expected results for it yet" | S4 not done | fill the sheets from `templates\sheet`, then `Sync-Specs.ps1` (`ladder.md`, S4) |
| "every kind of fact found" fails: "none found: ..." | the scanner bindings say the game has it (a sink, a prefab root, an IAP catalog, a levels folder) but the scan found none | fix the binding's name or folder; set it empty when the game has none, and it is not looked for |
| a kit check fails with NullReferenceException or KeyNotFoundException | the kit assumed every game has a feature this one lacks (lesson L-017) | a kit fix: make the check skip what the game lacks, then prove it with `tools\Test-KitOnBlankProject.ps1` and the full check set on Dino Doku |
| rows "not runnable" with T-003 | the unit bindings do not bind that event, action or feature yet | S7; not a failure |
| UNIT-LVL or UNIT-IAP rows fail with "not bound yet" | the unit stub's `LoadLevel`, `LevelExists` or `Product` | S7 |
| CONTROL MISMATCH | a planted fault was not caught (the check cannot fail), or the control was skipped | a skipped control on a new game: `kit-gaps.md#skipped-controls`. A control that passed: the check is broken, fix it before trusting its passes |
| Spec sync FAIL | the master specs, the CSV sheets and their stamps disagree | `tools\Sync-Specs.ps1` and its report `spec_sync\spec_sync.md`; never edit a CSV by hand |
| a row FAILs and the code agrees with the sheet's opposite | the game or the sheet is wrong | the tester decides whose fault; proven game bugs go to the map's `knownBugs` and show KNOWN |

## Builds and the phone

| You see | Why | Do |
|---|---|---|
| "No phone found to install it on" | adb lists no device | phone: USB debugging on, `adb devices`. BlueStacks: start it, then `adb connect 127.0.0.1:5555`. After an adb restart BlueStacks may show as `emulator-5554`; a command on a stale serial waits for ever, so list devices first |
| the QA button is not in the Cheat Panel | the locator found no panel or no layout path, or the poll host is not running | SELF's `hook.cheat_panel_entry` line; `Describe()`; check the map's `cheatPanel` paths against the prefab; the console command `qa.open` opens the QA panel anyway |
| SELF says there is no adapter | the bootstrap did not run: no `QA_AUTOMATION` in the build, or no `SignalAdapter` line | build with the QA-Automation profile; check the bootstrap |
| a fresh install stops at a privacy or consent dialog | the game's own first-run dialog | ask the tester before accepting anything on their behalf |

## Phone runs

| You see | Why | Do |
|---|---|---|
| CONTRACT-ENV-001 fails, "unknown: Adjust environment" or "IAP receipt environment" | the game has no such service, or the facts are not read yet | no such service: set the expectation to null at boot (`adapter.md`, environment facts); else read the env provider's evidence |
| CONTRACT-ENV-001 fails, "Firebase project is 'x', expected 'y'" | the test build talks to another Firebase project | the game's config: report to the tester (whose fault: the game's setup), never change it yourself |
| the screens probe fails, or "unmapped:<Type>" | a screen type is not in the map, or the screen map's "on top" answer is wrong | add the screen to the map; ask the game's UI manager for the top screen (`adapter.md`, core contracts) |
| a set times out (12 minutes, LVL 30) | a step waits for a screen that never comes, often an ad or a tutorial | read `summary.md` and the run's screenshots. Never tap while an ad has focus; switch ads off with the Cheat Panel's ads switch for unattended runs |
| a test "skipped" with a reason | the adapter cannot do that step yet (QASkipException) | expected while S5 and S6 are partial; the reason names what to write |

## The R0.8 proof

| You see | Why | Do |
|---|---|---|
| R0.8-1 fails | a game-owned file changed since the frozen commit (committed, or in the working tree) | `git status` and the files it lists; nothing outside `Assets\_Automation`, `Automation`, `Builds\QA` may change. A new game version is the "game update" path (`ladder.md`) |
| R0.8-1b fails | the automation build changed game files the plain build did not (each build lists them in `Builds\QA\*.tooling_changes.txt`) | compare the two lists: the QA profile changes a game setting beyond its defines; fix the profile, never the game |
| R0.8-2 fails | QA code was found in the plain build, or not found in the automation build | the plain build must hold none (wrap every file in `#if QA_AUTOMATION`); the automation APK is the positive control |
| the proof has no plain build to read | it needs a QA-Baseline-Dev APK of the same commit | build that profile first (`ladder.md`, S8) |

## The helpers

| You see | Why | Do |
|---|---|---|
| "kit not found" | the skill is not inside `QA-Kit\.claude\skills` | pass `-Kit "<QA-Kit folder>"` or set `QA_KIT_ROOT` |
| a helper prints `System.Object[]` or counts look wrong | a kit function returns its rows as one array (`return , $rows`): wrapping the call in `@()` or piping it nests the array | assign first, then filter: `$rows = Test-QAPc $v; $rows | Where-Object { ... }` |
| the state says a stage is done but a check fails | the helpers read files, not results of a fresh run | run the stage's tool again; the tool's result wins |
