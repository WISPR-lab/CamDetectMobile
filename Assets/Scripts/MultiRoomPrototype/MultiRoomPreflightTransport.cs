using System;
using System.Collections;

namespace CamDetect.MultiRoomPrototype
{
    public interface IMultiRoomPreflightDiagnostics
    {
        MultiRoomPreflightEvidence Evidence { get; }
        int ServiceInvocationCount { get; }
        bool DevelopmentFailureForced { get; }
    }

    /// <summary>Lowest hardware boundary for the real production preflight state machine.</summary>
    public interface IMultiRoomPreflightTransport
    {
        bool Configured { get; }
        bool HasBluetoothSupport { get; }
        bool HasRequiredPermissions { get; }
        string ServiceUuid { get; }
        event Action<string> Disconnected;
        IEnumerator EnsureConnected(Action<bool, string> completed);
        IEnumerator ServerInfo(Action<string> requestCreated, Action<MultiRoomPreflightReply> completed);
        IEnumerator SnifferStatus(Action<string> requestCreated, Action<MultiRoomPreflightReply> completed);
    }

    public sealed class MultiRoomPreflightReply
    {
        public readonly bool Ok;
        public readonly string Body;
        public readonly string ResponseId;
        public readonly string Operation;
        public MultiRoomPreflightReply(bool ok, string body, string responseId, string operation)
        { Ok = ok; Body = body; ResponseId = responseId; Operation = operation; }
    }

    public sealed class MultiRoomPreflightEvidence
    {
        public int Generation { get; set; }
        public string ServerInfoRequestId { get; set; } = "";
        public string ServerInfoResponseId { get; set; } = "";
        public string SnifferStatusRequestId { get; set; } = "";
        public string SnifferStatusResponseId { get; set; } = "";
        public bool ProtocolV2Supported { get; set; }
        public bool CheckpointsSupported { get; set; }
        public bool CaptureWithoutAnalysisSupported { get; set; }
        public bool CaptureOnly { get; set; }
        public bool AnalyzedStudySupported { get; set; }
        public string Service { get; set; } = "";
        public string Uuid { get; set; } = "";
        public string Protocol { get; set; } = "";
        public double RoundTripMilliseconds { get; set; }
        public string LastVerifiedUtc { get; set; } = "";
        public MultiRoomPreflightEvidence Snapshot() => (MultiRoomPreflightEvidence)MemberwiseClone();
    }
}
