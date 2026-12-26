namespace Test.Shared
{
    using System;
    using System.Collections.Generic;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Client;
    using OpenNFS.Protocol.V3.Generated;
    using OpenNFS.Protocol.V3.Nlm;
    using OpenNFS.Protocol.V40.Compound;
    using OpenNFS.Rpc.RpcMessages;
    using OpenNFS.Server;
    using OpenNFS.Server.Abstractions.Capabilities;
    using OpenNFS.Server.Requests;
    using OpenNFS.Server.State;
    using Test.Shared.Infrastructure;

    /// <summary>
    /// Builds in-process test clusters: several OpenNFS server instances sharing one <see cref="INfsStateStore"/>.
    /// Each instance has its own file system object and its own host lock manager, as separate cluster nodes would,
    /// so cross-instance conflicts can only be detected through the shared store.
    /// </summary>
    internal static class ClusterStateSupport
    {
        internal const string NotesSourcePath = @"C:\exports\docs\notes.txt";

        internal static async Task<ClusterStateNode> CreateNodeAsync(
            INfsStateStore? store,
            string instanceId,
            CancellationToken cancellationToken,
            TimeSpan? leaseWindow = null,
            TimeSpan? gracePeriod = null,
            Func<INfsLocking, INfsLocking>? wrapLocking = null,
            bool attributeMutation = false,
            NfsNlmReclaimPolicy reclaimPolicy = NfsNlmReclaimPolicy.Accept,
            bool stateStoreLocking = false)
        {
            CapabilityAwareDictionaryNfsFileSystem fileSystem = new CapabilityAwareDictionaryNfsFileSystem(
                new Dictionary<string, NfsPathKind>(StringComparer.OrdinalIgnoreCase)
                {
                    [@"C:\exports"] = NfsPathKind.Directory,
                    [@"C:\exports\docs"] = NfsPathKind.Directory,
                    [NotesSourcePath] = NfsPathKind.File,
                });
            await fileSystem.WriteFileAsync(
                new NfsWriteFileRequest(
                    NotesSourcePath,
                    0UL,
                    Encoding.UTF8.GetBytes("cluster-state"),
                    NfsWriteStability.FileSync,
                    cancellationToken)).ConfigureAwait(false);

            NfsStateSettings stateSettings = new NfsStateSettings
            {
                Store = store,
                InstanceId = instanceId,
                GracePeriod = gracePeriod ?? NfsStateSettings.DefaultGracePeriod,
                NlmReclaimPolicy = reclaimPolicy,
            };
            OpenNfsServerBuilder builder = new OpenNfsServerBuilder()
                .UseFileSystem(fileSystem)
                .AddExport("/", @"C:\exports")
                .UseStateSettings(stateSettings);
            if (wrapLocking is not null)
            {
                builder.UseLocking(wrapLocking(fileSystem));
            }

            if (stateStoreLocking)
            {
                builder.UseStateStoreLocking();
            }

            if (attributeMutation)
            {
                builder.UseAttributeMutation(new DictionaryNfsAttributeMutation(fileSystem));
            }

            OpenNfsServer server = builder.Build();
            Nfs40CompoundService service = new Nfs40CompoundService(server, leaseWindow, gracePeriodDuration: null, utcNow: null);
            NlmV4Service nlmService = new NlmV4Service(server);
            NfsFileHandle docsHandle = await server.CreateFileHandleAsync(
                new NfsFileHandleTarget("/", @"C:\exports\docs"),
                cancellationToken).ConfigureAwait(false);
            NfsFileHandle notesHandle = await server.CreateFileHandleAsync(
                new NfsFileHandleTarget("/", NotesSourcePath),
                cancellationToken).ConfigureAwait(false);
            return new ClusterStateNode(server, stateSettings, service, nlmService, docsHandle, notesHandle);
        }

        internal static void Expect(bool condition, string message)
        {
            if (!condition)
            {
                throw new InvalidOperationException(message);
            }
        }

        internal static async Task<OpenNfsNlmV4Status> NlmLockAsync(
            ClusterStateNode node,
            uint xid,
            string callerName,
            int processId,
            ulong offset,
            ulong length,
            bool exclusive,
            bool reclaim,
            CancellationToken cancellationToken)
        {
            RpcMessageEnvelope reply = await node.NlmService.DispatchAsync(
                NlmSuiteSupport.CreateCall(
                    xid,
                    (uint)NLM_PROG_Program.Procedure_NLM4_VERS_NLMPROC4_LOCK,
                    NlmSuiteSupport.CreateLockArguments(
                        new byte[] { 0x01 },
                        node.NotesHandle.ToArray(),
                        Encoding.UTF8.GetBytes(callerName + "-oh"),
                        callerName,
                        processId,
                        offset,
                        length,
                        block: false,
                        exclusive: exclusive,
                        reclaim: reclaim,
                        state: 1)),
                cancellationToken).ConfigureAwait(false);
            return new OpenNfsClientBuilder().Build().Locks.ReadLockV4Result(RpcMessageCodec.Encode(reply)).Status;
        }

        internal static async Task<OpenNfsNlmV4Status> NlmTestAsync(
            ClusterStateNode node,
            uint xid,
            string callerName,
            int processId,
            ulong offset,
            ulong length,
            bool exclusive,
            CancellationToken cancellationToken)
        {
            RpcMessageEnvelope reply = await node.NlmService.DispatchAsync(
                NlmSuiteSupport.CreateCall(
                    xid,
                    (uint)NLM_PROG_Program.Procedure_NLM4_VERS_NLMPROC4_TEST,
                    NlmSuiteSupport.CreateTestArguments(
                        new byte[] { 0x02 },
                        node.NotesHandle.ToArray(),
                        Encoding.UTF8.GetBytes(callerName + "-oh"),
                        callerName,
                        processId,
                        offset,
                        length,
                        exclusive)),
                cancellationToken).ConfigureAwait(false);
            return new OpenNfsClientBuilder().Build().Locks.ReadTestV4Result(RpcMessageCodec.Encode(reply)).Status;
        }

        internal static async Task<OpenNfsNlmV4Status> NlmUnlockAsync(
            ClusterStateNode node,
            uint xid,
            string callerName,
            int processId,
            ulong offset,
            ulong length,
            CancellationToken cancellationToken)
        {
            RpcMessageEnvelope reply = await node.NlmService.DispatchAsync(
                NlmSuiteSupport.CreateCall(
                    xid,
                    (uint)NLM_PROG_Program.Procedure_NLM4_VERS_NLMPROC4_UNLOCK,
                    NlmSuiteSupport.CreateUnlockArguments(
                        new byte[] { 0x03 },
                        node.NotesHandle.ToArray(),
                        Encoding.UTF8.GetBytes(callerName + "-oh"),
                        callerName,
                        processId,
                        offset,
                        length)),
                cancellationToken).ConfigureAwait(false);
            return new OpenNfsClientBuilder().Build().Locks.ReadUnlockV4Result(RpcMessageCodec.Encode(reply)).Status;
        }
    }
}
