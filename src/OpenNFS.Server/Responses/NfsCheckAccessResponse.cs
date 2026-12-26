namespace OpenNFS.Server.Responses
{
    /// <summary>
    /// Says which rights a caller has on an object.
    /// </summary>
    public sealed class NfsCheckAccessResponse
    {
        /// <summary>
        /// Creates the response.
        /// </summary>
        /// <param name="grantedRights">The rights the caller has. Rights that were not asked for are ignored.</param>
        public NfsCheckAccessResponse(NfsAccessRights grantedRights)
        {
            GrantedRights = grantedRights;
        }

        /// <summary>
        /// Gets the rights the caller has.
        /// </summary>
        public NfsAccessRights GrantedRights { get; }
    }
}
