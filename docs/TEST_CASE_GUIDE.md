# Test case guide

This guide explains every box of the QA Tool's **Test cases** page in plain words, with examples from Dino Doku. Open it
from the **Guide** button on that page; the side panel next to each form shows the part of this guide for the box you
are on. The same text is in `Automation\Docs\TEST_CASE_GUIDE.md`.

## 1. Which kind of test case?

| You want to check… | Kind | The phone… |
|---|---|---|
| the events the game sends while you play (game_start, game_over, bi_resource_event…) | **Tracking** | plays your steps and checks each event and value |
| that a level left halfway comes back as it was (Back to Home, leaving the app, closing the game) | **Saved progress** | plays part of a level, leaves, comes back, compares |
| a level's own facts (its board size, the chapter reward after it, boosters given) | **Level** | sets the game to the level, plays it, reads the facts |
| what the game **does** when something happens (a hint used: the button, the save and the event all say one less) | **Game rules** | judges it while you play (Check while I play, Game rules ticked) |

A test case never changes the game. It only plays and looks. Every expected value is **yours**: take it from your
tracking plan or the game design, never from what the running game happens to show today.

**The fastest way to start:** on the Test cases page, under **Start from an example**, pick the example closest to what
you want, change what differs, and save. Section 8 lists the examples.

## 2. Tracking test cases

A tracking test case is a small play script. It has a **start**, **steps** (what the phone does), and under each step
the **expected events** (what the game must send right then, and what each value must be).
Test cases run only as **automatic tests** (Run: Tracking events, or Run it now on the QA Tool). Check while I play has no
test cases (owner 2026-10-22): there you just play, and its report shows everything checked.

### 2.1 Name, id and start

- **Name**: how the reports call it, e.g. *Use the hint booster at level 5*. Write what a person would do.
- **Id**: a short code made from the name. Letters, digits, - and _. You rarely need to change it.
- **Start from**:

| Start | Means | Choose it when |
|---|---|---|
| a level played for the first time | the game is set so the level is new: no saved board, tutorials done | almost always |
| a fresh install | level 1, every tutorial not done yet | you test the very first play or a tutorial |
| the game as it is | your current progress, untouched | you set the game up by hand first (rare) |

### 2.2 Steps

Steps run in order, top to bottom. Most cases begin with **Start a level**.

| Step | The phone… | Box | Usually expects |
|---|---|---|---|
| Start a level | taps Play on Home | `N` = the level Home is on (level 1 from a new start), or a level number like `5` | game_start |
| Win the level | reveals every fossil, leaves the win popup | | game_over |
| Use a booster | taps a booster button once | the booster (empty = the first one) | bi_resource_event |
| Lose the level | makes wrong taps until the hearts run out | | game_over with lose_cause |
| Restart after losing | taps Restart on Out of Lives | | a new game_start |
| Back to Home | taps the level's back button | | game_over with level_abandoned = 1 |
| Play again | taps Play after Back to Home: the level comes back | | **no** game_start |
| Leave the app | presses the phone's Home key (the PC, or a person) | | game_over with level_abandoned = 1 |
| Come back to the app | opens the game again; always right after Leave the app | | **no** game_start |
| Wait | waits | seconds, e.g. `5` | nothing |

**N is only for the Start a level box.** It is not a value: do not type N into an expected value (see 2.6).

### 2.3 Expected events

Under the step that makes the game send something, press **+ Expected event**, then pick:

1. **The event**, e.g. `game_start`. Only the events in your Tracking events are offered.
2. **The parameter**, e.g. `level_id`, **or "the event itself"** to check only that the event comes (or, with Not sent,
   that it does not come).
3. **How to judge the value** (the kind, 2.4), and type the value if the kind asks for one.
4. A **note** (optional): why you expect it, e.g. *tracking plan row 12*.

You don't need a row for every parameter. Every parameter of the event is **still checked against your Tracking events**
(their usual rules). Add a row only for what is special at this step, e.g. `attempts` must be `2` after a restart.

### 2.4 Which kind? Ask these questions in order

1. Must it **not** come at all? → **Not sent**
2. Is it the level, hearts or boosters **shown in the game right now**? → **Same as the game shows**
3. Must it equal **what an earlier event sent**? → **Same as an earlier event**
4. Do you know **the one right value**? → **Exactly**
5. Are **a few values** right? → **One of**
6. Is it **a number that may vary** within limits? → **Between**
7. Is **one value wrong** and all others fine? → **Anything except**
8. Is it **an id the game makes up**? → **A unique ID**
9. You only care that **it is sent**? → **Any value**
10. None of these fit, and the value has a **shape** (digits only, starts with…)? → **Matches a pattern** (2.5)

### 2.5 Every kind, with examples

| Kind | Means | Dino Doku examples | Watch out |
|---|---|---|---|
| **Exactly** | one fixed value | `game_mode` Exactly `classic` · `attempts` Exactly `1` · `virtual_currency_name` Exactly `broom` | no quotes; type the value as the game sends it (broom, not Broom) |
| **One of** | any value from a list, separated by commas | `context` One of `0, 1` · `flow_type` One of `source, sink` | each value exactly as sent |
| **Between** | a number in a range; an empty box means no limit on that side | `balance` Between `0` and (empty) = 0 or more · `time_spent` Between `1` and `120` | numbers only |
| **Not sent** | the parameter, or with "the event itself" the whole event, must not come in this step | `game_start` (the event itself) Not sent, after Play again · `lose_cause` Not sent, after a win | pick the step where it must not come |
| **Same as the game shows** | the value the game holds at that moment | `level_id` Same as the game shows `level` · `balance` Same as the game shows `booster.hint` | the box takes one of: `level`, `hearts`, `chapter`, `booster.hint`, `booster.magnifier`, `fossils.unlocked`, `fossils.total` |
| **Same as an earlier event** | the same value an earlier event sent | `game_over` `ID` Same as `game_start`, step `1`, `ID` | Step empty = the last time that event came |
| **Anything except** | every value but one | `context` Anything except `-1` | |
| **A unique ID** | a long code the game makes up (like `3f2a9c1e-…`) | `game_start` `ID` A unique ID | |
| **Any value** | it must be sent; the value doesn't matter | `time_spent` Any value | weakest check: use it only when the value can't be known |
| **Matches a pattern** | the value has a shape (2.6) | `level_id` Matches `^[0-9]+$` (digits only) | advanced; prefer the kinds above |
| **Rule text (advanced)** | a rule written as in the sheet's Expected column | `=5` · `in:0\|1` · `range:0..` | for copying from the sheet |

### 2.6 Patterns (regular expressions), in plain words

A **pattern** describes the *shape* of a value instead of the value itself: "only digits", "starts with lv_",
"three letters". You need it rarely: when a value changes every time but must always look a certain way. Your Tracking
events already use one: `level_id` must match `^[0-9]+$`, which means *only digits, at least one*.

**The symbols you need**:

| Write | Means | Example | Matches | Doesn't match |
|---|---|---|---|---|
| `^` | the value starts here | `^lv` | lv12, lvl | blv |
| `$` | the value ends here | `ad$` | rewarded_ad | ad_1 |
| `[0-9]` | one digit | `^[0-9]$` | 5 | 12, a |
| `[a-z]` | one small letter | `^[a-z]$` | b | B, 1 |
| `+` | the thing before, once or more | `^[0-9]+$` | 5, 42, 1000 | (empty), 4a |
| `*` | the thing before, any number of times (also none) | `^lv[0-9]*$` | lv, lv12 | lv_1 |
| `?` | the thing before is optional | `^-?[0-9]+$` | 7, -1 | +7 |
| `{3}` | the thing before, exactly 3 times | `^[0-9]{3}$` | 123 | 12, 1234 |
| `\|` | or | `^(broom\|magnifying)$` | broom | brooms |
| `( )` | groups things | `^(lv\|level)_[0-9]+$` | lv_3, level_10 | lvl_3 |
| `.` | any one character | `^a.c$` | abc, a1c | ac |
| `\.` | a real dot | `^[0-9]+\.[0-9]+$` | 1.5 | 15 |

**Always put `^` at the start and `$` at the end** when the whole value must have the shape. Without them the pattern
only has to appear *somewhere*: `[0-9]+` also matches `abc7xyz`.

**Ready-made patterns to copy**:

| You want | Pattern |
|---|---|
| digits only (a whole number) | `^[0-9]+$` |
| a whole number, maybe negative | `^-?[0-9]+$` |
| a number with a decimal point | `^-?[0-9]+(\.[0-9]+)?$` |
| exactly 3 digits | `^[0-9]{3}$` |
| starts with `lv_` | `^lv_` |
| ends with `_ad` | `_ad$` |
| contains `booster` anywhere | `booster` |
| small letters and _ only | `^[a-z_]+$` |
| a date like 2026-10-20 | `^[0-9]{4}-[0-9]{2}-[0-9]{2}$` |
| a version like 1.1.0 | `^[0-9]+\.[0-9]+\.[0-9]+$` |
| one of a few words exactly | `^(broom\|magnifying\|lives)$` (simpler: use **One of**) |

**Before you save a pattern**, check it with 2 values that must match and 1 that must not. The side panel has a
**Try it** box: type a value, it says *matches* or *doesn't match*.

**Don't use a pattern** when you know the value (use Exactly), when there are a few right values (One of) or for a
number range (Between): those say what you mean and their failure messages are clearer.

### 2.7 Common mistakes

| Mistake | What happens | Do instead |
|---|---|---|
| `level_id` Exactly `N` | the game sends `1`, not the letter N: the check fails | **Same as the game shows** `level` |
| Exactly `"broom"` with quotes | the quotes are part of the value: fails | Exactly `broom` |
| Exactly a time or an id | it changes every play: fails next time | Between, A unique ID, or Any value |
| Leave the app without Come back next | can't be saved | add Come back right after it |
| Expecting game_start on Play again | a resumed level is not a new game | game_start (the event itself) **Not sent** |
| Checking every parameter in every step | long cases, same checks twice | check only what is special to the step |
| Any value everywhere | the case can hardly fail | the strictest kind that is still always true |

## 3. Saved progress cases

The phone opens a level, plays part of it, leaves, comes back and checks the level is as it was.

| Box | What to write | Example |
|---|---|---|
| Level | `N` (level 1, never played) or a level number | `N` |
| Find fossils | fossils found before leaving; keep at least one hidden (finding all wins the level) | `2` |
| Mark X | X marks before leaving | `1` |
| Lose hearts | hearts lost before leaving; keep at least one (losing all ends the level) | `1` |
| Then it leaves by | **Back to Home** (the phone alone) · **Leave the app** (the PC or a person) · **Close the game** (the PC or a person) | Close the game |
| Away seconds | how long it stays away; empty = Test settings (5) | `30` |
| Level / Hearts / Fossils found after | **leave empty** = the same as just before leaving (the normal case); a number only if the game should change it | empty |
| Board | **every cell as before** (normal) or not compared | every cell as before |
| game_start | **not sent** (the level goes on, normal) or sent (the level starts over) | not sent |

**Recipes**: *Quick check after Back to Home*: Level N, 1 / 1 / 1, Back to Home, all "after" empty. *A long break*:
Leave the app, Away seconds 60. *Closing the game keeps the board*: Close the game, Find fossils 2.

## 4. Level cases

The phone sets the game to your level, plays it, and checks facts at four moments.

| When | Means | Good for |
|---|---|---|
| when the level has opened | the level is on screen, before any move | board size, fossils to find, hearts |
| when it is won | the win popup is up | the saved level (level + 1) |
| on Home after the win | back on Home | the chapter reward popup |
| after the reward is claimed | after Claim on the reward | boosters given, the next chapter |

| Check | Is | Example |
|---|---|---|
| board size | rows of the board (6 = 6×6) | opened · board size · Exactly 6 |
| fossils | fossils to find in the level | opened · fossils · Exactly 6 |
| fossils found | fossils already shown | opened · fossils found · Exactly 0 |
| hearts | hearts now | opened · hearts · Exactly 2 |
| hint / magnifier | boosters the player has | reward claimed · hint · More than at the start by 1 |
| chapter | the chapter number | reward claimed · chapter · Exactly 4 |
| level | the level Play starts | won · level · Exactly 13 |
| win popup / chapter reward / coming soon notice | popups | home after win · chapter reward · shows |

**Expected**: Exactly, One of, Between, Anything except as in 2.5; **More / Less than at the start by** compares with the
value on Home before the level opened (a reward gives +1); popups are **shows** or **does not show**.

## 5. Game rules

A game rule checks what the game **does** while you play: *when* something happens, *how* a value must change, and which
**readings** must agree with it. It is judged in **Check while I play** on the phone when its **Topic** is ticked (e.g. Boosters); there is
no Run it now.

| Box | Choose | Example |
|---|---|---|
| Feature | what changes (one or more: the rule applies to each) | Hint |
| When | what happens, as the phone notices it | a hint used |
| Then the value | goes down by · goes up by · becomes · stays the same · switches · goes up by the number shown on | goes down by 1 |
| Readings | on screen · in the save · stored on the phone · in the tracking event (only those the feature has) | on screen, in the save, in the event |
| Wait | seconds the screen may still move (empty = 1); 600 when the value shows later on another screen | 600 for the level on Home after a win |

**The readings, in plain words.** *On screen*: the number drawn on the button or label, or the icons counted (hearts).
*In the save*: the game's own data now. *Stored*: what the game wrote to the phone's storage; some values are written only
when you leave the app or the level ends, so ask for it only where the game should already have written. *In the event*:
the tracking value that carries the new number (bi_resource_event balance).

**Which Change?** A value that drops by one: *goes down by 1* (a booster used, a heart lost). A value set to a fixed
number: *becomes* (hearts at a level start: 2). A value that must not move: *stays the same* (fossils after a wrong
tap; everything after Back to Home and Play). A switch: *switches*. A reward: *goes up by the number shown on* the reward
popup's number.

Dino Doku's rules GR-01 to GR-15 are already in the sheet (some split in two: GR-04 and GR-04b…). Start from one of them,
or from the examples below the list.

## 6. Reading a failure

Every failure says **what**, **expected** and **seen**: *Level 20, home after win: chapter reward: expected the chapter
reward shows, but no chapter reward came*. Ask: is my expected value right (check the design), or did the game change?
If your value was wrong, change the case and run it again with **Run it now**. A **Skipped** case says why (e.g. no PC to
leave the app); it is not a bug. *This case can't be played* means the row asks for more than the level allows.

## 7. Checking your case is right

Make it fail once on purpose: change one expected value to a wrong one, **Run it now**, read the failure, put it back.
If it does not fail, the check is too loose (Any value, a pattern without `^ $`, a wide Between).

## 8. Examples you can start from

| Kind | Example | What it shows |
|---|---|---|
| Tracking | Start a level: the basics | game_start values with Exactly and Same as the game shows |
| Tracking | Use the hint booster | bi_resource_event: currency, source/sink, balance not negative |
| Tracking | Back to Home and play again | game_over with level_abandoned 1, then no new game_start |
| Tracking | Lose, restart, win | attempts 2 after a restart; the same ID as its game_start |
| Saved progress | Close the game mid-level | the PC closes and reopens the game; all as before |
| Saved progress | A long break outside the app | 60 s away |
| Level | Level 12 has a 6×6 board | opened facts |
| Level | Chapter 3 ends at level 23 | the reward popup and +1 boosters |
| Game rules | A hint used: one less, everywhere | screen, save and event |
| Game rules | A wrong tap costs a heart | hearts as icons, counted |
| Game rules | A won level moves the level on | judged on Home, wait 600 |
