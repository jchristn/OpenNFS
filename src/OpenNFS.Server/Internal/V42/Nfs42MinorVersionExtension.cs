namespace OpenNFS.Server.Internal.V42
{
    using System;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V42.Generated;
    using OpenNFS.Protocol.V42.Server.Operations;
    using OpenNFS.Rpc.Xdr;
    using OpenNFS.Server.Internal.V41;
    using OpenNFS.Server.State;
    using V41 = OpenNFS.Protocol.V41.Generated;

    /// <summary>
    /// The operations NFSv4.2 adds to NFSv4.1 (RFC 7862 Section 15: ALLOCATE through CLONE, operation numbers 59 to 71). The
    /// NFSv4.1 executor runs every minor version 2 COMPOUND and hands these operations here, so they see the same session,
    /// client, filehandles and stateids as the NFSv4.1 operations around them. Thread safe: holds no per-COMPOUND state.
    /// </summary>
    internal sealed class Nfs42MinorVersionExtension : INfs41MinorVersionExtension
    {
        /// <summary>The minor version served (RFC 7862).</summary>
        internal const uint SupportedMinorVersion = 2U;

        /// <summary>RFC 7862 Section 15.10.3 lets READ_PLUS return less than asked; no reply carries more than this.</summary>
        internal const uint MaximumReadPlusCount = 1048576U;

        private const uint FirstOperation = (uint)nfs_opnum4.OP_ALLOCATE;
        private const uint LastOperation = (uint)nfs_opnum4.OP_CLONE;
        private const uint ReadReplyHeadroom = 1024U;

        private readonly Nfs41OperationServices _Services;
        private readonly Nfs42SparseFileProcessor _Sparse;
        private readonly Nfs42CopyCloneProcessor _CopyClone;
        private readonly Nfs42AdvisoryOperationsProcessor _Advisory;
        private readonly bool _HasSparse;
        private readonly bool _HasCopyClone;

        internal Nfs42MinorVersionExtension(Nfs41OperationServices services)
        {
            ArgumentNullException.ThrowIfNull(services);
            _Services = services;
            NfsServerCapabilities capabilities = services.Host.Capabilities;
            _HasSparse = capabilities.TrackedSparse is not null;
            _HasCopyClone = capabilities.TrackedCopyClone is not null;
            _Sparse = new Nfs42SparseFileProcessor(capabilities.TrackedSparse);
            _CopyClone = new Nfs42CopyCloneProcessor(capabilities.TrackedCopyClone);
            _Advisory = new Nfs42AdvisoryOperationsProcessor();
        }

        /// <inheritdoc />
        public uint MinorVersion => SupportedMinorVersion;

        /// <summary>
        /// Creates the extension over the services an NFSv4.1 dispatcher uses. The server application loads this factory by
        /// name, because this assembly references the server assembly and not the other way round.
        /// </summary>
        /// <param name="services">The shared NFSv4.1 services.</param>
        /// <returns>The extension.</returns>
        internal static INfs41MinorVersionExtension Create(Nfs41OperationServices services)
        {
            return new Nfs42MinorVersionExtension(services);
        }

        /// <inheritdoc />
        public bool DefinesOperation(uint operationNumber)
        {
            return operationNumber >= FirstOperation && operationNumber <= LastOperation;
        }

        /// <inheritdoc />
        public object DecodeArguments(ReadOnlyMemory<byte> operation, out int consumed)
        {
            XdrReader reader = new XdrReader(operation);
            nfs_argop4 arguments = nfs_argop4.ReadFrom(reader);
            consumed = reader.Position;
            return arguments;
        }

        /// <inheritdoc />
        public async Task<Nfs41OperationOutcome> ExecuteAsync(uint operationNumber, object arguments, Nfs41CompoundEnvironment environment)
        {
            ArgumentNullException.ThrowIfNull(environment);
            if (arguments is not nfs_argop4 decoded)
            {
                throw new ArgumentException("The arguments were not decoded by this extension.", nameof(arguments));
            }

            environment.CancellationToken.ThrowIfCancellationRequested();
            nfs_opnum4 operation = (nfs_opnum4)operationNumber;
            switch (operation)
            {
                case nfs_opnum4.OP_ALLOCATE:
                    return await AllocateAsync(decoded.opallocate, environment).ConfigureAwait(false);
                case nfs_opnum4.OP_DEALLOCATE:
                    return await DeallocateAsync(decoded.opdeallocate, environment).ConfigureAwait(false);
                case nfs_opnum4.OP_READ_PLUS:
                    return await ReadPlusAsync(decoded.opread_plus, environment).ConfigureAwait(false);
                case nfs_opnum4.OP_SEEK:
                    return await SeekAsync(decoded.opseek, environment).ConfigureAwait(false);
                case nfs_opnum4.OP_COPY:
                    return await CopyAsync(decoded.opcopy, environment).ConfigureAwait(false);
                case nfs_opnum4.OP_CLONE:
                    return await CloneAsync(decoded.opclone, environment).ConfigureAwait(false);
                case nfs_opnum4.OP_IO_ADVISE:
                    return await IoAdviseAsync(decoded.opio_advise, environment).ConfigureAwait(false);
                case nfs_opnum4.OP_WRITE_SAME:
                    return Encode(new nfs_resop4
                    {
                        resop = operation,
                        opwrite_same = await _Advisory.ProcessWriteSameAsync(decoded.opwrite_same ?? new WRITE_SAME4args()).ConfigureAwait(false),
                    });
                case nfs_opnum4.OP_COPY_NOTIFY:
                    return Encode(new nfs_resop4
                    {
                        resop = operation,
                        opcopy_notify = await _Advisory.ProcessCopyNotifyAsync(decoded.opoffload_notify ?? new COPY_NOTIFY4args()).ConfigureAwait(false),
                    });
                case nfs_opnum4.OP_OFFLOAD_CANCEL:
                    return Encode(new nfs_resop4
                    {
                        resop = operation,
                        opoffload_cancel = await _Advisory.ProcessOffloadCancelAsync(decoded.opoffload_cancel ?? new OFFLOAD_CANCEL4args()).ConfigureAwait(false),
                    });
                case nfs_opnum4.OP_OFFLOAD_STATUS:
                    return Encode(new nfs_resop4
                    {
                        resop = operation,
                        opoffload_status = await _Advisory.ProcessOffloadStatusAsync(decoded.opoffload_status ?? new OFFLOAD_STATUS4args()).ConfigureAwait(false),
                    });
                default:
                    // LAYOUTERROR and LAYOUTSTATS (RFC 7862 Sections 15.6 and 15.7) are pNFS operations; this server offers no
                    // layouts, so they are OPTIONAL operations it does not implement.
                    return Status(operationNumber, V41.nfsstat4.NFS4ERR_NOTSUPP);
            }
        }

        private static Nfs41OperationOutcome Status(uint operationNumber, V41.nfsstat4 status)
        {
            return Nfs41OperationOutcome.ForStatus(operationNumber, status);
        }

        private static Nfs41OperationOutcome Status(nfs_opnum4 operation, V41.nfsstat4 status)
        {
            return Nfs41OperationOutcome.ForStatus((uint)operation, status);
        }

        private static Nfs41OperationOutcome Encode(nfs_resop4 result)
        {
            XdrWriter writer = new XdrWriter();
            result.WriteTo(writer);
            return new Nfs41OperationOutcome(writer.ToArray(), (V41.nfsstat4)(int)(GetStatus(result) ?? nfsstat4.NFS4ERR_SERVERFAULT));
        }

        private static nfsstat4? GetStatus(nfs_resop4 result)
        {
            switch (result.resop)
            {
                case nfs_opnum4.OP_ALLOCATE:
                    return result.opallocate?.ar_status;
                case nfs_opnum4.OP_COPY:
                    return result.opcopy?.cr_status;
                case nfs_opnum4.OP_COPY_NOTIFY:
                    return result.opcopy_notify?.cnr_status;
                case nfs_opnum4.OP_DEALLOCATE:
                    return result.opdeallocate?.dr_status;
                case nfs_opnum4.OP_IO_ADVISE:
                    return result.opio_advise?.ior_status;
                case nfs_opnum4.OP_OFFLOAD_CANCEL:
                    return result.opoffload_cancel?.ocr_status;
                case nfs_opnum4.OP_OFFLOAD_STATUS:
                    return result.opoffload_status?.osr_status;
                case nfs_opnum4.OP_READ_PLUS:
                    return result.opread_plus?.rp_status;
                case nfs_opnum4.OP_SEEK:
                    return result.opseek?.sa_status;
                case nfs_opnum4.OP_WRITE_SAME:
                    return result.opwrite_same?.wsr_status;
                case nfs_opnum4.OP_CLONE:
                    return result.opclone?.cl_status;
                default:
                    return null;
            }
        }

        private static V41.stateid4? ToV41(stateid4? stateId)
        {
            if (stateId is null)
            {
                return null;
            }

            return new V41.stateid4 { seqid = stateId.seqid, other = stateId.other };
        }

        private async Task<Nfs41HandleResolution> RefreshAsync(Nfs41ResolvedHandle? handle, Nfs41CompoundEnvironment environment, bool current)
        {
            if (handle is null)
            {
                return Nfs41HandleResolution.Failure(V41.nfsstat4.NFS4ERR_NOFILEHANDLE);
            }

            Nfs41HandleResolution refreshed = await _Services.Handles.RefreshAsync(handle, environment.CancellationToken).ConfigureAwait(false);
            if (current && refreshed.Handle is not null)
            {
                environment.State.ReplaceCurrentHandleInfo(refreshed.Handle);
            }

            return refreshed;
        }

        /// <summary>
        /// Resolves a regular file for an operation that reads or writes its data: the current (or saved) filehandle must be
        /// set (NFS4ERR_NOFILEHANDLE) and name a regular file (NFS4ERR_ISDIR, NFS4ERR_SYMLINK, NFS4ERR_WRONG_TYPE, as for
        /// READ and WRITE in RFC 8881 Sections 18.22.3 and 18.32.3), and a write needs a writable export (NFS4ERR_ROFS).
        /// </summary>
        private async Task<Nfs41HandleResolution> ResolveFileAsync(Nfs41CompoundEnvironment environment, bool saved, bool write)
        {
            Nfs41ResolvedHandle? handle = saved ? environment.State.SavedHandle : environment.State.CurrentHandle;
            Nfs41HandleResolution resolution = await RefreshAsync(handle, environment, !saved).ConfigureAwait(false);
            if (resolution.Handle is null)
            {
                return resolution;
            }

            V41.nfsstat4 typeStatus = Nfs41OperationSupport.RequireRegularFile(resolution.Handle.PathInfo.Kind);
            if (typeStatus != V41.nfsstat4.NFS4_OK)
            {
                return Nfs41HandleResolution.Failure(typeStatus);
            }

            if (write && resolution.Handle.Export.ReadOnly)
            {
                return Nfs41HandleResolution.Failure(V41.nfsstat4.NFS4ERR_ROFS);
            }

            return resolution;
        }

        /// <summary>
        /// Checks the stateid the way READ and WRITE do (RFC 8881 Sections 8.2.5, 18.22.3 and 18.32.3; RFC 7862 Section 15 names
        /// the same rules for every NFSv4.2 data operation), then the grace-period rule of RFC 8881 Section 8.4.2.
        /// </summary>
        private async Task<V41.nfsstat4> CheckAccessAsync(
            stateid4? stateId,
            Nfs41ResolvedHandle handle,
            Nfs41CompoundEnvironment environment,
            bool saved,
            bool write,
            ulong offset,
            ulong length,
            bool checkGrace)
        {
            Nfs41ClientRecord? client = environment.Client;
            if (client is null)
            {
                return V41.nfsstat4.NFS4ERR_OP_NOT_IN_SESSION;
            }

            V41.stateid4? argument = ToV41(stateId);
            if (argument is null)
            {
                return V41.nfsstat4.NFS4ERR_BADXDR;
            }

            // RFC 8881 16.2.3.1.2: the current-stateid marker means the stateid that goes with the filehandle in use; for the
            // source of COPY and CLONE that is the one SAVEFH saved.
            V41.stateid4? effective = Nfs41StateManager.IsCurrentStateIdMarker(argument)
                ? (saved ? environment.State.SavedStateId : environment.State.CurrentStateId)
                : argument;
            if (effective is null)
            {
                return V41.nfsstat4.NFS4ERR_BAD_STATEID;
            }

            Nfs41StateLookup lookup = _Services.State.ResolveStateId(client, effective, handle.FileKey, true, true, true, true);
            if (lookup.Status != V41.nfsstat4.NFS4_OK)
            {
                return lookup.Status;
            }

            V41.nfsstat4 ioStatus = _Services.State.CheckIo(lookup, handle.FileKey, write);
            if (ioStatus != V41.nfsstat4.NFS4_OK || !checkGrace)
            {
                return ioStatus;
            }

            return await _Services.State.CheckGraceIoAsync(
                client,
                handle,
                write ? NfsStateIoKind.Write : NfsStateIoKind.Read,
                offset,
                length,
                environment.CancellationToken).ConfigureAwait(false);
        }

        private async Task<Nfs41OperationOutcome> AllocateAsync(ALLOCATE4args? arguments, Nfs41CompoundEnvironment environment)
        {
            // RFC 7862 Section 15.1: ALLOCATE is OPTIONAL; without the host's sparse-file capability it is not implemented.
            if (!_HasSparse)
            {
                return Status(nfs_opnum4.OP_ALLOCATE, V41.nfsstat4.NFS4ERR_NOTSUPP);
            }

            Nfs41HandleResolution file = await ResolveFileAsync(environment, saved: false, write: true).ConfigureAwait(false);
            if (file.Handle is null)
            {
                return Status(nfs_opnum4.OP_ALLOCATE, file.Status);
            }

            if (arguments?.aa_offset is null || arguments.aa_length is null)
            {
                return Status(nfs_opnum4.OP_ALLOCATE, V41.nfsstat4.NFS4ERR_BADXDR);
            }

            V41.nfsstat4 access = await CheckAccessAsync(arguments.aa_stateid, file.Handle, environment, false, true, arguments.aa_offset.Value, Math.Max(1UL, arguments.aa_length.Value), true).ConfigureAwait(false);
            if (access != V41.nfsstat4.NFS4_OK)
            {
                return Status(nfs_opnum4.OP_ALLOCATE, access);
            }

            ALLOCATE4res result = await _Sparse.ProcessAllocateAsync(arguments, file.Handle.Target.SourcePath).ConfigureAwait(false);
            return Encode(new nfs_resop4 { resop = nfs_opnum4.OP_ALLOCATE, opallocate = result });
        }

        private async Task<Nfs41OperationOutcome> DeallocateAsync(DEALLOCATE4args? arguments, Nfs41CompoundEnvironment environment)
        {
            // RFC 7862 Section 15.4: DEALLOCATE is OPTIONAL.
            if (!_HasSparse)
            {
                return Status(nfs_opnum4.OP_DEALLOCATE, V41.nfsstat4.NFS4ERR_NOTSUPP);
            }

            Nfs41HandleResolution file = await ResolveFileAsync(environment, saved: false, write: true).ConfigureAwait(false);
            if (file.Handle is null)
            {
                return Status(nfs_opnum4.OP_DEALLOCATE, file.Status);
            }

            if (arguments?.da_offset is null || arguments.da_length is null)
            {
                return Status(nfs_opnum4.OP_DEALLOCATE, V41.nfsstat4.NFS4ERR_BADXDR);
            }

            V41.nfsstat4 access = await CheckAccessAsync(arguments.da_stateid, file.Handle, environment, false, true, arguments.da_offset.Value, Math.Max(1UL, arguments.da_length.Value), true).ConfigureAwait(false);
            if (access != V41.nfsstat4.NFS4_OK)
            {
                return Status(nfs_opnum4.OP_DEALLOCATE, access);
            }

            DEALLOCATE4res result = await _Sparse.ProcessDeallocateAsync(arguments, file.Handle.Target.SourcePath).ConfigureAwait(false);
            return Encode(new nfs_resop4 { resop = nfs_opnum4.OP_DEALLOCATE, opdeallocate = result });
        }

        private async Task<Nfs41OperationOutcome> ReadPlusAsync(READ_PLUS4args? arguments, Nfs41CompoundEnvironment environment)
        {
            // RFC 7862 Section 15.10: READ_PLUS is OPTIONAL; a client that gets NFS4ERR_NOTSUPP uses READ.
            if (!_HasSparse)
            {
                return Status(nfs_opnum4.OP_READ_PLUS, V41.nfsstat4.NFS4ERR_NOTSUPP);
            }

            Nfs41HandleResolution file = await ResolveFileAsync(environment, saved: false, write: false).ConfigureAwait(false);
            if (file.Handle is null)
            {
                return Status(nfs_opnum4.OP_READ_PLUS, file.Status);
            }

            if (arguments?.rpa_offset is null || arguments.rpa_count is null)
            {
                return Status(nfs_opnum4.OP_READ_PLUS, V41.nfsstat4.NFS4ERR_BADXDR);
            }

            V41.nfsstat4 access = await CheckAccessAsync(arguments.rpa_stateid, file.Handle, environment, false, false, arguments.rpa_offset.Value, Math.Max(1UL, (ulong)arguments.rpa_count.Value), true).ConfigureAwait(false);
            if (access != V41.nfsstat4.NFS4_OK)
            {
                return Status(nfs_opnum4.OP_READ_PLUS, access);
            }

            // RFC 7862 Section 15.10.3 lets READ_PLUS return less than requested: the count is capped like READ's, by the
            // maximum read size and the session's reply limit, so a hostile count cannot size the read.
            uint count = Math.Min(Math.Min(arguments.rpa_count.Value, MaximumReadPlusCount), _Services.Options.MaximumReadSize);
            if (environment.Session is not null)
            {
                uint limit = environment.Session.ForeChannel.MaximumResponseSize;
                count = Math.Min(count, limit > ReadReplyHeadroom ? limit - ReadReplyHeadroom : 0U);
            }

            READ_PLUS4args bounded = new READ_PLUS4args
            {
                rpa_stateid = arguments.rpa_stateid,
                rpa_offset = arguments.rpa_offset,
                rpa_count = new count4 { Value = count },
            };
            READ_PLUS4res result = await _Sparse.ProcessReadPlusAsync(bounded, file.Handle.Target.SourcePath).ConfigureAwait(false);
            return Encode(new nfs_resop4 { resop = nfs_opnum4.OP_READ_PLUS, opread_plus = result });
        }

        private async Task<Nfs41OperationOutcome> SeekAsync(SEEK4args? arguments, Nfs41CompoundEnvironment environment)
        {
            // RFC 7862 Section 15.11: SEEK is OPTIONAL.
            if (!_HasSparse)
            {
                return Status(nfs_opnum4.OP_SEEK, V41.nfsstat4.NFS4ERR_NOTSUPP);
            }

            Nfs41HandleResolution file = await ResolveFileAsync(environment, saved: false, write: false).ConfigureAwait(false);
            if (file.Handle is null)
            {
                return Status(nfs_opnum4.OP_SEEK, file.Status);
            }

            if (arguments?.sa_offset is null || arguments.sa_what is null)
            {
                return Status(nfs_opnum4.OP_SEEK, V41.nfsstat4.NFS4ERR_BADXDR);
            }

            // SEEK reads no file data, so the grace-period I/O rule does not apply; its stateid is checked as READ's is.
            V41.nfsstat4 access = await CheckAccessAsync(arguments.sa_stateid, file.Handle, environment, false, false, 0UL, 0UL, false).ConfigureAwait(false);
            if (access != V41.nfsstat4.NFS4_OK)
            {
                return Status(nfs_opnum4.OP_SEEK, access);
            }

            // RFC 7862 Section 15.11.3: if sa_offset is beyond the end of the file, SEEK MUST return NFS4ERR_NXIO. An offset equal
            // to the size is the start of the virtual hole every file has at its end, so it is not beyond the end.
            if (arguments.sa_offset.Value > file.Handle.PathInfo.Length)
            {
                return Status(nfs_opnum4.OP_SEEK, V41.nfsstat4.NFS4ERR_NXIO);
            }

            SEEK4res result = await _Sparse.ProcessSeekAsync(arguments, file.Handle.Target.SourcePath).ConfigureAwait(false);
            return Encode(new nfs_resop4 { resop = nfs_opnum4.OP_SEEK, opseek = result });
        }

        private async Task<Nfs41OperationOutcome> IoAdviseAsync(IO_ADVISE4args? arguments, Nfs41CompoundEnvironment environment)
        {
            Nfs41HandleResolution file = await ResolveFileAsync(environment, saved: false, write: false).ConfigureAwait(false);
            if (file.Handle is null)
            {
                return Status(nfs_opnum4.OP_IO_ADVISE, file.Status);
            }

            if (arguments?.iaa_stateid is null || arguments.iaa_offset is null || arguments.iaa_count is null || arguments.iaa_hints is null)
            {
                return Status(nfs_opnum4.OP_IO_ADVISE, V41.nfsstat4.NFS4ERR_BADXDR);
            }

            V41.nfsstat4 access = await CheckAccessAsync(arguments.iaa_stateid, file.Handle, environment, false, false, 0UL, 0UL, false).ConfigureAwait(false);
            if (access != V41.nfsstat4.NFS4_OK)
            {
                return Status(nfs_opnum4.OP_IO_ADVISE, access);
            }

            IO_ADVISE4res result = await _Advisory.ProcessIoAdviseAsync(arguments).ConfigureAwait(false);
            return Encode(new nfs_resop4 { resop = nfs_opnum4.OP_IO_ADVISE, opio_advise = result });
        }

        private async Task<Nfs41OperationOutcome> CopyAsync(COPY4args? arguments, Nfs41CompoundEnvironment environment)
        {
            // RFC 7862 Section 15.2: COPY is OPTIONAL; inter-server copy (a source server list) is not offered.
            if (!_HasCopyClone || arguments?.ca_source_server is { Length: > 0 })
            {
                return Status(nfs_opnum4.OP_COPY, V41.nfsstat4.NFS4ERR_NOTSUPP);
            }

            // RFC 7862 Section 15.2.3: the saved filehandle is the source, the current filehandle the destination.
            Nfs41HandleResolution destination = await ResolveFileAsync(environment, saved: false, write: true).ConfigureAwait(false);
            if (destination.Handle is null)
            {
                return Status(nfs_opnum4.OP_COPY, destination.Status);
            }

            Nfs41HandleResolution source = await ResolveFileAsync(environment, saved: true, write: false).ConfigureAwait(false);
            if (source.Handle is null)
            {
                return Status(nfs_opnum4.OP_COPY, source.Status);
            }

            if (arguments?.ca_src_offset is null || arguments.ca_dst_offset is null || arguments.ca_count is null)
            {
                return Status(nfs_opnum4.OP_COPY, V41.nfsstat4.NFS4ERR_BADXDR);
            }

            // RFC 7862 15.2.3: ca_count 0 copies to the end of the source file, so the grace check covers every byte from the
            // offset (length 0).
            ulong count = arguments.ca_count.Value;
            V41.nfsstat4 access = await CheckAccessAsync(arguments.ca_src_stateid, source.Handle, environment, true, false, arguments.ca_src_offset.Value, count, true).ConfigureAwait(false);
            if (access == V41.nfsstat4.NFS4_OK)
            {
                access = await CheckAccessAsync(arguments.ca_dst_stateid, destination.Handle, environment, false, true, arguments.ca_dst_offset.Value, count, true).ConfigureAwait(false);
            }

            if (access != V41.nfsstat4.NFS4_OK)
            {
                return Status(nfs_opnum4.OP_COPY, access);
            }

            // RFC 7862 Section 15.2.3: SAVED_FH and CURRENT_FH MUST be different files, and a source offset or source offset
            // plus count greater than the size of the source file MUST fail; both are NFS4ERR_INVAL.
            if (string.Equals(source.Handle.FileKey, destination.Handle.FileKey, StringComparison.Ordinal)
                || !IsSourceRangeInside(arguments.ca_src_offset.Value, count, source.Handle.PathInfo.Length))
            {
                return Status(nfs_opnum4.OP_COPY, V41.nfsstat4.NFS4ERR_INVAL);
            }

            COPY4res result = await _CopyClone.ProcessCopyAsync(arguments, source.Handle.Target.SourcePath, destination.Handle.Target.SourcePath).ConfigureAwait(false);
            if (result.cr_resok4?.cr_response is not null)
            {
                // RFC 7862 Section 15.2.3: an UNSTABLE4 copy is committed with COMMIT, which compares this verifier, so it is the
                // server's write verifier, the same one WRITE and COMMIT return.
                result.cr_resok4.cr_response.wr_writeverf = new verifier4 { Value = (byte[])_Services.WriteVerifier.Clone() };
            }

            return Encode(new nfs_resop4 { resop = nfs_opnum4.OP_COPY, opcopy = result });
        }

        private async Task<Nfs41OperationOutcome> CloneAsync(CLONE4args? arguments, Nfs41CompoundEnvironment environment)
        {
            // RFC 7862 Section 15.13: CLONE is OPTIONAL.
            if (!_HasCopyClone)
            {
                return Status(nfs_opnum4.OP_CLONE, V41.nfsstat4.NFS4ERR_NOTSUPP);
            }

            Nfs41HandleResolution destination = await ResolveFileAsync(environment, saved: false, write: true).ConfigureAwait(false);
            if (destination.Handle is null)
            {
                return Status(nfs_opnum4.OP_CLONE, destination.Status);
            }

            Nfs41HandleResolution source = await ResolveFileAsync(environment, saved: true, write: false).ConfigureAwait(false);
            if (source.Handle is null)
            {
                return Status(nfs_opnum4.OP_CLONE, source.Status);
            }

            if (arguments?.cl_src_offset is null || arguments.cl_dst_offset is null || arguments.cl_count is null)
            {
                return Status(nfs_opnum4.OP_CLONE, V41.nfsstat4.NFS4ERR_BADXDR);
            }

            // RFC 7862 15.13.3: cl_count 0 clones to the end of the source file.
            ulong count = arguments.cl_count.Value;
            V41.nfsstat4 access = await CheckAccessAsync(arguments.cl_src_stateid, source.Handle, environment, true, false, arguments.cl_src_offset.Value, count, true).ConfigureAwait(false);
            if (access == V41.nfsstat4.NFS4_OK)
            {
                access = await CheckAccessAsync(arguments.cl_dst_stateid, destination.Handle, environment, false, true, arguments.cl_dst_offset.Value, count, true).ConfigureAwait(false);
            }

            if (access != V41.nfsstat4.NFS4_OK)
            {
                return Status(nfs_opnum4.OP_CLONE, access);
            }

            // RFC 7862 Section 15.13.3: a source offset or source offset plus count greater than the size of the source file
            // MUST fail with NFS4ERR_INVAL, as MUST overlapping source and target ranges in the same file.
            ulong sourceOffset = arguments.cl_src_offset.Value;
            ulong targetOffset = arguments.cl_dst_offset.Value;
            ulong sourceSize = source.Handle.PathInfo.Length;
            if (!IsSourceRangeInside(sourceOffset, count, sourceSize))
            {
                return Status(nfs_opnum4.OP_CLONE, V41.nfsstat4.NFS4ERR_INVAL);
            }

            if (string.Equals(source.Handle.FileKey, destination.Handle.FileKey, StringComparison.Ordinal))
            {
                ulong length = count == 0UL ? sourceSize - sourceOffset : count;
                bool overlap = length > 0UL && sourceOffset < SaturatingAdd(targetOffset, length) && targetOffset < sourceOffset + length;
                if (overlap)
                {
                    return Status(nfs_opnum4.OP_CLONE, V41.nfsstat4.NFS4ERR_INVAL);
                }
            }

            CLONE4res result = await _CopyClone.ProcessCloneAsync(arguments, source.Handle.Target.SourcePath, destination.Handle.Target.SourcePath).ConfigureAwait(false);
            return Encode(new nfs_resop4 { resop = nfs_opnum4.OP_CLONE, opclone = result });
        }

        /// <summary>
        /// Whether a COPY or CLONE source range lies inside the source file (RFC 7862 Sections 15.2.3 and 15.13.3): neither
        /// the offset nor the offset plus count may be greater than the size. A count of zero means "to the end of the file".
        /// </summary>
        private static bool IsSourceRangeInside(ulong offset, ulong count, ulong size)
        {
            if (offset > size)
            {
                return false;
            }

            return count == 0UL || count <= size - offset;
        }

        private static ulong SaturatingAdd(ulong left, ulong right)
        {
            return ulong.MaxValue - left < right ? ulong.MaxValue : left + right;
        }
    }
}
