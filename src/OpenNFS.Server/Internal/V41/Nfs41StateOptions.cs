namespace OpenNFS.Server.Internal.V41
{
    using System;
    using OpenNFS.Protocol.V41.Sessions;

    /// <summary>
    /// Tunables of the NFSv4.1 client, session and locking state model.
    /// </summary>
    internal sealed class Nfs41StateOptions
    {
        internal Nfs41StateOptions(
            TimeSpan leaseTime,
            TimeSpan gracePeriod,
            byte[] serverOwnerMajorId,
            ulong serverOwnerMinorId,
            byte[] serverScope,
            Nfs41ChannelAttributes foreChannelMaximums,
            Nfs41ChannelAttributes backChannelMaximums,
            string implementationDomain,
            string implementationName)
        {
            ArgumentNullException.ThrowIfNull(serverOwnerMajorId);
            ArgumentNullException.ThrowIfNull(serverScope);
            ArgumentNullException.ThrowIfNull(foreChannelMaximums);
            ArgumentNullException.ThrowIfNull(backChannelMaximums);
            ArgumentNullException.ThrowIfNull(implementationDomain);
            ArgumentNullException.ThrowIfNull(implementationName);
            if (leaseTime <= TimeSpan.Zero)
            {
                throw new ArgumentOutOfRangeException(nameof(leaseTime), leaseTime, "The NFSv4.1 lease time must be positive.");
            }

            if (gracePeriod < TimeSpan.Zero)
            {
                throw new ArgumentOutOfRangeException(nameof(gracePeriod), gracePeriod, "The NFSv4.1 grace period must not be negative.");
            }

            LeaseTime = leaseTime;
            GracePeriod = gracePeriod;
            ServerOwnerMajorId = serverOwnerMajorId;
            ServerOwnerMinorId = serverOwnerMinorId;
            ServerScope = serverScope;
            ForeChannelMaximums = foreChannelMaximums;
            BackChannelMaximums = backChannelMaximums;
            ImplementationDomain = implementationDomain;
            ImplementationName = implementationName;
        }

        internal TimeSpan LeaseTime { get; }

        internal TimeSpan GracePeriod { get; }

        internal byte[] ServerOwnerMajorId { get; }

        internal ulong ServerOwnerMinorId { get; }

        internal byte[] ServerScope { get; }

        internal Nfs41ChannelAttributes ForeChannelMaximums { get; }

        internal Nfs41ChannelAttributes BackChannelMaximums { get; }

        internal string ImplementationDomain { get; }

        internal string ImplementationName { get; }
    }
}
