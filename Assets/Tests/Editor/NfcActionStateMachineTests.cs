using NUnit.Framework;

public class NfcActionStateMachineTests
{
    private const string Registered = "04:A1:B2:C3:D4:E5:80";

    [Test]
    public void UidMatching_IgnoresSeparatorsAndCase()
    {
        Assert.AreEqual("04A1B2C3D4E580", NfcActionStateMachine.NormalizeUid(Registered));
        Assert.AreEqual("04A1B2C3D4E580", NfcActionStateMachine.NormalizeUid("04-a1-b2-c3-d4-e5-80"));
    }

    [Test]
    public void FirstMatchingTapStarts_SecondMatchingTapEnds()
    {
        var state = CreateReadyState();

        Assert.AreEqual(NfcScanOutcome.ActionStarted, state.HandleScan(Registered, 1d));
        Assert.AreEqual(1, state.SignalValue);
        Assert.AreEqual(NfcScanOutcome.ActionEnded, state.HandleScan(Registered, 2d));
        Assert.AreEqual(0, state.SignalValue);
        Assert.IsFalse(state.ActionWindowOpen);
    }

    [Test]
    public void WrongTagDoesNotStopActiveAction()
    {
        var state = CreateReadyState();
        state.HandleScan(Registered, 1d);

        Assert.AreEqual(NfcScanOutcome.WrongTag, state.HandleScan("11223344", 2d));
        Assert.AreEqual(1, state.SignalValue);
        Assert.IsTrue(state.ActionActive);
    }

    [Test]
    public void DuplicateMatchingTapInsideDebounceIsIgnored()
    {
        var state = CreateReadyState();

        Assert.AreEqual(NfcScanOutcome.ActionStarted, state.HandleScan(Registered, 1d));
        Assert.AreEqual(NfcScanOutcome.DuplicateIgnored, state.HandleScan(Registered, 1.2d));
        Assert.AreEqual(1, state.SignalValue);
    }

    [Test]
    public void ReportMistakeResetsSignalAndKeepsCurrentStepOpenForRetry()
    {
        var state = CreateReadyState();
        state.HandleScan(Registered, 1d);

        state.ReportMistake();

        Assert.AreEqual(0, state.SignalValue);
        Assert.IsTrue(state.ActionWindowOpen);
        Assert.AreEqual(1, state.RetryCount);
        Assert.AreEqual(NfcScanOutcome.ActionStarted, state.HandleScan(Registered, 1.1d));
    }

    private static NfcActionStateMachine CreateReadyState()
    {
        var state = new NfcActionStateMachine { MinSecondsBetweenScans = 0.75d };
        state.SetRegisteredUid(Registered);
        state.ResetForTracking();
        state.OpenActionWindow(1);
        return state;
    }
}
