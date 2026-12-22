namespace OpenNFS.Server.Internal.V41
{
    /// <summary>
    /// A byte-range lock the server dropped (expiry, CLOSE cleanup) that must also be released at the host.
    /// </summary>
    internal sealed class Nfs41HostLockRelease
    {
        internal Nfs41HostLockRelease(NfsFileHandleTarget target, ulong clientId, byte[] owner, ulong offset, ulong length, bool exclusive)
        {
            Target = target;
            ClientId = clientId;
            Owner = owner;
            Offset = offset;
            Length = length;
            Exclusive = exclusive;
        }

        internal NfsFileHandleTarget Target { get; }

        internal ulong ClientId { get; }

        internal byte[] Owner { get; }

        internal ulong Offset { get; }

        internal ulong Length { get; }

        internal bool Exclusive { get; }
    }
}
