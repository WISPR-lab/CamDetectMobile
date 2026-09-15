using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using CamDetect.MultiRoom.ProtocolV2;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEngine;

namespace CamDetect.MultiRoom.ProtocolV2.Tests
{
    public sealed class MultiRoomAnalysisDiagnosticsTests
    {
        private static readonly string[] Identity = { "network_metric", "network_units", "network_length_definition" };
        private static JObject Fixture() => JObject.Parse(File.ReadAllText(Path.Combine(Application.dataPath,
            "Tests/Fixtures/MultiRoomProtocolV2/completed_byte_analysis_response.json")));
        private static ProtocolResponse Parse(JObject response) => MultiRoomProtocolV2Responses.Parse(
            response.ToString(), "multiroom.session.results", (string)response["id"]);

        [Test] public void RetainedCompletedResponsePreservesInvalidStatisticsAndTbd()
        {
            var response = Fixture(); var body = Parse(response).Body;
            Assert.IsTrue(JToken.DeepEquals(response["body"], body));
            Assert.AreEqual("completed", (string)body["state"]);
            Assert.AreEqual("invalid_statistics", (string)body["spaces"][0]["data_quality"]);
            Assert.IsFalse((bool)body["spaces"][0]["resolved"]);
            Assert.AreEqual(1, (int)body["spaces"][0]["tbd_count"]);
            Assert.AreEqual(418123L, (long)body["diagnostics"]["eligible_data_bytes"]);
        }
        [TestCase(0L)] [TestCase(2147483648L)] [TestCase(9007199254740992L)] [TestCase(long.MaxValue)]
        public void CumulativeBytesUseANonnegative64BitInteger(long total)
        { var response = Fixture(); response["body"]["diagnostics"]["eligible_data_bytes"] = total; Assert.AreEqual(total, (long)Parse(response).Body["diagnostics"]["eligible_data_bytes"]); }

        [TestCase("-1")] [TestCase("1.5")] [TestCase("1.0")] [TestCase("\"418123\"")]
        [TestCase("true")] [TestCase("null")] [TestCase("[]")] [TestCase("{}")]
        [TestCase("9223372036854775808")]
        public void MalformedOrOutOfRangeByteTotalsAreRejected(string json)
        { var response = Fixture(); response["body"]["diagnostics"]["eligible_data_bytes"] = JToken.Parse(json); Assert.Catch(() => Parse(response)); }

        [TestCase("eligible_data_bytes")] [TestCase("network_metric")]
        [TestCase("network_units")] [TestCase("network_length_definition")]
        public void PartialDiagnosticGroupIsRejected(string missing)
        { var response = Fixture(); ((JObject)response["body"]["diagnostics"]).Remove(missing); Assert.Throws<ArgumentException>(() => Parse(response)); }

        [TestCase("network_metric", "\"wifi_data_frame_count_legacy\"")]
        [TestCase("network_units", "\"packets_per_bin\"")]
        [TestCase("network_length_definition", "\"payload_length\"")]
        [TestCase("network_metric", "null")] [TestCase("network_units", "false")]
        [TestCase("network_length_definition", "42")]
        public void IncompatibleOrMalformedDiagnosticIdentityIsRejected(string field, string json)
        { var response = Fixture(); response["body"]["diagnostics"][field] = JToken.Parse(json); Assert.Catch(() => Parse(response)); }

        [Test] public void DiagnosticIdentityCannotBeAttachedToAHistoricalCountResult()
        {
            var response = Fixture(); var body = (JObject)response["body"];
            foreach (var item in ((JArray)body["spaces"]).Cast<JObject>().Append(body))
                foreach (string field in Identity) item.Remove(field);
            Assert.Throws<ArgumentException>(() => Parse(response));
        }
        [Test] public void ResultIdentityStillMustMatchTheFrozenNegotiatedSession()
        {
            var body = Parse(Fixture()).Body;
            Assert.DoesNotThrow(() => MultiRoomProtocolV2Validation.RequireNetworkMetric(body, MultiRoomProtocolV2Validation.ByteVolumeMetric));
            Assert.Throws<ArgumentException>(() => MultiRoomProtocolV2Validation.RequireNetworkMetric(body, null));
        }
        [TestCase("body")] [TestCase("diagnostics")] [TestCase("space")]
        public void UnknownFieldsRemainRejected(string location)
        {
            var response = Fixture(); var body = (JObject)response["body"];
            var target = location == "body" ? body : location == "diagnostics" ? (JObject)body["diagnostics"] : (JObject)body["spaces"][0];
            target["unknown_future_field"] = 1; Assert.Throws<ArgumentException>(() => Parse(response));
        }
        [TestCase("queued")] [TestCase("running")] [TestCase("failed")]
        public void PendingAndFailedRepliesMayOmitTheByteDiagnosticGroup(string state)
        {
            var response = Fixture(); var body = (JObject)response["body"];
            body["state"] = state; body["spaces"] = new JArray();
            foreach (string field in Identity.Append("eligible_data_bytes")) ((JObject)body["diagnostics"]).Remove(field);
            Assert.IsTrue(Parse(response).Ok);
        }
        [TestCase("valid")] [TestCase("no_eligible_traffic")] [TestCase("insufficient_action_history")]
        [TestCase("missing_required_windows")] [TestCase("timing_invalid")]
        public void CompletedQualityOutcomesRetainTheirMeaning(string quality)
        {
            var response = Fixture(); var space = response["body"]["spaces"][0];
            space["data_quality"] = quality;
            if (quality == "valid") { space["resolved"] = true; space["tbd_count"] = 0; }
            if (quality == "timing_invalid")
                foreach (string field in Identity.Append("eligible_data_bytes")) ((JObject)response["body"]["diagnostics"]).Remove(field);
            Assert.AreEqual(quality, (string)Parse(response).Body["spaces"][0]["data_quality"]);
        }
        [TestCase(1)] [TestCase(2)]
        public void HistoricalCountResponsesRetainTheirOriginalShape(int version)
        {
            var response = Fixture(); var body = (JObject)response["body"];
            foreach (var item in ((JArray)body["spaces"]).Cast<JObject>().Append(body))
            { foreach (string field in Identity) item.Remove(field); item["analysis_version"] = version; }
            foreach (string field in Identity.Append("eligible_data_bytes")) ((JObject)body["diagnostics"]).Remove(field);
            body["spaces"][0]["data_quality"] = "valid";
            Assert.IsTrue(Parse(response).Ok);
            Assert.IsNull(Parse(response).Body["diagnostics"]["eligible_data_bytes"]);
        }

        [Test] public void CurrentServerCompletedEmitterContractPassesTheActualMobileParser()
        {
            string workspace = Path.GetFullPath(Path.Combine(Application.dataPath, "../.."));
            string python = Environment.GetEnvironmentVariable("CAMDETECT_CONTRACT_PYTHON") ?? "python";
            string script = Path.Combine(Application.dataPath, "../Tools/Generate-AnalysisResponseContract.py");
            var start = new ProcessStartInfo(python, "-B \"" + script + "\" \"" + Path.Combine(workspace, "detection-server") + "\"")
                { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            using var process = Process.Start(start);
            var output = process.StandardOutput.ReadToEndAsync(); var errors = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(45000)) { process.Kill(); Assert.Fail("Server contract generator timed out."); }
            Assert.AreEqual(0, process.ExitCode, errors.GetAwaiter().GetResult());
            var cases = JArray.Parse(output.GetAwaiter().GetResult()); Assert.AreEqual(9, cases.Count);
            foreach (var item in cases)
            {
                var response = (JObject)item["response"]; var body = Parse(response).Body;
                Assert.IsTrue(JToken.DeepEquals(response["body"], body), (string)item["case"]);
                if ((string)item["case"] == "byte_completed")
                {
                    Assert.AreEqual("completed", (string)body["state"]);
                    Assert.AreEqual("valid", (string)body["spaces"][0]["data_quality"]);
                    Assert.Greater((long)body["diagnostics"]["eligible_data_bytes"], int.MaxValue);
                }
                if ((string)item["case"] == "no_eligible_traffic") Assert.AreEqual("no_eligible_traffic", (string)body["spaces"][0]["data_quality"]);
                if ((string)item["case"] == "insufficient_actions") Assert.AreEqual("insufficient_action_history", (string)body["spaces"][0]["data_quality"]);
                if ((string)item["case"] == "early_timing_failure") Assert.IsNull(body["diagnostics"]["eligible_data_bytes"]);
                if ((string)item["case"] == "prioritized_details")
                {
                    var early = body["spaces"][0]; var later = body["spaces"][1];
                    Assert.AreEqual(128, (int)early["device_count"]);
                    Assert.IsTrue((bool)early["devices_truncated"]);
                    var devices = ((JArray)later["devices"]).Select(MultiRoomAnalysisDevice.Parse).ToArray();
                    Assert.IsTrue(devices.Any(d => d.Classification == MultiRoomDeviceClassification.Monitoring));
                    Assert.IsTrue(devices.Any(d => d.Classification == MultiRoomDeviceClassification.Tbd));
                    Assert.IsTrue(devices.Any(d => d.Classification == MultiRoomDeviceClassification.NotMonitoring && !d.HasValidEvidence));
                    Assert.AreEqual(1, (int)later["tbd_count"]); Assert.IsFalse((bool)later["resolved"]);
                    Assert.AreEqual("invalid_statistics", (string)later["data_quality"]);
                }
            }
        }
    }
}
