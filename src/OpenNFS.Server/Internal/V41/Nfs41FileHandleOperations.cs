namespace OpenNFS.Server.Internal.V41
{
    using System;
    using System.Collections.Generic;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V41.Generated;

    /// <summary>
    /// PUTFH, PUTROOTFH, PUTPUBFH, GETFH, SAVEFH, RESTOREFH, LOOKUP, LOOKUPP, SECINFO and SECINFO_NO_NAME
    /// (RFC 8881 Sections 18.8, 18.13, 18.14, 18.19 to 18.21, 18.27, 18.28, 18.29 and 18.45).
    /// </summary>
    internal sealed class Nfs41FileHandleOperations
    {
        private const uint AuthSysFlavor = 1U;
        private const uint AuthNoneFlavor = 0U;

        private readonly Nfs41OperationServices _Services;

        internal Nfs41FileHandleOperations(Nfs41OperationServices services)
        {
            ArgumentNullException.ThrowIfNull(services);
            _Services = services;
        }

        internal async Task<nfs_resop4> PutFileHandleAsync(PUTFH4args? arguments, Nfs41CompoundEnvironment environment)
        {
            Nfs41HandleResolution resolution = await _Services.Handles.ResolveWireHandleAsync(arguments?.@object, environment.CancellationToken).ConfigureAwait(false);
            if (resolution.Handle is not null)
            {
                environment.State.SetCurrentHandle(resolution.Handle);
            }

            return new nfs_resop4 { resop = nfs_opnum4.OP_PUTFH, opputfh = new PUTFH4res { status = resolution.Status } };
        }

        internal async Task<nfs_resop4> PutRootFileHandleAsync(nfs_opnum4 operation, Nfs41CompoundEnvironment environment)
        {
            // PUTPUBFH: this server's public filehandle is its root filehandle (RFC 8881 18.20.3).
            Nfs41HandleResolution resolution = await _Services.Handles.ResolveRootAsync(environment.CancellationToken).ConfigureAwait(false);
            if (resolution.Handle is not null)
            {
                environment.State.SetCurrentHandle(resolution.Handle);
            }

            return Nfs41ResultFactory.CreateStatus(operation, resolution.Status);
        }

        internal nfs_resop4 GetFileHandle(Nfs41CompoundEnvironment environment)
        {
            Nfs41ResolvedHandle? current = environment.State.CurrentHandle;
            if (current is null)
            {
                return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_GETFH, nfsstat4.NFS4ERR_NOFILEHANDLE);
            }

            return new nfs_resop4
            {
                resop = nfs_opnum4.OP_GETFH,
                opgetfh = new GETFH4res
                {
                    status = nfsstat4.NFS4_OK,
                    resok4 = new GETFH4resok { @object = new nfs_fh4 { Value = current.FileHandle.Bytes.ToArray() } },
                },
            };
        }

        internal nfs_resop4 SaveFileHandle(Nfs41CompoundEnvironment environment)
        {
            nfsstat4 status = environment.State.SaveCurrent() ? nfsstat4.NFS4_OK : nfsstat4.NFS4ERR_NOFILEHANDLE;
            return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_SAVEFH, status);
        }

        internal nfs_resop4 RestoreFileHandle(Nfs41CompoundEnvironment environment)
        {
            // RFC 8881 18.27.3: RESTOREFH without a saved filehandle is NFS4ERR_NOFILEHANDLE.
            nfsstat4 status = environment.State.RestoreSaved() ? nfsstat4.NFS4_OK : nfsstat4.NFS4ERR_NOFILEHANDLE;
            return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_RESTOREFH, status);
        }

        internal async Task<nfs_resop4> LookupAsync(LOOKUP4args? arguments, Nfs41CompoundEnvironment environment)
        {
            Nfs41ResolvedHandle? current = environment.State.CurrentHandle;
            if (current is null)
            {
                return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_LOOKUP, nfsstat4.NFS4ERR_NOFILEHANDLE);
            }

            nfsstat4 typeStatus = Nfs41OperationSupport.RequireDirectory(current.PathInfo.Kind);
            if (typeStatus != nfsstat4.NFS4_OK)
            {
                return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_LOOKUP, typeStatus);
            }

            nfsstat4 nameStatus = Nfs41OperationSupport.TryReadComponent(arguments?.objname, out string name);
            if (nameStatus != nfsstat4.NFS4_OK)
            {
                return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_LOOKUP, nameStatus == nfsstat4.NFS4ERR_BADNAME ? nfsstat4.NFS4ERR_NOENT : nameStatus);
            }

            Nfs41HandleResolution resolution = await _Services.Handles.LookupChildAsync(current, name, environment.CancellationToken).ConfigureAwait(false);
            if (resolution.Handle is not null)
            {
                environment.State.SetCurrentHandle(resolution.Handle);
            }

            return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_LOOKUP, resolution.Status);
        }

        internal async Task<nfs_resop4> LookupParentAsync(Nfs41CompoundEnvironment environment)
        {
            Nfs41ResolvedHandle? current = environment.State.CurrentHandle;
            if (current is null)
            {
                return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_LOOKUPP, nfsstat4.NFS4ERR_NOFILEHANDLE);
            }

            nfsstat4 typeStatus = Nfs41OperationSupport.RequireDirectory(current.PathInfo.Kind);
            if (typeStatus != nfsstat4.NFS4_OK)
            {
                return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_LOOKUPP, typeStatus);
            }

            Nfs41HandleResolution resolution = await _Services.Handles.ResolveParentAsync(current, environment.CancellationToken).ConfigureAwait(false);
            if (resolution.Handle is not null)
            {
                environment.State.SetCurrentHandle(resolution.Handle);
            }

            return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_LOOKUPP, resolution.Status);
        }

        internal async Task<nfs_resop4> SecurityInfoAsync(SECINFO4args? arguments, Nfs41CompoundEnvironment environment)
        {
            Nfs41ResolvedHandle? current = environment.State.CurrentHandle;
            if (current is null)
            {
                return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_SECINFO, nfsstat4.NFS4ERR_NOFILEHANDLE);
            }

            nfsstat4 typeStatus = Nfs41OperationSupport.RequireDirectory(current.PathInfo.Kind);
            if (typeStatus != nfsstat4.NFS4_OK)
            {
                return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_SECINFO, typeStatus);
            }

            nfsstat4 nameStatus = Nfs41OperationSupport.TryReadComponent(arguments?.name, out string name);
            if (nameStatus != nfsstat4.NFS4_OK)
            {
                return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_SECINFO, nameStatus == nfsstat4.NFS4ERR_BADNAME ? nfsstat4.NFS4ERR_NOENT : nameStatus);
            }

            Nfs41HandleResolution resolution = await _Services.Handles.LookupChildAsync(current, name, environment.CancellationToken).ConfigureAwait(false);
            if (resolution.Handle is null)
            {
                return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_SECINFO, resolution.Status);
            }

            // Recorded so an RPCSEC_GSS context created next on this connection can have its keys chosen per export.
            NfsCallerContextScope.Current?.Connection?.NoteSecurityExport(resolution.Handle.Export.ExportPath);
            environment.State.ClearCurrentHandle();
            return new nfs_resop4
            {
                resop = nfs_opnum4.OP_SECINFO,
                opsecinfo = new SECINFO4res { status = nfsstat4.NFS4_OK, resok4 = CreateFlavors() },
            };
        }

        internal async Task<nfs_resop4> SecurityInfoNoNameAsync(SECINFO_NO_NAME4args? arguments, Nfs41CompoundEnvironment environment)
        {
            Nfs41ResolvedHandle? current = environment.State.CurrentHandle;
            if (current is null)
            {
                return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_SECINFO_NO_NAME, nfsstat4.NFS4ERR_NOFILEHANDLE);
            }

            if (arguments?.Value is null)
            {
                return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_SECINFO_NO_NAME, nfsstat4.NFS4ERR_BADXDR);
            }

            if (arguments.Value.Value == secinfo_style4.SECINFO_STYLE4_PARENT)
            {
                if (current.PathInfo.Kind != NfsPathKind.Directory)
                {
                    return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_SECINFO_NO_NAME, nfsstat4.NFS4ERR_NOTDIR);
                }

                // RFC 8881 18.45.3: with no parent directory, SECINFO_NO_NAME MUST return NFS4ERR_NOENT.
                Nfs41HandleResolution parent = await _Services.Handles.ResolveParentAsync(current, environment.CancellationToken).ConfigureAwait(false);
                if (parent.Handle is null)
                {
                    return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_SECINFO_NO_NAME, parent.Status);
                }
            }
            else if (arguments.Value.Value != secinfo_style4.SECINFO_STYLE4_CURRENT_FH)
            {
                return Nfs41ResultFactory.CreateStatus(nfs_opnum4.OP_SECINFO_NO_NAME, nfsstat4.NFS4ERR_INVAL);
            }

            NfsCallerContextScope.Current?.Connection?.NoteSecurityExport(current.Export.ExportPath);
            environment.State.ClearCurrentHandle();
            return new nfs_resop4
            {
                resop = nfs_opnum4.OP_SECINFO_NO_NAME,
                opsecinfo_no_name = new SECINFO_NO_NAME4res
                {
                    Value = new SECINFO4res { status = nfsstat4.NFS4_OK, resok4 = CreateFlavors() },
                },
            };
        }

        private SECINFO4resok CreateFlavors()
        {
            // RFC 8881 Section 2.6.3.1 and Section 18.29.3: the flavors the server accepts, in order of preference; the
            // Kerberos V5 triples (Section 2.2.1.1.1.1) only when an RPCSEC_GSS mechanism is registered.
            List<secinfo4> flavors = new List<secinfo4>();
            foreach (uint service in NfsSecurityFlavorCatalog.GetRpcSecGssServices(_Services.Settings))
            {
                flavors.Add(new secinfo4
                {
                    flavor = NfsSecurityFlavorCatalog.RpcSecGssFlavor,
                    flavor_info = new rpcsec_gss_info
                    {
                        oid = new sec_oid4 { Value = NfsSecurityFlavorCatalog.GetKerberosV5Oid() },
                        qop = new qop4 { Value = 0U },
                        service = (rpc_gss_svc_t)service,
                    },
                });
            }

            flavors.Add(new secinfo4 { flavor = AuthSysFlavor });
            flavors.Add(new secinfo4 { flavor = AuthNoneFlavor });
            return new SECINFO4resok { Value = flavors.ToArray() };
        }
    }
}
