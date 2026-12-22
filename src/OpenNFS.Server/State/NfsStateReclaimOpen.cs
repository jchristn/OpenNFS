namespace OpenNFS.Server.State
{
    using System;

    /// <summary>
    /// A share reservation a client held when its instance failed or restarted; a reclaim must match one of these.
    /// </summary>
    /// <remarks>Instances of this type are immutable and safe to share across threads.</remarks>
    public sealed class NfsStateReclaimOpen
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="NfsStateReclaimOpen"/> class.
        /// </summary>
        /// <param name="identity">Stable client identity (see <see cref="NfsStateClient.Identity"/>).</param>
        /// <param name="ownerKey">Open-owner key.</param>
        /// <param name="fileKey">File key.</param>
        /// <param name="shareAccess">Share access bits held. Minimum value: <c>1</c>. Maximum value: <c>3</c>.</param>
        /// <param name="shareDeny">Share deny bits held. Minimum value: <c>0</c>. Maximum value: <c>3</c>.</param>
        /// <exception cref="ArgumentException">Thrown when a text value is null, empty, or whitespace.</exception>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the share access or deny value is out of range.</exception>
        public NfsStateReclaimOpen(string identity, string ownerKey, string fileKey, uint shareAccess, uint shareDeny)
        {
            Identity = NfsStateGuard.RequireText(identity, nameof(identity));
            OwnerKey = NfsStateGuard.RequireText(ownerKey, nameof(ownerKey));
            FileKey = NfsStateGuard.RequireText(fileKey, nameof(fileKey));
            ShareAccess = NfsStateGuard.RequireShareAccess(shareAccess, nameof(shareAccess));
            ShareDeny = NfsStateGuard.RequireShareDeny(shareDeny, nameof(shareDeny));
        }

        /// <summary>
        /// Gets the stable client identity.
        /// </summary>
        public string Identity { get; }

        /// <summary>
        /// Gets the open-owner key.
        /// </summary>
        public string OwnerKey { get; }

        /// <summary>
        /// Gets the file key.
        /// </summary>
        public string FileKey { get; }

        /// <summary>
        /// Gets the share access bits held.
        /// </summary>
        public uint ShareAccess { get; }

        /// <summary>
        /// Gets the share deny bits held.
        /// </summary>
        public uint ShareDeny { get; }
    }
}
