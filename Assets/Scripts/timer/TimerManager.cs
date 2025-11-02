using UnityEngine;
using UnityEngine.UI;
using TMPro;
using System;

public class TimerManager : MonoBehaviour
{
    [Header("UI References")]
    [Tooltip("User types the hint-interval here (seconds)")]
    public TMP_InputField intervalInputField;
    [Tooltip("Displays elapsed time as MM:SS")]
    public TextMeshProUGUI timerText;
    [Tooltip("Time remained")]
    public TextMeshProUGUI timeRemainText;
    [Tooltip("Shows hint messages")]
    public TextMeshProUGUI hintText;
    [Tooltip("Start time record")]
    public TextMeshProUGUI starttimeText;
    [Tooltip("Click to start the timer")]
    public Button startButton;
    [Tooltip("Click when done with each hint")]
    public Button finishButton;
    [Header("Experiment Settings")]
    [Tooltip("Delay before the very first hint (seconds)")]
    public float maxCooldown = 300f;
    [Tooltip("Time to wait after final hint, before ending (seconds)")]
    public float experimentEndDelay = 10f;
    [Tooltip("movement tracking reference")]
    [Header("Algorithm Result")]
    public TextMeshProUGUI algoResultText;   // assign a TMP on your UI to see results
    [Tooltip("How often to call the algorithm after each action is finished (seconds)")]
    public float algoPollInterval = 1f;

    private Coroutine algoRoutine;           // internal poller handle

    public MovementTracker moveTracker;

    float hintInterval;      // parsed from user input
    float startTime;         // when Start was pressed
    float nextHintTime;      // next moment to fire a hint
    int hintCount;         // how many hints have fired so far
    bool timerActive;       // overall on/off
    bool waitingForFinish;  // true after hint until user clicks Finish
    void Awake()
    {
        // hook up UI callbacks
        startButton.onClick.AddListener(BeginTimer);
        finishButton.onClick.AddListener(OnFinishHint);
        // initial UI
        timerText.text = "Timer: 00:00";
        hintText.text = "Complete settings and move the User ICON to your Start Position";
        finishButton.interactable = false;
    }
    void BeginTimer()
    {
        // print current time
        var now = DateTime.UtcNow;
        var epoch = DateTime.UnixEpoch; // equivalent to new DateTime(1970,1,1,0,0,DateTimeKind.Utc)
        double secs = (now - epoch).TotalSeconds;
        starttimeText.text = "start: " + secs.ToString("F9");
        Debug.Log(secs.ToString("F9"));

        // parse interval (default to 34s if invalid)
        if (!float.TryParse(intervalInputField.text, out hintInterval) || hintInterval <= 0f)
            hintInterval = 34f;
        startTime = Time.time;
        nextHintTime = startTime + maxCooldown;
        hintCount = 0;
        timerActive = true;
        waitingForFinish = false;
        hintText.text = "";
        finishButton.interactable = false;
        startButton.interactable = false;
    }
    void OnFinishHint()
    {
        if (!timerActive || !waitingForFinish) return;

        waitingForFinish = false;
        finishButton.interactable = false;
        hintText.text = "Waiting for the next Instruction...";

        if (hintCount < 4)
        {
            nextHintTime = Time.time + hintInterval;
        }
        else
        {
            nextHintTime = Time.time + experimentEndDelay;
        }

        // ---- start polling results until the next hint fires ----
        if (algoRoutine != null) StopCoroutine(algoRoutine);
        algoRoutine = StartCoroutine(PollAlgorithmUntilNextHint());
    }

    void Update()
    {
        if (!timerActive) return;
        // --- update the on-screen clock ---
        float elapsed = Time.time - startTime;
        int mins = (int)(elapsed / 60);
        int secs = (int)(elapsed % 60);
        timerText.text = $"Timer: {mins:00}:{secs:00}";
        float remainelapsed = nextHintTime - Time.time;
        if (!waitingForFinish)
        {
            timeRemainText.text = "Time Remain for Next:" + (int)remainelapsed;
        }

        // --- time to fire a hint? ---
        if (!waitingForFinish && Time.time >= nextHintTime)
        {
            if (hintCount < 4)
            {
                hintCount++;
                waitingForFinish = true;
                finishButton.interactable = true;
                hintText.text = $"It's time to do Action#{hintCount}! Click Finish action after exit the room.";
                timeRemainText.text = "Time Remain for Next:";

                // stop polling while the action is in progress
                if (algoRoutine != null) { StopCoroutine(algoRoutine); algoRoutine = null; }
            }
            else
            {
                EndExperiment();
            }
        }

    }
    void EndExperiment()
    {
        timerActive = false;
        hintText.text = "Experiment ended.";
        finishButton.interactable = false;
        moveTracker.EndExperiment();

        if (algoRoutine != null) { StopCoroutine(algoRoutine); algoRoutine = null; }
        // startButton.interactable = true;
    }


    // for calling the algorithm 
    private System.Collections.IEnumerator PollAlgorithmUntilNextHint()
    {
        // Poll while the timer is active and we are between actions
        while (timerActive && !waitingForFinish)
        {
            if (moveTracker != null)
            {
                string resultJson = moveTracker.RunAlgorithmTwoFromCurrentData_NoTrim();
                if (algoResultText) algoResultText.text = resultJson;
                // (Optional) also log:
                // Debug.Log("[Algo2] " + resultJson);
            }
            yield return new WaitForSeconds(Mathf.Max(0.05f, algoPollInterval));
        }
        algoRoutine = null; // mark stopped
    }

}