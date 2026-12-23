namespace Test.Shared.Compliance
{
    using System.Collections.Generic;
    using System.Linq;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Client;
    using Touchstone.Core;

    /// <summary>
    /// OpenNFS.Client NLM v4 compliance cases (RFC 1813 6.2) against an in-process server.
    /// </summary>
    internal static class NlmV4ClientCases
    {
        private const ComplianceProtocol Protocol = ComplianceProtocol.NlmV4;

        /// <summary>
        /// Creates the cases.
        /// </summary>
        /// <returns>The cases.</returns>
        internal static IReadOnlyList<TestCaseDescriptor> Create()
        {
            return new List<TestCaseDescriptor>
            {
                ComplianceCases.Client(Protocol, "ClientLockProcedures", "RFC 1813 6.2: the client pings NLM, and its TEST, LOCK, CANCEL and UNLOCK calls decode granted, denied (with the holder) and blocked results and echo cookies", new[] { "NULL", "TEST", "LOCK", "CANCEL", "UNLOCK" }, ClientAsync, new[] { "TEST:NLM4_DENIED", "LOCK:NLM4_DENIED", "LOCK:NLM4_BLOCKED" }),
            };
        }

        private static async Task ClientAsync(CancellationToken cancellationToken)
        {
            await using V3ComplianceServer server = await V3ComplianceServer.StartAsync(withLocking: true, cancellationToken).ConfigureAwait(false);
            byte[] root = await server.MountAsync(V3ComplianceServer.ExportPath, cancellationToken).ConfigureAwait(false);
            byte[] file;
            await using (V3ComplianceConnection nfs = await V3ComplianceConnection.ConnectNfsAsync(server, cancellationToken).ConfigureAwait(false))
            {
                file = await V3Nfs.CreateFileAsync(nfs, root, "lock.bin", cancellationToken).ConfigureAwait(false);
            }

            await using OpenNfsClient client = V3ClientScenario.Connect(server.NlmPort, server.MountPort);
            await client.ConnectAsync(cancellationToken).ConfigureAwait(false);
            await client.Administration.PingNlmV4Async(cancellationToken).ConfigureAwait(false);
            CancellationToken ct = cancellationToken;
            byte[] ownerA = new byte[] { 0xA };
            byte[] ownerB = new byte[] { 0xB };

            OpenNfsNlmV4TestResult free = await client.Locks.TestV4Async(new byte[] { 1 }, file, ownerA, "client-a", 11, 0, 10, true, ct).ConfigureAwait(false);
            V3Expect.True(free.Status == OpenNfsNlmV4Status.Granted && free.Cookie.ToArray().SequenceEqual(new byte[] { 1 }), "Client TEST of a free range: " + free.Status);
            OpenNfsNlmV4Result locked = await client.Locks.LockV4Async(new byte[] { 2 }, file, ownerA, "client-a", 11, 0, 10, false, true, false, 1, ct).ConfigureAwait(false);
            V3Expect.True(locked.Status == OpenNfsNlmV4Status.Granted && locked.Cookie.ToArray().SequenceEqual(new byte[] { 2 }), "Client LOCK: " + locked.Status);
            OpenNfsNlmV4TestResult conflict = await client.Locks.TestV4Async(new byte[] { 3 }, file, ownerB, "client-b", 22, 5, 10, true, ct).ConfigureAwait(false);
            V3Expect.True(conflict.Status == OpenNfsNlmV4Status.Denied && conflict.ConflictingHolder is not null && conflict.ConflictingHolder.ProcessId == 11 && conflict.ConflictingHolder.Exclusive && conflict.ConflictingHolder.Length == 10, "Client TEST over a held range must decode the holder: " + conflict.Status);
            OpenNfsNlmV4Result denied = await client.Locks.LockV4Async(new byte[] { 4 }, file, ownerB, "client-b", 22, 5, 10, false, true, false, 1, ct).ConfigureAwait(false);
            V3Expect.True(denied.Status == OpenNfsNlmV4Status.Denied, "Client non-blocking LOCK over a held range: " + denied.Status);
            OpenNfsNlmV4Result blocked = await client.Locks.LockV4Async(new byte[] { 5 }, file, ownerB, "client-b", 22, 5, 10, true, true, false, 1, ct).ConfigureAwait(false);
            V3Expect.True(blocked.Status == OpenNfsNlmV4Status.Blocked, "Client blocking LOCK over a held range: " + blocked.Status);
            OpenNfsNlmV4Result cancel = await client.Locks.CancelV4Async(new byte[] { 6 }, file, ownerB, "client-b", 22, 5, 10, true, true, ct).ConfigureAwait(false);
            V3Expect.True(cancel.Status == OpenNfsNlmV4Status.Granted, "Client CANCEL of the blocked LOCK: " + cancel.Status);
            OpenNfsNlmV4Result unlock = await client.Locks.UnlockV4Async(new byte[] { 7 }, file, ownerA, "client-a", 11, 0, 10, ct).ConfigureAwait(false);
            V3Expect.True(unlock.Status == OpenNfsNlmV4Status.Granted && unlock.Cookie.ToArray().SequenceEqual(new byte[] { 7 }), "Client UNLOCK: " + unlock.Status);
        }
    }
}
