using UnityEngine;
using TMPro;

public class ServerDebugUI : MonoBehaviour
{
    [Header("References")]
    public MonitorServerClient client;
    public TMP_Text statusText;

    [Header("Debug Inputs")]
    public string sessionId;
    public string interfaceName;

    private void SetStatus(string msg)
    {
        Debug.Log(msg);
        if (statusText != null) statusText.text = msg;
    }

    private void AppendStatus(string msg)
    {
        Debug.Log(msg);
        if (statusText != null) statusText.text += "\n" + msg;
    }

    public void OnClickHealthCheck()
    {
        SetStatus("Checking /health ...");
        StartCoroutine(client.Health((ok, msg) =>
        {
            SetStatus(ok
                ? $"[Health OK]\n{msg}"
                : $"[Health FAIL]\n{msg}");
        }));
    }

    public void OnClickCreateSession()
    {
        SetStatus("Creating session ...");
        StartCoroutine(client.CreateSession((ok, msg) =>
        {
            if (ok)
            {
                sessionId = msg;
                SetStatus($"[CreateSession OK]\nsessionId = {sessionId}");
            }
            else
            {
                SetStatus($"[CreateSession FAIL]\n{msg}");
            }
        }));
    }

    public void OnClickStartSniffer()
    {
        SetStatus("Starting sniffer ...");
        StartCoroutine(client.StartSniffing((ok, msg) =>
        {
            SetStatus(ok
                ? $"[StartSniffer OK]\n{msg}"
                : $"[StartSniffer FAIL]\n{msg}");
        }, interfaceName));
    }

    public void OnClickStopSniffer()
    {
        SetStatus("Stopping sniffer ...");
        StartCoroutine(client.StopSniffing((ok, msg) =>
        {
            SetStatus(ok
                ? $"[StopSniffer OK]\n{msg}"
                : $"[StopSniffer FAIL]\n{msg}");
        }));
    }

    public void OnClickAnalyze()
    {
        if (string.IsNullOrWhiteSpace(sessionId))
        {
            SetStatus("[Analyze FAIL]\nSession ID is empty.");
            return;
        }

        SetStatus($"Analyzing session {sessionId} ...");
        StartCoroutine(client.Analyze(sessionId, (ok, msg) =>
        {
            SetStatus(ok
                ? $"[Analyze OK]\n{msg}"
                : $"[Analyze FAIL]\n{msg}");
        }));
    }

    public void OnClickGetResults()
    {
        if (string.IsNullOrWhiteSpace(sessionId))
        {
            SetStatus("[GetResults FAIL]\nSession ID is empty.");
            return;
        }

        SetStatus($"Getting results for session {sessionId} ...");
        StartCoroutine(client.GetResults(sessionId, (ok, msg) =>
        {
            SetStatus(ok
                ? $"[GetResults OK]\n{msg}"
                : $"[GetResults FAIL]\n{msg}");
        }));
    }

    public void OnClickPollResultsUntilReady()
    {
        if (string.IsNullOrWhiteSpace(sessionId))
        {
            SetStatus("[PollResults FAIL]\nSession ID is empty.");
            return;
        }

        SetStatus($"Polling results for session {sessionId} ...");
        StartCoroutine(client.PollResultsUntilReady(
            sessionId,
            timeoutSec: 60f,
            pollIntervalSec: 2f,
            cb: (ok, msg) =>
            {
                SetStatus(ok
                    ? $"[PollResults OK]\n{msg}"
                    : $"[PollResults FAIL]\n{msg}");
            }));
    }

    public void OnClickParseClfSpikeMacs()
    {
        if (string.IsNullOrWhiteSpace(sessionId))
        {
            SetStatus("[Parse FAIL]\nSession ID is empty. Get results first.");
            return;
        }

        SetStatus($"Fetching results for parse, session {sessionId} ...");
        StartCoroutine(client.GetResults(sessionId, (ok, msg) =>
        {
            if (!ok)
            {
                SetStatus($"[Parse FAIL]\nCould not fetch results:\n{msg}");
                return;
            }

            if (client.TryExtractClfSpikeMacs(msg, out var monitoringMacs, out var tbdMacs, out var error))
            {
                string monitoring = monitoringMacs.Count > 0 ? string.Join(", ", monitoringMacs) : "(none)";
                string tbd = tbdMacs.Count > 0 ? string.Join(", ", tbdMacs) : "(none)";

                SetStatus(
                    "[Parse OK]\n" +
                    $"Monitoring: {monitoring}\n" +
                    $"TBD: {tbd}"
                );
            }
            else
            {
                SetStatus($"[Parse FAIL]\n{error}");
            }
        }));
    }
}