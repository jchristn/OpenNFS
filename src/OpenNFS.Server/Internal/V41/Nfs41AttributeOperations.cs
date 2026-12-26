namespace OpenNFS.Server.Internal.V41
{
    using System;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V41.Generated;
    using OpenNFS.Server.State;

    /// <summary>
    /// ACCESS, GETATTR, SETATTR, VERIFY and NVERIFY (RFC 8881 Sections 18.1, 18.7, 18.15, 18.30 and 18.31).
    /// </summary>
    internal sealed class Nfs41AttributeOperations
    {
        private const uint AccessRead = (uint)Nfs41Constants.ACCESS4_READ;
        private const uint AccessLookup = (uint)Nfs41Constants.ACCESS4_LOOKUP;
        private const uint AccessModify = (uint)Nfs41Constants.ACCESS4_MODIFY;
        private const uint AccessExtend = (uint)Nfs41Constants.ACCESS4_EXTEND;
        private const uint AccessDelete = (uint)Nfs41Constants.ACCESS4_DELETE;
        private const uint AccessExecute = (uint)Nfs41Constants.ACCESS4_EXECUTE;
        private const uint AccessAll = AccessRead | AccessLookup | AccessModify | AccessExtend | AccessDelete | AccessExecute;
        private const uint ExecuteModeBits = 0x49U;

        private readonly Nfs41OperationServices _Services;

        internal Nfs41AttributeOperations(Nfs41OperationServices services)
        {
            ArgumentNullException.ThrowIfNull(services);
            _Services = services;
        }

        internal async Task<nfs_resop4> AccessAsync(ACCESS4args? arguments, Nfs41CompoundEnvironment environment)
        {
            Nfs41HandleResolution current = await RefreshCurrentAsync(environment).ConfigureAwait(false);
            if (current.Handle is null)
            {
                return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_ACCESS, current.Status);
            }

            if (arguments is null)
            {
                return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_ACCESS, nfsstat4.NFS4ERR_BADXDR);
            }

            uint requested = arguments.access;
            if ((requested & ~AccessAll) != 0U)
            {
                return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_ACCESS, nfsstat4.NFS4ERR_INVAL);
            }

            Nfs41ResolvedHandle handle = current.Handle;
            uint applicable = handle.PathInfo.Kind switch
            {
                NfsPathKind.Directory => AccessRead | AccessLookup | AccessModify | AccessExtend | AccessDelete,
                NfsPathKind.File => AccessRead | AccessModify | AccessExtend | AccessExecute,
                _ => AccessRead,
            };
            uint supported = requested & applicable;
            uint granted = supported;
            if (handle.Export.ReadOnly)
            {
                granted &= ~(AccessModify | AccessExtend | AccessDelete);
            }

            // RFC 8881 18.1.3: EXECUTE is judged only by execute permission bits.
            if ((granted & AccessExecute) != 0U && handle.PathInfo.Mode.HasValue && (handle.PathInfo.Mode.Value & ExecuteModeBits) == 0U)
            {
                granted &= ~AccessExecute;
            }

            granted = (uint)await NfsHostExtensionCalls.GetGrantedRightsAsync(
                _Services.Host.Settings,
                handle.Target.SourcePath,
                handle.PathInfo.Kind,
                (NfsAccessRights)granted,
                NfsAccessCheckReason.Access,
                environment.CancellationToken).ConfigureAwait(false);

            return new nfs_resop4
            {
                resop = nfs_opnum4.OP_ACCESS,
                opaccess = new ACCESS4res
                {
                    status = nfsstat4.NFS4_OK,
                    resok4 = new ACCESS4resok { supported = supported, access = granted },
                },
            };
        }

        internal async Task<nfs_resop4> GetAttributesAsync(GETATTR4args? arguments, Nfs41CompoundEnvironment environment)
        {
            Nfs41HandleResolution current = await RefreshCurrentAsync(environment).ConfigureAwait(false);
            if (current.Handle is null)
            {
                return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_GETATTR, current.Status);
            }

            if (arguments?.attr_request?.Value is null)
            {
                return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_GETATTR, nfsstat4.NFS4ERR_BADXDR);
            }

            // RFC 8881 10.4.3: size and change of a file another client holds a write delegation for come from CB_GETATTR.
            Nfs41ResolvedHandle? reported = await _Services.DelegationOperations.ApplyWriteDelegationAttributesAsync(environment, current.Handle, arguments.attr_request).ConfigureAwait(false);
            if (reported is null)
            {
                return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_GETATTR, nfsstat4.NFS4ERR_DELAY);
            }

            Nfs41AttributeEncodeResult encoded;
            try
            {
                encoded = await Nfs41AttributeEncoder.EncodeAsync(
                    _Services.Host,
                    reported,
                    arguments.attr_request,
                    environment.AttributeOptions,
                    environment.CancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception) when (Nfs41OperationSupport.IsHostException(exception))
            {
                return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_GETATTR, Nfs41OperationSupport.MapHostException(exception, nfsstat4.NFS4ERR_STALE));
            }

            if (encoded.Attributes is null)
            {
                return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_GETATTR, encoded.Status);
            }

            return new nfs_resop4
            {
                resop = nfs_opnum4.OP_GETATTR,
                opgetattr = new GETATTR4res
                {
                    status = nfsstat4.NFS4_OK,
                    resok4 = new GETATTR4resok { obj_attributes = encoded.Attributes },
                },
            };
        }

        internal async Task<nfs_resop4> SetAttributesAsync(SETATTR4args? arguments, Nfs41CompoundEnvironment environment)
        {
            Nfs41HandleResolution current = await RefreshCurrentAsync(environment).ConfigureAwait(false);
            if (current.Handle is null)
            {
                return CreateSetAttributesResult(current.Status, null);
            }

            if (arguments?.obj_attributes is null || arguments.stateid is null)
            {
                return CreateSetAttributesResult(nfsstat4.NFS4ERR_BADXDR, null);
            }

            if (!Nfs41AttributeDecoder.TryDecodeSettable(
                arguments.obj_attributes,
                _Services.Host.Capabilities,
                null,
                out Nfs41SetAttributeUpdate? update,
                out nfsstat4 decodeStatus,
                environment.MinorVersion) || update is null)
            {
                return CreateSetAttributesResult(decodeStatus, null);
            }

            Nfs41ResolvedHandle handle = current.Handle;
            if (update.IsEmpty)
            {
                return CreateSetAttributesResult(nfsstat4.NFS4_OK, null);
            }

            if (handle.Export.ReadOnly)
            {
                return CreateSetAttributesResult(nfsstat4.NFS4ERR_ROFS, null);
            }

            if (update.Size.HasValue)
            {
                if (handle.PathInfo.Kind == NfsPathKind.Directory)
                {
                    return CreateSetAttributesResult(nfsstat4.NFS4ERR_ISDIR, null);
                }

                if (handle.PathInfo.Kind != NfsPathKind.File)
                {
                    return CreateSetAttributesResult(nfsstat4.NFS4ERR_INVAL, null);
                }

                // RFC 8881 18.30.3: setting size has the locking requirements of a WRITE.
                nfsstat4 stateStatus = CheckWriteState(arguments.stateid, handle, environment);
                if (stateStatus == nfsstat4.NFS4_OK)
                {
                    stateStatus = await _Services.State.CheckGraceIoAsync(
                        environment.Client!, handle, NfsStateIoKind.Write, Math.Min(update.Size.Value, handle.PathInfo.Length), 0UL, environment.CancellationToken).ConfigureAwait(false);
                }

                if (stateStatus != nfsstat4.NFS4_OK)
                {
                    return CreateSetAttributesResult(stateStatus, null);
                }
            }

            Nfs41AttributeApplyResult applied = await Nfs41AttributeApplier.ApplyAsync(
                _Services.Host,
                handle,
                update,
                environment.CancellationToken).ConfigureAwait(false);
            Nfs41HandleResolution refreshed = await _Services.Handles.RefreshAsync(handle, environment.CancellationToken).ConfigureAwait(false);
            if (refreshed.Handle is not null)
            {
                environment.State.ReplaceCurrentHandleInfo(refreshed.Handle);
            }

            return CreateSetAttributesResult(applied.Status, Nfs41AttributeEncoder.CreateBitmap(applied.SetAttributeIds));
        }

        internal async Task<nfs_resop4> VerifyAsync(nfs_opnum4 operation, fattr4? attributes, Nfs41CompoundEnvironment environment)
        {
            Nfs41HandleResolution current = await RefreshCurrentAsync(environment).ConfigureAwait(false);
            if (current.Handle is null)
            {
                return Nfs41ResultFactory.CreateStatus(operation, current.Status);
            }

            nfsstat4 status;
            try
            {
                status = await Nfs41AttributeVerifier.VerifyAsync(
                    _Services.Host,
                    current.Handle,
                    attributes,
                    environment.AttributeOptions,
                    operation == nfs_opnum4.OP_VERIFY,
                    environment.CancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception) when (Nfs41OperationSupport.IsHostException(exception))
            {
                status = Nfs41OperationSupport.MapHostException(exception, nfsstat4.NFS4ERR_STALE);
            }

            return Nfs41ResultFactory.CreateStatus(operation, status);
        }

        private static nfs_resop4 CreateSetAttributesResult(nfsstat4 status, bitmap4? set)
        {
            return new nfs_resop4
            {
                resop = nfs_opnum4.OP_SETATTR,
                opsetattr = new SETATTR4res { status = status, attrsset = set ?? Nfs41OperationSupport.EmptyBitmap() },
            };
        }

        private nfsstat4 CheckWriteState(stateid4 stateId, Nfs41ResolvedHandle handle, Nfs41CompoundEnvironment environment)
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

            return _Services.State.CheckIo(lookup, handle.FileKey, write: true);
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
