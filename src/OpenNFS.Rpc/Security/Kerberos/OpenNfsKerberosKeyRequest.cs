namespace OpenNFS.Rpc.Security.Kerberos
{
    using System;
    using System.Net;
    using OpenNFS.Rpc.Transport;

    /// <summary>
    /// What a ticket says about the key it is encrypted in, and where it arrived, passed to
    /// <see cref="IOpenNfsKerberosAcceptor.GetServiceKeysAsync"/>.
    /// </summary>
    /// <remarks>Instances are immutable and thread safe.</remarks>
    public sealed class OpenNfsKerberosKeyRequest
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="OpenNfsKerberosKeyRequest"/> class.
        /// </summary>
        /// <param name="serviceRealm">Realm of the ticket (RFC 4120 Section 5.3 <c>realm</c>).</param>
        /// <param name="serviceName">Service principal name of the ticket (<c>sname</c>), for example
        /// <c>nfs/server.example.test</c>.</param>
        /// <param name="encryptionType">Encryption type of the ticket's encrypted part.</param>
        /// <param name="keyVersionNumber">Key version number of the ticket, or null when absent.</param>
        /// <param name="connection">The connection the request arrived on, or null.</param>
        /// <param name="exportHint">The export the client named on this connection before creating the context, or
        /// null.</param>
        /// <exception cref="ArgumentNullException"><paramref name="serviceRealm"/> or <paramref name="serviceName"/> is
        /// null.</exception>
        public OpenNfsKerberosKeyRequest(
            string serviceRealm,
            KerberosPrincipalName serviceName,
            KerberosEncryptionType encryptionType,
            uint? keyVersionNumber,
            RpcConnectionInfo? connection,
            string? exportHint)
        {
            ServiceRealm = serviceRealm ?? throw new ArgumentNullException(nameof(serviceRealm), "The service realm cannot be null.");
            ServiceName = serviceName ?? throw new ArgumentNullException(nameof(serviceName), "The service name cannot be null.");
            EncryptionType = encryptionType;
            KeyVersionNumber = keyVersionNumber;
            Connection = connection;
            ExportHint = string.IsNullOrEmpty(exportHint) ? null : exportHint;
        }

        /// <summary>
        /// Gets the realm of the ticket.
        /// </summary>
        public string ServiceRealm { get; }

        /// <summary>
        /// Gets the service principal name of the ticket.
        /// </summary>
        public KerberosPrincipalName ServiceName { get; }

        /// <summary>
        /// Gets the encryption type of the ticket's encrypted part.
        /// </summary>
        public KerberosEncryptionType EncryptionType { get; }

        /// <summary>
        /// Gets the key version number of the ticket, or null when absent.
        /// </summary>
        public uint? KeyVersionNumber { get; }

        /// <summary>
        /// Gets the connection the request arrived on (endpoints, TLS state, client certificate), or null.
        /// </summary>
        public RpcConnectionInfo? Connection { get; }

        /// <summary>
        /// Gets the client endpoint, or null.
        /// </summary>
        public IPEndPoint? RemoteEndPoint => Connection?.RemoteEndPoint;

        /// <summary>
        /// Gets the local endpoint the client connected to, or null. A host that gives each tenant its own address can
        /// choose keys from it.
        /// </summary>
        public IPEndPoint? LocalEndPoint => Connection?.LocalEndPoint;

        /// <summary>
        /// Gets the export the client named on this connection through MOUNT MNT, SECINFO or SECINFO_NO_NAME before
        /// creating the context, or null. Clients usually create their first context before naming an export, so a host
        /// that keys per export should also be able to choose by <see cref="ServiceName"/> (the host name the client
        /// mounted) or <see cref="ServiceRealm"/>.
        /// </summary>
        public string? ExportHint { get; }

        /// <summary>
        /// Gets the service principal in text form, <c>name@REALM</c>.
        /// </summary>
        /// <returns>The service principal.</returns>
        public override string ToString()
        {
            return ServiceName + "@" + ServiceRealm;
        }
    }
}
