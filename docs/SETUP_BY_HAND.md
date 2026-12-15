# Set up the QA Automation Kit by hand

This guide installs the kit into a Unity game yourself, step by step, without Claude. Each step says what to do, what
you should see when it worked, and the same step without the QA Tool (PowerShell) in case you want to do it fully by hand.

Two cases:
- **Part B: a game the kit already knows** (it has a folder in `QA-Kit\games\`, for example `DinoDoku`). A second PC, a
  new tester, a fresh clone. About 30 minutes, mostly Unity and the phone working.
- **Part C: a brand-new game.** Same start, then the game's own parts must be written (game map, adapter, expected
  results). Step C3 needs C# code: a developer, or Claude with the `qa-onboard` skill.

The kit writes only `Assets\_Automation\`, `Automation\` and `Builds\QA\` in a game. If you ever see any other game file
changed, stop and look (Part D).

---

## Part A. This PC (once)

1. **Install what the PC needs.** Unity (the game's version, with Android Build Support), Android SDK Platform-Tools (adb),
   Microsoft Edge, Git for Windows.
   *Check:* QA Tool, **Switch game**, card **This PC**: every row has a ✓.
2. **Get the kit.** Clone or copy the QA-Kit repo, for example to `D:\Automation Projects\QA-Kit`.
3. **Open the QA Tool.** Double-click `QA-Kit\QA Tool.cmd`. An Edge window opens; with no game yet it shows **Projects**.
4. **The phone.** Start BlueStacks (or plug in a phone with USB debugging on).
   *Check:* `adb devices` lists it (BlueStacks is `127.0.0.1:5555`; run `adb connect 127.0.0.1:5555` once if it is not).

**Scripts instead of the QA Tool:** every script runs from the kit folder in PowerShell. First, in that window:

```powershell
Set-ExecutionPolicy -Scope Process -ExecutionPolicy Bypass
cd 'D:\Automation Projects\QA-Kit'
$env:QA_PROJECT_ROOT = 'D:\Games\MyGame'    # the game folder you work on in this window
```

---

## Part B. A game the kit already knows

### B1. Check the game folder
QA Tool: **Switch game** › **Add a game** › paste the game folder › **Check the folder**.
*Check:* the folder exists, has `Assets`, is a Unity project, builds for Android (✓). The blue note says
**The kit already has this game's automation (DinoDoku)** and the button reads **Add with the kit's copy**.
If the note is missing, the kit has no game with this Android package: go to Part C.

### B2. Add the game
QA Tool: **Add with the kit's copy**. The window reloads on the game in a few seconds.
*What it wrote:* `Assets\_Automation\Kit` (the kit's code), `Assets\_Automation\<Game>` and `Automation\` (the game's
own automation from `QA-Kit\games\<Game>`), and, in a developers' repo, lines in `.git\info\exclude` so git never shows
them.
*Check:* in the game folder, `git status` shows nothing new.

**Fully by hand (same result):**

```powershell
$kit = 'D:\Automation Projects\QA-Kit'; $game = 'D:\Games\MyGame'; $id = 'DinoDoku'
robocopy "$kit\unity\_Automation\Kit" "$game\Assets\_Automation\Kit" /MIR
Copy-Item "$kit\unity\_Automation\Kit.meta" "$game\Assets\_Automation\"
robocopy "$kit\games\$id\Assets\_Automation\$id" "$game\Assets\_Automation\$id" /MIR
Copy-Item "$kit\games\$id\Assets\_Automation\$id.meta" "$game\Assets\_Automation\"
robocopy "$kit\games\$id\Automation" "$game\Automation" /E
Add-Content "$game\.git\info\exclude" '/Assets/_Automation/','/Assets/_Automation.meta','/Automation/','/Builds/QA/','/*.sln','/*.slnx','/*.csproj'
```

Then add the game to this PC's list: QA Tool **Add to the list** (the folder now has QA files), or set
`$env:QA_PROJECT_ROOT` in your PowerShell window as in Part A.

### B3. This PC's settings for the game
QA Tool: **Project settings** › **This PC**: Unity editor path, adb path, the phone's serial (`127.0.0.1:5555` for
BlueStacks) › **Save this PC's settings**. They are kept in `Automation\Projects\<Game>\local.json` (this PC only).
*Check:* the green box **The settings match the project** (all checks passed).

### B4. Code checks (Unity closed)
QA Tool: home › **Code checks** › **Run code checks**. About 3 minutes (longer the first time: Unity imports the project).
*Check:* **Passed**, no new problems; the known bugs (for Dino Doku F-026, F-001) are listed as not new.
*Script:* `.\tools\Invoke-UnitTests.ps1`

### B5. Test build and install (Unity closed)
QA Tool: **Test build** › **Make a test build and install it**. About 7 minutes.
*Check:* the build is installed on the phone and the game starts; the files Unity rewrote are put back
(`[QA][restore] clean`).
*Script:*

```powershell
.\tools\Build-QA.ps1 -Profile QA-Automation
.\tools\Install-Build.ps1 -Apk (Get-ChildItem "$env:QA_PROJECT_ROOT\Builds\QA\*_QA-Automation_*.apk" | Sort-Object Name | Select-Object -Last 1).FullName -Serial 127.0.0.1:5555 -Launch
```

### B6. Run all on the phone
QA Tool: **Automatic tests** › **Run all**. About 8–15 minutes. Do not touch the phone; never tap an ad.
*Check:* **Run all: every set passed**; open each set's report. Known bugs show as **Known bug**, not as problems.

### B7. Prove the game is untouched
QA Tool: **Advanced** › **Prove it**. *Script:* `.\tools\Invoke-NonInvasiveCheck.ps1`
*Check:* **Game untouched: yes**: no game file changed since the frozen commit, and a normal build has no QA code.

---

## Part C. A brand-new game

### C1. Add the game
QA Tool: **Add a game** › paste the folder › **Check the folder** › type the name to show › **Add and set up**.
*What it wrote:* `Automation\Projects\<Game>\project.json` (from the kit's template, with the Unity version, Android
package and the game's current commit filled in), empty `Assets\_Automation\<Game>\` folders (Adapter, BuildProfiles,
Configs\Specs), `Automation\Docs` (knowledge base and decisions, empty), the kit's code, the git exclude lines.

### C2. Finish the project profile
Open `Automation\Projects\<Game>\project.json` and check:
- `gameCode.frozenAt`: the game commit your expected results describe (the proof of Part B7 compares with it).
- `gameCode.toolingFiles`: game files this game's own build scripts rewrite on every build (start empty; add a path when
  a build reports it as UNEXPECTED and a developer confirms it is build noise).
- `expected.phoneSpecs`, `names`, `durations`: keep the template's values to start.

### C3. The game's own parts (needs C#)
These describe the game to the kit. Use `QA-Kit\games\DinoDoku` as the worked example, and the files in
`.claude\skills\qa-onboard\assets` as the starting point (each has a TODO per fact to fill).
1. **Facts (read only):** `.claude\skills\qa-onboard\scripts\Get-GameFacts.ps1 -Game "<game folder>"`. It lists Unity,
   git, the packages and SDKs, the UI base class, the Cheat Panel, the save and the tracking calls, and what the kit
   supports out of the box (READY, WORK, GAP).
2. **Bindings:** copy the two files from `assets\bindings` into `Assets\_Automation\<Game>\UnitTests\Editor\` (the
   path is in each file's header), replace `__GAME__` with the game's id, and fill the game's code folders and tracking
   calls. Then run the code checks (B4): they make the build profiles from the installed kit, and the scan runs.
3. **Game map:** copy `assets\game_map.template.json` to `Automation\Projects\<Game>\game_map.json`, run the code
   checks once more, then complete the map from their draft (`scan\game_map_draft.json`). The code checks generate the
   adapter's map code from it when every entry is found.
4. **Adapter:** copy the files from `assets\adapter` into `Assets\_Automation\<Game>\Adapter\` and fill each TODO: the
   bootstrap, screens, buttons, starting states, the save snapshot and the Cheat Panel entry. It only reads the game;
   it never edits a game file.

`.claude\skills\qa-onboard\scripts\Get-OnboardState.ps1 -Game "<game folder>"` shows which of these steps are done.
With Claude: open Claude Code in the kit folder and say **onboard <game>**; it follows these steps one at a time.

### C4. Expected results
1. Copy the kit's `templates\sheet\*.csv` into `Automation\Docs\SpecSources\<Game>\` and fill the tabs (tracking events,
   feature unlocks, levels, game rules, test settings), or point to your Google Sheet.
2. Import them: QA Tool **Expected results** › **Sync expected results**, or `.\tools\Sync-Specs.ps1`.
   *Check:* **All copies match**.

### C5. Then as Part B
Code checks (B4), test build (B5), Run all (B6), proof (B7). Fix what they find, one problem at a time, and write each
fix into `QA-Kit\docs\LESSONS.md`.

### C6. Save the game into the kit
QA Tool: **Switch game** › card **<Game>'s automation in the kit** › **Save to the kit**. Then commit the QA-Kit repo
(`git add -A; git commit`) and push when ready, so other testers get it with Part B.

---

## Part D. Check nothing else changed
In the game folder:

```powershell
git status
```

Nothing should be listed (a developers' repo), or only `Assets\_Automation` and `Automation` (a QA-owned repo that
tracks them). Any other file: run `.\tools\Restore-ToolingFiles.ps1 -WhatIf` to see if it is known build noise; if it is
listed as UNEXPECTED, stop and ask before building again.

## Part E. Remove a game from this PC
QA Tool has no remove button yet: edit `QA-Kit\projects.local.json` and delete the game's entry (and set `current` to
another game), then delete the game's folder if it was only a copy. A Unity project folder has very long paths; if
`Remove-Item` fails, empty it first:

```powershell
New-Item -ItemType Directory -Force "$env:TEMP\empty" | Out-Null
robocopy "$env:TEMP\empty" 'D:\Games\OldCopy' /MIR
Remove-Item 'D:\Games\OldCopy' -Recurse -Force
```

---

## When something goes wrong

| You see | Why | Do |
|---|---|---|
| Build says "game-owned files are already modified" | a game file really changed, or an editor file Unity made | `git status` in the game; `Restore-ToolingFiles.ps1`; editor files (`.sln`, `.slnx`, `.csproj`, `.vsconfig`) are ignored by the kit |
| Build says the game map changed after its generated code | `game_map.json` was edited | run the code checks first (B4) |
| "Pinned Unity editor not found" | this PC's Unity path is wrong | Project settings › This PC › Unity editor |
| "The project is open in another Unity instance" | Unity is open on the game | close Unity, run again |
| No phone found | adb cannot see it | start BlueStacks, `adb connect 127.0.0.1:5555` |
| A test stops on an ad | real ads are on in a test build | never tap the ad; let it close or press Back; the automatic runs switch ads off themselves |
| Run all: a problem card | the game or the expected results differ | read the card: Verdict and Next step say what to do |
