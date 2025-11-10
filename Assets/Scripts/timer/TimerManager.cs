using UnityEngine;
using UnityEngine.UI;
using TMPro;
using System.Collections;
using System;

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
    [Tooltip("Delay (sec) before the very first hint in each phase")]
    public float maxCooldown = 300f;
    [Tooltip("Padding (sec) after the 4th action in a phase")]
    public float endPadding = 10f;
    [Tooltip("Extra delay (sec) after each action finish to call RunAlgoRealNow in phase >= 2")]
    public float postActionAlgoDelay = 10f;

    [Tooltip("How often to poll result between actions (not used in new state machine, kept for future)")]
    public float algoPollInterval = 1f;

    [Header("Trackers")]
    public MovementTracker moveTracker;

    [Header("Debugging")]
    public TextMeshProUGUI algoStatusText;
    // Private runtime
    private float _algoRunT0 = -1f;

    // ---- Runtime state ----
    private bool timerActive;
    private bool waitingForFinish;       // true: an action (hint) has been fired; waiting for "Finish"
    private bool phaseDecisionPending;   // true: we finished endPadding and are evaluating continuation
    private int phaseIndex;             // 0 = first phase, then 1, 2, ...
    private int actionCountInPhase;     // 0..4
    private float currentHintInterval;   // doubles each phase
    private float startTime;             // wall clock for UI
    private float nextEventTime;         // next time to fire hint or complete endPadding

    private Coroutine afterActionCheckCo;   // one-shot check after each action in phase >= 1

    void Awake()
    {
        startButton.onClick.AddListener(BeginTimer);
        finishButton.onClick.AddListener(OnFinishAction);

        timerText.text = "Timer: 00:00";
        hintText.text = "Complete settings and move the User ICON to your Start Position";
        finishButton.interactable = false;
    }

    // ------------------ Public placeholder you will implement later ------------------
    // Decide whether to continue based on result JSON
    private bool IsExperimentContinue(string resultJson)
    {
        // TODO: replace with your real logic.
        // For now, always continue.
        return true;
    }

    // ------------------ Lifecycle control ------------------
    private void BeginTimer()
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        //starttimeText.text = "start: " + now.ToString();
        //Debug.Log($"[Timer] Start @ {now}");

        // parse initial hint interval (default 34s)
        if (!float.TryParse(intervalInputField.text, out currentHintInterval) || currentHintInterval <= 0f)
            currentHintInterval = 34f;

        // init phase 0
        phaseIndex = 0;
        actionCountInPhase = 0;
        timerActive = true;
        waitingForFinish = false;
        phaseDecisionPending = false;

        startTime = Time.time;
        nextEventTime = startTime + maxCooldown;  // first hint after cooldown in phase 0

        hintText.text = "";
        finishButton.interactable = false;
        startButton.interactable = false;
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

        if (moveTracker) moveTracker.EndExperiment();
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
            // Schedule next action inside the phase
            nextEventTime = Time.time + currentHintInterval;

            // For phase 1+ (i.e., phaseIndex >= 1), trigger the post-action check
            if (phaseIndex >= 1)
            {
                if (afterActionCheckCo != null) StopCoroutine(afterActionCheckCo);
                afterActionCheckCo = StartCoroutine(AfterActionCheckCoroutine(postActionAlgoDelay));
            }
        }
        else
        {
            // 4 actions done -> schedule end padding
            nextEventTime = Time.time + endPadding;
        }
    }

    private IEnumerator AfterActionCheckCoroutine(float delaySec)
    {
        yield return new WaitForSeconds(Mathf.Max(0f, delaySec));
        if (!timerActive) yield break;

        //bool? contDecision = null;
        //Exception err = null;

        //// mark start
        //AlgoBegin("[post-action]");

        //yield return StartCoroutine(moveTracker.RunAlgoRealNowAsync(
        //    useOneSecondStream: true,
        //    autoFinalizeCapture: false,
        //    saveInputs: false,
        //    saveResult: false,
        //    alsoCopyToDownloads: false,
        //    onComplete: (result) => { contDecision = IsExperimentContinue(result); },
        //    onError: (ex) => { err = ex; }
        //));

        //if (err != null)
        //{
        //    AlgoEnd("[post-action]", ok: false);
        //    hintText.text = "Algo error: " + err.Message;
        //    Debug.LogError(err);
        //    yield break;
        //}

        //// mark done
        //AlgoEnd("[post-action]");

        //if (contDecision == false)
        //{
        //    EndExperiment();
        //    yield break;
        //}

        afterActionCheckCo = null;
    }



    // ------------------ Update loop (phase state machine) ------------------
    void Update()
    {
        if (!timerActive) return;

        // clock
        float elapsed = Time.time - startTime;
        timerText.text = $"Timer: {(int)(elapsed / 60):00}:{(int)(elapsed % 60):00}";

        // if we're between actions, show time remaining
        if (!waitingForFinish && !phaseDecisionPending)
        {
            float remain = nextEventTime - Time.time;
            if (remain < 0f) remain = 0f;
            timeRemainText.text = "Time Remain for Next: " + (int)remain;
        }

        // Block hint firing while we are deciding whether to start next phase
        if (phaseDecisionPending) return;

        // Time to fire next event?
        if (Time.time >= nextEventTime)
        {
            if (actionCountInPhase < 4)
            {
                // Fire next hint
                FireHint();
            }
            else
            {
                // We completed all 4 actions and reached endPadding timeout ¡ú phase end decision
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
        timeRemainText.text = "Time Remain for Next:"; // clear

        // Next event is controlled by user pressing "Finish"
        // (OnFinishAction will reschedule nextEventTime)
    }

    private IEnumerator PhaseEndDecisionCoroutine()
    {
        hintText.text = (phaseIndex == 0)
            ? "Evaluating results. Please wait..."
            : "Phase complete. Evaluating whether to continue...";

        // block out the calling and replace it with the clicking one
        //bool? contDecision = null;
        //Exception err = null;

        //// mark start
        //AlgoBegin("[phase-end]");

        //yield return StartCoroutine(moveTracker.RunAlgoRealNowAsync(
        //    useOneSecondStream: true,
        //    autoFinalizeCapture: false,
        //    saveInputs: true,     // optional
        //    saveResult: true,     // optional
        //    alsoCopyToDownloads: false,
        //    onComplete: (result) => { contDecision = IsExperimentContinue(result); },
        //    onError: (ex) => { err = ex; }
        //));

        //if (err != null)
        //{
        //    AlgoEnd("[phase-end]", ok: false);
        //    hintText.text = "Algo error: " + err.Message;
        //    Debug.LogError(err);
        //    phaseDecisionPending = false;
        //    yield break;
        //}

        //// mark done
        //AlgoEnd("[phase-end]");

        //if (contDecision == false)
        //{
        //    EndExperiment();
        //    yield break;
        //}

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
        yield break;
    }


    private void AlgoBegin(string tag)
    {
        _algoRunT0 = Time.realtimeSinceStartup;
        if (algoStatusText) algoStatusText.text = $"Algo running¡­ {tag}";
    }

    private void AlgoEnd(string tag, bool ok = true)
    {
        float dt = (_algoRunT0 > 0f) ? (Time.realtimeSinceStartup - _algoRunT0) : 0f;
        if (algoStatusText)
            algoStatusText.text = ok ? $"Algo done in {dt:0.000}s {tag}"
                                     : $"Algo error after {dt:0.000}s {tag}";
        _algoRunT0 = -1f;
    }


}
