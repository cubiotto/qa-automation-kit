# QA Automation Rule Set — DinoDoku (and the Athena internal testing SDK)

**Status:** v1.1 · 2026-09-29 · v1.0 agreed with the owner (answers in
[ARCHITECTURE_AND_PLAN_REVIEW.md §9](ARCHITECTURE_AND_PLAN_REVIEW.md#9-questions-and-answers)); v1.1 adds
Part E after the owner's change of direction (D-038 to D-043).
Verified against game 1.1.0 (versionCode 18), commit `32176a6`.

**Purpose.** This repo is a frozen copy of DinoDoku; the game gets no further versions. It exists to prove
two things to the studio: automation for a game is **easy to build**, and it **never affects the
developers' code**. If both are proven, QA gets access to the live projects. Rules that protect that proof
are marked ★.

**Direction (2026-09-29, D-038).** The work now has three parts, in this order:
1. the **Live Validator** (Part E, R15): an in-game tool where the owner types expected results, plays by hand,
   and the tool compares the live game against them (tracking, unlock flow, IAP);
2. **unit tests** (Part E, R16) of the game's code, driven by the expectations typed in the Validator (a Code
   Scanner plus data-driven tests; there are no feature documents, D-044), run before any build exists;
3. the automated suites (WP-07 onward), **paused**. They resume later and read the same expected-result files
   the Validator writes.

Parts A to D apply to all three.

**Keywords:** **MUST** = hard rule. **SHOULD** = the default; any deviation is logged in
[DECISIONS.md](DECISIONS.md). **MAY** = allowed.
Facts referenced here (paths, keys, line numbers) live in [KNOWLEDGE_BASE.md](KNOWLEDGE_BASE.md) (KB).
Report formats live in [REPORT_FORMATS.md](REPORT_FORMATS.md).

---

## Part A — Boundaries

### R0. Never touch the core game ★
- **R0.1 Game-owned** means every path outside the QA-owned paths in R3. Automation MUST NOT edit, move,
  rename, delete, re-save or "fix" game-owned files. That includes scripts, prefabs, scenes,
  ScriptableObjects, `Resources` data (levels, chapters, IAP catalog, `app_configs.bytes`),
  `ProjectSettings/**`, `Packages/manifest.json`, `packages-lock.json`, `FirebaseConfig/**`,
  the Beebyte options asset, `.gitignore` and `.gitattributes`.
- **R0.2** Bugs found by automation are *proven and handed to the owner* (KB §14), never patched by QA.
- **R0.3** Automation attaches only at runtime, through the hook ladder (R6). It MUST NOT use IL patching
  (Harmony etc.), asset post-processors that rewrite game assets, or editor tools that apply prefab/scene changes.
- **R0.4** The project MUST only be opened with the pinned editor **6000.4.11f1**. If opening it makes Unity
  rewrite a game-owned file (e.g. `packages-lock.json`, a ProjectSettings asset), revert it with
  `git restore` and never commit it. If it keeps happening, log it in DECISIONS.md.
- **R0.5** Anything that needs a shared file to change is a **Change Request** to the dev team, logged in
  DECISIONS.md. Both current ones are for live projects: CR-001 an Aegis Automation flavour, CR-002 an
  official test seam in Athena GameOps. The POC itself needs no change request (D-016).
- **R0.6** Automation code MUST be inert unless the define **`QA_AUTOMATION`** is set. The Core asmdef uses
  `defineConstraints`; every adapter file is wrapped entirely in `#if QA_AUTOMATION`. A normal build
  compiles zero automation code.
- **R0.7** Automation code MUST never reach a store build. An editor build-guard in our folder (read-only
  checks) fails any build that has `QA_AUTOMATION` together with `FIREBASE_PROD`, or `QA_AUTOMATION` without `CHEAT`.
- **R0.8 ★ Non-invasiveness proof.** Run before every demo or hand-off; the output is the Contract report
  (REPORT_FORMATS §9):
  1. `git diff --name-only 32176a6 -- . ':!Automation' ':!Assets/_Automation' ':!Assets/_Automation.meta'`
     prints nothing, and `git status` shows no modified game-owned file.
     The game's own build tooling rewrites some tracked files (Firebase config copy, EDM4U resolver; list in
     EXECUTION_PLAN §7). Those are restored after every build, and the proof shows that a plain build and an
     automation build with the same Firebase environment change exactly the same files.
  2. A build without `QA_AUTOMATION` contains no automation code: no `QA.Automation.Core` assembly and no
     `QA.Automation.*` type in Assembly-CSharp (checked by an editor script in our folder).
  3. With `QA_AUTOMATION` on and no run started, automation is **passive**: the list of hooks active while
     idle is documented, and none of them writes game state.

### R1. Phones and tablets first
- **R1.1** Every suite MUST run on the dedicated Android test devices (2–3 phones and tablets), launched
  from the in-game Cheat Panel, with no PC connected during the run. **Android only.** The Live Validator
  (R15) runs the same way. Unit tests (R16) are the one exception: they run in the Unity Editor before a build
  exists, by design.
- **R1.2** The Cheat Panel entry is **injected at runtime** into `CheatMenuUI`'s scroll content, found by
  hierarchy path. It is never added by editing `CheatMenuUI.cs` or its prefab. If injection fails, the
  runner stays reachable through the debug-console command `qa.open` and logs why injection failed.
- **R1.3** Every test declares an **execution tier**:
  - **T1 Auto**: no human involvement.
  - **T2 Assisted**: a human does one named step the app cannot do itself (closing a real ad, confirming
    the Google Play purchase sheet, returning from the browser). The runner prompts for it *before* the step.
  - **T3 PC-assisted**: needs adb (logcat capture, clearing app data, airplane mode, relaunch).

  A T2/T3 test MUST NOT be reported as fully automated.
- **R1.4** The same suites SHOULD also run in Editor Play Mode for fast iteration. Editor-only differences
  (mouse input path, no native ads, no IAP tracking in the Editor) are declared per test.
- **R1.5** The runner journals progress to `persistentDataPath`, so a run survives pause, kill and relaunch
  and resumes on next launch.
- **R1.6** Each automation release is run on at least one phone and one tablet. Reports record the device
  class, screen size, aspect ratio and safe area.

### R2. Source of truth
- **R2.1** For DinoDoku, the oracle is the **current game code at `32176a6`**. The owner confirmed its unlock
  flow and its tracking are tested and correct (2026-09-28). Expected behaviour is captured as
  **Baseline Specs** (JSON), and every expected value cites its `file:line`.
- **R2.2 Self-contradiction exception.** When the code breaks a promise it makes itself, the spec encodes
  the evident intent and links the finding. Examples: a "Remove Ads" product that leaves ads on, a button
  bound to a missing method, a reward that repeats forever, a crash. That test reports **KNOWN** until the
  finding is resolved.
- **R2.3** Specs keep a `source` field, so the same format can point at a GDD or tracking plan in live projects.
- **R2.4** When a test and its spec disagree, the test fails and names both values. Nobody edits a spec to
  make a test pass unless they cite a source.
- **R2.5** **Template residue** is never an oracle (KB §15): `C.cs`, `Global.cs`, `TrackingManager`,
  `iap_bundles_android.txt`, and Atom modules the game never instantiates.
- **R2.6** Specs and reports use **canonical IDs**, mapped to the code, UI and tracking names
  (e.g. `booster.hint` ↔ `HintBooster` ↔ "Brush" ↔ `broom`). See KB §2.

## Part B — Structure and builds

### R3. Folder structure and ownership (approved 2026-09-28)
```
Dino-Automation-Test/
├─ Automation/                         QA-owned, outside Unity (no .meta files)
│  ├─ README.md
│  ├─ Docs/                            RULES, KNOWLEDGE_BASE, REPORT_FORMATS, ARCHITECTURE…, DECISIONS, SIGNATURE_INDEX
│  ├─ Tools/                           optional PowerShell 5.1 helpers: install build, pull reports, logcat, R0.8 check
│  └─ DebugLogs/                       runs pulled from devices (git-ignored through its own .gitignore)
│     ├─ <yyyy-MM-dd>_<device>_<runId>/
│     └─ contract/                     PC-side R0.8 reports (contract_pc_<ts>.json)
├─ Builds/QA/                          QA APKs + .build_info.json + .tooling_changes.txt + logs/ (git-ignored by
│                                      the game's own /Builds/ rule; approved 2026-09-28, D-024)
├─ Assets/_Automation.meta             QA-owned (Unity creates it with the folder)
└─ Assets/_Automation/                 QA-owned Unity code and baked specs
   ├─ Core/                            QA.Automation.Core.asmdef: game-agnostic runner, input, probes, reports
   ├─ Adapters/AthenaGameOps/          no asmdef → compiles into Assembly-CSharp; shared by every Athena game
   ├─ Adapters/DinoDoku/               no asmdef → Assembly-CSharp; the only DinoDoku-specific code
   ├─ Suites/                          test definitions per module (FLOW, IAP, LVL, REG, TRK, CONTRACT)
   ├─ Configs/Source/                  owner data CSVs + import_report.md (Import-Specs.ps1; SPEC_AUTHORING.md)
   ├─ Configs/Specs/                   JSON specs (tracking_plan, unlock_flow, manifest, …). NOT a Resources
   │                                   folder: copied into Resources only while an automation build runs (D-026)
   ├─ UI/                              our own prefabs: Cheat Panel entry, run HUD, results viewer
   └─ Editor/                          editor-only: build guard, R0.8 checks, data lint menu, spec validators
```
- **R3.1** New top-level folder types need owner approval. If it's unclear where a file belongs, ask first.
- **R3.2** Device output goes to `persistentDataPath/QAAutomation/Runs/<runId>/` (file list: REPORT_FORMATS §1).
- **R3.3** Naming:
  - `runId` = `yyyyMMdd-HHmmss_<suite>_<version>`.
  - Test IDs = `<MODULE>-<AREA>-<NNN>`, e.g. `FLOW-UNLOCK-001`, `IAP-REMOVEADS-003`, `LVL-DATA-010`,
    `REG-SETTINGS-002`, `TRK-GAMEOVER-004`, `CONTRACT-HOOK-001`.
  - Test identity MUST come from attribute strings, never from member names (Beebyte renames them, R5).

### R4. Build flavour and environment isolation
- **R4.1** Automation runs only on an **Automation build**: `CHEAT` + `QA_AUTOMATION` + `FIREBASE_DEV`
  (without `FIREBASE_PROD`), Android IL2CPP. For the POC it is built locally with the method chosen by spike
  S9 (a QA-owned Build Profile or a QA build script), and R0.8 must still pass afterwards. It is signed with
  the Android debug keystore, because the committed keystore path points at a developer's Mac. In a
  dev-owned live project, the same flavour would come from Aegis (CR-001).
- **R4.2** Test traffic MUST NOT reach production. At run start the runner checks, and aborts on failure:
  - Firebase project = the **Dev** project (`FirebaseConfig/Dev`);
  - Adjust environment = sandbox;
  - IAP receipt service = dev (implied by `CHEAT`, KB §12).
- **R4.3** Purchases use the fake store (T1), or the studio's Google Play test account on a build installed
  through **Internal App Sharing** (T2; the owner uploads it). Never real money.
- **R4.4** The build under test SHOULD be the same obfuscated IL2CPP build players get, apart from the
  defines above. A run with obfuscation disabled is tagged as such and is not release evidence.
- **R4.6** Only **Automation builds** (with `CHEAT`) are launched on a device. The `QA-Baseline-Dev` APK is for
  static proof only (the differential check and the APK scan). Without `CHEAT`, the game hard-codes Adjust
  **Production** (`Athena/GameOps/AthenaApp.cs:548`) and the receipt API **Production** (`:486`), even with
  Firebase Dev. Learned 2026-09-28 (KB §16).
- **R4.7** Every log captured from a device is masked before it's stored or shown. The AppLovin MAX SDK prints
  its SDK key at init (`[AppLovinSdkInitializationConfiguration] Initializing with key: …`), the game logs
  its Facebook App ID (`[Adjust] Meta referrer integration …`), and Firebase config ids and API keys can
  also appear (R11).
- **R4.5** Every report records build identity: version, versionCode, defines, commit, Unity version,
  device model and OS, spec versions.

## Part C — Engineering rules

### R5. Obfuscation- and IL2CPP-safe code
Beebyte obfuscates **every** build (not only release) and renames classes, methods, fields, properties and
events in `DinoDoku`/`Atom`/`Athena` (KB §12).
- **R5.1** No name-based reflection into game code: `Type.GetType("…")`, `GetField("_x")`, `SendMessage`,
  `Invoke("Name")`. It works in the Editor and breaks on the device.
- **R5.2** Game access goes through the adapter using **compile-time references**. Beebyte renames both
  sides consistently, so these survive.
- **R5.3** If a private member is unavoidable, use **shape-based lookup**: select by type/signature, assert
  exactly one match, fail loudly. Record it in DECISIONS.md as a fragile hook.
- **R5.4** UI is located through stable data: GameObject names/paths, concrete `UIController` types, and
  Button persistent-call targets. Never through private fields.
- **R5.5** JSON-mapped types (specs, reports) live in the Core asmdef, which Beebyte doesn't process.
  Confirmed by spike S4 on 2026-09-28 (D-030): Beebyte's `assemblies` list is `Assembly-CSharp.dll` only.
  Test classes in Assembly-CSharp **are** renamed, so test identity always comes from `[QATest]` strings (R3.3).
- **R5.6** No Harmony, `Reflection.Emit` or dynamic proxies (IL2CPP). Our own reflection needs are
  protected by a `link.xml` inside our folder.

### R6. Hook ladder: always use the highest rung that works
1. **Public game/SDK API and events**: `AthenaApp` ad events, `AnalyticsManager.AddAgent`,
   `SaveDataManager`, `UIManager`, singleton `Instance` properties.
2. **Public Unity APIs**: `BaseInputModule.inputOverride`, `ExecuteEvents`, `Time`, `PlayerPrefs`,
   `Application.logMessageReceivedThreaded`, `StandardPurchasingModule`.
3. **Hierarchy lookup** by GameObject name or component type.
4. **Shape-based reflection** (R5.3). Needs a DECISIONS entry. The fake-ad-manager swap sits here:
   allowed only after spike S2 **and** owner approval.
5. **Compile-time shadowing**: the global-namespace `Input` shim for board taps, Automation builds only.
   Allowed only after spike S3 **and** owner approval.

Never: editing files, IL patching, replacing assets.

### R7. Test design
- **R7.1 Deterministic setup.** Each test starts from a named **fixture** (save state + tutorial flags),
  never from whatever was already on the device.
- **R7.2 Isolation.** Snapshot PlayerPrefs before a run and restore after. Tests don't depend on order,
  except explicitly chained *journeys*.
- **R7.3 No sleep-as-sync.** Use `WaitUntil(condition, timeout)` with a named condition. A fixed wait is
  allowed only to reproduce a spec'd duration (e.g. the interstitial cooldown).
- **R7.4 Timeouts everywhere.** A timeout reports the last screen, the last 50 log lines and a screenshot.
- **R7.5 Time acceleration** (`Time.timeScale`) only inside declared idle windows, never during input
  sequences: the double-tap window is 0.3 s of *scaled* time (KB §4).
  The runner's own clock uses unscaled time, because the game sets `timeScale = 0` when paused.
- **R7.6 Two input levels.**
  - **L-API** calls game methods; used for data-driven bulk checks.
  - **L-INPUT** injects pointer/touch; used for user-facing flows.

  Every user-facing feature has at least one L-INPUT test.
- **R7.7 No silent retries.** Retries are logged. A test that only passes on retry is **FLAKY** and
  quarantined, not green.
- **R7.8 Assertion messages** say: `expected <X> (source: <spec ref>) but was <Y>`.

### R8. Oracles, and proving a test can fail
- **R8.1** Every probe (event recorder, ad monitor, screen detector, log monitor) self-tests at run start
  and proves it can observe. A probe that can't fire fails the run, because a silent log usually means a
  broken instrument, not a healthy game.
- **R8.2** Every assertion type has a **negative control** in the SDK self-test suite: a planted
  violation that must turn red.
- **R8.3** Any `Error`/`Exception` logged during a test fails it, unless it's on the allowlist (KB §13).
  Every allowlist entry states why.
- **R8.4** Visual checks produce screenshots for human review. Automated visual checks are limited to
  measurable facts (on-screen bounds, non-null sprites, active states).

### R9. Observability: ship a debug path with every feature
- **R9.1** Log lines are tagged `[QA][<module>]`: one per step start and end, including the numbers that
  decided the outcome.
- **R9.2** Debug-console commands (IngameDebugConsole `AddCommand`): `qa.status`, `qa.screen`,
  `qa.events [n]`, `qa.ads`, `qa.save`, `qa.run <suite>`, `qa.stop`, `qa.open`.
- **R9.3** Switches that make rare paths common (fixtures, timeScale windows, fake ad/IAP seams) are
  applied only at runtime, never by editing game constants.
- **R9.4** Screenshot on every failure. In `trace` mode, also on every screen transition.

### R10. Reports
- **R10.1** Every suite run produces **one report in the format of its test type** (REPORT_FORMATS.md):
  the common envelope plus a module section, as JSON (machine) and HTML (human), plus a Markdown summary.
  A summary is also shown inside the Cheat Panel.
- **R10.2** Every failure carries a **Finding Evidence block**: steps to reproduce, expected (with source),
  actual, evidence and frequency. The owner can write the defect report straight from it.
- **R10.3** When a run is pulled to a PC, it goes to `Automation/DebugLogs/<date>_<device>_<runId>/`.
  `DebugLogs` is git-ignored.
- **R10.4** Reports never contain secrets. Values are masked by key list; receipts are hashed or truncated.

### R11. Safety and privacy
- **R11.1** Never print or copy these into logs, docs or reports: `app_configs.bytes` values, the
  save-data encryption key, Adjust tokens, receipt-API credentials, full store receipts.
- **R11.2** No personal data in reports. Device serials are hashed; account emails are never logged.
- **R11.3** No uploads to external services from automation without an approved decision.

## Part D — Scale and process

### R12. SDK portability
- **R12.1** Core has no knowledge of any game. Everything game-specific sits behind adapter interfaces:
  `IGameDriver`, `IScreenMap`, `IStateFixtures`, `IProgressionModel`, `ILevelSolver`, `IAdSeam`,
  `IIapSeam`, `IAnalyticsTap`.
- **R12.2** Each game has a **Game Manifest** (JSON) declaring its features, screens, ad placements,
  IAP entry points, currencies and spec files. Generic suites (ads, IAP, tracking, settings, rewarded
  currency grants) are driven by it.
- **R12.3** The next games use the same Athena GameOps + Atom + Beebyte stack (owner, 2026-09-28), so the
  Athena adapter is shared by all of them. Game adapters are the only per-game code. Level completion stays
  game-specific.
- **R12.4** The SDK uses semver. Each game pins a version; a breaking change ships with a migration note.

### R13. Contract Check
- **R13.1** DinoDoku gets no further versions, but the **Contract Check** suite still runs first in every
  session: all hooks resolve, all screens are detectable, specs match the build. If it's red, nothing else runs.
- **R13.2** Contract Check is also the first suite to pass when the SDK is ported to a live project.

### R14. Working agreements
- **R14.1** Plan and index before code. Each component gets a build order and a signature index
  (`Docs/SIGNATURE_INDEX.md`) before implementation. The index is checked mechanically against the source.
- **R14.2** One component per session: build, test, commit, stop.
- **R14.3** Findings get an ID (`F-###`) and a status: `open` → `proven` (by an automated test or a recorded
  repro) → `handed off`, or `rejected`. No "suspected" labels. The owner writes and files the defect reports;
  QA automation proves.
- **R14.4** Every decision, and every exception to these rules, goes into DECISIONS.md with a date and reason.
- **R14.5** Commands handed to the owner are Windows PowerShell 5.1-compatible (no `&&`).
- **R14.6 ★ Authoring stays easy.** A new test on an existing screen needs only a test class with an ID
  attribute and a few steps, with no change to Core. A test that needs a Core change reveals a Core gap:
  log it and fix it in Core.

## Part E — Live Validator and unit tests (added 2026-09-29, D-038 to D-043)

### R15. Live Validator (in-game, manual play)
- **R15.1 What it is.** An in-game overlay in the automation build (D-039), opened from the QA panel, on the
  devices and in Editor Play Mode. The owner types the expected results, plays the game by hand, and the tool
  compares what the running game actually does against them, live. It never exists in a plain build (R0.6).
- **R15.2 Scope:** **tracking**, **unlock flow** (with the screens and popups around it), **IAP**. Nothing else
  until the owner extends it.
- **R15.3 Expected results are typed in the tool** (D-040). The first time, it opens **pre-filled** with the
  baseline built from the code at `32176a6` (D-028, D-037), and the owner edits, adds or deletes from there.
  - Every expectation keeps a `source`: `code@32176a6 <file:line>` for the pre-filled ones, `owner <date>` once
    edited.
  - Expectations are **frozen values** (D-037). The tool MUST NOT fill or change an expectation from what the live
    game does: no "accept actual as expected" button. Otherwise a seeded bug would become the expectation.
- **R15.4 Data integration.** What the tool saves is the same `qa-spec/1.0` JSON the automated suites read
  (SIGNATURE_INDEX §5.1: `tracking_plan`, `unlock_flow`, plus a new `iap_spec`). One schema, one rule vocabulary,
  one evaluator for the tool and the scripts.
  - On the device it saves to `persistentDataPath/QAAutomation/Specs/<name>.json`. That copy overrides the baked
    one on that device. Each save increments `revision` and keeps the previous file in `Specs/history/`.
  - The owner copies the files to the PC by hand (D-032). `Pull-Specs.ps1` puts them in `Configs/Specs/`, where
    they are committed and baked into the next build. The CSV importer stays for bulk edits.
  - **One master (D-058):** `Configs/Specs/*.json` in git. The CSV and the device are ways to edit it; an edit is
    taken from the side that changed (content fingerprints), a conflict stops for the owner, and nothing overwrites
    the other side's edit silently. `Sync-Specs.ps1` does it all; `Test-SpecSync.ps1` is red on any drift.
- **R15.5 Passive observer.** Actual results come only from the hooks that already exist (R6): the L1 event
  recorder, the ad events, the screen map, save data and UI objects. In a validation session the tool writes no
  game state and applies no fixture, unless the owner picks one explicitly.
- **R15.6 Verdicts.** Each expectation is shown live as one of:
  - `PASS`;
  - `FAIL` (expected vs actual and the source, R7.8 form);
  - `PENDING` (not triggered yet);
  - `NOT SEEN` (the session ended without it);
  - `UNEXPECTED` (observed but not expected: an event not in the plan, or a param not in the spec).

  Every FAIL gets a screenshot and a Finding Evidence block (R10.2).
- **R15.7 Tracking.** Every event the recorder captures is checked when it arrives:
  - against its event spec (required params, types, rules, conditions);
  - against the Firebase limits (REPORT_FORMATS §8.2);
  - when the owner has picked a **scenario**, against that scenario's expectations. The tool shows the step to
    do next and checks the events of that step.
- **R15.8 Unlock flow and UI: on-screen facts** (D-041). At each checkpoint (screen change, entering gameplay,
  level change) the tool compares three things:
  1. the expected state (spec);
  2. the code state (e.g. `UserData.Level`, whether the booster is usable);
  3. what is really on screen: which screen or popup is visible, whether the lock object is shown, the label text
     (e.g. "LEVEL 3"), and whether a button is inside the screen, active and not covered (raycast).

  A mismatch between the code state and the screen is a FAIL too ("code says unlocked, screen shows a lock").
  There is no image comparison.
- **R15.9 IAP** with the studio's Google Play test account on an Internal App Sharing build (D-019). Checked:
  - the store initialises;
  - the product is fetched with a price;
  - the entitlement at start and the restore notice;
  - the ad behaviour with Remove Ads owned.

  The missing purchase entry point is recorded as evidence for F-002 (entry-point inventory). **Proposed
  (D-045):** a script opens the Remove Ads popup with the game's own `RemoveAdsPopupUIManager.ShowUI()` (no game
  button leads there), then taps Buy by a real tap, found by name. The Google Play sheet is Android system UI that
  the game can't tap, so a person confirms it (T2) or adb taps it from the PC (T3). The result is judged:
  notice, Remove Ads flag, ads blocked (F-001), `bi_business_event`.
- **R15.10 Sessions and reports.** A validation session is a run: it has a journal (it survives a kill) and
  produces the REPORT_FORMATS §10 report in `Runs/<runId>/` (D-032).
- **R15.11 Debug path (R9).** Before a session the tool proves its instruments with a planted event. It must come
  out FAIL (R8.1, R8.2), otherwise the session doesn't start. Console: `qa.validate start|stop|status`.
- **R15.12 Easy authoring (R14.6).** Adding or changing an expectation needs no code and no build.

### R16. Unit tests (pre-build)
- **R16.1** Unity Test Framework (D-043):
  - **Edit Mode** for pure logic: the level file parser, configs, data classes and static helpers;
  - **Play Mode** for manager logic: the game objects are created in a test scene.

  They run in the Editor before any build (`Invoke-UnitTests.ps1`, batchmode, NUnit XML plus a summary). This is
  the R1.1 exception.
- **R16.2 Expected behaviour comes from the expectations typed in the Live Validator** (D-044). There are no
  feature documents: the owner's expectations *are* the spec, frozen when saved (D-037). Two layers read them:
  - **Code Scanner** (static, Editor, no Play Mode). It scans the game's code and data: constants, the tracking call
    sites with their event and param names, PlayerPrefs keys, product ids, button bindings in prefabs, and level and
    chapter files. That gives **code facts**, each with a `file:line`, compared to the expectations **before a
    build**. Example: expected hint unlock level 3, code `GameConfigs.cs:19` says 4 → FAIL.
  - **Data-driven unit tests.** One generic test template per kind of expectation (tracking param building,
    unlock rule, level data, IAP catalog). Every expectation becomes a test case that runs the real game function in
    Edit or Play Mode, for what a scan can't see (values computed at runtime, conditional params).

  A scan only reports what the code contains, never what it *should* contain. Fresh code facts never overwrite
  an expectation.
- **R16.3 Never touch the game code (R0).** Tests only call the game's code.
  - No refactor for testability, no `InternalsVisibleTo`, no change to game asmdefs or settings.
  - A private member may be reached only by shape (R5.3), logged in DECISIONS.
  - Logic that can't be tested without changing the game is a **testability finding**, and a change request for
    live projects.
- **R16.4 Placement:** a QA-owned folder, `Assets/_Automation/UnitTests/`. All game code compiles into
  Assembly-CSharp, which an asmdef can't reference, so spike **S11** decides the assembly setup. It MUST NOT need a
  ProjectSettings or package-manifest change. **S11 result (D-047):** test files go in `Assets/_Automation/UnitTests/Editor/`
  with no asmdef (they compile into Assembly-CSharp-Editor, gated by `QA_AUTOMATION`); a Play Mode case is an Edit
  Mode `[UnityTest]` that yields `EnterPlayMode`. Run them with `Invoke-UnitTests.ps1`.
- **R16.5** Unit tests never reach a player build. R0.8 check 2 is extended to prove it.
- **R16.6 IDs and controls:**
  - IDs are `UNIT-<AREA>-<NNN>`, and every test case names the expectation it checks (spec, row, revision).
  - The unit harness has its own planted-failure controls (R8.2), so a green result means something.
- **R16.7** `Build-QA.ps1` SHOULD run the unit tests first, and stop on a failure unless `-SkipUnitTests` is given.
