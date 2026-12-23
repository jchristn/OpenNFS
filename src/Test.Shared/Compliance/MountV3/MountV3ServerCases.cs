namespace Test.Shared.Compliance
{
    using System;
    using System.Buffers.Binary;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V3.Generated;
    using OpenNFS.Rpc.Generated;
    using OpenNFS.Rpc.RpcMessages;
    using Touchstone.Core;

    /// <summary>
    /// MOUNT v3 server compliance cases (RFC 1813 5.2) over TCP against an in-process server.
    /// </summary>
    internal static class MountV3ServerCases
    {
        private const ComplianceProtocol Protocol = ComplianceProtocol.MountV3;

        private const uint Mnt = (uint)MOUNT_PROGRAM_Program.Procedure_MOUNT_V3_MOUNTPROC3_MNT;

        private const uint Dump = (uint)MOUNT_PROGRAM_Program.Procedure_MOUNT_V3_MOUNTPROC3_DUMP;

        private const uint Umnt = (uint)MOUNT_PROGRAM_Program.Procedure_MOUNT_V3_MOUNTPROC3_UMNT;

        private const uint UmntAll = (uint)MOUNT_PROGRAM_Program.Procedure_MOUNT_V3_MOUNTPROC3_UMNTALL;

        private const uint Export = (uint)MOUNT_PROGRAM_Program.Procedure_MOUNT_V3_MOUNTPROC3_EXPORT;

        /// <summary>
        /// Creates the cases.
        /// </summary>
        /// <returns>The cases.</returns>
        internal static IReadOnlyList<TestCaseDescriptor> Create()
        {
            return new List<TestCaseDescriptor>
            {
                ComplianceCases.Server(Protocol, "NullReturnsEmptySuccess", "RFC 1813 5.2.0: MOUNT NULL returns an accepted SUCCESS reply with no result, and procedure 6 is PROC_UNAVAIL", new[] { "NULL" }, NullAsync),
                ComplianceCases.Server(Protocol, "MntReturnsHandleAndFlavors", "RFC 1813 5.2.1: MNT returns MNT3_OK, a directory filehandle of at most FHSIZE3 (64) bytes usable with NFSv3, and auth_flavors including AUTH_UNIX", new[] { "MNT" }, MntAsync),
                ComplianceCases.Server(Protocol, "MntMissingExportIsNoEnt", "RFC 1813 5.2.1: MNT of a path that is not exported is MNT3ERR_NOENT", new[] { "MNT" }, MntNoEntAsync, new[] { "MNT:MNT3ERR_NOENT" }),
                ComplianceCases.Server(Protocol, "MntDeniedExportIsAcces", "RFC 1813 5.2.1: MNT of an export the client may not mount is MNT3ERR_ACCES", new[] { "MNT" }, MntAccesAsync, new[] { "MNT:MNT3ERR_ACCES" }),
                ComplianceCases.Server(Protocol, "MntGarbageIsGarbageArgs", "RFC 5531 Section 9 and RFC 1813 5.1: a truncated dirpath, or one longer than MNTPATHLEN (1024), is GARBAGE_ARGS", new[] { "MNT" }, MntGarbageAsync, new[] { "MNT:GARBAGE_ARGS" }),
                ComplianceCases.Server(Protocol, "MntWithAuthNoneIsTooWeak", "RFC 1813 5.2.1: MNT requires AUTH_UNIX or better, so AUTH_NONE is AUTH_ERROR AUTH_TOOWEAK", new[] { "MNT" }, MntAuthNoneAsync, new[] { "MNT:AUTH_TOOWEAK" }),
                ComplianceCases.Server(Protocol, "UmntAndUmntAllWithAuthNoneAreTooWeak", "RFC 1813 5.2.3 and 5.2.4: UMNT and UMNTALL require AUTH_UNIX or better, so AUTH_NONE is AUTH_ERROR AUTH_TOOWEAK and the mount list is unchanged", new[] { "UMNT", "UMNTALL" }, UmntAuthNoneAsync, new[] { "UMNT:AUTH_TOOWEAK", "UMNTALL:AUTH_TOOWEAK" }),
                ComplianceCases.Server(Protocol, "NullDumpAndExportAcceptAuthNone", "RFC 1813 5.1.1, 5.2.2 and 5.2.5: NULL uses AUTH_NONE, and DUMP and EXPORT, which do not require AUTH_UNIX, answer AUTH_NONE callers", new[] { "NULL", "DUMP", "EXPORT" }, AuthNoneReadOnlyProceduresAsync),
                ComplianceCases.Server(Protocol, "AuthNoneMountOnOptInExport", "RFC 1813 5.2.1, 5.2.3 and 5.2.4: an export with AllowAuthNoneMount admits AUTH_NONE MNT, UMNT and UMNTALL; other and missing exports stay AUTH_TOOWEAK", new[] { "MNT", "UMNT", "UMNTALL" }, AuthNoneOptInAsync, new[] { "MNT:AUTH_TOOWEAK", "UMNT:AUTH_TOOWEAK" }),
                ComplianceCases.Server(Protocol, "DumpListsMountedDirectories", "RFC 1813 5.2.2: DUMP lists each mounted directory with the client host name", new[] { "DUMP" }, DumpAsync),
                ComplianceCases.Server(Protocol, "UmntRemovesMountEntry", "RFC 1813 5.2.3: UMNT removes the client's entry for the directory, returns void, and a truncated dirpath is GARBAGE_ARGS", new[] { "UMNT" }, UmntAsync, new[] { "UMNT:GARBAGE_ARGS" }),
                ComplianceCases.Server(Protocol, "UmntAllRemovesEveryEntry", "RFC 1813 5.2.4: UMNTALL removes every mount entry of the client and returns void", new[] { "UMNTALL" }, UmntAllAsync),
                ComplianceCases.Server(Protocol, "ExportListsExportsWithGroups", "RFC 1813 5.2.5: EXPORT lists every visible export with its group list, and leaves out exports the client may not mount", new[] { "EXPORT" }, ExportAsync),
            };
        }

        private static async Task WithMountAsync(Func<V3ComplianceServer, V3ComplianceConnection, CancellationToken, Task> body, CancellationToken cancellationToken, bool withAnonymousExport = false)
        {
            await using V3ComplianceServer server = await V3ComplianceServer.StartAsync(withLocking: false, cancellationToken, withAnonymousExport).ConfigureAwait(false);
            await using V3ComplianceConnection mount = await ConnectAsync(server, cancellationToken).ConfigureAwait(false);
            await body(server, mount, cancellationToken).ConfigureAwait(false);
        }

        /// <summary>
        /// Connects to the MOUNT v3 listener of a server.
        /// </summary>
        /// <param name="server">Server.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>The connection.</returns>
        internal static Task<V3ComplianceConnection> ConnectAsync(V3ComplianceServer server, CancellationToken cancellationToken)
        {
            return V3ComplianceConnection.ConnectAsync(server.MountPort, (uint)MOUNT_PROGRAM_Program.Program, (uint)MOUNT_PROGRAM_Program.Version_MOUNT_V3, cancellationToken);
        }

        private static Task<mountres3> MountAsync(V3ComplianceConnection mount, string path, CancellationToken cancellationToken)
        {
            return mount.CallAsync(Mnt, new dirpath { Value = path }, static (v, w) => v.WriteTo(w), mountres3.ReadFrom, "MNT " + path, cancellationToken);
        }

        private static async Task<List<string>> DumpAsync(V3ComplianceConnection mount, CancellationToken cancellationToken)
        {
            RpcMessageEnvelope reply = await mount.CallAsync(Dump, Array.Empty<byte>(), cancellationToken).ConfigureAwait(false);
            mountlist list = V3ComplianceRpc.Decode(reply, mountlist.ReadFrom, "DUMP");
            List<string> entries = new List<string>();
            for (mountbody? body = list.Value; body is not null; body = body.ml_next?.Value)
            {
                entries.Add(body.ml_hostname!.Value + ":" + body.ml_directory!.Value);
            }

            return entries;
        }

        private static Task NullAsync(CancellationToken cancellationToken)
        {
            return WithMountAsync(
                async (server, mount, ct) =>
                {
                    RpcMessageEnvelope reply = await mount.CallAsync(0, Array.Empty<byte>(), ct).ConfigureAwait(false);
                    V3ComplianceRpc.ExpectAccepted(reply, accept_stat.SUCCESS, "MOUNT NULL");
                    V3Expect.True(reply.ProcedurePayload.Length == 0, "MOUNT NULL returns void.");
                    RpcMessageEnvelope unknown = await mount.CallAsync(6, Array.Empty<byte>(), ct).ConfigureAwait(false);
                    V3ComplianceRpc.ExpectAccepted(unknown, accept_stat.PROC_UNAVAIL, "MOUNT procedure 6");
                },
                cancellationToken);
        }

        private static Task MntAsync(CancellationToken cancellationToken)
        {
            return WithMountAsync(
                async (server, mount, ct) =>
                {
                    mountres3 result = await MountAsync(mount, V3ComplianceServer.ExportPath, ct).ConfigureAwait(false);
                    V3Expect.True(result.fhs_status == mountstat3.MNT3_OK, "MNT: expected MNT3_OK, got " + result.fhs_status + ".");
                    byte[] handle = result.mountinfo!.fhandle!.Value!;
                    V3Expect.True(handle.Length > 0 && handle.Length <= 64, "MNT: fhandle3 is 1 to FHSIZE3 (64) bytes, got " + handle.Length + ".");
                    int[] flavors = result.mountinfo.auth_flavors ?? Array.Empty<int>();
                    V3Expect.True(flavors.Contains((int)auth_flavor.AUTH_SYS), "MNT: auth_flavors must list AUTH_UNIX, which the server accepts, got [" + string.Join(",", flavors) + "].");

                    await using V3ComplianceConnection nfs = await V3ComplianceConnection.ConnectNfsAsync(server, ct).ConfigureAwait(false);
                    GETATTR3res attributes = await V3Nfs.GetAttrAsync(nfs, handle, ct).ConfigureAwait(false);
                    V3Expect.Status(attributes.status, nfsstat3.NFS3_OK, "GETATTR of the MNT handle");
                    V3Expect.True(attributes.resok!.obj_attributes!.type == ftype3.NF3DIR, "The MNT handle names a directory.");

                    mountres3 again = await MountAsync(mount, V3ComplianceServer.ExportPath, ct).ConfigureAwait(false);
                    V3Expect.True(again.mountinfo!.fhandle!.Value!.SequenceEqual(handle), "A second MNT of one export returns the same handle.");
                },
                cancellationToken);
        }

        private static Task MntNoEntAsync(CancellationToken cancellationToken)
        {
            return WithMountAsync(
                async (server, mount, ct) =>
                {
                    mountres3 result = await MountAsync(mount, "/not-exported", ct).ConfigureAwait(false);
                    V3Expect.True(result.fhs_status == mountstat3.MNT3ERR_NOENT && result.mountinfo is null, "MNT of an unexported path: expected MNT3ERR_NOENT with no mountinfo, got " + result.fhs_status + ".");
                },
                cancellationToken);
        }

        private static Task MntAccesAsync(CancellationToken cancellationToken)
        {
            return WithMountAsync(
                async (server, mount, ct) =>
                {
                    mountres3 result = await MountAsync(mount, V3ComplianceServer.DeniedExportPath, ct).ConfigureAwait(false);
                    V3Expect.True(result.fhs_status == mountstat3.MNT3ERR_ACCES, "MNT of a denied export: expected MNT3ERR_ACCES, got " + result.fhs_status + ".");
                },
                cancellationToken);
        }

        private static Task MntGarbageAsync(CancellationToken cancellationToken)
        {
            return WithMountAsync(
                async (server, mount, ct) =>
                {
                    RpcMessageEnvelope truncated = await mount.CallAsync(Mnt, new byte[] { 0, 0, 0, 8, (byte)'/', (byte)'e' }, ct).ConfigureAwait(false);
                    V3ComplianceRpc.ExpectAccepted(truncated, accept_stat.GARBAGE_ARGS, "MNT with a truncated dirpath");

                    byte[] longPath = new byte[4 + 1028];
                    BinaryPrimitives.WriteUInt32BigEndian(longPath, 1025);
                    longPath.AsSpan(4, 1025).Fill((byte)'a');
                    longPath[4] = (byte)'/';
                    RpcMessageEnvelope tooLong = await mount.CallAsync(Mnt, longPath, ct).ConfigureAwait(false);
                    V3ComplianceRpc.ExpectAccepted(tooLong, accept_stat.GARBAGE_ARGS, "MNT with a 1025-byte dirpath");
                },
                cancellationToken);
        }

        private static Task MntAuthNoneAsync(CancellationToken cancellationToken)
        {
            return WithMountAsync(
                async (server, mount, ct) =>
                {
                    mount.AuthSys = false;
                    RpcMessageEnvelope reply = await mount.CallAsync(Mnt, EncodePath(V3ComplianceServer.ExportPath), ct).ConfigureAwait(false);
                    V3ComplianceRpc.ExpectAuthError(reply, auth_stat.AUTH_TOOWEAK, "MNT with AUTH_NONE");
                    RpcMessageEnvelope missing = await mount.CallAsync(Mnt, EncodePath("/not-exported"), ct).ConfigureAwait(false);
                    V3ComplianceRpc.ExpectAuthError(missing, auth_stat.AUTH_TOOWEAK, "MNT with AUTH_NONE of an unexported path");
                    mount.AuthSys = true;
                    V3Expect.True((await DumpAsync(mount, ct).ConfigureAwait(false)).Count == 0, "A refused AUTH_NONE MNT must not add a mount entry.");
                },
                cancellationToken);
        }

        private static Task UmntAuthNoneAsync(CancellationToken cancellationToken)
        {
            return WithMountAsync(
                async (server, mount, ct) =>
                {
                    mountres3 mounted = await MountAsync(mount, V3ComplianceServer.ExportPath, ct).ConfigureAwait(false);
                    V3Expect.True(mounted.fhs_status == mountstat3.MNT3_OK, "MNT with AUTH_SYS: expected MNT3_OK, got " + mounted.fhs_status + ".");
                    List<string> before = await DumpAsync(mount, ct).ConfigureAwait(false);

                    mount.AuthSys = false;
                    RpcMessageEnvelope umnt = await mount.CallAsync(Umnt, EncodePath(V3ComplianceServer.ExportPath), ct).ConfigureAwait(false);
                    V3ComplianceRpc.ExpectAuthError(umnt, auth_stat.AUTH_TOOWEAK, "UMNT with AUTH_NONE");
                    RpcMessageEnvelope umntAll = await mount.CallAsync(UmntAll, Array.Empty<byte>(), ct).ConfigureAwait(false);
                    V3ComplianceRpc.ExpectAuthError(umntAll, auth_stat.AUTH_TOOWEAK, "UMNTALL with AUTH_NONE");

                    mount.AuthSys = true;
                    List<string> after = await DumpAsync(mount, ct).ConfigureAwait(false);
                    V3Expect.True(after.SequenceEqual(before) && before.Count == 1, "Refused AUTH_NONE UMNT and UMNTALL must leave the mount list as it was (" + string.Join(", ", before) + "), got " + string.Join(", ", after) + ".");
                },
                cancellationToken);
        }

        private static Task AuthNoneReadOnlyProceduresAsync(CancellationToken cancellationToken)
        {
            return WithMountAsync(
                async (server, mount, ct) =>
                {
                    _ = await MountAsync(mount, V3ComplianceServer.ExportPath, ct).ConfigureAwait(false);
                    mount.AuthSys = false;
                    RpcMessageEnvelope nullReply = await mount.CallAsync(0, Array.Empty<byte>(), ct).ConfigureAwait(false);
                    V3ComplianceRpc.ExpectAccepted(nullReply, accept_stat.SUCCESS, "MOUNT NULL with AUTH_NONE");
                    List<string> dump = await DumpAsync(mount, ct).ConfigureAwait(false);
                    V3Expect.True(dump.Contains(V3ComplianceRpc.MachineName + ":" + V3ComplianceServer.ExportPath), "DUMP with AUTH_NONE must list the AUTH_SYS mount, got " + string.Join(", ", dump) + ".");
                    RpcMessageEnvelope exportReply = await mount.CallAsync(Export, Array.Empty<byte>(), ct).ConfigureAwait(false);
                    exports list = V3ComplianceRpc.Decode(exportReply, exports.ReadFrom, "EXPORT with AUTH_NONE");
                    V3Expect.True(list.Value?.ex_dir?.Value is not null, "EXPORT with AUTH_NONE must list the exports.");
                },
                cancellationToken);
        }

        private static Task AuthNoneOptInAsync(CancellationToken cancellationToken)
        {
            return WithMountAsync(
                async (server, mount, ct) =>
                {
                    mount.AuthSys = false;
                    mountres3 anonymous = await MountAsync(mount, V3ComplianceServer.AnonymousExportPath, ct).ConfigureAwait(false);
                    V3Expect.True(anonymous.fhs_status == mountstat3.MNT3_OK, "AUTH_NONE MNT of an export with AllowAuthNoneMount: expected MNT3_OK, got " + anonymous.fhs_status + ".");
                    RpcMessageEnvelope other = await mount.CallAsync(Mnt, EncodePath(V3ComplianceServer.ExportPath), ct).ConfigureAwait(false);
                    V3ComplianceRpc.ExpectAuthError(other, auth_stat.AUTH_TOOWEAK, "AUTH_NONE MNT of an export without AllowAuthNoneMount");
                    RpcMessageEnvelope missing = await mount.CallAsync(Mnt, EncodePath("/not-exported"), ct).ConfigureAwait(false);
                    V3ComplianceRpc.ExpectAuthError(missing, auth_stat.AUTH_TOOWEAK, "AUTH_NONE MNT of an unexported path");

                    List<string> dump = await DumpAsync(mount, ct).ConfigureAwait(false);
                    V3Expect.True(dump.SequenceEqual(new[] { "anonymous:" + V3ComplianceServer.AnonymousExportPath }), "DUMP must list the AUTH_NONE mount under the host name anonymous, got " + string.Join(", ", dump) + ".");

                    RpcMessageEnvelope umntOther = await mount.CallAsync(Umnt, EncodePath(V3ComplianceServer.ExportPath), ct).ConfigureAwait(false);
                    V3ComplianceRpc.ExpectAuthError(umntOther, auth_stat.AUTH_TOOWEAK, "AUTH_NONE UMNT of an export without AllowAuthNoneMount");
                    RpcMessageEnvelope umnt = await mount.CallAsync(Umnt, EncodePath(V3ComplianceServer.AnonymousExportPath), ct).ConfigureAwait(false);
                    V3ComplianceRpc.ExpectAccepted(umnt, accept_stat.SUCCESS, "AUTH_NONE UMNT of an export with AllowAuthNoneMount");
                    V3Expect.True((await DumpAsync(mount, ct).ConfigureAwait(false)).Count == 0, "AUTH_NONE UMNT must remove the anonymous mount entry.");

                    _ = await MountAsync(mount, V3ComplianceServer.AnonymousExportPath, ct).ConfigureAwait(false);
                    RpcMessageEnvelope umntAll = await mount.CallAsync(UmntAll, Array.Empty<byte>(), ct).ConfigureAwait(false);
                    V3ComplianceRpc.ExpectAccepted(umntAll, accept_stat.SUCCESS, "AUTH_NONE UMNTALL on a server with an AllowAuthNoneMount export");
                    V3Expect.True((await DumpAsync(mount, ct).ConfigureAwait(false)).Count == 0, "AUTH_NONE UMNTALL must remove the anonymous mount entries.");

                    mount.AuthSys = true;
                    mountres3 withAuthSys = await MountAsync(mount, V3ComplianceServer.AnonymousExportPath, ct).ConfigureAwait(false);
                    V3Expect.True(withAuthSys.fhs_status == mountstat3.MNT3_OK, "AUTH_SYS MNT of an AllowAuthNoneMount export: expected MNT3_OK, got " + withAuthSys.fhs_status + ".");
                },
                cancellationToken,
                withAnonymousExport: true);
        }

        private static byte[] EncodePath(string path)
        {
            return V3ComplianceRpc.Encode(new dirpath { Value = path }, static (v, w) => v.WriteTo(w));
        }

        private static Task DumpAsync(CancellationToken cancellationToken)
        {
            return WithMountAsync(
                async (server, mount, ct) =>
                {
                    List<string> before = await DumpAsync(mount, ct).ConfigureAwait(false);
                    V3Expect.True(before.Count == 0, "DUMP before any MNT must be empty, got " + string.Join(", ", before) + ".");
                    _ = await MountAsync(mount, V3ComplianceServer.ExportPath, ct).ConfigureAwait(false);
                    _ = await MountAsync(mount, V3ComplianceServer.OtherExportPath, ct).ConfigureAwait(false);
                    List<string> after = await DumpAsync(mount, ct).ConfigureAwait(false);
                    string host = V3ComplianceRpc.MachineName;
                    V3Expect.True(after.Contains(host + ":" + V3ComplianceServer.ExportPath) && after.Contains(host + ":" + V3ComplianceServer.OtherExportPath), "DUMP must list both mounts with the client host name, got " + string.Join(", ", after) + ".");
                },
                cancellationToken);
        }

        private static Task UmntAsync(CancellationToken cancellationToken)
        {
            return WithMountAsync(
                async (server, mount, ct) =>
                {
                    _ = await MountAsync(mount, V3ComplianceServer.ExportPath, ct).ConfigureAwait(false);
                    _ = await MountAsync(mount, V3ComplianceServer.OtherExportPath, ct).ConfigureAwait(false);
                    RpcMessageEnvelope reply = await mount.CallAsync(Umnt, V3ComplianceRpc.Encode(new dirpath { Value = V3ComplianceServer.ExportPath }, static (v, w) => v.WriteTo(w)), ct).ConfigureAwait(false);
                    V3ComplianceRpc.ExpectAccepted(reply, accept_stat.SUCCESS, "UMNT");
                    V3Expect.True(reply.ProcedurePayload.Length == 0, "UMNT returns void.");
                    List<string> after = await DumpAsync(mount, ct).ConfigureAwait(false);
                    V3Expect.True(!after.Any(entry => entry.EndsWith(":" + V3ComplianceServer.ExportPath, StringComparison.Ordinal)) && after.Any(entry => entry.EndsWith(":" + V3ComplianceServer.OtherExportPath, StringComparison.Ordinal)), "UMNT removes only the named entry, got " + string.Join(", ", after) + ".");

                    RpcMessageEnvelope never = await mount.CallAsync(Umnt, V3ComplianceRpc.Encode(new dirpath { Value = "/never-mounted" }, static (v, w) => v.WriteTo(w)), ct).ConfigureAwait(false);
                    V3ComplianceRpc.ExpectAccepted(never, accept_stat.SUCCESS, "UMNT of a path that was never mounted");

                    RpcMessageEnvelope garbage = await mount.CallAsync(Umnt, new byte[] { 0, 0, 0, 9 }, ct).ConfigureAwait(false);
                    V3ComplianceRpc.ExpectAccepted(garbage, accept_stat.GARBAGE_ARGS, "UMNT with a truncated dirpath");
                },
                cancellationToken);
        }

        private static Task UmntAllAsync(CancellationToken cancellationToken)
        {
            return WithMountAsync(
                async (server, mount, ct) =>
                {
                    _ = await MountAsync(mount, V3ComplianceServer.ExportPath, ct).ConfigureAwait(false);
                    _ = await MountAsync(mount, V3ComplianceServer.OtherExportPath, ct).ConfigureAwait(false);
                    RpcMessageEnvelope reply = await mount.CallAsync(UmntAll, Array.Empty<byte>(), ct).ConfigureAwait(false);
                    V3ComplianceRpc.ExpectAccepted(reply, accept_stat.SUCCESS, "UMNTALL");
                    V3Expect.True(reply.ProcedurePayload.Length == 0, "UMNTALL returns void.");
                    List<string> after = await DumpAsync(mount, ct).ConfigureAwait(false);
                    V3Expect.True(after.Count == 0, "DUMP after UMNTALL must be empty, got " + string.Join(", ", after) + ".");
                },
                cancellationToken);
        }

        private static Task ExportAsync(CancellationToken cancellationToken)
        {
            return WithMountAsync(
                async (server, mount, ct) =>
                {
                    RpcMessageEnvelope reply = await mount.CallAsync(Export, Array.Empty<byte>(), ct).ConfigureAwait(false);
                    exports list = V3ComplianceRpc.Decode(reply, exports.ReadFrom, "EXPORT");
                    List<string> paths = new List<string>();
                    for (exportnode? node = list.Value; node is not null; node = node.ex_next?.Value)
                    {
                        paths.Add(node.ex_dir!.Value!);
                        V3Expect.True(node.ex_groups is not null, "EXPORT: every exportnode carries a groups list (possibly empty).");
                    }

                    V3Expect.True(paths.Contains(V3ComplianceServer.ExportPath) && paths.Contains(V3ComplianceServer.OtherExportPath) && paths.Contains(V3ComplianceServer.ReadOnlyExportPath), "EXPORT must list /export, /other and /ro, got " + string.Join(", ", paths) + ".");
                    V3Expect.True(!paths.Contains(V3ComplianceServer.DeniedExportPath), "EXPORT must leave out the denied export.");
                    V3Expect.True(paths.Count == paths.Distinct(StringComparer.Ordinal).Count(), "EXPORT lists each export once.");
                },
                cancellationToken);
        }
    }
}
