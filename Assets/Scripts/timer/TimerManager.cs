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
        public string method_condition;
        public string source_id;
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
    public float endPadding = CamDetect.MultiRoomPrototype.StudyCheckpointTiming.PhaseEndDelaySeconds;
    public float postActionAlgoDelay = CamDetect.MultiRoomPrototype.StudyCheckpointTiming.PostActionDelaySeconds;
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
    public bool blockExperimentForAnalysisResults = false;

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
    private bool analysisPending;
    private bool resultsPending;
    private bool analysisDirty;
    private bool latestUploadNeedsAnalysis;
    private string latestAnalyzedSessionId;
    private int latestAnalyzedUploadCount;
    private int latestUploadedUploadCount;
    private string latestUploadedPairId;
    private string latestResultsJson;

    private Coroutine afterActionCheckCo;
    private Coroutine beginTimerCo;
    private Coroutine backgroundAnalysisCo;
    private IActionCompletionNotifier subscribedCompletionNotifier;

    // prevent overlapping remote requests
    private bool _remoteBusy;
    private float _algoRunT0 = -1f;

    public bool IsExperimentActive => timerActive || beginTimerCo != null;
    public bool IsWaitingForActionCompletion => timerActive && waitingForFinish;
    public int CurrentActionIndex => waitingForFinish ? actionCountInPhase + 1 : actionCountInPhase;


    void Awake()
    {
        if (string.IsNullOrWhiteSpace(sniffingInterface))
            sniffingInterface = "wlan1";

        startButton.onClick.AddListener(BeginTimer);
        finishButton.onClick.AddListener(OnFinishAction);

        timerText.text = "Timer: 00:00";
        hintText.text = GetPreparationHint();
        finishButton.interactable = false;

        SubscribeToActionSourceCompletion();

        MonitoringSharedState.OnChanged += RefreshMonitoringUI;
    }

    private void OnDestroy()
    {
        UnsubscribeFromActionSourceCompletion();
        MonitoringSharedState.OnChanged -= RefreshMonitoringUI;
        if (backgroundAnalysisCo != null)
        {
            StopCoroutine(backgroundAnalysisCo);
            backgroundAnalysisCo = null;
        }
    }

    public bool ConfigureActionSignalSource(ActionSignalSourceBase source)
    {
        if (IsExperimentActive)
        {
            Debug.LogWarning("[Timer] Cannot switch action-counting method during an active experiment.");
            return false;
        }

        UnsubscribeFromActionSourceCompletion();
        actionSignalSource = source;
        SubscribeToActionSourceCompletion();
        RefreshActionSourceHint();

        string sourcePath = source ? GetTransformPath(source.transform) : "(none)";
        Debug.Log($"[Timer] Configured action source source_id={(source ? source.SourceId : "(none)")} method={(source ? source.MethodCondition : "(none)")} object_path={sourcePath}");
        return source != null;
    }

    public void RefreshActionSourceHint()
    {
        if (!timerActive && hintText)
            hintText.text = GetPreparationHint();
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
        if (backgroundAnalysisCo != null)
        {
            StopCoroutine(backgroundAnalysisCo);
            backgroundAnalysisCo = null;
        }
        ResetAnalysisQueueState();

        hintText.text = "";
        finishButton.interactable = false;
        startButton.interactable = false;

        // Validate the selected local source before Bluetooth health/connect work and,
        // critically, before session.create or sniffer.start can be requested.
        if (!actionSignalSource)
        {
            FailBeginPreflight("Assign an action signal source before starting the experiment.");
            yield break;
        }

        if (actionSignalSource is IActionSignalSourcePreflight sourcePreflight &&
            !sourcePreflight.TryValidateReady(out string sourceError))
        {
            FailBeginPreflight(sourceError);
            yield break;
        }

        Debug.Log($"[Timer] Start preflight method={actionSignalSource.MethodCondition} source_id={actionSignalSource.SourceId} object_path={GetTransformPath(actionSignalSource.transform)}");

        if (!HasConfiguredServerTransport(out string transportError))
        {
            FailBeginPreflight(transportError);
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
            FailBeginPreflight(preflightMsg);
            yield break;
        }

        // Start local action tracking and server-side sniffing together.
        actionSignalSource.BeginTracking();
        if (!actionSignalSource.IsTracking)
        {
            FailBeginPreflight("The selected action signal source could not start. Check its setup.");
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
        analysisDirty = false;
        latestUploadNeedsAnalysis = false;
        _remoteBusy = false;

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
        CompleteCurrentAction("finish_button");
    }

    private void HandleActionCompletedBySource()
    {
        CompleteCurrentAction("source");
    }

    private void CompleteCurrentAction(string completionOrigin)
    {
        if (!timerActive || !waitingForFinish) return;

        waitingForFinish = false;
        finishButton.interactable = false;
        hintText.text = "Waiting for the next Instruction...";

        if (actionSignalSource is IActionWindowController windowController)
            windowController.OnActionWindowClosed();

        actionCountInPhase++;
        Debug.Log($"[Timer] Action completed origin={completionOrigin} method={actionSignalSource.MethodCondition} source_id={actionSignalSource.SourceId} phase={phaseIndex + 1} action={actionCountInPhase}");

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

        bool blockForResults = ShouldBlockExperimentForAnalysisResults();
        if (blockForResults)
            AlgoBegin("[post-action]");
        yield return StartCoroutine(RunRemoteAnalysisCoroutine(
            tag: "post-action",
            onDone: (resultJson) => { contDecision = DecideContinueWithLatestResults("post-action", resultJson); },
            onErr: (ex) => { err = ex; }
        ));
        if (blockForResults)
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
        int nextActionIndex = actionCountInPhase + 1;

        if (actionSignalSource is IActionWindowController windowController)
            windowController.OnActionPrompted(nextActionIndex);

        // NFC's second valid tag tap is the sole normal completion action. Keeping
        // Finish disabled prevents a premature button press from truncating signal=1.
        // AR+Button retains the existing Finish behavior unchanged.
        finishButton.interactable = actionSignalSource == null || !actionSignalSource.UsesSourceDrivenCompletion;
        hintText.text = actionSignalSource ? actionSignalSource.BuildActionPrompt(nextActionIndex)
                                           : $"It's time to do Action#{nextActionIndex}! Press Finish after completing the action.";
        timeRemainText.text = "Time Remain for Next:";
    }

    private string GetPreparationHint()
    {
        return actionSignalSource ? actionSignalSource.PreparationHint
                                  : "Complete the setup and get ready to start.";
    }

    private void FailBeginPreflight(string message)
    {
        string safeMessage = string.IsNullOrWhiteSpace(message)
            ? "Experiment preflight failed. Check action and server setup."
            : message;
        startButton.interactable = true;
        hintText.text = safeMessage;
        Debug.LogError("[Timer] " + safeMessage);
        beginTimerCo = null;
    }

    private void SubscribeToActionSourceCompletion()
    {
        UnsubscribeFromActionSourceCompletion();
        subscribedCompletionNotifier = actionSignalSource as IActionCompletionNotifier;
        if (subscribedCompletionNotifier != null)
            subscribedCompletionNotifier.OnActionCompleted += HandleActionCompletedBySource;
    }

    private void UnsubscribeFromActionSourceCompletion()
    {
        if (subscribedCompletionNotifier != null)
            subscribedCompletionNotifier.OnActionCompleted -= HandleActionCompletedBySource;

        subscribedCompletionNotifier = null;
    }

    private static string GetTransformPath(Transform target)
    {
        if (!target) return "(none)";

        var names = new List<string>();
        for (Transform current = target; current != null; current = current.parent)
            names.Add(current.name);
        names.Reverse();
        return string.Join("/", names);
    }

    private IEnumerator PhaseEndDecisionCoroutine()
    {
        bool blockForResults = ShouldBlockExperimentForAnalysisResults();
        hintText.text = blockForResults
            ? ((phaseIndex == 0)
                ? "Evaluating results. Please wait..."
                : "Phase complete. Evaluating whether to continue...")
            : "Phase complete. Uploading action signal...";

        // Avoid overlapping calls
        if (_remoteBusy)
        {
            // If busy, just wait until it finishes then proceed with same logic
            while (_remoteBusy) yield return null;
        }

        bool? contDecision = null;
        Exception err = null;

        if (blockForResults)
            AlgoBegin("[phase-end]");
        yield return StartCoroutine(RunRemoteAnalysisCoroutine(
            tag: "phase-end",
            onDone: (resultJson) => { contDecision = DecideContinueWithLatestResults("phase-end", resultJson); },
            onErr: (ex) => { err = ex; }
        ));
        if (blockForResults)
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
            filename = "action.bin",
            method_condition = actionSignalSource.MethodCondition,
            source_id = actionSignalSource.SourceId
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

        string uploadPairId = TryExtractString(uploadMsg, "pair_id", out string pairFromUpload) ? pairFromUpload : "(unknown)";
        latestUploadedUploadCount += 1;
        latestUploadedPairId = uploadPairId;
        Debug.Log("[Timer] Upload complete"
            + " transport=" + serverTransportMode
            + " session_id=" + currentSessionId
            + " pair_id=" + uploadPairId
            + " upload_count=" + latestUploadedUploadCount
            + " action_bytes=" + (actionBin == null ? 0 : actionBin.Length)
            + " elapsed_experiment_seconds=" + GetExperimentElapsedSeconds().ToString("0.000", CultureInfo.InvariantCulture)
            + " response=" + SummarizeRemoteMessage(uploadMsg));

        int uploadCountForAnalysis = latestUploadedUploadCount;

        if (ShouldBlockExperimentForAnalysisResults())
        {
            bool cycleOk = false;
            string cycleMsg = "";
            yield return RunAnalyzeResultsCycleCoroutine(
                currentSessionId,
                tag,
                uploadCountForAnalysis,
                uploadPairId,
                background: false,
                dirtyAtStart: false,
                cb: (ok, msg) =>
                {
                    cycleOk = ok;
                    cycleMsg = msg;
                });

            if (!cycleOk)
            {
                _remoteBusy = false;
                onErr?.Invoke(new Exception(cycleMsg));
                yield break;
            }

            _remoteBusy = false;
            Debug.Log("[Timer] Before deciding next round using fresh blocking results. resultSummary="
                + SummarizeResultsJsonForLog(cycleMsg));
            onDone?.Invoke(cycleMsg);
            yield break;
        }

        _remoteBusy = false;
        QueueAnalyzeResultsAfterUpload(tag, currentSessionId, uploadCountForAnalysis, uploadPairId);
        Debug.Log("[Timer] Analysis still pending; continuing with previous result state."
            + " tag=" + tag
            + " upload_count=" + uploadCountForAnalysis
            + " latest_analyzed_upload_count=" + latestAnalyzedUploadCount
            + " analysisPending=" + analysisPending
            + " resultsPending=" + resultsPending
            + " analysisDirty=" + analysisDirty);
        onDone?.Invoke(latestResultsJson);
    }

    private void QueueAnalyzeResultsAfterUpload(string tag, string sessionId, int uploadCount, string pairId)
    {
        latestUploadNeedsAnalysis = true;

        if (analysisPending || resultsPending || backgroundAnalysisCo != null)
        {
            analysisDirty = true;
            Debug.Log("[Timer] Background analysis already pending; marked dirty for latest upload."
                + " session_id=" + (sessionId ?? "(none)")
                + " pair_id=" + (pairId ?? "(unknown)")
                + " upload_count=" + uploadCount
                + " analysisPending=" + analysisPending
                + " resultsPending=" + resultsPending);
            SetAnalysisStatus("Analysis pending...");
            return;
        }

        Debug.Log("[Timer] Queueing background analysis/results"
            + " session_id=" + (sessionId ?? "(none)")
            + " pair_id=" + (pairId ?? "(unknown)")
            + " upload_count=" + uploadCount
            + " tag=" + tag);
        backgroundAnalysisCo = StartCoroutine(BackgroundAnalyzeResultsLoopCoroutine(tag));
    }

    private IEnumerator BackgroundAnalyzeResultsLoopCoroutine(string initialTag)
    {
        string tag = initialTag;
        while (latestUploadNeedsAnalysis || analysisDirty)
        {
            string sessionId = currentSessionId;
            int uploadCount = latestUploadedUploadCount;
            string pairId = latestUploadedPairId;
            bool dirtyAtStart = analysisDirty;
            latestUploadNeedsAnalysis = false;
            analysisDirty = false;

            bool cycleOk = false;
            string cycleMsg = "";
            yield return RunAnalyzeResultsCycleCoroutine(
                sessionId,
                tag,
                uploadCount,
                pairId,
                background: true,
                dirtyAtStart: dirtyAtStart,
                cb: (ok, msg) =>
                {
                    cycleOk = ok;
                    cycleMsg = msg;
                });

            Debug.Log("[Timer] Background analysis cycle finished"
                + " ok=" + cycleOk
                + " dirty_at_start=" + dirtyAtStart
                + " dirty_now=" + analysisDirty
                + " latestUploadNeedsAnalysis=" + latestUploadNeedsAnalysis
                + " upload_count=" + uploadCount
                + " result=" + (cycleOk ? SummarizeResultsJsonForLog(cycleMsg) : TruncateForLog(cycleMsg, 800)));

            if (!cycleOk && !analysisDirty && !latestUploadNeedsAnalysis)
            {
                break;
            }

            tag = "dirty-refresh";
            yield return null;
        }

        backgroundAnalysisCo = null;
        if (!analysisPending && !resultsPending && !analysisDirty && !latestUploadNeedsAnalysis && !string.IsNullOrEmpty(latestResultsJson))
        {
            SetAnalysisStatus("Latest results: " + SummarizeResultsCountsForStatus(latestResultsJson));
        }
    }

    private IEnumerator RunAnalyzeResultsCycleCoroutine(
        string sessionId,
        string tag,
        int uploadCount,
        string pairId,
        bool background,
        bool dirtyAtStart,
        Action<bool, string> cb)
    {
        if (string.IsNullOrEmpty(sessionId))
        {
            string error = "session.analyze skipped because session id is empty.";
            Debug.LogError("[Timer] " + error);
            cb?.Invoke(false, error);
            yield break;
        }

        analysisPending = true;
        resultsPending = false;
        SetAnalysisStatus("Analysis pending...");
        float analyzeStart = Time.realtimeSinceStartup;
        Debug.Log("[Timer] " + (background ? "Background " : "") + "session.analyze start"
            + " transport=" + serverTransportMode
            + " session_id=" + sessionId
            + " pair_id=" + (pairId ?? "(unknown)")
            + " upload_count=" + uploadCount
            + " dirty_at_start=" + dirtyAtStart
            + " dirty_now=" + analysisDirty
            + " timeoutSeconds=" + GetAnalyzeTimeoutSecondsForLog());

        bool analyzeOk = false;
        string analyzeMsg = "";
        yield return RemoteAnalyze(sessionId, (ok, msg) =>
        {
            analyzeOk = ok;
            analyzeMsg = msg;
        });

        float analyzeSeconds = Time.realtimeSinceStartup - analyzeStart;
        Debug.Log("[Timer] " + (background ? "Background " : "") + "session.analyze complete"
            + " durationSeconds=" + analyzeSeconds.ToString("0.000", CultureInfo.InvariantCulture)
            + " ok=" + analyzeOk
            + " response=" + SummarizeRemoteMessage(analyzeMsg));

        analysisPending = false;
        if (!analyzeOk)
        {
            resultsPending = false;
            string error = FormatRemoteFailure("session.analyze", analyzeMsg);
            Debug.LogError("[Timer] " + error);
            SetAnalysisStatus("Analysis error");
            cb?.Invoke(false, error);
            yield break;
        }

        resultsPending = true;
        float resultsStart = Time.realtimeSinceStartup;
        float resultsTimeoutSec = GetResultsTimeoutSecondsForLog();
        Debug.Log("[Timer] " + (background ? "Background " : "") + "session.results start"
            + " transport=" + serverTransportMode
            + " session_id=" + sessionId
            + " pair_id=" + (pairId ?? "(unknown)")
            + " upload_count=" + uploadCount
            + " timeoutSeconds=" + resultsTimeoutSec
            + " pollIntervalSeconds=" + algoPollInterval);

        bool resOk = false;
        string resMsg = "";
        yield return RemotePollResultsUntilReady(
            sessionId,
            timeoutSec: resultsTimeoutSec,
            pollIntervalSec: algoPollInterval,
            cb: (ok, msg) => { resOk = ok; resMsg = msg; }
        );

        float resultsSeconds = Time.realtimeSinceStartup - resultsStart;
        resultsPending = false;
        Debug.Log("[Timer] " + (background ? "Background " : "") + "session.results complete"
            + " durationSeconds=" + resultsSeconds.ToString("0.000", CultureInfo.InvariantCulture)
            + " ok=" + resOk
            + " summary=" + SummarizeResultsJsonForLog(resMsg));

        if (!resOk)
        {
            string error = FormatRemoteFailure("session.results", resMsg);
            Debug.LogError("[Timer] " + error);
            SetAnalysisStatus("Results error");
            cb?.Invoke(false, error);
            yield break;
        }

        bool parsed = TryUpdateSharedMacStateFromResultsJson(resMsg, out var parseErr);
        if (!parsed)
        {
            string error = "Failed to parse results JSON: " + parseErr;
            Debug.LogError("[Timer] " + error);
            SetAnalysisStatus("Results parse error");
            cb?.Invoke(false, error);
            yield break;
        }

        latestResultsJson = resMsg;
        latestAnalyzedSessionId = sessionId;
        latestAnalyzedUploadCount = uploadCount;
        string statusSummary = SummarizeResultsCountsForStatus(resMsg);
        Debug.Log("[Timer] MonitoringSharedState updated from session.results"
            + " session_id=" + sessionId
            + " pair_id=" + (pairId ?? "(unknown)")
            + " upload_count=" + uploadCount
            + " " + statusSummary);
        SetAnalysisStatus("Latest results: " + statusSummary);
        cb?.Invoke(true, resMsg);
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

    private bool ShouldBlockExperimentForAnalysisResults()
    {
        if (serverTransportMode == ServerTransportMode.BluetoothRfcomm)
            return blockExperimentForAnalysisResults;

        return true;
    }

    private bool DecideContinueWithLatestResults(string tag, string resultJson)
    {
        bool pending = analysisPending || resultsPending || analysisDirty || latestUploadNeedsAnalysis || backgroundAnalysisCo != null;
        bool freshForLatestUpload = latestAnalyzedUploadCount >= latestUploadedUploadCount
            && !string.IsNullOrEmpty(latestResultsJson)
            && !pending;

        if (!freshForLatestUpload)
        {
            Debug.Log("[Timer] Analysis still pending; continuing with previous result state."
                + " tag=" + tag
                + " upload_count=" + latestUploadedUploadCount
                + " latest_analyzed_upload_count=" + latestAnalyzedUploadCount
                + " analysisPending=" + analysisPending
                + " resultsPending=" + resultsPending
                + " analysisDirty=" + analysisDirty
                + " latestUploadNeedsAnalysis=" + latestUploadNeedsAnalysis);
            if (pending)
                SetAnalysisStatus("Analysis pending...");
        }
        else
        {
            Debug.Log("[Timer] Timer decision using fresh results"
                + " tag=" + tag
                + " session_id=" + (latestAnalyzedSessionId ?? "(none)")
                + " upload_count=" + latestAnalyzedUploadCount
                + " " + SummarizeResultsCountsForStatus(latestResultsJson));
        }

        return IsExperimentContinue(string.IsNullOrEmpty(resultJson) ? latestResultsJson : resultJson);
    }

    private void ResetAnalysisQueueState()
    {
        analysisPending = false;
        resultsPending = false;
        analysisDirty = false;
        latestUploadNeedsAnalysis = false;
        latestAnalyzedSessionId = null;
        latestAnalyzedUploadCount = 0;
        latestUploadedUploadCount = 0;
        latestUploadedPairId = null;
        latestResultsJson = null;
        _remoteBusy = false;
        _algoRunT0 = -1f;
    }

    private void SetAnalysisStatus(string status)
    {
        if (algoStatusText)
            algoStatusText.text = status ?? string.Empty;
    }

    private float GetExperimentElapsedSeconds()
    {
        if (startTime <= 0f)
            return 0f;

        return Mathf.Max(0f, Time.time - startTime);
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

    private static string SummarizeResultsCountsForStatus(string resultsJson)
    {
        if (string.IsNullOrWhiteSpace(resultsJson))
            return "device_count=0 monitoring=0 tbd=0 chars=0";

        int deviceCount = TryExtractInt(resultsJson, "device_count", out int extractedDeviceCount)
            ? extractedDeviceCount
            : RegexCount(resultsJson, "\"device_id\"\\s*:");
        int monitoringCount = TryExtractInt(resultsJson, "monitoring_count", out int extractedMonitoringCount)
            ? extractedMonitoringCount
            : RegexCount(resultsJson, "\"monitoring\"\\s*:\\s*\"Monitoring\"") + RegexCount(resultsJson, "\"monitoring\"\\s*:\\s*true");
        int tbdCount = TryExtractInt(resultsJson, "tbd_count", out int extractedTbdCount)
            ? extractedTbdCount
            : RegexCount(resultsJson, "\"monitoring\"\\s*:\\s*\"TBD\"") + RegexCount(resultsJson, "\"status\"\\s*:\\s*\"TBD\"");
        bool compact = RegexCount(resultsJson, "\"compact\"\\s*:\\s*true") > 0;

        return "device_count=" + deviceCount
            + " monitoring=" + monitoringCount
            + " tbd=" + tbdCount
            + " compact=" + compact
            + " chars=" + resultsJson.Length;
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
