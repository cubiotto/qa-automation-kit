using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;
using UnityEngine;

namespace QA.Automation
{
    /// Persists run progress so a run survives pause, kill and relaunch (RULES R1.5). File:
    /// persistentDataPath/QAAutomation/journal.json, written atomically after every test.
    public sealed class RunJournal
    {
        public static string Folder => Path.Combine(Application.persistentDataPath, "QAAutomation");
        public static string FilePath => Path.Combine(Folder, "journal.json");

        public sealed class Data
        {
            public string runId; public string runFolder; public string startedUtc; public int resumedCount;
            public string suite; public string[] testIds; public string mode; public string[] tiers; public string source;
            public bool pcHelper;                                     // the PC serves outside steps, also after a relaunch (D-074)
            public List<TestRecord> completed = new List<TestRecord>();
            public string currentTest; public string currentStartedUtc;
            public Dictionary<string, string> currentState = new Dictionary<string, string>();
        }

        public Data State { get; private set; }
        public bool HasPending => State != null;

        public static RunJournal LoadPending()
        {
            var j = new RunJournal();
            try
            {
                if (File.Exists(FilePath)) j.State = JsonConvert.DeserializeObject<Data>(File.ReadAllText(FilePath));
            }
            catch (Exception e) { QALog.Warn("journal", "unreadable journal ignored: " + e.Message); j.State = null; }
            return j;
        }

        public void BeginRun(RunRecord run, RunRequest request, string runFolder)
        {
            State = new Data
            {
                runId = run.runId, runFolder = runFolder, startedUtc = run.startedUtc, suite = request.Suite,
                testIds = request.TestIds, mode = ResultNames.Of(request.Mode), source = request.Source,
                tiers = Array.ConvertAll(request.Tiers ?? new Tier[0], t => t.ToString()), pcHelper = request.PcHelper,
            };
            Save();
        }

        /// resume = the same test continues after a relaunch: keep what it saved before the kill (found by
        /// SELF-JOURNAL-001 on the device: resetting here lost the marker).
        public void BeginTest(string id, bool resume = false)
        {
            var keep = resume && State.currentTest == id;
            State.currentTest = id;
            if (!keep)
            {
                State.currentStartedUtc = DateTime.UtcNow.ToString("o");
                State.currentState = new Dictionary<string, string>();
            }
            Save();
        }

        public void SetTestState(string key, string value) { State.currentState[key] = value; Save(); }
        public string GetTestState(string key) => State != null && State.currentState.TryGetValue(key, out var v) ? v : null;

        public void EndTest(TestRecord t)
        {
            State.completed.RemoveAll(x => x.id == t.id);
            State.completed.Add(t);
            State.currentTest = null;
            State.currentState = new Dictionary<string, string>();
            Save();
        }

        public void MarkResumed() { State.resumedCount++; Save(); }

        public void EndRun()
        {
            State = null;
            try { if (File.Exists(FilePath)) File.Delete(FilePath); } catch (Exception e) { QALog.Warn("journal", "could not delete journal: " + e.Message); }
        }

        void Save()
        {
            try
            {
                Directory.CreateDirectory(Folder);
                var tmp = FilePath + ".tmp";
                File.WriteAllText(tmp, JsonConvert.SerializeObject(State, Formatting.Indented));
                if (File.Exists(FilePath)) File.Delete(FilePath);
                File.Move(tmp, FilePath);
            }
            catch (Exception e) { QALog.Error("journal", "could not save journal: " + e.Message); }
        }
    }
}
