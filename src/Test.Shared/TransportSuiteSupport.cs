namespace Test.Shared
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Client;
    using OpenNFS.Rpc.Generated;
    using OpenNFS.Rpc.RpcMessages;
    using OpenNFS.Rpc.Transport.Tls;
    using OpenNFS.Rpc.Xdr;

    /// <summary>
    /// Wire helpers shared by the single-port, RPC-with-TLS, and server identity suites.
    /// </summary>
    internal static class TransportSuiteSupport
    {
        internal const uint NfsProgram = 100003;
        internal const uint MountProgram = 100005;
        internal const int Nfs4Ok = 0;
        internal const int Nfs4ErrMinorVersMismatch = 10021;
        internal const uint OpPutRootFh = 24;
        internal const uint OpGetFh = 10;

        internal static RpcMessageEnvelope CreateNullCall(uint xid, uint program, uint version, opaque_auth? credential = null)
        {
            return RpcMessageFactory.CreateCall(xid, program, version, 0, credential: credential);
        }

        internal static opaque_auth CreateAuthTlsCredential(byte[]? body = null)
        {
            return new opaque_auth { flavor = auth_flavor.AUTH_TLS, body = body ?? Array.Empty<byte>() };
        }

        internal static RpcMessageEnvelope CreateCompoundCall(uint xid, byte[] payload)
        {
            return RpcMessageFactory.CreateCall(xid, NfsProgram, 4, 1, procedurePayload: payload);
        }

        /// <summary>
        /// Encodes COMPOUND4args by hand: tag, minorversion, and a list of operations that take no arguments.
        /// </summary>
        internal static byte[] EncodeCompound(string tag, uint minorVersion, params uint[] argumentlessOperations)
        {
            XdrWriter writer = new XdrWriter();
            writer.WriteVariableOpaque(System.Text.Encoding.UTF8.GetBytes(tag));
            writer.WriteUInt32(minorVersion);
            writer.WriteUInt32((uint)argumentlessOperations.Length);
            foreach (uint operation in argumentlessOperations)
            {
                writer.WriteUInt32(operation);
            }

            return writer.ToArray();
        }

        internal static void RequireAccepted(RpcMessageEnvelope reply, accept_stat expected, string subject)
        {
            accept_stat? actual = reply.Header.body?.rbody?.areply?.reply_data?.stat;
            if (reply.Header.body?.rbody?.stat != reply_stat.MSG_ACCEPTED || actual != expected)
            {
                throw new InvalidOperationException(
                    subject + ": expected MSG_ACCEPTED " + expected + " but got " + reply.Header.body?.rbody?.stat + " "
                    + (actual?.ToString() ?? reply.Header.body?.rbody?.rreply?.stat.ToString() + " " + reply.Header.body?.rbody?.rreply?.stat_value) + ".");
            }
        }

        internal static void RequireAuthError(RpcMessageEnvelope reply, auth_stat expected, string subject)
        {
            rejected_reply? rejected = reply.Header.body?.rbody?.rreply;
            if (reply.Header.body?.rbody?.stat != reply_stat.MSG_DENIED
                || rejected?.stat != reject_stat.AUTH_ERROR
                || rejected.stat_value != expected)
            {
                throw new InvalidOperationException(
                    subject + ": expected MSG_DENIED AUTH_ERROR " + expected + " but got " + reply.Header.body?.rbody?.stat + " "
                    + rejected?.stat + " " + rejected?.stat_value + " " + reply.Header.body?.rbody?.areply?.reply_data?.stat + ".");
            }
        }

        internal static void RequireProgMismatch(RpcMessageEnvelope reply, uint low, uint high, string subject)
        {
            RequireAccepted(reply, accept_stat.PROG_MISMATCH, subject);
            accepted_reply_reply_data_mismatch_info? info = reply.Header.body!.rbody!.areply!.reply_data!.mismatch_info;
            if (info is null || info.low != low || info.high != high)
            {
                throw new InvalidOperationException(
                    subject + ": expected PROG_MISMATCH low " + low + " high " + high + " but got " + info?.low + ".." + info?.high + ".");
            }
        }

        internal static bool IsStartTls(RpcMessageEnvelope reply)
        {
            opaque_auth? verifier = reply.Header.body?.rbody?.areply?.verf;
            return reply.Header.body?.rbody?.stat == reply_stat.MSG_ACCEPTED
                && verifier?.flavor == auth_flavor.AUTH_NONE
                && verifier.body is not null
                && System.Text.Encoding.ASCII.GetString(verifier.body) == "STARTTLS";
        }

        internal static CompoundHeader ReadCompoundHeader(RpcMessageEnvelope reply, string subject)
        {
            RequireAccepted(reply, accept_stat.SUCCESS, subject);
            XdrReader reader = new XdrReader(reply.ProcedurePayload);
            int status = reader.ReadInt32();
            byte[] tag = reader.ReadVariableOpaque();
            uint count = reader.ReadUInt32();
            return new CompoundHeader(status, System.Text.Encoding.UTF8.GetString(tag), count, reader.RemainingLength);
        }

        internal static async Task<IReadOnlyList<string>> MountAndListV3Async(
            int mountPort,
            int nfsPort,
            RpcTlsClientOptions? tls,
            CancellationToken cancellationToken)
        {
            OpenNfsClientBuilder mountBuilder = new OpenNfsClientBuilder().WithPrimaryEndpoint("127.0.0.1", mountPort);
            if (tls is not null)
            {
                mountBuilder.WithTls(tls);
            }

            await using OpenNfsClient mountClient = mountBuilder.Build();
            await mountClient.OpenAsync(cancellationToken).ConfigureAwait(false);
            OpenNfsMountV3Result mountResult = await mountClient.Exports.MountV3Async("/data", cancellationToken).ConfigureAwait(false);
            if (!mountResult.IsSuccess || mountResult.RootFileHandle.Length == 0)
            {
                throw new InvalidOperationException("MOUNT v3 of /data did not return a root filehandle.");
            }

            OpenNfsClientBuilder nfsBuilder = new OpenNfsClientBuilder().WithPrimaryEndpoint("127.0.0.1", nfsPort);
            if (tls is not null)
            {
                nfsBuilder.WithTls(tls);
            }

            await using OpenNfsClient nfsClient = nfsBuilder.Build();
            await nfsClient.OpenAsync(cancellationToken).ConfigureAwait(false);
            OpenNfsV3ReadDirectoryResult listing = await nfsClient.Directories.ReadDirectoryV3Async(
                mountResult.RootFileHandle.ToArray(),
                cookie: 0,
                cookieVerifier: new byte[8],
                count: 4096,
                cancellationToken: cancellationToken).ConfigureAwait(false);
            if (!listing.IsSuccess)
            {
                throw new InvalidOperationException("NFSv3 READDIR of the export root failed.");
            }

            return listing.Entries.Select(static entry => entry.Name).Where(static name => name != "." && name != "..").ToList();
        }

        internal sealed class CompoundHeader
        {
            internal CompoundHeader(int status, string tag, uint resultCount, int remainingBytes)
            {
                Status = status;
                Tag = tag;
                ResultCount = resultCount;
                RemainingBytes = remainingBytes;
            }

            internal int Status { get; }

            internal string Tag { get; }

            internal uint ResultCount { get; }

            internal int RemainingBytes { get; }
        }
    }
}
