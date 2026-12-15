using System;
using System.Collections;
using System.IO;
using UnityEngine;

namespace QA.Automation
{
    /// RULES R7.2: tests start from fixtures, and the device's own save comes back afterwards. The runner captures
    /// the game state (IStateSnapshot) before the first test that applies a fixture, and restores it when the run
    /// ends. The capture is kept in persistentDataPath/QAAutomation/state_snapshot.json, outside Runs/, so it is
    /// never pulled or shown; after a kill it waits there, and the next boot restores it unless the run resumes.
    public static class QAStateGuard
    {
        const string Module = "state";
        public static string FilePath => Path.Combine(RunJournal.Folder, "state_snapshot.json");
        public static bool HasSnapshot => File.Exists(FilePath);

        /// Captures once per run; a snapshot already on disk (resumed run) is kept as the one to restore.
        public static bool CaptureIfNeeded()
        {
            var state = QAGame.Adapter?.State;
            if (state == null) { QALog.Warn(Module, "no game state provider: fixtures will change the save and nothing restores it"); return false; }
            if (HasSnapshot) { QALog.Info(Module, "snapshot from before a relaunch kept: it will be restored at run end"); return true; }
            var data = state.Capture();
            Directory.CreateDirectory(RunJournal.Folder);
            var tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, data);
            if (File.Exists(FilePath)) File.Delete(FilePath);
            File.Move(tmp, FilePath);
            QALog.Info(Module, "captured the game state before fixtures: " + state.Describe(data));
            return true;
        }

        /// Restores and deletes the snapshot. The file is deleted only after a successful restore.
        public static IEnumerator RestoreIfAny(QAContext ctx, Action<string> result)
        {
            var state = QAGame.Adapter?.State;
            if (!HasSnapshot) { result?.Invoke(null); yield break; }
            if (state == null) { result?.Invoke("no game state provider"); yield break; }
            var data = File.ReadAllText(FilePath);
            var sched = new QAScheduler(QAScheduler.WithTimeout(state.Restore(ctx, data), 60f, "restore the game state"));
            while (sched.Tick()) yield return null;
            if (sched.Error != null)
            {
                QALog.Error(Module, "restoring the game state failed (snapshot kept for the next boot): " + sched.Error.Message);
                result?.Invoke(sched.Error.Message);
                yield break;
            }
            File.Delete(FilePath);
            QALog.Info(Module, "game state restored: " + state.Describe(data));
            result?.Invoke(null);
        }
    }
}
