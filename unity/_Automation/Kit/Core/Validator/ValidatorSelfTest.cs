using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace QA.Automation
{
    /// The instrument self-test before a session (RULES R15.11, SIGNATURE_INDEX section 3.4): the spec is loaded, the
    /// adapter's instruments are up, a planted event is really captured, and the judge fails it. The session starts
    /// only when all of them pass. Takes everything as arguments, so SELF-VAL-005 can run it with fakes.
    public static class ValidatorSelfTest
    {
        public const float CaptureTimeoutSec = 3f;

        public static IEnumerator Run(TrackingPlanSpec plan, Func<string, Dictionary<string, object>, bool> plant,
                                      IEnumerable<(string name, Func<ProbeRecord> check)> instruments, EventProbe probe,
                                      IRuleContext ctx, Action<ValSelfTest> done)
        {
            var r = new ValSelfTest();
            bool Add(string name, bool ok, string detail)
            {
                r.Checks.Add(new ProbeRecord { name = name, selfTest = ok ? "PASS" : "FAIL", detail = detail });
                if (!ok && r.Reason == null) r.Reason = $"{name}: {detail}";
                return ok;
            }
            void Finish() { r.Ok = r.Reason == null; QALog.Info("val", r.ToString()); done(r); }

            // 1. the expected results
            if (!Add("spec", plan != null && plan.events.Count > 0, plan == null ? "no tracking_plan in this build or on this device" :
                    $"tracking_plan {SpecStore.Origin("tracking_plan")}: {plan.events.Count} events, {plan.scenarios.Count} scenarios")) { Finish(); yield break; }

            // 2. the adapter's hooks
            foreach (var (name, check) in instruments ?? Enumerable.Empty<(string, Func<ProbeRecord>)>())
            {
                ProbeRecord p;
                try { p = check(); } catch (Exception e) { p = new ProbeRecord { selfTest = "FAIL", detail = e.Message }; }
                if (!Add(name, p != null && p.selfTest == "PASS", p?.detail ?? "no answer")) { Finish(); yield break; }
            }

            // 3. capture: a planted event through the recorder's own code path must reach the probe
            var control = plan.events.FirstOrDefault(ev => ev.@params.Any(p => p.required));
            if (!Add("judge control", control != null, control == null ? "no event in the plan has a required param, so a planted event can't be judged FAIL (RULES R8.2)" : $"planted event: '{control.name}' with none of its required params"))
            { Finish(); yield break; }
            if (!Add("plant path", plant != null, plant == null ? "the game adapter gives no way to plant an event (QAValidator.PlantEvent)" : "adapter plant path present")) { Finish(); yield break; }

            var nonce = "selftest-" + Guid.NewGuid().ToString("N").Substring(0, 8);
            var mark = probe.Mark();
            bool sent;
            try { sent = plant(control.name, new Dictionary<string, object> { { QAValidator.PlantedParam, nonce } }); }
            catch (Exception e) { Add("capture", false, "planting failed: " + e.Message); Finish(); yield break; }
            if (!sent) { Add("capture", false, "the recorder isn't installed yet (the game is still booting?)"); Finish(); yield break; }
            var t0 = Time.realtimeSinceStartup;
            CapturedEvent got = null;
            while (got == null && Time.realtimeSinceStartup - t0 < CaptureTimeoutSec)
            {
                got = probe.Since(mark).FirstOrDefault(e => e.Agent == "firebase-path" && e.Params.TryGetValue(QAValidator.PlantedParam, out var v) && Equals(v, nonce));
                if (got == null) yield return null;
            }
            if (!Add("capture", got != null, got == null ? $"the planted '{control.name}' didn't reach the event probe within {CaptureTimeoutSec} s" :
                    $"planted '{control.name}' captured as #{got.Seq} via [{got.Agent}] in {QALog.Num((Time.realtimeSinceStartup - t0) * 1000, "0")} ms (not sent to Firebase)")) { Finish(); yield break; }

            // 4. the judge must fail it
            var v2 = EventValidator.Validate(got, plan, ctx);
            var failed = v2.Failed.Select(c => c.Param).ToList();
            Add("judge", v2.Verdict == "FAIL", v2.Verdict == "FAIL" ? $"planted '{control.name}' judged FAIL as it must be ({failed.Count} failed: {string.Join(", ", failed.Take(4))})" :
                $"planted '{control.name}' without its required params was judged {v2.Verdict}: the judge can't catch a missing param");
            Finish();
        }
    }
}
