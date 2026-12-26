namespace OpenNFS.Rpc.Security.Kerberos
{
    using System.Collections.Generic;
    using System.Threading;
    using System.Threading.Tasks;

    /// <summary>
    /// Host-supplied Kerberos service keys and principal authorization for <see cref="OpenNfsManagedKerberosMechanism"/>,
    /// the managed RPCSEC_GSS Kerberos V5 acceptor (RFC 2203, RFC 4120, RFC 4121).
    /// </summary>
    /// <remarks>
    /// <para>
    /// The mechanism validates every AP-REQ itself: it decrypts the ticket with a key the acceptor returns, checks the
    /// authenticator (client name, clock skew, replay), and builds the AP-REP. The acceptor only supplies keys and
    /// decides whether a client principal may use the server, so a host can keep keys anywhere (keytab files, a database,
    /// a secret store) and serve several realms or tenants from one server. <see cref="OpenNfsKerberosKeyRequest"/> names
    /// the service principal and realm of the ticket, the connection it arrived on and, when the client named one first,
    /// the export.
    /// </para>
    /// <para>
    /// Implementations must be thread safe: the server calls them from many connections at once. An exception fails the
    /// context creation with <c>GSS_S_FAILURE</c>. See <see cref="OpenNfsKerberosKeytabAcceptor"/> for a keytab-backed
    /// implementation.
    /// </para>
    /// </remarks>
    public interface IOpenNfsKerberosAcceptor
    {
        /// <summary>
        /// Returns the long-term keys of the service principal a ticket is encrypted for.
        /// </summary>
        /// <param name="request">Service principal, realm, encryption type and key version of the ticket, and where it
        /// arrived. Never null.</param>
        /// <param name="cancellationToken">A token used to cancel the operation.</param>
        /// <returns>Candidate keys. None of the ticket's encryption type (or key version) fails the context creation with
        /// <c>GSS_S_NO_CRED</c>. A key whose <see cref="KerberosKey.KeyVersionNumber"/> is set is tried only for tickets
        /// of that version.</returns>
        ValueTask<IReadOnlyList<KerberosKey>> GetServiceKeysAsync(OpenNfsKerberosKeyRequest request, CancellationToken cancellationToken);

        /// <summary>
        /// Decides whether an authenticated client principal may establish a context.
        /// </summary>
        /// <param name="context">The client and service principals, the ticket's times and where the request arrived.
        /// Never null.</param>
        /// <param name="cancellationToken">A token used to cancel the operation.</param>
        /// <returns><c>true</c> to accept the principal; <c>false</c> to fail the context creation with
        /// <c>GSS_S_FAILURE</c>.</returns>
        ValueTask<bool> AuthorizePrincipalAsync(OpenNfsKerberosPrincipalContext context, CancellationToken cancellationToken);
    }
}
