namespace Test.Shared.Compliance
{
    using System;
    using System.Collections.Generic;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V40.Generated;
    using Touchstone.Core;
    using static Test.Shared.Compliance.Nfs40ComplianceRun;

    /// <summary>
    /// NFSv4.0 OPEN by an open-owner that already has the file open: the open is upgraded (RFC 7530 9.11 and 16.16.5),
    /// then OPEN_DOWNGRADE (16.19) and CLOSE (16.2) act on the upgraded open. A new stateid here hangs the Linux client.
    /// </summary>
    internal static class Nfs40OpenUpgradeComplianceCases
    {
        internal static IReadOnlyList<TestCaseDescriptor> Create()
        {
            return new List<TestCaseDescriptor>
            {
                Server("OpenUpgradeKeepsStateId", "RFC 7530 9.11 and 16.16.5: a second OPEN by the same open-owner returns the same stateid other with its seqid incremented, needs no OPEN_CONFIRM, and grants the union of the share access", Names("OPEN"), Names(), OpenUpgradeKeepsStateIdAsync),
                Server("OpenUpgradeThenDowngradeAndClose", "RFC 7530 16.19.4 and 16.2: after an upgrade, OPEN_DOWNGRADE to one of the opened modes keeps the stateid other and removes the other access; CLOSE ends the open and its stateid is then NFS4ERR_BAD_STATEID", Names("OPEN_DOWNGRADE", "CLOSE"), Names("WRITE:NFS4ERR_OPENMODE", "READ:NFS4ERR_BAD_STATEID"), OpenUpgradeThenDowngradeAndCloseAsync),
                Server("OpenUpgradeOldStateId", "RFC 7530 9.1.4.4 and 9.11: after an upgrade, the stateid of the first OPEN (older seqid) is NFS4ERR_OLD_STATEID", Names("OPEN", "READ"), Names("READ:NFS4ERR_OLD_STATEID"), OpenUpgradeOldStateIdAsync),
            };
        }

        private static async Task<COMPOUND4res> UpgradeAsync(Nfs40ComplianceClient client, Nfs40OpenedFile opened, string owner, uint access, CancellationToken cancellationToken)
        {
            COMPOUND4res upgraded = await client.SendAsync(
                cancellationToken,
                Nfs40Ops.PutRootFh(),
                Nfs40Ops.Open(client.ClientId, owner, opened.NextSeqid++, access, Nfs40Ops.DenyNone, "file.txt", false)).ConfigureAwait(false);
            Nfs40Check.Ok(upgraded, "second OPEN of file.txt by " + owner);
            return upgraded;
        }

        private static async Task OpenUpgradeKeepsStateIdAsync(Nfs40ComplianceServer server, Nfs40ComplianceClient client, CancellationToken cancellationToken)
        {
            Nfs40OpenedFile opened = await client.OpenAsync(string.Empty, "file.txt", "upgrade-owner", 0U, Nfs40Ops.AccessRead, Nfs40Ops.DenyNone, false, cancellationToken).ConfigureAwait(false);
            stateid4 first = opened.StateId;
            COMPOUND4res upgraded = await UpgradeAsync(client, opened, "upgrade-owner", Nfs40Ops.AccessWrite, cancellationToken).ConfigureAwait(false);
            OPEN4resok result = Nfs40Check.Find(upgraded, nfs_opnum4.OP_OPEN).opopen!.resok4!;
            stateid4 second = result.stateid!;
            Nfs40Check.That(second.other.AsSpan().SequenceEqual(first.other), "The upgraded open keeps the stateid other of the first OPEN.");
            Nfs40Check.That(second.seqid == first.seqid + 1U, "The upgraded open's stateid seqid is " + (first.seqid + 1U) + ", got " + second.seqid + ".");
            Nfs40Check.That((result.rflags & (uint)Nfs40Constants.OPEN4_RESULT_CONFIRM) == 0U, "An upgrade needs no OPEN_CONFIRM.");

            byte[] data = Encoding.UTF8.GetBytes("upgraded");
            Nfs40Check.Ok(await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(opened.Handle), Nfs40Ops.Write(second, 0UL, stable_how4.FILE_SYNC4, data)).ConfigureAwait(false), "WRITE with the upgraded stateid");
            Nfs40Check.Ok(await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(opened.Handle), Nfs40Ops.Read(second, 0UL, 8U)).ConfigureAwait(false), "READ with the upgraded stateid");
            Nfs40Check.Ok(await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(opened.Handle), Nfs40Ops.Close(second, opened.NextSeqid++)).ConfigureAwait(false), "CLOSE of the upgraded open");
        }

        private static async Task OpenUpgradeThenDowngradeAndCloseAsync(Nfs40ComplianceServer server, Nfs40ComplianceClient client, CancellationToken cancellationToken)
        {
            Nfs40OpenedFile opened = await client.OpenAsync(string.Empty, "file.txt", "upgrade-downgrade", 0U, Nfs40Ops.AccessRead, Nfs40Ops.DenyNone, false, cancellationToken).ConfigureAwait(false);
            COMPOUND4res upgraded = await UpgradeAsync(client, opened, "upgrade-downgrade", Nfs40Ops.AccessWrite, cancellationToken).ConfigureAwait(false);
            stateid4 both = Nfs40Check.Find(upgraded, nfs_opnum4.OP_OPEN).opopen!.resok4!.stateid!;

            COMPOUND4res downgraded = await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(opened.Handle), Nfs40Ops.OpenDowngrade(both, opened.NextSeqid++, Nfs40Ops.AccessRead, Nfs40Ops.DenyNone)).ConfigureAwait(false);
            Nfs40Check.Ok(downgraded, "OPEN_DOWNGRADE of the upgraded open to READ");
            stateid4 reader = Nfs40Check.Find(downgraded, nfs_opnum4.OP_OPEN_DOWNGRADE).opopen_downgrade!.resok4!.open_stateid!;
            Nfs40Check.That(reader.other.AsSpan().SequenceEqual(both.other), "OPEN_DOWNGRADE keeps the stateid other.");
            Nfs40Check.That(reader.seqid == both.seqid + 1U, "OPEN_DOWNGRADE increments the stateid seqid.");

            byte[] data = Encoding.UTF8.GetBytes("X");
            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(opened.Handle), Nfs40Ops.Write(reader, 0UL, stable_how4.FILE_SYNC4, data)).ConfigureAwait(false), nfs_opnum4.OP_WRITE, nfsstat4.NFS4ERR_OPENMODE, "WRITE after the downgrade to READ");
            Nfs40Check.Ok(await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(opened.Handle), Nfs40Ops.Read(reader, 0UL, 4U)).ConfigureAwait(false), "READ after the downgrade to READ");

            Nfs40Check.Ok(await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(opened.Handle), Nfs40Ops.Close(reader, opened.NextSeqid++)).ConfigureAwait(false), "CLOSE after the downgrade");
            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(opened.Handle), Nfs40Ops.Read(reader, 0UL, 4U)).ConfigureAwait(false), nfs_opnum4.OP_READ, nfsstat4.NFS4ERR_BAD_STATEID, "READ with the closed stateid");

            // A fresh OPEN after the CLOSE starts a new open (a new stateid other), which then needs no upgrade logic.
            Nfs40OpenedFile reopened = await client.OpenAsync(string.Empty, "file.txt", "upgrade-downgrade-2", 0U, Nfs40Ops.AccessBoth, Nfs40Ops.DenyNone, false, cancellationToken).ConfigureAwait(false);
            Nfs40Check.That(!reopened.StateId.other.AsSpan().SequenceEqual(both.other), "An OPEN after CLOSE gets a new stateid.");
        }

        private static async Task OpenUpgradeOldStateIdAsync(Nfs40ComplianceServer server, Nfs40ComplianceClient client, CancellationToken cancellationToken)
        {
            Nfs40OpenedFile opened = await client.OpenAsync(string.Empty, "file.txt", "upgrade-old", 0U, Nfs40Ops.AccessRead, Nfs40Ops.DenyNone, false, cancellationToken).ConfigureAwait(false);
            stateid4 first = opened.StateId;
            await UpgradeAsync(client, opened, "upgrade-old", Nfs40Ops.AccessBoth, cancellationToken).ConfigureAwait(false);
            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(opened.Handle), Nfs40Ops.Read(first, 0UL, 4U)).ConfigureAwait(false), nfs_opnum4.OP_READ, nfsstat4.NFS4ERR_OLD_STATEID, "READ with the stateid of the first OPEN after the upgrade");
        }
    }
}
