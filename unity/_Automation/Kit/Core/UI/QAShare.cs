using System;
using UnityEngine;

namespace QA.Automation
{
    /// Spike S8: getting a report off the device without a PC.
    ///  - ShareText: Android's share sheet (ACTION_SEND, text/plain, through a chooser) with the Summary Card.
    ///    Plain JNI, no manifest change, works on every Android version. The person picks the target app; nothing
    ///    is sent until they do (RULES R11.3: human-initiated only, no automatic upload).
    ///  - Copy: the system clipboard.
    /// Sharing the report *files* needs a FileProvider declared in the app manifest (file:// URIs are refused
    /// since Android 7), which is a manifest change. Owner decision D-032: not needed; reports stay in local
    /// storage and are copied off by hand (Pull-Runs.ps1 or USB file transfer).
    public static class QAShare
    {
        const string Module = "share";
        public static string LastResult { get; private set; } = "";

        public static bool ShareText(string subject, string text)
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                using (var intentClass = new AndroidJavaClass("android.content.Intent"))
                using (var intent = new AndroidJavaObject("android.content.Intent"))
                {
                    intent.Call<AndroidJavaObject>("setAction", intentClass.GetStatic<string>("ACTION_SEND")).Dispose();
                    intent.Call<AndroidJavaObject>("setType", "text/plain").Dispose();
                    intent.Call<AndroidJavaObject>("putExtra", intentClass.GetStatic<string>("EXTRA_SUBJECT"), subject).Dispose();
                    intent.Call<AndroidJavaObject>("putExtra", intentClass.GetStatic<string>("EXTRA_TEXT"), text).Dispose();
                    using (var chooser = intentClass.CallStatic<AndroidJavaObject>("createChooser", intent, "Share QA report"))
                    {
                        var activity = UnityEngine.Android.AndroidApplication.currentActivity;
                        activity.Call("startActivity", chooser);
                    }
                }
                LastResult = $"share sheet opened ({text.Length} characters)";
                QALog.Info(Module, LastResult);
                return true;
            }
            catch (Exception e)
            {
                LastResult = "share failed: " + e.Message;
                QALog.Warn(Module, LastResult + ". Fallback: Copy, or Pull-Runs.ps1 on a PC");
                return false;
            }
#else
            LastResult = "share sheet is Android only: text copied to the clipboard instead";
            Copy(text);
            QALog.Info(Module, LastResult);
            return false;
#endif
        }

        public static void Copy(string text)
        {
            GUIUtility.systemCopyBuffer = text;
            LastResult = $"copied {text.Length} characters to the clipboard";
            QALog.Info(Module, LastResult);
        }
    }
}
