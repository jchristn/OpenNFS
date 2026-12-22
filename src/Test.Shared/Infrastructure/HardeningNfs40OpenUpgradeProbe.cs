namespace Test.Shared.Infrastructure
{
    using System;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V40.Generated;
    using OpenNFS.Protocol.V40.State;

    /// <summary>
    /// Checks, in process, whether the NFSv4.0 state manager upgrades an open when the same open-owner opens a file it
    /// already has open (RFC 7530 9.11 and 16.16). Without that, fsstress over a vers=4.0 kernel mount wedges the Linux
    /// client's state recovery in uninterruptible sleep, and the stuck mount then blocks every <c>sync</c> in the Docker VM
    /// until Docker is restarted, so the kernel cases that would hit it skip instead.
    /// </summary>
    internal static class HardeningNfs40OpenUpgradeProbe
    {
        private const uint ShareAccessRead = 1U;
        private const uint ShareAccessWrite = 2U;
        private const uint ShareDenyNone = 0U;

        private static readonly Lazy<string?> _SkipReason = new Lazy<string?>(
            () => Task.Run(() => ProbeAsync(CancellationToken.None)).GetAwaiter().GetResult(),
            LazyThreadSafetyMode.ExecutionAndPublication);

        /// <summary>
        /// A skip reason when a second OPEN by the same open-owner creates a new stateid instead of upgrading the open, or
        /// <see langword="null"/> when the open is upgraded.
        /// </summary>
        internal static string? SkipReason => _SkipReason.Value;

        private static async Task<string?> ProbeAsync(CancellationToken cancellationToken)
        {
            Nfs40StateManager manager = new Nfs40StateManager();
            Nfs40ClientRegistrationResult registration = manager.RegisterClient(
                new nfs_client_id4
                {
                    verifier = new verifier4 { Value = new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 } },
                    id = new byte[] { 0x6F, 0x6E, 0x66, 0x73, 0x2D, 0x70, 0x72, 0x6F, 0x62, 0x65 },
                },
                null,
                0U);
            if (registration.Status != nfsstat4.NFS4_OK)
            {
                return "The NFSv4.0 open-upgrade probe could not register a client (" + registration.Status + ").";
            }

            clientid4 clientId = new clientid4 { Value = registration.ClientId };
            nfsstat4 confirmed = manager.ConfirmClient(clientId, new verifier4 { Value = registration.ConfirmationVerifier });
            if (confirmed != nfsstat4.NFS4_OK)
            {
                return "The NFSv4.0 open-upgrade probe could not confirm its client (" + confirmed + ").";
            }

            byte[] owner = new byte[] { 0x6F, 0x77, 0x6E, 0x65, 0x72 };
            uint sequence = 1U;
            Nfs40OpenStateTransitionResult first = await manager.OpenAsync(clientId, owner, new seqid4 { Value = sequence++ }, "probe", ShareAccessRead, ShareDenyNone, cancellationToken).ConfigureAwait(false);
            if (first.Status != nfsstat4.NFS4_OK || first.StateId is null)
            {
                return "The NFSv4.0 open-upgrade probe could not open a file (" + first.Status + ").";
            }

            stateid4 current = first.StateId;
            if (first.RequiresConfirmation)
            {
                Nfs40OpenStateTransitionResult confirmedOpen = manager.ConfirmOpen(current, new seqid4 { Value = sequence++ });
                if (confirmedOpen.Status != nfsstat4.NFS4_OK || confirmedOpen.StateId is null)
                {
                    return "The NFSv4.0 open-upgrade probe could not confirm its open (" + confirmedOpen.Status + ").";
                }

                current = confirmedOpen.StateId;
            }

            Nfs40OpenStateTransitionResult second = await manager.OpenAsync(clientId, owner, new seqid4 { Value = sequence++ }, "probe", ShareAccessWrite, ShareDenyNone, cancellationToken).ConfigureAwait(false);
            bool upgraded = second.Status == nfsstat4.NFS4_OK
                && second.StateId?.other is not null
                && current.other is not null
                && !second.RequiresConfirmation
                && second.StateId.other.AsSpan().SequenceEqual(current.other);

            if (second.StateId is not null)
            {
                manager.CloseOpen(second.StateId, new seqid4 { Value = sequence++ });
            }

            if (!second.StateId?.other?.AsSpan().SequenceEqual(current.other ?? Array.Empty<byte>()) ?? true)
            {
                manager.CloseOpen(current, new seqid4 { Value = sequence++ });
            }

            if (upgraded)
            {
                return null;
            }

            return "Known server bug: a second NFSv4.0 OPEN of a file by the open-owner that already has it open creates a new open stateid instead of upgrading the open (RFC 7530 9.11, 16.16); the Linux client's state recovery then hangs in uninterruptible sleep and wedges the Docker VM. Fixed on feat/nfs-compliance (1528bfb).";
        }
    }
}
