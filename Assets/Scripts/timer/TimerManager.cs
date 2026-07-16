using UnityEngine;
using UnityEngine.UI;
using TMPro;
using System.Collections;
using System;
using System.Collections.Generic;
using System.Globalization;
using CamDetect.BluetoothDebug;
using UnityEngine.Serialization;

public enum ServerTransportMode
{
    HttpLan,
    BluetoothRfcomm
}

public class TimerManager : MonoBehaviour
{
    [Serializable]
    private class ActionUploadMetadata
    {
        public int schema_version = 1;
        public string action_file = "action.bin";
        public string filename = "action.bin";
        public string tag;
        public long t0_unix_ms;
        public int dt_ms = 1000;
        public float sample_rate_hz = 1f;
        public bool ReachMaxInterval;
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

    [Header("Server Transport")]
    public ServerTransportMode serverTransportMode = ServerTransportMode.BluetoothRfcomm;
    [FormerlySerializedAs("serverClient")]
    public MonitorServerClient httpClient;
    public BluetoothMonitorServerClient bluetoothClient;
    public bool autoConnectBluetoothBeforeExperiment = false;
    public bool requireBluetoothConnectedBeforeExperiment = true;

    [Header("Server Capture")]
    public string sniffingInterface = "wlan1";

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
    private long currentSnifferT0UnixMs;
    private string currentSessionId;
    private bool snifferRunning;

    private Coroutine afterActionCheckCo;
    private Coroutine beginTimerCo;

    // prevent overlapping remote requests
    private bool _remoteBusy;
    private float _algoRunT0 = -1f;


    void Awake()
    {
        if (string.IsNullOrWhiteSpace(sniffingInterface))
            sniffingInterface = "wlan1";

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

    private void OnApplicationQuit()
    {
        if (snifferRunning)
            StartCoroutine(StopSniffingCoroutine());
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
        if (beginTimerCo != null)
            return;

        beginTimerCo = StartCoroutine(BeginTimerCoroutine());
    }

    private IEnumerator BeginTimerCoroutine()
    {
        if (!float.TryParse(intervalInputField.text, out currentHintInterval) || currentHintInterval <= 0f)
            currentHintInterval = 34f;

        phaseIndex = 0;
        actionCountInPhase = 0;
        timerActive = false;
        waitingForFinish = false;
        phaseDecisionPending = false;
        experimentStartUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        currentSnifferT0UnixMs = 0;
        currentSessionId = null;

        hintText.text = "";
        finishButton.interactable = false;
        startButton.interactable = false;

        if (!HasConfiguredServerTransport(out string transportError))
        {
            startButton.interactable = true;
            hintText.text = transportError;
            Debug.LogError("[Timer] " + transportError);
            beginTimerCo = null;
            yield break;
        }

        bool preflightOk = false;
        string preflightMsg = string.Empty;
        yield return PreflightServerTransportCoroutine((ok, msg) =>
        {
            preflightOk = ok;
            preflightMsg = msg;
        });

        if (!preflightOk)
        {
            startButton.interactable = true;
            hintText.text = preflightMsg;
            Debug.LogError("[Timer] " + preflightMsg);
            beginTimerCo = null;
            yield break;
        }

        // Start local action tracking and server-side sniffing together.
        if (!actionSignalSource)
        {
            startButton.interactable = true;
            hintText.text = "Assign an action signal source before starting the experiment.";
            beginTimerCo = null;
            yield break;
        }

        actionSignalSource.BeginTracking();
        if (!actionSignalSource.IsTracking)
        {
            startButton.interactable = true;
            hintText.text = "The selected action signal source could not start. Check its setup.";
            beginTimerCo = null;
            yield break;
        }

        timerActive = true;
        startTime = Time.time;
        nextEventTime = startTime + maxCooldown;
        StartCoroutine(StartSniffingCoroutine());

        MonitoringSharedState.Reset();
        RefreshMonitoringUI();
        beginTimerCo = null;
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
        if (snifferRunning) StartCoroutine(StopSniffingCoroutine());
        currentSessionId = null;
        currentSnifferT0UnixMs = 0;

        startButton.interactable = true;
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
            string errorText = "Server error: " + err.Message;
            Debug.LogError(err);
            EndExperiment();
            hintText.text = errorText;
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
            string errorText = "Server error: " + err.Message;
            Debug.LogError(err);
            EndExperiment();
            hintText.text = errorText;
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
        if (!HasConfiguredServerTransport(out string transportError))
        {
            onErr?.Invoke(new Exception(transportError));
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
        yield return RemoteHealth((ok, msg) => { healthOk = ok; healthMsg = msg; });
        if (!healthOk)
        {
            _remoteBusy = false;
            onErr?.Invoke(new Exception(FormatRemoteFailure("health", healthMsg)));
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
        long metadataT0 = currentSnifferT0UnixMs > 0 ? currentSnifferT0UnixMs : experimentStartUnixMs;
        string metadataJson = JsonUtility.ToJson(new ActionUploadMetadata
        {
            tag = tag,
            t0_unix_ms = metadataT0,
            sample_rate_hz = 1f,
            dt_ms = 1000,
            action_file = "action.bin",
            filename = "action.bin"
        });


        bool uploadOk = false;
        string uploadMsg = "";
        yield return RemoteUploadActionSignal(currentSessionId, metadataJson, actionBin, (ok, msg) =>
        {
            uploadOk = ok;
            uploadMsg = msg;
        });
        if (!uploadOk)
        {
            _remoteBusy = false;
            string pairId = TryExtractString(uploadMsg, "pair_id", out string extractedPairId) ? extractedPairId : "(none)";
            Debug.LogError("[Timer] Upload failed"
                + " transport=" + serverTransportMode
                + " session_id=" + (currentSessionId ?? "(none)")
                + " pair_id=" + pairId
                + " action_bytes=" + (actionBin == null ? 0 : actionBin.Length)
                + " response=" + uploadMsg);
            onErr?.Invoke(new Exception(FormatRemoteFailure("session.upload_action", uploadMsg)));
            yield break;
        }

        // 5) Analyze
        bool analyzeOk = false;
        string analyzeMsg = "";
        Debug.Log("[Timer] Before session.analyze"
            + " transport=" + serverTransportMode
            + " session_id=" + currentSessionId
            + " timeoutSeconds=" + GetAnalyzeTimeoutSecondsForLog());
        yield return RemoteAnalyze(currentSessionId, (ok, msg) =>
        {
            analyzeOk = ok;
            analyzeMsg = msg;
        });
        Debug.Log("[Timer] After session.analyze"
            + " ok=" + analyzeOk
            + " response=" + SummarizeRemoteMessage(analyzeMsg));
        if (!analyzeOk)
        {
            _remoteBusy = false;
            onErr?.Invoke(new Exception(FormatRemoteFailure("session.analyze", analyzeMsg)));
            yield break;
        }

        // 6) Results (poll until ready)
        bool resOk = false;
        string resMsg = "";
        float resultsTimeoutSec = GetResultsTimeoutSecondsForLog();
        Debug.Log("[Timer] Before session.results"
            + " transport=" + serverTransportMode
            + " session_id=" + currentSessionId
            + " timeoutSeconds=" + resultsTimeoutSec
            + " pollIntervalSeconds=" + algoPollInterval);
        yield return RemotePollResultsUntilReady(
            currentSessionId,
            timeoutSec: resultsTimeoutSec,
            pollIntervalSec: algoPollInterval, // from your TimerManager setting (e.g., 1s)
            cb: (ok, msg) => { resOk = ok; resMsg = msg; }
        );
        Debug.Log("[Timer] After session.results"
            + " ok=" + resOk
            + " summary=" + SummarizeResultsJsonForLog(resMsg));

        if (!resOk)
        {
            _remoteBusy = false;
            onErr?.Invoke(new Exception(FormatRemoteFailure("session.results", resMsg)));
            yield break;
        }


        //  mark clfspike executed once + update monitoring/tbd sets 
        {

            bool ok = TryUpdateSharedMacStateFromResultsJson(resMsg, out var parseErr);
            if (!ok)
            {
                Debug.LogError("[Timer] Failed to parse results JSON: " + parseErr);
            }
            else
            {
                Debug.Log("[Timer] MonitoringSharedState updated from session.results: "
                    + SummarizeResultsJsonForLog(resMsg));
            }


        }


        _remoteBusy = false;
        Debug.Log("[Timer] Before deciding next round using IsExperimentContinue(resultJson). resultSummary="
            + SummarizeResultsJsonForLog(resMsg));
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
        yield return RemoteCreateSession((ok, msg) =>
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

    private IEnumerator PreflightServerTransportCoroutine(Action<bool, string> cb)
    {
        if (serverTransportMode != ServerTransportMode.BluetoothRfcomm)
        {
            cb?.Invoke(true, "HTTP/LAN transport selected.");
            yield break;
        }

        if (!bluetoothClient)
        {
            cb?.Invoke(false, "Bluetooth RFCOMM transport selected, but bluetoothClient is not assigned.");
            yield break;
        }

        bluetoothClient.ApplySavedConfigFromPlayerPrefs();
        if (!string.IsNullOrWhiteSpace(bluetoothClient.SnifferInterface))
            sniffingInterface = bluetoothClient.SnifferInterface;
        else
            bluetoothClient.SnifferInterface = string.IsNullOrWhiteSpace(sniffingInterface) ? "wlan1" : sniffingInterface;

        string clientPath = BluetoothMonitorServerClient.GetGameObjectPath(bluetoothClient.gameObject);
        Debug.Log("[Timer] Bluetooth preflight"
            + " transport=" + serverTransportMode
            + " client=" + clientPath
            + " timer=" + BluetoothMonitorServerClient.GetGameObjectPath(gameObject)
            + " mac=" + (string.IsNullOrWhiteSpace(bluetoothClient.RpiBluetoothMac) ? "(empty)" : bluetoothClient.RpiBluetoothMac.Trim())
            + " connected=" + bluetoothClient.IsConnected
            + " interface=" + bluetoothClient.SnifferInterface
            + " token_present=" + (!string.IsNullOrWhiteSpace(bluetoothClient.Token))
            + " token_length=" + (bluetoothClient.Token == null ? 0 : bluetoothClient.Token.Length)
            + " autoConnect=" + autoConnectBluetoothBeforeExperiment
            + " requireConnected=" + requireBluetoothConnectedBeforeExperiment);

        if (string.IsNullOrWhiteSpace(bluetoothClient.RpiBluetoothMac))
        {
            cb?.Invoke(false, "RPi Bluetooth MAC is empty. Open Debug canvas and enter the RPi Bluetooth MAC.");
            yield break;
        }

        if (bluetoothClient.IsConnected)
        {
            cb?.Invoke(true, "Bluetooth RFCOMM is connected.");
            yield break;
        }

        if (!requireBluetoothConnectedBeforeExperiment)
        {
            cb?.Invoke(true, "Bluetooth RFCOMM is not connected, but preflight does not require it.");
            yield break;
        }

        if (!autoConnectBluetoothBeforeExperiment)
        {
            cb?.Invoke(false, "Bluetooth RFCOMM is not connected. Open Debug canvas, enter RPi Bluetooth MAC, press Request Permission and Connect.");
            yield break;
        }

        bool connectOk = false;
        string connectMsg = string.Empty;
        yield return bluetoothClient.EnsureConnected((ok, msg) =>
        {
            connectOk = ok;
            connectMsg = msg;
        });

        cb?.Invoke(connectOk, connectOk
            ? "Bluetooth RFCOMM connected before experiment."
            : FormatRemoteFailure("bluetooth.connect", connectMsg));
    }

    private IEnumerator StartSniffingCoroutine()
    {
        if (serverTransportMode == ServerTransportMode.BluetoothRfcomm)
        {
            bool preflightOk = false;
            string preflightMsg = "";
            yield return PreflightServerTransportCoroutine((ok, msg) =>
            {
                preflightOk = ok;
                preflightMsg = msg;
            });

            if (!preflightOk)
            {
                Debug.LogError("[Timer] Bluetooth RFCOMM preflight failed before sniffer.start: " + preflightMsg);
                EndExperiment();
                hintText.text = preflightMsg;
                yield break;
            }

            if (!bluetoothClient.IsConnected && requireBluetoothConnectedBeforeExperiment)
            {
                string notConnected = "Bluetooth RFCOMM is not connected. Open Debug canvas, enter RPi Bluetooth MAC, press Request Permission and Connect.";
                Debug.LogError("[Timer] " + notConnected);
                EndExperiment();
                hintText.text = notConnected;
                yield break;
            }
        }

        bool createOk = false;
        string createMsg = "";
        yield return EnsureSessionReadyCoroutine((ok, msg) =>
        {
            createOk = ok;
            createMsg = msg;
        });
        if (!createOk || string.IsNullOrEmpty(currentSessionId))
        {
            string errText = FormatRemoteFailure("session.create", createMsg);
            Debug.LogError("[Timer] Failed to create session before sniffer.start: " + errText);
            EndExperiment();
            hintText.text = errText;
            yield break;
        }

        bool startOk = false;
        string startMsg = "";
        yield return RemoteStartSniffing((ok, msg) =>
        {
            startOk = ok;
            startMsg = msg;
        }, sniffingInterface);

        if (!startOk)
        {
            var errText = FormatRemoteFailure("sniffer.start", startMsg);
            Debug.LogError("[Timer] Failed to start server sniffing: " + startMsg);
            EndExperiment();
            hintText.text = errText;
            yield break;
        }

        snifferRunning = true;
        if (TryExtractLong(startMsg, "sniffer_t0_unix_ms", out long snifferT0))
            currentSnifferT0UnixMs = snifferT0;
    }

    private IEnumerator StopSniffingCoroutine()
    {
        bool stopOk = false;
        string stopMsg = "";
        yield return RemoteStopSniffing((ok, msg) =>
        {
            stopOk = ok;
            stopMsg = msg;
        });

        snifferRunning = false;
        if (!stopOk)
            Debug.LogError("[Timer] Failed to stop server sniffing: " + FormatRemoteFailure("sniffer.stop", stopMsg));
    }

    private bool HasConfiguredServerTransport(out string error)
    {
        error = null;
        if (serverTransportMode == ServerTransportMode.BluetoothRfcomm)
        {
            if (!bluetoothClient)
            {
                error = "Bluetooth RFCOMM transport selected, but bluetoothClient is not assigned.";
                return false;
            }

            return true;
        }

        if (!httpClient)
        {
            error = "Legacy HTTP/LAN transport selected, but httpClient is not assigned.";
            return false;
        }

        return true;
    }

    private IEnumerator RemoteHealth(Action<bool, string> cb)
    {
        if (serverTransportMode == ServerTransportMode.BluetoothRfcomm)
            yield return bluetoothClient.Health(cb);
        else
            yield return httpClient.Health(cb);
    }

    private IEnumerator RemoteCreateSession(Action<bool, string> cb)
    {
        if (serverTransportMode == ServerTransportMode.BluetoothRfcomm)
            yield return bluetoothClient.CreateSession(cb);
        else
            yield return httpClient.CreateSession(cb);
    }

    private IEnumerator RemoteStartSniffing(Action<bool, string> cb, string interfaceName)
    {
        if (serverTransportMode == ServerTransportMode.BluetoothRfcomm)
            yield return bluetoothClient.StartSniffing(cb, interfaceName);
        else
            yield return httpClient.StartSniffing(cb, interfaceName);
    }

    private IEnumerator RemoteStopSniffing(Action<bool, string> cb)
    {
        if (serverTransportMode == ServerTransportMode.BluetoothRfcomm)
            yield return bluetoothClient.StopSniffing(cb);
        else
            yield return httpClient.StopSniffing(cb);
    }

    private IEnumerator RemoteUploadActionSignal(
        string sessionId,
        string metadataJson,
        byte[] actionBin,
        Action<bool, string> cb)
    {
        if (serverTransportMode == ServerTransportMode.BluetoothRfcomm)
            yield return bluetoothClient.UploadActionSignal(sessionId, metadataJson, actionBin, cb);
        else
            yield return httpClient.UploadActionSignal(sessionId, metadataJson, actionBin, cb);
    }

    private IEnumerator RemoteAnalyze(string sessionId, Action<bool, string> cb)
    {
        if (serverTransportMode == ServerTransportMode.BluetoothRfcomm)
            yield return bluetoothClient.Analyze(sessionId, cb);
        else
            yield return httpClient.Analyze(sessionId, cb);
    }

    private IEnumerator RemotePollResultsUntilReady(
        string sessionId,
        float timeoutSec,
        float pollIntervalSec,
        Action<bool, string> cb)
    {
        if (serverTransportMode == ServerTransportMode.BluetoothRfcomm)
            yield return bluetoothClient.PollResultsUntilReady(sessionId, timeoutSec, pollIntervalSec, cb);
        else
            yield return httpClient.PollResultsUntilReady(sessionId, timeoutSec, pollIntervalSec, cb);
    }

    private bool TryUpdateSharedMacStateFromResultsJson(string resultsJson, out string error)
    {
        if (serverTransportMode == ServerTransportMode.BluetoothRfcomm)
            return bluetoothClient.TryUpdateSharedMacStateFromResultsJson(resultsJson, out error);

        return httpClient.TryUpdateSharedMacStateFromResultsJson(resultsJson, out error);
    }

    private float GetAnalyzeTimeoutSecondsForLog()
    {
        if (serverTransportMode == ServerTransportMode.BluetoothRfcomm && bluetoothClient)
            return Mathf.Max(60f, bluetoothClient.analyzeTimeoutSeconds);

        return httpClient ? Mathf.Max(1, httpClient.timeoutSeconds) : 0f;
    }

    private float GetResultsTimeoutSecondsForLog()
    {
        if (serverTransportMode == ServerTransportMode.BluetoothRfcomm && bluetoothClient)
            return Mathf.Max(180f, bluetoothClient.resultsTimeoutSeconds);

        return 300f;
    }

    private static string SummarizeRemoteMessage(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return "(empty)";

        string status = TryExtractString(json, "status", out string extractedStatus) ? extractedStatus : "(unknown)";
        return "chars=" + json.Length
            + " status=" + status
            + " preview=" + TruncateForLog(json, 500);
    }

    private static string SummarizeResultsJsonForLog(string resultsJson)
    {
        if (string.IsNullOrWhiteSpace(resultsJson))
            return "(empty)";

        string sessionId = TryExtractString(resultsJson, "session_id", out string extractedSessionId) ? extractedSessionId : "(unknown)";
        string status = TryExtractString(resultsJson, "status", out string extractedStatus) ? extractedStatus : "(unknown)";
        bool compact = RegexCount(resultsJson, "\"compact\"\\s*:\\s*true") > 0;
        int deviceCount = TryExtractInt(resultsJson, "device_count", out int extractedDeviceCount)
            ? extractedDeviceCount
            : RegexCount(resultsJson, "\"device_id\"\\s*:");
        int monitoringCount = TryExtractInt(resultsJson, "monitoring_count", out int extractedMonitoringCount)
            ? extractedMonitoringCount
            : RegexCount(resultsJson, "\"monitoring\"\\s*:\\s*\"Monitoring\"") + RegexCount(resultsJson, "\"monitoring\"\\s*:\\s*true");
        int tbdCount = TryExtractInt(resultsJson, "tbd_count", out int extractedTbdCount)
            ? extractedTbdCount
            : RegexCount(resultsJson, "\"monitoring\"\\s*:\\s*\"TBD\"") + RegexCount(resultsJson, "\"status\"\\s*:\\s*\"TBD\"");

        return "session_id=" + sessionId
            + " status=" + status
            + " compact=" + compact
            + " chars=" + resultsJson.Length
            + " deviceCount=" + deviceCount
            + " monitoringCount=" + monitoringCount
            + " tbdCount=" + tbdCount
            + " preview=" + TruncateForLog(resultsJson, 500);
    }

    private static string FormatRemoteFailure(string op, string response)
    {
        string detail = string.IsNullOrWhiteSpace(response) ? "(empty response)" : response;
        if (ResponseHasStatus(response, 401) || detail.IndexOf("unauthorized", StringComparison.OrdinalIgnoreCase) >= 0)
            return op + " failed: unauthorized/token rejected. Check the Bluetooth token, expected dev123 for the verified RPi command. Response: " + detail;

        if (detail.IndexOf("Not connected", StringComparison.OrdinalIgnoreCase) >= 0
            || detail.IndexOf("connect failed", StringComparison.OrdinalIgnoreCase) >= 0)
            return op + " failed: Bluetooth RFCOMM is not connected. Check pairing, RPi MAC, gateway command, and permissions. Response: " + detail;

        return op + " failed: " + detail;
    }

    private static bool ResponseHasStatus(string json, int status)
    {
        if (string.IsNullOrEmpty(json))
            return false;

        return RegexStatus(json, status) || json.Contains("status=" + status);
    }

    private static bool RegexStatus(string json, int status)
    {
        return System.Text.RegularExpressions.Regex.IsMatch(
            json,
            "\"status\"\\s*:\\s*" + status.ToString(CultureInfo.InvariantCulture));
    }

    private static int RegexCount(string text, string pattern)
    {
        if (string.IsNullOrEmpty(text))
            return 0;

        return System.Text.RegularExpressions.Regex.Matches(
            text,
            pattern,
            System.Text.RegularExpressions.RegexOptions.IgnoreCase).Count;
    }

    private static string TruncateForLog(string value, int maxChars)
    {
        if (string.IsNullOrEmpty(value) || value.Length <= maxChars)
            return value ?? string.Empty;

        return value.Substring(0, maxChars) + "...";
    }

    private static bool TryExtractString(string json, string fieldName, out string value)
    {
        return RfcommResponse.TryGetStringField(json, fieldName, out value);
    }

    private static bool TryExtractLong(string json, string fieldName, out long value)
    {
        return RfcommResponse.TryGetLongField(json, fieldName, out value);
    }

    private static bool TryExtractInt(string json, string fieldName, out int value)
    {
        value = 0;
        if (!TryExtractLong(json, fieldName, out long longValue))
            return false;

        if (longValue < int.MinValue || longValue > int.MaxValue)
            return false;

        value = (int)longValue;
        return true;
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
