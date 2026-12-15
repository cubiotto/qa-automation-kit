using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace QA.Automation
{
    /// An end-of-frame screenshot for code that isn't a test (the Live Validator), with our overlays hidden for that
    /// frame so the evidence shows the game (RULES R9.4). Tests keep using QAContext.Screenshot. While the app is in
    /// the background nothing renders, so a capture requested then is taken when the app comes back.
    public static class QACapture
    {
        const string Module = "shot";
        static readonly Queue<(string path, Action<bool> done)> s_queue = new Queue<(string, Action<bool>)>();
        static Host s_host;

        public static int Pending => s_queue.Count;

        public static void Request(string path, Action<bool> done = null)
        {
            if (s_host == null)
            {
                var go = new GameObject("QA.Automation.Capture") { hideFlags = HideFlags.HideAndDontSave };
                UnityEngine.Object.DontDestroyOnLoad(go);
                s_host = go.AddComponent<Host>();
            }
            s_queue.Enqueue((path, done));
        }

        sealed class Host : MonoBehaviour
        {
            IEnumerator Start()
            {
                var eof = new WaitForEndOfFrame();
                while (true)
                {
                    yield return eof;
                    if (s_queue.Count == 0) continue;
                    QAOverlays.HiddenForCapture = true;                  // one rendered frame without the HUD and bars
                    yield return null;
                    yield return eof;
                    while (s_queue.Count > 0)
                    {
                        var (path, done) = s_queue.Dequeue();
                        var ok = false;
                        try
                        {
                            if (Application.isBatchMode) QALog.Info(Module, "batchmode: no rendering, screenshot skipped: " + Path.GetFileName(path));
                            else
                            {
                                var tex = ScreenCapture.CaptureScreenshotAsTexture();
                                Directory.CreateDirectory(Path.GetDirectoryName(path));
                                File.WriteAllBytes(path, tex.EncodeToPNG());
                                Destroy(tex);
                                ok = true;
                                QALog.Info(Module, "saved " + Path.GetFileName(path));
                            }
                        }
                        catch (Exception e) { QALog.Warn(Module, "screenshot failed: " + e.Message); }
                        try { done?.Invoke(ok); } catch (Exception e) { QALog.Warn(Module, "screenshot callback: " + e.Message); }
                    }
                    QAOverlays.HiddenForCapture = false;
                }
            }
        }
    }
}
