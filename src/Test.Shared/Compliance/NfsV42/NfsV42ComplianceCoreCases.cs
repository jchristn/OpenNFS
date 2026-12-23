namespace Test.Shared.Compliance
{
    using System;
    using System.Collections.Generic;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V42.Generated;
    using OpenNFS.Rpc.Generated;
    using OpenNFS.Rpc.RpcMessages;
    using OpenNFS.Rpc.Xdr;
    using Touchstone.Core;

    /// <summary>
    /// NFSv4.2 server cases for the procedures and the COMPOUND framing: NULL, COMPOUND (tag, minor version, empty
    /// COMPOUND, GARBAGE_ARGS), ILLEGAL, and NFS4ERR_BADXDR in the arm of the operation whose arguments fail to decode.
    /// </summary>
    internal static class NfsV42ComplianceCoreCases
    {
        private const ComplianceProtocol Protocol = ComplianceProtocol.NfsV42;

        /// <summary>Adds the cases.</summary>
        /// <param name="cases">Destination.</param>
        internal static void AddTo(List<TestCaseDescriptor> cases)
        {
            cases.Add(ComplianceCases.Server(Protocol, "Server.NULL.ReturnsVoid", "NULL is accepted with an empty reply body (RFC 7862 16 via RFC 8881 16.1)", new[] { "NULL" }, NullReturnsVoidAsync));
            cases.Add(ComplianceCases.Server(Protocol, "Server.COMPOUND.GarbageArgs", "A COMPOUND body that is not a COMPOUND4args gets RPC GARBAGE_ARGS (RFC 5531 9, RFC 8881 16.2)", new[] { "COMPOUND" }, CompoundGarbageArgsAsync));
            cases.Add(ComplianceCases.Server(Protocol, "Server.COMPOUND.MinorVersionMismatch", "A COMPOUND with minorversion 3 gets NFS4ERR_MINOR_VERS_MISMATCH, the tag echoed and an empty resarray (RFC 8881 16.2.3)", new[] { "COMPOUND" }, CompoundMinorVersionMismatchAsync, new[] { "COMPOUND:NFS4ERR_MINOR_VERS_MISMATCH" }));
            cases.Add(ComplianceCases.Server(Protocol, "Server.COMPOUND.EmptyAndTag", "An empty COMPOUND gets NFS4_OK with no results, and every reply echoes the request tag (RFC 8881 16.2.3)", new[] { "COMPOUND" }, CompoundEmptyAndTagAsync));
            cases.Add(ComplianceCases.Server(Protocol, "Server.ILLEGAL.UndefinedOperation", "Operation numbers 2, 72 and OP_ILLEGAL (10044) get the OP_ILLEGAL arm with NFS4ERR_OP_ILLEGAL after the results before them (RFC 8881 15.2, 18.52.3)", new[] { "ILLEGAL" }, IllegalUndefinedOperationAsync, new[] { "ILLEGAL:NFS4ERR_OP_ILLEGAL" }));
            cases.Add(ComplianceCases.Server(Protocol, "Server.BADXDR.TruncatedArguments", "Truncated arguments of every dispatched operation get NFS4ERR_BADXDR in that operation's arm (RFC 8881 15.2, 16.2.3)", BadXdrEntries(), BadXdrTruncatedArgumentsAsync, BadXdrErrors()));
        }

        private static readonly string[] BadXdrOperationNames = new[]
        {
            "EXCHANGE_ID", "CREATE_SESSION", "DESTROY_SESSION", "DESTROY_CLIENTID", "BIND_CONN_TO_SESSION", "SEQUENCE",
            "PUTFH", "LOOKUP", "ALLOCATE", "DEALLOCATE", "SEEK", "READ_PLUS", "COPY", "CLONE", "IO_ADVISE",
        };

        private static IReadOnlyList<string> BadXdrEntries()
        {
            return BadXdrOperationNames;
        }

        private static IReadOnlyList<string> BadXdrErrors()
        {
            List<string> errors = new List<string>();
            for (int index = 0; index < BadXdrOperationNames.Length; index++)
            {
                errors.Add(BadXdrOperationNames[index] + ":NFS4ERR_BADXDR");
            }

            return errors;
        }

        private static Task NullReturnsVoidAsync(CancellationToken cancellationToken)
        {
            return Nfs42ComplianceFixture.RunAsync(false, async (fixture, token) =>
            {
                RpcMessageEnvelope reply = await fixture.Client.CallAsync(0U, Array.Empty<byte>(), token).ConfigureAwait(false);
                Nfs42ComplianceAssert.Equal(accept_stat.SUCCESS, Nfs42ComplianceWireClient.AcceptStatusOf(reply) ?? accept_stat.SYSTEM_ERR, "NULL must be accepted (RFC 8881 16.1).");
                Nfs42ComplianceAssert.Equal(0, reply.ProcedurePayload.Length, "NULL returns void (RFC 8881 16.1.2).");
            }, cancellationToken);
        }

        private static Task CompoundGarbageArgsAsync(CancellationToken cancellationToken)
        {
            return Nfs42ComplianceFixture.RunAsync(false, async (fixture, token) =>
            {
                // A tag length of 64 with no tag bytes behind it.
                RpcMessageEnvelope reply = await fixture.Client.CallAsync(1U, new byte[] { 0, 0, 0, 64 }, token).ConfigureAwait(false);
                Nfs42ComplianceAssert.Equal(accept_stat.GARBAGE_ARGS, Nfs42ComplianceWireClient.AcceptStatusOf(reply) ?? accept_stat.SYSTEM_ERR, "A COMPOUND header that does not decode is GARBAGE_ARGS (RFC 5531 9).");
            }, cancellationToken);
        }

        private static Task CompoundMinorVersionMismatchAsync(CancellationToken cancellationToken)
        {
            return Nfs42ComplianceFixture.RunAsync(false, async (fixture, token) =>
            {
                byte[] body = Nfs42ComplianceWireClient.EncodeCompound("minor-three", 3U, new[] { Nfs42ComplianceXdr.Encode(Nfs42ComplianceOps.PutRootFh()) });
                COMPOUND4res result = await fixture.Client.SendBodyAsync(body, token).ConfigureAwait(false);
                Nfs42ComplianceAssert.Equal(nfsstat4.NFS4ERR_MINOR_VERS_MISMATCH, result.status ?? nfsstat4.NFS4_OK, "minorversion 3 (RFC 8881 16.2.3).");
                Nfs42ComplianceAssert.Equal(0, result.resarray?.Length ?? -1, "NFS4ERR_MINOR_VERS_MISMATCH carries a zero-length resarray (RFC 8881 16.2.3).");
                Nfs42ComplianceAssert.Bytes(Encoding.UTF8.GetBytes("minor-three"), result.tag?.Value?.Value ?? Array.Empty<byte>(), "The tag is echoed (RFC 8881 16.2.3).");
            }, cancellationToken);
        }

        private static Task CompoundEmptyAndTagAsync(CancellationToken cancellationToken)
        {
            return Nfs42ComplianceFixture.RunAsync(false, async (fixture, token) =>
            {
                COMPOUND4res empty = await fixture.Client.SendBodyAsync(Nfs42ComplianceWireClient.EncodeCompound("empty", 2U, Array.Empty<byte[]>()), token).ConfigureAwait(false);
                Nfs42ComplianceAssert.Equal(nfsstat4.NFS4_OK, empty.status ?? nfsstat4.NFS4ERR_SERVERFAULT, "An empty COMPOUND succeeds (RFC 8881 16.2.3).");
                Nfs42ComplianceAssert.Equal(0, empty.resarray?.Length ?? -1, "An empty COMPOUND has no results.");
                Nfs42ComplianceAssert.Bytes(Encoding.UTF8.GetBytes("empty"), empty.tag?.Value?.Value ?? Array.Empty<byte>(), "The tag is echoed (RFC 8881 16.2.3).");

                List<byte[]> operations = new List<byte[]>
                {
                    Nfs42ComplianceXdr.Encode(fixture.Client.NextSequence(0U, false)),
                    Nfs42ComplianceXdr.Encode(Nfs42ComplianceOps.PutRootFh()),
                };
                COMPOUND4res tagged = await fixture.Client.SendBodyAsync(Nfs42ComplianceWireClient.EncodeCompound("tag-\u00e9cho", 2U, operations), token).ConfigureAwait(false);
                Nfs42ComplianceAssert.AllOk(tagged, 2, "SEQUENCE, PUTROOTFH");
                Nfs42ComplianceAssert.Bytes(Encoding.UTF8.GetBytes("tag-\u00e9cho"), tagged.tag?.Value?.Value ?? Array.Empty<byte>(), "The tag is echoed byte for byte (RFC 8881 16.2.3).");
            }, cancellationToken);
        }

        private static Task IllegalUndefinedOperationAsync(CancellationToken cancellationToken)
        {
            return Nfs42ComplianceFixture.RunAsync(false, async (fixture, token) =>
            {
                uint[] undefined = new uint[] { 2U, 72U, 10044U };
                for (int index = 0; index < undefined.Length; index++)
                {
                    XdrWriter writer = new XdrWriter();
                    writer.WriteUInt32(undefined[index]);
                    List<byte[]> operations = new List<byte[]>
                    {
                        Nfs42ComplianceXdr.Encode(fixture.Client.NextSequence(0U, false)),
                        Nfs42ComplianceXdr.Encode(Nfs42ComplianceOps.PutRootFh()),
                        writer.ToArray(),
                    };
                    COMPOUND4res result = await fixture.Client.SendEncodedAsync(operations, token).ConfigureAwait(false);
                    Nfs42ComplianceAssert.Last(result, 3, nfs_opnum4.OP_ILLEGAL, nfsstat4.NFS4ERR_OP_ILLEGAL, "RFC 8881 15.2, 18.52.3, operation " + undefined[index]);

                    COMPOUND4res alone = await fixture.Client.SendEncodedAsync(new[] { writer.ToArray() }, token).ConfigureAwait(false);
                    Nfs42ComplianceAssert.Last(alone, 1, nfs_opnum4.OP_ILLEGAL, nfsstat4.NFS4ERR_OP_ILLEGAL, "RFC 8881 18.52.3, operation " + undefined[index] + " outside a session");
                }
            }, cancellationToken);
        }

        private static Task BadXdrTruncatedArgumentsAsync(CancellationToken cancellationToken)
        {
            return Nfs42ComplianceFixture.RunAsync(true, async (fixture, token) =>
            {
                byte[] sessionId = fixture.Client.SessionId;
                nfs_argop4[] alone = new nfs_argop4[]
                {
                    Nfs42ComplianceOps.ExchangeId(Encoding.UTF8.GetBytes("badxdr"), new byte[8], Nfs42ComplianceOps.UseNonPnfs),
                    Nfs42ComplianceOps.CreateSession(fixture.Client.ClientId, 9U),
                    Nfs42ComplianceOps.DestroySession(sessionId),
                    Nfs42ComplianceOps.DestroyClientId(fixture.Client.ClientId),
                    Nfs42ComplianceOps.BindConnection(sessionId, channel_dir_from_client4.CDFC4_FORE),
                    Nfs42ComplianceOps.Sequence(sessionId, 0U, 1U, 0U, false),
                };
                for (int index = 0; index < alone.Length; index++)
                {
                    byte[] truncated = Truncate(Nfs42ComplianceXdr.Encode(alone[index]));
                    COMPOUND4res result = await fixture.Client.SendEncodedAsync(new[] { truncated }, token).ConfigureAwait(false);
                    Nfs42ComplianceAssert.Last(result, 1, alone[index].argop!.Value, nfsstat4.NFS4ERR_BADXDR, "RFC 8881 15.2, truncated " + alone[index].argop);
                }

                nfs_argop4[] inSession = new nfs_argop4[]
                {
                    Nfs42ComplianceOps.PutFh(fixture.Context.FileHandle),
                    Nfs42ComplianceOps.Lookup("file"),
                    Nfs42ComplianceOps.Allocate(0UL, 1UL),
                    Nfs42ComplianceOps.Deallocate(0UL, 1UL),
                    Nfs42ComplianceOps.Seek(0UL, data_content4.NFS4_CONTENT_DATA),
                    Nfs42ComplianceOps.ReadPlus(0UL, 4U),
                    Nfs42ComplianceOps.Copy(0UL, 0UL, 1UL, false, true, Array.Empty<netloc4>()),
                    Nfs42ComplianceOps.Clone(0UL, 0UL, 1UL),
                    Nfs42ComplianceOps.IoAdvise(0UL, 1UL, 1U),
                };
                for (int index = 0; index < inSession.Length; index++)
                {
                    List<byte[]> operations = new List<byte[]>
                    {
                        Nfs42ComplianceXdr.Encode(Nfs42ComplianceOps.PutRootFh()),
                        Truncate(Nfs42ComplianceXdr.Encode(inSession[index])),
                    };
                    COMPOUND4res result = await fixture.Client.SendEncodedInSessionAsync(operations, token).ConfigureAwait(false);
                    Nfs42ComplianceAssert.Last(result, 3, inSession[index].argop!.Value, nfsstat4.NFS4ERR_BADXDR, "RFC 8881 15.2, truncated " + inSession[index].argop);
                }
            }, cancellationToken);
        }

        private static byte[] Truncate(byte[] operation)
        {
            byte[] truncated = new byte[operation.Length - 4];
            Buffer.BlockCopy(operation, 0, truncated, 0, truncated.Length);
            return truncated;
        }
    }
}
