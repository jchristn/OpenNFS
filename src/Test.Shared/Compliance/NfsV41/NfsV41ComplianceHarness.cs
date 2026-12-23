namespace Test.Shared.Compliance
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V41.Generated;
    using OpenNFS.Rpc.Xdr;
    using Test.Shared.Infrastructure;

    /// <summary>
    /// An in-process NFSv4.1 server (<see cref="Nfs41WireTestServer"/>) and one raw wire client with an established
    /// session, plus helpers the NFSv4.1 compliance cases share. Not thread safe; one per case.
    /// </summary>
    internal sealed class NfsV41ComplianceHarness : IAsyncDisposable
    {
        /// <summary>Attribute number of <c>type</c> (RFC 8881 5.8.1.2).</summary>
        internal const uint TypeAttribute = 1;

        /// <summary>Attribute number of <c>size</c>.</summary>
        internal const uint SizeAttribute = 4;

        /// <summary>Attribute number of <c>fileid</c>.</summary>
        internal const uint FileIdAttribute = 20;

        /// <summary>Attribute number of <c>mode</c>.</summary>
        internal const uint ModeAttribute = 33;

        private readonly List<Nfs41WireTestClient> _ExtraClients = new List<Nfs41WireTestClient>();
        private int _OwnerCounter;

        private NfsV41ComplianceHarness(Nfs41WireTestServer server, Nfs41WireTestClient client)
        {
            Server = server;
            Client = client;
        }

        /// <summary>Gets the server.</summary>
        internal Nfs41WireTestServer Server { get; }

        /// <summary>Gets the client with an established session (RECLAIM_COMPLETE sent).</summary>
        internal Nfs41WireTestClient Client { get; }

        /// <summary>
        /// Starts a server over a temporary export and establishes a client session.
        /// </summary>
        /// <param name="cancellationToken">Cancellation.</param>
        /// <param name="readOnly">Whether the export is read-only.</param>
        /// <returns>The harness.</returns>
        internal static async Task<NfsV41ComplianceHarness> StartAsync(CancellationToken cancellationToken, bool readOnly = false)
        {
            Nfs41WireTestServer server = Nfs41WireTestServer.Start(TimeSpan.FromSeconds(90), TimeSpan.Zero, readOnly);
            try
            {
                Nfs41WireTestClient client = await Nfs41WireTestClient.ConnectAsync(server.Port, cancellationToken).ConfigureAwait(false);
                await client.EstablishAsync("compliance-" + Guid.NewGuid().ToString("N"), cancellationToken).ConfigureAwait(false);
                return new NfsV41ComplianceHarness(server, client);
            }
            catch
            {
                await server.DisposeAsync().ConfigureAwait(false);
                throw;
            }
        }

        /// <summary>
        /// Connects another raw client to the server, optionally establishing a session.
        /// </summary>
        /// <param name="establish">Whether to run EXCHANGE_ID, CREATE_SESSION and RECLAIM_COMPLETE.</param>
        /// <param name="cancellationToken">Cancellation.</param>
        /// <returns>The client; disposed with the harness.</returns>
        internal async Task<Nfs41WireTestClient> ConnectAsync(bool establish, CancellationToken cancellationToken)
        {
            Nfs41WireTestClient client = await Nfs41WireTestClient.ConnectAsync(Server.Port, cancellationToken).ConfigureAwait(false);
            _ExtraClients.Add(client);
            if (establish)
            {
                await client.EstablishAsync("compliance-extra-" + Guid.NewGuid().ToString("N"), cancellationToken).ConfigureAwait(false);
            }

            return client;
        }

        /// <summary>Sends SEQUENCE plus the operations in the harness session.</summary>
        /// <param name="cancellationToken">Cancellation.</param>
        /// <param name="operations">Operations after SEQUENCE.</param>
        /// <returns>The reply.</returns>
        internal Task<COMPOUND4res> SendAsync(CancellationToken cancellationToken, params nfs_argop4[] operations)
        {
            return Client.SendInSessionAsync(cancellationToken, operations);
        }

        /// <summary>Gets a fresh open-owner name.</summary>
        /// <returns>The owner bytes.</returns>
        internal byte[] NextOwner()
        {
            _OwnerCounter++;
            return Encoding.ASCII.GetBytes("owner-" + _OwnerCounter);
        }

        /// <summary>Writes a file directly into the export directory.</summary>
        /// <param name="relativePath">Path below the export.</param>
        /// <param name="content">Content.</param>
        internal void WriteHostFile(string relativePath, string content)
        {
            string path = Server.ExportPath(relativePath);
            string? directory = Path.GetDirectoryName(path);
            if (directory is not null)
            {
                Directory.CreateDirectory(directory);
            }

            File.WriteAllText(path, content);
        }

        /// <summary>Creates a directory directly in the export directory.</summary>
        /// <param name="relativePath">Path below the export.</param>
        internal void MakeHostDirectory(string relativePath)
        {
            Directory.CreateDirectory(Server.ExportPath(relativePath));
        }

        /// <summary>Gets the filehandle of a path below the export root ("" for the root).</summary>
        /// <param name="relativePath">Slash-separated path.</param>
        /// <param name="cancellationToken">Cancellation.</param>
        /// <returns>The filehandle.</returns>
        internal async Task<byte[]> HandleOfAsync(string relativePath, CancellationToken cancellationToken)
        {
            List<nfs_argop4> operations = new List<nfs_argop4> { Nfs41WireOps.PutRootFh() };
            foreach (string part in relativePath.Split('/', StringSplitOptions.RemoveEmptyEntries))
            {
                operations.Add(Nfs41WireOps.Lookup(part));
            }

            operations.Add(Nfs41WireOps.GetFh());
            COMPOUND4res result = await SendAsync(cancellationToken, operations.ToArray()).ConfigureAwait(false);
            Nfs41WireAssert.Final(result, nfsstat4.NFS4_OK, "PUTROOTFH, LOOKUP and GETFH of '" + relativePath + "'");
            return result.resarray![result.resarray.Length - 1].opgetfh!.resok4!.@object!.Value!;
        }

        /// <summary>Opens (creating if needed, UNCHECKED4) a file in the export root for read and write.</summary>
        /// <param name="name">File name.</param>
        /// <param name="cancellationToken">Cancellation.</param>
        /// <returns>The handle and open stateid.</returns>
        internal Task<NfsV41ComplianceFile> OpenFileAsync(string name, CancellationToken cancellationToken)
        {
            return OpenFileAsync(name, Nfs41WireOps.ShareAccessBoth, Nfs41WireOps.ShareDenyNone, NextOwner(), cancellationToken);
        }

        /// <summary>Opens (creating if needed, UNCHECKED4) a file in the export root.</summary>
        /// <param name="name">File name.</param>
        /// <param name="access">Share access.</param>
        /// <param name="deny">Share deny.</param>
        /// <param name="owner">Open owner.</param>
        /// <param name="cancellationToken">Cancellation.</param>
        /// <returns>The handle and open stateid.</returns>
        internal async Task<NfsV41ComplianceFile> OpenFileAsync(string name, uint access, uint deny, byte[] owner, CancellationToken cancellationToken)
        {
            COMPOUND4res result = await SendAsync(
                cancellationToken,
                Nfs41WireOps.PutRootFh(),
                Nfs41WireOps.Open(name, access, deny, owner, true, createmode4.UNCHECKED4, null),
                Nfs41WireOps.GetFh()).ConfigureAwait(false);
            Nfs41WireAssert.Final(result, nfsstat4.NFS4_OK, "OPEN of '" + name + "'");
            return new NfsV41ComplianceFile(
                result.resarray![3].opgetfh!.resok4!.@object!.Value!,
                result.resarray[2].opopen!.resok4!.stateid!);
        }

        /// <summary>Builds a GETATTR bitmap with the given attribute numbers.</summary>
        /// <param name="attributes">Attribute numbers.</param>
        /// <returns>The bitmap words.</returns>
        internal static uint[] Words(params uint[] attributes)
        {
            uint[] words = new uint[3];
            for (int index = 0; index < attributes.Length; index++)
            {
                words[attributes[index] / 32] |= 1U << (int)(attributes[index] % 32);
            }

            return words;
        }

        /// <summary>Gets the result of an operation, asserting its index exists.</summary>
        /// <param name="result">Reply.</param>
        /// <param name="index">Index.</param>
        /// <returns>The result.</returns>
        internal static nfs_resop4 At(COMPOUND4res result, int index)
        {
            Nfs41WireAssert.True(result.resarray is not null && result.resarray.Length > index, "Expected at least " + (index + 1) + " results.");
            return result.resarray![index];
        }

        /// <summary>
        /// Builds a raw COMPOUND whose SEQUENCE is valid and whose next operation is the given opcode followed by
        /// argument bytes cut short, so the server must answer that operation with NFS4ERR_BADXDR.
        /// </summary>
        /// <param name="client">Client whose session to use.</param>
        /// <param name="operation">Operation with arguments to truncate.</param>
        /// <returns>The COMPOUND payload.</returns>
        internal static byte[] TruncatedCompound(Nfs41WireTestClient client, nfs_argop4 operation)
        {
            XdrWriter operationWriter = new XdrWriter();
            operation.WriteTo(operationWriter);
            byte[] encoded = operationWriter.ToArray();

            XdrWriter writer = new XdrWriter();
            writer.WriteVariableOpaque(Encoding.ASCII.GetBytes("badxdr"));
            writer.WriteUInt32(1U);
            writer.WriteUInt32(2U);
            client.NextSequence(0, false).WriteTo(writer);
            byte[] header = writer.ToArray();

            // Keep the opcode and drop the last argument word, so decoding the arguments runs out of data.
            int keep = Math.Max(4, encoded.Length - 4);
            byte[] payload = new byte[header.Length + keep];
            Buffer.BlockCopy(header, 0, payload, 0, header.Length);
            Buffer.BlockCopy(encoded, 0, payload, header.Length, keep);
            return payload;
        }

        /// <inheritdoc />
        public async ValueTask DisposeAsync()
        {
            for (int index = 0; index < _ExtraClients.Count; index++)
            {
                await _ExtraClients[index].DisposeAsync().ConfigureAwait(false);
            }

            await Client.DisposeAsync().ConfigureAwait(false);
            await Server.DisposeAsync().ConfigureAwait(false);
        }
    }
}
