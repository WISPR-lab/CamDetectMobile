using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;

namespace CamDetect.BluetoothRangeTest
{
    /// <summary>CSV output used only by the standalone Bluetooth range scene.</summary>
    public sealed class BluetoothRangeTestLogger : IDisposable
    {
        public sealed class Record
        {
            public string SessionId, UtcTimestamp, EventType, RouteId, PositionLabel, DistanceM;
            public string SocketConnected, ApplicationAlive, Result, ErrorMessage, Notes;
            public string RequestStartUtc, ResponseUtc;
            public double ElapsedMs;
            public int HeartbeatSequence, HeartbeatsSent, ResponsesReceived, ConsecutiveFailures;
            public double? RttMs, FirstLossElapsedMs, RequestStartElapsedMs, ResponseElapsedMs;
        }

        private const string Header = "session_id,utc_timestamp,elapsed_ms,event_type,route_id," +
            "position_label,distance_m,heartbeat_sequence,socket_connected,application_alive," +
            "result,rtt_ms,consecutive_failures,first_loss_elapsed_ms,error_message,notes," +
            "heartbeats_sent,responses_received,request_start_utc,response_utc," +
            "request_start_elapsed_ms,response_elapsed_ms";

        private readonly StreamWriter writer;
        private readonly Stopwatch flushClock = Stopwatch.StartNew();
        private bool disposed;

        public string OutputDirectory { get; private set; }
        public string FilePath { get; private set; }

        public BluetoothRangeTestLogger(string persistentDataPath, string sessionId)
        {
            if (string.IsNullOrWhiteSpace(persistentDataPath))
                throw new ArgumentException("The persistent data path is required.", "persistentDataPath");

            sessionId = NormalizeSessionId(sessionId);
            OutputDirectory = Path.Combine(persistentDataPath, "BluetoothRangeTests", sessionId);
            FilePath = Path.Combine(OutputDirectory, sessionId + "_bluetooth_range.csv");
            Directory.CreateDirectory(OutputDirectory);

            // Never replace a prior run, even if the user reuses its session ID.
            var stream = new FileStream(FilePath, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
            try
            {
                writer = new StreamWriter(stream, new UTF8Encoding(false));
                writer.WriteLine(Header);
                Flush();
            }
            catch
            {
                stream.Dispose();
                throw;
            }
        }

        public static string NormalizeSessionId(string value)
        {
            var safe = new StringBuilder();
            var invalid = Path.GetInvalidFileNameChars();
            foreach (char character in value ?? string.Empty)
            {
                // Include Windows-invalid characters even when this runs on Android.
                bool replace = char.IsControl(character) || Array.IndexOf(invalid, character) >= 0 ||
                    "<>:\"/\\|?*".IndexOf(character) >= 0;
                safe.Append(replace ? '_' : character);
                if (safe.Length == 100) break;
            }

            int first = 0;
            int last = safe.Length - 1;
            while (first <= last && (safe[first] == '.' || char.IsWhiteSpace(safe[first]))) first++;
            while (last >= first && (safe[last] == '.' || char.IsWhiteSpace(safe[last]))) last--;
            string result = safe.ToString(first, last - first + 1);
            if (result.Length == 0)
                return "BT_RANGE_" + DateTime.UtcNow.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture);

            string stem = result.Split('.')[0].ToUpperInvariant();
            bool reserved = stem == "CON" || stem == "PRN" || stem == "AUX" || stem == "NUL" ||
                (stem.Length == 4 && (stem.StartsWith("COM", StringComparison.Ordinal) ||
                    stem.StartsWith("LPT", StringComparison.Ordinal)) && stem[3] >= '1' && stem[3] <= '9');
            return reserved ? "_" + result : result;
        }

        public void Write(Record record, bool flush = false)
        {
            ThrowIfDisposed();
            if (record == null) throw new ArgumentNullException("record");

            string[] values =
            {
                record.SessionId, record.UtcTimestamp, Number(record.ElapsedMs), record.EventType,
                record.RouteId, record.PositionLabel, record.DistanceM,
                record.HeartbeatSequence.ToString(CultureInfo.InvariantCulture),
                record.SocketConnected, record.ApplicationAlive, record.Result, Number(record.RttMs),
                record.ConsecutiveFailures.ToString(CultureInfo.InvariantCulture),
                Number(record.FirstLossElapsedMs), record.ErrorMessage, record.Notes,
                record.HeartbeatsSent.ToString(CultureInfo.InvariantCulture),
                record.ResponsesReceived.ToString(CultureInfo.InvariantCulture),
                record.RequestStartUtc, record.ResponseUtc,
                Number(record.RequestStartElapsedMs), Number(record.ResponseElapsedMs)
            };
            for (int i = 0; i < values.Length; i++)
                values[i] = "\"" + (values[i] ?? string.Empty).Replace("\"", "\"\"") + "\"";

            writer.WriteLine(string.Join(",", values));
            if (flush || flushClock.ElapsedMilliseconds >= 2000) Flush();
        }

        public void Flush()
        {
            ThrowIfDisposed();
            writer.Flush();
            flushClock.Restart();
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            flushClock.Stop();
            writer.Dispose();
        }

        private static string Number(double? value)
        {
            return value.HasValue ? value.Value.ToString("0.###", CultureInfo.InvariantCulture) : string.Empty;
        }

        private void ThrowIfDisposed()
        {
            if (disposed) throw new ObjectDisposedException("BluetoothRangeTestLogger");
        }
    }
}
