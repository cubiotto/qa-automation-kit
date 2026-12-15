#if QA_AUTOMATION
using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace QA.Automation.UnitTests.DataDriven
{
    /// IAP catalog template (WP-U2): every iap_spec product row is one case. The game's catalog and IAPManager's own
    /// functions give the product, its store type, its payout and its Editor price; the row's priceRule is judged by
    /// the Validator's RuleEvaluator. Entry points, outcomes and ads are not catalog rows: the Code Scanner and the
    /// Validator (WP-V5) judge them.
    public sealed class IapCatalogTemplate
    {
        const string Spec = "iap_spec";
        static IUnitBindings B => ActiveUnitBindings.Current;
        static IapSpec Load() => UnitSpecs.Load<IapSpec>(Spec);

        public static IEnumerable<TestCaseData> Rows()
        {
            foreach (var p in Load().products)
                yield return UnitCases.Case("UNIT-IAP-001", Spec, "products/" + p.id, $"{p.id} {p.type} {p.payout}", B.KnownIssue("iap_spec:product:" + p.id), p.id);
        }

        /// Negative control (RULES R8.2): the first product with a planted store type must fail.
        public static IEnumerable<TestCaseData> Controls()
        {
            var p = Load().products.FirstOrDefault();
            if (p != null) yield return UnitCases.Control("UNIT-IAP-901", $"iap_spec {p.id} type {Other(p.type)}", p.id);
        }

        static string Other(string type) => string.Equals(type, "Consumable", StringComparison.OrdinalIgnoreCase) ? "NonConsumable" : "Consumable";

        [TestCaseSource(nameof(Rows))]
        public void ProductRow(string id) => Judge(Load().products.First(p => p.id == id));

        [TestCaseSource(nameof(Controls))]
        public void Control(string id) { var p = Load().products.First(x => x.id == id); p.type = Other(p.type); Judge(p); }

        static void Judge(IapProduct p)
        {
            var failures = new List<string>(); var notes = new List<string>();
            var src = UnitSpecs.Name(Spec, "products/" + p.id);
            var f = B.Product(p.id);
            if (!f.Found) { UnitCases.Judge($"{src}", new List<string> { $"product '{p.id}' expected in the catalog (source: {src}) but the game's catalog has no such id [{f.How}]" }, notes); return; }
            notes.Add($"{f.How}: '{f.Title}', store type {f.StoreType}, payout {string.Join("+", f.Payout)}, selling {f.Selling}, removes ads {f.RemovesAds}, Editor price '{f.Price}'");
            if (!string.IsNullOrEmpty(p.title) && f.Title != p.title) failures.Add($"title expected '{p.title}' (source: {src}) but the catalog says '{f.Title}'");
            if (!string.IsNullOrEmpty(p.type) && !string.Equals(f.StoreType, p.type, StringComparison.OrdinalIgnoreCase))
                failures.Add($"store type expected {p.type} (source: {src}) but IAPManager.GetProductType gives {f.StoreType}");
            if (!string.IsNullOrEmpty(p.payout) && !f.Payout.Contains(p.payout)) failures.Add($"payout expected {p.payout} (source: {src}) but the catalog pays {string.Join("+", f.Payout)}");
            if (!string.IsNullOrEmpty(p.priceRule))
            {
                var r = RuleEvaluator.Evaluate(p.priceRule, f.Price != null, f.Price, null);
                if (r.Verdict == RuleVerdict.Fail) failures.Add($"price expected {r.Expected} (source: {src}, priceRule) but IAPManager.GetLocalizedPrice gives {r.Actual} (the Editor's catalog price; the store's price is a device check)");
            }
            UnitCases.Judge($"{src}", failures, notes);
        }
    }
}
#endif
