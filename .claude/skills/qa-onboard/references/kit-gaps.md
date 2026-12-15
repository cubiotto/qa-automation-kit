# What the kit cannot do yet, and what to do about it

`Get-GameFacts` prints WORK and GAP rows that link here. For each gap: how you know, why, and what to do. A fix
that changes a game file (`Packages\manifest.json`, `ProjectSettings\`, a game script or plugin) is the developers'
change: stop and ask the tester, who asks them. A fix in the kit is yours: make it in the kit, prove it on Dino Doku
(the full check set) and on a game without Dino Doku's features (`tools\Test-KitOnBlankProject.ps1 -From <a game that
runs the kit>`), write a lesson, and bump the kit version when it changes what a game must provide.

Contents: [Tools and project](#tools-and-project) · [Packages](#packages) · [Game code](#game-code) ·
[What the checks cover](#what-the-checks-cover) · [Fixed in kit 0.2.0](#fixed-in-kit-020)

## Tools and project

<a id="unity-version"></a>
### Another Unity version
- **You see:** the Unity row is WORK (another Unity 6 patch) or GAP (older than Unity 6).
- **Why:** the kit is proven on 6000.4.11f1. Its build profiles use the Unity 6 Build Profiles API, so the kit's
  editor tools do not compile on older versions.
- **Do:** another Unity 6 patch: use the game's pinned version, run the full check set, and note the version in
  STATUS. Older than Unity 6: GAP. Ask whether the game is moving to Unity 6 before onboarding.

<a id="android-only"></a>
### Android only
- **You see:** the build target is not Android.
- **Why:** builds, installs, phone runs and the R0.8 proof all work on APKs through adb.
- **Do:** onboard the Android build only. The code checks (S2 to S4, S7) work whatever the target.

<a id="no-git"></a>
### No git
- **You see:** the git row is GAP.
- **Why:** the code checks and builds stamp the game commit, refuse to run while game files are changed, and the
  R0.8 proof's check 1 compares git trees. The frozen commit is a git commit.
- **Do:** ask the developers for a git copy of the game. Never create a repository in their folder without asking.

## Packages

Adding a package means editing `Packages\manifest.json`: a game change. Ask.

<a id="newtonsoft"></a>
### No Newtonsoft JSON
- **You see:** the Newtonsoft row is GAP.
- **Why:** the code checks read and write JSON with it, the phone suites' tests need it, and the save snapshot uses it
  with fixed names (obfuscation).
- **Do:** ask the developers to add `com.unity.nuget.newtonsoft-json` (Dino Doku uses 3.2.2). Many SDKs bring it, so
  check the facts first.

<a id="test-framework"></a>
### No Test Framework
- **You see:** the Test Framework row is GAP.
- **Why:** the code checks are Edit Mode and Play Mode tests.
- **Do:** ask the developers to keep `com.unity.test-framework` (Dino Doku uses 1.6.0). Projects made from Unity Hub's
  templates have it; a project made with `-createProject` in batch mode does not.

<a id="ugui"></a>
### No uGUI
- **You see:** the uGUI row is GAP, or `error CS0234` says `UI` or `EventSystems` does not exist in `UnityEngine`.
- **Why:** the QA panel, the Cheat Panel entry, the kit's taps and the In-game Debug Console are uGUI
  (`UnityEngine.UI`, `UnityEngine.EventSystems`).
- **Do:** ask the developers to add `com.unity.ugui` (Dino Doku uses 2.0.0, which holds TextMeshPro in Unity 6). Hub
  templates have it; a `-createProject` project does not.

<a id="console"></a>
### No In-game Debug Console
- **You see:** the console row is GAP: no `IngameDebugConsole.Runtime` assembly.
- **Why:** the kit's core assembly references it for the `qa.*` commands (`qa.open`, `qa.status`, `qa.run`...).
  Without it the kit does not compile.
- **Do:** ask the developers to add the plugin (the studio's games enable it in CHEAT builds). A kit that
  works without it needs a define set by the build profiles, the way `QA_ATHENA_GAMEOPS` is: a kit change, not done yet.

## Game code

<a id="asmdef"></a>
### Game code in assembly definitions
- **You see:** the asmdef row lists the game's assemblies that are not auto-referenced.
- **Why:** the adapter compiles into Assembly-CSharp so it can name the game's types. Assembly-CSharp sees only
  auto-referenced assemblies.
- **Do:** ask the developers to let the assemblies the adapter needs be auto-referenced, or give the adapter its own
  assembly definition that references them, with the `QA_AUTOMATION` define constraint. The second is a kit change:
  the kit and the profiles assume the adapter is in Assembly-CSharp, so prove it with the full check set.

<a id="other-sdk"></a>
### Another analytics SDK
- **You see:** the SDK row is WORK: no Athena GameOps.
- **Why:** the kit's event taps, ad events and environment facts are written for Athena GameOps. They compile only
  with `QA_ATHENA_GAMEOPS`, so the kit still compiles without Athena, but nothing records events.
- **Do:** in the scanner bindings, bind the game's own send methods as `Sinks`. In the adapter, write a tap that uses
  the SDK's own listener and calls `QAProbes.Events.Add`, and an `QAEnvironment.Provider` that reads the facts
  (`adapter.md`, "Event taps" and "Environment facts"). If the SDK has no listener, ask: changing the game's calls is
  the developers' decision.

<a id="no-cheat-panel"></a>
### No Cheat Panel, or no static Instance
- **You see:** the Cheat Panel row is WORK or GAP.
- **Why:** testers open the QA panel from a button the adapter adds to the game's Cheat Panel. The generated map reaches
  the panel as `<Type>.Instance`.
- **Do:** without a panel, testers open the QA panel with the console command `qa.open`; leave the map's `cheatPanel`
  out and drop the locator from the bootstrap. A panel with no static `Instance`: GAP for now (the generator would need
  a find-by-type path, a kit change). Also without a panel, the map's `ads.toggle` has nowhere to live: unattended runs
  cannot switch ads off, so keep them short and watched.

<a id="rule-words"></a>
### Game rules on a board
- **You see:** a game rule's "when" happens on the board, not on a button, popup or event.
- **Why:** the `cells` kind of happening knows Dino Doku's board words only (`fossil`, `wrong`).
- **Do:** use `button`, `popup` or `event` happenings where you can. A new board word is a kit change in the readings.

<a id="levels-format"></a>
### Level files
- **You see:** the game keeps its levels in another format (ScriptableObjects, JSON, generated).
- **Why:** the scanner's level reader knows Dino Doku's `lvN.csv` files and chapter JSON only.
- **Do:** leave `LevelsFolder` and `ChaptersFolder` empty in the scanner bindings (kit 0.2.0 reads nothing then), and
  check levels with the unit bindings' `LoadLevel` and `LevelExists`, which use the game's own parser.

## What the checks cover

<a id="purchases"></a>
### Purchases
The kit checks the IAP catalog in the code (UNIT-IAP) and that test builds use the development receipt service. It
never buys on a device.

<a id="skipped-controls"></a>
### A control with nothing to plant
- **You see:** the code checks say CONTROL MISMATCH for UNIT-MAP-901/902 or UNIT-SCAN-901/902 on a new game.
- **Why:** these controls plant a fault in the game's own data: the map's Play action, the first sent event, the first
  passing unlock row. Until those exist, the control is skipped, and a skipped control counts as a mismatch: a check
  that has never failed proves nothing.
- **Do:** nothing. It clears when the map has a Play action with a button path (S3), the scan finds a sent event
  (S2 with `Sinks`), and an unlock row passes (S4).

## Fixed in kit 0.2.0

These no longer block a new game:
- The kit finds the game's bindings by itself (exactly one public class per contract).
- `obfuscated` comes from the game map (`env.obfuscated`); null means not checked.
- A game without Adjust or an IAP receipt service sets `QAEnvironment.Expected.AdjustSandbox` or `IapReceiptDev` to
  null at boot, and that fact is not checked (before, CONTRACT-ENV-001 could never pass).
- Empty `IapCatalog`, `LevelsFolder` and `ChaptersFolder` are skipped (before, the scan stopped on them).
- UNIT-SCAN-001 asks only for the kinds of fact the scanner bindings bind: no `IapCatalog` means no products are
  looked for, and the same for levels, chapters, buttons (`PrefabRoots`) and tracking sites (`Sinks`). A planted
  control with no row of its kind to plant on says NOT RUN and is not counted. Before, a game without IAP, level
  files or scenarios could never pass, and a game without a tracking plan crashed the whole scan (L-017).
- A missing expected-results file says what to do (fill the sheet, then `Sync-Specs.ps1`, stage S4).
- The build profiles are created by the code checks from the installed kit.
- Dino Doku's own facts left the kit's tests (UNIT-SCAN-003 lives in the game now).
