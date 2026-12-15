# QA Automation Kit

**Automatic testing for mobile games, made for QA testers.**

The kit checks a Unity game for you: it plays the game on an Android phone, watches what happens, and tells you in
plain words what passed and what did not. It does all of this **without changing the game itself**, so the
developers' work is never touched.

---

## What it does for you

| Instead of... | The kit... |
|---|---|
| Playing every level by hand after each new build | Plays the levels on the phone by itself and reports any level that breaks |
| Checking analytics events one by one in a log | Compares every event the game sends with your tracking sheet |
| Wondering whether a feature unlocks at the right level | Checks each unlock against the level you wrote in your sheet |
| Re-testing saved progress after every update | Closes and reopens the game and checks nothing was lost |
| Asking "did the test build touch the real game?" | Proves the normal game build is exactly the same as before |

Every report says, for each problem: **what was done, what was expected, what was seen, and whose fault it looks
like** (the game, the tool, or "by design"), with the evidence attached.

## How it works, in short

1. **You describe what the game should do** in simple spreadsheets: which events it sends, at which level each
   feature unlocks, what each level looks like. Templates are in `templates\sheet`.
2. **The kit reads the game's code before any build** and checks it against your sheets. Many mistakes are found here,
   in about three minutes, without a phone.
3. **It makes a special test build** of the game and installs it on your phone.
4. **On the phone, you open the tests from the game's cheat menu.** The kit plays, watches and writes a report. You can
   also play yourself while it checks every event and rule live.
5. **You read the report** in the QA Tool on your PC, or straight on the phone.

## What you need

- A Windows PC with the game's Unity version installed (with Android support)
- An Android phone or tablet (an Android emulator such as BlueStacks also works for trying it out)
- The game project on your PC, kept in git
- Microsoft Edge (the QA Tool opens in it)

## Getting started

1. Download this kit (the green **Code** button, then **Download ZIP**, or clone it with git) and put it in a folder
   such as `D:\QA-Kit`.
2. Double-click **`QA Tool.cmd`**. The QA Tool opens in a browser window.
3. On the **Projects** page, choose **Add a game** and pick your game's folder (the one that holds `Assets` and
   `ProjectSettings`).
4. The QA Tool checks that your PC has everything, then shows the buttons for each step: code checks, test build,
   install, run the tests, and the "game untouched" proof.

A new game needs a one-time setup that tells the kit how that game works (its screens, buttons and saved data).
`docs\SETUP_BY_HAND.md` walks you through it step by step, with what you should see after each step.

## Setting up a new game with Claude

The kit comes with a ready-made guide for Claude, the AI assistant, called **qa-onboard**. Open Claude Code in the
kit's folder and say *"onboard my game"* (with its folder). Claude then:

- looks at the game and tells you where it stands and what the kit can do with it;
- goes through the setup one stage at a time, and shows you proof at the end of each stage;
- writes down every mistake it fixes in `docs\LESSONS.md`, so each new game goes faster than the last.

To use the same guide in another copy of Claude (another PC, a colleague, or the Claude apps), take
`dist\qa-onboard.zip` and follow `dist\IMPORT.md`.

## Promises the kit keeps

- **It never edits the game's own files.** It only adds its own folders (`Assets\_Automation` and `Automation`) next
  to the game's.
- **Its code is never in a normal build.** Only the special test build contains it, and the "game untouched" proof
  checks this every time.
- **Expected results come from your sheets**, never from watching today's game. A test that copies what the game does
  today can never find the game's bugs.
- **Every check proves it can fail.** Each one is also run with a planted mistake that it must catch.
- **Honest results.** A test that needed a person's help is never reported as automatic.

## What is in this folder

| Folder or file | What it is |
|---|---|
| `QA Tool.cmd` | Double-click to open the QA Tool |
| `docs\` | Guides: the tester manual, how to set up a game, how to write test cases and sheets, how reports look |
| `templates\` | Starting files for a new game and the spreadsheet templates |
| `tools\` | The QA Tool and the scripts behind its buttons |
| `unity\` | The automation code that is added to each game (into `Assets\_Automation\Kit`) |
| `.claude\skills\qa-onboard\` | The setup guide for Claude |
| `dist\` | The same guide packed as one file, with import steps |

Where to read next:
- **Testers:** `docs\TESTER_MANUAL.md`, then `docs\USER_GUIDE.md`
- **Setting up a game:** `docs\SETUP_BY_HAND.md`
- **How it is built:** `docs\KIT_OVERVIEW.md` and `docs\RULES.md`

## Good to know

- It was built and proven on one game, **Dino Doku**: every check passes there on an Android emulator. The kit is
  written to work with other Unity games too, and a test on an empty Unity project proves it holds no Dino Doku code.
  Dino Doku's own setup is not published here, so the guides mention it only as an example.
- It is made for Unity 6 games on Android. iPhone and Mac are not supported yet.
- Games that use the studio's Athena GameOps toolkit for analytics and ads work out of the box. Other analytics tools
  need a small adapter (the Claude guide explains how).

Kit version: see `kit.json`.
