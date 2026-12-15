# Report Formats

**Status:** v1.0 · 2026-09-28. Normative for RULES R10. Every suite run produces **one report in the
format of its test type**. All formats share the envelope (§2) and the Finding Evidence block (§3), then add
a module section (§4–§9). Example rows below are illustrations of the layout, not results.

| Test type | Suite prefix | Module section |
|---|---|---|
| Flow & ads | `FLOW` | §4 |
| In-app purchases | `IAP` | §5 |
| Level completion | `LVL` | §6 |
| Regression | `REG` | §7 |
| Firebase tracking | `TRK` | §8 |
| Contract & non-invasiveness | `CONTRACT` | §9 |
| Live Validator session | `VAL` | §10 |
| Unit tests (pre-build) | `UNIT` | §11 |
| SDK self-test | `SELF` | none (envelope only). **Negative controls** are shown separately: counts are for normal tests, and `counts.controls {total, matched}` covers the controls. A control that turned red as expected is correct, not a failure (D-031) |

Implemented by `ReportWriter` (WP-04). Device `class` also takes `emulator` (D-021) and `editor` (Editor Play
Mode). An unknown service environment is shown as `?`, never as production.

---

## 1. Files, results and naming
**Per run**, in `persistentDataPath/QAAutomation/Runs/<runId>/` on the device:

| File | For | Notes |
|---|---|---|
| `report.json` | machines, run-to-run diffs | schema `qa-report/1.0` (§2) |
| `report.html` | people | self-contained (inline CSS, no network); result banner on top |
| `summary.md` | pasting into chat/tickets | the Summary Card (§2.1) |
| `log.txt` | debugging | all `[QA]` lines plus game log lines during the run |
| `events.jsonl` | FLOW, IAP, TRK | one captured analytics/ad event per line (§8.3) |
| `screenshots/` | evidence | `<testId>_s<step>_<label>.png` |
| `levels.csv` | LVL only | the per-level table (§6) |

- **Packs:** when several suites run together, each suite still writes its own report, and the pack
  adds an `index.html` that links them.
- **Retention on device:** the last 20 runs are kept; older ones are deleted by the runner.
  Only QA-owned files are deleted.
- **On the PC:** pulled into `Automation/DebugLogs/<yyyy-MM-dd>_<device>_<runId>/` (RULES R10.3).

**Result vocabulary**, for a test:

| Result | Meaning |
|---|---|
| `PASS` | every assertion held |
| `FAIL` | a new failure |
| `KNOWN` | failed on a documented finding (RULES R2.2); listed separately |
| `FLAKY` | passed only after a retry. Not green |
| `SKIPPED` | precondition absent (e.g. a T2 test in unattended mode) |
| `BLOCKED` | a test or step it depends on failed |
| `ASSIST_TIMEOUT` | a T2 prompt wasn't answered in time |

For a run:
- `ABORTED`: the environment guard or a probe self-test failed, so no tests ran;
- `INCOMPLETE`: the run was interrupted and not resumed;
- `FAIL`: any test is `FAIL`, `FLAKY` or `ASSIST_TIMEOUT`;
- `PASS`: otherwise. `KNOWN` counts are shown alongside.

## 2. Common envelope
### 2.1 Summary Card (`summary.md`, and the top of `report.html`)
```
# Flow & ads — FAIL · DinoDoku 1.1.0 (18) · Galaxy Tab S10 FE (tablet) · 2026-10-01
Run 20261001-101500_flow_1.1.0 · 14 min 32 s · T1 18 / T2 0 / T3 0
Passed 15 · Failed 1 · Known 2 · Flaky 0 · Skipped 0 · Blocked 0
Failures:
- FLOW-ADS-004 · expected no interstitial (Level ≤ 5, KB §9) but was `game_failed` at 312.4 s
Known: F-001 (IAP-REMOVEADS-002), F-003 (REG-REWARDED-003)
Env: Firebase dev ✓ · Adjust sandbox ✓ · Ads fake · IAP fake · Obfuscated ✓ · Probes 4/4 ✓
```

### 2.2 `report.html` section order
1. Summary Card.
2. **Environment:** the fields below.
3. **Results table:** Test ID · Title · Tier · Input (L-API/L-INPUT) · Fixture · Result · Duration · Known issue ·
   first failure message.
4. **Module section** (§4–§9).
5. **Failures:** one Finding Evidence block each (§3).
6. **Probes:** self-test results (RULES R8.1).
7. **Unexpected errors:** message (first line) · count · first test. Allowlisted errors are shown as counts only.
8. **Artifacts:** file index.

### 2.3 `report.json` envelope
```json
{
  "schema": "qa-report/1.0",
  "reportType": "flow | iap | levels | regression | tracking | contract",
  "run": { "runId": "", "suite": "", "suiteVersion": "", "mode": "unattended | assisted | trace",
           "startedUtc": "", "endedUtc": "", "durationSec": 0, "resumedCount": 0, "result": "" },
  "counts": { "pass": 0, "fail": 0, "known": 0, "flaky": 0, "skipped": 0, "blocked": 0, "assistTimeout": 0 },
  "environment": {
    "app": { "package": "", "versionName": "", "versionCode": 0, "defines": [], "obfuscated": true,
             "scriptingBackend": "IL2CPP", "unityVersion": "", "gitCommit": "", "sdkVersion": "",
             "specs": [{ "name": "", "version": "", "sha": "", "source": "" }] },
    "device": { "model": "", "manufacturer": "", "class": "phone | tablet", "android": "", "apiLevel": 0,
                "screen": { "w": 0, "h": 0, "dpi": 0, "aspect": 0.0, "safeArea": [0, 0, 0, 0] },
                "ramMb": 0, "locale": "", "timeZone": "", "network": "", "batteryStartPct": 0, "batteryEndPct": 0 },
    "services": { "firebaseProjectId": "", "firebaseIsDev": true, "adjustEnv": "sandbox",
                  "iapReceiptEnv": "dev", "adMode": "fake | real", "iapMode": "fake | real",
                  "captureLayers": ["L1"] }
  },
  "tests": [{
    "id": "", "title": "", "module": "", "tier": "T1", "input": "L-API | L-INPUT", "fixture": "",
    "result": "", "durationMs": 0, "retries": 0, "knownIssue": null,
    "steps": [{ "n": 1, "action": "", "target": "", "tStart": 0.0, "tEnd": 0.0, "result": "", "note": "" }],
    "finding": null
  }],
  "module": {},
  "probes": [{ "name": "", "selfTest": "PASS", "detail": "" }],
  "unexpectedErrors": [{ "message": "", "count": 0, "firstTest": "" }],
  "allowlistedErrors": [{ "message": "", "count": 0 }],
  "artifacts": []
}
```
Times inside a run (`tStart`, `t`) are seconds of **unscaled** time since run start.

## 3. Finding Evidence block
Every `FAIL`, `KNOWN`, `FLAKY` or `ASSIST_TIMEOUT` test gets one. It carries everything the owner needs for a
defect report.

```
### F-001 · Remove Ads doesn't stop interstitials        (new failures: NEW-<runId>-<n>)
Test IAP-REMOVEADS-002 · Run 20261001-101500_iap_1.1.0 · Result KNOWN · Frequency 3/3 runs
Build 1.1.0 (18), Automation flavour · Device Galaxy A54 (phone), Android 14
Preconditions (fixture iap.owned_level7): Level 7, Remove Ads owned (fake store), Ad toggle ON
Steps to reproduce:
  1. On Home, tap Play.
  2. Reveal every Fossil on the board.
Expected: no interstitial once Remove Ads is owned (source: product "Remove Ads Pack", KB §10, RULES R2.2)
Actual:   interstitial `game_completed` shown at 41.2 s
Evidence: screenshots/IAP-REMOVEADS-002_s5_after_win.png · log.txt lines 1203–1210 · events.jsonl seq 88
```

JSON (`tests[].finding`):
```json
{ "id": "F-001", "title": "", "result": "KNOWN", "frequency": { "failed": 3, "runs": 3 },
  "fixture": "", "preconditions": [], "repro": [], "expected": "", "source": "", "actual": "",
  "evidence": { "screenshots": [], "logLines": [0, 0], "eventSeq": [] } }
```

## 4. Flow & ads report (`FLOW`)
Answers two questions: are features unlocked where the baseline says, and do ads appear only at the
right placements under the right conditions?

**4.1 Paths**

| Path | Description | Levels | Checkpoints | Result |
|---|---|---|---|---|
| PATH-A | win levels 1–10 in a row | 1–10 | 30 | PASS |
| PATH-B | win 1–5, lose at 6, continue with a rewarded ad, win | 1–6 | 22 | FAIL |

**4.2 Checkpoints** (one table per path; exp/obs = expected/observed)

| # | Level | Action | Screen | Hint lock | Magnifier lock | Tutorial | Rules guide | Banner | Result |
|---|---|---|---|---|---|---|---|---|---|
| 7 | 3 | enter gameplay | screen.gameplay | open/open | locked "LEVEL 5"/same | tut.booster_hint/shown | shown/shown | active/active | PASS |

**4.3 Ad timeline**

| t (s) | Level | Event | Format | Placement | Gates at decision | Expected | Result |
|---|---|---|---|---|---|---|---|
| 312.4 | 6 | show | interstitial | game_failed | level ✓ · cooldown 0 s · toggle ON · no Remove Ads | yes | PASS |

Gates: level gate, cooldown seconds left, Ad toggle, Remove Ads owned.

**4.4 Placement matrix:** Placement · Format · Expected count · Observed · Conditions honoured · Result.
**4.5 Reward ledger:** Placement · Reward expected · Balance before → after · `bi_resource_event` matched · Result.

```json
"module": {
  "paths": [{ "id": "", "description": "", "result": "",
              "checkpoints": [{ "n": 0, "level": 0, "action": "", "screen": "",
                                "expected": {}, "observed": {}, "result": "" }] }],
  "adTimeline": [{ "t": 0.0, "level": 0, "event": "request | loaded | show | reward | close | fail",
                   "format": "", "placement": "",
                   "gates": { "levelGate": true, "cooldownLeftSec": 0, "adToggle": true, "removeAds": false },
                   "expected": true, "result": "" }],
  "placements": [{ "id": "", "format": "", "expected": 0, "observed": 0, "result": "" }],
  "rewards": [{ "placement": "", "reward": "", "before": 0, "after": 0, "trackingMatched": true, "result": "" }]
}
```

## 5. In-app purchase report (`IAP`)
**5.1 Store setup:** mode (fake store / Google Play test account; never the account email), init result,
products fetched (id · type · localized price), entitlement at start.

**5.2 Entry-point inventory**

| Screen | Button path | Product | In manifest | Found in UI | Status |
|---|---|---|---|---|---|
| popup.remove_ads | …/BtnBuy | com.missingDoku.removeads | yes | no route to screen | MISSING (F-002) |

**5.3 Scenario matrix**, one row per product × scenario:

| Product | Scenario | Tier | Result | Notice shown | Entitlement before → after | Ads after (inter · banner) | Tracking | Receipt |
|---|---|---|---|---|---|---|---|---|

Scenarios: success · user cancel · each failure reason · purchase finishing after the 10 s loading timeout ·
already owned · offline · re-delivery on next launch · restore after reinstall (T3) · refund detected on next
online start.
- **Ads after:** a follow-up check that interstitials and banners are actually blocked.
- **Tracking:** `bi_business_event` fields and the Adjust revenue call (device only).
- **Receipt:** a hash, never the receipt.

**5.4 Price display:** Screen · Shown text · Store localized price · Match.
**5.5 Persistence:** after relaunch, entitlement kept and ads state still correct.

```json
"module": {
  "store": { "mode": "fake | real", "init": "", "products": [{ "id": "", "type": "", "price": "" }],
             "entitlementAtStart": {} },
  "entryPoints": [{ "screen": "", "path": "", "product": "", "inManifest": true, "found": false, "status": "" }],
  "scenarios": [{ "product": "", "scenario": "", "tier": "", "result": "", "notice": "",
                  "entitlement": { "before": {}, "after": {} },
                  "adsAfter": { "interstitialBlocked": true, "bannerHidden": true },
                  "tracking": { "businessEvent": "", "adjustRevenue": "" }, "receiptHash": "" }],
  "priceChecks": [{ "screen": "", "shown": "", "store": "", "match": true }],
  "persistence": {}
}
```

## 6. Level completion report (`LVL`)
**6.1 Summary:** levels total · data valid · exactly one solution · solvable by the taught rules ·
won in play · failed.

**6.2 Per-level table** (also exported as `levels.csv`)

| Level | Size | Colours | Chapter · part | Data lint | Regions contiguous | Solutions | Taught-rules solve | Won | Time to win (s) | Fits screen (min margin px) | Part sprite | Tracking pair | Errors | Result |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| 30 | 8×8 | 8 | 4 · Wings | OK | yes | 1 | yes (41 steps) | yes | 6.2 | yes (38) | OK | OK | 0 | PASS |

- **Solutions:** `1`, `2+` or `0`.
- **Taught-rules solve:** `yes (steps)`, or `stuck at step n`.
- **Tracking pair:** the `game_start`/`game_over` pair checked.

**6.3 Failed level detail:** issue list, screenshot, and a board dump.
```
lv30 8x8 (digit = colour, * = fossil, + = pre-revealed fossil, x = pre-marked)
8  8  8  8  8  6  6* 8
8  4  2  2* 8  6  6  8
…
```

**6.4 Coupling checks:** tutorial coordinates (lv1, lv3) · chapter mapping 1–60 · colour index vs sprite
count · dino-part sprite per level.

```json
"module": {
  "summary": { "total": 0, "dataValid": 0, "unique": 0, "taughtSolvable": 0, "won": 0, "failed": 0 },
  "levels": [{ "id": 0, "rows": 0, "cols": 0, "colours": 0, "chapter": 0, "part": "", "lint": [],
               "contiguous": true, "solutions": 1,
               "taughtSolve": { "solved": true, "steps": 0, "stuckAt": null },
               "play": { "won": true, "secondsToWin": 0.0, "fits": true, "minMarginPx": 0,
                         "partSprite": true, "trackingPair": true, "errors": 0 },
               "result": "" }],
  "coupling": [{ "check": "", "result": "", "detail": "" }]
}
```

## 7. Regression report (`REG`)
**7.1 Feature checklist**

| Area | Test IDs | Tier | Input | Result | Notes |
|---|---|---|---|---|---|

Areas:
- win;
- lose (out of lives: restart, continue);
- mistake tutorial;
- settings (open from Home and Gameplay, music, sound, persistence, board input blocked, version label,
  privacy link as T2);
- boosters (hint, magnifier, at 0);
- rewarded placements (available · closed early · unavailable · badge tap);
- resume mid-level;
- back to Home (abandon);
- chapter reward and next chapter;
- end of content;
- board input (tap, double tap, drag).

**7.2 Compared with the previous run** on the same device and build: new failures · fixed · still failing ·
newly known.

**7.3 Failures:** Finding Evidence blocks (§3).

```json
"module": {
  "areas": [{ "area": "", "tests": [], "result": "" }],
  "diff": { "previousRunId": "", "newFailures": [], "fixed": [], "stillFailing": [], "newlyKnown": [] }
}
```

## 8. Tracking report (`TRK`)
**8.1 Capture:** layers used (L1 in-app recorder, L2 logcat when a PC is attached), probe self-test,
events captured, capture window.

**8.2 Checks**

- **Coverage matrix:** Event · Planned triggers · Expected count · Observed · Status.
  Status is `OK`, `MISSING`, `EXTRA` or `UNPLANNED`.
- **Schema violations:** Event · Param · Rule · Expected · Actual · When (t, test, step).
- **Sequence and semantics:** Rule · Result · Detail. Rules:
  - `game_over.ID` equals the preceding `game_start.ID`;
  - exactly one `game_over{context:1}` per win;
  - `context` is absent on abandon, and `lose_cause` appears only on loss;
  - `bi_resource_event.balance` equals the inventory after the change;
  - `time_spent` is ≥ 0 and ≤ the wall time.
- **Firebase limits:** event name ≤ 40 characters · ≤ 25 params · param name ≤ 40 · string value
  ≤ 100 (truncations listed) · reserved prefixes.
- **Unplanned events:** events observed but not in the plan.

**8.3 `events.jsonl`**, one line per captured event:
```json
{"seq":88,"t":312.41,"layer":"L1","agent":"firebase","name":"game_over","params":{"game_mode":"classic","ID":"<guid>","level_id":"6","time_spent":41,"level_abandoned":0,"attempts":1,"context":0,"lose_cause":"out of lives"},"test":"TRK-GAMEOVER-002","step":4,"screen":"popup.out_of_lives"}
```
Ad lifecycle events use the same line format with `"layer":"ads"`.

```json
"module": {
  "capture": { "layers": ["L1"], "events": 0, "windowSec": [0, 0] },
  "coverage": [{ "event": "", "planned": 0, "observed": 0, "status": "" }],
  "violations": [{ "event": "", "param": "", "rule": "", "expected": "", "actual": "", "seq": 0 }],
  "sequenceRules": [{ "rule": "", "result": "", "detail": "" }],
  "limits": [{ "rule": "", "result": "", "detail": "" }],
  "unplanned": [{ "event": "", "count": 0 }]
}
```

## 9. Contract and non-invasiveness report (`CONTRACT`)
The evidence for RULES R0.8, i.e. the proof that automation doesn't affect the developers' code.

**9.1 Non-invasiveness**

| Check | Where it runs | Result | Detail |
|---|---|---|---|
| Game-owned files changed since `32176a6` | PC (QA-Kit `tools`) | none | `git diff` pathspec from R0.8 |
| Game-owned files modified in the working tree | PC | none | `git status` |
| Automation code inside a normal build | Editor script | none | assemblies and `QA.Automation.*` types scanned |
| Passive footprint while idle | device | listed | recorder agents, ad-event subscriptions, log monitor, Cheat Panel entry; writes game state: **no** |

**9.2 Hook resolution:** Hook · Rung (RULES R6) · Resolved · Detail
(e.g. "shape lookup `IAdManager` field: 1 match").

**9.3 Screen detection:** Screen ID · Detected · How.

**9.4 Specs vs build:** Spec · Version · Built for · Match.

```json
"module": {
  "nonInvasive": { "gitDiff": [], "workingTree": [], "normalBuildAutomationTypes": [],
                   "passiveHooks": [], "writesGameState": false },
  "hooks": [{ "name": "", "rung": 1, "resolved": true, "detail": "" }],
  "screens": [{ "id": "", "detected": true, "via": "" }],
  "specs": [{ "name": "", "version": "", "builtFor": "", "match": true }]
}
```

## 10. Live Validator session report (`VAL`, RULES R15)
A manual play session judged live. The envelope (§2) is the same: `reportType` is `validation`, the device and
build identity are included, and `run.mode` is `manual`. The summary card (the Share / Copy text) is written in the
QA words of UX_AUDIT section 3 (WP-UX, D-059); the codes stay in report.json:
```
# Live Check: 2 problems
Win a level in one go · 5 Oct 2026 14:30 · 1 min 37 s · Dino Doku 1.1.0 (18) · samsung SM-G998B (emulator)
33 checks passed · 2 failed · 2 not checked this time
Feature unlocks: 13 passed · 2 skipped
Warning: this test case needs a level played for the first time; the check didn't start from it, so its failures may not be bugs.
Problems:
- game_start: attempts sent 5, expected 1 (0:04)
- game_over: attempts sent 5, expected 1 (0:40)
Technical: session 20261005-143006_val_1.1.0 · expected results tracking_plan baked r1, …
```
`module.scenario.title` is the test case's name and `module.start` (`needed`, `setUp`) says whether its start state
was set up (F1, D-060). On the phone the report reads: the result in words, tiles (passed / failed / not checked this
time), warnings, **Problems** first, the tracking events (one row per event, its parameters in one cell, the failed one
red; a tap shows every parameter), the steps, the feature unlocks (failed and skipped with their reasons, the passed
ones in one row), not checked this time, extra, and the technical details folded at the end.

**10.1 Tracking**, one row per captured event:

| # | t (s) | Event | Screen | Verdict | Param checks (failed first) |
|---|---|---|---|---|---|

Then **NOT SEEN** (an expected event or scenario step that never came) and **UNEXPECTED** (events or params not in
the spec).

**10.2 Unlock checkpoints** (WP-V4, RULES R15.8; rules in SIGNATURE_INDEX §3.6)

| t (s) | Level | Checkpoint | Feature | Expected | Code state | On screen | Verdict |
|---|---|---|---|---|---|---|---|

Each cell also says where the value came from: the spec row and source under Expected, how the code state was read
(e.g. `GameplayUI.Show: level 2 < GameConfigs.LEVEL_UNLOCK_HINT_BOOSTER (3)`) and what was seen on screen (e.g.
`HintLocked shown with 'LEVEL 3', BtnBoosterHint hidden`). Verdicts: PASS, FAIL (screenshot `VAL_u<id>_<feature>.png`
and a Finding Evidence block), SKIPPED (with the reason), NOT SEEN (a wait ran out, or the session ended first).
A lock shown on screen also gets a `<feature>.label` row. The card adds a line
`Unlock checkpoints: 37 checks · PASS 34 · FAIL 0 · SKIPPED 3 · NOT SEEN 0 · levels 1, 2, 3, 4, 5, 6`, its failures
under `Failures:`, and the planted rows (`qa.val.unlock.plant`) on their own line, never counted. `counts.unlocks`
holds `{checks, pass, fail, pending, skipped, notSeen}`, and the top-level counts add the unlock verdicts to the
tracking ones. `module.unlocksNotSeen` lists `unlock_flow` rows no checkpoint judged in the session.

**10.3 IAP** (reachable paths only, D-042): store init · products and prices · entitlement at start · restore
notice · ads with Remove Ads · entry-point inventory (F-002).

**10.4 Expectations used:** every spec with its `revision`, `source` and sha, so a result can always be traced to
the exact expected values it was judged against. A spec saved during the session (WP-V3) adds its new revision to
the list and a line to the card, `Spec edited during the session: tracking_plan device r2 at 67.2 s (later events
judged by it)`; `module.specChanges` holds `{t, name, origin, revision}` for each save.

```json
"module": {
  "specs": [{ "name": "", "revision": 0, "sha": "", "editedBy": "" }],
  "scenario": null, "fixture": null, "selfTest": [{ "name": "", "selfTest": "", "detail": "" }],
  "tracking": [{ "seq": 0, "t": 0.0, "event": "", "screen": "", "verdict": "",
                 "checks": [{ "param": "", "rule": "", "expected": "", "actual": "", "source": "", "verdict": "" }] }],
  "steps": [{ "step": "", "action": "", "status": "", "anchorT": 0.0, "anchorHow": "", "events": {}, "checks": [] }],
  "notSeen": [{ "what": "", "source": "" }], "unexpected": [{ "what": "", "count": 0 }],
  "unlocks": [{ "id": 0, "t": 0.0, "level": 0, "checkpoint": "", "feature": "", "expected": "", "code": "", "screen": "", "verdict": "",
                "detail": "", "codeHow": "", "screenHow": "", "source": "", "row": "", "revision": 0, "planted": false, "screenshot": "", "finding": {} }],
  "unlocksNotSeen": [{ "what": "", "source": "" }],
  "iap": { "init": "", "products": [], "entitlementAtStart": {}, "restore": "", "adsWithRemoveAds": "", "entryPoints": [] }
}
```

## 11. Unit test report (`UNIT`, RULES R16)
Written by `Invoke-UnitTests.ps1` on the PC: NUnit XML plus `unit_report.html` / `.md` in
`Automation/DebugLogs/unit/<ts>/`.
- Summary: passed, failed, known, skipped, controls matched, duration, commit, Unity version.
- **By test** (WP-U2): one line per `UNIT-<AREA>-<NNN>`, with its number of cases and how many pass, are known, fail
  or were skipped. A data-driven template has one id and one case per expectation row.
- **Every case**: `UNIT-<AREA>-<NNN>` · mode (Edit / Play) · expectation (`<spec> r<rev> <row>`) · result · message.
  Results: `PASS` · `FAIL` · `KNOWN F-###` (fails on a proven finding, RULES R2.2: listed, doesn't turn the run red) ·
  `SKIPPED` · `CONTROL OK` / `CONTROL MISMATCH`. A FAIL or KNOWN message has one R7.8 line per failing check (the
  trigger or level, expected with its source, what the game gave).
- **Document vs code disagreements**, each with both sides and the owner's decision (R16.2).
- **Testability findings**: logic that couldn't be tested without changing the game (R16.3): each skipped case with
  its `T-###` id and reason.
- **Spec sync** (WP-SYNC, D-058): one line under the summary, `Spec sync PASS | n PASS, n FAIL, n SKIP | controls n/n`,
  from `Test-SpecSync.ps1 -Plant`. Details in `spec_sync/spec_sync.md` (`.json`, schema `qa-spec-sync/1.0`): per spec,
  round trip, stamp, CSV and (with a device) device checks, each with the differing rows; then the planted controls.
  Drift or a control that stays green turns the unit run red, because the tools would be judging by different copies.

### 11.2 Combined coverage table (`COVERAGE`, WP-U2b)
Written by `Get-Coverage.ps1` (also at the end of every `Invoke-UnitTests.ps1` run) into the unit run folder:
`coverage.md` / `.html` / `.json` (schema `qa-coverage/1.0`). One row per expectation of the committed specs, with
what each tool said about it:
- **Code Scanner** `PASS` · `FAIL` · `NOT FOUND` · `KNOWN F-###`;
- **Unit tests** `PASS` · `FAIL` · `KNOWN F-###` · `SKIPPED T-###` (the worst of the row's cases);
- **Live Validator** `PASS` · `FAIL` · `WARN` · `SKIPPED` · `NOT SEEN` (the worst over the sessions given; planted rows
  left out). NOT SEEN means the session didn't play that path: it isn't a verdict.

Flags: **NOT JUDGED** (no tool judged the row) · **DISAGREE** (a new FAIL / NOT FOUND next to a PASS: read this first
after a seeded bug) · **KNOWN vs PASS** (a proven finding one tool didn't reproduce: its path wasn't played, or it was
fixed). The header counts the rows judged by 3, 2, 1 and 0 tools, and notes any session that used another spec
revision than the PC. The 60 level rows are one summary line in md/html (all of them in the JSON).
```
Expectations 169 | judged by the Code Scanner 108, the unit tests 159, the Live Validator 18 | by 3 tools 16, 2 84, 1 69, none 0 | disagree 1
```

### 11.1 Code Scanner report (`SCAN`, WP-U1)
Written by the scanner into `Automation/DebugLogs/unit/<ts>/scan/` (or `…/scan/<ts>/` from the Editor menu):
`scan_report.html` / `.md` / `.json` (schema `qa-scan/1.0`) and `code_facts.json` (schema `qa-code-facts/1.0`,
every fact with its `file:line`). `unit_report.md` repeats the summary line and the disagreements.
```
# Code Scanner - PASS · dinodoku · commit 6d9ed0b · Unity 6000.4.11f1 · 2026-09-30 04:42 UTC
Expectations 108: PASS 104 · FAIL 4 · NOT FOUND 0 (4 known: F-026, F-001) · checked by value 66, presence 28, exists 14
Controls 10/10 OK · instrument checks 5/5 OK
Specs: tracking_plan r0 (sha …) · unlock_flow r0 (sha …) · iap_spec r0 (sha …)
Game files changed in the working tree (seeded bugs): none
```
- **Disagreements:** Verdict · Expectation · Row (spec, revision, row) · Expected · Code (the value and where it
  comes from) · Why · Where (file:line) · Known.
- **Every expectation:** # · Verdict · Checked (value / presence / exists) · Expectation · Row · Expected · Code · Where.
- **Controls:** each planted disagreement, what was expected, what came out, OK / MISMATCH.
- **Instrument checks:** source parsed, compiled constants = source constants, every kind of fact found, controls
  caught, every expectation judged (and the S12 Roslyn cross-check when asked for).
- **In the code but not in the specs:** events and params the code sends that no spec lists, for the owner to decide.
