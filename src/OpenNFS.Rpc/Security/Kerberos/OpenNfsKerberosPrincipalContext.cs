namespace OpenNFS.Rpc.Security.Kerberos
{
    using System;
    using System.Net;
    using OpenNFS.Rpc.Transport;

    /// <summary>
    /// An authenticated Kerberos client, passed to <see cref="IOpenNfsKerberosAcceptor.AuthorizePrincipalAsync"/>.
    /// </summary>
    /// <remarks>Instances are immutable and thread safe.</remarks>
    public sealed class OpenNfsKerberosPrincipalContext
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="OpenNfsKerberosPrincipalContext"/> class.
        /// </summary>
        /// <param name="clientRealm">Client realm of the ticket (<c>crealm</c>).</param>
        /// <param name="clientName">Client principal name of the ticket (<c>cname</c>).</param>
        /// <param name="serviceRealm">Realm of the ticket.</param>
        /// <param name="serviceName">Service principal name of the ticket.</param>
        /// <param name="authTime">The time of the client's initial authentication.</param>
        /// <param name="endTime">The time the ticket expires.</param>
        /// <param name="ticketFlags">The ticket flags (RFC 4120 Section 5.3), most significant bit first.</param>
        /// <param name="connection">The connection the request arrived on, or null.</param>
        /// <param name="exportHint">The export the client named on this connection first, or null.</param>
        /// <exception cref="ArgumentNullException">A required argument is null.</exception>
        public OpenNfsKerberosPrincipalContext(
            string clientRealm,
            KerberosPrincipalName clientName,
            string serviceRealm,
            KerberosPrincipalName serviceName,
            DateTimeOffset authTime,
            DateTimeOffset endTime,
            uint ticketFlags,
            RpcConnectionInfo? connection,
            string? exportHint)
        {
            ClientRealm = clientRealm ?? throw new ArgumentNullException(nameof(clientRealm), "The client realm cannot be null.");
            ClientName = clientName ?? throw new ArgumentNullException(nameof(clientName), "The client name cannot be null.");
            ServiceRealm = serviceRealm ?? throw new ArgumentNullException(nameof(serviceRealm), "The service realm cannot be null.");
            ServiceName = serviceName ?? throw new ArgumentNullException(nameof(serviceName), "The service name cannot be null.");
            AuthTime = authTime;
            EndTime = endTime;
            TicketFlags = ticketFlags;
            Connection = connection;
            ExportHint = string.IsNullOrEmpty(exportHint) ? null : exportHint;
        }

        /// <summary>
        /// Gets the client realm.
        /// </summary>
        public string ClientRealm { get; }

        /// <summary>
        /// Gets the client principal name, without the realm.
        /// </summary>
        public KerberosPrincipalName ClientName { get; }

        /// <summary>
        /// Gets the client principal in text form, <c>name@REALM</c>.
        /// </summary>
        public string ClientPrincipal => ClientName + "@" + ClientRealm;

        /// <summary>
        /// Gets the realm of the ticket, the realm whose key the server used. It differs from <see cref="ClientRealm"/>
        /// for a client that crossed a realm trust.
        /// </summary>
        public string ServiceRealm { get; }

        /// <summary>
        /// Gets the service principal name of the ticket.
        /// </summary>
        public KerberosPrincipalName ServiceName { get; }

        /// <summary>
        /// Gets the service principal in text form, <c>name@REALM</c>.
        /// </summary>
        public string ServicePrincipal => ServiceName + "@" + ServiceRealm;

        /// <summary>
        /// Gets the time of the client's initial authentication.
        /// </summary>
        public DateTimeOffset AuthTime { get; }

        /// <summary>
        /// Gets the time the ticket, and so the context, expires.
        /// </summary>
        public DateTimeOffset EndTime { get; }

        /// <summary>
        /// Gets the ticket flags.
        /// </summary>
        public uint TicketFlags { get; }

        /// <summary>
        /// Gets the connection the request arrived on, or null.
        /// </summary>
        public RpcConnectionInfo? Connection { get; }

        /// <summary>
        /// Gets the client endpoint, or null.
        /// </summary>
        public IPEndPoint? RemoteEndPoint => Connection?.RemoteEndPoint;

        /// <summary>
        /// Gets the export the client named on this connection first, or null.
        /// </summary>
        public string? ExportHint { get; }
    }
}
