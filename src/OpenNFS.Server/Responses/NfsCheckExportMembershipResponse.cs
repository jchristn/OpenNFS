namespace OpenNFS.Server.Responses
{
    /// <summary>
    /// Response context for <c>INfsObjectIdentity.CheckExportMembershipAsync</c>.
    /// </summary>
    public sealed class NfsCheckExportMembershipResponse
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="NfsCheckExportMembershipResponse"/> class.
        /// </summary>
        /// <param name="isMember">Whether the object is the export root or lies beneath it.</param>
        public NfsCheckExportMembershipResponse(bool isMember)
        {
            IsMember = isMember;
        }

        /// <summary>
        /// Gets a value indicating whether the object is the export root or lies beneath it.
        /// </summary>
        public bool IsMember { get; }
    }
}
