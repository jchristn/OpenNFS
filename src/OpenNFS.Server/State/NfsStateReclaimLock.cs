namespace OpenNFS.Server.State
{
    using System;

    internal sealed class NfsStateReclaimLock
    {
        internal NfsStateReclaimLock(string identity, string fileKey, ulong firstByte, ulong lastByte, bool exclusive)
        {
            Identity = NfsStateGuard.RequireText(identity, nameof(identity));
            FileKey = NfsStateGuard.RequireText(fileKey, nameof(fileKey));
            if (lastByte < firstByte)
            {
                throw new ArgumentOutOfRangeException(nameof(lastByte), lastByte, "The last byte must not precede the first byte.");
            }

            FirstByte = firstByte;
            LastByte = lastByte;
            Exclusive = exclusive;
        }

        internal string Identity { get; }

        internal string FileKey { get; }

        internal ulong FirstByte { get; }

        internal ulong LastByte { get; }

        internal bool Exclusive { get; }
    }
}
