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

// =====================
// NEW: Results DTOs
// =====================

// Top-level /results response
[Serializable]
public class ResultsResponseDTO
{
    public string session_id;
    public string status;
    public ResultsBodyDTO results;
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

    // JsonUtility doesn't support arbitrary dictionaries,
    // so we only model what we need: "ClfSpike"
    public AlgorithmsDTO algorithms;
}

[Serializable]
public class AlgorithmsDTO
{
    public AlgoOutDTO ClfSpike;
}

[Serializable]
public class AlgoOutDTO
{
    public string monitoring; // "Monitoring" / "Not Monitoring" / "TBD"
    // public object details; // omit unless you need it
}

public class MonitorServerClient : MonoBehaviour
{
    [Header("Server")]
    public string baseUrl = "http://192.168.0.156:8000";

    [Header("Timeout")]
    public int timeoutSeconds = 60;

    public IEnumerator Health(Action<bool, string> cb)
    {
        using var req = UnityWebRequest.Get($"{baseUrl}/health");
        req.timeout = timeoutSeconds;
        yield return req.SendWebRequest();

        if (req.result != UnityWebRequest.Result.Success)
            cb(false, req.error);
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
            cb(false, req.error);
            yield break;
        }

        var resp = JsonUtility.FromJson<SessionCreateResponse>(req.downloadHandler.text);
        cb(true, resp.session_id);
    }

    public IEnumerator UploadSignals(
        string sessionId,
        string metadataJson,
        byte[] actionBin,
        byte[] networkBin,
        Action<bool, string> cb)
    {
        var form = new WWWForm();
        form.AddField("metadata_json", metadataJson);

        form.AddBinaryData("files", actionBin, "action.bin", "application/octet-stream");
        form.AddBinaryData("files", networkBin, "network.bin", "application/octet-stream");

        using var req = UnityWebRequest.Post($"{baseUrl}/v1/sessions/{sessionId}/upload", form);
        req.timeout = timeoutSeconds;

        yield return req.SendWebRequest();
        if (req.result != UnityWebRequest.Result.Success)
            cb(false, req.downloadHandler.text);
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
            cb(false, req.downloadHandler.text);
        else
            cb(true, req.downloadHandler.text);
    }

    public IEnumerator GetResults(string sessionId, Action<bool, string> cb)
    {
        using var req = UnityWebRequest.Get($"{baseUrl}/v1/sessions/{sessionId}/results");
        req.timeout = timeoutSeconds;
        yield return req.SendWebRequest();

        if (req.result != UnityWebRequest.Result.Success)
            cb(false, req.downloadHandler.text);
        else
            cb(true, req.downloadHandler.text);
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

            // Normalize (just in case)
            status = status.Trim();

            if (status.Equals("Monitoring", StringComparison.OrdinalIgnoreCase))
                monitoringMacs.Add(mac);
            else if (status.Equals("TBD", StringComparison.OrdinalIgnoreCase))
                tbdMacs.Add(mac);
        }

        return true;
    }
}
