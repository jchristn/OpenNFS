namespace OpenNFS.Server.Internal.V41
{
    using System;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V41.Generated;
    using OpenNFS.Server.Responses;
    using OpenNFS.Server.State;

    /// <summary>
    /// READ, WRITE and COMMIT (RFC 8881 Sections 18.22, 18.32 and 18.3).
    /// </summary>
    internal sealed class Nfs41IoOperations
    {
        private const uint ReadReplyHeadroom = 1024U;

        private readonly Nfs41OperationServices _Services;

        internal Nfs41IoOperations(Nfs41OperationServices services)
        {
            ArgumentNullException.ThrowIfNull(services);
            _Services = services;
        }

        internal async Task<nfs_resop4> ReadAsync(READ4args? arguments, Nfs41CompoundEnvironment environment)
        {
            CancellationToken cancellationToken = environment.CancellationToken;
            Nfs41HandleResolution resolution = await RefreshCurrentAsync(environment).ConfigureAwait(false);
            if (resolution.Handle is null)
            {
                return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_READ, resolution.Status);
            }

            Nfs41ResolvedHandle handle = resolution.Handle;
            nfsstat4 typeStatus = Nfs41OperationSupport.RequireRegularFile(handle.PathInfo.Kind);
            if (typeStatus != nfsstat4.NFS4_OK)
            {
                return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_READ, typeStatus);
            }

            if (arguments?.stateid is null || arguments.offset is null || arguments.count is null)
            {
                return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_READ, nfsstat4.NFS4ERR_BADXDR);
            }

            nfsstat4 stateStatus = CheckState(arguments.stateid, handle, environment, write: false);
            if (stateStatus == nfsstat4.NFS4_OK)
            {
                stateStatus = await _Services.State.CheckGraceIoAsync(
                    environment.Client!, handle, NfsStateIoKind.Read, arguments.offset.Value, Math.Max(1UL, arguments.count.Value), cancellationToken).ConfigureAwait(false);
            }

            if (stateStatus != nfsstat4.NFS4_OK)
            {
                return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_READ, stateStatus);
            }

            uint count = Math.Min(arguments.count.Value, _Services.Options.MaximumReadSize);
            if (environment.Session is not null)
            {
                uint limit = environment.Session.ForeChannel.MaximumResponseSize;
                count = Math.Min(count, limit > ReadReplyHeadroom ? limit - ReadReplyHeadroom : 0U);
            }

            ulong offset = arguments.offset.Value;
            byte[] data;
            bool eof;
            if (count == 0U || offset >= handle.PathInfo.Length)
            {
                data = Array.Empty<byte>();
                eof = offset >= handle.PathInfo.Length;
            }
            else
            {
                try
                {
                    NfsReadFileResponse read = await _Services.Host.ReadFileAsync(handle.Target.SourcePath, offset, count, cancellationToken).ConfigureAwait(false);
                    data = read.Data.ToArray();
                    eof = read.EndOfFile || offset + (ulong)data.Length >= handle.PathInfo.Length;
                }
                catch (Exception exception) when (Nfs41OperationSupport.IsHostException(exception))
                {
                    return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_READ, Nfs41OperationSupport.MapHostException(exception, nfsstat4.NFS4ERR_STALE));
                }
            }

            return new nfs_resop4
            {
                resop = nfs_opnum4.OP_READ,
                opread = new READ4res
                {
                    status = nfsstat4.NFS4_OK,
                    resok4 = new READ4resok { eof = eof, data = data },
                },
            };
        }

        internal async Task<nfs_resop4> WriteAsync(WRITE4args? arguments, Nfs41CompoundEnvironment environment)
        {
            CancellationToken cancellationToken = environment.CancellationToken;
            Nfs41HandleResolution resolution = await RefreshCurrentAsync(environment).ConfigureAwait(false);
            if (resolution.Handle is null)
            {
                return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_WRITE, resolution.Status);
            }

            Nfs41ResolvedHandle handle = resolution.Handle;
            nfsstat4 typeStatus = Nfs41OperationSupport.RequireRegularFile(handle.PathInfo.Kind);
            if (typeStatus != nfsstat4.NFS4_OK)
            {
                return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_WRITE, typeStatus);
            }

            if (arguments?.stateid is null || arguments.offset is null || arguments.stable is null || arguments.data is null)
            {
                return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_WRITE, nfsstat4.NFS4ERR_BADXDR);
            }

            if (handle.Export.ReadOnly)
            {
                return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_WRITE, nfsstat4.NFS4ERR_ROFS);
            }

            nfsstat4 stateStatus = CheckState(arguments.stateid, handle, environment, write: true);
            if (stateStatus == nfsstat4.NFS4_OK)
            {
                stateStatus = await _Services.State.CheckGraceIoAsync(
                    environment.Client!, handle, NfsStateIoKind.Write, arguments.offset!.Value, Math.Max(1UL, (ulong)arguments.data!.Length), environment.CancellationToken).ConfigureAwait(false);
            }

            if (stateStatus != nfsstat4.NFS4_OK)
            {
                return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_WRITE, stateStatus);
            }

            ulong offset = arguments.offset.Value;
            if (offset > ulong.MaxValue - (ulong)arguments.data.Length)
            {
                return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_WRITE, nfsstat4.NFS4ERR_FBIG);
            }

            NfsWriteStability stability = arguments.stable.Value switch
            {
                stable_how4.FILE_SYNC4 => NfsWriteStability.FileSync,
                stable_how4.DATA_SYNC4 => NfsWriteStability.DataSync,
                _ => NfsWriteStability.Unstable,
            };

            uint written;
            stable_how4 committed;
            if (arguments.data.Length == 0)
            {
                written = 0U;
                committed = stable_how4.FILE_SYNC4;
            }
            else
            {
                try
                {
                    // RFC 8881 18.32.3: the server may write fewer bytes than requested and reports the count it wrote.
                    // Data past the advertised maxwrite is not written.
                    ReadOnlyMemory<byte> accepted = arguments.data.Length > _Services.Options.MaximumWriteSize
                        ? arguments.data.AsMemory(0, (int)_Services.Options.MaximumWriteSize)
                        : arguments.data;
                    NfsWriteFileResponse write = await _Services.Host.WriteFileAsync(
                        handle.Target.SourcePath,
                        offset,
                        accepted,
                        stability,
                        cancellationToken).ConfigureAwait(false);
                    written = write.BytesWritten;
                    committed = write.CommittedStability switch
                    {
                        NfsWriteStability.FileSync => stable_how4.FILE_SYNC4,
                        NfsWriteStability.DataSync => stable_how4.DATA_SYNC4,
                        _ => stable_how4.UNSTABLE4,
                    };
                }
                catch (Exception exception) when (Nfs41OperationSupport.IsHostException(exception))
                {
                    return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_WRITE, Nfs41OperationSupport.MapHostException(exception, nfsstat4.NFS4ERR_STALE));
                }
            }

            // RFC 8881 18.32.3: the committed level returned MUST be at least the level requested.
            if (committed < arguments.stable.Value)
            {
                committed = arguments.stable.Value;
            }

            return new nfs_resop4
            {
                resop = nfs_opnum4.OP_WRITE,
                opwrite = new WRITE4res
                {
                    status = nfsstat4.NFS4_OK,
                    resok4 = new WRITE4resok
                    {
                        count = new count4 { Value = written },
                        committed = committed,
                        writeverf = new verifier4 { Value = (byte[])_Services.WriteVerifier.Clone() },
                    },
                },
            };
        }

        internal async Task<nfs_resop4> CommitAsync(COMMIT4args? arguments, Nfs41CompoundEnvironment environment)
        {
            Nfs41HandleResolution resolution = await RefreshCurrentAsync(environment).ConfigureAwait(false);
            if (resolution.Handle is null)
            {
                return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_COMMIT, resolution.Status);
            }

            Nfs41ResolvedHandle handle = resolution.Handle;
            nfsstat4 typeStatus = Nfs41OperationSupport.RequireRegularFile(handle.PathInfo.Kind);
            if (typeStatus != nfsstat4.NFS4_OK)
            {
                return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_COMMIT, typeStatus);
            }

            if (arguments?.offset is null || arguments.count is null)
            {
                return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_COMMIT, nfsstat4.NFS4ERR_BADXDR);
            }

            ulong offset = arguments.offset.Value;
            uint count = arguments.count.Value;
            if (count != 0U && offset > ulong.MaxValue - count)
            {
                // RFC 8881 18.3.3: an offset plus count beyond the maximum file offset is NFS4ERR_INVAL.
                return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_COMMIT, nfsstat4.NFS4ERR_INVAL);
            }

            try
            {
                await _Services.Host.CommitFileAsync(handle.Target.SourcePath, offset, count, environment.CancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception) when (Nfs41OperationSupport.IsHostException(exception))
            {
                return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_COMMIT, Nfs41OperationSupport.MapHostException(exception, nfsstat4.NFS4ERR_STALE));
            }

            return new nfs_resop4
            {
                resop = nfs_opnum4.OP_COMMIT,
                opcommit = new COMMIT4res
                {
                    status = nfsstat4.NFS4_OK,
                    resok4 = new COMMIT4resok { writeverf = new verifier4 { Value = (byte[])_Services.WriteVerifier.Clone() } },
                },
            };
        }

        private nfsstat4 CheckState(stateid4 stateId, Nfs41ResolvedHandle handle, Nfs41CompoundEnvironment environment, bool write)
        {
            Nfs41ClientRecord? client = environment.Client;
            if (client is null)
            {
                return nfsstat4.NFS4ERR_OP_NOT_IN_SESSION;
            }

            stateid4? effective = environment.ResolveStateIdArgument(stateId);
            if (effective is null)
            {
                return nfsstat4.NFS4ERR_BAD_STATEID;
            }

            Nfs41StateLookup lookup = _Services.State.ResolveStateId(client, effective, handle.FileKey, true, true, true, true);
            if (lookup.Status != nfsstat4.NFS4_OK)
            {
                return lookup.Status;
            }

            return _Services.State.CheckIo(lookup, handle.FileKey, write);
        }

        private async Task<Nfs41HandleResolution> RefreshCurrentAsync(Nfs41CompoundEnvironment environment)
        {
            Nfs41ResolvedHandle? handle = environment.State.CurrentHandle;
            if (handle is null)
            {
                return Nfs41HandleResolution.Failure(nfsstat4.NFS4ERR_NOFILEHANDLE);
            }

            Nfs41HandleResolution refreshed = await _Services.Handles.RefreshAsync(handle, environment.CancellationToken).ConfigureAwait(false);
            if (refreshed.Handle is not null)
            {
                environment.State.ReplaceCurrentHandleInfo(refreshed.Handle);
            }

            return refreshed;
        }
    }
}
