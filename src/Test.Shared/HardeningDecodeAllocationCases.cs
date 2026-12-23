namespace Test.Shared
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V3.Server.Procedures;
    using OpenNFS.Protocol.V40.Hosting;
    using OpenNFS.Rpc.Generated;
    using OpenNFS.Rpc.RpcMessages;
    using OpenNFS.Rpc.Xdr;
    using OpenNFS.Server;
    using OpenNFS.Server.FileHandles;
    using OpenNFS.Server.FileSystems;
    using OpenNFS.Server.Requests;
    using OpenNFS.Server.Responses;

    /// <summary>
    /// Decode-hardening cases for allocations sized by wire values: a READ count of 0xFFFFFFFF on a small file must not
    /// allocate anything near that size on any listener or in <see cref="LocalNfsFileSystem"/>.
    /// </summary>
    internal static class HardeningDecodeAllocationCases
    {
        private const long AllocationBudget = 64L * 1024L * 1024L;
        private const int FileLength = 100;

        internal static async Task HugeReadCountDoesNotSizeAllocationAsync(CancellationToken cancellationToken)
        {
            string root = DurableFileHandleCases.CreateScratchDirectory();
            try
            {
                string export = Path.Combine(root, "export");
                Directory.CreateDirectory(export);
                string filePath = Path.Combine(export, "data.bin");
                File.WriteAllBytes(filePath, new byte[FileLength]);
                LocalNfsFileSystem fileSystem = new LocalNfsFileSystem();

                // The backend itself: the buffer is sized by the bytes the file can supply.
                NfsReadFileResponse direct = await MeasureAsync(
                    "LocalNfsFileSystem.ReadFileAsync with count 0xFFFFFFFF",
                    () => fileSystem.ReadFileAsync(new NfsReadFileRequest(filePath, 0UL, uint.MaxValue, cancellationToken))).ConfigureAwait(false);
                if (direct.Data.Length != FileLength || !direct.EndOfFile)
                {
                    throw new InvalidOperationException("LocalNfsFileSystem returned " + direct.Data.Length + " bytes for a " + FileLength + "-byte file.");
                }

                OpenNfsServer server = new OpenNfsServerBuilder()
                    .UseFileSystem(fileSystem)
                    .AddExport("/", export)
                    .Build();
                NfsFileHandle handle = await server.CreateFileHandleAsync(new NfsFileHandleTarget("/data.bin", filePath), cancellationToken).ConfigureAwait(false);
                byte[] handleBytes = handle.ToArray();

                // NFSv3 READ (RFC 1813 Section 3.3.6).
                Nfs3ProcedureDispatcher nfs3 = new Nfs3ProcedureDispatcher(Nfs3ProcedureHandlerFactory.CreateDefault(server));
                XdrWriter read3 = new XdrWriter();
                read3.WriteVariableOpaque(handleBytes);
                read3.WriteUInt64(0UL);
                read3.WriteUInt32(uint.MaxValue);
                RpcMessageEnvelope v3Request = CreateCall(100003U, 3U, 6U, read3.ToArray());
                RpcMessageEnvelope v3Reply = await MeasureAsync(
                    "NFSv3 READ with count 0xFFFFFFFF",
                    () => HardeningDecodeHarness.CallAsync(token => nfs3.DispatchAsync(v3Request, token), "NFSv3 READ", cancellationToken)).ConfigureAwait(false);
                HardeningDecodeProgramCases.ExpectAccept(v3Reply, accept_stat.SUCCESS, "NFSv3 READ with count 0xFFFFFFFF");
                int v3Status = new XdrReader(v3Reply.ProcedurePayload).ReadInt32();
                if (v3Status != 0)
                {
                    throw new InvalidOperationException("NFSv3 READ with count 0xFFFFFFFF must succeed with the file's bytes, got status " + v3Status + ".");
                }

                // NFSv4.0 READ with the anonymous stateid (RFC 7530 Section 16.23).
                Func<RpcMessageEnvelope, CancellationToken, Task<RpcMessageEnvelope>> nfs40 = OpenNfsTcpNfs40ServerHost.CreateRequestHandler(server);
                List<byte[]> operations = new List<byte[]>
                {
                    HardeningDecodeCompoundFuzz.EncodePutFileHandle(handleBytes),
                    HardeningDecodeCompoundFuzz.EncodeOperation(25U, writer =>
                    {
                        writer.WriteUInt32(0U);
                        writer.WriteFixedOpaque(new byte[12]);
                        writer.WriteUInt64(0UL);
                        writer.WriteUInt32(uint.MaxValue);
                    }),
                };
                byte[] compound = HardeningDecodeCompoundFuzz.EncodeCompound(Array.Empty<byte>(), 0U, (uint)operations.Count, operations);
                RpcMessageEnvelope v4Request = CreateCall(100003U, 4U, 1U, compound);
                RpcMessageEnvelope v4Reply = await MeasureAsync(
                    "NFSv4.0 READ with count 0xFFFFFFFF",
                    () => HardeningDecodeHarness.CallAsync(token => nfs40(v4Request, token), "NFSv4.0 READ", cancellationToken)).ConfigureAwait(false);
                HardeningDecodeProgramCases.ExpectAccept(v4Reply, accept_stat.SUCCESS, "NFSv4.0 READ with count 0xFFFFFFFF");
                int v4Status = new XdrReader(v4Reply.ProcedurePayload).ReadInt32();
                if (v4Status != 0)
                {
                    throw new InvalidOperationException("NFSv4.0 READ with count 0xFFFFFFFF must succeed with the file's bytes, got status " + v4Status + ".");
                }
            }
            finally
            {
                DurableFileHandleCases.DeleteScratchDirectory(root);
            }
        }

        private static async Task<T> MeasureAsync<T>(string context, Func<Task<T>> action)
        {
            long before = GC.GetTotalAllocatedBytes(precise: true);
            T result = await action().ConfigureAwait(false);
            long allocated = GC.GetTotalAllocatedBytes(precise: true) - before;
            if (allocated > AllocationBudget)
            {
                throw new InvalidOperationException(context + " allocated " + allocated + " bytes for a " + FileLength + "-byte file; the wire count must not size the buffer.");
            }

            return result;
        }

        private static RpcMessageEnvelope CreateCall(uint program, uint version, uint procedure, byte[] payload)
        {
            return RpcMessageFactory.CreateCall(
                xid: 0x48445200U + procedure,
                program: program,
                version: version,
                procedure: procedure,
                credential: HardeningDecodeHarness.CreateAuthSys(),
                verifier: RpcAuthenticationCodec.CreateNone(),
                procedurePayload: payload);
        }
    }
}
