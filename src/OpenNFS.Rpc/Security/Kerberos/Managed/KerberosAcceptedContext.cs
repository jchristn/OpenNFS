namespace OpenNFS.Rpc.Security.Kerberos
{
    using System;
    using System.Security.Cryptography;
    using System.Threading;

    /// <summary>
    /// An established Kerberos V5 GSS-API context on the acceptor side (RFC 4121): the context key, the acceptor's
    /// sending sequence number, the authenticated principals and the expiry.
    /// </summary>
    /// <remarks>Thread safe: the key never changes and the sequence number and last use are updated atomically.</remarks>
    internal sealed class KerberosAcceptedContext
    {
        private readonly byte[] _Key;
        private long _NextSequence;
        private long _LastUsedTicks;

        internal KerberosAcceptedContext(
            KerberosEncryptionType encryptionType,
            byte[] key,
            ulong firstSequenceNumber,
            string clientPrincipal,
            string clientRealm,
            string servicePrincipal,
            DateTimeOffset expiresAt)
        {
            EncryptionType = encryptionType;
            _Key = (byte[])key.Clone();
            _NextSequence = unchecked((long)firstSequenceNumber);
            ClientPrincipal = clientPrincipal;
            ClientRealm = clientRealm;
            ServicePrincipal = servicePrincipal;
            ExpiresAt = expiresAt;
            _LastUsedTicks = DateTime.UtcNow.Ticks;
        }

        internal KerberosEncryptionType EncryptionType { get; }

        internal ReadOnlySpan<byte> Key => _Key;

        internal string ClientPrincipal { get; }

        internal string ClientRealm { get; }

        internal string ServicePrincipal { get; }

        internal DateTimeOffset ExpiresAt { get; }

        internal DateTime LastUsedUtc => new DateTime(Interlocked.Read(ref _LastUsedTicks), DateTimeKind.Utc);

        /// <summary>
        /// Returns the next acceptor SND_SEQ (RFC 4121 Section 4.2.6): the first token carries the sequence number the
        /// AP-REP announced, and each later token the next one.
        /// </summary>
        internal ulong TakeSequenceNumber()
        {
            return unchecked((ulong)(Interlocked.Increment(ref _NextSequence) - 1));
        }

        internal void Touch()
        {
            Interlocked.Exchange(ref _LastUsedTicks, DateTime.UtcNow.Ticks);
        }

        internal void Clear()
        {
            CryptographicOperations.ZeroMemory(_Key);
        }
    }
}
