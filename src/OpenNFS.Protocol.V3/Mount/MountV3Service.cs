namespace OpenNFS.Protocol.V3.Mount
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V3.Generated;
    using OpenNFS.Protocol.V3.Server.Procedures;
    using OpenNFS.Rpc.Generated;
    using OpenNFS.Rpc.RpcMessages;
    using OpenNFS.Rpc.Security.RpcSecGss;
    using OpenNFS.Rpc.Xdr;
    using OpenNFS.Server;
    using OpenNFS.Server.Internal;
    using OpenNFS.Server.Requests;
    using OpenNFS.Server.Responses;

    internal sealed class MountV3Service
    {
        private const string AnonymousHostName = "anonymous";
        private readonly List<MountV3MountedExport> _mountedExports;
        private readonly object _syncRoot;
        private readonly OpenNfsServer _server;

        internal MountV3Service(OpenNfsServer server)
        {
            ArgumentNullException.ThrowIfNull(server);

            _server = server;
            _mountedExports = new List<MountV3MountedExport>();
            _syncRoot = new object();
        }

        internal async Task<RpcMessageEnvelope> DispatchAsync(RpcMessageEnvelope request, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(request);
            cancellationToken.ThrowIfCancellationRequested();

            rpc_msg_body? body = request.Header.body;
            if (body?.mtype != msg_type.CALL || body.cbody is null)
            {
                throw new ArgumentException("The MOUNT v3 service requires an ONC RPC call envelope.", nameof(request));
            }

            call_body callBody = body.cbody;
            if (callBody.rpcvers != RpcProtocolConstants.RpcVersion)
            {
                return RpcMessageFactory.CreateRejectedReply(
                    xid: request.Header.xid,
                    status: reject_stat.RPC_MISMATCH,
                    mismatchLowVersion: RpcProtocolConstants.RpcVersion,
                    mismatchHighVersion: RpcProtocolConstants.RpcVersion);
            }

            if (callBody.prog != (uint)MOUNT_PROGRAM_Program.Program)
            {
                return RpcMessageFactory.CreateAcceptedReply(
                    xid: request.Header.xid,
                    status: accept_stat.PROG_UNAVAIL);
            }

            if (callBody.vers != (uint)MOUNT_PROGRAM_Program.Version_MOUNT_V3)
            {
                return RpcMessageFactory.CreateAcceptedReply(
                    xid: request.Header.xid,
                    status: accept_stat.PROG_MISMATCH,
                    mismatchLowVersion: (uint)MOUNT_PROGRAM_Program.Version_MOUNT_V3,
                    mismatchHighVersion: (uint)MOUNT_PROGRAM_Program.Version_MOUNT_V3);
            }

            // RPCSEC_GSS is processed by the connection-level filter before dispatch (RFC 2203 Section 5.3.3.1).
            RpcMessageEnvelope? unauthenticated = NfsRpcSecGssGuard.RejectUnauthenticated(request);
            if (unauthenticated is not null)
            {
                return unauthenticated;
            }

            using NfsCallerContextScopeHandle callerScope = NfsCallerContextScope.Enter(
                NfsCallerContextFactory.Create(request, authenticatedCall: null, protocolVersion: 3, minorVersion: 0, cancellationToken));

            switch (callBody.proc)
            {
                case (uint)MOUNT_PROGRAM_Program.Procedure_MOUNT_V3_MOUNTPROC3_NULL:
                    if (request.ProcedurePayload.Length != 0)
                    {
                        return CreateGarbageArgumentsReply(request.Header.xid);
                    }

                    return RpcMessageFactory.CreateAcceptedReply(
                        xid: request.Header.xid,
                        status: accept_stat.SUCCESS);
                case (uint)MOUNT_PROGRAM_Program.Procedure_MOUNT_V3_MOUNTPROC3_MNT:
                    return await HandleMountAsync(request, cancellationToken).ConfigureAwait(false);
                case (uint)MOUNT_PROGRAM_Program.Procedure_MOUNT_V3_MOUNTPROC3_DUMP:
                    return HandleDump(request);
                case (uint)MOUNT_PROGRAM_Program.Procedure_MOUNT_V3_MOUNTPROC3_UMNT:
                    return await HandleUnmountAsync(request, cancellationToken).ConfigureAwait(false);
                case (uint)MOUNT_PROGRAM_Program.Procedure_MOUNT_V3_MOUNTPROC3_UMNTALL:
                    return await HandleUnmountAllAsync(request, cancellationToken).ConfigureAwait(false);
                case (uint)MOUNT_PROGRAM_Program.Procedure_MOUNT_V3_MOUNTPROC3_EXPORT:
                    return await HandleExportAsync(request, cancellationToken).ConfigureAwait(false);
                default:
                    return RpcMessageFactory.CreateAcceptedReply(
                        xid: request.Header.xid,
                        status: accept_stat.PROC_UNAVAIL);
            }
        }

        private static RpcMessageEnvelope CreateAuthenticationErrorReply(uint xid)
        {
            return RpcMessageFactory.CreateRejectedReply(
                xid: xid,
                status: reject_stat.AUTH_ERROR,
                authenticationStatus: auth_stat.AUTH_BADCRED);
        }

        private static RpcMessageEnvelope CreateTooWeakReply(uint xid)
        {
            return RpcMessageFactory.CreateRejectedReply(
                xid: xid,
                status: reject_stat.AUTH_ERROR,
                authenticationStatus: auth_stat.AUTH_TOOWEAK);
        }

        /// <summary>
        /// Tells whether the call carries no identity: an AUTH_NONE credential, or none at all. RFC 1813 5.1.1 allows
        /// AUTH_NONE on NULL only, and 5.2.1, 5.2.3 and 5.2.4 require AUTH_UNIX or better for MNT, UMNT and UMNTALL.
        /// </summary>
        private static bool IsAnonymous(RpcMessageEnvelope request)
        {
            opaque_auth? credential = request.Header.body?.cbody?.cred;
            return credential?.flavor is null || credential.flavor == auth_flavor.AUTH_NONE;
        }

        private static RpcMessageEnvelope CreateGarbageArgumentsReply(uint xid)
        {
            return RpcMessageFactory.CreateAcceptedReply(
                xid: xid,
                status: accept_stat.GARBAGE_ARGS);
        }

        private static exports CreateExportList(IReadOnlyList<OpenNfsExportDefinition> exportsToEncode)
        {
            exports next = new exports
            {
                Value = null,
            };

            for (int index = exportsToEncode.Count - 1; index >= 0; index--)
            {
                OpenNfsExportDefinition exportDefinition = exportsToEncode[index];
                next = new exports
                {
                    Value = new exportnode
                    {
                        ex_dir = new dirpath
                        {
                            Value = exportDefinition.ExportPath,
                        },
                        ex_groups = new groups
                        {
                            Value = null,
                        },
                        ex_next = next,
                    },
                };
            }

            return next;
        }

        private static mountlist CreateMountList(IReadOnlyList<MountV3MountedExport> mountedExports)
        {
            mountlist next = new mountlist
            {
                Value = null,
            };

            for (int index = mountedExports.Count - 1; index >= 0; index--)
            {
                MountV3MountedExport mountedExport = mountedExports[index];
                next = new mountlist
                {
                    Value = new mountbody
                    {
                        ml_hostname = new name
                        {
                            Value = mountedExport.HostName,
                        },
                        ml_directory = new dirpath
                        {
                            Value = mountedExport.ExportPath,
                        },
                        ml_next = next,
                    },
                };
            }

            return next;
        }

        private static string GetHostName(call_body callBody)
        {
            opaque_auth? credential = callBody.cred;
            if (credential?.flavor is null || credential.flavor == auth_flavor.AUTH_NONE)
            {
                return AnonymousHostName;
            }

            if (credential.flavor == auth_flavor.AUTH_SYS)
            {
                authsys_parms parameters = RpcAuthenticationCodec.ReadSystem(credential);

                if (string.IsNullOrWhiteSpace(parameters.machinename))
                {
                    return AnonymousHostName;
                }

                return parameters.machinename;
            }

            return credential.flavor.Value.ToString();
        }

        private static bool TryReadPayload<TPayload>(
            RpcMessageEnvelope request,
            Func<XdrReader, TPayload> readValue,
            out TPayload payload,
            out RpcMessageEnvelope? errorReply)
        {
            ArgumentNullException.ThrowIfNull(request);
            ArgumentNullException.ThrowIfNull(readValue);

            try
            {
                payload = Nfs3ProcedurePayloadCodec.ReadPayload(request.ProcedurePayload, readValue);
                errorReply = null;
                return true;
            }
            catch (XdrDataException)
            {
                payload = default!;
                errorReply = CreateGarbageArgumentsReply(request.Header.xid);
                return false;
            }
        }

        private static bool TryReadVoidPayload(RpcMessageEnvelope request, out RpcMessageEnvelope? errorReply)
        {
            ArgumentNullException.ThrowIfNull(request);

            if (request.ProcedurePayload.Length == 0)
            {
                errorReply = null;
                return true;
            }

            errorReply = CreateGarbageArgumentsReply(request.Header.xid);
            return false;
        }

        private static bool TryResolveHostName(
            RpcMessageEnvelope request,
            out string hostName,
            out RpcMessageEnvelope? errorReply)
        {
            ArgumentNullException.ThrowIfNull(request);

            hostName = string.Empty;

            rpc_msg_body? body = request.Header.body;
            if (body?.cbody is null)
            {
                errorReply = CreateAuthenticationErrorReply(request.Header.xid);
                return false;
            }

            try
            {
                hostName = GetHostName(body.cbody);
                errorReply = null;
                return true;
            }
            catch (InvalidDataException)
            {
                errorReply = CreateAuthenticationErrorReply(request.Header.xid);
                return false;
            }
            catch (XdrDataException)
            {
                errorReply = CreateAuthenticationErrorReply(request.Header.xid);
                return false;
            }
        }

        private void AddMountedExport(string hostName, string exportPath)
        {
            lock (_syncRoot)
            {
                for (int index = 0; index < _mountedExports.Count; index++)
                {
                    MountV3MountedExport mountedExport = _mountedExports[index];
                    if (string.Equals(mountedExport.HostName, hostName, StringComparison.OrdinalIgnoreCase)
                        && string.Equals(mountedExport.ExportPath, exportPath, StringComparison.Ordinal))
                    {
                        return;
                    }
                }

                _mountedExports.Add(new MountV3MountedExport(hostName, exportPath));
            }
        }

        private async Task<NfsMountAccessDisposition> AuthorizeAsync(
            NfsMountOperation operation,
            string hostName,
            OpenNfsExportDefinition exportDefinition,
            CancellationToken cancellationToken)
        {
            NfsAuthorizeMountResponse? response =
                await _server.Settings.InstrumentedMountAuthorization.AuthorizeAsync(
                    new NfsAuthorizeMountRequest(
                        operation,
                        hostName,
                        exportDefinition,
                        cancellationToken)).ConfigureAwait(false);

            if (response is null)
            {
                throw new InvalidOperationException("The configured mount authorization contract returned null instead of an authorization response.");
            }

            return response.Disposition;
        }

        private async Task<RpcMessageEnvelope> HandleExportAsync(RpcMessageEnvelope request, CancellationToken cancellationToken)
        {
            if (!TryReadVoidPayload(request, out RpcMessageEnvelope? errorReply))
            {
                return errorReply!;
            }

            if (!TryResolveHostName(request, out string hostName, out RpcMessageEnvelope? credentialErrorReply))
            {
                return credentialErrorReply!;
            }

            try
            {
                IReadOnlyList<OpenNfsExportDefinition> configuredExports =
                    await _server.GetExportsAsync(cancellationToken).ConfigureAwait(false);
                List<OpenNfsExportDefinition> exportsToEncode = new List<OpenNfsExportDefinition>(configuredExports.Count);

                for (int index = 0; index < configuredExports.Count; index++)
                {
                    OpenNfsExportDefinition exportDefinition = configuredExports[index];
                    NfsMountAccessDisposition disposition =
                        await AuthorizeAsync(
                            NfsMountOperation.ListExports,
                            hostName,
                            exportDefinition,
                            cancellationToken).ConfigureAwait(false);

                    if (disposition == NfsMountAccessDisposition.Allow)
                    {
                        exportsToEncode.Add(exportDefinition);
                    }
                }

                return Nfs3ProcedurePayloadCodec.CreateAcceptedSuccessReply(
                    request.Header.xid,
                    CreateExportList(exportsToEncode),
                    static (value, writer) => value.WriteTo(writer));
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception)
            {
                return RpcMessageFactory.CreateAcceptedReply(
                    xid: request.Header.xid,
                    status: accept_stat.SYSTEM_ERR);
            }
        }

        private RpcMessageEnvelope HandleDump(RpcMessageEnvelope request)
        {
            if (!TryReadVoidPayload(request, out RpcMessageEnvelope? errorReply))
            {
                return errorReply!;
            }

            List<MountV3MountedExport> mountedExportsSnapshot = GetMountedExportsSnapshot();
            return Nfs3ProcedurePayloadCodec.CreateAcceptedSuccessReply(
                request.Header.xid,
                CreateMountList(mountedExportsSnapshot),
                static (value, writer) => value.WriteTo(writer));
        }

        private async Task<RpcMessageEnvelope> HandleMountAsync(RpcMessageEnvelope request, CancellationToken cancellationToken)
        {
            if (!TryReadPayload(request, dirpath.ReadFrom, out dirpath requestedPath, out RpcMessageEnvelope? payloadErrorReply))
            {
                return payloadErrorReply!;
            }

            if (!TryResolveHostName(request, out string hostName, out RpcMessageEnvelope? credentialErrorReply))
            {
                return credentialErrorReply!;
            }

            try
            {
                IReadOnlyList<OpenNfsExportDefinition> configuredExports =
                    await _server.GetExportsAsync(cancellationToken).ConfigureAwait(false);

                OpenNfsExportDefinition? matchingExport = null;
                NfsMountAccessDisposition matchingDisposition = NfsMountAccessDisposition.Hide;
                for (int index = 0; index < configuredExports.Count; index++)
                {
                    OpenNfsExportDefinition exportDefinition = configuredExports[index];
                    if (string.Equals(exportDefinition.ExportPath, requestedPath.Value, StringComparison.Ordinal))
                    {
                        matchingExport = exportDefinition;
                        matchingDisposition =
                            await AuthorizeAsync(
                                NfsMountOperation.Mount,
                                hostName,
                                exportDefinition,
                                cancellationToken).ConfigureAwait(false);
                        break;
                    }
                }

                // RFC 1813 5.2.1: "AUTH_UNIX authentication or better is required", so AUTH_NONE is AUTH_ERROR AUTH_TOOWEAK
                // (RFC 5531 9) unless the export opts in. A missing export answers the same way, so an anonymous caller
                // learns nothing about which paths exist.
                if (IsAnonymous(request) && (matchingExport is null || !matchingExport.AllowAuthNoneMount))
                {
                    return CreateTooWeakReply(request.Header.xid);
                }

                if (matchingExport is null)
                {
                    return CreateMountResponse(
                        request.Header.xid,
                        new mountres3
                        {
                            fhs_status = mountstat3.MNT3ERR_NOENT,
                        });
                }

                if (matchingDisposition == NfsMountAccessDisposition.Hide)
                {
                    return CreateMountResponse(
                        request.Header.xid,
                        new mountres3
                        {
                            fhs_status = mountstat3.MNT3ERR_NOENT,
                        });
                }

                if (matchingDisposition == NfsMountAccessDisposition.Deny)
                {
                    return CreateMountResponse(
                        request.Header.xid,
                        new mountres3
                        {
                            fhs_status = mountstat3.MNT3ERR_ACCES,
                        });
                }

                NfsFileHandleTarget rootTarget = new NfsFileHandleTarget(
                    matchingExport.ExportPath,
                    matchingExport.SourcePath);
                if (_server.Settings.UsesOpaqueIdentity || _server.Settings.AccessControl is not null)
                {
                    NfsGetPathInfoResponse rootPathInfo =
                        await _server.Settings.InstrumentedFileSystem.GetPathInfoAsync(
                            new NfsGetPathInfoRequest(matchingExport.SourcePath, cancellationToken)).ConfigureAwait(false);
                    if (_server.Settings.UsesOpaqueIdentity)
                    {
                        // Mint the root handle with the host's stable identity so it matches handles minted from LOOKUP answers.
                        rootTarget = NfsObjectIdentitySupport.WithIdentity(rootTarget, rootPathInfo.PathInfo);
                    }

                    if (_server.Settings.AccessControl is not null
                        && await NfsHostExtensionCalls.GetGrantedRightsAsync(
                            _server.Settings,
                            matchingExport.SourcePath,
                            rootPathInfo.PathInfo.Kind,
                            rootPathInfo.PathInfo.Kind == NfsPathKind.Directory ? NfsAccessRights.Read | NfsAccessRights.Lookup : NfsAccessRights.Read,
                            NfsAccessCheckReason.Mount,
                            cancellationToken).ConfigureAwait(false) == NfsAccessRights.None)
                    {
                        return CreateMountResponse(request.Header.xid, new mountres3 { fhs_status = mountstat3.MNT3ERR_ACCES });
                    }
                }

                NfsFileHandle rootHandle =
                    await _server.CreateFileHandleAsync(rootTarget, cancellationToken).ConfigureAwait(false);

                byte[] handleBytes = rootHandle.ToArray();
                if (handleBytes.Length > (int)Nfs3Constants.FHSIZE3)
                {
                    return CreateMountResponse(
                        request.Header.xid,
                        new mountres3
                        {
                            fhs_status = mountstat3.MNT3ERR_SERVERFAULT,
                        });
                }

                AddMountedExport(hostName, matchingExport.ExportPath);

                // Recorded so an RPCSEC_GSS context created next on this connection can have its keys chosen per export.
                request.Connection?.NoteSecurityExport(matchingExport.ExportPath);

                return CreateMountResponse(
                    request.Header.xid,
                    new mountres3
                    {
                        fhs_status = mountstat3.MNT3_OK,
                        mountinfo = new mountres3_ok
                        {
                            fhandle = new fhandle3
                            {
                                Value = handleBytes,
                            },
                            // RFC 2623 Section 2.2: the flavors this server accepts for the export, preferred first.
                            auth_flavors = NfsSecurityFlavorCatalog.GetMountFlavors(_server.Settings),
                        },
                    });
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception exception)
            {
                return CreateMountResponse(
                    request.Header.xid,
                    new mountres3
                    {
                        fhs_status = exception switch
                        {
                            NfsNotPermittedException => mountstat3.MNT3ERR_PERM,
                            UnauthorizedAccessException => mountstat3.MNT3ERR_ACCES,
                            FileNotFoundException or DirectoryNotFoundException => mountstat3.MNT3ERR_NOENT,
                            _ => mountstat3.MNT3ERR_SERVERFAULT,
                        },
                    });
            }
        }

        private async Task<RpcMessageEnvelope> HandleUnmountAsync(RpcMessageEnvelope request, CancellationToken cancellationToken)
        {
            if (!TryReadPayload(request, dirpath.ReadFrom, out dirpath requestedPath, out RpcMessageEnvelope? payloadErrorReply))
            {
                return payloadErrorReply!;
            }

            if (!TryResolveHostName(request, out string hostName, out RpcMessageEnvelope? credentialErrorReply))
            {
                return credentialErrorReply!;
            }

            // RFC 1813 5.2.3: AUTH_UNIX or better is required; AUTH_NONE may only remove a mount of an export that admits it.
            if (IsAnonymous(request))
            {
                RpcMessageEnvelope? refusal = await RefuseAnonymousAsync(
                    request.Header.xid,
                    exportDefinition => string.Equals(exportDefinition.ExportPath, requestedPath.Value, StringComparison.Ordinal),
                    cancellationToken).ConfigureAwait(false);
                if (refusal is not null)
                {
                    return refusal;
                }
            }

            lock (_syncRoot)
            {
                for (int index = _mountedExports.Count - 1; index >= 0; index--)
                {
                    MountV3MountedExport mountedExport = _mountedExports[index];
                    if (string.Equals(mountedExport.HostName, hostName, StringComparison.OrdinalIgnoreCase)
                        && string.Equals(mountedExport.ExportPath, requestedPath.Value, StringComparison.Ordinal))
                    {
                        _mountedExports.RemoveAt(index);
                    }
                }
            }

            return RpcMessageFactory.CreateAcceptedReply(
                xid: request.Header.xid,
                status: accept_stat.SUCCESS);
        }

        private async Task<RpcMessageEnvelope> HandleUnmountAllAsync(RpcMessageEnvelope request, CancellationToken cancellationToken)
        {
            if (!TryReadVoidPayload(request, out RpcMessageEnvelope? payloadErrorReply))
            {
                return payloadErrorReply!;
            }

            if (!TryResolveHostName(request, out string hostName, out RpcMessageEnvelope? credentialErrorReply))
            {
                return credentialErrorReply!;
            }

            // RFC 1813 5.2.4: AUTH_UNIX or better is required; AUTH_NONE is accepted only when some export admits it.
            if (IsAnonymous(request))
            {
                RpcMessageEnvelope? refusal = await RefuseAnonymousAsync(
                    request.Header.xid,
                    static _ => true,
                    cancellationToken).ConfigureAwait(false);
                if (refusal is not null)
                {
                    return refusal;
                }
            }

            lock (_syncRoot)
            {
                for (int index = _mountedExports.Count - 1; index >= 0; index--)
                {
                    MountV3MountedExport mountedExport = _mountedExports[index];
                    if (string.Equals(mountedExport.HostName, hostName, StringComparison.OrdinalIgnoreCase))
                    {
                        _mountedExports.RemoveAt(index);
                    }
                }
            }

            return RpcMessageFactory.CreateAcceptedReply(
                xid: request.Header.xid,
                status: accept_stat.SUCCESS);
        }

        /// <summary>
        /// Returns AUTH_ERROR AUTH_TOOWEAK unless an export the predicate selects has <see cref="OpenNfsExportDefinition.AllowAuthNoneMount"/>
        /// set, in which case it returns null and the AUTH_NONE call goes on. SYSTEM_ERR when the exports cannot be read.
        /// </summary>
        private async Task<RpcMessageEnvelope?> RefuseAnonymousAsync(
            uint xid,
            Func<OpenNfsExportDefinition, bool> selects,
            CancellationToken cancellationToken)
        {
            IReadOnlyList<OpenNfsExportDefinition> configuredExports;
            try
            {
                configuredExports = await _server.GetExportsAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception)
            {
                return RpcMessageFactory.CreateAcceptedReply(
                    xid: xid,
                    status: accept_stat.SYSTEM_ERR);
            }

            for (int index = 0; index < configuredExports.Count; index++)
            {
                OpenNfsExportDefinition exportDefinition = configuredExports[index];
                if (exportDefinition.AllowAuthNoneMount && selects(exportDefinition))
                {
                    return null;
                }
            }

            return CreateTooWeakReply(xid);
        }

        private RpcMessageEnvelope CreateMountResponse(uint xid, mountres3 response)
        {
            return Nfs3ProcedurePayloadCodec.CreateAcceptedSuccessReply(
                xid,
                response,
                static (value, writer) => value.WriteTo(writer));
        }

        private List<MountV3MountedExport> GetMountedExportsSnapshot()
        {
            lock (_syncRoot)
            {
                return new List<MountV3MountedExport>(_mountedExports);
            }
        }
    }
}
