namespace Test.Shared.Infrastructure
{
    using System;
    using System.Collections.Concurrent;
    using System.Collections.Generic;
    using System.Diagnostics.Metrics;
    using System.Globalization;
    using System.Linq;
    using OpenNFS.Telemetry;

    /// <summary>
    /// Records the NFSv4.x COMPOUND operations the server reports through <c>opennfs.server.compound.operation.duration</c>,
    /// so a test can see which minor-version handler a real client reached and how each operation ended.
    /// </summary>
    internal sealed class CompoundOperationRecorder : IDisposable
    {
        private readonly MeterListener _Listener = new MeterListener();

        internal CompoundOperationRecorder()
        {
            _Listener.InstrumentPublished = (instrument, listener) =>
            {
                if (instrument.Meter.Name == OpenNfsTelemetryNames.ServerMeterName
                    && instrument.Name == OpenNfsTelemetryNames.ServerCompoundOperationDuration)
                {
                    listener.EnableMeasurementEvents(instrument);
                }
            };
            _Listener.SetMeasurementEventCallback<double>(OnMeasurement);
            _Listener.Start();
        }

        internal ConcurrentQueue<string> Operations { get; } = new ConcurrentQueue<string>();

        internal bool Saw(int minorVersion, string operation)
        {
            string prefix = minorVersion.ToString(CultureInfo.InvariantCulture) + ":" + operation + ":";
            return Operations.Any(entry => entry.StartsWith(prefix, StringComparison.Ordinal));
        }

        internal bool Saw(int minorVersion, string operation, string status)
        {
            string entry = minorVersion.ToString(CultureInfo.InvariantCulture) + ":" + operation + ":" + status;
            return Operations.Any(item => item == entry);
        }

        internal string Describe()
        {
            return string.Join(", ", Operations.Take(60));
        }

        public void Dispose()
        {
            _Listener.Dispose();
        }

        private void OnMeasurement(Instrument instrument, double measurement, ReadOnlySpan<KeyValuePair<string, object?>> tags, object? state)
        {
            string minor = "?";
            string operation = "?";
            string status = "?";
            foreach (KeyValuePair<string, object?> tag in tags)
            {
                if (tag.Key == OpenNfsTelemetryNames.AttributeNfsMinorVersion)
                {
                    minor = Convert.ToString(tag.Value, CultureInfo.InvariantCulture) ?? "?";
                }
                else if (tag.Key == OpenNfsTelemetryNames.AttributeNfsOperation)
                {
                    operation = Convert.ToString(tag.Value, CultureInfo.InvariantCulture) ?? "?";
                }
                else if (tag.Key == OpenNfsTelemetryNames.AttributeStatus)
                {
                    status = Convert.ToString(tag.Value, CultureInfo.InvariantCulture) ?? "?";
                }
            }

            Operations.Enqueue(minor + ":" + operation + ":" + status);
        }
    }
}
