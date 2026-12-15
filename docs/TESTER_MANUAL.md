# Tester manual

For testers. It explains what the automatic tests check, how to tell that a test is right, and what you can change
yourself, without code. The same text is the **Help** page of the QA Tool on the PC. Developers have their own guides
(USER_GUIDE, SPEC_AUTHORING).

## 1. The tools in one minute

- **The QA Tool** (on the PC): double-click `QA Tool.cmd` in the kit folder. Every job is a button. **Switch game** picks the game to test.
- **The phone**: the game's Cheat Panel has a row **QA Automation**. There you check while you play (**Live Check**),
  change the expected results, and read reports. A Live Check starts with **What to watch while you play**: tick only
  what you care about this time (Boosters, Starting and ending levels, Hearts and losing, Ads, Tutorials, Playing a level,
  Chapter rewards, Settings, Feature unlocks, Saved progress) or Everything. **Each topic checks its tracking events and what
  the game does** (your game rules with that topic, 5.4): Boosters checks bi_resource_event and that the hint and magnifier
  counts change on screen, in the save and in the event. Only those are judged; the rest is listed once as **Not watched this time** (neither
  passed nor failed). The topics come from the **Topic** column of the sheet's *Tracking_event* and *Game_rules* tabs: change
  them there and Sync. There are no test cases in a Live Check: you just play, and the report is the result; test cases
  run as automatic tests (section 2).
- **Expected results**: what the game should do. The tests compare the game with them. You own them: the tests never
  take an expected value from the running game.

## 2. The automatic tests

On the QA Tool, the card **Automatic tests** has one button per set. The phone plays and checks by itself, while nobody
touches it. Each run restarts the game, switches the ads off (a robot must never tap a real ad), and puts your game
progress back at the end.

| Button | What the phone does | What must happen | About |
|---|---|---|---|
| **Run: Test build is safe** | looks at the build, then waits 30 s on Home | test services only (no real Firebase or payments), every screen known, your expected results readable, the save untouched while idle | 1 min |
| **Run: Feature unlocks** | opens the level before each feature unlocks and its unlock level | each feature locked (or hidden) before, usable (or shown) from its level, its tutorial shown once at the right level | 1 min |
| **Run: Tracking events** | starts a level and wins it; uses each booster once; loses a level; plays your test cases (also leaving the app and Back to Home) | every event the game sends has the parameters and values your Tracking events say | 3 min |
| **Run: Saved progress** | plays part of a level (a fossil found, an X marked, a heart lost), goes Back to Home and plays again; then does the same but closes the game and opens it again; then plays your saved progress cases (5.2) | the level, the hearts and every cell of the board come back as they were, and no new game_start is sent (your cases: as each row says) | 2 min, plus about 40 s a case |
| **Run: Every level** | plays every level of your Levels list to a win; then your level cases (5.3) | each level opens with the board size your Level_sizes tab gives, the win popup comes, the next level is saved, no errors (your cases: each fact as the row says) | 4–10 min |

When a run ends, **Open the report** shows what happened.

**Leaving the app, and closing it, are done for real.** The game can't press the phone's Home key or reopen itself, so
the **PC does it** during a run from the QA Tool: it presses Home, waits a few seconds and opens the game again, or
closes the game and opens it again. It only presses keys: it never taps the screen, and it refuses while an ad is on
screen. The report says who did it, for example *the PC pressed the Home key and opened the game again (T3)*.
From the phone's Cheat Panel, in **Assisted** mode, a person does that step after a prompt instead (*T2*). With nobody
to help (Unattended on the phone), those tests are **Skipped**, with the reason.

**What the automatic tests can't do yet**: watch an ad, buy something. A test case that needs one of these is
**Skipped**, with the reason. Check those parts by hand with a Live Check.

**Run all** (under the five buttons) runs the sets one after another (about 15 minutes) and shows one line and one
report per set. A set switched off in Test settings is left out.

### 2.1 Test settings: how the tests run
On the QA Tool, the button **Test settings** (under Run all, on the Automatic tests card at the top) opens a page where you choose, with no code and no build:

| Setting | What it does | Default |
|---|---|---|
| Every level: first / last level to play | plays only part of your Levels list, e.g. 1 to 5 for a quick run | the whole list |
| Seconds the app stays away | how long a test that leaves the app stays outside before coming back | 5 |
| Seconds to wait for a level to open / for the win popup / for a step's event | how long a test waits before it says *did not come* | 15 each |
| Which tests run | untick a test: it shows as **Skipped: turned off in Test settings**; untick *in Run all* to leave a whole set out of Run all | every test |

Press **Save the Test settings**: the main copy is saved (with a backup) and Sync sends it to the sheet and the phone; the
next run uses it. The self-checks always run. The same settings are on the phone (**Expected results › Test settings**)
and in the sheet (tabs **Test_settings** and **Tests_off**); after an edit there, press **Sync expected results**.
A value out of its range is refused when you type or save it.

## 3. Is a test right? Four ways to know

### 3.1 The self-checks (shown only when something is wrong)
Each set also plants one mistake on purpose (a wrong value in a copy of your expected results) and must catch it. When it
is caught, the report says nothing about it. When it is **not** caught, the run fails, the report lists it under
*Problems* and at the bottom (**Self-checks: is the tool itself working?**) and says **do not trust this report**. That
is a tool problem, not a game bug: tell the developer.

After the last level, **Run: Every level** plays level 1 once more: that is its self-check, not the run starting over.

### 3.2 Read the proof
In **Tracking events**, open an event: each time it was sent you see every parameter, what the game sent, what you
expected, and ✓ or ✗:

- ✓ `game_mode: sent classic · expected classic`
- ✗ `context: not sent · expected 1`
- · `x: sent 5 · not checked` (no rule for it in your expected results)

In **Feature unlocks**, the pictures show the screen at each level. In **Every level**, each level has its own row.
In **Saved progress**, each way of leaving has a row with what the game showed *before leaving* and *after coming
back* (level, hearts, fossils found); the board is compared cell by cell.

A ✗ that says **known bug F-026** is a bug already proven and handed over (here: game_over sends no context when a
level is left). The test shows **Known bug**, not Failed, and is listed under *Known bugs*, not *Problems*. If the same
test also has a new problem, it is **Failed** and the new problem is named first.

**Not checked in this run** lists the events you test that no test made the game send (for example
*bi_business_event, sent when: in-app purchase*). They are not failures; check them another way (3.5).

### 3.3 Try it yourself: change one expected value, see the test fail
The surest way, and it needs no code:

1. On the phone: **QA Automation › Expected results › Tracking events › game_start › game_mode**.
2. Change the value: **Exactly** `classic` → **Exactly** `hard`. **Save**.
3. On the PC: **Run: Tracking events**.
4. The report must say **Failed**: *game_mode: sent classic · expected hard*.
5. Put it back: on the phone, **Use the build's version** (tap twice), or set `classic` again and **Save**.

The same works for the other sets:

| Set | Change this | It must fail at |
|---|---|---|
| Feature unlocks | Hint booster's unlock level 3 → 4 | Hint booster at level 3: expected locked, the game shows usable |
| Every level | your Levels list's last level 60 → 61 (`Automation\Docs\SpecSources\DinoDoku\Level_range.csv`, then Sync; no build). Tip: set Test settings' levels to 59–61 for a 1-minute run | *Level 61 in your Levels list: … the game has no level 61* (any level after it is Skipped) |
| Tracking events | any expected value | that event and parameter |
| Saved progress | nothing to change: its self-check expects one heart more after coming back, and must catch it (it shows only if it doesn't) | nothing shown: the report stays Passed |
| Your saved progress case | its **Hearts after**: empty → one more than it will have (e.g. `2` after losing 1 of 2), then **Run it now** | *The hearts after Back to Home: expected 2 hearts, but 1 heart* |
| Your level case | an expected value, e.g. *board size* `=6` → `=5`, then **Run it now** | *Level 12, opened: board size: expected 5, but 6* |

### 3.4 Plant a bug in the game (with a developer)
Change one value in the game's code on purpose (for example the hint booster's unlock level). On the QA Tool, use
**Advanced › Build with my seeded bug**, then run the tests. The test that covers it must fail. Undo your change in
the game afterwards (the QA Tool never undoes it for you).

### 3.5 Compare with your own play
Start a **Live Check** on the phone, play the same thing by hand, and compare the two reports. Use this for what the
automatic tests can't do yet (ads, purchases).

## 4. Reading a report

| Word | Means |
|---|---|
| **Passed** | the game did what your expected results say |
| **Failed** | the game did something else; the line says what was expected and what happened |
| **Skipped** | it could not be checked in this run; the reason is shown (not a bug), e.g. *turned off in Test settings* |
| **Not checked in this run** | no test made the game do it; check it another way |
| **Extra** | the game sent something your expected results don't list |
| **Known bug** | already proven and handed over (for example F-026); listed, not counted as new |
| **Nothing checked** | a Live Check in which no event was sent and no level was entered: play something next time |
| **Not watched this time** | a Live Check: sent while you played, but its topic was not ticked, so it was not judged (not passed, not failed). Watch its topic next time to check it |
| **Not judged** | a level case's fact whose moment never came (for example the level did not open); the case fails for that first reason |
| **This case can't be played** | your saved progress case asks for more than the level allows (all its fossils, every heart): change the row, the game is not at fault |
| **Self-check** | the tool checking itself with a mistake planted on purpose; shown only when it failed |
| **T1 / T2 / T3** | who did the test: the phone alone (T1), with a person for one step (T2), with the PC for one step (T3) |
| **Technical details** | for developers; you can ignore it |

**Each problem is a card.** Its title says what is wrong in one sentence (for example *game_over was sent without
context*). Under it: **What happened** (the test, the step and the time; the same problem again is listed there, not as
a new card), a small table of **Expected** and **Seen** with ✓ or ✗ on each value, the **Verdict** (*New problem*:
looks like a game bug; *Known bug F-xxx*: already reported; *Tool problem*: the test could not finish, so the game was not
judged) and the **Next step**. Where the expected value comes from (the sheet cell, the decision) and the game's own
names are folded under the card; open them only if you need them. To report a bug, copy the card's title and table.

A report starts with the counts, then the problems and the known bugs, then each part (Saved progress, Tracking events,
Feature unlocks, Levels, Level cases). The self-checks appear only when one failed. A Live Check watching Game rules
also has a **Game rules** part: one row per rule and feature, with the value before, what the rule makes of it, and each
reading (on screen, save, stored, event); a wrong reading is red.

## 5. Change what the tests check (no code)

There are three places to edit your expected results:

- **the phone**: QA Automation › Expected results (Tracking events, Feature unlocks, In-app purchases, Test settings);
- **the sheet**: the CSV files in `Automation\Docs\SpecSources\DinoDoku` (open them in Excel or Google Sheets; the QA
  Tool's Expected results card names this folder). The kit's `templates\sheet` has files with the same names: they
  are only the starter copy for a new game, and editing them changes nothing;
- **Events in the game code** on the QA Tool: tick the events to test.

After an edit on the phone or in the sheet, press **Sync expected results** on the QA Tool, so every copy agrees.
The phone uses its own copy at once: an automatic run after a phone edit (or a Sync) already checks your new values,
with no new build. That is true for the **Levels** list too: it is changed in the sheet only, and Sync sends it to the
phone.

| You want to… | Where | How |
|---|---|---|
| change an expected value | phone, or sheet tab *Tracking_event* | pick the kind (Exactly, One of, Between, …), type the value, Save |
| test one more event, or stop testing one | QA Tool › **Events in the game code** (or the phone) | tick it; untick to stop (nothing is deleted) |
| add, change or delete a tracking test case | QA Tool › **Test cases** (or the sheet tab *Tracking_scenarios*) | see 5.1 |
| add a saved progress case (play some, leave, check what comes back) | QA Tool › **Test cases › Saved progress** (or the sheet tab *Saved_progress_cases*) | see 5.2 |
| add a level case (a level's own facts: board size, the chapter reward after it, …) | QA Tool › **Test cases › Level** (or the sheet tab *Level_cases*) | see 5.3 |
| add a game rule (when something happens, how a value changes; screen, save and event agree) | QA Tool › **Test cases › Game rules** (or the sheet tab *Game_rules*) | see 5.4 |
| change when a feature unlocks | phone, or sheet tab *Unlock_flow* | the level number, before and after states |
| change which levels the game must have | sheet tab *Level_range* (not on the phone) | First and Last, then Sync |
| play only some levels, wait longer, switch a test off | QA Tool › **Test settings** (or the phone, or the sheet) | see 2.1 |

### 5.1 Add a tracking test case
**The easy way: the QA Tool.** Open **Test cases** (the button under Run all, on the Automatic tests card at the top). Each form has a **How to fill in …** box, a line under each step and each expected value saying what it does, and a **help panel** on its right that explains the box you are on, with examples you put in with **Use** (for a pattern, a **Try it** box says whether a value matches). **Start from an example** (under the list) fills the form with a ready case to change. The **Guide** button opens the full guide (also `AutomationDocsTEST_CASE_GUIDE.md`): every step, every kind with Dino Doku examples, patterns (regular expressions) in plain words, common mistakes.
1. **New test case**. Type its **name** (the id is made from it; change it if you like) and pick where it **starts from**.
2. Each **step**: pick what the phone does (the table below, in plain words), with its level, booster or seconds when it
   asks. **+ Step** adds one; Up, Down and Remove move or drop it.
3. Under a step, **+ Expected event**: pick the event and the parameter (or *the event itself*) from your Tracking
   events, then the expected value by kind (Exactly, One of, Between, Not sent, …) as on the phone. A note is optional.
4. Mistakes show as you type (*Step 1: start a level needs N or a level number*); **Save the test case** stays off until
   there are none. Saving keeps a backup, writes the case into your Tracking events, and syncs the sheet and the phone.
5. **Run it now** (next to the case) plays only that case on the phone and shows the result there.

**Change** opens a case in the same form; **Delete** removes it (a backup is kept).

**The sheet way**, tab **Tracking_scenarios**, one row per value to check (the QA Tool writes the same rows):

| Column | What to write |
|---|---|
| Scenario | a short id, e.g. `S6-booster` (only on the first row of the case) |
| Title | its name in the reports, e.g. *Use the hint booster* (first row only) |
| Step | 1, 2, 3 … |
| Action | what the phone does at that step (table below) |
| Fixture | the start, on the first row: `level_N_first_play` (a level never played) or `fresh_install` |
| Expected Event | the event that step must send, e.g. `bi_resource_event` |
| Param, Expected | a parameter and its expected value, e.g. `currency` and `=broom` |

What the phone can do **by itself**:

| Action | Means |
|---|---|
| `level.load N` or `level.load 5` | start a level (N = level 1; a number = that level) |
| `level.win` | win the level |
| `booster.use` or `booster.use hint` | use a booster (the first one, or the one named: hint, magnifier) |
| `level.lose` | lose the level (wrong taps until no hearts are left) |
| `level.restart` | the Restart button after losing |
| `home.back` | go Back to Home from the level (the level's back button) |
| `level.resume` | tap Play again: the level you left comes back (a step that usually expects *no* game_start) |
| `app.unfocus` | leave the app: the phone's Home key (the PC presses it, or a person in Assisted mode) |
| `app.focus` | come back to the app (always right after `app.unfocus`: the PC or the person opens the game again) |
| `wait 5` | wait 5 seconds |

A step that only says what must **not** come (for example `level.resume` with Expected Event `game_start`, Expected
`absent`) is watched for 3 seconds, then counts as done.

Any other action (`app.relaunch`, `ad.watch`, `iap.buy`, …) makes the case **Skipped** in an automatic run; it still
works in a Live Check, where you play the steps yourself. (Closing and reopening the game is checked by **Run: Saved
progress**, not inside a test case.)

Example: *Use the hint booster* checks bi_resource_event when the hint booster is used at level 5:

| Scenario | Title | Step | Action | Fixture | Expected Event | Param | Expected |
|---|---|---|---|---|---|---|---|
| S6-booster | Use the hint booster | 1 | level.load 5 | level_N_first_play | game_start | level_id | =5 |
| | | 2 | booster.use hint | | bi_resource_event | virtual_currency_name | =broom |
| | | | | | bi_resource_event | flow_type | =sink |

A row with Scenario and Step empty continues the step above. The other parameters of the event are still checked
against your *Tracking_event* tab.

Save the sheet, press **Sync expected results**, then **Run: Tracking events**. Your case appears as *Test case: Use
the hint booster*.

### 5.2 Add a saved progress case
A saved progress case plays part of a level, leaves it, and checks what comes back.

**On the QA Tool:** **Test cases › Saved progress › New saved progress case**. Fill in the boxes (the same as the sheet's
columns below); mistakes show as you type, and **Save** keeps a backup, writes the case and syncs the sheet and the phone.
**Run it now** plays only that case.

**In the sheet**, tab **Saved_progress_cases**, one row per case:

| Column | What to write | Example |
|---|---|---|
| Case | a short id, starting with a letter | `R1-close` |
| Title | its name in the reports | *Close the game after finding 2 fossils* |
| Level | `N` (level 1, never played) or a level number | `5` |
| Find fossils, Mark X, Lose hearts | what the phone plays before leaving (empty = 0) | `2`, `1`, `1` |
| Leave by | `home` (Back to Home), `app` (leave the app and come back), `close` (close the game and open it again) | `close` |
| Away seconds | how long it stays away; empty = Test settings | `10` |
| Level after, Hearts after, Fossils after | what must come back; **empty = the same as just before leaving** | Hearts after `1` |
| Board | `as before` (every cell, the default) or `any` (not compared) | |
| game_start | `not sent` (the default: the level goes on) or `sent` (the level starts again) | |
| Note | optional | |

**Back to Home** runs with nobody's help. **Leave the app** and **close the game** are done for real: by the PC during a
run from the QA Tool, or by a person in Assisted mode; with nobody to help they are **Skipped**.

What the phone checks by itself: the level, the hearts, the fossils found, every cell of the board, and game_start.
What it can't: the phone closing the game by itself in the background, a phone restart, progress after an update or a
reinstall, leaving with no heart left, and how the board looks (colours, animations).

If a row asks for more than the level allows (finding every fossil would win it; losing every heart ends it), the case
stops with *This case can't be played: level 1 has 4 fossils left to find, so finding 4 would win it*: change the row.

Save the sheet, press **Sync expected results**, then **Run: Saved progress**. Your case appears as *Saved progress case:
Close the game after finding 2 fossils*.

### 5.3 Add a level case
A level case checks a level's own facts, each at its moment.

**On the QA Tool:** **Test cases › Level › New level case**: name, id, level, then **+ Fact** for each thing to check.
**Run it now** plays only that case.

**In the sheet**, tab **Level_cases**, one row per fact (Case, Title and Level on the case's first row only):

| Column | What to write |
|---|---|
| Case, Title, Level | the case's id, name and level number |
| When | `opened` (the level has opened), `won` (the win popup), `home after win` (back on Home), `reward claimed` (after tapping Claim on the reward) |
| Check | what to check, from your game's words. Dino Doku: `board size`, `fossils`, `fossils found`, `hearts`, `hint`, `magnifier`, `chapter`, `level`, and the popups `win popup`, `chapter reward`, `coming soon notice` |
| Expected | a number as in Tracking events (`=6`, `in:5\|6`, `range:1..3`, `!=0`), or `+1` / `-1` (than on Home before the level opened); a popup: `shows` or `not shown` |
| Note | optional |

Example: *Chapter 3 ends at level 23* (chapter 3 is levels 16 to 23):

| Case | Title | Level | When | Check | Expected |
|---|---|---|---|---|---|
| L23-chapter | Chapter 3 ends at level 23 | 23 | home after win | chapter reward | shows |
| | | | reward claimed | hint | +1 |
| | | | reward claimed | chapter | =4 |

A popup expected `shows` is waited for (the win popup time limit in Test settings); one expected `not shown` is watched
for 3 seconds. A fact whose moment never came (for example the level did not open) is **Not judged**, and the case fails
for that first reason. What the phone can't check: pictures and sprites (the right dinosaur part), text and translations,
sounds, ads, purchases, and whether a level has only one solution.

Save the sheet, press **Sync expected results**, then **Run: Every level** (tip: set Test settings' levels to a short
range; your level cases run after the levels). Your case appears as *Level case: Chapter 3 ends at level 23*.

### 5.4 Add a game rule
A game rule checks what the game **does**, not only what it sends: when something happens, a value must change as the
rule says, and up to four readings must agree with it:

- **on screen**: the number drawn (the hint button's 2), or the icons counted (2 hearts shown), or a switch on or off;
- **in the save**: the game's own data at that moment;
- **stored**: the copy written to the phone's storage, read back with the game's own reader. Some values are only
  written when you leave the app or the level ends (a hint used is one of them), so ask for *stored* only where the game
  should already have written it;
- **in the event**: the tracking parameter that carries the new value (the hint's `bi_resource_event` balance).

Rules are judged **while you play**: on the phone, **Check while I play**, tick the rule's topic (its Topic column, e.g.
Boosters) or Everything, play. Each time something
your rules name happens, a row appears: *A hint used · Hint (GR-01): 3 - 1 = 2; on screen 2, in the save 2, in
bi_resource_event.balance 2*. A failure names the wrong reading: *the rule says 3 - 1 = 2, but on screen 3 (wrong)*.
A reading that never showed up in time (the value is drawn on a screen you didn't open) is **Not seen**, not a failure.
Two more messages you may see, neither a failure: *"not judged, nothing changed … the game did not use the tap"* (a
**Skipped** row: the tap was a tutorial step, or a hint was already showing, so the game rightly ignored it), and
*"save not judged: this action won the level"* (the last fossil of a level: the game clears the level's save at a win,
so only the screen is checked). Quick actions are fine: two fossils or two boosters a moment apart are each judged with
the readings in between.

**On the QA Tool:** **Test cases › Game rules › New game rule**: tap the feature(s), pick **When**, say how the value
changes (goes down by, goes up by, becomes, stays the same, switches, goes up by the number shown on…), tap the readings
that must agree (only those the feature has can be tapped), and a **Wait** if the value shows later (600 for the level on
Home after a win). Save keeps a backup, writes the rule into your Levels expected results and syncs the sheet and the
phone. There is no **Run it now**: a rule is judged in a Live Check.

**In the sheet**, tab **Game_rules**, one row per rule:

| Column | What to write |
|---|---|
| Rule | an id, e.g. `GR-16` |
| Feature | what changes, from your game's words. Dino Doku: `Hint`, `Magnifier`, `Hearts`, `Fossils found`, `Fossils in the level`, `Level`, `Chapter`, `Missing parts`, `Chapter reward hint`, `Chapter reward magnifier`, `Music`, `Sound`, `Part won`, `Badge points`, `Vibrate`. Several, with `;` between: the rule applies to each |
| When | what happens. Dino Doku: `a hint used`, `a magnifier used`, `an ad watched for a hint`, `an ad watched for a magnifier`, `a wrong reveal`, `the first wrong reveal`, `a fossil revealed`, `a level started`, `Continue after out of lives`, `a level won`, `chapter reward claimed`, `the music switch pressed`, `the sound switch pressed`, `the level is back` (Back to Home, then Play) |
| Change | `-1`, `+1` (than just before), `=2`, `same`, `flips` (on and off), `+Chapter reward hint` (+ the number that popup showed), or a Tracking rule (`range:0..3`, `in:1\|2`, `!=0`) |
| Readings | `screen, save, stored, event`, the ones that must agree; empty = every reading the feature has |
| Wait | seconds the screen may still move; empty = 1. Use 600 when the value is shown on another screen later |
| Topic | which **What to watch** topic checks it: an event topic (`Boosters`, `Tutorials`, `Hearts and losing`, `Starting and ending levels`, `Ads`) or `Playing a level`, `Chapter rewards`, `Settings`, `Saved progress`; `a; b` for two; empty = Other events |
| Note | optional: where the rule comes from |

Example (Dino Doku's own rules are GR-01 to GR-15 in the sheet):

| Rule | Feature | When | Change | Readings | Wait |
|---|---|---|---|---|---|
| GR-01 | Hint | a hint used | -1 | screen, save, event | |
| GR-05 | Hearts | a wrong reveal | -1 | screen, save | |
| GR-10 | Level | a level won | +1 | screen, save, stored | 600 |

The wrong-tap tutorial (it sends no tracking event, so only a rule can check it) is under **Tutorials**: GR-16 *the first
wrong reveal* shows the popup (`=1`), GR-16b *a wrong reveal* after that shows none (`=0`), and GR-05 the heart lost.
To see it, start the check with Tutorials **Show them again**, then tap a wrong tile twice.

A word the phone doesn't know is refused when you Sync or Save, with the list of words it knows. Rules that need an ad
(GR-04, GR-07) are judged only when a person watches the ad: the tools never tap an ad. To prove a rule can fail: change
its Change (e.g. GR-01 to `-2`), Sync, use a hint in a Live Check: the row fails with the readings; then put it back.

## 6. What needs a developer

- a new kind of step (for example watching a rewarded ad, which needs fake ads first);
- a new known bug for the reports (the game map's list of proven bugs);
- ads in automatic runs (fake ads need the owner's approval first);
- a new screen or button the game map doesn't know;
- the automatic tests on another game (its game map and a few game-specific steps).

## 7. When something goes wrong

| You see | Do this |
|---|---|
| *No phone found* | start BlueStacks or plug the phone in, then try again |
| *The game is not installed* | **Make a test build and install it** |
| *changed in two places* (Expected results card) | pick which copy to keep; nothing is written until you choose |
| a run *did not finish* | the game was closed or the phone slept; run it again |
| *the PC did not leave: an ad has focus* | an ad was on screen, so the PC refused to press keys; run it again (ads are off in automatic runs, so this is rare) |
| a test is **Skipped**: *needs someone outside the app* | run it from the QA Tool, or from the phone in **Assisted** mode with a person at the phone |
| *Your game progress could not be put back* | run any automatic test again: it puts the saved progress back at its end |
| a test **Failed** and you think the game is right | check your expected value first (3.2), then tell the developer with the report |
