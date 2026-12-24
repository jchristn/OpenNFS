namespace OpenNFS.Rpc.Security.Kerberos
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Threading;
    using System.Threading.Tasks;

    /// <summary>
    /// An <see cref="IOpenNfsKerberosAcceptor"/> that takes service keys from keytab entries (for example keytabs
    /// exported with <c>kadmin ktadd</c>, one per realm) and authorizes principals with an optional delegate.
    /// </summary>
    /// <remarks>
    /// A ticket is matched to entries by its realm and service principal name, case-insensitively, so entries from the
    /// keytabs of several realms can be combined and each ticket is decrypted only with its own realm's keys. Without an
    /// authorizer every authenticated principal is accepted. Immutable after construction and thread safe as long as the
    /// authorizer is.
    /// </remarks>
    public sealed class OpenNfsKerberosKeytabAcceptor : IOpenNfsKerberosAcceptor
    {
        private readonly KerberosKeytabEntry[] _Entries;
        private readonly Func<OpenNfsKerberosPrincipalContext, bool>? _Authorizer;

        /// <summary>
        /// Initializes a new instance of the <see cref="OpenNfsKerberosKeytabAcceptor"/> class.
        /// </summary>
        /// <param name="entries">Keytab entries; copied.</param>
        /// <param name="authorizer">Optional principal authorization; return false to refuse a principal. Default: every
        /// authenticated principal is accepted.</param>
        /// <exception cref="ArgumentNullException"><paramref name="entries"/> is null.</exception>
        public OpenNfsKerberosKeytabAcceptor(IEnumerable<KerberosKeytabEntry> entries, Func<OpenNfsKerberosPrincipalContext, bool>? authorizer = null)
        {
            ArgumentNullException.ThrowIfNull(entries);
            _Entries = new List<KerberosKeytabEntry>(entries).ToArray();
            _Authorizer = authorizer;
        }

        /// <summary>
        /// Gets the keytab entries the acceptor holds.
        /// </summary>
        public IReadOnlyList<KerberosKeytabEntry> Entries => _Entries;

        /// <summary>
        /// Creates an acceptor from keytab files, one or more per realm.
        /// </summary>
        /// <param name="paths">Keytab paths, with or without a <c>FILE:</c> prefix.</param>
        /// <param name="authorizer">Optional principal authorization; see the constructor.</param>
        /// <returns>The acceptor.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="paths"/> is null.</exception>
        /// <exception cref="IOException">A file cannot be read.</exception>
        /// <exception cref="InvalidDataException">A file is not a keytab.</exception>
        public static OpenNfsKerberosKeytabAcceptor FromFiles(IEnumerable<string> paths, Func<OpenNfsKerberosPrincipalContext, bool>? authorizer = null)
        {
            ArgumentNullException.ThrowIfNull(paths);
            List<KerberosKeytabEntry> entries = new List<KerberosKeytabEntry>();
            foreach (string path in paths)
            {
                ArgumentException.ThrowIfNullOrWhiteSpace(path);
                string filePath = path.StartsWith("FILE:", StringComparison.Ordinal) ? path.Substring(5) : path;
                entries.AddRange(KerberosKeytab.ReadFile(filePath));
            }

            return new OpenNfsKerberosKeytabAcceptor(entries, authorizer);
        }

        /// <inheritdoc />
        /// <exception cref="ArgumentNullException"><paramref name="request"/> is null.</exception>
        /// <exception cref="OperationCanceledException">The operation was canceled.</exception>
        public ValueTask<IReadOnlyList<KerberosKey>> GetServiceKeysAsync(OpenNfsKerberosKeyRequest request, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(request);
            cancellationToken.ThrowIfCancellationRequested();
            List<KerberosKey> keys = new List<KerberosKey>();
            foreach (KerberosKeytabEntry entry in _Entries)
            {
                if (string.Equals(entry.Realm, request.ServiceRealm, StringComparison.OrdinalIgnoreCase)
                    && entry.Principal.ComponentsEqual(request.ServiceName, StringComparison.OrdinalIgnoreCase))
                {
                    keys.Add(entry.Key);
                }
            }

            return new ValueTask<IReadOnlyList<KerberosKey>>(keys);
        }

        /// <inheritdoc />
        /// <exception cref="ArgumentNullException"><paramref name="context"/> is null.</exception>
        /// <exception cref="OperationCanceledException">The operation was canceled.</exception>
        public ValueTask<bool> AuthorizePrincipalAsync(OpenNfsKerberosPrincipalContext context, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(context);
            cancellationToken.ThrowIfCancellationRequested();
            return new ValueTask<bool>(_Authorizer is null || _Authorizer(context));
        }
    }
}
