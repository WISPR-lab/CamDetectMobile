using System;
namespace CamDetect.MultiRoomPrototype
{
    public enum MultiRoomUiCommand { Continue, Cancel, GoBack, SelectMethod, RunConnectionTest, BeginNfcRegistration, SaveRegisteredSpace, ConfigureSpaceCount, ChangeSpaceName, ChangeSpaceRole, ReportMistake, Stop, RetryNfcTag, Setup }
    public readonly struct MultiRoomUiIntent
    {
        public readonly MultiRoomUiCommand Command;
        public readonly int Binding;
        public readonly string Value;
        public MultiRoomUiIntent(MultiRoomUiCommand command, int binding = 0, string value = null) { Command = command; Binding = binding; Value = value; }
    }
    public interface IMultiRoomUiCommandSink
    {
        bool CanAcceptCommands { get; }
        void RunConnectionTest();
        void BeginNfcRegistration();
        void Execute(MultiRoomUiIntent intent);
    }
}
