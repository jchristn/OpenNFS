namespace OpenNFS.Server.Delegations
{
    using System;

    /// <summary>
    /// The outcome of <see cref="OpenNfsServer.RecallDelegationsAsync(NfsFileHandleTarget, NfsDelegationRecallReason, System.Threading.CancellationToken)"/>.
    /// Immutable and thread safe.
    /// </summary>
    public sealed class NfsDelegationRecallResult
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="NfsDelegationRecallResult"/> class.
        /// </summary>
        /// <param name="localOutstanding">Delegations granted by this server that are being recalled; zero or more.</param>
        /// <param name="remoteOutstanding">Delegations granted by other instances that the state store asked to be recalled; zero or more.</param>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when a count is negative.</exception>
        public NfsDelegationRecallResult(int localOutstanding, int remoteOutstanding)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(localOutstanding);
            ArgumentOutOfRangeException.ThrowIfNegative(remoteOutstanding);
            LocalOutstanding = localOutstanding;
            RemoteOutstanding = remoteOutstanding;
        }

        /// <summary>
        /// Gets the number of delegations granted by this server instance that conflict with the change and are still
        /// outstanding. A recall has been sent (or will be retried) for each; the change should wait until the count is zero.
        /// </summary>
        public int LocalOutstanding { get; }

        /// <summary>
        /// Gets the number of conflicting delegations granted by other server instances that the state store recorded a
        /// recall request for. Those instances recall them when they next poll the store.
        /// </summary>
        public int RemoteOutstanding { get; }

        /// <summary>
        /// Gets a value indicating whether no conflicting delegation is outstanding, so the change may proceed.
        /// </summary>
        public bool IsClear => LocalOutstanding == 0 && RemoteOutstanding == 0;
    }
}
