namespace Test.Shared
{
    using System;
    using System.Collections.Generic;
    using System.Net;
    using System.Net.Sockets;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Client;
    using OpenNFS.Telemetry;
    using Test.Shared.Infrastructure;
    using Touchstone.Core;

    /// <summary>
    /// Telemetry case for a client transport attempt that times out: the pipeline cancels the attempt when the response
    /// timeout elapses, and the attempt is recorded as a failed attempt with <c>System.TimeoutException</c>, never as a
    /// cancellation by the caller.
    /// </summary>
    internal static class TelemetryClientTimeoutCases
    {
        internal static IReadOnlyList<TestCaseDescriptor> CreateCases()
        {
            return new TestCaseDescriptor[]
            {
                new TestCaseDescriptor(
                    suiteId: "TelemetrySuites",
                    caseId: "ClientAttemptTimeoutIsNotCancellation",
                    displayName: "A transport attempt whose response timeout elapses is recorded as a TimeoutException, not as caller cancellation",
                    tags: new List<string> { TestCategories.Unit, TestCategories.Automated },
                    executeAsync: RunAsync),
            };
        }

        private static async Task RunAsync(CancellationToken cancellationToken)
        {
            using TelemetryCapture capture = new TelemetryCapture();
            TcpListener listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            Task silent = HoldConnectionsAsync(listener, stop.Token);
            try
            {
                int port = ((IPEndPoint)listener.LocalEndpoint).Port;
                await using OpenNfsClient client = new OpenNfsClientBuilder()
                    .WithPrimaryEndpoint("127.0.0.1", port)
                    .WithMountEndpoint("127.0.0.1", port)
                    .WithConnectionTimeout(TimeSpan.FromSeconds(10))
                    .WithResponseTimeout(TimeSpan.FromMilliseconds(300))
                    .WithRetryPolicy(new OpenNfsRetryPolicy(maximumAttempts: 1))
                    .Build();
                await client.ConnectAsync(cancellationToken).ConfigureAwait(false);

                try
                {
                    await using OpenNfsMountSession session = await client.MountAsync("/export", cancellationToken).ConfigureAwait(false);
                    throw new InvalidOperationException("Mounting against a server that never replies must fail.");
                }
                catch (OpenNfsClientException)
                {
                }

                // The abandoned attempt records its outcome after the pipeline has already thrown, so wait for it.
                await capture.RequireEventuallyAsync(
                    OpenNfsTelemetryNames.ClientRpcAttemptDuration,
                    "the attempt timed out",
                    cancellationToken,
                    OpenNfsTelemetryNames.AttributeNetworkTransport,
                    OpenNfsTelemetryNames.TransportTcp,
                    OpenNfsTelemetryNames.AttributeOutcome,
                    OpenNfsTelemetryNames.OutcomeException,
                    OpenNfsTelemetryNames.AttributeErrorType,
                    typeof(TimeoutException).FullName!).ConfigureAwait(false);

                foreach (CapturedMeasurement measurement in capture.Measurements(OpenNfsTelemetryNames.ClientRpcAttemptDuration))
                {
                    if (measurement.Matches(new[] { OpenNfsTelemetryNames.AttributeOutcome, OpenNfsTelemetryNames.OutcomeCancelled }))
                    {
                        throw new InvalidOperationException(
                            "The caller never cancelled, so no attempt may be recorded as cancelled. Observed: "
                            + capture.Describe(OpenNfsTelemetryNames.ClientRpcAttemptDuration));
                    }
                }
            }
            finally
            {
                stop.Cancel();
                listener.Stop();
                try
                {
                    await silent.ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                }
                catch (SocketException)
                {
                }
                catch (ObjectDisposedException)
                {
                }
            }
        }

        private static async Task HoldConnectionsAsync(TcpListener listener, CancellationToken cancellationToken)
        {
            List<TcpClient> accepted = new List<TcpClient>();
            try
            {
                while (!cancellationToken.IsCancellationRequested)
                {
                    TcpClient connection = await listener.AcceptTcpClientAsync(cancellationToken).ConfigureAwait(false);
                    accepted.Add(connection);
                }
            }
            finally
            {
                foreach (TcpClient connection in accepted)
                {
                    connection.Dispose();
                }
            }
        }
    }
}
