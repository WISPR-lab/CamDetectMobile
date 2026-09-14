using System;
using System.IO;
using CamDetect.MultiRoomPrototype;
using UnityEngine;

/// <summary>Production-only binding to the existing RFCOMM client and private app storage.</summary>
public sealed class MultiRoomProductionSessionService : MonoBehaviour, IMultiRoomCaptureSessionService
{
    [SerializeField] private BluetoothMonitorServerClient serverClient;
    private MultiRoomCaptureSession session;
    public MultiRoomCaptureSession Session
    {
        get
        {
            if (session?.Phase == CapturePhase.Archived)
            {
                session = session.CreateFreshSession();
                session.Diagnostic += message => Debug.Log("[MultiRoomCapture] " + message);
            }
            if (session == null)
            {
                if (serverClient == null) serverClient = GetComponent<BluetoothMonitorServerClient>();
                if (serverClient == null) throw new InvalidOperationException("CAPTURE_TRANSPORT_MISSING");
                session = new MultiRoomCaptureSession(new Transport(this, serverClient),
                    new AtomicCaptureOutbox(Path.Combine(Application.persistentDataPath, "multiroom-capture-v2", "outbox.json")),
                    () => Time.realtimeSinceStartupAsDouble, () => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
                session.Diagnostic += message => Debug.Log("[MultiRoomCapture] " + message);
            }
            return session;
        }
    }
#if UNITY_EDITOR
    public void ConfigureHardwareForTests(IMultiRoomCaptureTransport transport, ICaptureOutbox outbox, Func<double> clock, Func<long> utc)
    { session = new MultiRoomCaptureSession(transport, outbox, clock, utc); }
#endif
    // The authoritative coordinator supplies the frozen setup and the local schedule.
    // Legacy scalar methods are deliberately unavailable through this implementation.
    public void StartSession(MultiRoomPrototypeState state) => throw new InvalidOperationException("Use the capture stage startup transaction.");
    public void StartCapture(MultiRoomPrototypeState state) => throw new InvalidOperationException("Capture belongs to the startup transaction.");
    public void StopCapture(MultiRoomPrototypeState state) => Session.Finish(true);
    public void StopOrFinalizeSession(MultiRoomPrototypeState state) => Session.Finish(true);
    private sealed class Transport : IMultiRoomCaptureTransport
    {
        private readonly MultiRoomProductionSessionService owner;
        private readonly BluetoothMonitorServerClient server;
        private Coroutine current;
        public Transport(MultiRoomProductionSessionService owner, BluetoothMonitorServerClient server) { this.owner = owner; this.server = server; }
        public void Send(CaptureWireRequest request, Action<string> response)
        { current = owner.StartCoroutine(server.SendCaptureValidationRequest(request, response)); }
        public void SendCleanup(CaptureWireRequest request, Action<string> response) => server.SendCaptureCleanupRequest(request, response);
        public void Cancel() { if (current != null) owner.StopCoroutine(current); current = null; }
    }
}
