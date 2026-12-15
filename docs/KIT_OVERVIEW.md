# QA Automation Kit

The kit holds everything that is the same for every game:

| Folder | What it is |
|---|---|
| `QA Tool.cmd` | Double-click to open the QA Tool (opens in Edge). |
| `tools\` | The QA Tool and the PowerShell scripts behind its buttons (build, install, code checks, specs, reports). |
| `unity\_Automation\Kit\` | The generic automation code. It is copied into each game as `Assets\_Automation\Kit`. |
| `templates\project\` | Starting files for a new game (project profile). |
| `templates\sheet\` | Sheet templates for expected results (events, levels, game rules). |
| `docs\` | Tester manual, user guide, test case guide, spec authoring, report formats, rules. |
| `games\<Game>\` | Each game's own automation, in the same layout as in the game: `Assets\_Automation\<Game>\` (adapter, expected results, build profiles) and `Automation\` (project profile, game map, sheets, notes). About 1 MB a game. |

A game folder holds a working copy of its automation; the Projects page **saves it to the kit** or **gets the kit's
copy**. Reports and builds stay on each PC and never go into the kit. In a developers' repo the QA folders are listed in
`.git\info\exclude` (this PC only), so they never show in the developers' git.

## It never touches the game's own code

- The kit only writes inside `Assets\_Automation\` and `Automation\` of a game.
- All automation code compiles only with the `QA_AUTOMATION` define, set by the QA build profiles. The game's own
  builds do not contain it.
- After every QA build the tools put back any file Unity changed outside those folders, and list it.
- A non-invasive check (R0.8) proves a normal build of the game is the same with and without the kit.

## Start

1. Clone this repo anywhere (for example `D:\Automation Projects\QA-Kit`).
2. Double-click `QA Tool.cmd`.
3. Pick the game project (the folder that holds `Assets\` and `ProjectSettings\`).

The **Projects** page (**Switch game** on the home page) adds a game (a game already in `games\` gets its stored
automation), switches between games, updates a game's automation to the kit's version, saves a game's own automation
to the kit or gets the kit's copy (the replaced copy is kept in `.state\backups`), and checks that this PC has Unity,
adb, Edge and git. The project you pick is remembered in `projects.local.json` (this PC only, not committed).
To run a script by hand instead, set `QA_PROJECT_ROOT` to the game folder first.

## Setting up a game by hand

`docs\SETUP_BY_HAND.md` walks through it step by step, with what you should see after each step and the same step as a
PowerShell command: a game the kit already knows (about 30 minutes), or a brand-new game.

## Onboarding a new game with Claude

Open Claude Code in this kit folder and say "onboard <game>". The `qa-onboard` skill
(`.claude\skills\qa-onboard\SKILL.md`) first works out where the game stands (two read-only helper scripts: the game's
facts and how the kit fits, and which stage is done), then walks through the stages one at a time, each with a clear
done-when and stub files to start from. It also handles a game the kit already knows, a new version of a game, and a
check that failed.
Mistakes we fix are written to `docs\LESSONS.md`, which the skill reads first, so every game goes faster than the last.

To give the skill to another Claude (another PC, a colleague, the Claude apps): `dist\qa-onboard.zip` and
`dist\IMPORT.md`. After changing the skill, rebuild the zip with `.claude\skills\qa-onboard\scripts\Export-Skill.ps1`.

## Changing the kit

After a change to the kit's Unity code, prove it twice: the full check set on Dino Doku (code checks, SELF, a test build
and Run all, the R0.8 proof), and `tools\Test-KitOnBlankProject.ps1 -From "<a game that runs the kit>"`. The second one
makes a new Unity project with only the kit, a three-class sample game (`tools\blankproof`) and the skill's stubs, and
runs the kit's checks on it: it catches a kit that names one game's code or assumes a game has every feature
(lessons L-012, L-017). Close Unity first, and never run it during a phone run.

Kit version: see `kit.json`. The copy inside a game is stamped in `Assets\_Automation\Kit\kit.version.txt`.
