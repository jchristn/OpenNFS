namespace OpenNFS.Server.State
{
    using System;

    /// <summary>
    /// An NFSv4 lock owner that currently holds at least one byte-range lock on a file. The store keeps these so
    /// that a lock reclaim (RFC 7530 section 9.6.2) can be checked against what the client held before a failure.
    /// </summary>
    /// <remarks>Instances of this type are immutable and safe to share across threads.</remarks>
    public sealed class NfsStateLockOwner
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="NfsStateLockOwner"/> class.
        /// </summary>
        /// <param name="clientKey">Key of the owning client registration.</param>
        /// <param name="ownerKey">Lock-owner key, unique within the client (NFSv4.0 uses the hexadecimal lock-owner bytes).</param>
        /// <param name="fileKey">File the owner holds locks on.</param>
        /// <param name="instanceId">Identifier of the instance the locks were taken through.</param>
        /// <exception cref="ArgumentException">Thrown when a text value is null, empty, or whitespace.</exception>
        public NfsStateLockOwner(string clientKey, string ownerKey, string fileKey, string instanceId)
        {
            ClientKey = NfsStateGuard.RequireText(clientKey, nameof(clientKey));
            OwnerKey = NfsStateGuard.RequireText(ownerKey, nameof(ownerKey));
            FileKey = NfsStateGuard.RequireText(fileKey, nameof(fileKey));
            InstanceId = NfsStateGuard.RequireText(instanceId, nameof(instanceId));
        }

        /// <summary>
        /// Gets the key of the owning client registration.
        /// </summary>
        public string ClientKey { get; }

        /// <summary>
        /// Gets the lock-owner key.
        /// </summary>
        public string OwnerKey { get; }

        /// <summary>
        /// Gets the file key.
        /// </summary>
        public string FileKey { get; }

        /// <summary>
        /// Gets the identifier of the instance the locks were taken through.
        /// </summary>
        public string InstanceId { get; }
    }
}
