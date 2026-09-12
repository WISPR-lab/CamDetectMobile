using System;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace CamDetect.MultiRoomPrototype.Tests
{
    public sealed class MultiRoomAnalyzedPreloadRecipeTests
    {
        static Type Recipe => AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("MultiRoomAnalyzedPreloadRecipe")).First(t => t != null);
        static readonly string[] BaselineGuids = { "b02d09082cbc14569ae46c12d9836abc", "0f45334fa661448c886e4f99ba812a7e", "f40a6c94c8e1b494d93d434ae522a14f" };
        static readonly string[] CallbackGuids = { "0bd186a7e31f45e49850addac778fa17", "2ffb08a19e4e1f34e9f4109e14f7b5cc", "b1d4c517492046e1a4e4cc49b0b73b42",
            "2b7e3540272684e0b8e12fed2c4609de", "1d8cc38c3da2a4e4bb4555fa7b082511", "b5bc0213b4235ff4a8b1a42f1f6b9e0c", "c9f956787b1d945e7b36e0516201fc76", "0945859e5a1034c2cb6dce53cb4fb899" };
        static JObject Entry(string guid, long id = 4800000, bool removable = false) => new JObject
        { ["path"] = "Packages/fixture.shader", ["guid"] = guid, ["file_id"] = id, ["operation"] = "fixture", ["removable_by_callback"] = removable };
        static JArray Baseline() => new JArray(BaselineGuids.Select(guid => Entry(guid)));
        static object Entries(JArray rows) => rows.ToObject(Recipe.GetNestedType("Entry").MakeArrayType());
        static string Settings(JArray entries) => "PlayerSettings:\n  preloadedAssets:\n" + string.Concat(entries.Select(entry =>
            "  - {fileID: " + entry["file_id"] + ", guid: " + entry["guid"] + ", type: 3}\n")) + "  metroInputSource: 0\n";
        static void Validate(string text, JArray baseline, JArray allowed) => Recipe.GetMethod("ValidateReferences").Invoke(null, new[] { (object)text, Entries(baseline), Entries(allowed) });
        static void Reject(string text, JArray baseline, JArray allowed, string reason)
        {
            var exception = Assert.Throws<TargetInvocationException>(() => Validate(text, baseline, allowed));
            StringAssert.Contains(reason, exception.InnerException.Message);
        }

        [Test] public void OriginalEightCallbackAdditionsAreExplicitlyDeclared()
        {
            var baseline = Baseline(); var allowed = new JArray(baseline.Concat(CallbackGuids.Select(guid => Entry(guid))));
            Assert.DoesNotThrow(() => Validate(Settings(allowed), baseline, allowed));
            Assert.DoesNotThrow(() => Validate(Settings(baseline), baseline, allowed));
        }
        [Test] public void UnknownAssetGuidFailsClosed()
        {
            var baseline = Baseline(); var actual = new JArray(baseline.Concat(new[] { Entry(new string('f', 32)) }));
            Reject(Settings(actual), baseline, baseline, "undeclared");
        }
        [Test] public void KnownGuidWithUnexpectedSubassetFailsClosed()
        {
            var baseline = Baseline(); var actual = new JArray(baseline.Concat(new[] { Entry(BaselineGuids[0], 123) }));
            Reject(Settings(actual), baseline, baseline, "undeclared");
        }
        [Test] public void UserBaselineRemovalIsRejected()
        {
            var baseline = Baseline(); var actual = new JArray(baseline.Skip(1));
            Reject(Settings(actual), baseline, baseline, "removed or reordered");
        }
        [Test] public void UserBaselineReorderingIsRejected()
        {
            var baseline = Baseline(); var actual = new JArray(baseline.Reverse());
            Reject(Settings(actual), baseline, baseline, "removed or reordered");
        }
        [Test] public void DuplicateCallbackAdditionIsRejected()
        {
            var baseline = Baseline(); var allowed = new JArray(baseline.Concat(new[] { Entry(CallbackGuids[0]) }));
            var actual = new JArray(allowed.Concat(new[] { Entry(CallbackGuids[0]) }));
            Reject(Settings(actual), baseline, allowed, "duplicated");
        }
        [Test] public void OnlyDeclaredSettingsCallbacksMayRemoveTypedBaselineSettings()
        {
            var baseline = new JArray(Baseline().Concat(new[] { Entry(CallbackGuids[0], 1866249383463008231, true) }));
            Assert.DoesNotThrow(() => Validate(Settings(Baseline()), baseline, baseline));
            baseline.Last["removable_by_callback"] = false;
            Reject(Settings(Baseline()), baseline, baseline, "removed or reordered");
        }
        [Test] public void RealPackageDerivationResolvesObservedAndroidSubassetsAndShaders()
        {
            var allowed = JArray.FromObject(Recipe.GetMethod("GetAllowed").Invoke(null, null));
            foreach (string guid in CallbackGuids) Assert.IsTrue(allowed.Any(entry => (string)entry["guid"] == guid), guid);
            Assert.AreEqual(1866249383463008231, (long)allowed.Single(entry => (string)entry["guid"] == CallbackGuids[0])["file_id"]);
            Assert.AreEqual(-8721230693421502780, (long)allowed.Single(entry => (string)entry["guid"] == CallbackGuids[4])["file_id"]);
            Assert.IsTrue(allowed.All(entry => !string.IsNullOrEmpty((string)entry["operation"])));
        }
    }
}
