using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.Networking;

public class ServerConnectionRowDataSmokeTest : MonoBehaviour
{
    [Header("Server")]
    public string serverBaseUrl = "http://192.168.0.156:8000";

    [Header("Fake RowData Settings")]
    public string monitoringMac = "48A4FD38E623";  // will spike during actions
    public string backgroundMac = "AAAAAAAAAAAA";  // low background traffic

    // bytes per sniff event
    public int actionBurstBytes = 1200;
    public int backgroundBytes = 80;

    // how many sniff events per second for bursts
    public int burstEventsPerSecond = 6;

    // save directory
    private string outDir;

    void Start()
    {
        outDir = Path.Combine(Application.persistentDataPath, "rowdata_smoketest");
        Directory.CreateDirectory(outDir);

        StartCoroutine(RunSmokeTest());
    }

    IEnumerator RunSmokeTest()
    {
        // 1) Build fake signals
        float[] action = BuildActionSignal();
        string actionBinPath = Path.Combine(outDir, "action.bin");
        WriteFloat32Bin(actionBinPath, action);

        string rowPath = Path.Combine(outDir, "rowData.json");
        string rowJson = BuildRowDataJson(action, monitoringMac, backgroundMac);
        File.WriteAllText(rowPath, rowJson, Encoding.UTF8);

        Debug.Log($"[SmokeTest] Wrote:\n{actionBinPath}\n{rowPath}");

        // 2) Create session
        string sessionId = null;
        yield return StartCoroutine(HttpPostJson(
            $"{serverBaseUrl}/v1/sessions",
            "{\"schema_version\":1,\"client_session_id\":null,\"notes\":\"unity_rowdata_smoketest\"}",
            onOk: (resp) =>
            {
                // expects {"session_id":"...","schema_version":1}
                sessionId = ExtractJsonString(resp, "session_id");
                Debug.Log($"[SmokeTest] session_id={sessionId}");
            },
            onErr: (err) =>
            {
                Debug.LogError("[SmokeTest] Create session failed: " + err);
            }
        ));
        if (string.IsNullOrEmpty(sessionId)) yield break;

        // 3) Upload multipart: metadata_json + files(action.bin + rowData.json)
        // metadata_json must be a JSON STRING field inside the multipart form
        string metaJson =
            "{\"schema_version\":1," +
            "\"format\":\"rowdata_json_v1\"," +
            "\"action_file\":\"action.bin\"," +
            "\"row_file\":\"rowData.json\"}";

        yield return StartCoroutine(HttpUploadMultipart(
            $"{serverBaseUrl}/v1/sessions/{sessionId}/upload",
            metaJson,
            actionBinPath,
            rowPath,
            onOk: (resp) => Debug.Log("[SmokeTest] Upload OK: " + resp),
            onErr: (err) => Debug.LogError("[SmokeTest] Upload failed: " + err)
        ));

        // 4) Analyze
        yield return StartCoroutine(HttpPostNoBody(
            $"{serverBaseUrl}/v1/sessions/{sessionId}/analyze",
            onOk: (resp) => Debug.Log("[SmokeTest] Analyze response: " + resp),
            onErr: (err) => Debug.LogError("[SmokeTest] Analyze failed: " + err)
        ));

        // 5) Results
        yield return StartCoroutine(HttpGet(
            $"{serverBaseUrl}/v1/sessions/{sessionId}/results",
            onOk: (resp) =>
            {
                Debug.Log("[SmokeTest] Results:\n" + resp);
                // You can further parse and display this in UI.
            },
            onErr: (err) => Debug.LogError("[SmokeTest] Results fetch failed: " + err)
        ));
    }

    // ------------------------------------------------------------
    // Fake signal generators
    // ------------------------------------------------------------

    // action signal should be:
    // 300*0 + 8*1 + 34*0 + 8*1 + 34*0 + 8*1 + 34*0 + 8*1 + 10*0
    float[] BuildActionSignal()
    {
        List<float> a = new List<float>(500);
        AddRepeat(a, 0f, 300);
        AddRepeat(a, 1f, 8);
        AddRepeat(a, 0f, 34);
        AddRepeat(a, 1f, 8);
        AddRepeat(a, 0f, 34);
        AddRepeat(a, 1f, 8);
        AddRepeat(a, 0f, 34);
        AddRepeat(a, 1f, 8);
        AddRepeat(a, 0f, 10);
        Debug.Log($"[SmokeTest] Action length = {a.Count} seconds");
        return a.ToArray();
    }

    static void AddRepeat(List<float> dst, float v, int n)
    {
        for (int i = 0; i < n; i++) dst.Add(v);
    }

    // Build rowData.json: JSON array of sniff objects.
    // We create:
    // - low background traffic for backgroundMac across all time
    // - strong bursts for monitoringMac during action seconds (a[t] == 1)
    string BuildRowDataJson(float[] action, string macBurst, string macBg)
    {
        // rowData expects timestamp_utc_ms, len, sa, da
        // We'll define t0_ms = 0 and generate events within each second.
        // Using sender-only SA since server uses sa only.
        long t0 = 0;

        var sb = new StringBuilder(action.Length * 120);
        sb.Append('[');

        bool first = true;
        for (int sec = 0; sec < action.Length; sec++)
        {
            // background: 1 event per second
            first = AppendRow(sb, first, t0 + sec * 1000 + 100, backgroundBytes, macBg, "FFFFFFFFFFFF");

            if (action[sec] > 0.5f)
            {
                // burst: multiple events per second for macBurst
                // spread within the second to look realistic
                for (int k = 0; k < burstEventsPerSecond; k++)
                {
                    long ts = t0 + sec * 1000 + 150 + k * (700 / Math.Max(1, burstEventsPerSecond));
                    first = AppendRow(sb, first, ts, actionBurstBytes, macBurst, "FFFFFFFFFFFF");
                }
            }
        }

        sb.Append(']');
        return sb.ToString();
    }

    // mac must be colonless or coloned is fine; server normalizes.
    bool AppendRow(StringBuilder sb, bool first, long tsUtcMs, int len, string sa, string da)
    {
        if (!first) sb.Append(',');
        first = false;

        sb.Append("{\"event\":\"sniff\",");
        sb.Append("\"meta\":{\"timestamp_utc_ms\":").Append(tsUtcMs).Append("},");
        sb.Append("\"frame\":{");
        sb.Append("\"len\":").Append(len).Append(',');
        sb.Append("\"sa\":\"").Append(FormatMac(sa)).Append("\",");
        sb.Append("\"da\":\"").Append(FormatMac(da)).Append("\"");
        sb.Append("}}");
        return first;
    }

    string FormatMac(string mac)
    {
        mac = mac.Replace(":", "").ToUpperInvariant();
        if (mac.Length != 12) return mac;
        // output colon-separated, server accepts either
        return $"{mac.Substring(0, 2)}:{mac.Substring(2, 2)}:{mac.Substring(4, 2)}:{mac.Substring(6, 2)}:{mac.Substring(8, 2)}:{mac.Substring(10, 2)}";
    }

    // ------------------------------------------------------------
    // File writing
    // ------------------------------------------------------------

    void WriteFloat32Bin(string path, float[] arr)
    {
        // matches server: np.fromfile(..., dtype=np.float32)
        byte[] bytes = new byte[arr.Length * 4];
        Buffer.BlockCopy(arr, 0, bytes, 0, bytes.Length);
        File.WriteAllBytes(path, bytes);
    }

    // ------------------------------------------------------------
    // HTTP helpers
    // ------------------------------------------------------------

    IEnumerator HttpPostJson(string url, string jsonBody, Action<string> onOk, Action<string> onErr)
    {
        byte[] bodyRaw = Encoding.UTF8.GetBytes(jsonBody);
        var req = new UnityWebRequest(url, "POST");
        req.uploadHandler = new UploadHandlerRaw(bodyRaw);
        req.downloadHandler = new DownloadHandlerBuffer();
        req.SetRequestHeader("Content-Type", "application/json");

        yield return req.SendWebRequest();

        if (req.result != UnityWebRequest.Result.Success)
            onErr?.Invoke($"{req.responseCode} {req.error} :: {req.downloadHandler.text}");
        else
            onOk?.Invoke(req.downloadHandler.text);
    }

    IEnumerator HttpPostNoBody(string url, Action<string> onOk, Action<string> onErr)
    {
        var req = UnityWebRequest.PostWwwForm(url, "");
        req.downloadHandler = new DownloadHandlerBuffer();

        yield return req.SendWebRequest();

        if (req.result != UnityWebRequest.Result.Success)
            onErr?.Invoke($"{req.responseCode} {req.error} :: {req.downloadHandler.text}");
        else
            onOk?.Invoke(req.downloadHandler.text);
    }

    IEnumerator HttpGet(string url, Action<string> onOk, Action<string> onErr)
    {
        var req = UnityWebRequest.Get(url);
        req.downloadHandler = new DownloadHandlerBuffer();

        yield return req.SendWebRequest();

        if (req.result != UnityWebRequest.Result.Success)
            onErr?.Invoke($"{req.responseCode} {req.error} :: {req.downloadHandler.text}");
        else
            onOk?.Invoke(req.downloadHandler.text);
    }

    IEnumerator HttpUploadMultipart(
        string url,
        string metaJson,
        string actionBinPath,
        string rowJsonPath,
        Action<string> onOk,
        Action<string> onErr)
    {
        byte[] actionBytes = File.ReadAllBytes(actionBinPath);
        byte[] rowBytes = File.ReadAllBytes(rowJsonPath);

        var form = new List<IMultipartFormSection>();

        // IMPORTANT: metadata_json is a form field containing JSON text
        form.Add(new MultipartFormDataSection("metadata_json", metaJson, "application/json"));

        // "files" is repeated; must match FastAPI signature: files: List[UploadFile]
        form.Add(new MultipartFormFileSection("files", actionBytes, "action.bin", "application/octet-stream"));
        form.Add(new MultipartFormFileSection("files", rowBytes, "rowData.json", "application/json"));

        UnityWebRequest req = UnityWebRequest.Post(url, form);
        req.downloadHandler = new DownloadHandlerBuffer();

        yield return req.SendWebRequest();

        if (req.result != UnityWebRequest.Result.Success)
            onErr?.Invoke($"{req.responseCode} {req.error} :: {req.downloadHandler.text}");
        else
            onOk?.Invoke(req.downloadHandler.text);
    }

    // super tiny JSON string extractor: {"session_id":"..."}
    // (good enough for this smoke test)
    string ExtractJsonString(string json, string key)
    {
        string needle = $"\"{key}\"";
        int i = json.IndexOf(needle, StringComparison.Ordinal);
        if (i < 0) return null;
        i = json.IndexOf(':', i);
        if (i < 0) return null;
        i++;
        while (i < json.Length && char.IsWhiteSpace(json[i])) i++;
        if (i >= json.Length || json[i] != '"') return null;
        i++;
        int j = json.IndexOf('"', i);
        if (j < 0) return null;
        return json.Substring(i, j - i);
    }
}
