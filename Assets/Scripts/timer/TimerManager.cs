using UnityEngine;
using UnityEngine.UI;
using TMPro;
using System.Collections;
using System;
using System.Text;
using System.Collections.Generic;

public class TimerManager : MonoBehaviour
{
    [Header("UI References")]
    public TMP_InputField intervalInputField;
    public TextMeshProUGUI timerText;
    public TextMeshProUGUI timeRemainText;
    public TextMeshProUGUI hintText;
    public TextMeshProUGUI starttimeText;
    public Button startButton;
    public Button finishButton;

    [Header("Experiment Settings")]
    public float maxCooldown = 300f;
    public float endPadding = 10f;
    public float postActionAlgoDelay = 10f;
    public float algoPollInterval = 1f;

    [Header("Trackers / Services")]
    public ActionSignalRecorder actionRecorder;
    public Esp32CaptureService esp32Sniffer;
    public MonitorServerClient serverClient;

    [Header("Monitoring UI")]
    public TextMeshProUGUI monitoringMacsText;   // displays monitoring list
    public TextMeshProUGUI tbdMacsText;          // optional: display TBD list

    // track whether we should stop when TBD becomes empty (only after first clfspike execution)
    private bool _stopWhenTbdClears = true;

    [Header("Debugging")]
    public TextMeshProUGUI algoStatusText;

    // ---- Runtime state ----
    private bool timerActive;
    private bool waitingForFinish;
    private bool phaseDecisionPending;
    private int phaseIndex;
    private int actionCountInPhase;
    private float currentHintInterval;
    private float startTime;
    private float nextEventTime;

    private Coroutine afterActionCheckCo;

    // prevent overlapping remote requests
    private bool _remoteBusy;
    private float _algoRunT0 = -1f;


    void Awake()
    {
        startButton.onClick.AddListener(BeginTimer);
        finishButton.onClick.AddListener(OnFinishAction);

        timerText.text = "Timer: 00:00";
        hintText.text = "Complete settings and move the User ICON to your Start Position";
        finishButton.interactable = false;

        MonitoringSharedState.OnChanged += RefreshMonitoringUI;
    }

    private void OnDestroy()
    {
        MonitoringSharedState.OnChanged -= RefreshMonitoringUI;
    }

    private void RefreshMonitoringUI()
    {
        if (monitoringMacsText)
        {
            var list = new List<string>(MonitoringSharedState.MonitoringMacs);
            list.Sort();
            monitoringMacsText.text = (list.Count == 0)
                ? "Monitoring MACs: (none)"
                : "Monitoring MACs:\n" + string.Join("\n", list);
        }

        if (tbdMacsText)
        {
            var list = new List<string>(MonitoringSharedState.TBDMacs);
            list.Sort();
            tbdMacsText.text = (list.Count == 0)
                ? "TBD MACs: (none)"
                : "TBD MACs:\n" + string.Join("\n", list);
        }

        // Stop rule:
        // - only applies after clfspike has run at least once
        // - if after that TBD becomes empty => end experiment
        if (_stopWhenTbdClears &&
            MonitoringSharedState.HasExecutedClfSpikeOnce &&
            !MonitoringSharedState.HasAnyTBD)
        {
            hintText.text = "Experiment ended (all devices determined).";
            EndExperiment();
        }
    }



    // ------------------ Placeholder: you fill later ------------------
    private bool IsExperimentContinue(string resultJson)
    {
        // TODO: parse server result JSON and decide whether to continue.
        // For now, always continue.
        return true;
    }

    // ------------------ Lifecycle control ------------------
    private void BeginTimer()
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

        if (!float.TryParse(intervalInputField.text, out currentHintInterval) || currentHintInterval <= 0f)
            currentHintInterval = 34f;

        phaseIndex = 0;
        actionCountInPhase = 0;
        timerActive = true;
        waitingForFinish = false;
        phaseDecisionPending = false;

        startTime = Time.time;
        nextEventTime = startTime + maxCooldown;

        hintText.text = "";
        finishButton.interactable = false;
        startButton.interactable = false;

        // start action recorder + sniffer at the same time
        if (actionRecorder) actionRecorder.BeginTracking();
        if (esp32Sniffer) esp32Sniffer.BeginCapture(clearFirst: true);

        MonitoringSharedState.Reset();
        RefreshMonitoringUI();

    }

    private void EndExperiment()
    {
        if (!timerActive) return;

        timerActive = false;
        waitingForFinish = false;
        phaseDecisionPending = false;

        hintText.text = "Experiment ended.";
        finishButton.interactable = false;
        if (afterActionCheckCo != null) { StopCoroutine(afterActionCheckCo); afterActionCheckCo = null; }

        // stop recorder + sniffer
        if (actionRecorder) actionRecorder.EndTracking();
        if (esp32Sniffer) esp32Sniffer.EndCapture();

        // Optionally re-enable startButton:
        // startButton.interactable = true;
    }

    // ------------------ Action flow ------------------
    private void OnFinishAction()
    {
        if (!timerActive || !waitingForFinish) return;

        waitingForFinish = false;
        finishButton.interactable = false;
        hintText.text = "Waiting for the next Instruction...";

        actionCountInPhase++;

        if (actionCountInPhase < 4)
        {
            nextEventTime = Time.time + currentHintInterval;

            // For phase 1+ trigger post-action remote check (same timing as before)
            if (phaseIndex >= 1)
            {
                if (afterActionCheckCo != null) StopCoroutine(afterActionCheckCo);
                afterActionCheckCo = StartCoroutine(AfterActionCheckCoroutine(postActionAlgoDelay));
            }
        }
        else
        {
            nextEventTime = Time.time + endPadding;
        }
    }

    private IEnumerator AfterActionCheckCoroutine(float delaySec)
    {
        yield return new WaitForSeconds(Mathf.Max(0f, delaySec));
        if (!timerActive) yield break;

        // Avoid overlapping calls if user clicks too fast
        if (_remoteBusy) yield break;

        bool? contDecision = null;
        Exception err = null;

        AlgoBegin("[post-action]");
        yield return StartCoroutine(RunRemoteAnalysisCoroutine(
            tag: "post-action",
            onDone: (resultJson) => { contDecision = IsExperimentContinue(resultJson); },
            onErr: (ex) => { err = ex; }
        ));
        AlgoEnd("[post-action]", ok: (err == null));

        if (err != null)
        {
            hintText.text = "Server error: " + err.Message;
            Debug.LogError(err);
            yield break;
        }

        if (contDecision == false)
        {
            EndExperiment();
            yield break;
        }

        afterActionCheckCo = null;
    }

    // ------------------ Update loop ------------------
    void Update()
    {
        if (!timerActive) return;

        float elapsed = Time.time - startTime;
        timerText.text = $"Timer: {(int)(elapsed / 60):00}:{(int)(elapsed % 60):00}";

        if (!waitingForFinish && !phaseDecisionPending)
        {
            float remain = nextEventTime - Time.time;
            if (remain < 0f) remain = 0f;
            timeRemainText.text = "Time Remain for Next: " + (int)remain;
        }

        if (phaseDecisionPending) return;

        if (Time.time >= nextEventTime)
        {
            if (actionCountInPhase < 4)
            {
                FireHint();
            }
            else
            {
                phaseDecisionPending = true;
                StartCoroutine(PhaseEndDecisionCoroutine());
            }
        }
    }

    private void FireHint()
    {
        waitingForFinish = true;
        finishButton.interactable = true;
        int nextActionIndex = actionCountInPhase + 1;
        hintText.text = $"It's time to do Action#{nextActionIndex}! Click Finish action after exit the room.";
        timeRemainText.text = "Time Remain for Next:";
    }

    private IEnumerator PhaseEndDecisionCoroutine()
    {
        hintText.text = (phaseIndex == 0)
            ? "Evaluating results. Please wait..."
            : "Phase complete. Evaluating whether to continue...";

        // Avoid overlapping calls
        if (_remoteBusy)
        {
            // If busy, just wait until it finishes then proceed with same logic
            while (_remoteBusy) yield return null;
        }

        bool? contDecision = null;
        Exception err = null;

        AlgoBegin("[phase-end]");
        yield return StartCoroutine(RunRemoteAnalysisCoroutine(
            tag: "phase-end",
            onDone: (resultJson) => { contDecision = IsExperimentContinue(resultJson); },
            onErr: (ex) => { err = ex; }
        ));
        AlgoEnd("[phase-end]", ok: (err == null));

        if (err != null)
        {
            hintText.text = "Server error: " + err.Message;
            Debug.LogError(err);
            phaseDecisionPending = false;
            yield break;
        }

        if (contDecision == false)
        {
            EndExperiment();
            yield break;
        }

        // Continue to next phase (unchanged)
        float nextHintInterval = currentHintInterval * 2f;
        if (nextHintInterval > maxCooldown) { EndExperiment(); yield break; }

        phaseIndex += 1;
        currentHintInterval = nextHintInterval;
        actionCountInPhase = 0;
        waitingForFinish = false;
        nextEventTime = Time.time + maxCooldown;
        phaseDecisionPending = false;
        hintText.text = $"Phase {phaseIndex + 1} started. Interval={currentHintInterval:F1}s (doubled).";
    }

    // ------------------ Remote pipeline (session -> upload -> analyze -> results) ------------------
    private IEnumerator RunRemoteAnalysisCoroutine(string tag, Action<string> onDone, Action<Exception> onErr)
    {
        if (serverClient == null)
        {
            onErr?.Invoke(new Exception("serverClient is null (assign MonitorServerClient in Inspector)."));
            yield break;
        }
        if (actionRecorder == null)
        {
            onErr?.Invoke(new Exception("actionRecorder is null."));
            yield break;
        }
        if (esp32Sniffer == null)
        {
            onErr?.Invoke(new Exception("esp32Sniffer is null."));
            yield break;
        }

        _remoteBusy = true;

        // 1) Snapshot signals
        string actionCsv = actionRecorder.GetActionSignalStrict1Hz();

        // if you want finalize capture only at experiment end, keep finalize=false here
        string rowJson = esp32Sniffer.GetRowJsonStrict(finalize: false);

        // Convert actionCsv to action.bin bytes (0/1 bytes)
        byte[] actionBin = ActionCsvToBin(actionCsv);

        // TODO: replace with your real network.bin packing.
        // For now, send dummy network.bin to keep the server contract.
        byte[] networkBin = new byte[actionBin.Length];

        // 2) Health (optional but useful for debugging)
        bool healthOk = false;
        string healthMsg = "";
        yield return serverClient.Health((ok, msg) => { healthOk = ok; healthMsg = msg; });
        if (!healthOk)
        {
            _remoteBusy = false;
            onErr?.Invoke(new Exception($"Health check failed: {healthMsg}"));
            yield break;
        }

        // 3) Create session
        bool createOk = false;
        string sessionId = "";
        yield return serverClient.CreateSession((ok, msg) =>
        {
            createOk = ok;
            sessionId = ok ? msg : "";
            if (!ok) healthMsg = msg;
        });
        if (!createOk || string.IsNullOrEmpty(sessionId))
        {
            _remoteBusy = false;
            onErr?.Invoke(new Exception($"CreateSession failed: {healthMsg}"));
            yield break;
        }

        // 4) Upload
        // NOTE: metadata_json must be JSON CONTENT, not a path.
        // Escape quotes exactly like below.
        string metadataJson =
        "{\"schema_version\":1,\"format\":\"rowdata_json_v1\",\"row_file\":\"rowData.json\",\"tag\":\"" + tag + "\"}";


        bool uploadOk = false;
        string uploadMsg = "";
        yield return serverClient.UploadSignals(sessionId, metadataJson, actionBin, networkBin, rowJson, (ok, msg) =>
        {
            uploadOk = ok;
            uploadMsg = msg;
        });
        if (!uploadOk)
        {
            _remoteBusy = false;
            onErr?.Invoke(new Exception($"Upload failed: {uploadMsg}"));
            yield break;
        }

        // 5) Analyze
        bool analyzeOk = false;
        string analyzeMsg = "";
        yield return serverClient.Analyze(sessionId, (ok, msg) =>
        {
            analyzeOk = ok;
            analyzeMsg = msg;
        });
        if (!analyzeOk)
        {
            _remoteBusy = false;
            onErr?.Invoke(new Exception($"Analyze failed: {analyzeMsg}"));
            yield break;
        }

        //// 6) Results
        //bool resOk = false;
        //string resMsg = "";
        //yield return serverClient.GetResults(sessionId, (ok, msg) =>
        //{
        //    resOk = ok;
        //    resMsg = msg;
        //});
        //if (!resOk)
        //{
        //    _remoteBusy = false;
        //    onErr?.Invoke(new Exception($"GetResults failed: {resMsg}"));
        //    yield break;
        //}
        // 6) Results (poll until ready, no re-upload)
        bool resOk = false;
        string resMsg = "";
        yield return serverClient.PollResultsUntilReady(
            sessionId,
            timeoutSec: 300f,                 // 5 mins overall wait
            pollIntervalSec: algoPollInterval, // from your TimerManager setting (e.g., 1s)
            cb: (ok, msg) => { resOk = ok; resMsg = msg; }
        );

        if (!resOk)
        {
            _remoteBusy = false;
            onErr?.Invoke(new Exception($"Results timeout/fail: {resMsg}"));
            yield break;
        }


        //  mark clfspike executed once + update monitoring/tbd sets 
        {

            bool ok = serverClient.TryUpdateSharedMacStateFromResultsJson(resMsg, out var parseErr);
            if (!ok)
            {
                Debug.LogError("[Timer] Failed to parse results JSON: " + parseErr);
            }


        }


        _remoteBusy = false;
        onDone?.Invoke(resMsg);
    }

    private static byte[] ActionCsvToBin(string csv)
    {
        if (string.IsNullOrWhiteSpace(csv)) return Array.Empty<byte>();
        var parts = csv.Split(',');
        var buf = new byte[parts.Length];
        for (int i = 0; i < parts.Length; i++)
            buf[i] = (parts[i].Trim() == "1") ? (byte)1 : (byte)0;
        return buf;
    }

    // ------------------ UI debug ------------------
    private void AlgoBegin(string tag)
    {
        _algoRunT0 = Time.realtimeSinceStartup;
        if (algoStatusText) algoStatusText.text = $"Remote analysis running¡­ {tag}";
    }

    private void AlgoEnd(string tag, bool ok = true)
    {
        float dt = (_algoRunT0 > 0f) ? (Time.realtimeSinceStartup - _algoRunT0) : 0f;
        if (algoStatusText)
            algoStatusText.text = ok ? $"Remote done in {dt:0.000}s {tag}"
                                     : $"Remote error after {dt:0.000}s {tag}";
        _algoRunT0 = -1f;
    }
}