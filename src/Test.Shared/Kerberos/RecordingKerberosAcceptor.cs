namespace Test.Shared.Kerberos
{
    using System.Collections.Concurrent;
    using System.Collections.Generic;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Rpc.Security.Kerberos;

    /// <summary>
    /// A keytab acceptor that records every key request and principal it is asked about, and refuses the principal
    /// <c>mallory</c>.
    /// </summary>
    internal sealed class RecordingKerberosAcceptor : IOpenNfsKerberosAcceptor
    {
        internal const string RefusedPrincipal = "mallory";

        private readonly OpenNfsKerberosKeytabAcceptor _Inner;

        internal RecordingKerberosAcceptor(IEnumerable<KerberosKeytabEntry> entries)
        {
            _Inner = new OpenNfsKerberosKeytabAcceptor(entries, context => context.ClientName.ToString() != RefusedPrincipal);
        }

        internal ConcurrentQueue<OpenNfsKerberosKeyRequest> KeyRequests { get; } = new ConcurrentQueue<OpenNfsKerberosKeyRequest>();

        internal ConcurrentQueue<OpenNfsKerberosPrincipalContext> Principals { get; } = new ConcurrentQueue<OpenNfsKerberosPrincipalContext>();

        public ValueTask<IReadOnlyList<KerberosKey>> GetServiceKeysAsync(OpenNfsKerberosKeyRequest request, CancellationToken cancellationToken)
        {
            KeyRequests.Enqueue(request);
            return _Inner.GetServiceKeysAsync(request, cancellationToken);
        }

        public ValueTask<bool> AuthorizePrincipalAsync(OpenNfsKerberosPrincipalContext context, CancellationToken cancellationToken)
        {
            Principals.Enqueue(context);
            return _Inner.AuthorizePrincipalAsync(context, cancellationToken);
        }
    }
}
