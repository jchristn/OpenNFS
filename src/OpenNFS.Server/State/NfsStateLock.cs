namespace OpenNFS.Server.State
{
    using System;
    using System.Globalization;

    /// <summary>
    /// A byte-range lock (or a request for one) recorded in an <see cref="INfsStateStore"/>.
    /// </summary>
    /// <remarks>
    /// Two locks belong to the same owner when their <see cref="ClientKey"/> and <see cref="OwnerKey"/> are equal.
    /// A length of zero, or a length that reaches past the largest offset, means "to the end of the file"
    /// (NLM and RFC 1813 use zero, RFC 7530 section 16.10.4 uses all ones). Instances are immutable.
    /// </remarks>
    public sealed class NfsStateLock
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="NfsStateLock"/> class.
        /// </summary>
        /// <param name="fileKey">File the lock covers; compared case-insensitively (see <see cref="NfsStateFileKeys"/>).</param>
        /// <param name="clientKey">Key of the owning client registration. For NLM and NFSv4.0 locks the server uses the instance id, a <c>|</c>, and the lock owner's caller name.</param>
        /// <param name="instanceId">Identifier of the server instance the lock was taken through.</param>
        /// <param name="owner">Protocol lock owner (caller name, owner handle, process id).</param>
        /// <param name="range">Byte range.</param>
        /// <param name="exclusive">True for a write (exclusive) lock; false for a read (shared) lock.</param>
        /// <exception cref="ArgumentException">Thrown when a text value is null, empty, or whitespace.</exception>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="owner"/> or <paramref name="range"/> is null.</exception>
        public NfsStateLock(
            string fileKey,
            string clientKey,
            string instanceId,
            NfsLockOwner owner,
            NfsLockRange range,
            bool exclusive)
        {
            ArgumentNullException.ThrowIfNull(owner);
            ArgumentNullException.ThrowIfNull(range);
            FileKey = NfsStateGuard.RequireText(fileKey, nameof(fileKey));
            ClientKey = NfsStateGuard.RequireText(clientKey, nameof(clientKey));
            InstanceId = NfsStateGuard.RequireText(instanceId, nameof(instanceId));
            Owner = owner;
            Range = range;
            Exclusive = exclusive;
            OwnerKey = owner.CallerName
                + "/"
                + owner.ProcessId.ToString(CultureInfo.InvariantCulture)
                + "/"
                + Convert.ToHexString(owner.OwnerHandle.Span);
        }

        /// <summary>
        /// Gets the file key.
        /// </summary>
        public string FileKey { get; }

        /// <summary>
        /// Gets the key of the owning client registration.
        /// </summary>
        public string ClientKey { get; }

        /// <summary>
        /// Gets the identifier of the instance the lock was taken through.
        /// </summary>
        public string InstanceId { get; }

        /// <summary>
        /// Gets the protocol lock owner.
        /// </summary>
        public NfsLockOwner Owner { get; }

        /// <summary>
        /// Gets a stable text key for <see cref="Owner"/>: caller name, process id, and hexadecimal owner handle.
        /// </summary>
        public string OwnerKey { get; }

        /// <summary>
        /// Gets the byte range.
        /// </summary>
        public NfsLockRange Range { get; }

        /// <summary>
        /// Gets a value indicating whether the lock is exclusive.
        /// </summary>
        public bool Exclusive { get; }

        /// <summary>
        /// Gets the first byte offset the lock covers.
        /// </summary>
        public ulong FirstByte => Range.Offset;

        /// <summary>
        /// Gets the last byte offset the lock covers (inclusive).
        /// </summary>
        public ulong LastByte => GetLastByte(Range);

        /// <summary>
        /// Returns true when the two records name the same lock owner.
        /// </summary>
        /// <param name="other">The other lock record.</param>
        /// <returns>True when the client key and owner key are equal.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="other"/> is null.</exception>
        public bool IsSameOwner(NfsStateLock other)
        {
            ArgumentNullException.ThrowIfNull(other);
            return string.Equals(ClientKey, other.ClientKey, StringComparison.Ordinal)
                && string.Equals(OwnerKey, other.OwnerKey, StringComparison.Ordinal);
        }

        /// <summary>
        /// Returns true when the byte ranges of the two records overlap.
        /// </summary>
        /// <param name="other">The other lock record.</param>
        /// <returns>True when the ranges share at least one byte.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="other"/> is null.</exception>
        public bool Overlaps(NfsStateLock other)
        {
            ArgumentNullException.ThrowIfNull(other);
            return FirstByte <= other.LastByte && other.FirstByte <= LastByte;
        }

        /// <summary>
        /// Returns true when this held lock conflicts with a requested lock: different owners, overlapping ranges,
        /// and at least one of them exclusive.
        /// </summary>
        /// <param name="request">The requested lock.</param>
        /// <returns>True when the locks conflict.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="request"/> is null.</exception>
        public bool ConflictsWith(NfsStateLock request)
        {
            ArgumentNullException.ThrowIfNull(request);
            return !IsSameOwner(request)
                && string.Equals(FileKey, request.FileKey, StringComparison.OrdinalIgnoreCase)
                && Overlaps(request)
                && (Exclusive || request.Exclusive);
        }

        /// <summary>
        /// Returns a copy of this record covering the inclusive byte span <paramref name="firstByte"/> to <paramref name="lastByte"/>.
        /// </summary>
        /// <param name="firstByte">First byte of the new range.</param>
        /// <param name="lastByte">Last byte of the new range (inclusive); <see cref="ulong.MaxValue"/> means to the end of the file.</param>
        /// <returns>The copy.</returns>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="lastByte"/> is less than <paramref name="firstByte"/>.</exception>
        public NfsStateLock WithSpan(ulong firstByte, ulong lastByte)
        {
            if (lastByte < firstByte)
            {
                throw new ArgumentOutOfRangeException(nameof(lastByte), lastByte, "The last byte must not precede the first byte.");
            }

            NfsLockRange range;
            if (lastByte == ulong.MaxValue)
            {
                range = Range.Length == 0UL
                    ? new NfsLockRange(firstByte, 0UL)
                    : new NfsLockRange(firstByte, firstByte == 0UL ? ulong.MaxValue : ulong.MaxValue - firstByte + 1UL);
            }
            else
            {
                range = new NfsLockRange(firstByte, lastByte - firstByte + 1UL);
            }

            return new NfsStateLock(FileKey, ClientKey, InstanceId, Owner, range, Exclusive);
        }

        private static ulong GetLastByte(NfsLockRange range)
        {
            if (range.Length == 0UL || range.Offset > ulong.MaxValue - (range.Length - 1UL))
            {
                return ulong.MaxValue;
            }

            return range.Offset + range.Length - 1UL;
        }
    }
}
