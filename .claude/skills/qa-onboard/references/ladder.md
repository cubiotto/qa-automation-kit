# The stage ladder, step by step

Contents: [Running the tools](#running-the-tools) · [S0](#s0) · [S1](#s1) · [S2](#s2) · [S3](#s3) · [S4](#s4) ·
[S5](#s5) · [S6](#s6) · [S7](#s7) · [S8](#s8) · [A game the kit knows](#a-game-the-kit-knows) ·
[Game update](#game-update)

Each stage: what to write, what to run, what "done" looks like, and the usual ways it goes wrong. The worked example
for every file named here is in the kit's `games\DinoDoku` folder.

## Running the tools

Run the kit's scripts from the kit folder in Windows PowerShell 5.1, with the game chosen:

```powershell
$env:QA_PROJECT_ROOT = '<game folder>'
Set-Location '<QA-Kit folder>'
```

| QA Tool (what the tester clicks) | The same job by hand | Takes | Result to read |
|---|---|---|---|
| Run code checks | `.\tools\Invoke-UnitTests.ps1` | 2-6 min | `Automation\DebugLogs\unit\<time>\unit_report.md`, `scan\scan_report.html`, `scan\game_map_check.md` |
| (none: developers) SELF in the Editor | `.\tools\Invoke-EditorSelfTest.ps1` | 1-2 min | the line `[QA][editor] NUnit: result=Passed` |
| Make a test build (and install) | `.\tools\QATool\Invoke-QAJob.ps1 -Job build -JobDir <temp folder>` | 5-10 min | `<temp folder>\status.json`; the APK in `Builds\QA` |
| Automatic tests: Run all | `.\tools\QATool\Invoke-QAJob.ps1 -Job autotest -JobDir <temp folder> -ArgsFile <json file with {"suite":"ALL"}>` | 10-40 min | `status.json`; each set's `summary.md` under `Automation\DebugLogs` |
| Prove the game is untouched | `.\tools\Build-QA.ps1 -Profile QA-Baseline-Dev`, then `Invoke-QAJob.ps1 -Job prove -JobDir <temp folder>` | 6-12 min | `Automation\DebugLogs\contract\contract_pc_<time>.json` |
| Sync expected results | `.\tools\Sync-Specs.ps1` (add `-Serial <phone>` to include the phone) | under 1 min | its PASS/FAIL lines |
| Save to the kit | `. .\tools\ProjectLib.ps1; Save-QAGameToKit '<game folder>'` | seconds | its lines; then commit the kit |

Rules for every run:
- Unity must be closed. The scripts open the pinned editor in batch mode and refuse while Unity is open.
- No phone run may be going on while a Unity job runs.
- Long jobs go in the background. Read the result files afterwards. Do not judge by the exit code alone.
- The code checks and SELF put the project back afterwards: classic Android, a plain open, and `Restore-ToolingFiles.ps1`.
  If `git status` in the game shows game files changed after a run, stop and look (troubleshooting.md).

## S0

**Facts and fit.** Run `scripts\Get-GameFacts.ps1 -Game <folder>`. Go through each WORK and GAP row with the tester,
using `kit-gaps.md`. For each, decide: do it now, skip it (the tests that need it stay off, and say which), or ask the
developers (anything that touches a game file).

Also settle these before S1:
- the frozen commit (the game version the expected results describe; `git log` in the game helps the tester choose);
- the phone (BlueStacks at `127.0.0.1:5555` works as an interim device; a real phone is better for ads and IAP);
- where the expected results come from (the tester's sheets, or the frozen code, marked so).

Done when: the tester has said yes to the facts and to a decision on each WORK and GAP row. Write them into the game's
`Automation\Docs\KNOWLEDGE_BASE.md` after S1 creates it.

## S1

**Added to the kit.** The tester uses the QA Tool: **Add a game** › paste the folder › **Check the folder** › the name to
show › **Add and set up**. By hand: `. .\tools\ProjectLib.ps1; Add-QAKitProject -Root '<game folder>' -Title '<Title>'`.

It writes:
- `Automation\Projects\<Id>\project.json` from the kit's template (the Unity version, the Android package, and
  `gameCode.frozenAt` = the game's current commit);
- empty `Assets\_Automation\<Id>\` folders (Adapter, BuildProfiles, Configs\Specs) and `Automation\Docs` (an empty
  KNOWLEDGE_BASE.md with its findings table, and DECISIONS.md);
- the kit's Unity part (`Assets\_Automation\Kit`, stamped `kit.version.txt`);
- git exclude lines when the game's repo does not track the QA folders (developers' repos stay clean).

Then check with the tester:
- `gameCode.frozenAt`: Add a game sets today's commit. If the expected results describe another one, change it now. The
  R0.8 proof and every "code@<commit>" source use it.
- The id (`<Id>`) is 2-31 letters and digits. It becomes the C# namespace `QA.Automation.<Id>`, the generated class
  `<Id>GameMap`, the map's `game` and the folder names. Do not rename it later.

Done when: `Get-OnboardState` shows S1 [x] (profile, folders, kit stamp equal to the kit version).

## S2

**Bindings: the code checks can run.** The kit's editor tests find the game's two binding classes by themselves (kit
0.2.0, `GameBindingFinder`): exactly one public class implementing `IScanBindings`, and one implementing `IUnitBindings`,
anywhere in the game's editor code. With none, every test that needs them fails and says so in words.

1. Copy `assets\bindings\ScanBindings.cs.txt` to
   `Assets\_Automation\<Id>\UnitTests\Editor\Scanner\<Id>ScanBindings.cs`. Copy `assets\bindings\UnitBindings.cs.txt` to
   `Assets\_Automation\<Id>\UnitTests\Editor\DataDriven\<Id>UnitBindings.cs`. Replace `__GAME__` with the id (the
   folder name under `Automation\Projects`).
2. Fill the scanner bindings' `SourceRoots` (the game's own code folders, not SDKs) and `Sinks` (the tracking calls
   `Get-GameFacts` listed). The rest may stay empty for now: each member says what it is for.
3. Copy `assets\game_map.template.json` to `Automation\Projects\<Id>\game_map.json`. Set `game` = the id, `gameCode` =
   the frozen commit, and `uiController` = the full name of the screens' base class from the facts (namespace included).
   The code checks write a draft map from the code only when a map exists, so this skeleton is what makes S3 fast.
4. Run the code checks.

Done when:
- the Unity log has no `error CS` (search `unity.log`);
- the log names your two classes: `[QA][bindings] scanner bindings: ...` and `[QA][bindings] unit-test bindings: ...`;
- `scan\game_map_draft.json` and `scan\game_map_check.md` were written (the generated `<Id>GameMap.g.cs` comes in S3,
  once every map entry resolves);
- the remaining failures only say that something is not mapped, bound or expected yet.

Usual problems: a compile error in the kit means a kit gap (`kit-gaps.md`: console, Newtonsoft, test framework,
asmdefs). "this game has 2 scanner bindings" means one is left over from a copy: keep one. "the game has no ... yet"
means a file is missing, its class is not public, or it is not in an Editor folder.

## S3

**Game map.** Write `Automation\Projects\<Id>\game_map.json`. The format, and how to read each section out of the code,
are in `game-map.md`. Start from the code checks' `scan\game_map_draft.json`, which the scanner drafted from the code
alone, and from `scan\game_map_check.md`, which lists each entry as found, different, missed or extra. Mark each entry's
`status` (`draft` until a run proves it, then `proven`) and `from` (file:line, or the run that proved it).

Order that works: `screens` (with `uiController`) › `actions` (each screen's buttons) › `roles` (play, gameplay, win,
lose) › `env` › `cheatPanel` › `save` › `state` and `prefs` › `unlocks` › `ads` › the rest when S6 needs them.

Run the code checks after every edit (lesson L-001). UNIT-MAP-001 lists each entry that points at nothing. UNIT-MAP-002
fails until the generated code matches the map; the checks rewrite it, then commit both together.

Done when: UNIT-MAP-001 and UNIT-MAP-002 pass, the controls UNIT-MAP-901 and 902 are caught, and the generated
`<Id>GameMap.g.cs` compiles in the next run.

## S4

**Expected results.** These say what the game should do. They come from the tester, not from the code.
1. Copy the kit's `templates\sheet\*.csv` into `Automation\Docs\SpecSources\<Id>\`, or use the tester's Google Sheet with
   the same tabs. The tester fills them. `docs\SPEC_AUTHORING.md` explains every tab and column, and
   `docs\TEST_CASE_GUIDE.md` the test cases.
2. If the tester asks you to fill a tab from the frozen code, do it, and set its source to `code@<frozen commit>
   <file:line>`. This marks it as read from the code, not confirmed by the tester. Tell the tester which rows to confirm.
3. Run `.\tools\Sync-Specs.ps1`. It imports the sheets into the master copy (`Assets\_Automation\<Id>\Configs\Specs`) and
   stamps it. Never edit the master by hand; Sync does it.
4. Run the code checks. The Code Scanner judges every row against the code. Each row is PASS, FAIL or NOT FOUND, with
   the file:line.

Done when: spec sync PASS with its controls caught, and every Code Scanner FAIL or NOT FOUND is explained to the tester
in the report format: a game bug (add it to the knowledge base's findings, then to the map's `knownBugs`), a sheet
mistake (the tester fixes the sheet), or a binding gap (fix the scanner bindings).

## S5

**Adapter core.** The phone side. Copy `assets\adapter\*.cs.txt` into `Assets\_Automation\<Id>\Adapter\` as `.cs`, and
fill every `TODO`. `adapter.md` says what each part must do, and Dino Doku's files show a full answer. In order:
1. `<Id>Bootstrap.cs`: registers everything at boot (`QAGame.Adapter`, the environment, the console providers, the
   Cheat Panel entry, the self-checks). It reads the map's `env.firebaseProject` and `cheatPanel`, so the map needs both.
   A game without Adjust or an IAP receipt service says so here (`adapter.md`, "Environment facts").
2. `<Id>Adapter.cs` with `<Id>ScreenMap.cs`, `<Id>GameDriver.cs` and `<Id>Fixtures.cs` (the fixtures and the save
   snapshot).
3. `<Id>CheatPanelLocator.cs`: where the QA entry goes in the game's Cheat Panel.
4. If the game does not use Athena GameOps: an event tap for its SDK (`kit-gaps.md#other-sdk`), or CONTRACT-PROBE's
   recorder checks stay red.

Then:
- SELF (`Invoke-EditorSelfTest.ps1`) must pass;
- make a test build, install it, open the Cheat Panel on the phone and look for the QA entry. Take a screenshot for the
  tester;
- run CONTRACT from the QA panel or the QA Tool.

Done when: SELF PASS, the QA entry shows and opens the QA panel, and CONTRACT PASS. CONTRACT checks that the test build
uses test services (CONTRACT-ENV-001, its control CONTRACT-ENV-901 caught), that every boot self-check passed
(CONTRACT-PROBE-001), that the screen on top is known (CONTRACT-SCREEN-001), that the expected results load
(CONTRACT-SPEC-001), and that idling changes nothing in the save (CONTRACT-NONINV-001).

## S6

**Play and readings.** `ILevelPlay` (how to start, win, lose and leave a level, use a booster, play some moves),
`IGameReadings` (what the game rules read: screen values, the save, presses), `IUnlockProbe` (each feature's lock state
in the code and on screen). Set them in the bootstrap: `QAGame.Play`, `QAGame.Readings`, `QAUnlockMonitor.Probe`.

Run all, one set at a time first if a set is new: CONTRACT, FLOW (feature unlocks), TRK (tracking), REG (saved
progress), LVL (every level, about 8 minutes per 60 levels on BlueStacks).

Done when: each set runs to the end, every failure is explained in the report format, and every proven game bug is in
the map's `knownBugs` so it shows as known. A set that cannot run yet is switched off in Test settings, and STATUS says
why.

## S7

**Unit bindings filled.** The PC checks the tracking, unlocks and levels before any build, with the game's own code in
Edit mode. Fill `<Id>UnitBindings`:
- one `TrackingTrigger` per call site that sends an event;
- the scenario actions;
- the fixtures;
- the unlock checks (the game's own function per level);
- the level loader.

`adapter.md#unit-bindings` has the details. Dino Doku's `DinoDokuUnitBindings.cs` is the example. Remove the
`QA-ONBOARD-STUB` marker when it is filled.

Done when: UNIT-TRK, UNIT-UNL, UNIT-VAL (and UNIT-IAP, UNIT-LVL if the game has those expected results) pass with every
control caught. Tests the game cannot run alone say SKIPPED with their reason (RULES R16.3), never PASS.

## S8

**Proven and handed over.** Make a plain build (`Build-QA.ps1 -Profile QA-Baseline-Dev`) and the proof (Prove the game
is untouched). R0.8 must PASS:
- no game file changed;
- the plain build holds no QA code;
- the automation build does (the positive control).

Then follow `session-end.md`: STATUS, lessons, Save to the kit, and both commits.

Done when: `Get-OnboardState` shows every stage [x], or each open stage is a decision written in STATUS.

## A game the kit knows

The kit has the game's automation (`games\<Id>`, matched by Android package). Follow `docs\SETUP_BY_HAND.md` Part B:
Add a game (it gets the stored automation and the kit), this PC's settings, code checks, test build, Run all, proof.
Your job is to watch each result and explain failures (`troubleshooting.md`). If the game's code moved on since the
stored automation was made, it is also a game update.

## Game update

The game has a new version, and `Get-OnboardState` says "game update: N commits changed game files since the frozen
commit".
1. Ask the tester whether the expected results now describe the new version (new sheets) or still the old one. Only the
   tester moves `gameCode.frozenAt`.
2. Run the code checks first. They are cheap and show what moved:
   - UNIT-MAP-001 lists map entries that no longer exist (renamed types, moved buttons);
   - the Code Scanner lists rows whose code changed;
   - the event catalog lists new and removed events.
3. Fix the map (S3) and the bindings (S2, S7) for what moved. Never change an expected value to match the new code
   unless the tester confirms the new behaviour is intended.
4. Build, Run all, proof, as in S5-S8. A new failure is either a regression (a game bug: report it) or an intended
   change (the tester updates the sheet).
5. Write in STATUS what changed and what was re-proven.
