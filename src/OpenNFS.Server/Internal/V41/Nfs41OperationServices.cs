namespace OpenNFS.Server.Internal.V41
{
    using System;
    using System.Security.Cryptography;

    /// <summary>
    /// The per-server collaborators every NFSv4.1 operation handler shares.
    /// </summary>
    internal sealed class Nfs41OperationServices
    {
        internal Nfs41OperationServices(OpenNfsServer server, Nfs41ServerOptions options, Func<DateTimeOffset>? utcNow)
        {
            ArgumentNullException.ThrowIfNull(server);
            ArgumentNullException.ThrowIfNull(options);
            Options = options;
            Host = new Nfs41HostGateway(server);
            State = new Nfs41StateManager(options.StateOptions, utcNow);
            Handles = new Nfs41HandleResolver(Host);
            RetainedObjects = new Nfs41RetainedObjectTable(Host, State);
            AttributeOptions = new Nfs41AttributeOptions(
                (uint)Math.Max(1.0, Math.Ceiling(options.StateOptions.LeaseTime.TotalSeconds)),
                options.MaximumReadSize,
                options.MaximumWriteSize);

            // RFC 8881 18.32.3: the write verifier changes only when the server instance restarts.
            WriteVerifier = new byte[8];
            RandomNumberGenerator.Fill(WriteVerifier);
        }

        internal Nfs41ServerOptions Options { get; }

        internal Nfs41HostGateway Host { get; }

        internal Nfs41StateManager State { get; }

        internal Nfs41RetainedObjectTable RetainedObjects { get; }

        internal Nfs41HandleResolver Handles { get; }

        internal Nfs41AttributeOptions AttributeOptions { get; }

        internal byte[] WriteVerifier { get; }
    }
}
