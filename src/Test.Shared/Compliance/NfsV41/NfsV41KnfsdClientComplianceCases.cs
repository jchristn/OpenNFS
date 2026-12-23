namespace Test.Shared.Compliance
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Net;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Client.Sessions;
    using OpenNFS.Protocol.V41.Generated;
    using Test.Shared.Infrastructure;
    using Touchstone.Core;

    /// <summary>
    /// NFSv4.1 client compliance against the Linux kernel NFS server in Docker: the same client operations as the
    /// in-process cases, but answered by an independent server implementation, so the client cannot pass only by
    /// matching OpenNFS. Skips with a reason when privileged Docker is not available.
    /// </summary>
    internal static class NfsV41KnfsdClientComplianceCases
    {
        /// <summary>
        /// Creates the cases.
        /// </summary>
        /// <returns>The cases.</returns>
        internal static IReadOnlyList<TestCaseDescriptor> Create()
        {
            return new List<TestCaseDescriptor>
            {
                ComplianceCases.Client(
                    ComplianceProtocol.NfsV41,
                    "Client.AgainstKnfsd",
                    "RFC 8881: against Linux knfsd the client establishes a session, completes reclaim, runs GETATTR, LOOKUP, OPEN, WRITE, READ, CLOSE, READDIR and REMOVE with correct results, and its teardown leaves knfsd with neither the session nor the client ID",
                    new[] { "EXCHANGE_ID", "CREATE_SESSION", "SEQUENCE", "RECLAIM_COMPLETE", "PUTROOTFH", "LOOKUP", "GETATTR", "OPEN", "WRITE", "READ", "CLOSE", "READDIR", "REMOVE", "DESTROY_SESSION", "DESTROY_CLIENTID" },
                    AgainstKnfsdAsync,
                    null,
                    "docker",
                    NfsV41KnfsdPeer.SkipReason),
            };
        }

        private static async Task AgainstKnfsdAsync(CancellationToken cancellationToken)
        {
            await using NfsV41KnfsdPeer knfsd = await NfsV41KnfsdPeer.StartAsync(cancellationToken).ConfigureAwait(false);
            await using NfsV41RecordingProxy proxy = NfsV41RecordingProxy.Start(knfsd.Port);
            OpenNfsV41ClientSessionOptions options = new OpenNfsV41ClientSessionOptions(
                new IPEndPoint(IPAddress.Loopback, proxy.Port),
                new OpenNfsV41ClientOwner(new byte[] { 3, 1, 4, 1, 5, 9, 2, 6 }, Encoding.ASCII.GetBytes("onfs-comp-v41-client")));
            options.RequestedSlots = 4;
            options.CallTimeout = TimeSpan.FromSeconds(20);
            options.ReclaimCompleteOnEstablish = true;
            OpenNfsV41ClientSession session = await OpenNfsV41ClientSession.EstablishAsync(options, cancellationToken).ConfigureAwait(false);
            byte[] sessionId = session.SessionId.ToArray();
            ulong clientId = session.ClientId;
            try
            {
                OpenNfsV41MountSession mount = session.CreateMountSession();
                bitmap4 mask = OpenNfsV41PathOperations.BuildAttributeMask(new ulong[] { 1UL, 4UL });
                OpenNfsV41CompoundResult root = await mount.Metadata.GetAttributesAsync(string.Empty, mask, cancellationToken).ConfigureAwait(false);
                Nfs41WireAssert.True(root.IsFullSuccess, "GETATTR of the knfsd root succeeds, got " + root.Outcome?.Response.status + ".");
                Dictionary<uint, ulong> rootValues = NfsV41ComplianceChecks.Decode(root.Outcome!.Response.resarray!.Last().opgetattr!.resok4!.obj_attributes!);
                Nfs41WireAssert.True(rootValues[1U] == (ulong)nfs_ftype4.NF4DIR, "The knfsd root is a directory.");

                OpenNfsV41CompoundResult missing = await mount.Metadata.GetAttributesAsync("absent-name", mask, cancellationToken).ConfigureAwait(false);
                Nfs41WireAssert.True(missing.Outcome?.Response.status == nfsstat4.NFS4ERR_NOENT, "LOOKUP of a missing name surfaces NFS4ERR_NOENT, got " + missing.Outcome?.Response.status + ".");

                OpenNfsV41CompoundResult opened = await OpenWhileGraceAsync(mount, clientId, cancellationToken).ConfigureAwait(false);
                Nfs41WireAssert.True(opened.IsFullSuccess, "OPEN create on knfsd succeeds after RECLAIM_COMPLETE, got " + opened.Outcome?.Response.status + ".");
                stateid4 stateId = opened.Outcome!.Response.resarray!.Last().opopen!.resok4!.stateid!;
                byte[] data = Encoding.ASCII.GetBytes("written by the OpenNFS client to knfsd");
                OpenNfsV41CompoundResult written = await mount.Files.WriteAsync("comp-v41.txt", stateId, 0UL, stable_how4.FILE_SYNC4, data, cancellationToken).ConfigureAwait(false);
                Nfs41WireAssert.True(written.IsFullSuccess && written.Outcome!.Response.resarray!.Last().opwrite!.resok4!.count!.Value == (uint)data.Length, "WRITE to knfsd succeeds for every byte, got " + written.Outcome?.Response.status + ".");
                OpenNfsV41CompoundResult read = await mount.Files.ReadAsync("comp-v41.txt", stateId, 0UL, 4096U, cancellationToken).ConfigureAwait(false);
                Nfs41WireAssert.True(read.IsFullSuccess && read.Outcome!.Response.resarray!.Last().opread!.resok4!.data!.SequenceEqual(data), "READ from knfsd returns the written data.");
                OpenNfsV41CompoundResult closed = await mount.Files.CloseAsync("comp-v41.txt", stateId, 0U, cancellationToken).ConfigureAwait(false);
                Nfs41WireAssert.True(closed.IsFullSuccess, "CLOSE on knfsd succeeds, got " + closed.Outcome?.Response.status + ".");

                OpenNfsV41CompoundResult listing = await mount.Directories.ListAsync(string.Empty, 0UL, new byte[8], 4096U, 8192U, mask, cancellationToken).ConfigureAwait(false);
                Nfs41WireAssert.True(listing.IsFullSuccess, "READDIR of the knfsd root succeeds, got " + listing.Outcome?.Response.status + ".");
                List<string> names = new List<string>();
                for (entry4? entry = listing.Outcome!.Response.resarray!.Last().opreaddir!.resok4!.reply!.entries; entry is not null; entry = entry.nextentry)
                {
                    names.Add(NfsV41ComplianceChecks.Name(entry));
                }

                Nfs41WireAssert.True(names.Contains("comp-v41.txt"), "READDIR lists the created file, saw " + string.Join(",", names) + ".");
                OpenNfsV41CompoundResult removed = await mount.Directories.RemoveAsync("comp-v41.txt", cancellationToken).ConfigureAwait(false);
                Nfs41WireAssert.True(removed.IsFullSuccess, "REMOVE on knfsd succeeds, got " + removed.Outcome?.Response.status + ".");
            }
            finally
            {
                await session.DisposeAsync().ConfigureAwait(false);
            }

            await using Nfs41WireTestClient raw = await Nfs41WireTestClient.ConnectAsync(knfsd.Port, cancellationToken).ConfigureAwait(false);
            COMPOUND4res sequence = await raw.SendAsync(new[] { Nfs41WireOps.Sequence(sessionId, 0, 1, false) }, cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.True(sequence.status == nfsstat4.NFS4ERR_BADSESSION, "After the client's teardown knfsd no longer knows the session, got " + sequence.status + ".");
            COMPOUND4res create = await raw.SendAsync(new[] { Nfs41WireOps.CreateSession(clientId, 1, 0) }, cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.True(create.status == nfsstat4.NFS4ERR_STALE_CLIENTID, "After the client's teardown knfsd no longer knows the client ID, got " + create.status + ".");
        }

        private static async Task<OpenNfsV41CompoundResult> OpenWhileGraceAsync(OpenNfsV41MountSession mount, ulong clientId, CancellationToken cancellationToken)
        {
            // A freshly started knfsd is in its grace period (RFC 8881 8.4.2.1) and refuses every non-reclaim OPEN with
            // NFS4ERR_GRACE until it ends, whatever the client does; wait it out.
            DateTimeOffset deadline = DateTimeOffset.UtcNow.AddMinutes(3);
            while (true)
            {
                OpenNfsV41CompoundResult opened = await mount.Files.CreateAndOpenAsync("comp-v41.txt", clientId, "onfs-comp-v41-owner", 0U, Nfs41WireOps.ShareAccessBoth, Nfs41WireOps.ShareDenyNone, createmode4.UNCHECKED4, cancellationToken).ConfigureAwait(false);
                if (opened.Outcome?.Response.status != nfsstat4.NFS4ERR_GRACE || DateTimeOffset.UtcNow > deadline)
                {
                    return opened;
                }

                await Task.Delay(TimeSpan.FromSeconds(3), cancellationToken).ConfigureAwait(false);
            }
        }
    }
}
