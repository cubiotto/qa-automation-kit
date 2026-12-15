# QA Automation: user guide

The same guide as the **Help** screen in the game (WP-UX, D-059), with a few PC notes. The tool is in the
automation (CHEAT) builds only: open the game's Cheat Panel and tap **QA Automation**. For testers, the shorter
[TESTER_MANUAL.md](TESTER_MANUAL.md) (also the QA Tool's **Help** page) says what the automatic tests check, how to
prove a test is right, and what you can change yourself.

## What this tool does
It watches the game while you play and compares what happens with the **expected results**: tracking events, feature
unlocks and in-app purchases. Anything different is shown in red, with what was expected. Nothing is ever filled in
from the live game: you decide what the game should do.

## Home
Four big buttons:

| Button | What it is for |
|---|---|
| **Check while I play** | Play the game while every tracking event and unlock is checked |
| **Expected results** | See or change what the game should do |
| **Reports** | Every check you ran, newest first |
| **Help** | This guide |

The line under the title says whether the tool is ready and which level the game is on. When a check is running, a
blue card shows what to do next; tap it to go back to the game. **Advanced** (bottom right) is for developers.

## Check while I play
1. **What to watch while you play** (step 4b-d, owner 2026-10-21): tap the topics you care about this time, or
   **Everything** (as before). The topics come from your expected results: the **Topic** column of the sheet's
   *Tracking_event* tab (Dino Doku: Starting and ending levels, Boosters, Hearts and losing, Ads, Tutorials; an event with
   no topic is in Other events), plus **Feature unlocks** (the unlock checkpoints) and **Saved progress** (a level you
   leave mid-way, by Back to Home or the phone's Home key, is compared when it is back: the level, the hearts, the fossils
   found, every cell, no new game_start). Step 4b-f: **each topic also checks what the game does**, its game rules (Topic
   column of Game_rules; new topics Playing a level, Chapter rewards, Settings): each time something those rules name happens, the
   number on screen, the save, the copy stored on the phone and the tracking event must agree with the rule; the live
   list shows one row per rule and feature, tap it for the readings; console `qa.rules.now` reads every feature now,
   `qa.rules` lists the rows, `qa.rules.plant` makes the next one fail on purpose). Only what you watch is judged; every other event sent is listed once in the
   report under **Not watched this time** (how many times, its topics), neither passed nor failed. The line under the
   chips says what each watched topic covers. Your choice is kept on the phone (`QAAutomation/watch.json`) for next time.
   To change the topics, edit the Topic column (`a; b` puts an event in two topics) and Sync.
2. There are **no test cases** in Check while I play (owner 2026-10-22): you just play, and the report shows everything
   that was checked. Test cases (step by step) run as **automatic tests** from the QA Tool.
3. Optional: **Start from** the game as it is or a chosen level, and what to do with the **tutorials**.
4. Tap **Start checking**. If you start from a level, your real progress is saved first and put back when you stop.
5. Play. The bar under the game's header says what is watched and counts the checks. A
   failure shows in red at the top for a few seconds.
6. Tap **Stop** twice to end. The report opens.

The bar's buttons: **Details** (everything checked so far), **Move bar** (put it at the bottom, above the ad banner,
and back), **Stop**.
Stopping during a tutorial is safe: the tool steps through the rest of it and clears what the tutorial was waiting for,
so the next tutorial works without reopening the game (step 4). A check in which nothing was judged says **nothing
checked**, not Passed.

## Expected results
1. Pick what to change: **Tracking events**, **Feature unlocks**, **In-app purchases** or **Test settings** (the run's own
   settings: levels to play, seconds to wait, tests switched off; see "On the PC: the QA Tool"). Levels are not here: they
   are changed in the sheet, then Sync.
2. Open a list and tap a row, for example *Tracking events › game_over › context*.
3. Change a value:
   - **Must be sent**: Yes or No.
   - **Value type**: Text, Whole number, Decimal number, Yes-No or Any.
   - **Expected value**: pick a kind, then type its value. The sentence under it says what it means, e.g. "Must be
     -1, 0 or 1.":

     | Kind | You type | Means |
     |---|---|---|
     | Any value | — | anything is fine |
     | Exactly | `classic` | must be classic |
     | One of | `0, 1` | must be 0 or 1 |
     | Between | `1` and `60` (either may be empty) | 1 to 60, or "0 or more" |
     | Not sent | — | must not be sent |
     | Same as the game shows | `level` | the level on screen at that moment |
     | Same as an earlier event | event, step, parameter | e.g. the same ID as game_start in step 1 |
     | More kinds… | | a unique ID, a pattern, anything except, time between steps, JSON, not checked, rule text |
   - **Special cases**: "When *level_abandoned* is *1*, expect exactly *-1*".
4. Tap **Save**. A running check uses the change at once. A value in red can't be saved until it is fixed.

Other buttons: **Undo my changes** (before Save), **Check for mistakes**, **Use the build's version** (tap twice:
your saved changes on this phone are set aside, kept in history).

### Pick the events to test from the game code
The tool knows every tracking event the game code sends (the **event list**, made by the code checks on the PC and
carried by each test build). You choose which ones to test:

1. **Expected results › Tracking events › Events › + Add an event from the game code.**
2. The list shows each event, what it sends, and whether it is **Tested** or **Not tested**. Notes in yellow say when the
   game never sends an event (**Never sent: unused code**, or **nothing in the game calls it**); **Adjust only** means it
   goes to Adjust, not Firebase; **Name built at runtime** means a family of names such as `retained_user_day_{N}`.
3. Tap an event. It is added with its parameters and the values the code makes obvious, each marked in yellow
   **From the game code: check it**. Those values were copied from the code, so a bug in them would pass: compare each
   one with what the game should do, then change it or tap **Looks right**. Then **Save**.
4. To stop testing an event, open it and set **Tested** to **No**. Nothing is deleted: the Live Check simply stays quiet
   about it, and **Yes** brings it back as it was.

Events you never picked are **Not tested**: a Live Check doesn't list them as Extra (they are only in Technical
details). An event the game sends that is not in the code's list at all is still **Extra**. Every report, the Code
checks and What was checked show how many values from the code are still to check.

Your saved changes stay on the phone until the PC syncs them (below). If the phone says **"edited on older expected
results than this build"**, a newer build was installed after your edit: sync it to the PC, or use the build's
version.

## Reports
Newest first, with the result in a word: **Passed**, **Failed**, **Running**, **Not finished** (closed before Stop).

**Space on this PC** (QA Tool, All reports): how much the reports and the test builds take, and two ways to free it.
**Make old runs smaller** halves the pictures and zips the long logs of old runs; every report page still opens.
**Delete old test builds** (the **Test builds** tab) deletes the builds you tick; the newest build of each kind is
never deleted. In the list, **Pin** keeps a report; tick reports and **Delete the selected reports** to delete them.
A pinned report and the newest report of each kind are never deleted, and every deleted report's results stay in its
game version's summary (**Versions** tab: per test set, the last result, what it found and how many runs passed).
Each action asks first and says how much it frees.
A report starts with the counts and any warning, then the **problems**, then the tracking events: one row per event
(how many times it was sent and when; tap it to see each send's parameters; a failed send keeps its own red row). Then
the steps, and the feature unlocks, grouped by kind (**Boosters**, **Ads**, **Guides**, **Tutorials**, **Screens and
popups**; a booster's lock label and tutorial sit right under it). Each feature is one row: the levels it was checked
on, what it was there (e.g. "locked at 1–2 · usable at 3–5") and its results ("Passed at 2–5 · Skipped at 1: the
first-gameplay tutorial hides the booster bar"). Every single check is one tap away (tap the feature on the phone,
**Show every check** on the PC). Last, what wasn't checked this time, with what to play to check it (e.g. "play level 3 to check it"). **Technical details** at the end are for developers. **Share** and **Copy text** send the summary as text;
nothing leaves the phone unless you pick an app.

## Words used
| Word | Means |
|---|---|
| **Passed** | the game did what was expected |
| **Failed** | the game did something else; the report says what |
| **Waiting** | that step hasn't happened yet |
| **Not checked this time** | you didn't play that part, so it couldn't be judged (not a bug) |
| **Extra** | the game sent something the expected results don't list |
| **Skipped** | it couldn't be checked here; the reason is shown |
| **Known bug** | already reported (for example F-026); listed, not counted as new |
| **Not tested** | an event of the game code you didn't pick (or unticked): the tool stays quiet about it |
| **From the game code: check it** | a value copied from the game code when you picked its event; nobody has checked it yet |

## On the PC: the QA Tool
Double-click **`QA Tool.cmd`** in the kit folder (for example `D:\Automation Projects\QA-Kit`). A window opens (it is
Microsoft Edge without an address bar). There is nothing to install, and your Windows settings are not changed.

### Projects: pick, add, update
The QA Tool works on one game at a time. **Switch game** (at the top of the home page) opens the **Projects** page. The
first time, before any game is added, the QA Tool opens on this page.

| Part | What it does |
|---|---|
| **Games** | the games on this PC, with their folder, Unity version and automation version. **Open** switches to that game: the QA Tool reloads in a few seconds |
| **Automation in <game>** | compares the automation in the game (`Assets\_Automation\Kit`) with the kit's. When they differ, **Update the automation** copies the kit's into the game. Only `Assets\_Automation\Kit` changes; the old copy is kept in the kit's `.state\backups`. Run the code checks afterwards |
| **<game>'s automation in the kit** | the game's own automation (`Assets\_Automation\<Game>` and `Automation`, without reports and this PC's settings) against the kit's copy in `games\<Game>`. **Save to the kit** copies the game's into the kit (then commit the kit repo to share it); **Get the kit's copy** copies the kit's into the game. The replaced copy is kept in the kit's `.state\backups`. A game added with an Android package the kit already has gets its stored automation at once |
| **Add a game** | paste the game's folder and press **Check the folder**: it must have `Assets`, be a Unity project and build for Android. Then **Add and set up** (a new game: its project profile, its own QA folders and the automation, all inside `Assets\_Automation` and `Automation`) or **Add to the list** (a game that already has QA files: nothing is written) |
| **This PC** | whether the game's Unity version, adb, Edge and git are on this PC, and how to get what is missing. Nothing is installed for you |

The QA Tool never writes a game's own files: only `Assets\_Automation`, `Automation` and `Builds\QA` (QA builds and the
tool's own files; the check says whether the game's git ignores `Builds`). After adding a new game, set it up with
Claude: open Claude Code in the kit folder and say "onboard <game>".

**When it opens**, it looks for the phone (BlueStacks, or a phone plugged in), copies the phone's new reports to the
PC, and compares the three copies of the expected results: the **phone**, the **sheet** and the **main copy on this
PC**. It only looks: nothing is changed until you press a button.

The **Automatic tests** card comes first, at the top (owner 2026-10-20), with **Test settings** and **Test cases** as buttons under Run all; the other cards follow.

| Card | What it shows | The button |
|---|---|---|
| **Expected results** | whether the copies agree, in one line: *All copies match*, *The phone has edits not yet on the PC*, *The sheet has edits not yet on the PC*, *The phone has an older copy*, or *changed in two places* | **Sync expected results** brings every copy in step: an edit made on the phone or in the sheet goes into the main copy and the other places |
| **Reports from the phone** | the newest Live Checks; each opens as a web page | **All reports** lists every report on the PC |
| **Code checks** | the last result and its first problem | **Run code checks** (about 3 minutes; close Unity first) checks the game code against the expected results, before any build |
| **Test build** | the build on the phone | **Make a test build and install it** (about 6 minutes; close Unity first) builds the QA build, installs it and starts the game |
| **Automatic tests** | the last automatic run on the phone and its result, e.g. *Test build is safe: passed · 5 passed · 0 failed* | **Run: Test build is safe** (about 1 minute) restarts the game on the phone, runs the tests there (test services only, the tool's own checks, every screen known, the expected results valid, the save untouched while idle), puts your progress back and copies the report: **Open the report**. **Run: Feature unlocks** (about 1 minute) does the same for your **Feature unlocks**, **Run: Tracking events** (about 3 minutes) for your **Tracking events**, **Run: Saved progress** (about 2 minutes) checks a level left halfway comes back as it was, and **Run: Every level** (about 10 minutes) plays every level to a win (all four below). While a run lasts, the QA Tool is the phone's helper: when a test asks, it presses the phone's Home key and opens the game again, or closes and reopens it (keys only, never a tap, never over an ad; D-074) |

**Run: Feature unlocks.** For every row of your Feature unlocks, the phone opens the level before the feature unlocks
and its unlock level (for a feature with an "until" level, also that last level and the one after it), and checks the
feature there the same way a Live Check does: what you expect, what the game's rule says, and what is on the screen. A
feature that comes after a win (the full-screen ad) is checked by winning the level before. A booster with its own
tutorial is checked with it: the tutorial is left not done, so at the level before it must **not** show, and at the
unlock level it **must** show; the phone then goes through it as a player would (taps the booster the hand points at,
then Got it) and checks the booster again, now usable. The other tutorials are marked done.
The phone uses its own copy of your expected results (so an edit you made on the phone counts even before Sync).

- **Ads are switched off for the run**, in the Cheat Panel, the way you would: a real full-screen ad would stop a run
  that nobody watches, and nothing may tap an ad. So the **Banner ad** is **Skipped** ("ads are switched off"), and the
  full-screen ad is judged on the game's rule. Ads are on again the next time the game starts.
- **The report** starts with the counts, then **Feature unlocks** grouped as in a Live Check (e.g. *Hint booster · levels
  2–3 · locked at 2 · usable at 3 · Passed*), then one line per test (*Hint booster: locked before level 3, usable from
  level 3 · Passed · 3 checks passed*). The tool's own check (a copy of your expected results with a wrong unlock level
  planted on purpose, which must be caught) shows only when it was not caught: then the run fails, because the results
  could not be trusted. The mistake is planted on a feature whose own test passed in this run, never on one you changed
  on purpose: one level higher than your wrong value could be the game's real level (step 4: Hint booster set to 2, the
  plant made it 3, which is the game's).
- **Pictures** (on the PC page, and "See the screenshot" on the phone): one per level where the screen is the
  evidence, e.g. *Hint booster · Level 2: locked · Level 3: the tutorial shows · Level 3: usable, after the tutorial*,
  and the Rules guide at each of its levels. None for the ads (they are off) or for the tool's own planted check.
- Your game progress is saved before the run and put back after it (the report says so).

**Run: Tracking events.** The phone plays level 1 by itself and checks every tracking event the game sends, the same way
a Live Check does (your Tracking events: each parameter and its rule):
- **game_start is sent when a level starts**: level 1, never played before, is started; what the game sends then is checked.
- **game_over is sent when a level is won**: level 1 is started and won; what the game sends at the win is checked.
- **Losing a level sends game_over**: level 1 is started and lost (wrong taps until no hearts are left).
- **Using a booster sends bi_resource_event**: at the level where every booster is unlocked (5 for Dino Doku, from your
  Feature unlocks), each booster is used once; each use must send bi_resource_event with its values.
- **Your test cases, step by step** (*Test case: Win a level in one go*, *Lose a level, restart, win*, *First tutorial on
  a fresh install*): the phone sets up the test case's start state, plays its steps (start, win, use a booster, lose,
  restart, wait) and checks each step: the step's events and their rules
  (e.g. game_over has the same ID as the game_start of step 1). Unlike a Live Check, **an expected event that never comes
  is a failure** ("game_over was never sent"): the phone did play that step.
- **Leaving a level and the app** (step 3e, D-074): *Back to Home mid-level, resume, win* (S4) taps the level's back
  button, then Play again; *Leave the app mid-level, come back, win* (S2) leaves the app for real: the QA Tool on the PC
  presses the phone's Home key, waits 5 s and opens the game again (it only presses keys, never taps, and refuses while an
  ad has focus). The test then says **T3** and who did it (*the PC pressed the Home key and opened the game again*). From
  the phone's Cheat Panel in **Assisted** mode a person does it after a prompt (T2); in Unattended mode the case is
  Skipped ("needs someone outside the app"). A step that only says what must not come (*no game_start* when the level
  comes back) is watched for 3 s, then closed.
- **Known bug, not a new failure**: both cases hit F-026 (game_over sends no context when a level is left; you expect -1,
  D-073). Those checks are ✗ with *known bug F-026*, and the test is **Known bug**, listed under *Known bugs*; any other
  problem in the same test would make it **Failed**. The proven bugs are the game map's `knownBugs` list, the same one the
  Code Scanner and the unit tests use.
- **Not checked in this run** lists the events you test that no test made the game send (for Dino Doku: the purchase and
  the two ad events), with your own description of when they are sent.
- Events the game sends but your expected results don't list are shown as **Extra**, not as failures; events you didn't
  pick to test stay quiet (Technical details), as in a Live Check. Only the events of each test's own moment are checked:
  what the game sends while the phone sets up a level or leaves one is not.
- **The report** shows the counts (*events sent as expected*), then **Tracking events** exactly as in a Live Check report
  (one row per event; open it to see, for each send, every parameter with what was sent and what you expected, ✓ or ✗:
  *game_mode: sent classic · expected classic*), then each test case's steps (*1. Start a level · game_start sent ✓ · 2.
  Win · game_over sent ✓*), then one line per test. The self-check (a copy of your expected results with a wrong
  game_start value planted on purpose, which must be caught) runs every time but shows only when it was **not** caught
  (step 4, owner 2026-10-13); then the report says not to trust it.
- **No pictures**: an event is checked on what the game sent, so a picture of the screen proves nothing.
- Ads are switched off for the run and your game progress is put back afterwards, as for Feature unlocks. Values copied
  from the game code that no one has checked yet are counted at the top, as in a Live Check.

**Run: Saved progress.** (step 3e, D-074) The phone checks that a level left halfway comes back as it was:
- **After Back to Home, the level comes back as it was** (T1): level 1 from a clean start, then part of it is played (a
  fossil found, an X marked, one wrong tap: a heart lost), the level's back button, then Play again.
- **After the game is closed and opened again, the level comes back as it was** (T3): the same, but the QA Tool on the
  PC does what a player does: the Home key (the game saves as it goes to the background), the game closed, then opened
  from its icon. The run picks up where it was after the restart. From the Cheat Panel in Assisted mode a person does it
  (T2); in Unattended mode it is Skipped.
- Each passes when, after coming back, the **level**, the **hearts** and **every cell of the board** (each cell as it is
  drawn: hidden, X, red X, fossil) are what they were before leaving, and **no game_start** was sent (a resumed level is
  not a new game). The level is then won, so the board doesn't linger.
- **The report**: **Saved progress**, one row per way of leaving with *before leaving* and *after coming back* (e.g.
  *level 1, 1 heart, 2 of 4 fossils found*), who did the step outside the app. The self-check (Back to Home with one heart
  more planted as expected, which must be caught) shows only when it was not caught.
- **Your Saved progress cases** (step 4b-c; sheet tab *Saved_progress_cases* or the QA Tool's Test cases page) run after
  these two, one test each (*Saved progress case: …*): as much played as the row says, left the way it says (Back to
  Home, leave the app, close the game), and judged on the level, the hearts, the fossils found, the board and game_start,
  each as the row expects (empty = as before leaving). The report row starts with *Case R1-close*. Its self-check plants
  one fossil more on the first Back to Home case.

**Run: Every level.** The phone plays every level your **Levels** list (expected results, *Level_range* in
`Automation\Docs\SpecSources\DinoDoku`, not the starter copy in the kit's `templates\sheet`: levels 1 to 60 for Dino Doku), one
after the other, each from a clean start: that level next on Home, the tutorials marked done. Each
level is its own test (*Level 7 is played to a win*), and passes when:
- it **opens** from Home and takes input;
- it is **won** the game's own way (for Dino Doku: every fossil revealed), and the **win popup** comes;
- the **saved level is the next one** (level 8 after level 7): a won level moves you on;
- **no unexpected error** is logged while it is set up and played (errors the tool knows the game logs on purpose are
  left out);
- its **board size** is the one your *Level_sizes* tab gives (step 4b-c; *expected 6×6, but 5×5* otherwise; a level the
  tab doesn't list is not size-checked).

Then the phone leaves the win popup and goes on to the next level. After the levels it plays **your Level cases** (sheet
tab *Level_cases* or the QA Tool's Test cases page; step 4b-c), one test each (*Level case: …*): the level from a clean
start, each fact judged at its moment, shown in the report's **Level cases** table (one row per fact: expected, seen,
passed or failed). A fact whose moment never came (the level did not open, say) is *not judged*, and the case fails for
that reason. Its self-check plants the first case's first *opened* fact wrong.
- **The report** shows the counts (*levels won 60 / 60*), then **Levels**: one row per level in plain words, e.g. *Level 7
  · Passed · won in 6 s: the win popup came, level 8 is next, no errors*, or *Level 12 · Failed · Level 12 opens and takes
  input: expected the level open within 15 s, but it did not open*. A level the game doesn't have fails at once:
  *Level 61 in your Levels list: expected a level 61 that opens, but the game has no level 61 (Play shows a notice
  instead: see the screen)*, and the levels after it are **Skipped** (*not played: the game has no level 61*). A level
  that could not be checked says **Skipped** and why. After the last level the phone plays level 1 again: that is the
  self-check (the next level planted wrong on purpose, level 3 expected instead of 2, which must be caught); it shows in
  the report only when it was not caught.
- **Pictures** only where the screen is the evidence: a level that did not open, could not be won, or whose win popup did
  not come (**See the screen** next to its row). None for a level that passed, none for a wrong saved level or an error
  (the screen shows neither), none for the tool's own planted check.
- Ads are switched off for the run and your game progress is put back afterwards, as above.
- If you remove a level from the Levels list, it is not played; if the game loses a level that the list still has, that
  level **fails** ("the game has no level N"). A game with no Levels list plays the levels its game map counts, and the
  report says to check that count by hand. The Levels list reaches the phone with **Sync** (step 4b-a, D-076; no build).

**Run all** (step 4b-a, D-076) runs Test build is safe, Feature unlocks, Tracking events, Saved progress and Every level
one after another, leaving out a set unticked *in Run all* in Test settings; the card then shows one line and one report
link per set, and *Not run (switched off in Test settings)* for the sets left out.

**Test settings** (a button under Run all; D-076) is a page of the run's own settings, kept as expected results
(`Configs/Specs/test_settings.json`, sheet tabs *Test_settings* and *Tests_off*, the phone's Expected results › Test
settings), synced like the others and never read from the game:
- **Every level: first / last level to play**: cuts the Levels list for a run (empty = the whole list); the report
  says *this run plays levels 3 to 5 (Test settings)*.
- **Seconds the app stays away** (5), **seconds to wait for a level to open**, **for the win popup**, **for a step's
  event** (15 each): out of range is refused when typed or saved, and a bad value already on the phone falls back to the
  default (with a line in the developer log).
- **Which tests run**: each set's tests from its newest report on the PC, ticked = runs; an unticked one is recorded
  **Skipped: turned off in Test settings** (with the note, if any). A template id (`LVL-PLAY`, `TRK-TC`) switches off all
  its cases; a set id (`LVL`) only leaves the set out of Run all. Self-checks can't be switched off.
- **Save the Test settings** checks the values, keeps a backup of the main copy (`Builds\QA\qatool\backup\`), writes it
  (v + 1, edited by "QA Tool (test settings)"), then runs Sync, so the sheet and the phone have it before the next run.

**Test cases** (the button next to Test settings; step 4b-b; each form has a "How to fill in" guide, a hint line under every step and expected value, a help panel on its right for the box you are on (examples with Use; Try it for a pattern), examples to start from, and a Guide button for the full guide `TEST_CASE_GUIDE.md`; owner 2026-10-20) lists the tracking test cases (name, id, start, steps in words)
with **Change**, **Run it now** and **Delete**, and **New test case**. The form offers only the steps the phone plays by
itself (start a level N or a number, win, use a booster, lose, restart, Back to Home, play again, leave the app, come
back, wait); under each step, the expected events: event and parameter picked from your Tracking events, the expected value
by kind (the phone's kinds; "Rule text (advanced)" for anything else), a note. It checks as you type (an unknown event or
parameter, a missing value, *Come back* not right after *Leave the app*), and **Save the test case** stays off until it is
right. Save checks again on the PC (the sheet's own rules), keeps a backup, writes the case into the main copy's Tracking
events (steps numbered 1, 2, …; edited by "QA Tool (test case)"), then runs Sync: the sheet's Tracking_scenarios tab gets the
same rows a person would type. **Run it now** runs Tracking events on the phone with only that case (the test id
`TRK-TC-<id>`), and the result shows on the page with its report.

The page has four kinds (step 4b-c, 4b-e), picked at the top: **Tracking** (above), **Saved progress**, **Level** and
**Game rules**. The new
kinds are saved in your **Levels** expected results (sheet tabs *Saved_progress_cases* and *Level_cases*, synced like the
rest), and each has the same list, **Change**, **Run it now**, **Delete** and **New**:
- **Saved progress case**: a level (N = level 1, never played, or a number), how much is played before leaving (fossils
  found, X marks, hearts lost), how the level is left (**Back to Home**: the phone alone; **leave the app** and **close the
  game**: the PC from the QA Tool, or a person in Assisted mode, else Skipped), how long it stays away (empty = Test
  settings), and what must come back: level, hearts and fossils found after (empty = as just before leaving), the board
  (*every cell as before*, or *not compared*), game_start (*not sent*, or *sent* when the level should start again). Run
  it now = Run: Saved progress with only that case (`REG-RC-<id>`). A case that asks for more than the level allows (all
  its fossils, every heart) stops with *This case can't be played: …*: the row is wrong, not the game.
- **Level case**: a level, then facts, each at its moment (*when the level has opened*, *when it is won*, *on Home after the
  win*, *after the reward is claimed*): what to check comes from the game map's words (for Dino Doku: board size,
  fossils, fossils found, hearts, hint, magnifier, chapter, level, and the popups win popup, chapter reward, coming soon
  notice); a number by kind (Exactly, One of, Between, Anything except, or *more / less than at the start by*, counted from
  the value on Home before the level opened); a popup *shows* or *does not show* (one that should not show is watched 3 s).
- **Game rules** (step 4b-e; sheet tab *Game_rules*): the feature(s) (toggles), **When** (what happens, as the phone
  notices it), how the value changes (goes down by, goes up by, becomes, stays the same, switches, goes up by the number
  shown on another feature), the readings that must agree (on screen, in the save, stored on the phone, in the tracking
  event; only those the feature has can be tapped) and a Wait. No Run it now: a rule is judged in **Check while I play**
  under its topic (the Topic box: an event topic, Playing a level, Chapter rewards, Settings, Saved progress). The words come from the game map (`displays`, `happenings`), so the PC and the phone accept the
  same ones.
  Run it now = Run: Every level with only that case (`LVL-TC-<id>`).
Both are checked as you type and again on the PC (the sheet's own rules) before Save keeps a backup, writes the main copy
(edited by "QA Tool (test case)") and syncs.

One job runs at a time; the other buttons say what they are waiting for. While a job runs, its steps are listed. When
it ends, a line says what happened; **What happened** at the bottom keeps the latest lines.

**Events in the game code** (the link on the Expected results card) is the same event list as on the phone: tick
**Test it** for the events to test, untick to stop testing one (nothing is deleted), and tick **Looks right** for each
value from the code you have checked. **Save my picks** writes the main copy (a backup is kept), then syncs the sheet
and the phone. If the phone or the sheet has edits of the tracking events not yet on the PC, it asks you to **Sync**
first and changes nothing. In the sheet, the same marks are the **Tested** and **Check By Hand** columns. The list is
renewed by **Run code checks**; the phone gets it with the next test build.

**Project settings** (the link under the title) is everything the tools know about this game, in one place. **The
game** shows the shared settings (game, Android package, Unity version, the frozen game code, the automation version);
they live in `Automation\Projects\DinoDoku\project.json` and change through git. **This PC** is yours only: the Unity
editor, adb and the test phone; change them there and tap **Save this PC's settings** (they are kept in `local.json`
next to it, never committed). At the top, one line says whether the settings match the project (Unity version,
package, every folder the tools use); a red line names what doesn't match. Below: the expected results, the known
bugs, the reports, and the **game map**: what the game is made of for the automation (its screens, buttons, save data,
unlocks, ads and Cheat Panel), kept in `Automation\Projects\DinoDoku\game_map.json`. **Run code checks** checks that
every entry is still in the game code, and measures how much of the map the scanner finds from the code alone (what a
new project would start with). **Still written by hand** lists the few things that stay code (for example how to win a
level).

**Changed in two places.** If the same expected results were changed in two places (for example on the phone and in
the sheet), Sync changes nothing at all. It shows the rows that differ (what the PC has now, and what each place
says) with two buttons, for example **Keep the phone's** and **Keep the sheet's**. Nothing is written until you pick
one. **Decide later** leaves everything as it is. The copy you don't keep is saved in `Builds\QA\qatool\backup`.

**After Sync, on the phone**, the new copy applies at once (no restart). If you were editing at that moment, Save says
so and keeps your change on screen: tap **Undo my changes** to load the new copy, then make your change again.

**The report pages** (Live Check, Code checks, What was checked) open in the browser with problems first. **What was
checked** shows, for every expected result, what each tool said: the code check, the unit test and the Live Check.
Under Code checks, **What was checked, by which tool** lets you pick the Live Checks to include.

**Advanced** (on the Test build card):
- **Build with my seeded bug**: builds and installs the game with the game files you changed on purpose, to see that
  the tools catch it. **Run code checks with my change** does the same for the code checks. Your change is never
  undone by the tool.
- **Prove the game is untouched**: shows "Game untouched: yes" when no game file differs from the frozen copy and a
  normal build holds no QA code (RULES R0.8).
- **Read the Google Sheet**: paste the sheet's link (shared by link). The tool only reads it; it never writes to
  Google. **Sync from this sheet** then brings its changes in. When the PC has changes the sheet lacks, the tabs to
  upload by hand are written to `Builds\QA\specs-export`.

Closing the window stops the QA Tool. If a job is still running, the window asks first, and the job finishes in the
background before the tool stops.

How the expected results move between the sheet, the phone and the PC: [SPEC_AUTHORING.md](SPEC_AUTHORING.md),
section 8.

### For developers: the scripts
The QA Tool runs these scripts unchanged; they still work from PowerShell in the kit folder (set QA_PROJECT_ROOT to the game folder, or pick the game in the QA Tool first). If Windows says
"running scripts is disabled", run this once in that window: `Set-ExecutionPolicy -Scope Process -ExecutionPolicy Bypass`.

| To | Run |
|---|---|
| Bring the phone, the sheet and the main copy of the expected results in step | `.\tools\Sync-Specs.ps1 -Serial 127.0.0.1:5555` |
| Copy the reports from the phone | `.\tools\Pull-Runs.ps1 -Serial 127.0.0.1:5555` |
| Run the code checks (Unity closed, ~3 min) | `.\tools\Invoke-UnitTests.ps1` |
| Make a test build | `.\tools\Build-QA.ps1 -Profile QA-Automation` |
| Install it on the phone | `.\tools\Install-Build.ps1 -Apk <file in Builds\QA> -Serial 127.0.0.1:5555 -Launch` |
| One QA Tool job without the window | `.\tools\QATool\Invoke-QAJob.ps1 -Job look -JobDir $env:TEMP\qa-look` |

The QA Tool's own files: `tools\QATool\` in the kit (the program and its screens); what it writes at run time:
`Builds\QA\qatool\` (job folders, backups, `qatool.log`).
