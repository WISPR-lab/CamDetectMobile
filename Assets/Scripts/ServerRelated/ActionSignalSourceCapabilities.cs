using System;

/// <summary>
/// Optional readiness check performed before any server preflight or sniffer start.
/// </summary>
public interface IActionSignalSourcePreflight
{
    bool TryValidateReady(out string error);
}

/// <summary>
/// Implemented by sources, such as NFC, that complete an action without the Finish button.
/// </summary>
public interface IActionCompletionNotifier
{
    event Action OnActionCompleted;
}

/// <summary>
/// Lets TimerManager explicitly gate scans to the currently prompted action.
/// </summary>
public interface IActionWindowController
{
    void OnActionPrompted(int actionIndex);
    void OnActionWindowClosed();
}
