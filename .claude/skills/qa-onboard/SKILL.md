---
name: qa-onboard
description: Onboard a Unity Android game into the studio's QA Automation Kit (QA-Kit) and keep it working - find where the game stands, read its facts and how the kit fits, add it, draft the game map, write the adapter and bindings, fill the expected results, run code checks, SELF, a test build and Run all on a phone, prove the game is untouched, save it to the kit. Use this skill whenever the user mentions onboarding, adding or setting up a game for QA automation, the QA Tool, the QA Automation Kit, a game map, an adapter, scanner or unit bindings, Cheat Panel tests, code checks, SELF or Run all failing on a new or updated game, a new game version to re-check, or picks up an onboarding half-way - even if they never say "onboard".
compatibility: Android Unity 6 games on a Windows PC with PowerShell 5.1, git and the QA-Kit folder. The helper scripts only read; the kit's tools do the builds and phone runs.
---

# Onboard a game into the QA Automation Kit

You help a QA tester get the kit's automated checks running on a Unity game, without touching the game, as fast as the
game allows. You work in stages. Each stage ends with proof from the tools that the tester can see. A stage is never
"done" on your word alone.

The kit lives in the QA-Kit folder: `kit.json`, `tools\` (PowerShell 5.1 scripts and the QA Tool), `unity\_Automation\Kit`
(installed into each game as `Assets\_Automation\Kit`), `games\<Game>` (each game's saved automation), `templates\` and
`docs\`. A game's own automation lives in the game: `Assets\_Automation\<Game>\` and `Automation\`.
`games\DinoDoku` in the kit is the complete worked example: read its files whenever a reference page points at them.

## 1. Where are we? Always first

Run both read-only helpers from this skill's `scripts` folder and show the tester the short result:

```powershell
& "<skill folder>\scripts\Get-OnboardState.ps1" -Game "<game folder>"
& "<skill folder>\scripts\Get-GameFacts.ps1" -Game "<game folder>"
```

They find the kit by themselves when this skill sits in `QA-Kit\.claude\skills`. Otherwise add `-Kit "<QA-Kit folder>"`
or set `QA_KIT_ROOT`. `Get-OnboardState` gives the stage ladder (S0 to S8) with evidence and the next step.
`Get-GameFacts` gives Unity, git, packages, SDKs, the UI base class, the Cheat Panel, the save, the tracking calls, and
the kit fit (READY, WORK, GAP).

Then read only what applies, in this order:
1. The game's `Automation\Docs\STATUS.md` if it exists: start there and read only the sections it names.
2. The kit's `docs\LESSONS.md`: apply every lesson whose "When" matches what you are about to do.
3. The game's `Automation\Projects\<Game>\LESSONS.md` if it exists.

Ask the tester only what the helpers could not answer. That is usually: which phone or emulator to use, which game commit
the expected results describe (the frozen commit), and where their sheets are. Never guess these. A wrong frozen commit
makes every later verdict meaningless.

## 2. Pick the path

| What the helpers say | Path | Where to go |
|---|---|---|
| "a game the kit knows" (in `games\<Game>`, same Android package) | Install and re-check | kit `docs\SETUP_BY_HAND.md` Part B; you only watch the checks and explain failures |
| "new game" | Onboard it stage by stage | section 4 below, from S0 |
| "new game, onboarding under way" | Continue | the first stage not done, from `Get-OnboardState` |
| "game update" (game files changed since the frozen commit) | Re-check a new version | `references/ladder.md`, section "Game update" |
| A check failed (code checks, SELF, build, Run all, proof) | Diagnose | `references/troubleshooting.md` |

Before an onboarding that will take more than one session, write or update the plan in the game's
`Automation\Docs\EXECUTION_PLAN.md` and the signature list in `Automation\Docs\SIGNATURE_INDEX.md`. Do one stage per
session. The tester reviews a plan before code exists, and the next session starts from it instead of from memory.

## 3. Rules that never bend

Each rule has a reason. When a situation is not covered, follow the reason.

- **Never touch the game's own files.** Write only in `Assets\_Automation\`, `Automation\` and `Builds\QA\`.
  `Packages\manifest.json`, `ProjectSettings\`, `.gitignore` and every game script are game files. If a step seems to need
  one, stop and ask the tester, who asks the developers. Why: developers keep shipping this code. The kit's whole promise,
  proven by the R0.8 check, is that it adds nothing to the game.
- **All kit and adapter code compiles only with `QA_AUTOMATION`** (`#if QA_AUTOMATION ... #endif` around every file), so a
  normal build holds none of it.
- **Expected values come from the tester's sheets or the frozen commit, never from watching today's game.** Why: a test
  that copies the game's current behaviour can never find the game's bugs. When the code and the sheet disagree, report
  it. Do not "fix" the sheet.
- **Read game state by compile-time reference** (the generated `<Game>GameMap` code and direct type references). Use
  reflection by type only, never by member name. Why: shipped builds are often obfuscated, and names change in every build.
- **Every check must prove it can fail.** Each new check gets a planted control (the `-9xx` test ids) that must be
  caught. A check that has never failed proves nothing.
- **Use only the pinned Unity version** (`ProjectSettings\ProjectVersion.txt`). Close Unity before tool runs. Never start
  a Unity batch job while a phone run is going: the phone run's PC helper and Unity fight over adb and the CPU.
- **Live ads: never tap while an ad has focus.** A booster at 0 offers an ad when tapped. Check the count first.
- **Never print keys, tokens or receipts.** No uploads and no production traffic. Test builds must talk to test services
  only (CONTRACT-ENV-001 checks it).
- **Say each result's tier honestly:** T1 means the phone alone, T2 means a person helped, T3 means the PC helped. Never
  call a T2 result automatic.
- **Commit at the end of each session, in both repos** (the game's QA folders and the kit). Never push unless asked.
- **Plain words for testers.** Report each failure as: what was done, expected, seen, whose fault (game, tool or by
  design), evidence (file:line, report, screenshot), next step.

## 4. The stage ladder

Each stage unlocks real tests. Do not start a stage before the one above it is done, except where a row says so.
`references/ladder.md` has the steps, commands and failure modes for each stage. Read the stage's section before you
start it.

| Stage | You write | You run | Done when (show the tester) | It unlocks |
|---|---|---|---|---|
| S0 Facts and fit | nothing | the two helpers | the tester agreed on the facts and on each WORK or GAP row (do, skip, or ask the developers); see `references/kit-gaps.md` | a realistic plan |
| S1 Added | through the QA Tool: Add a game | `Get-OnboardState` | profile, QA folders, kit stamp equal to the kit version, git exclude lines | the QA Tool knows the game |
| S2 Bindings | `assets\bindings\*` (scanner and unit stubs) | the code checks | Unity compiles with QA_AUTOMATION (no `error CS`); the log names your classes in `[QA][bindings]` lines; no check crashes, and each failure says what is not mapped, bound or filled yet | the code checks run on this game |
| S3 Game map | `game_map.json` from the code (start from the checks' `scan\game_map_draft.json`) | the code checks | UNIT-MAP-001 and 002 pass with 901 and 902 caught; the generated `<Game>GameMap.g.cs` exists | names and paths for the adapter |
| S4 Expected results | the sheets from `templates\sheet`, filled with the tester; `Sync-Specs.ps1` | the code checks | spec sync PASS; the Code Scanner judged every row, and each FAIL is explained in the report format | tracking, unlock, IAP and level checks before any build |
| S5 Adapter core | bootstrap, adapter, screens, driver, fixtures, save snapshot, cheat panel locator (`assets\adapter`) | SELF, test build, CONTRACT on the phone | SELF PASS; the QA entry shows in the Cheat Panel; CONTRACT PASS (environment, screens, probes, idle footprint) | a safe test build and screen-aware runs |
| S6 Play and readings | ILevelPlay, IGameReadings, IUnlockProbe | Run all | each set runs (FLOW, TRK, REG, LVL); every failure is explained; known bugs are marked known | the phone suites and the Live Validator |
| S7 Unit bindings filled | tracking triggers, fixtures and unlock checks in the unit bindings | the code checks | UNIT-TRK, UNIT-UNL and UNIT-VAL pass with their controls caught; the stub marker is gone | tracking checked before any build |
| S8 Proven and handed over | STATUS, lessons, decisions | the R0.8 proof, Save to the kit | R0.8 PASS; the kit's store equals the game; `references/session-end.md` done | the next tester can use Part B |

S7 may run alongside S5 and S6: it needs only the game map and the expected results.

How the stages talk to the kit: `references/adapter.md` lists every contract the kit calls and what each must do.
`references/game-map.md` is the map's format and how to read each section out of the code.

## 5. How to work

- **One stage, one proof.** After each tool run, read the result files, not only the exit code. Use the code checks'
  `unit_report.md`, the scan report, the phone run's `summary.md`, and the proof's `contract_pc_*.json`. Then tell the
  tester in two or three plain sentences what passed and what did not.
- **Show the tester before moving on.** At each stage's done-when, show the evidence: a screenshot from the phone, the
  report line, or the file:line in the code.
- **Prefer the QA Tool buttons the tester uses** (`QA Tool.cmd` in the kit). The same jobs run by hand are listed in
  `references/ladder.md`. Set `QA_PROJECT_ROOT` to the game folder when you run kit scripts from the kit.
- **Keep the game map the single source.** The adapter reads names and paths from the generated map code. When a button
  moves, fix the map and run the code checks; do not patch the adapter.
- **Read the game code to understand it; never edit it.** Write what you learn into the game's
  `Automation\Docs\KNOWLEDGE_BASE.md` with file:line. Proven bugs go to its findings table and to the map's `knownBugs`.
- **Stop and ask** when a step would touch a game file, when the code and the tester's sheet disagree (whose fault is the
  tester's call), or when the kit cannot do something (`references/kit-gaps.md`).
- **Session end:** follow `references/session-end.md`. It covers the full check set, STATUS, lessons, Save to the kit,
  both commits and the next session's start message.

## 6. After every fix: write the lesson

When something went wrong and was fixed, add a lesson before moving on:
- to the kit's `docs\LESSONS.md` if it could happen on any game (tooling, Unity, Android, the kit itself);
- to the game's `Automation\Projects\<Game>\LESSONS.md` if it is about this game only.

Use the format at the top of `docs\LESSONS.md`. Write one lesson per mistake, and update an old lesson rather than add a
near-duplicate. If a lesson can become a check in the tools (a guard, a clear error), build the check too and name it in
the lesson's "Guard" line. The next game should not need the lesson at all.

## 7. Files in this skill

| File | Read it when |
|---|---|
| `references/ladder.md` | starting any stage, or the "game update" and "known game" paths |
| `references/game-map.md` | writing or fixing `game_map.json` (S3) |
| `references/adapter.md` | writing bindings, the adapter, play and readings (S2, S5, S6, S7) |
| `references/kit-gaps.md` | a WORK or GAP row in the facts, or the kit cannot do something |
| `references/troubleshooting.md` | any check fails, or a tool refuses to run |
| `references/session-end.md` | the end of every session |
| `scripts/Get-OnboardState.ps1` | the start of every session, and after each stage |
| `scripts/Get-GameFacts.ps1` | S0, and whenever the game's packages or SDKs change |
| `scripts/Export-Skill.ps1` | after changing this skill: rebuilds `QA-Kit\dist\qa-onboard.zip` |
| `assets/bindings/ScanBindings.cs.txt`, `UnitBindings.cs.txt` | S2: copy into the game (paths in each file's header), name them `<Id>ScanBindings.cs` and `<Id>UnitBindings.cs`, replace `__GAME__` with the game id |
| `assets/adapter/__GAME__*.cs.txt` (bootstrap, adapter, screens, driver, fixtures and save, Cheat Panel) | S5: copy into `Assets\_Automation\<Id>\Adapter\`, replace `__GAME__` in the names and the text, drop `.txt` |
| `assets/game_map.template.json` | S3, when the code checks' draft is not there yet |

The stubs compile against the kit alone, and every TODO in them names its stage. The kit's
`tools\Test-KitOnBlankProject.ps1` proves it: a new Unity project with only the kit, a three-class sample game and
these stubs compiles, and the kit's checks run on it without a crash. Run it after any kit change, besides the full
check set on Dino Doku. To share this skill with another Claude, run `scripts/Export-Skill.ps1` and hand over
`QA-Kit\dist\qa-onboard.zip` with `dist\IMPORT.md`.
