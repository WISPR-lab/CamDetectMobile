using UnityEngine;
using UnityEngine.UI;
using TMPro;
public class TimerManager : MonoBehaviour
{
    [Header("UI References")]
    [Tooltip("User types the hint-interval here (seconds)")]
    public TMP_InputField intervalInputField;
    [Tooltip("Displays elapsed time as MM:SS")]
    public TextMeshProUGUI timerText;
    [Tooltip("Shows the do action message when interval is reached")]
    public TextMeshProUGUI hintText;
    [Tooltip("Click to start the timer")]
    public Button startButton;
    [Tooltip("Click when you're done with the action")]
    public Button finishButton;
    float hintInterval;      // user-defined interval
    float startTime;         // when timer began
    float nextHintTime;      // when to fire the next hint
    bool running = false;
    bool waiting = false;
    void Awake()
    {
        // wire up button callbacks
        startButton.onClick.AddListener(BeginTimer);
        finishButton.onClick.AddListener(OnFinishAction);
        // initial UI state
        timerText.text = "00:00";
        hintText.text = "";
        finishButton.interactable = false;
    }
    void BeginTimer()
    {
        // parse interval, default to 34s on failure
        if (!float.TryParse(intervalInputField.text, out hintInterval) || hintInterval <= 0f)
            hintInterval = 34f;
        startTime = Time.time;
        nextHintTime = startTime + hintInterval;
        running = true;
        waiting = false;
        hintText.text = "";
        finishButton.interactable = false;
    }
    void OnFinishAction()
    {
        if (!running || !waiting) return;
        // schedule next hint
        nextHintTime = Time.time + hintInterval;
        waiting = false;
        hintText.text = "";
        finishButton.interactable = false;
    }
    void Update()
    {
        if (!running) return;
        // update elapsed-time display
        float elapsed = Time.time - startTime;
        int mins = (int)(elapsed / 60);
        int secs = (int)(elapsed % 60);
        timerText.text = $"{mins:00}:{secs:00}";
        // check if it's time to hint
        if (!waiting && Time.time >= nextHintTime)
        {
            waiting = true;
            hintText.text = $"Interval reached! Please click enter the room and click Finish Action after finishing.";
            finishButton.interactable = true;
        }
    }
}