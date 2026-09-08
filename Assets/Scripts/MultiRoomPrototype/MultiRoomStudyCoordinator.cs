namespace CamDetect.MultiRoomPrototype
{
    /// <summary>The sole production command sink in MultiRoomStudy.</summary>
    public sealed class MultiRoomStudyCoordinator : MultiRoomFlowControllerCore
    {
        public override MultiRoomRuntimeMode RuntimeMode => MultiRoomRuntimeMode.Production;
    }
}
