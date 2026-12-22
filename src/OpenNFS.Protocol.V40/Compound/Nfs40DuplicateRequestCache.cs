namespace OpenNFS.Protocol.V40.Compound
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Security.Cryptography;
    using OpenNFS.Protocol.V40.Generated;
    using OpenNFS.Rpc.RpcMessages;

    /// <summary>
    /// The duplicate request cache RFC 7530 16.33.5 and 16.34.5 assume (and 9.1.7 calls the traditional cache): the
    /// reply of a COMPOUND with a non-idempotent operation, returned again when the same client retransmits the call
    /// with the same XID and the same arguments, instead of executing it twice.
    /// </summary>
    internal sealed class Nfs40DuplicateRequestCache
    {
        private const int MaximumEntries = 1024;

        private static readonly TimeSpan EntryLifetime = TimeSpan.FromMinutes(2);

        private readonly object _syncRoot = new object();
        private readonly Dictionary<string, Nfs40DuplicateRequestEntry> _entries = new Dictionary<string, Nfs40DuplicateRequestEntry>(StringComparer.Ordinal);
        private readonly Queue<string> _order = new Queue<string>();
        private readonly Func<DateTimeOffset> _utcNow;

        internal Nfs40DuplicateRequestCache(Func<DateTimeOffset>? utcNow = null)
        {
            _utcNow = utcNow ?? (() => DateTimeOffset.UtcNow);
        }

        /// <summary>
        /// The cache key of <paramref name="request"/>, or null when the call is not cached: no client endpoint, or no
        /// non-idempotent operation in <paramref name="arguments"/>.
        /// </summary>
        internal static string? CreateKey(RpcMessageEnvelope request, COMPOUND4args arguments)
        {
            ArgumentNullException.ThrowIfNull(request);
            ArgumentNullException.ThrowIfNull(arguments);
            string? endpoint = request.Connection?.RemoteEndPoint?.ToString();
            if (endpoint is null || !HasNonIdempotentOperation(arguments))
            {
                return null;
            }

            byte[] digest = SHA256.HashData(request.ProcedurePayload.Span);
            return endpoint
                + "|" + request.Header.xid.ToString(CultureInfo.InvariantCulture)
                + "|" + Convert.ToHexString(digest);
        }

        internal COMPOUND4res? Find(string key)
        {
            ArgumentNullException.ThrowIfNull(key);
            lock (_syncRoot)
            {
                if (!_entries.TryGetValue(key, out Nfs40DuplicateRequestEntry? entry))
                {
                    return null;
                }

                if (_utcNow() - entry.RecordedUtc > EntryLifetime)
                {
                    _entries.Remove(key);
                    return null;
                }

                return entry.Response;
            }
        }

        internal void Record(string key, COMPOUND4res response)
        {
            ArgumentNullException.ThrowIfNull(key);
            ArgumentNullException.ThrowIfNull(response);
            lock (_syncRoot)
            {
                if (!_entries.ContainsKey(key))
                {
                    _order.Enqueue(key);
                }

                _entries[key] = new Nfs40DuplicateRequestEntry(response, _utcNow());
                while (_order.Count > MaximumEntries)
                {
                    _entries.Remove(_order.Dequeue());
                }
            }
        }

        private static bool HasNonIdempotentOperation(COMPOUND4args arguments)
        {
            nfs_argop4[] operations = arguments.argarray ?? Array.Empty<nfs_argop4>();
            for (int index = 0; index < operations.Length; index++)
            {
                switch (operations[index].argop)
                {
                    case nfs_opnum4.OP_CLOSE:
                    case nfs_opnum4.OP_CREATE:
                    case nfs_opnum4.OP_DELEGRETURN:
                    case nfs_opnum4.OP_LINK:
                    case nfs_opnum4.OP_LOCK:
                    case nfs_opnum4.OP_LOCKU:
                    case nfs_opnum4.OP_OPEN:
                    case nfs_opnum4.OP_OPEN_CONFIRM:
                    case nfs_opnum4.OP_OPEN_DOWNGRADE:
                    case nfs_opnum4.OP_RELEASE_LOCKOWNER:
                    case nfs_opnum4.OP_REMOVE:
                    case nfs_opnum4.OP_RENAME:
                    case nfs_opnum4.OP_SETATTR:
                    case nfs_opnum4.OP_SETCLIENTID:
                    case nfs_opnum4.OP_SETCLIENTID_CONFIRM:
                    case nfs_opnum4.OP_WRITE:
                        return true;
                }
            }

            return false;
        }
    }
}
