using System;
using System.Collections.Generic;
using System.Globalization;

namespace CamDetect.BluetoothDebug
{
    public static class FakeActionSignalGenerator
    {
        public struct ActionWindow
        {
            public double StartSec;
            public double EndSec;
        }

        public static List<ActionWindow> BuildActionWindows(double totalSeconds, double firstActionDelaySec, double actionIntervalSec, double actionDurationSec)
        {
            List<ActionWindow> windows = new List<ActionWindow>();
            if (totalSeconds <= 0 || actionIntervalSec <= 0 || actionDurationSec <= 0)
            {
                return windows;
            }

            for (double start = firstActionDelaySec; start < totalSeconds; start += actionIntervalSec)
            {
                windows.Add(new ActionWindow
                {
                    StartSec = start,
                    EndSec = Math.Min(totalSeconds, start + actionDurationSec)
                });
            }

            return windows;
        }

        public static float[] BuildCumulativeActionSignal(
            double elapsedSeconds,
            float sampleRateHz,
            double firstActionDelaySec,
            double actionIntervalSec,
            double actionDurationSec)
        {
            float safeRate = sampleRateHz > 0f ? sampleRateHz : 1f;
            int totalSamples = Math.Max(0, (int)Math.Ceiling(Math.Max(0.0, elapsedSeconds) * safeRate));
            float[] samples = new float[totalSamples];
            if (actionIntervalSec <= 0 || actionDurationSec <= 0)
            {
                return samples;
            }

            for (int i = 0; i < samples.Length; i++)
            {
                double t = i / safeRate;
                if (t < firstActionDelaySec)
                {
                    continue;
                }

                double offset = t - firstActionDelaySec;
                double phase = offset % actionIntervalSec;
                if (phase >= 0 && phase < actionDurationSec)
                {
                    samples[i] = 1.0f;
                }
            }

            return samples;
        }

        public static byte[] FloatArrayToLittleEndianBytes(float[] values)
        {
            if (values == null || values.Length == 0)
            {
                return Array.Empty<byte>();
            }

            byte[] bytes = new byte[values.Length * sizeof(float)];
            for (int i = 0; i < values.Length; i++)
            {
                byte[] one = BitConverter.GetBytes(values[i]);
                if (!BitConverter.IsLittleEndian)
                {
                    Array.Reverse(one);
                }

                Buffer.BlockCopy(one, 0, bytes, i * sizeof(float), sizeof(float));
            }

            return bytes;
        }

        public static string BuildMetadataJson(
            long serverT0UnixMs,
            float sampleRateHz,
            string filename,
            string tag,
            double elapsedSeconds,
            double firstActionDelaySec,
            double actionIntervalSec,
            double actionDurationSec)
        {
            float safeRate = sampleRateHz > 0f ? sampleRateHz : 1f;
            double dtMs = 1000.0 / safeRate;
            return "{"
                + "\"schema_version\":1,"
                + "\"t0_unix_ms\":" + serverT0UnixMs + ","
                + "\"dt_ms\":" + Format(dtMs) + ","
                + "\"sample_rate_hz\":" + Format(safeRate) + ","
                + "\"action_file\":\"" + RfcommDebugProtocol.EscapeJson(filename) + "\","
                + "\"tag\":\"" + RfcommDebugProtocol.EscapeJson(tag) + "\","
                + "\"ReachMaxInterval\":true,"
                + "\"client_elapsed_seconds\":" + Format(elapsedSeconds) + ","
                + "\"fake_action\":{"
                + "\"first_action_delay_sec\":" + Format(firstActionDelaySec) + ","
                + "\"action_interval_sec\":" + Format(actionIntervalSec) + ","
                + "\"action_duration_sec\":" + Format(actionDurationSec) + ","
                + "\"total_elapsed_sec\":" + Format(elapsedSeconds)
                + "}"
                + "}";
        }

        private static string Format(double value)
        {
            return value.ToString("0.###", CultureInfo.InvariantCulture);
        }
    }
}
