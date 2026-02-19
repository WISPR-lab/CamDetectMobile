using System;
using System.Collections.Generic;

public static class MonitoringSharedState
{
    // Becomes true after FIRST successful ClfSpike parse/update
    public static bool HasExecutedClfSpikeOnce { get; private set; } = false;

    // Current sets (normalized to lowercase colonless recommended)
    private static readonly HashSet<string> _monitoring = new HashSet<string>();
    private static readonly HashSet<string> _tbd = new HashSet<string>();

    public static event Action OnChanged;

    public static IReadOnlyCollection<string> MonitoringMacs => _monitoring;
    public static IReadOnlyCollection<string> TBDMacs => _tbd;

    public static bool ShouldFilterPacketsByTBD =>
        HasExecutedClfSpikeOnce; // if false => track everything

    public static bool HasAnyTBD => _tbd.Count > 0;

    public static void UpdateFromServer(List<string> monitoringMacs, List<string> tbdMacs)
    {
        _monitoring.Clear();
        _tbd.Clear();

        if (monitoringMacs != null)
        {
            foreach (var m in monitoringMacs)
            {
                var k = NormalizeMac(m);
                if (!string.IsNullOrEmpty(k)) _monitoring.Add(k);
            }
        }

        if (tbdMacs != null)
        {
            foreach (var m in tbdMacs)
            {
                var k = NormalizeMac(m);
                if (!string.IsNullOrEmpty(k)) _tbd.Add(k);
            }
        }

        HasExecutedClfSpikeOnce = true;
        OnChanged?.Invoke();
    }

    public static void Reset()
    {
        HasExecutedClfSpikeOnce = false;
        _monitoring.Clear();
        _tbd.Clear();
        OnChanged?.Invoke();
    }

    public static bool AllowPacketFromSender(string saMac)
    {
        // If clfspike never ran, track everything
        if (!HasExecutedClfSpikeOnce) return true;

        // If clfspike ran, only keep those whose sa is in TBD set
        var k = NormalizeMac(saMac);
        return !string.IsNullOrEmpty(k) && _tbd.Contains(k);
    }

    // Keep consistent with server: use colonless lowercase for matching
    public static string NormalizeMac(string mac)
    {
        if (string.IsNullOrEmpty(mac)) return "";
        return mac.Trim().ToLowerInvariant().Replace(":", "");
    }
}
