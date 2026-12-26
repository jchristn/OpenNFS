namespace OpenNFS.Rpc.HostStatus
{
    /// <summary>
    /// Implemented by the public exceptions with which a host callback chooses the protocol status of a request.
    /// </summary>
    internal interface IHostStatusException
    {
        /// <summary>
        /// Gets the chosen status.
        /// </summary>
        HostStatusKind HostStatus { get; }
    }
}
