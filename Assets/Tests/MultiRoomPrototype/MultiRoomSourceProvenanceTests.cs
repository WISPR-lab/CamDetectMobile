using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace CamDetect.MultiRoomPrototype.Tests
{
    public sealed class MultiRoomSourceProvenanceTests
    {
        private static Type Source => AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("MultiRoomSourceProvenance")).First(t => t != null);
        private static object Call(string name, params object[] args) => Source.GetMethod(name).Invoke(null, args);
        [TestCase("Assets/Scripts/Untracked.cs", false, true)]
        [TestCase("Assets/Scenes/MultiRoomStudy.unity", false, true)]
        [TestCase("Packages/manifest.json", false, true)]
        [TestCase("Assets/Secrets/key.json", false, false)]
        [TestCase("Assets/Plugins/Android/signing.keystore", false, false)]
        [TestCase("Assets/MultiRoomStudy.ValidationCopy.unity.meta", false, false)]
        [TestCase("Assets/MultiRoomStudy.BuildIdentity.json", false, false)]
        [TestCase("Assets/MultiRoomStudy.BuildIdentity.json.meta", false, false)]
        [TestCase("Assets/MultiRoomStudy.BuildIdentity.json.template", false, true)]
        [TestCase("Builds/study.sources.json", false, false)]
        [TestCase("Logs/build.log", false, false)]
        [TestCase("app/multiroom_v2/evidence.py", true, true)]
        [TestCase("data/multiroom_v2/store.sqlite3", true, false)]
        [TestCase("app/.env", true, false)]
        public void InputBoundaryExcludesRuntimeDataSecretsAndGeneratedOutputs(string path, bool server, bool included) =>
            Assert.AreEqual(included, Call("Included", path, server));

        [Test] public void DeterministicInputHashChangesWithContent()
        {
            var a = System.Text.Encoding.UTF8.GetBytes("observed-event-source");
            Assert.AreEqual(Call("Hash", a), Call("Hash", a));
            Assert.AreNotEqual(Call("Hash", a), Call("Hash", System.Text.Encoding.UTF8.GetBytes("changed-source")));
        }
        [Test] public void GitSnapshotIncludesUntrackedInputAndDetectsItsMutation()
        {
            string root = Path.Combine(Path.GetTempPath(), "camdetect-provenance-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path.Combine(root, "Assets", "Scripts"));
            void Git(string args)
            {
                var start = new System.Diagnostics.ProcessStartInfo("git", "-c safe.directory=\"" + root + "\" -c user.name=Fixture -c user.email=fixture@example.invalid " + args)
                { WorkingDirectory = root, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
                using (var p = System.Diagnostics.Process.Start(start))
                { p.StandardOutput.ReadToEnd(); string error = p.StandardError.ReadToEnd(); p.WaitForExit(); Assert.AreEqual(0, p.ExitCode, error); }
            }
            try
            {
                Git("init"); File.WriteAllText(Path.Combine(root, "Assets", "Scripts", "Tracked.cs"), "original");
                Git("add Assets"); Git("-c commit.gpgsign=false commit -m fixture");
                File.WriteAllText(Path.Combine(root, "Assets", "Scripts", "Untracked.cs"), "new");
                object before = Call("Capture", root, false), again = Call("Capture", root, false);
                var type = before.GetType();
                Assert.AreEqual(type.GetField("fingerprint").GetValue(before), type.GetField("fingerprint").GetValue(again));
                Assert.IsTrue((bool)type.GetField("dirty").GetValue(before));
                var paths = ((Array)type.GetField("inputs").GetValue(before)).Cast<object>().Select(i => (string)i.GetType().GetField("path").GetValue(i));
                CollectionAssert.Contains(paths, "Assets/Scripts/Untracked.cs");
                File.WriteAllText(Path.Combine(root, "Assets", "Scripts", "Untracked.cs"), "changed during build");
                Assert.AreNotEqual(type.GetField("fingerprint").GetValue(before), type.GetField("fingerprint").GetValue(Call("Capture", root, false)));
            }
            finally
            {
                Assert.IsTrue(Path.GetFullPath(root).StartsWith(Path.GetFullPath(Path.GetTempPath()), StringComparison.OrdinalIgnoreCase));
                foreach (string file in Directory.GetFiles(root, "*", SearchOption.AllDirectories)) File.SetAttributes(file, FileAttributes.Normal);
                Directory.Delete(root, true);
            }
        }
        [Test] public void AnyMobileOrServerFingerprintChangeRejectsBuildAttestation()
        {
            object expected = Fixture();
            Assert.DoesNotThrow(() => Call("RequireUnchanged", expected, Clone(expected)));
            foreach (string repository in new[] { "mobile", "compatible_server" })
            {
                var actual = JObject.FromObject(expected); actual[repository]["fingerprint"] = "tampered";
                Assert.Throws<TargetInvocationException>(() => Call("RequireUnchanged", expected, Manifest(actual)));
            }
        }
        private static object Manifest(JObject value) => value.ToObject(Source.GetNestedType("Manifest"));
        private static object Clone(object value) => Manifest(JObject.FromObject(value));
        private static object Repository(JArray inputs, string policy = "multiroom-authored-inputs-v2")
        {
            var value = new JObject { ["head"] = "full-fixture-head", ["branch"] = "fixture-branch", ["selection_policy"] = policy, ["inputs"] = inputs };
            object repository = value.ToObject(Source.GetNestedType("Repository"));
            repository.GetType().GetField("fingerprint").SetValue(repository, Call("ComputeFingerprint", repository));
            return repository;
        }
        private static JObject Input(string path, string content)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(content);
            return new JObject { ["path"] = path, ["sha256"] = (string)Call("Hash", bytes), ["byte_count"] = bytes.Length,
                ["status"] = "??", ["category"] = (string)Call("Category", path), ["safe_fields"] = JArray.FromObject(Call("SafeFields", path, bytes)) };
        }
        private static object Fixture(string path = "Assets/Scripts/ObservedTiming.cs", string content = "reviewed input") => Manifest(new JObject
        {
            ["schema_version"] = 2,
            ["mobile"] = JObject.FromObject(Repository(new JArray(Input(path, content)))),
            ["compatible_server"] = JObject.FromObject(Repository(new JArray()))
        });
        private static JObject Difference(object before, object after) => JObject.FromObject(Call("Compare", before, after, "F_before_cleanup", null));
        private static void WithDiagnosticDirectory(Action<string> action)
        {
            string root = Path.Combine(Path.GetTempPath(), "camdetect-provenance-diagnostics-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try { action(root); }
            finally
            {
                Assert.IsTrue(Path.GetFullPath(root).StartsWith(Path.GetFullPath(Path.GetTempPath()), StringComparison.OrdinalIgnoreCase));
                Directory.Delete(root, true);
            }
        }
        [TestCase("Assets/Scenes/MultiRoomStudy.unity")]
        [TestCase("Assets/Scripts/ObservedTiming.cs")]
        [TestCase("ProjectSettings/ProjectSettings.asset")]
        public void UndeclaredEditReportsExactInputBeforeRestoration(string path)
        {
            WithDiagnosticDirectory(dir =>
            {
                object expected = Fixture(path, "original"), actual = Fixture(path, "unexpected edit");
                Assert.Throws<TargetInvocationException>(() => Call("RequireUnchangedAt", expected, actual, dir, "F_before_cleanup", null));
                JObject diff = JObject.Parse(File.ReadAllText(Path.Combine(dir, "F_before_cleanup.diff.json")));
                Assert.IsFalse((bool)diff["matches"]);
                Assert.AreEqual(path, (string)diff["changes"][0]["path"]);
                Assert.AreEqual(8, (long)diff["changes"][0]["expected_byte_count"]);
                Assert.AreEqual(15, (long)diff["changes"][0]["actual_byte_count"]);
                Assert.IsNull((string)diff["changes"][0]["operation"], "Do not guess a writer.");
                Assert.IsTrue(File.Exists(Path.Combine(dir, "F_before_cleanup.expected.sources.json")));
                Assert.IsTrue(File.Exists(Path.Combine(dir, "F_before_cleanup.actual.sources.json")));
            });
        }
        [Test] public void TransientMutationCannotBeApprovedByLaterRestorationAndDiagnosticsSurvive()
        {
            WithDiagnosticDirectory(dir =>
            {
                object expected = Fixture(), actual = Fixture(content: "transient"), restored = Clone(expected);
                try { Assert.Throws<TargetInvocationException>(() => Call("RequireUnchangedAt", expected, actual, dir, "F_before_cleanup", "fixture write")); }
                finally { Call("WriteComparison", dir, "G_after_restoration", expected, restored, "fixture restore"); }
                JObject rejected = JObject.Parse(File.ReadAllText(Path.Combine(dir, "F_before_cleanup.diff.json")));
                JObject restoration = JObject.Parse(File.ReadAllText(Path.Combine(dir, "G_after_restoration.diff.json")));
                Assert.IsFalse((bool)rejected["matches"]); Assert.IsTrue((bool)restoration["matches"]);
                Assert.AreEqual("fixture write", (string)rejected["changes"][0]["operation"]);
            });
        }
        [Test] public void RepeatedFailureStageNeverOverwritesEarlierDiagnostics()
        {
            WithDiagnosticDirectory(dir =>
            {
                Call("WriteComparison", dir, "failure", Fixture(), Fixture(content: "changed"), null);
                Call("WriteComparison", dir, "failure", Fixture(), Fixture(), null);
                Assert.IsFalse((bool)JObject.Parse(File.ReadAllText(Path.Combine(dir, "failure.diff.json")))["matches"]);
                Assert.IsTrue((bool)JObject.Parse(File.ReadAllText(Path.Combine(dir, "failure-1.diff.json")))["matches"]);
            });
        }
        [Test] public void PreparedExpectedOverridesRecordEffectiveValuesAndPassOnlyAgainstThoseValues()
        {
            const string path = "ProjectSettings/ProjectSettings.asset";
            object source = Fixture(path, "  productName: Ordinary\n  bundleVersion: 0.1\n  AndroidBundleVersionCode: 1\n"),
                prepared = Fixture(path, "  productName: Analyzed\n  bundleVersion: build-id\n  AndroidBundleVersionCode: 20\n");
            JObject difference = Difference(source, prepared);
            Assert.IsFalse((bool)difference["matches"]);
            Assert.AreEqual("Analyzed", (string)difference["changes"][0]["fields"].Single(f => (string)f["name"] == "productName")["actual"]);
            Assert.DoesNotThrow(() => Call("RequireUnchanged", prepared, Clone(prepared)));
            Assert.Throws<TargetInvocationException>(() => Call("RequireUnchanged", prepared, Fixture(path, "  productName: Unplanned\n")));
        }
        [Test] public void CanonicalFingerprintIsIndependentOfEnumerationButMalformedSnapshotOrderIsRejected()
        {
            JObject a = Input("Assets/A.cs", "a"), z = Input("Assets/Z.cs", "z");
            object sorted = Repository(new JArray(a, z)), reversed = Repository(new JArray(z, a));
            Assert.AreEqual(Call("ComputeFingerprint", sorted), Call("ComputeFingerprint", reversed));
            object expected = Fixture(); JObject actual = JObject.FromObject(expected);
            actual["mobile"] = JObject.FromObject(reversed);
            StringAssert.Contains("actual.mobile:input_order", Difference(expected, Manifest(actual))["anomalies"].ToString());
        }
        [Test] public void NormalizedPathsAreCanonicalAndMalformedSerializedPathsAreReported()
        {
            Assert.AreEqual("Assets/Scripts/A.cs", Call("NormalizePath", "Assets\\Scripts//./A.cs"));
            Assert.Throws<TargetInvocationException>(() => Call("NormalizePath", "Assets/../outside"));
            object expected = Fixture(); JObject actual = JObject.FromObject(expected);
            actual["mobile"]["inputs"][0]["path"] = "Assets\\Scripts\\ObservedTiming.cs";
            StringAssert.Contains("path_normalization", Difference(expected, Manifest(actual))["anomalies"].ToString());
        }
        [Test] public void SelectionPoliciesCannotMasqueradeAsMatchingSnapshots()
        {
            object expected = Fixture(); JObject actual = JObject.FromObject(expected);
            actual["mobile"]["selection_policy"] = "different-input-rules";
            object alteredRepo = actual["mobile"].ToObject(Source.GetNestedType("Repository"));
            Assert.AreNotEqual((string)actual["mobile"]["fingerprint"], Call("ComputeFingerprint", alteredRepo));
            JObject difference = Difference(expected, Manifest(actual));
            Assert.IsFalse((bool)difference["matches"]);
            StringAssert.Contains("input_selection_policy_changed", difference["anomalies"].ToString());
        }
        [Test] public void IdenticalMapsWithDifferentAggregateHashesAreExplicitlyDetected()
        {
            object expected = Fixture(); JObject actual = JObject.FromObject(expected);
            actual["mobile"]["fingerprint"] = "incorrect aggregate";
            JObject difference = Difference(expected, Manifest(actual));
            Assert.IsTrue((bool)difference["identical_input_maps"]);
            Assert.IsTrue((bool)difference["aggregate_hash_changed"]);
            StringAssert.Contains("identical_input_maps_different_aggregate_hashes", difference["anomalies"].ToString());
            StringAssert.Contains("aggregate_hash_inconsistent", difference["anomalies"].ToString());
        }
        [Test] public void GeneratedIdentitySelfInclusionIsRejectedEvenWithRecomputedAggregate()
        {
            object identity = Fixture("Assets/MultiRoomStudy.BuildIdentity.json", "{\"source_fingerprint\":\"recursive\"}");
            JObject difference = Difference(identity, Clone(identity));
            Assert.IsFalse((bool)difference["matches"]);
            StringAssert.Contains("generated_identity_self_inclusion", difference["anomalies"].ToString());
        }
        [Test] public void AddedAndRemovedInputsKeepCategoriesAndByteCounts()
        {
            JObject diff = Difference(Fixture("Assets/Before.cs", "old"), Fixture("Assets/After.unity", "new scene"));
            Assert.AreEqual(2, diff["changes"].Count());
            JToken added = diff["changes"].Single(c => (string)c["kind"] == "added");
            Assert.AreEqual("scene", (string)added["category"]);
            Assert.AreEqual(-1, (long)added["expected_byte_count"]);
            Assert.AreEqual(9, (long)added["actual_byte_count"]);
        }
        [Test] public void SafeConfigurationFieldsNeverDumpSigningOrPersonalSettings()
        {
            const string content = "  productName: Analyzed\n  AndroidKeystorePass: DO_NOT_PRINT\n  companyName: PRIVATE_NAME\n  preloadedAssets:\n  - {fileID: 7, guid: fixture, type: 2}\n";
            string fields = JsonConvert.SerializeObject(Call("SafeFields", "ProjectSettings/ProjectSettings.asset", Encoding.UTF8.GetBytes(content)));
            StringAssert.Contains("Analyzed", fields); StringAssert.Contains("preloadedAssets", fields);
            StringAssert.DoesNotContain("DO_NOT_PRINT", fields); StringAssert.DoesNotContain("PRIVATE_NAME", fields);
            Assert.AreEqual("[]", JsonConvert.SerializeObject(Call("SafeFields", "Assets/Settings/Unknown.asset", Encoding.UTF8.GetBytes(content))));
        }
        [Test] public void TmpDynamicClearDiffNamesGlyphCharacterAndAtlasMutation()
        {
            const string path = "Assets/TextMesh Pro/Resources/Fonts & Materials/LiberationSans SDF - Fallback.asset";
            object populated = Fixture(path, "MonoBehaviour:\n  m_GlyphTable:\n  - m_Index: 64\n  m_CharacterTable:\n  - m_Unicode: 64\nTexture2D:\n  m_Width: 512\n  m_Height: 512\n"),
                cleared = Fixture(path, "MonoBehaviour:\n  m_GlyphTable: []\n  m_CharacterTable: []\nTexture2D:\n  m_Width: 0\n  m_Height: 0\n");
            JObject difference = Difference(populated, cleared);
            Assert.AreEqual("tmp_dynamic_font", (string)difference["changes"][0]["category"]);
            string[] names = difference["changes"][0]["fields"].Select(f => (string)f["name"]).ToArray();
            CollectionAssert.AreEquivalent(new[] { "m_GlyphTable", "m_CharacterTable", "Texture2D.m_Width", "Texture2D.m_Height" }, names);
            Assert.AreEqual("0", (string)difference["changes"][0]["fields"].Single(f => (string)f["name"] == "Texture2D.m_Width")["actual"]);
        }
    }
}
