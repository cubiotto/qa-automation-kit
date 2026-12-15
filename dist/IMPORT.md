# Importing the qa-onboard skill into another Claude

`qa-onboard.zip` (and `qa-onboard.skill`, the same file) holds the skill that onboards a Unity Android game into the QA
Automation Kit: the stage ladder, the reference pages, two read-only helper scripts, and the stub files for the
bindings, the adapter and the game map. It is rebuilt by `.claude\skills\qa-onboard\scripts\Export-Skill.ps1`.

## Claude Code (terminal, desktop app, IDE)

The simplest way: clone or copy the whole QA-Kit folder. The skill is already in `QA-Kit\.claude\skills\qa-onboard`, so
any Claude Code session opened in the QA-Kit folder has it, and its helpers find the kit by themselves.

To have it in every session, wherever it starts, unpack the zip into your personal skills folder:

```powershell
Expand-Archive -Path ".\qa-onboard.zip" -DestinationPath "$env:USERPROFILE\.claude\skills" -Force
```

Or into one game's project, for everyone who opens that project: `<game folder>\.claude\skills`. Either way the result
is a `qa-onboard` folder with `SKILL.md` inside. Start a new session, then ask Claude to onboard a game, or type
`/qa-onboard`.

When the skill sits outside the QA-Kit folder, tell its helpers where the kit is, once per PC:

```powershell
[Environment]::SetEnvironmentVariable('QA_KIT_ROOT', 'D:\Automation Projects\QA-Kit', 'User')
```

## Claude apps (claude.ai, the desktop and mobile chat)

Upload `qa-onboard.zip` under Settings, Capabilities, Skills (your organization may need to allow custom skills first).
There, Claude can follow the ladder and the reference pages and explain each step, but it cannot run the helper
scripts or the kit's tools: those need the PC that has the kit, the game and the phone. Use Claude Code on that PC for
the real onboarding.

## What it needs on the PC

- Windows with PowerShell 5.1 and git; the QA-Kit folder (kit 0.2.0 or later); the game's pinned Unity 6 editor.
- An Android phone or BlueStacks through adb for the phone stages (S5, S6, S8).
- The helper scripts only read. Everything that builds, installs or runs tests is the kit's own tools, which the skill
  tells Claude to use.

## Updating

After changing the skill, run `Export-Skill.ps1` again and import the new zip the same way (it replaces the folder).
The script checks the skill first (one SKILL.md, the name, a description of 1024 characters or less) and refuses to
pack a skill that would be rejected.
