using System;
using System.Collections.Generic;

namespace CamDetect.MultiRoomPrototype
{
    /// <summary>Keeps capture cleanup behind a start that may still be in the native writer.</summary>
    public sealed class MultiRoomCaptureStartBarrier
    {
        private readonly Queue<Action> cleanup = new();
        private string pendingStart;
        public bool WaitingForNativeStart => pendingStart != null;

        public void BeforeNativeStart(string requestId)
        {
            if (string.IsNullOrEmpty(requestId) || pendingStart != null)
                throw new InvalidOperationException("CAPTURE_START_TRANSMISSION_UNRESOLVED");
            pendingStart = requestId;
        }

        public void AfterStartTransmission(Action sendCleanup)
        {
            if (sendCleanup == null) throw new ArgumentNullException(nameof(sendCleanup));
            if (pendingStart == null) sendCleanup();
            else cleanup.Enqueue(sendCleanup);
        }

        public void NativeFrameCompleted(string message)
        {
            string id = null, operation = null;
            foreach (string part in (message ?? "").Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                if (id == null && part.StartsWith("id=", StringComparison.Ordinal)) id = part.Substring(3);
                if (operation == null && part.StartsWith("op=", StringComparison.Ordinal)) operation = part.Substring(3);
            }
            if (operation == "sniffer.start") Complete(id);
        }

        public void WireResponse(string id, string operation, bool hasWireJson)
        {
            // Local timeout/disconnect callbacks carry no wire JSON and prove no send ordering.
            if (hasWireJson && operation == "sniffer.start") Complete(id);
        }

        public void NativeRequestNotQueued(string id) => Complete(id);

        private void Complete(string id)
        {
            if (pendingStart == null || pendingStart != id) return;
            pendingStart = null;
            // No cancellation/deadline removes these actions: late native evidence must still stop capture.
            while (pendingStart == null && cleanup.Count > 0) cleanup.Dequeue()();
        }
    }
}
