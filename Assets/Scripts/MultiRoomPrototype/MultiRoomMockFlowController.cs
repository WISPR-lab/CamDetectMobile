namespace CamDetect.MultiRoomPrototype
{
    /// <summary>The sole mock command sink; serialized only in MultiRoomPrototype.</summary>
    public sealed class MultiRoomMockFlowController : MultiRoomFlowControllerCore
    {
        public override MultiRoomRuntimeMode RuntimeMode => MultiRoomRuntimeMode.Mock;
        protected override IMultiRoomConnectionService CreateMockConnectionService() => new MultiRoomMockConnectionService();
        protected override IMultiRoomSessionService CreateSessionService() => new MultiRoomMockSessionService();
        protected override IMultiRoomActionMethodService CreateDefaultActionService(PrototypeActionMethod method) => MultiRoomActionMethodServiceFactory.Create(method);
        public override void BeginNfcRegistration()
        {
            if (!CanAcceptCommands) return;
            LogCommand(MultiRoomUiCommand.BeginNfcRegistration);
            var area = State.CurrentArea;
            if (area == null) return;
            area.TagId = ActionMethodService.RegisterArea(area, State.RegistrationIndex);
            area.IsRegistered = true;
            SetPresentationNotice($"{area.Name} registered with the {ActionMethodService.MethodLabel} mock.");
        }
    }
}
