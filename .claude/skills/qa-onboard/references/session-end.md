# The end of every session

Each session starts cold: the next one knows only the repos, the docs and the start message you write here. Do the
steps in order. Nothing is "done" until its check ran and its result file says so.

## 1. The full check set (once, at the end)

During the session, check lightly: look at PC pages, and run SELF after phone-code changes. At the end, run all three
on the final code, one at a time, never while a phone run is going:

| Check | Command (from the kit, `QA_PROJECT_ROOT` set) | Pass means |
|---|---|---|
| SELF | `.\tools\Invoke-EditorSelfTest.ps1` | `[QA][editor] NUnit: result=Passed` |
| Code checks | QA Tool: Run code checks (`.\tools\Invoke-UnitTests.ps1`) | `unit_report.md` says PASS, every control OK, spec sync and project profile PASS |
| R0.8 proof | QA Tool: Prove the game is untouched (`-Job prove`) | `contract_pc_<time>.json` result PASS |

The proof reads the newest QA-Baseline-Dev and QA-Automation APKs: build both from the final commit first if the
phone code changed. If a phone set ran this session, name its run folder and result in STATUS.

Then: `git status` in the game shows changes only under `Assets\_Automation`, `Automation` and `Builds\QA` (the last
is not committed).

## 2. STATUS and the plan

In the game's `Automation\Docs\`:
- `STATUS.md`: the current stage (S0 to S8), the last commit, the check results with their folders, what is built
  but not proven on a device, open questions for the tester, and the exact sections the next step needs.
- `EXECUTION_PLAN.md`: mark the stage done with its evidence, or say what is left. Record any change of order or scope.
- `SIGNATURE_INDEX.md`: every new class, contract implementation and file, with its status (planned, built, verified).
- Move finished blocks (long Verified and Deviations lists, done decisions) to `Automation\Docs\Archive\` word for word,
  leaving a summary line and a link. STATUS stays one page.

## 3. Lessons

For each mistake fixed this session, one lesson (SKILL.md section 6): the kit's `docs\LESSONS.md` when it could happen
on any game, the game's `Automation\Projects\<Id>\LESSONS.md` when it is this game's alone. Update an old lesson rather
than add a near-duplicate. Name the guard when you built one.

## 4. Save to the kit

The kit keeps each game's automation in `games\<Id>`, so the next PC can install it with Part B:

```powershell
. "<QA-Kit>\tools\ProjectLib.ps1"; Save-QAGameToKit "<game folder>"
```

If the session changed the kit itself (`unity\_Automation\Kit`, `tools`, `docs`), the game's copy under
`Assets\_Automation\Kit` must equal the kit's: copy the changed files over, and run the check set on the game again.
A change to what a game must provide also bumps `kit.json`'s version and gets a line in the kit's README.

## 5. Commit both repos

- Game: only the QA folders, on the QA branch. Never a game file, never `Builds\QA`.
- Kit: the changed kit files, `games\<Id>`, docs, and this skill if it changed (then rebuild the import package with
  `scripts\Export-Skill.ps1`).
- Commit messages say what changed and what proved it. Never push unless the tester asks.

## 6. The next session's start message

Write it after the commits, from STATUS alone, so the two agree. One copyable code block, in this format:

```
<stage or work package id> - <what>        branch: <QA branch>

Where we are: <stages done, with their evidence>. Last commit <hash> (not pushed).
Read Automation/Docs/STATUS.md, then only the sections it names. Then the memory index.

Goal: <the next stage, in one or two sentences>.
Done when: <the proof the tester will see: a report line, a screenshot, a file>.

Rules (still in force):
- The core game stays untouched: write only in Assets/_Automation, Automation and Builds/QA; ask where new files belong.
- Say what needs installing before it is needed.
- Unity <pinned version> only; never a Unity batch job during a phone run.
- The phone or BlueStacks through adb only for a done-when; never tap while a live ad has focus.
- No secrets in logs or reports, no uploads, no production traffic.
- Expected results come from the tester's sheets or the frozen commit, never from today's game.
- Plain words for testers; each failure as done, expected, seen, whose fault, evidence, next step.
- Before a commit: SELF, the code checks and the R0.8 proof. Commit without push.

Still open with the tester: <their pending decisions, or "none">.
After this: <the stage that follows>.
```

When the next step is the tester's decision, say so in the goal: lay out the options, stop, and let them choose.
