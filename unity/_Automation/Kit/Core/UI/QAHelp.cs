using UnityEngine;

namespace QA.Automation
{
    /// The built-in guide (WP-UX step 9, D-059): what the tool does, how to use each screen, and what the result
    /// words mean. Plain text only; the same guide is in Automation/Docs/USER_GUIDE.md for the PC.
    internal static class QAHelp
    {
        static readonly string[][] Sections =
        {
            new[] { "What this tool does",
                "It watches the game while you play and compares what happens with the expected results: tracking events, feature unlocks, game rules and in-app purchases. Anything different is shown in red, with what was expected." },
            new[] { "Check while I play",
                "1. What to watch: tap the topics you care about this time (Boosters, Tutorials, Playing a level, Feature unlocks, Saved progress…), or Everything. Each topic checks its tracking events and what the game does (your Game_rules). Only those are checked; the rest is listed in the report as Not watched this time. Your choice is kept for next time.\n2. Optional: start from a level, and keep, finish or reset the tutorials.\n3. Tap Start checking. There are no test cases here: just play; the report shows everything that was checked (test cases run as automatic tests on the PC).\n4. Play. The bar under the game's header says what to do next; a failure shows at the top for a few seconds. With Saved progress watched, a level you leave mid-way (Back to Home, or the phone's Home key) is compared when you come back to it. Each time something your rules name happens (a hint used, a wrong tap, a level won, a reward claimed…), the number on screen, the save, the copy stored on the phone and the tracking event must agree with your rule; a row says which one was wrong.\n5. Tap Stop twice to end and see the report. Your game progress is put back." },
            new[] { "The bar while you play",
                "Details opens the list of everything checked so far. Move bar puts it at the top or the bottom. Stop ends the check (tap twice); stopping during a tutorial is safe." },
            new[] { "Expected results",
                "What the game should do. Open a list, tap a row, change a value, then Save: the next check uses it at once. Your change stays on this phone until the PC syncs it (QA Tool → Sync expected results). Go back to the build's version drops your changes." },
            new[] { "Pick the events to test from the game code",
                "Expected results › Tracking events › Events › + Add an event from the game code lists every event the game code sends. Tap one to test it: it comes with its parameters and the values the code makes obvious, marked in yellow \"From the game code: check it\". Those were copied from the code, so a bug in them would pass: check each one, then change it or tap Looks right, and Save.\nTo stop testing an event, set Tested to No: nothing is deleted, and the Live Check stays quiet about it. Events you never picked are Not tested, not Extra." },
            new[] { "Reports",
                "Every check you ran, newest first. A report starts with the problems; tap a row to see everything that was checked. Share sends the summary as text; nothing leaves the phone unless you choose an app." },
            new[] { "Words used",
                $"<color={QAUi.Green}><b>Passed</b></color>: the game did what was expected.\n<color={QAUi.Red}><b>Failed</b></color>: the game did something else; the report says what.\n<b>Waiting</b>: that step hasn't happened yet.\n<b>Not checked this time</b>: you didn't play that part, so it couldn't be judged (not a bug).\n<color={QAUi.Yellow}><b>Extra</b></color>: the game sent something the expected results don't list.\n<b>Skipped</b>: it couldn't be checked here; the reason is shown.\n<b>Not tested</b>: an event of the game code you didn't pick; the tool stays quiet about it.\n<color={QAUi.Yellow}><b>Known bug</b></color>: already reported (for example F-026); it is listed but not counted as new." },
            // WP-TRUST T5 (D-072): the tester manual in short (the whole one: QA Tool › Help, Automation/Docs/TESTER_MANUAL.md)
            new[] { "Automatic tests",
                "Started from the QA Tool on the PC (Automatic tests card). The phone plays and checks by itself: Test build is safe, Feature unlocks, Tracking events, Saved progress, Every level. Ads are switched off for the run, and your progress is put back at the end. Leaving the app and closing the game are done for real: the PC presses the phone's Home key, or closes and reopens the game (T3); from here in Assisted mode, a person does it after a prompt (T2). A ✗ marked \"known bug F-026\" is a bug already proven, not a new failure. Ads and purchases are not automatic yet: they show as Skipped or Not checked in this run; check them here with Check while I play." },
            new[] { "Is a test right?",
                "1. Self-checks: every automatic run plants a mistake on purpose and must catch it; the report shows it only when it was not caught (then do not trust the report).\n2. The proof: tap an event to see each value the game sent next to what you expected, ✓ or ✗.\n3. Try it: change one expected value here (for example game_start › game_mode to hard), run Tracking events on the PC: it must fail. Then tap Use the build's version twice to put it back." },
            new[] { "Change what is checked",
                "Values: Expected results here, or the sheet on the PC (then Sync on the QA Tool). Which events: Events in the game code. New test cases: the QA Tool's Test cases page (or the sheet's Tracking_scenarios tab); the phone can start, win, use a booster, lose and restart by itself. How the tests run (levels to play, seconds to wait, tests switched off): Expected results › Test settings, or Test settings on the QA Tool; no new build. More cases without code (on the QA Tool's Test cases page, or the sheet's tabs Saved_progress_cases and Level_cases): a saved progress case plays part of a level, leaves it (Back to Home, leave the app, close the game) and checks what comes back; a level case checks a level's own facts (its board size, the chapter reward after it). Run: Saved progress and Run: Every level play them. Game rules (the sheet's Game_rules tab, or Test cases › Game rules on the QA Tool): when something happens, how a value changes and which readings must agree; they are judged while you play, in Check while I play, under the topic your rule names (its Topic column). The QA Tool's Help has the whole manual." },
            new[] { "On the PC",
                "The QA Tool on the PC finds the phone, copies new reports and tells you when the expected results need syncing. Builds and the code checks are one button each." },
            new[] { "Advanced",
                "Diagnostics for developers, and the automatic test sets (hidden from Home while they are paused)." },
        };

        public static GameObject Build(RectTransform body)
        {
            var tab = QAUi.Child(body, "HelpTab"); QAUi.Stretch(tab);
            var list = QAUi.Child(tab, "List"); QAUi.Stretch(list);
            var content = QAUi.Scroll(list, 16);
            foreach (var s in Sections)
                QAUi.Row(content, $"<b><size=40>{s[0]}</size></b>\n<color={QAUi.T2}>{s[1]}</color>", 33, QAUi.Surface).lineSpacing = 1.15f;
            return tab.gameObject;
        }
    }
}
