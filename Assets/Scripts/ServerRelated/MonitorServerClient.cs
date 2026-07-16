using System;
using System.Collections;
using System.Text;
using UnityEngine;
using UnityEngine.Networking;
using System.Collections.Generic;

[Serializable]
public class SessionCreateRequest
{
    public int schema_version = 1;
    public string client_session_id = null;
    public string notes = null;
}

[Serializable]
public class SessionCreateResponse
{
    public string session_id;
    public int schema_version;
}

[Serializable]
public class AnalyzeResponse
{
    public string session_id;
    public string status;
    public string message;
}

[Serializable]
public class SnifferStartRequestDTO
{
    public string @interface;
}

[Serializable]
public class SnifferStatusResponseDTO
{
    public string status;
    public string message;
    public string @interface;
    public string capture_path;
    public int pid;
    public string started_at;
    public string stopped_at;
}

[Serializable]
public class ResultsResponseDTO
{
    public string session_id;
    public string status;
    public ResultsBodyDTO results;
    public bool compact;
    public int device_count;
    public int monitoring_count;
    public int tbd_count;
    public string[] monitoring_macs;
    public string[] tbd_macs;
    public CompactResultDeviceDTO[] devices;
}

[Serializable]
public class ResultsBodyDTO
{
    public DeviceDTO[] devices;
}

[Serializable]
public class DeviceDTO
{
    public string device_id;

    public AlgorithmsDTO algorithms;
}

[Serializable]
public class CompactResultDeviceDTO
{
    public string mac;
    public string device_id;
    public bool monitoring;
    public string status;
    public string fused_monitoring;
    public string clfspike_monitoring;
    public float score;
    public string final_reason;
}

[Serializable]
public class AlgorithmsDTO
{
    public AlgoOutDTO ClfSpike;
}

[Serializable]
public class AlgoOutDTO
{
    public string monitoring;
}

public class MonitorServerClient : MonoBehaviour
{
    [Header("Server")]
    public string baseUrl = "http://192.168.0.245:8000";

    [Header("Timeout")]
    public int timeoutSeconds = 300;

    public IEnumerator Health(Action<bool, string> cb)
    {
        using var req = UnityWebRequest.Get($"{baseUrl}/health");
        req.timeout = timeoutSeconds;
        yield return req.SendWebRequest();

        if (req.result != UnityWebRequest.Result.Success)
            cb(false, ReadErrorBody(req));
        else
            cb(true, req.downloadHandler.text);
    }

    public IEnumerator CreateSession(Action<bool, string> cb)
    {
        var body = new SessionCreateRequest { schema_version = 1 };
        string json = JsonUtility.ToJson(body);

        using var req = new UnityWebRequest($"{baseUrl}/v1/sessions", "POST");
        req.timeout = timeoutSeconds;
        req.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(json));
        req.downloadHandler = new DownloadHandlerBuffer();
        req.SetRequestHeader("Content-Type", "application/json");

        yield return req.SendWebRequest();
        if (req.result != UnityWebRequest.Result.Success)
        {
            cb(false, ReadErrorBody(req));
            yield break;
        }

        var resp = JsonUtility.FromJson<SessionCreateResponse>(req.downloadHandler.text);
        cb(true, resp.session_id);
    }

    public IEnumerator StartSniffer(Action<bool, string> cb, string interfaceName = null)
    {
        yield return StartSniffing(cb, interfaceName);
    }

    public IEnumerator StartSniffing(Action<bool, string> cb, string interfaceName = null)
    {
        var body = new SnifferStartRequestDTO { @interface = interfaceName };
        string json = JsonUtility.ToJson(body);

        using var req = new UnityWebRequest($"{baseUrl}/v1/sniffer/start", "POST");
        req.timeout = timeoutSeconds;
        req.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(json));
        req.downloadHandler = new DownloadHandlerBuffer();
        req.SetRequestHeader("Content-Type", "application/json");

        yield return req.SendWebRequest();
        if (req.result != UnityWebRequest.Result.Success)
            cb(false, ReadErrorBody(req));
        else
            cb(true, req.downloadHandler.text);
    }

    public IEnumerator StopSniffer(Action<bool, string> cb)
    {
        yield return StopSniffing(cb);
    }

    public IEnumerator StopSniffing(Action<bool, string> cb)
    {
        using var req = new UnityWebRequest($"{baseUrl}/v1/sniffer/stop", "POST");
        req.timeout = timeoutSeconds;
        req.uploadHandler = new UploadHandlerRaw(Array.Empty<byte>());
        req.downloadHandler = new DownloadHandlerBuffer();

        yield return req.SendWebRequest();
        if (req.result != UnityWebRequest.Result.Success)
            cb(false, ReadErrorBody(req));
        else
            cb(true, req.downloadHandler.text);
    }

    public IEnumerator UploadActionSignal(
        string sessionId,
        string metadataJson,
        byte[] actionBin,
        Action<bool, string> cb)
    {
        var form = new WWWForm();
        form.AddField("metadata_json", metadataJson);
        form.AddBinaryData("files", actionBin, "action.bin", "application/octet-stream");

        using var req = UnityWebRequest.Post($"{baseUrl}/v1/sessions/{sessionId}/upload", form);
        req.timeout = timeoutSeconds;

        yield return req.SendWebRequest();
        if (req.result != UnityWebRequest.Result.Success)
            cb(false, ReadErrorBody(req));
        else
            cb(true, req.downloadHandler.text);
    }

    public IEnumerator Analyze(string sessionId, Action<bool, string> cb)
    {
        using var req = new UnityWebRequest($"{baseUrl}/v1/sessions/{sessionId}/analyze", "POST");
        req.timeout = timeoutSeconds;
        req.downloadHandler = new DownloadHandlerBuffer();
        yield return req.SendWebRequest();

        if (req.result != UnityWebRequest.Result.Success)
            cb(false, ReadErrorBody(req));
        else
            cb(true, req.downloadHandler.text);
    }

    public IEnumerator GetResults(string sessionId, Action<bool, string> cb)
    {
        using var req = UnityWebRequest.Get($"{baseUrl}/v1/sessions/{sessionId}/results");
        req.timeout = timeoutSeconds;
        yield return req.SendWebRequest();

        if (req.result != UnityWebRequest.Result.Success)
            cb(false, ReadErrorBody(req));
        else
            cb(true, req.downloadHandler.text);
    }

    public bool TryUpdateSharedMacStateFromResultsJson(string resultsJson, out string error)
    {
        error = null;

        if (!TryExtractClfSpikeMacs(resultsJson, out var monitoringMacs, out var tbdMacs, out error))
            return false;

        MonitoringSharedState.UpdateFromServer(monitoringMacs, tbdMacs);
        return true;
    }


    public bool TryExtractClfSpikeMacs(string resultsJson,
                                      out List<string> monitoringMacs,
                                      out List<string> tbdMacs,
                                      out string error)
    {
        monitoringMacs = new List<string>();
        tbdMacs = new List<string>();
        error = null;

        if (string.IsNullOrEmpty(resultsJson))
        {
            error = "Empty resultsJson";
            return false;
        }

        ResultsResponseDTO dto;
        try
        {
            dto = JsonUtility.FromJson<ResultsResponseDTO>(resultsJson);
        }
        catch (Exception e)
        {
            error = "Json parse failed: " + e.Message;
            return false;
        }

        if (dto == null || dto.results == null || dto.results.devices == null)
        {
            error = "Missing results.devices in response JSON";
            return false;
        }

        foreach (var dev in dto.results.devices)
        {
            if (dev == null) continue;
            var mac = dev.device_id;
            if (string.IsNullOrEmpty(mac)) continue;

            var spike = dev.algorithms != null ? dev.algorithms.ClfSpike : null;
            var status = spike != null ? spike.monitoring : null;
            if (string.IsNullOrEmpty(status)) continue;

            status = status.Trim();

            if (status.Equals("Monitoring", StringComparison.OrdinalIgnoreCase))
                monitoringMacs.Add(mac);
            else if (status.Equals("TBD", StringComparison.OrdinalIgnoreCase))
                tbdMacs.Add(mac);
        }

        return true;
    }

    private static bool IsTerminalStatus(string s)
    {
        if (string.IsNullOrEmpty(s)) return false;
        s = s.Trim().ToLowerInvariant();
        return s == "done" || s == "ok" || s == "complete" || s == "completed" || s == "success";
    }

    private static bool IsPendingStatus(string s)
    {
        if (string.IsNullOrEmpty(s)) return true; // treat missing as pending
        s = s.Trim().ToLowerInvariant();
        return s == "pending" || s == "running" || s == "processing" || s == "queued" || s == "started";
    }

    public IEnumerator PollResultsUntilReady(
        string sessionId,
        float timeoutSec,
        float pollIntervalSec,
        Action<bool, string> cb)
    {
        float t0 = Time.realtimeSinceStartup;

        while (true)
        {
            if (Time.realtimeSinceStartup - t0 > timeoutSec)
            {
                cb(false, $"Timeout waiting for results after {timeoutSec:0}s");
                yield break;
            }

            bool got = false;
            string json = "";
            yield return GetResults(sessionId, (ok, msg) =>
            {
                got = ok;
                json = msg;
            });

            if (!got)
            {
                yield return new WaitForSeconds(pollIntervalSec);
                continue;
            }

            ResultsResponseDTO dto = null;
            try { dto = JsonUtility.FromJson<ResultsResponseDTO>(json); } catch { }

            string status = dto != null ? dto.status : null;

            if (IsTerminalStatus(status))
            {
                cb(true, json);
                yield break;
            }

            if (!IsPendingStatus(status))
            {
                cb(false, $"Non-pending status='{status ?? "null"}' with body: {json}");
                yield break;
            }

            yield return new WaitForSeconds(pollIntervalSec);
        }
    }

    private static string ReadErrorBody(UnityWebRequest req)
    {
        if (req == null) return "Unknown request error";
        if (!string.IsNullOrEmpty(req.downloadHandler?.text))
            return req.downloadHandler.text;
        return string.IsNullOrEmpty(req.error) ? "Unknown request error" : req.error;
    }

}
