namespace Test.Shared
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Text;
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

    /// <summary>
    /// Decode-hardening cases for file handles the client wrote itself: an intrinsic handle whose fields could not have been
    /// written by <see cref="IntrinsicHandleProvider"/> resolves to nothing instead of throwing.
    /// </summary>
    internal static class HardeningDecodeHandleCases
    {
        private const int Nfs3ErrBadHandle = 10001;
        private const int Nfs3ErrStale = 70;
        private const int Nfs4ErrBadHandle = 10001;
        private const int Nfs4ErrStale = 70;

        internal static async Task MalformedIntrinsicHandlesNameNothingAsync(CancellationToken cancellationToken)
        {
            string root = DurableFileHandleCases.CreateScratchDirectory();
            try
            {
                string export = Path.Combine(root, "export");
                Directory.CreateDirectory(export);
                File.WriteAllText(Path.Combine(export, "inside.txt"), "inside");
                LocalNfsFileSystem fileSystem = new LocalNfsFileSystem();
                OpenNfsServer server = new OpenNfsServerBuilder()
                    .UseFileSystem(fileSystem)
                    .AddExport("/", export)
                    .Build();
                Nfs3ProcedureDispatcher nfs3 = new Nfs3ProcedureDispatcher(Nfs3ProcedureHandlerFactory.CreateDefault(server));
                Func<RpcMessageEnvelope, CancellationToken, Task<RpcMessageEnvelope>> nfs40 = OpenNfsTcpNfs40ServerHost.CreateRequestHandler(server);

                // A legitimate handle still works.
                NfsFileHandle inside = await server.CreateFileHandleAsync(new NfsFileHandleTarget("/inside.txt", Path.Combine(export, "inside.txt")), cancellationToken).ConfigureAwait(false);
                int insideStatus = await GetAttrV3Async(nfs3, inside.ToArray(), cancellationToken).ConfigureAwait(false);
                if (insideStatus != 0)
                {
                    throw new InvalidOperationException("GETATTR of an issued handle must succeed, got " + insideStatus + ".");
                }

                List<KeyValuePair<string, byte[]>> forged = new List<KeyValuePair<string, byte[]>>
                {
                    new KeyValuePair<string, byte[]>("an empty source path", Forge("/", string.Empty, string.Empty, string.Empty)),
                    new KeyValuePair<string, byte[]>("a relative export path", Forge("x", export, string.Empty, string.Empty)),
                    new KeyValuePair<string, byte[]>("half of a stable identity", Forge("/", export, string.Empty, "v")),
                    new KeyValuePair<string, byte[]>("half of a stable identity (scheme only)", Forge("/", export, "s", string.Empty)),
                    new KeyValuePair<string, byte[]>("a host file outside the export", Forge("/", "/etc/hosts", string.Empty, string.Empty)),
                    new KeyValuePair<string, byte[]>("a sibling of the export", Forge("/", Path.Combine(root, "export2", "inside.txt"), string.Empty, string.Empty)),
                    new KeyValuePair<string, byte[]>("a .. component", Forge("/", Path.Combine(export, "..", "outside.txt"), string.Empty, string.Empty)),
                    new KeyValuePair<string, byte[]>("the export's parent", Forge("/", root, string.Empty, string.Empty)),
                    new KeyValuePair<string, byte[]>("the inside file without an authenticator", Forge("/inside.txt", Path.Combine(export, "inside.txt"), string.Empty, string.Empty)),
                };

                foreach (KeyValuePair<string, byte[]> item in forged)
                {
                    // A handle longer than NFS3_FHSIZE (a deep scratch path) cannot be sent over NFSv3 at all.
                    int v3 = item.Value.Length <= 64 ? await GetAttrV3Async(nfs3, item.Value, cancellationToken).ConfigureAwait(false) : Nfs3ErrStale;
                    if (v3 != Nfs3ErrStale && v3 != Nfs3ErrBadHandle)
                    {
                        throw new InvalidOperationException("NFSv3 GETATTR of a forged handle with " + item.Key + " must be NFS3ERR_STALE or NFS3ERR_BADHANDLE, got " + v3 + ".");
                    }

                    int v4 = await GetAttrV40Async(nfs40, item.Value, cancellationToken).ConfigureAwait(false);
                    if (v4 != Nfs4ErrStale && v4 != Nfs4ErrBadHandle)
                    {
                        throw new InvalidOperationException("NFSv4.0 PUTFH of a forged handle with " + item.Key + " must be NFS4ERR_STALE or NFS4ERR_BADHANDLE, got " + v4 + ".");
                    }
                }
            }
            finally
            {
                DurableFileHandleCases.DeleteScratchDirectory(root);
            }
        }

        private static byte[] Forge(string exportPath, string sourcePath, string scheme, string value)
        {
            return Encoding.UTF8.GetBytes("ONFSH1\0" + exportPath + "\0" + sourcePath + "\0" + scheme + "\0" + value);
        }

        private static async Task<int> GetAttrV3Async(Nfs3ProcedureDispatcher nfs3, byte[] handle, CancellationToken cancellationToken)
        {
            XdrWriter writer = new XdrWriter();
            writer.WriteVariableOpaque(handle);
            RpcMessageEnvelope request = CreateCall(3U, 1U, writer.ToArray());
            RpcMessageEnvelope reply = await HardeningDecodeHarness.CallAsync(token => nfs3.DispatchAsync(request, token), "NFSv3 GETATTR of a forged handle", cancellationToken).ConfigureAwait(false);
            HardeningDecodeProgramCases.ExpectAccept(reply, accept_stat.SUCCESS, "NFSv3 GETATTR of a forged handle");
            return new XdrReader(reply.ProcedurePayload).ReadInt32();
        }

        private static async Task<int> GetAttrV40Async(
            Func<RpcMessageEnvelope, CancellationToken, Task<RpcMessageEnvelope>> nfs40,
            byte[] handle,
            CancellationToken cancellationToken)
        {
            List<byte[]> operations = new List<byte[]>
            {
                HardeningDecodeCompoundFuzz.EncodePutFileHandle(handle),
                HardeningDecodeCompoundFuzz.EncodeOperation(9U, writer =>
                {
                    writer.WriteUInt32(1U);
                    writer.WriteUInt32(0x0000001AU);
                }),
            };
            RpcMessageEnvelope request = CreateCall(4U, 1U, HardeningDecodeCompoundFuzz.EncodeCompound(Array.Empty<byte>(), 0U, 2U, operations));
            RpcMessageEnvelope reply = await HardeningDecodeHarness.CallAsync(token => nfs40(request, token), "NFSv4.0 PUTFH of a forged handle", cancellationToken).ConfigureAwait(false);
            HardeningDecodeProgramCases.ExpectAccept(reply, accept_stat.SUCCESS, "NFSv4.0 PUTFH of a forged handle");
            return new XdrReader(reply.ProcedurePayload).ReadInt32();
        }

        private static RpcMessageEnvelope CreateCall(uint version, uint procedure, byte[] payload)
        {
            return RpcMessageFactory.CreateCall(
                xid: 0x48444800U + procedure,
                program: 100003U,
                version: version,
                procedure: procedure,
                credential: HardeningDecodeHarness.CreateAuthSys(),
                verifier: RpcAuthenticationCodec.CreateNone(),
                procedurePayload: payload);
        }
    }
}
