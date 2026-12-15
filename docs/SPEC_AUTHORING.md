# Writing expected results (spec sheets)

The tests never hard-code an expected value. They read the values you write in a spreadsheet (D-025).
This page explains how to fill the sheet and turn it into the files the tests use.

## 1. The workbook

Use one Google Sheet (or `.xlsx`) with these tabs. The tool finds them by name; case and spaces don't matter. A
spec whose tabs are all missing is simply left as it is.

| Tab | What you write | Template |
|---|---|---|
| `Tracking_event` | Every event and its params. This is the **studio tracking-plan layout you already use**, unchanged | your sheet |
| `Tracking_scenarios` | Step-by-step paths and the params expected at each step. This is the table form of the "Tracking Flow" diagram | [templates/sheet/Tracking_scenarios.csv](../templates/sheet/Tracking_scenarios.csv) |
| `Unlock_flow` | Each feature and the level that unlocks it | [templates/sheet/Unlock_flow.csv](../templates/sheet/Unlock_flow.csv) |
| `Iap_products`, `Iap_entry_points`, `Iap_outcomes`, `Iap_ads` | The in-app purchases (section 5a) | [templates/sheet/](../templates/sheet/) |
| `Level_range`, `Level_rules`, `Level_sizes` | The level files and the rules every level keeps (section 5b) | [templates/sheet/](../templates/sheet/) |

To add a template tab in Google Sheets: **File → Import → Upload** the CSV, choose **Insert new sheet(s)**, then
rename the tab to the name above. the kit's `templates/sheet/` is generic: the scenarios are the studio standard from the
Tracking Flow diagram (with `context = -1` on unfocus, D-027), and the unlock rows are examples. DinoDoku's
real data is in `SpecSources/DinoDoku/`.

### One sheet per project
Each game has its own requirements, so each game has its own sheet (D-028).
- A project's working copy lives in `Automation/Docs/SpecSources/<Game>/` as one CSV per tab, or as a link to its
  Google Sheet.
- **DinoDoku:** `SpecSources/DinoDoku/`, built from the game code (which is correct) with a file:line in the
  Source column of every row.
- **New projects:** start from the kit's `templates/sheet/`, or from the studio tracking-plan sheet.

```bash
.\tools\Import-Specs.ps1 -Source Automation\Docs\SpecSources\DinoDoku -Game dinodoku
```

## 2. Turn the sheet into test data

One command in PowerShell:

```bash
.\tools\Import-Specs.ps1 -Source 'https://docs.google.com/spreadsheets/d/<your-sheet-id>/edit'
```

- The sheet must be shared as "anyone with the link can view". Otherwise use **File → Download → .xlsx** and pass
  the file path instead. A folder containing `<TabName>.csv` files also works.
- Several sources are merged: `-Source <sheet-url>,<kit>\templates\sheet`. The first source that has a
  tab wins.
- `-DryRun` checks the sheet and writes nothing.

It writes:

| File | Purpose |
|---|---|
| `Assets/_Automation/Configs/Source/<Tab>.csv` | clean data CSV, one row per param/step/feature. Open it in Excel to review exactly what the tests will use |
| `Assets/_Automation/Configs/Specs/tracking_plan.json`, `unlock_flow.json` | what the tests read on the phone. Baked into **automation builds only** (D-026) |
| `Assets/_Automation/Configs/Source/import_report.md` | every cell that could not become a check, with its cell address |

**Errors** stop the import and nothing is written. Examples: a bad rule, a duplicate param, a non-numeric
level, an unknown action. **Warnings** don't block: they list values that are only notes, such as free text
or open lists ending in `...`.

**The import never erases an edit made elsewhere (D-058).** The JSON files are the master copy. If one of them was
changed since it last matched the sheet (an edit on a phone, pulled to the PC), the import stops for that spec and
lists the rows. Run `Export-Specs.ps1` first so the sheet gets those rows, or use the one command `Sync-Specs.ps1`
(section 7).

## 3. `Tracking_event`: your usual columns

The columns used are No. #, Event Name, Event Description, Event Params, Event Param Description, Required
(checkbox or TRUE/FALSE), Data Type (string, int/integer, float/double, bool) and Param Possible Value.
Merged cells for the event name are fine.

**Param Possible Value** is turned into a check automatically when it's unambiguous:

| You write | The test checks |
|---|---|
| `max/admob/levelplay` | value is one of these |
| `classic/daily_challenge/...` | *not checked*: `...` means the list is open (warning) |
| `*0: start` / `*1: end` (bullets) | value is 0 or 1 |
| `* -1 (did not win or lose)` / `* 0 (lose)` / `* 1 (win)` | value is -1, 0 or 1 |
| `0 to 100` | 0 ≤ value ≤ 100 |
| `1,2,3...` | value ≥ 1 |
| `UUID` | value is a UUID |
| `{"param1": "1"}` | value is valid JSON |
| `* when context = -1, value must be 1` | **condition**: if `context` is -1, this param must be 1 |
| free text, a placeholder like `tutorial_id` | *not checked* (warning); presence and type are still checked |

Two optional columns can be added to the right when you want an exact check:

| Column | Example | Meaning |
|---|---|---|
| **Expected Rule** | `=classic`, `in:0\|1`, `range:1..` | replaces the automatic reading of Possible Value |
| **Condition** | `when context = -1, value must be 1` | several conditions separated by `;` |

Two more columns come with events picked from the game code (WP-PICK, D-063, D-064; the tools write them, you may
edit them):

| Column | Example | Meaning |
|---|---|---|
| **Tested** | `No` (on the event's first row) | the event is kept but not tested: the Live Check and the code checks stay quiet about it. Empty = tested |
| **Check By Hand** | `Yes` | the row's value was copied from the game code when the event was picked and nobody has checked it yet. Clear the cell once you have checked it (or change the value) |

A row without a parameter (an event that sends none) keeps the event's own Source, e.g. `code@32176a6
AnalyticsManager.cs:311`. An event name may hold `{N}` for a part the game builds at runtime (`retained_user_day_{N}`).

## 4. `Tracking_scenarios`: expected values that depend on what happened

Columns: **Scenario | Title | Step | Action | Fixture | Expected Event | Param | Expected | Note**. Leave Scenario and
Step empty to continue the one above. One row per expected param. **Title** (on the scenario's first row) is the test
case's readable name, shown on the phone and in the reports, e.g. "Win a level in one go" (D-060).

**Actions**, which the phone performs:

| Action | Meaning |
|---|---|
| `level.load N` | open level N from home (a new game) |
| `level.win` / `level.lose` | finish the level by solving it / by losing all hearts |
| `level.restart` | restart the current level |
| `level.resume` | go back into a level that was left, loading its saved board |
| `level.abandon` / `home.back` | leave the level to the home screen |
| `app.unfocus` / `app.focus` | leave the app (home button or notification) / come back |
| `app.background` / `app.foreground` / `app.relaunch` | the same, or kill and reopen the app |
| `booster.use <id>`, `ad.watch <placement>`, `iap.buy <product>`, `tutorial.complete <id>` | feature actions |
| `wait <seconds>` | wait |

**Fixture** (on the scenario's first row) is the start state the test case needs, e.g. `level_N_first_play` (a level
played for the first time) or `fresh_install`. When you start the test case on the phone, the tool offers to set it up
for you (D-060); your real progress is saved first and put back when you Stop.

**Expected**, the rule for that param at that step:

| Rule | Meaning |
|---|---|
| `=1`, `=classic` | exactly this value |
| `!=event(game_start@1).ID` | different from the `ID` of the `game_start` sent in step 1 |
| `=event(game_start@1).ID` | the same as that value |
| `=state.level` | the level shown in the game at that moment |
| `=elapsed(1,2)~2` | seconds between step 1 and step 2, give or take 2 (for `time_spent`) |
| `in:a\|b`, `range:0..100`, `regex:^lv_\d+$`, `uuid`, `json`, `any` | as in section 3 |
| `absent` | with a param: the param must not be sent. With no param: the **event** must not be sent in this step |
| `ignore` | not checked, and reported as not covered |

The params you don't list in a scenario are still checked against `Tracking_event` (type, required,
possible values).

## 5. `Unlock_flow`

Columns: **Feature | Unlock Level | Until Level | Before | After | Locked Label | Tutorial | Source | Note**.

- **Unlock Level**: the first level where the feature is available (a whole number).
- **Until Level**: optional, the last level (e.g. a guide shown on levels 2 to 5).
- **Before** / **After**: one of `hidden`, `visible`, `locked`, `usable`, `shown`, `disabled`, `none`.
- **Locked Label**: the text shown while locked, e.g. `LEVEL 3`.
- **Tutorial**: the tutorial expected when the feature unlocks.

The test plays up to level `Unlock Level - 1` and checks **Before**. Then it plays to `Unlock Level` and checks
**After**, the label and the tutorial. The tutorial must fire once.

## 5a. IAP tabs (`iap_spec`)

| Tab | Columns | Notes |
|---|---|---|
| `Iap_products` | Product ID, Type, Payout, Title, Price Rule, Source | Type is `NonConsumable`, `Consumable` or `Subscription`. Price Rule is a rule (section 4), e.g. `regex:.+` |
| `Iap_entry_points` | Screen, Path, Product, Reachable By Player, Source, Note | Path = the Buy button in that screen. Reachable By Player: `yes` or `no` |
| `Iap_outcomes` | Outcome, Notice, Flags, Events, Source, Note | one row per result (`success`, `failed`, `offline`, `restored`). Notice = the text shown (line breaks are fine). Flags: one per line, `HasBoughtRemoveAds: =True`. Events: one per line |
| `Iap_ads` | Interstitial, Banner, Known Issue, Source | one row: what the ads do once Remove Ads is owned (`blocked`, `hidden`) |

## 5b. Level tabs (`level_spec`)

| Tab | Columns | Notes |
|---|---|---|
| `Level_range` | First, Last, Path, Source | one row: the first and last level shipped, and where they live (`Levels/lv{N}`) |
| `Level_rules` | Rule, Check, Source | one row per rule every level keeps (the unit tests know `square`, `colours`, `fossil_per_row`, `fossil_per_column`, `fossil_per_colour`, `fossils_apart`) |
| `Level_sizes` | Level, Size, Source | one row per level: its grid size |

## 6. When the sheet and the game disagree

The test **fails** and the report shows both values, plus the sheet cell the expectation came from (for
example `expected 1 (source: Tracking_event!H19) but was absent`). Nobody edits the sheet to make a test
pass (RULES R2.4).

## 7. Editing on the device (WP-V3)
You can also change expected results on the phone, without the sheet and without a build:
1. Cheat Panel → **QA Automation** → **Specs** tab → pick `tracking_plan`, `unlock_flow` or `iap_spec`.
2. Tap down to the row (e.g. Events → game_over → Params → context) and type the new value. A bad value turns red
   with the reason, and it can't be saved. Required and Type are tap-to-change buttons.
3. **Save**. The device keeps its own copy (revision + 1; the old one goes to history). A Validator session that is
   running judges the next events by it at once.
4. On the PC, run `Sync-Specs.ps1 -Serial <device>` (section 8). Review the diff and commit it; the next build bakes
   it in.
- **Discard** drops unsaved changes. **Reset to baked** (tap twice) removes the device copy.
- If the phone's Specs tab shows **"edited on older specs than this build"**, the phone has an edit made before you
  installed a newer build: sync it to the PC (section 8) or Reset to baked. A copy that was never edited gives way
  to the newer build by itself.

## 8. One master, two ways to edit it (D-058)
The JSON files in `Assets/_Automation/Configs/Specs/` are the **master copy**: every tool reads them, and every build
bakes them in. The sheet (CSV) and the phone's Specs tab are two ways to change it.

One command brings every copy in step:

```bash
.\tools\Sync-Specs.ps1 -Serial 127.0.0.1:5555
```

1. It takes your phone edits into the master.
2. It copies sheet edits into the master, or master edits (from the phone) back into the sheet, whichever changed.
3. It sends the master to the phone, then checks that every copy agrees.

Without `-Serial` it does steps 2 and 3 only for the sheet. `-WhatIf` shows what it would do and writes nothing.

**When both sides changed the same spec**, it stops and shows the rows that differ, for example
`unlocks[guide.rules].untilLevel : master "6" | CSV "5"`. Nothing is overwritten. You decide:
- `-Take csv` keeps the sheet's version, `-Take master` keeps the master's, `-Take device` keeps the phone's;
- or copy the rows you want into the sheet by hand and run the command again.

**Google Sheet.** The tools only read the sheet; they never write to Google. When the master has changes the sheet
lacks, the command writes the tabs to `Builds\QA\specs-export\<game>\`. Upload them by hand (File → Import → Upload →
Replace current sheet). The check turns green once the sheet matches.

**The check** (`Test-SpecSync.ps1`) also runs at the end of every unit-test run, and it is red when:
- the sheet and the master differ;
- the master was changed by hand without the tools (run `Sync-Specs.ps1`, which stamps it and puts it into the sheet);
- the phone has edits the master lacks, or holds an older copy (with `-Serial`).

Single-direction tools, if you need them: `Import-Specs.ps1` (sheet → master), `Export-Specs.ps1` (master → sheet),
`Pull-Specs.ps1` (phone → master) and `Push-Specs.ps1` (master → phone). Each one refuses to overwrite the other
side's edits in the same way.
