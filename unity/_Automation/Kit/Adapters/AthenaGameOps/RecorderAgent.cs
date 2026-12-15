#if QA_AUTOMATION && QA_ATHENA_GAMEOPS   // kit 0.2.0: only in a game that has Athena GameOps (QABuildProfiles.SdkAdapters)
using System;
using System.Collections.Generic;
using Athena.GameOps;
using UnityEngine;

namespace QA.Automation.Athena
{
    /// An extra analytics agent that records what the game sends (SIGNATURE_INDEX section 4.1). Two are registered:
    /// IsUAAgent = false sees what Firebase gets, IsUAAgent = true sees what Adjust (UA) gets. An event seen by both
    /// was sent with allAgents. Pure listener: it never changes, drops or delays an event, and never throws into
    /// the game (RULES R0.8 check 3).
    public sealed class RecorderAgent : IAnalyticsAgent
    {
        readonly IEventSink _sink;
        public RecorderAgent(bool isUa, IEventSink sink) { IsUAAgent = isUa; _sink = sink; }

        public bool IsUAAgent { get; }
        string AgentName => IsUAAgent ? "ua" : "firebase-path";

        public void LogEventWithParameters(string eventName, Dictionary<string, object> parameters) => Record(eventName, parameters);
        public void LogEvent(string eventName) => Record(eventName, null);
        public void LogSceneName(string sceneName, string sceneClass) =>
            Record("(scene)", new Dictionary<string, object> { { "screen_name", sceneName }, { "screen_class", sceneClass } });
        public void SetUserProperty(string name, string value) =>
            Record("(user_property)", new Dictionary<string, object> { { name, value } });
        public void LogRevenue(string eventName, double value, string currency, string transactionId, string productId, string googlePublickKey = "", string unityReceiptPayload = "") =>
            // the receipt payload and public key are never recorded (RULES R11)
            Record("(revenue) " + eventName, new Dictionary<string, object> { { "value", value }, { "currency", currency }, { "transaction_id", transactionId }, { "product_id", productId } });
        public void LogAdRevenue(double revenue, string networkName, string adUnitId, string adPlacement) =>
            Record("(ad_revenue)", new Dictionary<string, object> { { "revenue", revenue }, { "network", networkName }, { "ad_unit", adUnitId }, { "placement", adPlacement } });
        public void LogLoyalUser() => Record("(loyal_user)", null);
        public void LogShowBannerAd() => Record("(show_banner)", null);
        public void LogShowInterstitialAd() => Record("(show_interstitial)", null);
        public void LogBannerAdClicked(string adUnitId, string adNetwork) => Record("(banner_clicked)", new Dictionary<string, object> { { "ad_unit", adUnitId }, { "network", adNetwork } });
        public void LogInterstitialAdClicked(string adUnitId, string adNetwork) => Record("(interstitial_clicked)", new Dictionary<string, object> { { "ad_unit", adUnitId }, { "network", adNetwork } });
        public void LogCompleteRewardedAd(string adUnitId, string adNetwork) => Record("(rewarded_complete)", new Dictionary<string, object> { { "ad_unit", adUnitId }, { "network", adNetwork } });

        void Record(string name, Dictionary<string, object> parameters)
        {
            try
            {
                var e = new CapturedEvent { T = Time.realtimeSinceStartup, Agent = AgentName, Name = name };
                if (parameters != null)
                    foreach (var p in parameters) e.Params[p.Key] = QAProbes.ToFirebaseValue(p.Value);
                _sink.Add(e);
            }
            catch (Exception ex) { Debug.LogWarning("[QA][events] recorder error (event kept by the game): " + ex.Message); }
        }
    }
}
#endif
