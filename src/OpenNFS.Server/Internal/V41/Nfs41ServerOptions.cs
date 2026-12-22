namespace OpenNFS.Server.Internal.V41
{
    using System;

    /// <summary>
    /// The resolved NFSv4.1 host settings: state model tunables plus I/O sizes advertised in attributes.
    /// </summary>
    internal sealed class Nfs41ServerOptions
    {
        internal Nfs41ServerOptions(Nfs41StateOptions stateOptions, uint maximumReadSize, uint maximumWriteSize, TimeSpan leaseSweepInterval)
        {
            ArgumentNullException.ThrowIfNull(stateOptions);
            if (maximumReadSize == 0U)
            {
                throw new ArgumentOutOfRangeException(nameof(maximumReadSize), maximumReadSize, "The maximum read size must be positive.");
            }

            if (maximumWriteSize == 0U)
            {
                throw new ArgumentOutOfRangeException(nameof(maximumWriteSize), maximumWriteSize, "The maximum write size must be positive.");
            }

            if (leaseSweepInterval <= TimeSpan.Zero)
            {
                throw new ArgumentOutOfRangeException(nameof(leaseSweepInterval), leaseSweepInterval, "The lease sweep interval must be positive.");
            }

            StateOptions = stateOptions;
            MaximumReadSize = maximumReadSize;
            MaximumWriteSize = maximumWriteSize;
            LeaseSweepInterval = leaseSweepInterval;
        }

        internal Nfs41StateOptions StateOptions { get; }

        internal uint MaximumReadSize { get; }

        internal uint MaximumWriteSize { get; }

        internal TimeSpan LeaseSweepInterval { get; }
    }
}
