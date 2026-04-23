using UnityEngine;
using UnityEngine.UI;
using TMPro;
using System.Collections;
using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine.Serialization;

public class TimerManager : MonoBehaviour
{
    [Serializable]
    private class ActionUploadMetadata
    {
        public int schema_version = 1;
        public string action_file = "action.bin";
        public string tag;
        public long t0_unix_ms;
        public int dt_ms = 1000;
    }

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

    [Header("Action Signal / Services")]
    [FormerlySerializedAs("actionRecorder")]
    public ActionSignalSourceBase actionSignalSource;
    public MonitorServerClient serverClient;

    [Header("Server Capture")]
    public string sniffingInterface;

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
    private long experimentStartUnixMs;
    private string currentSessionId;

    private Coroutine afterActionCheckCo;

    // prevent overlapping remote requests
    private bool _remoteBusy;
    private float _algoRunT0 = -1f;


    void Awake()
    {
        startButton.onClick.AddListener(BeginTimer);
        finishButton.onClick.AddListener(OnFinishAction);

        timerText.text = "Timer: 00:00";
        hintText.text = GetPreparationHint();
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
        if (!float.TryParse(intervalInputField.text, out currentHintInterval) || currentHintInterval <= 0f)
            currentHintInterval = 34f;

        phaseIndex = 0;
        actionCountInPhase = 0;
        timerActive = true;
        waitingForFinish = false;
        phaseDecisionPending = false;

        startTime = Time.time;
        nextEventTime = startTime + maxCooldown;
        experimentStartUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        currentSessionId = null;

        hintText.text = "";
        finishButton.interactable = false;
        startButton.interactable = false;

        // Start local action tracking and server-side sniffing together.
        if (!actionSignalSource)
        {
            timerActive = false;
            startButton.interactable = true;
            hintText.text = "Assign an action signal source before starting the experiment.";
            return;
        }

        actionSignalSource.BeginTracking();
        if (!actionSignalSource.IsTracking)
        {
            timerActive = false;
            startButton.interactable = true;
            hintText.text = "The selected action signal source could not start. Check its setup.";
            return;
        }

        if (serverClient) StartCoroutine(StartSniffingCoroutine());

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

        // Stop local action tracking and server-side sniffing.
        if (actionSignalSource) actionSignalSource.EndTracking();
        if (serverClient) StartCoroutine(StopSniffingCoroutine());
        currentSessionId = null;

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
        hintText.text = actionSignalSource ? actionSignalSource.BuildActionPrompt(nextActionIndex)
                                           : $"It's time to do Action#{nextActionIndex}! Press Finish after completing the action.";
        timeRemainText.text = "Time Remain for Next:";
    }

    private string GetPreparationHint()
    {
        return actionSignalSource ? actionSignalSource.PreparationHint
                                  : "Complete the setup and get ready to start.";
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
        if (actionSignalSource == null)
        {
            onErr?.Invoke(new Exception("actionSignalSource is null."));
            yield break;
        }

        _remoteBusy = true;

        // 1) Snapshot the action signal.
        string actionCsv = actionSignalSource.GetActionSignalStrict1Hz();
        byte[] actionBin = ActionCsvToBin(actionCsv);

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

        // 3) Reuse the current experiment session, or create it on first upload.
        bool createOk = false;
        string createMsg = "";
        yield return EnsureSessionReadyCoroutine((ok, msg) =>
        {
            createOk = ok;
            createMsg = msg;
        });
        if (!createOk || string.IsNullOrEmpty(currentSessionId))
        {
            _remoteBusy = false;
            onErr?.Invoke(new Exception($"CreateSession failed: {createMsg}"));
            yield break;
        }

        // 4) Upload the action signal only. The server pairs it with its own capture snapshot.
        string metadataJson = JsonUtility.ToJson(new ActionUploadMetadata
        {
            tag = tag,
            t0_unix_ms = experimentStartUnixMs
        });


        bool uploadOk = false;
        string uploadMsg = "";
        yield return serverClient.UploadActionSignal(currentSessionId, metadataJson, actionBin, (ok, msg) =>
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
        yield return serverClient.Analyze(currentSessionId, (ok, msg) =>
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

        // 6) Results (poll until ready)
        bool resOk = false;
        string resMsg = "";
        yield return serverClient.PollResultsUntilReady(
            currentSessionId,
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

    private IEnumerator EnsureSessionReadyCoroutine(Action<bool, string> cb)
    {
        if (!string.IsNullOrEmpty(currentSessionId))
        {
            cb?.Invoke(true, currentSessionId);
            yield break;
        }

        bool createOk = false;
        string createMsg = "";
        yield return serverClient.CreateSession((ok, msg) =>
        {
            createOk = ok;
            createMsg = msg;
        });

        if (!createOk || string.IsNullOrEmpty(createMsg))
        {
            cb?.Invoke(false, createMsg);
            yield break;
        }

        currentSessionId = createMsg;
        cb?.Invoke(true, currentSessionId);
    }

    private IEnumerator StartSniffingCoroutine()
    {
        bool startOk = false;
        string startMsg = "";
        yield return serverClient.StartSniffing((ok, msg) =>
        {
            startOk = ok;
            startMsg = msg;
        }, sniffingInterface);

        if (!startOk)
        {
            var errText = "Failed to start sniffing: " + startMsg;
            Debug.LogError("[Timer] Failed to start server sniffing: " + startMsg);
            EndExperiment();
            hintText.text = errText;
        }
    }

    private IEnumerator StopSniffingCoroutine()
    {
        bool stopOk = false;
        string stopMsg = "";
        yield return serverClient.StopSniffing((ok, msg) =>
        {
            stopOk = ok;
            stopMsg = msg;
        });

        if (!stopOk)
            Debug.LogError("[Timer] Failed to stop server sniffing: " + stopMsg);
    }

    private static byte[] ActionCsvToBin(string csv)
    {
        if (string.IsNullOrWhiteSpace(csv)) return Array.Empty<byte>();
        var parts = csv.Split(',');
        var values = new float[parts.Length];
        for (int i = 0; i < parts.Length; i++)
        {
            var token = parts[i].Trim();
            if (!float.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out values[i]))
                values[i] = (token == "1") ? 1f : 0f;
        }

        var buf = new byte[values.Length * sizeof(float)];
        Buffer.BlockCopy(values, 0, buf, 0, buf.Length);
        return buf;
    }

    // ------------------ UI debug ------------------
    private void AlgoBegin(string tag)
    {
        _algoRunT0 = Time.realtimeSinceStartup;
        if (algoStatusText) algoStatusText.text = $"Remote analysis running... {tag}";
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
