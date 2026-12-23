namespace Test.Shared.Infrastructure
{
    using System;
    using System.Collections.Generic;
    using System.Diagnostics.Metrics;
    using OpenNFS.Telemetry;

    /// <summary>
    /// Reads the OpenNFS server state gauges (NFSv4.0 opens, locks, delegations, NFSv4.1 sessions)
    /// once, through a <see cref="MeterListener"/>, the way a host's metrics exporter would. The values are process-wide.
    /// </summary>
    internal static class HardeningStateGauges
    {
        internal static IReadOnlyDictionary<string, long> Read()
        {
            Dictionary<string, long> values = new Dictionary<string, long>(StringComparer.Ordinal);
            HashSet<string> wanted = new HashSet<string>(StringComparer.Ordinal)
            {
                OpenNfsTelemetryNames.ServerNfs4Opens,
                OpenNfsTelemetryNames.ServerNfs4Locks,
                OpenNfsTelemetryNames.ServerNfs4Delegations,
                OpenNfsTelemetryNames.ServerNfs41Sessions,
            };

            using MeterListener listener = new MeterListener();
            listener.InstrumentPublished = (instrument, meterListener) =>
            {
                if (string.Equals(instrument.Meter.Name, OpenNfsTelemetryNames.ServerMeterName, StringComparison.Ordinal)
                    && wanted.Contains(instrument.Name))
                {
                    meterListener.EnableMeasurementEvents(instrument);
                }
            };
            listener.SetMeasurementEventCallback<long>((instrument, value, tags, state) => Add(values, instrument.Name, value));
            listener.SetMeasurementEventCallback<int>((instrument, value, tags, state) => Add(values, instrument.Name, value));
            listener.Start();
            listener.RecordObservableInstruments();
            return values;
        }

        internal static string Describe(IReadOnlyDictionary<string, long> values)
        {
            List<string> parts = new List<string>();
            foreach (KeyValuePair<string, long> pair in values)
            {
                parts.Add(pair.Key + "=" + pair.Value);
            }

            parts.Sort(StringComparer.Ordinal);
            return string.Join(", ", parts);
        }

        private static void Add(Dictionary<string, long> values, string name, long value)
        {
            lock (values)
            {
                values.TryGetValue(name, out long existing);
                values[name] = existing + value;
            }
        }
    }
}
