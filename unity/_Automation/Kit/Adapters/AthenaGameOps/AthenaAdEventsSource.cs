#if QA_AUTOMATION && QA_ATHENA_GAMEOPS   // kit 0.2.0: only in a game that has Athena GameOps (QABuildProfiles.SdkAdapters)
using AthenaApp = global::Athena.GameOps.AthenaApp;
using VideoAdType = global::Athena.GameOps.VideoAdType;
using UnityEngine;

namespace QA.Automation.Athena
{
    /// Subscribes to AthenaApp's public ad lifecycle events (hook rung 1) and feeds the AdProbe. Listener only:
    /// it never shows, blocks or changes an ad. The current level comes from the game adapter.
    public static class AthenaAdEventsSource
    {
        public static bool Installed { get; private set; }
        public static System.Func<int> LevelProvider = () => -1;

        public static bool TryInstall(IAdEventSink sink)
        {
            if (Installed) return true;
            var app = AthenaApp.Instance;
            if (app == null) return false;

            void Add(string kind, string format, string placement = null, string unit = null, string network = null) =>
                sink.Add(new AdEvent { T = Time.realtimeSinceStartup, Kind = kind, Format = format, Placement = placement, AdUnit = unit, Network = network, Level = SafeLevel() });

            app.evtInterstitialAdStartLoading += unit => Add("interstitial.load_start", "interstitial", unit: unit);
            app.evtInterstitialAdLoaded += (unit, net) => Add("interstitial.loaded", "interstitial", unit: unit, network: net);
            app.evtInterstitialAdFailedToLoad += (unit, type) => Add("interstitial.load_failed", Format(type), unit: unit);
            app.evtInterstitialAdShow += (placement, unit, net, type) => Add("interstitial.show", Format(type), placement, unit, net);
            app.evtInterstitialFailedToDisplay += (type, err) => Add("interstitial.display_failed:" + err, Format(type));
            app.evtInterstitialAdClicked += (placement, unit, net, type) => Add("interstitial.clicked", Format(type), placement, unit, net);
            app.evtInterstitialAdClosed += type => Add("interstitial.closed", Format(type));
            app.evtRewardedAdStartLoading += unit => Add("rewarded.load_start", "rewarded", unit: unit);
            app.evtRewardedAdLoaded += (unit, net) => Add("rewarded.loaded", "rewarded", unit: unit, network: net);
            app.evtRewardedAdFailedToLoad += unit => Add("rewarded.load_failed", "rewarded", unit: unit);
            app.evtRewardedAdShow += (placement, unit, net) => Add("rewarded.show", "rewarded", placement, unit, net);
            app.evtRewardedAdFailedToShow += (placement, unit, net) => Add("rewarded.show_failed", "rewarded", placement, unit, net);
            app.evtRewardedAdUserEarned += (placement, unit, net) => Add("rewarded.earned", "rewarded", placement, unit, net);
            app.evtRewardedAdClosed += () => Add("rewarded.closed", "rewarded");
            app.evtBannerAdRefresh += (unit, net) => Add("banner.refresh", "banner", unit: unit, network: net);
            app.evtBannerAdFailedToLoad += unit => Add("banner.load_failed", "banner", unit: unit);
            app.evtBannerAdClicked += (unit, net) => Add("banner.clicked", "banner", unit: unit, network: net);
            app.evtInterstitialPaid += (net, type) => Add("interstitial.paid", Format(type), network: net);
            app.evtRewardedAdPaid += () => Add("rewarded.paid", "rewarded");
            app.evtBannerPaid += () => Add("banner.paid", "banner");

            Installed = true;
            QALog.Info("ads", "subscribed to 20 AthenaApp ad events");
            return true;
        }

        static int SafeLevel() { try { return LevelProvider(); } catch { return -1; } }

        static string Format(VideoAdType type) =>
            type.ToString().StartsWith("Rewarded") ? "rewarded" : "interstitial:" + type;
    }
}
#endif
