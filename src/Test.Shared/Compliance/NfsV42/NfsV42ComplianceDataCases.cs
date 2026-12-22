namespace Test.Shared.Compliance
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V42.Generated;
    using OpenNFS.Rpc.Xdr;
    using Touchstone.Core;

    /// <summary>
    /// NFSv4.2 server cases for the RFC 7862 operations the listener implements: ALLOCATE, DEALLOCATE, SEEK, READ_PLUS,
    /// COPY (intra-server), CLONE and IO_ADVISE. Each has a success case checking every reply field, the errors the
    /// server can be driven to, and known violations recorded as skipped cases.
    /// </summary>
    internal static class NfsV42ComplianceDataCases
    {
        private const ComplianceProtocol Protocol = ComplianceProtocol.NfsV42;
        private const uint SequentialHint = 1U << (int)IO_ADVISE_type4.IO_ADVISE4_SEQUENTIAL;
        private const uint WillNeedHint = 1U << (int)IO_ADVISE_type4.IO_ADVISE4_WILLNEED;

        private static readonly string[] DataOperationNames = new[] { "ALLOCATE", "DEALLOCATE", "SEEK", "READ_PLUS", "COPY", "CLONE", "IO_ADVISE" };

        private static readonly string[] SparseOperationNames = new[] { "ALLOCATE", "DEALLOCATE", "SEEK", "READ_PLUS", "CLONE" };

        private static readonly string[] CapabilityOperationNames = new[] { "ALLOCATE", "DEALLOCATE", "SEEK", "READ_PLUS", "COPY", "CLONE" };

        /// <summary>Adds the cases.</summary>
        /// <param name="cases">Destination.</param>
        internal static void AddTo(List<TestCaseDescriptor> cases)
        {
            cases.Add(ComplianceCases.Server(Protocol, "Server.ALLOCATE.Success", "ALLOCATE of a range past EOF succeeds and extends the file without changing its data (RFC 7862 15.1.3)", new[] { "ALLOCATE" }, AllocateSuccessAsync));
            cases.Add(ComplianceCases.Server(Protocol, "Server.DEALLOCATE.Success", "DEALLOCATE succeeds and the range reads back as zeros (RFC 7862 15.4.3)", new[] { "DEALLOCATE" }, DeallocateSuccessAsync));
            cases.Add(ComplianceCases.Server(Protocol, "Server.SEEK.Success", "SEEK for data at 0 returns 0 with sr_eof FALSE; SEEK for a hole finds the virtual hole at EOF (RFC 7862 15.11.3)", new[] { "SEEK" }, SeekSuccessAsync));
            cases.Add(ComplianceCases.Server(Protocol, "Server.READ_PLUS.Success", "READ_PLUS returns data segments with their offsets and sets rpr_eof only when the read reaches EOF (RFC 7862 15.10.3)", new[] { "READ_PLUS" }, ReadPlusSuccessAsync));
            cases.Add(ComplianceCases.Server(Protocol, "Server.COPY.Success", "A synchronous intra-server COPY returns no wr_callback_id, wr_count, a stable wr_committed and the requirements it met (RFC 7862 15.2.3)", new[] { "COPY", "SAVEFH" }, CopySuccessAsync));
            cases.Add(ComplianceCases.Server(Protocol, "Server.COPY.InterServerNotSupported", "COPY with a ca_source_server list (inter-server) gets NFS4ERR_NOTSUPP from a server without inter-server copy (RFC 7862 15.2.3; Table 2 does not list NFS4ERR_NOTSUPP for COPY)", new[] { "COPY" }, CopyInterServerAsync));
            cases.Add(ComplianceCases.Server(Protocol, "Server.CLONE.Success", "CLONE copies the range from the saved to the current filehandle (RFC 7862 15.13.3)", new[] { "CLONE", "SAVEFH" }, CloneSuccessAsync));
            cases.Add(ComplianceCases.Server(Protocol, "Server.IO_ADVISE.Success", "IO_ADVISE succeeds and returns only hints the client sent (RFC 7862 15.5.3)", new[] { "IO_ADVISE" }, IoAdviseSuccessAsync));
            cases.Add(ComplianceCases.Server(Protocol, "Server.DataOps.NoFileHandle", "ALLOCATE, DEALLOCATE, SEEK, READ_PLUS, COPY, CLONE and IO_ADVISE without a current filehandle, and COPY and CLONE without a saved one, get NFS4ERR_NOFILEHANDLE (RFC 7862 11.2, RFC 8881 15.1.2.8)", DataOperationNames, NoFileHandleAsync, Errors(DataOperationNames, "NFS4ERR_NOFILEHANDLE")));
            cases.Add(ComplianceCases.Server(Protocol, "Server.DataOps.NotSupportedWithoutHost", "A host without sparse-file or copy support gets NFS4ERR_NOTSUPP for ALLOCATE, DEALLOCATE, SEEK, READ_PLUS, COPY and CLONE (RFC 7862 13, 15.1.3)", CapabilityOperationNames, NotSupportedWithoutHostAsync, Errors(SparseOperationNames, "NFS4ERR_NOTSUPP")));
            cases.Add(ComplianceCases.Server(Protocol, "Server.DataOps.IsDirectory", "ALLOCATE, DEALLOCATE, SEEK, READ_PLUS, COPY and CLONE on a directory get NFS4ERR_ISDIR (RFC 7862 11.2, RFC 8881 15.1.2.5)", CapabilityOperationNames, IsDirectoryAsync, Errors(CapabilityOperationNames, "NFS4ERR_ISDIR"), skipReason: "Known violation: the NFSv4.2 data operations pass a directory's path to the host instead of answering NFS4ERR_ISDIR (RFC 7862 11.2)."));
            cases.Add(ComplianceCases.Server(Protocol, "Server.DataOps.BadStateId", "ALLOCATE, DEALLOCATE, SEEK, READ_PLUS, COPY and CLONE with a stateid the server never issued get NFS4ERR_BAD_STATEID (RFC 7862 11.2, RFC 8881 8.2.4)", CapabilityOperationNames, BadStateIdAsync, Errors(CapabilityOperationNames, "NFS4ERR_BAD_STATEID"), skipReason: "Known violation: the NFSv4.2 listener has no OPEN or LOCK, so it validates no stateid and accepts any (RFC 8881 8.2.4)."));
            cases.Add(ComplianceCases.Server(Protocol, "Server.COPY.SourceBeyondEof", "COPY whose source offset plus count is past the source EOF gets NFS4ERR_INVAL (RFC 7862 15.2.3)", new[] { "COPY" }, CopyBeyondEofAsync, new[] { "COPY:NFS4ERR_INVAL" }, skipReason: "Known violation: COPY passes the range to the host without checking it against the source size (RFC 7862 15.2.3)."));
            cases.Add(ComplianceCases.Server(Protocol, "Server.SEEK.BeyondEof", "SEEK from an offset past EOF gets NFS4ERR_NXIO (RFC 7862 15.11.3; Table 2 does not list NFS4ERR_NXIO for SEEK)", new[] { "SEEK" }, SeekBeyondEofAsync, skipReason: "Known violation: SEEK returns NFS4_OK with sr_eof TRUE for an offset past EOF (RFC 7862 15.11.3)."));
        }

        private static IReadOnlyList<string> Errors(IReadOnlyList<string> names, string error)
        {
            List<string> errors = new List<string>();
            for (int index = 0; index < names.Count; index++)
            {
                errors.Add(names[index] + ":" + error);
            }

            return errors;
        }

        private static Task AllocateSuccessAsync(CancellationToken cancellationToken)
        {
            return Nfs42ComplianceFixture.RunAsync(true, async (fixture, token) =>
            {
                COMPOUND4res result = await fixture.Client.SendInSessionAsync(token, Nfs42ComplianceOps.PutFh(fixture.Context.FileHandle), Nfs42ComplianceOps.Allocate(0UL, 64UL)).ConfigureAwait(false);
                nfs_resop4[] results = Nfs42ComplianceAssert.AllOk(result, 3, "SEQUENCE, PUTFH, ALLOCATE");
                Nfs42ComplianceAssert.Equal(nfs_opnum4.OP_ALLOCATE, results[2].resop ?? nfs_opnum4.OP_ILLEGAL, "ALLOCATE arm.");
                byte[] content = File.ReadAllBytes(fixture.FilePath);
                Nfs42ComplianceAssert.Equal(64, content.Length, "ALLOCATE past EOF extends the file (RFC 7862 15.1.3).");
                Nfs42ComplianceAssert.Bytes(Encoding.UTF8.GetBytes(Nfs42ComplianceFixture.FileContent), content.AsSpan(0, Nfs42ComplianceFixture.FileContent.Length), "ALLOCATE does not change existing data (RFC 7862 15.1.3).");
            }, cancellationToken);
        }

        private static Task DeallocateSuccessAsync(CancellationToken cancellationToken)
        {
            return Nfs42ComplianceFixture.RunAsync(true, async (fixture, token) =>
            {
                COMPOUND4res result = await fixture.Client.SendInSessionAsync(token, Nfs42ComplianceOps.PutFh(fixture.Context.FileHandle), Nfs42ComplianceOps.Deallocate(0UL, 4UL)).ConfigureAwait(false);
                nfs_resop4[] results = Nfs42ComplianceAssert.AllOk(result, 3, "SEQUENCE, PUTFH, DEALLOCATE");
                Nfs42ComplianceAssert.Equal(nfs_opnum4.OP_DEALLOCATE, results[2].resop ?? nfs_opnum4.OP_ILLEGAL, "DEALLOCATE arm.");
                byte[] expected = Encoding.UTF8.GetBytes(Nfs42ComplianceFixture.FileContent);
                Array.Clear(expected, 0, 4);
                Nfs42ComplianceAssert.Bytes(expected, File.ReadAllBytes(fixture.FilePath), "A deallocated range reads back as zeros (RFC 7862 15.4.3).");
            }, cancellationToken);
        }

        private static Task SeekSuccessAsync(CancellationToken cancellationToken)
        {
            return Nfs42ComplianceFixture.RunAsync(true, async (fixture, token) =>
            {
                COMPOUND4res data = await fixture.Client.SendInSessionAsync(token, Nfs42ComplianceOps.PutFh(fixture.Context.FileHandle), Nfs42ComplianceOps.Seek(0UL, data_content4.NFS4_CONTENT_DATA)).ConfigureAwait(false);
                seek_res4 dataResult = Nfs42ComplianceAssert.AllOk(data, 3, "SEQUENCE, PUTFH, SEEK data")[2].opseek!.resok4!;
                Nfs42ComplianceAssert.Equal(0UL, dataResult.sr_offset?.Value ?? ulong.MaxValue, "Data starts at 0 (RFC 7862 15.11.3).");
                Nfs42ComplianceAssert.True(!dataResult.sr_eof, "Data was found, so sr_eof is FALSE (RFC 7862 15.11.3).");

                COMPOUND4res hole = await fixture.Client.SendInSessionAsync(token, Nfs42ComplianceOps.PutFh(fixture.Context.FileHandle), Nfs42ComplianceOps.Seek(0UL, data_content4.NFS4_CONTENT_HOLE)).ConfigureAwait(false);
                seek_res4 holeResult = Nfs42ComplianceAssert.AllOk(hole, 3, "SEQUENCE, PUTFH, SEEK hole")[2].opseek!.resok4!;
                Nfs42ComplianceAssert.Equal((ulong)Nfs42ComplianceFixture.FileContent.Length, holeResult.sr_offset?.Value ?? ulong.MaxValue, "The only hole of a dense file is the virtual hole at EOF (RFC 7862 15.11.3).");
            }, cancellationToken);
        }

        private static Task ReadPlusSuccessAsync(CancellationToken cancellationToken)
        {
            return Nfs42ComplianceFixture.RunAsync(true, async (fixture, token) =>
            {
                COMPOUND4res whole = await fixture.Client.SendInSessionAsync(token, Nfs42ComplianceOps.PutFh(fixture.Context.FileHandle), Nfs42ComplianceOps.ReadPlus(0UL, 4096U)).ConfigureAwait(false);
                read_plus_res4 wholeResult = Nfs42ComplianceAssert.AllOk(whole, 3, "SEQUENCE, PUTFH, READ_PLUS")[2].opread_plus!.rp_resok4!;
                Nfs42ComplianceAssert.True(wholeResult.rpr_eof, "A read through EOF sets rpr_eof (RFC 7862 15.10.3).");
                Nfs42ComplianceAssert.Equal(1, wholeResult.rpr_contents?.Length ?? 0, "A dense file is one data segment.");
                read_plus_content segment = wholeResult.rpr_contents![0];
                Nfs42ComplianceAssert.Equal(data_content4.NFS4_CONTENT_DATA, segment.rpc_content ?? data_content4.NFS4_CONTENT_HOLE, "Segment kind.");
                Nfs42ComplianceAssert.Equal(0UL, segment.rpc_data!.d_offset!.Value, "d_offset is the file offset of the data (RFC 7862 15.10.3).");
                Nfs42ComplianceAssert.Bytes(Encoding.UTF8.GetBytes(Nfs42ComplianceFixture.FileContent), segment.rpc_data.d_data ?? Array.Empty<byte>(), "d_data.");

                COMPOUND4res part = await fixture.Client.SendInSessionAsync(token, Nfs42ComplianceOps.PutFh(fixture.Context.FileHandle), Nfs42ComplianceOps.ReadPlus(2UL, 3U)).ConfigureAwait(false);
                read_plus_res4 partResult = Nfs42ComplianceAssert.AllOk(part, 3, "SEQUENCE, PUTFH, READ_PLUS 2..5")[2].opread_plus!.rp_resok4!;
                Nfs42ComplianceAssert.True(!partResult.rpr_eof, "A read that stops before EOF leaves rpr_eof FALSE (RFC 7862 15.10.3).");
                Nfs42ComplianceAssert.Equal(2UL, partResult.rpr_contents![0].rpc_data!.d_offset!.Value, "d_offset of a read from 2.");
                Nfs42ComplianceAssert.Bytes(Encoding.UTF8.GetBytes("mpl"), partResult.rpr_contents[0].rpc_data!.d_data ?? Array.Empty<byte>(), "d_data of bytes 2..5.");
            }, cancellationToken);
        }

        private static Task CopySuccessAsync(CancellationToken cancellationToken)
        {
            return Nfs42ComplianceFixture.RunAsync(true, async (fixture, token) =>
            {
                COMPOUND4res result = await fixture.Client.SendInSessionAsync(
                    token,
                    Nfs42ComplianceOps.PutFh(fixture.Context.FileHandle),
                    Nfs42ComplianceOps.SaveFh(),
                    Nfs42ComplianceOps.PutFh(fixture.TargetHandle),
                    Nfs42ComplianceOps.Copy(2UL, 1UL, 5UL, true, true, Array.Empty<netloc4>())).ConfigureAwait(false);
                COPY4resok resok = Nfs42ComplianceAssert.AllOk(result, 5, "SEQUENCE, PUTFH, SAVEFH, PUTFH, COPY")[4].opcopy!.cr_resok4!;
                write_response4 response = resok.cr_response!;
                Nfs42ComplianceAssert.Equal(0, response.wr_callback_id?.Length ?? -1, "A synchronous COPY returns no wr_callback_id (RFC 7862 15.2.3).");
                Nfs42ComplianceAssert.Equal(5UL, response.wr_count?.Value ?? 0UL, "wr_count is the bytes copied (RFC 7862 15.2.3).");
                Nfs42ComplianceAssert.True(response.wr_committed == stable_how4.FILE_SYNC4 || response.wr_committed == stable_how4.DATA_SYNC4 || response.wr_committed == stable_how4.UNSTABLE4, "wr_committed is a stable_how4 value (RFC 7862 15.2.2).");
                Nfs42ComplianceAssert.Equal(8, response.wr_writeverf?.Value?.Length ?? 0, "wr_writeverf is a verifier4 (RFC 7862 15.2.2).");
                Nfs42ComplianceAssert.True(resok.cr_requirements!.cr_consecutive, "An NFS4_OK reply met the requested ca_consecutive (RFC 7862 15.2.3).");
                Nfs42ComplianceAssert.True(resok.cr_requirements.cr_synchronous, "A reply without wr_callback_id completed synchronously (RFC 7862 15.2.3).");
                Nfs42ComplianceAssert.Equal("0mplia6789", File.ReadAllText(fixture.TargetPath), "COPY wrote bytes 2..7 of the source at offset 1 of the destination (RFC 7862 15.2.3).");
            }, cancellationToken);
        }

        private static Task CopyInterServerAsync(CancellationToken cancellationToken)
        {
            return Nfs42ComplianceFixture.RunAsync(true, async (fixture, token) =>
            {
                COMPOUND4res result = await fixture.Client.SendInSessionAsync(
                    token,
                    Nfs42ComplianceOps.PutFh(fixture.Context.FileHandle),
                    Nfs42ComplianceOps.SaveFh(),
                    Nfs42ComplianceOps.PutFh(fixture.TargetHandle),
                    Nfs42ComplianceOps.Copy(0UL, 0UL, 4UL, false, true, new[] { Nfs42ComplianceOps.NameLocation("source.example") })).ConfigureAwait(false);
                Nfs42ComplianceAssert.Last(result, 5, nfs_opnum4.OP_COPY, nfsstat4.NFS4ERR_NOTSUPP, "RFC 7862 15.2.3, inter-server COPY");
                Nfs42ComplianceAssert.Equal(Nfs42ComplianceFixture.TargetContent, File.ReadAllText(fixture.TargetPath), "A refused COPY writes nothing.");
            }, cancellationToken);
        }

        private static Task CloneSuccessAsync(CancellationToken cancellationToken)
        {
            return Nfs42ComplianceFixture.RunAsync(true, async (fixture, token) =>
            {
                COMPOUND4res result = await fixture.Client.SendInSessionAsync(
                    token,
                    Nfs42ComplianceOps.PutFh(fixture.Context.FileHandle),
                    Nfs42ComplianceOps.SaveFh(),
                    Nfs42ComplianceOps.PutFh(fixture.TargetHandle),
                    Nfs42ComplianceOps.Clone(0UL, 0UL, 4UL)).ConfigureAwait(false);
                nfs_resop4[] results = Nfs42ComplianceAssert.AllOk(result, 5, "SEQUENCE, PUTFH, SAVEFH, PUTFH, CLONE");
                Nfs42ComplianceAssert.Equal(nfs_opnum4.OP_CLONE, results[4].resop ?? nfs_opnum4.OP_ILLEGAL, "CLONE arm.");
                Nfs42ComplianceAssert.Equal("comp456789", File.ReadAllText(fixture.TargetPath), "CLONE made bytes 0..4 of the destination those of the source (RFC 7862 15.13.3).");
            }, cancellationToken);
        }

        private static Task IoAdviseSuccessAsync(CancellationToken cancellationToken)
        {
            return Nfs42ComplianceFixture.RunAsync(false, async (fixture, token) =>
            {
                uint requested = SequentialHint | WillNeedHint;
                COMPOUND4res result = await fixture.Client.SendInSessionAsync(token, Nfs42ComplianceOps.PutFh(fixture.Context.FileHandle), Nfs42ComplianceOps.IoAdvise(0UL, 4096UL, requested)).ConfigureAwait(false);
                IO_ADVISE4resok resok = Nfs42ComplianceAssert.AllOk(result, 3, "SEQUENCE, PUTFH, IO_ADVISE")[2].opio_advise!.resok4!;
                uint[] hints = resok.ior_hints?.Value ?? Array.Empty<uint>();
                for (int index = 0; index < hints.Length; index++)
                {
                    uint allowed = index == 0 ? requested : 0U;
                    Nfs42ComplianceAssert.Equal(0U, hints[index] & ~allowed, "ior_hints holds only hints the client sent (RFC 7862 15.5.3).");
                }
            }, cancellationToken);
        }

        private static Task NoFileHandleAsync(CancellationToken cancellationToken)
        {
            return Nfs42ComplianceFixture.RunAsync(true, async (fixture, token) =>
            {
                nfs_argop4[] operations = DataOperations(Array.Empty<netloc4>());
                for (int index = 0; index < operations.Length; index++)
                {
                    COMPOUND4res result = await fixture.Client.SendInSessionAsync(token, operations[index]).ConfigureAwait(false);
                    Nfs42ComplianceAssert.Last(result, 2, operations[index].argop!.Value, nfsstat4.NFS4ERR_NOFILEHANDLE, "RFC 8881 15.1.2.8, " + operations[index].argop + " without a current filehandle");
                }

                nfs_argop4[] twoHandles = new[] { Nfs42ComplianceOps.Copy(0UL, 0UL, 1UL, false, true, Array.Empty<netloc4>()), Nfs42ComplianceOps.Clone(0UL, 0UL, 1UL) };
                for (int index = 0; index < twoHandles.Length; index++)
                {
                    COMPOUND4res result = await fixture.Client.SendInSessionAsync(token, Nfs42ComplianceOps.PutFh(fixture.TargetHandle), twoHandles[index]).ConfigureAwait(false);
                    Nfs42ComplianceAssert.Last(result, 3, twoHandles[index].argop!.Value, nfsstat4.NFS4ERR_NOFILEHANDLE, "RFC 7862 15.2.3, " + twoHandles[index].argop + " without a saved filehandle");
                }
            }, cancellationToken);
        }

        private static Task NotSupportedWithoutHostAsync(CancellationToken cancellationToken)
        {
            return Nfs42ComplianceFixture.RunAsync(false, async (fixture, token) =>
            {
                nfs_argop4[] operations = DataOperations(Array.Empty<netloc4>());
                for (int index = 0; index < operations.Length; index++)
                {
                    if (operations[index].argop == nfs_opnum4.OP_IO_ADVISE)
                    {
                        continue;
                    }

                    COMPOUND4res result = await fixture.Client.SendInSessionAsync(token, Nfs42ComplianceOps.PutFh(fixture.Context.FileHandle), Nfs42ComplianceOps.SaveFh(), Nfs42ComplianceOps.PutFh(fixture.TargetHandle), operations[index]).ConfigureAwait(false);
                    Nfs42ComplianceAssert.Last(result, 5, operations[index].argop!.Value, nfsstat4.NFS4ERR_NOTSUPP, "RFC 7862 13, " + operations[index].argop + " without host support");
                }

                Nfs42ComplianceAssert.Equal(Nfs42ComplianceFixture.TargetContent, File.ReadAllText(fixture.TargetPath), "Refused operations change nothing.");
            }, cancellationToken);
        }

        private static Task IsDirectoryAsync(CancellationToken cancellationToken)
        {
            return Nfs42ComplianceFixture.RunAsync(true, async (fixture, token) =>
            {
                nfs_argop4[] operations = DataOperations(Array.Empty<netloc4>());
                for (int index = 0; index < operations.Length; index++)
                {
                    if (operations[index].argop == nfs_opnum4.OP_IO_ADVISE)
                    {
                        continue;
                    }

                    COMPOUND4res result = await fixture.Client.SendInSessionAsync(token, Nfs42ComplianceOps.PutFh(fixture.Context.DirectoryHandle), Nfs42ComplianceOps.SaveFh(), Nfs42ComplianceOps.PutFh(fixture.Context.DirectoryHandle), operations[index]).ConfigureAwait(false);
                    Nfs42ComplianceAssert.Last(result, 5, operations[index].argop!.Value, nfsstat4.NFS4ERR_ISDIR, "RFC 7862 11.2, " + operations[index].argop + " on a directory");
                }
            }, cancellationToken);
        }

        private static Task BadStateIdAsync(CancellationToken cancellationToken)
        {
            return Nfs42ComplianceFixture.RunAsync(true, async (fixture, token) =>
            {
                nfs_argop4[] operations = DataOperations(Array.Empty<netloc4>());
                for (int index = 0; index < operations.Length; index++)
                {
                    if (operations[index].argop == nfs_opnum4.OP_IO_ADVISE)
                    {
                        continue;
                    }

                    byte[] encoded = WithBogusStateIds(operations[index]);
                    List<byte[]> sent = new List<byte[]>
                    {
                        Nfs42ComplianceXdr.Encode(Nfs42ComplianceOps.PutFh(fixture.Context.FileHandle)),
                        Nfs42ComplianceXdr.Encode(Nfs42ComplianceOps.SaveFh()),
                        Nfs42ComplianceXdr.Encode(Nfs42ComplianceOps.PutFh(fixture.TargetHandle)),
                        encoded,
                    };
                    COMPOUND4res result = await fixture.Client.SendEncodedInSessionAsync(sent, token).ConfigureAwait(false);
                    Nfs42ComplianceAssert.Last(result, 5, operations[index].argop!.Value, nfsstat4.NFS4ERR_BAD_STATEID, "RFC 8881 8.2.4, " + operations[index].argop + " with an unknown stateid");
                }
            }, cancellationToken);
        }

        private static Task CopyBeyondEofAsync(CancellationToken cancellationToken)
        {
            return Nfs42ComplianceFixture.RunAsync(true, async (fixture, token) =>
            {
                COMPOUND4res result = await fixture.Client.SendInSessionAsync(
                    token,
                    Nfs42ComplianceOps.PutFh(fixture.Context.FileHandle),
                    Nfs42ComplianceOps.SaveFh(),
                    Nfs42ComplianceOps.PutFh(fixture.TargetHandle),
                    Nfs42ComplianceOps.Copy(4UL, 0UL, 100UL, false, true, Array.Empty<netloc4>())).ConfigureAwait(false);
                Nfs42ComplianceAssert.Last(result, 5, nfs_opnum4.OP_COPY, nfsstat4.NFS4ERR_INVAL, "RFC 7862 15.2.3, source range past EOF");
            }, cancellationToken);
        }

        private static Task SeekBeyondEofAsync(CancellationToken cancellationToken)
        {
            return Nfs42ComplianceFixture.RunAsync(true, async (fixture, token) =>
            {
                COMPOUND4res result = await fixture.Client.SendInSessionAsync(token, Nfs42ComplianceOps.PutFh(fixture.Context.FileHandle), Nfs42ComplianceOps.Seek(1000UL, data_content4.NFS4_CONTENT_DATA)).ConfigureAwait(false);
                Nfs42ComplianceAssert.Last(result, 3, nfs_opnum4.OP_SEEK, nfsstat4.NFS4ERR_NXIO, "RFC 7862 15.11.3, offset past EOF");
            }, cancellationToken);
        }

        private static nfs_argop4[] DataOperations(netloc4[] sourceServers)
        {
            return new nfs_argop4[]
            {
                Nfs42ComplianceOps.Allocate(0UL, 1UL),
                Nfs42ComplianceOps.Deallocate(0UL, 1UL),
                Nfs42ComplianceOps.Seek(0UL, data_content4.NFS4_CONTENT_DATA),
                Nfs42ComplianceOps.ReadPlus(0UL, 4U),
                Nfs42ComplianceOps.Copy(0UL, 0UL, 1UL, false, true, sourceServers),
                Nfs42ComplianceOps.Clone(0UL, 0UL, 1UL),
                Nfs42ComplianceOps.IoAdvise(0UL, 1UL, SequentialHint),
            };
        }

        private static byte[] WithBogusStateIds(nfs_argop4 operation)
        {
            stateid4 bogus = new stateid4 { seqid = 1U, other = Nfs42ComplianceXdr.BogusStateIdOther };
            if (operation.opallocate is not null)
            {
                operation.opallocate.aa_stateid = bogus;
            }

            if (operation.opdeallocate is not null)
            {
                operation.opdeallocate.da_stateid = bogus;
            }

            if (operation.opseek is not null)
            {
                operation.opseek.sa_stateid = bogus;
            }

            if (operation.opread_plus is not null)
            {
                operation.opread_plus.rpa_stateid = bogus;
            }

            if (operation.opcopy is not null)
            {
                operation.opcopy.ca_src_stateid = bogus;
                operation.opcopy.ca_dst_stateid = bogus;
            }

            if (operation.opclone is not null)
            {
                operation.opclone.cl_src_stateid = bogus;
                operation.opclone.cl_dst_stateid = bogus;
            }

            XdrWriter writer = new XdrWriter();
            operation.WriteTo(writer);
            return writer.ToArray();
        }
    }
}
