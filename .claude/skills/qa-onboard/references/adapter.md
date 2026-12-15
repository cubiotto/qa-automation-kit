# The bindings and the adapter: what the kit calls

Contents: [Where each piece lives](#where-each-piece-lives) · [How the kit finds them](#how-the-kit-finds-them) ·
[Scanner bindings (S2, S4)](#scanner-bindings-s2-s4) · [Unit bindings (S7)](#unit-bindings-s7) ·
[Bootstrap wiring (S5)](#bootstrap-wiring-s5) · [Core contracts (S5)](#core-contracts-s5) ·
[Environment facts](#environment-facts) · [Play, readings, unlocks (S6)](#play-readings-unlocks-s6) ·
[Event taps](#event-taps) · [Obfuscation rules](#obfuscation-rules)

The worked example for every piece is `games\DinoDoku\Assets\_Automation\DinoDoku\` in the kit. The stubs in this
skill's `assets\` folder compile against kit 0.2.0 with no game of the studio at all: the kit's
`tools\Test-KitOnBlankProject.ps1` proves it on a new Unity project with a three-class sample game.

## Where each piece lives

| Piece | File in the game | Assembly | Stage |
|---|---|---|---|
| Scanner bindings | `Assets\_Automation\<Id>\UnitTests\Editor\Scanner\<Id>ScanBindings.cs` | Assembly-CSharp-Editor | S2, filled in S4 |
| Unit bindings | `Assets\_Automation\<Id>\UnitTests\Editor\DataDriven\<Id>UnitBindings.cs` | Assembly-CSharp-Editor | S2 stub, filled in S7 |
| Game-only unit checks | `Assets\_Automation\<Id>\UnitTests\Editor\...` (like Dino Doku's UNIT-SCAN-003) | Assembly-CSharp-Editor | any |
| Generated game map | `Assets\_Automation\<Id>\Adapter\Generated\<Id>GameMap.g.cs` (never edit by hand) | Assembly-CSharp | S3 |
| Adapter | `Assets\_Automation\<Id>\Adapter\*.cs` | Assembly-CSharp | S5, S6 |

Every file starts with `#if QA_AUTOMATION` and ends with `#endif`. The adapter sits in Assembly-CSharp because it must
name the game's types directly. If the game's code is in assembly definitions that are not auto-referenced, the adapter
cannot see it (`kit-gaps.md#asmdef`).

Namespaces: the adapter uses `QA.Automation.<Id>`; the bindings use the kit's own `QA.Automation.UnitTests.Scanner` and
`QA.Automation.UnitTests.DataDriven`, so they need no `using` lines.

## How the kit finds them

- **Editor (bindings):** the kit looks for exactly one public class that implements `IScanBindings` (and one for
  `IUnitBindings`) outside its own `QA.Automation.*` assemblies. The Unity log shows each pick:
  `[QA][bindings] scanner bindings: QA.Automation.UnitTests.Scanner.<Id>ScanBindings (Assembly-CSharp-Editor)`.
  None or two is an error in words, beginning `[QA][bindings] this game has ...`. A public static `Instance` field or
  property is used if the class has one, else a new object.
- **Phone (adapter):** nothing names the game's classes. The bootstrap runs by itself through
  `[RuntimeInitializeOnLoadMethod]` and fills the kit's static slots: `QAGame.Adapter`, `QAGame.Play`,
  `QAGame.Readings`, `QAUnlockMonitor.Probe`, the providers and the probes (next sections).

## Scanner bindings (S2, S4)

`IScanBindings` tells the Code Scanner where the game's facts are. Names and places only: never an expected value.
Every member must answer and never throw, because one throw stops the whole scan.

| Member | What to give | Read it from | Empty or null means |
|---|---|---|---|
| `Game` | the folder name under `Automation\Projects` (any case) | the profile | (required) |
| `SourceRoots`, `PrefabRoots` | the game's own code and prefab folders, without Plugins, SDKs and `_Automation` | Get-GameFacts | nothing scanned |
| `DefinesDropped`, `DefinesAdded` | defines the shipped game does not have, and the platform | keep the stub's | - |
| `Sinks` | analytics methods that send an event: name argument, parameters argument, receivers to skip | Get-GameFacts tracking calls | no tracking found |
| `LevelNames`, `MaxLevel` | names of the current level in code; the number of shipped levels | the save class; the level files | unlock checks see no levels |
| `Unlock(feature)` | per sheet feature: constant, file of the condition, polarity, label, tutorial | the screen code near `level < CONSTANT` | row NOT FOUND, "no binding for this feature" |
| `EntryPoint(screen)` | per reachable popup: prefab, opener type and method, a needed button | the popup's manager | row NOT FOUND |
| `ActionOrigins(action)` | per scenario action: the game methods its tracking paths start from | the event catalog's call sites | any path counts |
| `FlagOwner` | the save class whose members are flags | Get-GameFacts save types | heuristic only |
| `AdsGateFiles` | files whose code decides whether an ad shows | the ads manager | ads rows NOT FOUND |
| `IapCatalog`, `LevelsFolder`, `ChaptersFolder` | project-relative file and folders | the game's resources | nothing read (kit 0.2.0) |
| `KnownIssue(id)` | proven bugs: read `<Id>GameMap.KnownBugs` once S3 generated it | the game map | no known bugs |
| `UnusedCode` | template code the game never runs (files or folders) | the event catalog's never-called rows | - |

## Unit bindings (S7)

`IUnitBindings` runs the game's own functions in Edit Mode, with no SDK started. Until a member is bound, its rows
show as not runnable with the reason (an ignored case with a testability id), not as failures.

| Member | What it does | Rules |
|---|---|---|
| `NewGame()` | a stand-in game (`IUnitGame`): starts the game's own managers for one case and catches what its analytics manager sends; `Dispose` puts everything back | called only once a trigger is bound |
| `TrackingTriggers(event)` | one `TrackingTrigger` per call site that sends the event: `Id`, `Event`, `CallSite`, `Origin` (`File.cs:line` as the scan names it), `Run(game)` | never throw; empty = not bound |
| `ScenarioAction(action)` | the calls for a scenario step (`level.win`, `app.unfocus`...) | null = not bound |
| `Fixture(fixture)` | the level and tutorial state a fixture means | null = not bound |
| `UnlockNotRunnable(feature, out testability)` | null when the game's own function can decide the feature alone, else the reason | never throw |
| `Unlock(feature, levels)`, `TutorialShows(...)` | the state the game's function gives at each level | - |
| `LoadLevel(id)`, `LevelExists(id)` | the game's own level parser | called inside one check: an error fails that check in words |
| `Product(id)` | one product from the game's own IAP catalog | same |
| `KnownIssue(id)` | as in the scanner bindings | - |

Delete the `QA-ONBOARD-STUB` line when every TODO is bound: `Get-OnboardState` marks S7 done then. UNIT-TRK-004
cross-checks the triggers against the scan's call sites, so a trigger with a wrong `Origin` fails there.

## Bootstrap wiring (S5)

The bootstrap stub does all of this. Each line, and what fails without it:

| Line | Without it |
|---|---|
| `QASelfCheck.SignalAdapter("<Id>")` | SELF says there is no adapter |
| `QASelfCheck.Register("adapter.save_level_compile_time", ...)` | no proof the adapter reads the save by compile-time reference |
| `QAWords.Names[...]` from `<Id>GameMap.Names` | testers read ids instead of words on the QA screens |
| `QAKnownBugs.Use(<Id>GameMap.KnownBugs)` | a proven bug shows as a new failure on the phone |
| `QAEnvironment.Expected.FirebaseProjectId` and `.Obfuscated` | CONTRACT-ENV-001 cannot tell a test build from a live one |
| `QAEnvironment.Provider` (Athena: `AthenaEnvFacts.Install`) | every run that needs the environment is stopped: "environment provider" unknown |
| `QAGame.Adapter = <Id>Adapter.Instance` | the runner has no screens, driver, fixtures or save snapshot |
| `QAScreens.Provider`, `QAConsole.SaveProvider`, `QAPanel.StatusProvider` | `qa.screen`, `qa.save` and the panel's status line are empty |
| `QARunner.RegisterProbeCheck("screens", ...)` | runs that need the game start without proof the screens are read |
| `QAValidator.PlantEvent`, `QAValidator.RegisterInstrument(...)` | the Live Validator cannot prove its capture works |
| `QAGame.Play`, `QAGame.Readings`, `QAUnlockMonitor.Probe` (S6) | the level, rule and unlock sets say they are not wired |
| host `Poll()` each second: the taps' `TryInstall`, `QACheatPanelEntry.TryInject(locator, QAPanel.Open)` | no recorded events, no QA button in the Cheat Panel |
| `QAConsole.Register()` after the scene loads | no `qa.*` console commands |

Write the idle footprint (what the adapter adds while no test runs) in the bootstrap's comment. The R0.8 proof's
check 3 compares it, and it must never write game state.

## Core contracts (S5)

| Contract | Members | Notes |
|---|---|---|
| `IGameAdapter` | `GameId`, `Screens`, `Driver`, `Fixtures`, `State` | one static `Instance`; add a `GoHome` coroutine that backs out with the map's `back` actions |
| `IScreenMap` | `KnownScreens`, `CurrentScreen()`, `IsVisible(id)`, `Describe()` | ids from the map; find screens by controller type. Prefer the game's own UI manager's "on top" answer over the stub's guess |
| `IGameDriver` | `Actions`, `Do(ctx, action, args, level)`, `Snapshot()` | `InputLevel.LInput` taps the button's GameObject (`QAUIInput`), as a finger does. `InputLevel.LApi` calls the screen method from the map, for a covered button. Throw `QASkipException` with the reason for what cannot be done |
| `IStateFixtures` | `Ids`, `TimingOf(id)`, `Apply(ctx, id)`, `ForStartState(state, level)` | named starting states (`level_<N>`, `tutorials_done`...). Setting a level uses the game's own functions; until written, skip with the reason |
| `IStateSnapshot` | `Capture()`, `Restore(ctx, data)`, `Describe(data)` | the device's own save, taken before fixtures and put back after. Copy values as they are, never log them; fixed JSON names (obfuscation) |
| `ICheatPanelLocator` | `FindContentRoot()`, `FindTemplateButton(content)`, `SetLabel(entry, text)`, `Describe()`, `ClosePanel()` | from the map's `cheatPanel`; close the panel the way a player does |

All coroutines run on the kit's scheduler: `yield return` another `IEnumerator` nests it, and a throw becomes the step's
error. Use `QAWait.Seconds`, `QATimeoutException` and `QALog.Info("<module>", ...)` like the stubs.

## Environment facts

`EnvGuard` stops a run that needs the environment unless every expected fact is known and right:
- the Firebase project equals `QAEnvironment.Expected.FirebaseProjectId` (the map's `env.firebaseProject`);
- Adjust is in sandbox and the IAP receipt service is the development one. Kit 0.2.0: a game without one of them sets
  `QAEnvironment.Expected.AdjustSandbox = null` or `IapReceiptDev = null` at boot, and that fact is not checked;
- the build is obfuscated when the map's `env.obfuscated` says the shipped game is (null = not checked).

On an Athena GameOps game (`QA_ATHENA_GAMEOPS`, set by the build profiles when the game has the SDK),
`AthenaEnvFacts.Install(obfuscated)` reads the facts from the game's own log lines. On another game, set
`QAEnvironment.Provider` to a function that returns an `EnvFacts` and adds where each fact came from to `Evidence`.
Never read keys, tokens or receipts to get there.

## Play, readings, unlocks (S6)

Write these after S5 passes on the phone. Each has a Dino Doku file of 250 to 330 lines to follow.

| Contract | Members | Used by |
|---|---|---|
| `ILevelPlay` (`DinoLevelPlay.cs`) | `LevelCount`, `Level`, the Home, gameplay, win and lose screens and their actions (from the map's `roles`), `LevelReady`, `LevelExists(n)`, `StartFixture`, `FinishTutorial`, `WinLevel`, `Boosters`, `UseBooster`, `LoseLevel`, `LeaveAction`, `PlayMoves`, `Facts`, `Picture()`, `AdsOn`, `SwitchAdsOff` | the LVL set and every case that plays a level |
| `IGameReadings` (`DinoGameReadings.cs`) | `Features`, `Happenings`, `Look(t)`, `Stored(feature)`, `TakePresses()` | game rules in the Live Validator and the REG set (from the map's `displays` and `happenings`) |
| `IUnlockProbe` (`DinoUnlockProbe.cs`) | `Level`, `GameplayShown`, `Features`, `FeaturesAt(checkpoint, screen)`, `Read(feature, checkpoint)`, `Constant(feature)` | the unlock checkpoints (from the map's `unlocks`) |

`WinLevel` and `LoseLevel` may use the game's own functions (L-API): a test that wins a level by tapping every cell
proves nothing more and takes minutes. Say in the report which level each step used.

`SwitchAdsOff` uses the Cheat Panel's ads switch (the map's `ads.toggle`). Live ads: never tap while an ad has focus.

## Event taps

The kit records events into `QAProbes.Events` (`IEventSink.Add(CapturedEvent)`: name, parameters, time, screen) and
ads into `QAProbes.Ads` (`IAdEventSink.Add(AdEvent)`: kind, format, placement, network, level).

- **Athena GameOps games:** `AthenaAnalyticsTap.TryInstall` adds two listening recorders inside Athena, and
  `AthenaAdEventsSource.TryInstall` subscribes to its ad events. Both compile only with `QA_ATHENA_GAMEOPS`, so a game
  without Athena still compiles the kit. `AthenaAnalyticsTap.Plant` is the Live Validator's plant path.
- **Another SDK:** write a tap in the adapter that uses the SDK's own listener or callback and calls
  `QAProbes.Events.Add(...)`. It must not change the game's code or the SDK's behaviour. If the SDK has no listener,
  stop and ask (`kit-gaps.md#other-sdk`).

## Obfuscation rules

Shipped builds are often obfuscated: type and member names in Assembly-CSharp change in every build.
- Reach the game only by compile-time reference (the generated map, `typeof(Game.Type)`, `Game.Type.Instance.Field`).
- Reflection by type is fine (`FindObjectsByType(type)`, "the only `List<Vector2Int>` field"); by member name never.
- GameObject names and paths in prefabs usually survive: the map's button paths rely on that.
- Anything the adapter writes to disk uses fixed names (`[JsonProperty("...")]`), or the next build cannot read it.
- The bootstrap's `ObfuscationMarker` class tells whether this build was obfuscated (its name changes).
