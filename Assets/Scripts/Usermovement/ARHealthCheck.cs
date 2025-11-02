using UnityEngine;
using UnityEngine.XR.ARFoundation;

public class ARHealthCheck : MonoBehaviour
{
    public Camera arCamera; // leave empty to use Camera.main
    void Awake() { if (arCamera == null) arCamera = Camera.main; }

    void Update()
    {
        var p = arCamera ? arCamera.transform.position : Vector3.zero;
        Debug.Log($"ARSession.state={ARSession.state}  camPos={p}");
        // Expect ARSessionState.SessionTracking and changing camPos when working.
    }
}
