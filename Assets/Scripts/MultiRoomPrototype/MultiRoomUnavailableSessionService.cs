using System;
namespace CamDetect.MultiRoomPrototype
{
    public sealed class MultiRoomUnavailableSessionService : IMultiRoomSessionService
    {
        public void StartSession(MultiRoomPrototypeState state) => throw new InvalidOperationException("Session runtime is unavailable.");
        public void StartCapture(MultiRoomPrototypeState state) => throw new InvalidOperationException("Capture runtime is unavailable.");
        public void StopCapture(MultiRoomPrototypeState state) => throw new InvalidOperationException("Capture runtime is unavailable.");
        public void StopOrFinalizeSession(MultiRoomPrototypeState state) => throw new InvalidOperationException("Session runtime is unavailable.");
    }
}
