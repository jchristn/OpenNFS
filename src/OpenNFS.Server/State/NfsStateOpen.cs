namespace OpenNFS.Server.State
{
    using System;

    /// <summary>
    /// An open with its share reservation (RFC 7530 section 9.9) recorded in an <see cref="INfsStateStore"/>.
    /// </summary>
    /// <remarks>Instances of this type are immutable and safe to share across threads.</remarks>
    public sealed class NfsStateOpen
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="NfsStateOpen"/> class.
        /// </summary>
        /// <param name="openKey">Unique key of this open (NFSv4.0 uses the instance id plus the stateid "other" field).</param>
        /// <param name="fileKey">File the open refers to; compared case-insensitively (see <see cref="NfsStateFileKeys"/>).</param>
        /// <param name="clientKey">Key of the owning <see cref="NfsStateClient"/>.</param>
        /// <param name="ownerKey">Open-owner key, unique within the client (NFSv4.0 uses the hexadecimal open-owner bytes).</param>
        /// <param name="instanceId">Identifier of the server instance that granted the open.</param>
        /// <param name="shareAccess">OPEN4_SHARE_ACCESS bits. Minimum value: <c>1</c>. Maximum value: <c>3</c>.</param>
        /// <param name="shareDeny">OPEN4_SHARE_DENY bits. Minimum value: <c>0</c>. Maximum value: <c>3</c>.</param>
        /// <exception cref="ArgumentException">Thrown when a text value is null, empty, or whitespace.</exception>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the share access or deny value is out of range.</exception>
        public NfsStateOpen(
            string openKey,
            string fileKey,
            string clientKey,
            string ownerKey,
            string instanceId,
            uint shareAccess,
            uint shareDeny)
        {
            OpenKey = NfsStateGuard.RequireText(openKey, nameof(openKey));
            FileKey = NfsStateGuard.RequireText(fileKey, nameof(fileKey));
            ClientKey = NfsStateGuard.RequireText(clientKey, nameof(clientKey));
            OwnerKey = NfsStateGuard.RequireText(ownerKey, nameof(ownerKey));
            InstanceId = NfsStateGuard.RequireText(instanceId, nameof(instanceId));
            ShareAccess = NfsStateGuard.RequireShareAccess(shareAccess, nameof(shareAccess));
            ShareDeny = NfsStateGuard.RequireShareDeny(shareDeny, nameof(shareDeny));
        }

        /// <summary>
        /// Gets the unique key of this open.
        /// </summary>
        public string OpenKey { get; }

        /// <summary>
        /// Gets the file key.
        /// </summary>
        public string FileKey { get; }

        /// <summary>
        /// Gets the key of the owning client.
        /// </summary>
        public string ClientKey { get; }

        /// <summary>
        /// Gets the open-owner key.
        /// </summary>
        public string OwnerKey { get; }

        /// <summary>
        /// Gets the identifier of the instance that granted the open.
        /// </summary>
        public string InstanceId { get; }

        /// <summary>
        /// Gets the share access bits.
        /// </summary>
        public uint ShareAccess { get; }

        /// <summary>
        /// Gets the share deny bits.
        /// </summary>
        public uint ShareDeny { get; }

        /// <summary>
        /// Returns a copy with new share access and deny bits (OPEN_DOWNGRADE).
        /// </summary>
        /// <param name="shareAccess">The new share access bits.</param>
        /// <param name="shareDeny">The new share deny bits.</param>
        /// <returns>The updated copy.</returns>
        public NfsStateOpen WithShare(uint shareAccess, uint shareDeny)
        {
            return new NfsStateOpen(OpenKey, FileKey, ClientKey, OwnerKey, InstanceId, shareAccess, shareDeny);
        }

        /// <summary>
        /// Returns true when this open and a requested access/deny pair conflict under RFC 7530 section 9.9:
        /// one side denies an access the other side requests.
        /// </summary>
        /// <param name="shareAccess">The requested share access bits.</param>
        /// <param name="shareDeny">The requested share deny bits.</param>
        /// <returns>True when the share reservations conflict.</returns>
        public bool ConflictsWith(uint shareAccess, uint shareDeny)
        {
            return ((ShareDeny & 1U) != 0U && (shareAccess & 1U) != 0U)
                || ((ShareDeny & 2U) != 0U && (shareAccess & 2U) != 0U)
                || ((shareDeny & 1U) != 0U && (ShareAccess & 1U) != 0U)
                || ((shareDeny & 2U) != 0U && (ShareAccess & 2U) != 0U);
        }
    }
}
