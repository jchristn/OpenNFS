namespace Test.Shared
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V3.Generated;
    using OpenNFS.Rpc.RpcMessages;
    using OpenNFS.Rpc.Xdr;
    using OpenNFS.Server;
    using Test.Shared.Infrastructure;
    using Touchstone.Core;
    using static Test.Shared.ClusterStateSupport;
    using static Test.Shared.NfsV40SuiteSupport;
    using V40 = OpenNFS.Protocol.V40.Generated;
    using V41 = OpenNFS.Protocol.V41.Generated;

    /// <summary>
    /// Suites for what a host decides during a call: try again later, not permitted, the rights of a caller, the numeric owner,
    /// and the NFSv4.0 lease.
    /// </summary>
    public static class HostHooksSuites
    {
        private const string SuiteId = "HostHooksSuites";

        /// <summary>
        /// Creates the host hooks suite catalog.
        /// </summary>
        /// <returns>The suite descriptor.</returns>
        public static TestSuiteDescriptor Create()
        {
            List<TestCaseDescriptor> cases = new List<TestCaseDescriptor>
            {
                Case("V3HostStatus", "NFSv3: every procedure answers JUKEBOX and PERM when a host callback says so, with a well-formed body", V3HostStatusAsync),
                Case("V3JukeboxIsNotReplayed", "NFSv3: a repeated request that got JUKEBOX is executed, one that succeeded is replayed", V3JukeboxIsNotReplayedAsync),
                Case("V40HostStatus", "NFSv4.0: every operation answers DELAY and PERM when a host callback says so", V40HostStatusAsync),
                Case("V41HostStatus", "NFSv4.1 and 4.2: every operation answers DELAY and PERM when a host callback says so", V41HostStatusAsync),
                Case("OrdinaryRefusalStaysAcces", "UnauthorizedAccessException and IOException keep their statuses in every version", OrdinaryRefusalStaysAccesAsync),
                Case("AccessAsksHost", "ACCESS reports what the host grants, in every version, and names the caller's rights", AccessAsksHostAsync),
                Case("V40OpenAsksHost", "NFSv4.0: OPEN of an existing file is refused with ACCESS, and before truncation; a file the OPEN creates is not checked", V40OpenAsksHostAsync),
                Case("V41OpenAsksHost", "NFSv4.1: OPEN of an existing file is refused with ACCESS, and before truncation; a file the OPEN creates is not checked", V41OpenAsksHostAsync),
                Case("V3AttributesCarryOwner", "NFSv3 attributes carry the host's uid and gid, and 0 without one", V3AttributesCarryOwnerAsync),
                Case("SpaceFromHost", "FSSTAT and the NFSv4 space attributes report the host's numbers", SpaceFromHostAsync),
                Case("SpecialFileNamesCaller", "The request for a special file names the caller", SpecialFileNamesCallerAsync),
                Case("MountAsksHost", "MNT of an export asks the host about its root and answers ACCES, PERM and NOENT", MountAsksHostAsync),
                Case("V40LeaseFromOptions", "Nfs40LeaseTimeSeconds is the lease an NFSv4.0 client reads and is held to", V40LeaseFromOptionsAsync),
            };
            cases.AddRange(HostHooksLinuxCases.CreateCases(SuiteId, DockerInteropEnvironmentProbe.Current));
            return new TestSuiteDescriptor(suiteId: SuiteId, displayName: "Host Hooks", cases: cases);
        }

        private static TestCaseDescriptor Case(string id, string name, Func<CancellationToken, Task> body)
        {
            return new TestCaseDescriptor(
                suiteId: SuiteId,
                caseId: id,
                displayName: name,
                tags: new List<string> { TestCategories.Unit, TestCategories.Automated },
                executeAsync: body);
        }

        private static byte[] Xdr(Action<XdrWriter> write)
        {
            XdrWriter writer = new XdrWriter();
            write(writer);
            return writer.ToArray();
        }

        private static byte[] ObjectAnd(NfsFileHandle handle, Action<XdrWriter>? rest = null)
        {
            return Xdr(writer =>
            {
                writer.WriteVariableOpaque(handle.ToArray());
                rest?.Invoke(writer);
            });
        }

        private static void WriteNoAttributes(XdrWriter writer)
        {
            for (int index = 0; index < 6; index++)
            {
                writer.WriteUInt32(0U);
            }
        }

        private static List<HostHooksV3Call> CreateV3Calls(HostHooksFixture fixture)
        {
            NfsFileHandle directory = fixture.Directory;
            NfsFileHandle file = fixture.File;
            return new List<HostHooksV3Call>
            {
                new HostHooksV3Call("GETATTR", 1U, "get_path_info", ObjectAnd(file), static reader => GETATTR3res.ReadFrom(reader)),
                new HostHooksV3Call(
                    "SETATTR",
                    2U,
                    "set_attributes",
                    ObjectAnd(file, static writer =>
                    {
                        writer.WriteUInt32(1U);
                        writer.WriteUInt32(0x1A4U);
                        for (int index = 0; index < 6; index++)
                        {
                            writer.WriteUInt32(0U);
                        }
                    }),
                    static reader => SETATTR3res.ReadFrom(reader)),
                new HostHooksV3Call("LOOKUP", 3U, "lookup_path", ObjectAnd(directory, static writer => writer.WriteString("file.txt")), static reader => LOOKUP3res.ReadFrom(reader)),
                new HostHooksV3Call("ACCESS", 4U, "check_access", ObjectAnd(file, static writer => writer.WriteUInt32(0x3FU)), static reader => ACCESS3res.ReadFrom(reader)),
                new HostHooksV3Call("READLINK", 5U, "read_symbolic_link", ObjectAnd(fixture.Link), static reader => READLINK3res.ReadFrom(reader)),
                new HostHooksV3Call(
                    "READ",
                    6U,
                    "read_file",
                    ObjectAnd(file, static writer =>
                    {
                        writer.WriteUInt64(0UL);
                        writer.WriteUInt32(4U);
                    }),
                    static reader => READ3res.ReadFrom(reader)),
                new HostHooksV3Call("WRITE", 7U, "write_file", WritePayload(file), static reader => WRITE3res.ReadFrom(reader)),
                new HostHooksV3Call(
                    "CREATE",
                    8U,
                    "create_path",
                    ObjectAnd(directory, static writer =>
                    {
                        writer.WriteString("new.txt");
                        writer.WriteUInt32(1U);
                        WriteNoAttributes(writer);
                    }),
                    static reader => CREATE3res.ReadFrom(reader)),
                new HostHooksV3Call(
                    "MKDIR",
                    9U,
                    "create_path",
                    ObjectAnd(directory, static writer =>
                    {
                        writer.WriteString("newdir");
                        WriteNoAttributes(writer);
                    }),
                    static reader => MKDIR3res.ReadFrom(reader)),
                new HostHooksV3Call(
                    "SYMLINK",
                    10U,
                    "create_symbolic_link",
                    ObjectAnd(directory, static writer =>
                    {
                        writer.WriteString("newlink");
                        WriteNoAttributes(writer);
                        writer.WriteString("target");
                    }),
                    static reader => SYMLINK3res.ReadFrom(reader)),
                new HostHooksV3Call("REMOVE", 12U, "delete_path", ObjectAnd(directory, static writer => writer.WriteString("file.txt")), static reader => REMOVE3res.ReadFrom(reader)),
                new HostHooksV3Call("RMDIR", 13U, "delete_path", ObjectAnd(directory, static writer => writer.WriteString("dir")), static reader => RMDIR3res.ReadFrom(reader)),
                new HostHooksV3Call(
                    "RENAME",
                    14U,
                    "rename_path",
                    ObjectAnd(directory, writer =>
                    {
                        writer.WriteString("file.txt");
                        writer.WriteVariableOpaque(directory.ToArray());
                        writer.WriteString("renamed.txt");
                    }),
                    static reader => RENAME3res.ReadFrom(reader)),
                new HostHooksV3Call(
                    "LINK",
                    15U,
                    "create_hard_link",
                    ObjectAnd(file, writer =>
                    {
                        writer.WriteVariableOpaque(directory.ToArray());
                        writer.WriteString("linked.txt");
                    }),
                    static reader => LINK3res.ReadFrom(reader)),
                new HostHooksV3Call(
                    "READDIR",
                    16U,
                    "read_directory",
                    ObjectAnd(directory, static writer =>
                    {
                        writer.WriteUInt64(0UL);
                        writer.WriteFixedOpaque(new byte[8]);
                        writer.WriteUInt32(4096U);
                    }),
                    static reader => READDIR3res.ReadFrom(reader)),
                new HostHooksV3Call(
                    "READDIRPLUS",
                    17U,
                    "read_directory",
                    ObjectAnd(directory, static writer =>
                    {
                        writer.WriteUInt64(0UL);
                        writer.WriteFixedOpaque(new byte[8]);
                        writer.WriteUInt32(4096U);
                        writer.WriteUInt32(8192U);
                    }),
                    static reader => READDIRPLUS3res.ReadFrom(reader)),
                new HostHooksV3Call("FSSTAT", 18U, "get_space", ObjectAnd(directory), static reader => FSSTAT3res.ReadFrom(reader)),
                new HostHooksV3Call("FSINFO", 19U, "get_path_info", ObjectAnd(directory), static reader => FSINFO3res.ReadFrom(reader)),
                new HostHooksV3Call("PATHCONF", 20U, "get_path_info", ObjectAnd(directory), static reader => PATHCONF3res.ReadFrom(reader)),
                new HostHooksV3Call(
                    "COMMIT",
                    21U,
                    "commit_file",
                    ObjectAnd(file, static writer =>
                    {
                        writer.WriteUInt64(0UL);
                        writer.WriteUInt32(0U);
                    }),
                    static reader => COMMIT3res.ReadFrom(reader)),
            };
        }

        private static byte[] WritePayload(NfsFileHandle file)
        {
            return ObjectAnd(file, static writer =>
            {
                writer.WriteUInt64(0UL);
                writer.WriteUInt32(4U);
                writer.WriteUInt32(2U);
                writer.WriteVariableOpaque(new byte[] { 0x64, 0x61, 0x74, 0x61 });
            });
        }

        private static async Task<nfsstat3> V3StatusAsync(HostHooksFixture fixture, HostHooksV3Call call, CancellationToken cancellationToken)
        {
            RpcMessageEnvelope reply = await fixture.CallV3Async(HostHooksFixture.NextXid(), call.Procedure, call.Payload, cancellationToken).ConfigureAwait(false);
            XdrReader reader = new XdrReader(reply.ProcedurePayload);
            call.Decode(reader);
            Expect(reader.RemainingLength == 0, call.Name + ": the reply has " + reader.RemainingLength + " bytes after its result.");
            return (nfsstat3)new XdrReader(reply.ProcedurePayload).ReadInt32();
        }

        private static async Task V3HostStatusAsync(CancellationToken cancellationToken)
        {
            await using HostHooksFixture fixture = await HostHooksFixture.CreateAsync(cancellationToken).ConfigureAwait(false);
            foreach (HostHooksV3Call call in CreateV3Calls(fixture))
            {
                foreach (bool synchronous in new[] { false, true })
                {
                    fixture.FileSystem.FailSynchronously = synchronous;
                    fixture.FileSystem.Fail = name => name == call.HostCall ? new NfsTryAgainLaterException() : null;
                    nfsstat3 later = await V3StatusAsync(fixture, call, cancellationToken).ConfigureAwait(false);
                    Expect(later == nfsstat3.NFS3ERR_JUKEBOX, call.Name + ": expected JUKEBOX, got " + later + ".");

                    fixture.FileSystem.Fail = name => name == call.HostCall ? new NfsNotPermittedException() : null;
                    nfsstat3 refused = await V3StatusAsync(fixture, call, cancellationToken).ConfigureAwait(false);
                    Expect(refused == nfsstat3.NFS3ERR_PERM, call.Name + ": expected PERM, got " + refused + ".");
                }

                fixture.FileSystem.Fail = static _ => new NfsTryAgainLaterException();
                nfsstat3 every = await V3StatusAsync(fixture, call, cancellationToken).ConfigureAwait(false);
                Expect(every == nfsstat3.NFS3ERR_JUKEBOX, call.Name + ": expected JUKEBOX when every callback says so, got " + every + ".");
            }

            // The refusals left nothing behind: the same calls work now.
            fixture.FileSystem.Fail = static _ => null;
            foreach (HostHooksV3Call call in CreateV3Calls(fixture).Where(static call => call.Name is not ("REMOVE" or "RMDIR" or "RENAME")))
            {
                nfsstat3 status = await V3StatusAsync(fixture, call, cancellationToken).ConfigureAwait(false);
                Expect(status == nfsstat3.NFS3_OK, call.Name + ": expected success, got " + status + ".");
            }
        }

        private static async Task V3JukeboxIsNotReplayedAsync(CancellationToken cancellationToken)
        {
            await using HostHooksFixture fixture = await HostHooksFixture.CreateAsync(cancellationToken).ConfigureAwait(false);
            uint xid = HostHooksFixture.NextXid();
            int calls = 0;
            fixture.FileSystem.Fail = name => name == "write_file" && ++calls == 1 ? new NfsTryAgainLaterException() : null;
            nfsstat3[] statuses = new nfsstat3[3];
            for (int index = 0; index < statuses.Length; index++)
            {
                RpcMessageEnvelope reply = await fixture.CallV3Async(xid, 7U, WritePayload(fixture.File), cancellationToken).ConfigureAwait(false);
                statuses[index] = (nfsstat3)new XdrReader(reply.ProcedurePayload).ReadInt32();
            }

            Expect(statuses[0] == nfsstat3.NFS3ERR_JUKEBOX && statuses[1] == nfsstat3.NFS3_OK && statuses[2] == nfsstat3.NFS3_OK, "Unexpected statuses: " + string.Join(", ", statuses) + ".");
            Expect(calls == 2, "The host must see the first call and its repetition, not the replay; saw " + calls + ".");
        }

        private static V40.nfs_argop4 PutV40(NfsFileHandle handle)
        {
            return CreatePutFileHandleArgop(handle);
        }

        private static V40.nfsstat4 LastStatus(V40.COMPOUND4res result)
        {
            Expect(result.status is not null, "A COMPOUND reply without a status.");
            return result.status!.Value;
        }

        private static V40.OPEN4args V40Open(ulong clientId, string owner, uint sequence, uint access, string name, V40.createmode4? create = null, bool truncate = false)
        {
            V40.OPEN4args arguments = CreateOpenExistingArguments(clientId, owner, sequence, access, 0U, name);
            if (create.HasValue)
            {
                arguments.openhow = new V40.openflag4
                {
                    opentype = V40.opentype4.OPEN4_CREATE,
                    how = new V40.createhow4
                    {
                        mode = create.Value,
                        createattrs = truncate
                            ? new V40.fattr4
                            {
                                attrmask = OpenNFS.Protocol.V40.Compound.Nfs40AttributeEncoder.CreateBitmap((int)V40.Nfs40Constants.FATTR4_SIZE),
                                attr_vals = new V40.attrlist4 { Value = new byte[8] },
                            }
                            : CreateEmptyAttributes(),
                    },
                };
            }

            return arguments;
        }

        private static async Task<ulong> ConnectV40Async(HostHooksFixture fixture, string name, CancellationToken cancellationToken)
        {
            V40.COMPOUND4res set = await fixture.CallV40Async(
                cancellationToken,
                new V40.nfs_argop4 { argop = V40.nfs_opnum4.OP_SETCLIENTID, opsetclientid = CreateSetClientIdArguments(name, new byte[8]) }).ConfigureAwait(false);
            V40.SETCLIENTID4resok resok = set.resarray![0].opsetclientid!.resok4!;
            V40.COMPOUND4res confirm = await fixture.CallV40Async(
                cancellationToken,
                new V40.nfs_argop4
                {
                    argop = V40.nfs_opnum4.OP_SETCLIENTID_CONFIRM,
                    opsetclientid_confirm = CreateSetClientIdConfirmArguments(resok.clientid!.Value, resok.setclientid_confirm!.Value!),
                }).ConfigureAwait(false);
            Expect(LastStatus(confirm) == V40.nfsstat4.NFS4_OK, "SETCLIENTID_CONFIRM: " + LastStatus(confirm));
            return resok.clientid.Value;
        }

        private static async Task V40HostStatusAsync(CancellationToken cancellationToken)
        {
            await using HostHooksFixture fixture = await HostHooksFixture.CreateAsync(cancellationToken).ConfigureAwait(false);
            ulong clientId = await ConnectV40Async(fixture, "hooks-status", cancellationToken).ConfigureAwait(false);
            V40.nfs_argop4 directory = PutV40(fixture.Directory);
            V40.nfs_argop4 file = PutV40(fixture.File);
            uint openSequence = 1U;
            List<(string Name, string HostCall, Func<V40.nfs_argop4[]> Operations)> calls = new List<(string, string, Func<V40.nfs_argop4[]>)>
            {
                ("ACCESS", "check_access", () => new[] { file, new V40.nfs_argop4 { argop = V40.nfs_opnum4.OP_ACCESS, opaccess = new V40.ACCESS4args { access = 0x3FU } } }),
                ("LOOKUP", "lookup_path", () => new[] { directory, new V40.nfs_argop4 { argop = V40.nfs_opnum4.OP_LOOKUP, oplookup = CreateLookupArguments("file.txt") } }),
                ("READ", "read_file", () => new[] { file, new V40.nfs_argop4 { argop = V40.nfs_opnum4.OP_READ, opread = new V40.READ4args { stateid = CreateAnonymousStateId(), offset = new V40.offset4 { Value = 0UL }, count = new V40.count4 { Value = 4U } } } }),
                ("WRITE", "write_file", () => new[] { file, new V40.nfs_argop4 { argop = V40.nfs_opnum4.OP_WRITE, opwrite = CreateWriteArguments(CreateAnonymousStateId(), 0UL, V40.stable_how4.FILE_SYNC4, new byte[4]) } }),
                ("COMMIT", "commit_file", () => new[] { file, new V40.nfs_argop4 { argop = V40.nfs_opnum4.OP_COMMIT, opcommit = CreateCommitArguments(0UL, 0U) } }),
                ("READDIR", "read_directory", () => new[] { directory, new V40.nfs_argop4 { argop = V40.nfs_opnum4.OP_READDIR, opreaddir = CreateReadDirectoryArguments(0UL, new byte[8], 8192U) } }),
                ("READLINK", "read_symbolic_link", () => new[] { PutV40(fixture.Link), new V40.nfs_argop4 { argop = V40.nfs_opnum4.OP_READLINK } }),
                ("REMOVE", "delete_path", () => new[] { directory, new V40.nfs_argop4 { argop = V40.nfs_opnum4.OP_REMOVE, opremove = new V40.REMOVE4args { target = CreatePathComponent("file.txt") } } }),
                ("RENAME", "rename_path", () => new[] { directory, new V40.nfs_argop4 { argop = V40.nfs_opnum4.OP_SAVEFH }, new V40.nfs_argop4 { argop = V40.nfs_opnum4.OP_RENAME, oprename = new V40.RENAME4args { oldname = CreatePathComponent("file.txt"), newname = CreatePathComponent("renamed.txt") } } }),
                ("LINK", "create_hard_link", () => new[] { file, new V40.nfs_argop4 { argop = V40.nfs_opnum4.OP_SAVEFH }, directory, new V40.nfs_argop4 { argop = V40.nfs_opnum4.OP_LINK, oplink = new V40.LINK4args { newname = CreatePathComponent("linked.txt") } } }),
                ("CREATE", "create_path", () => new[] { directory, V40Create(V40.nfs_ftype4.NF4DIR) }),
                ("CREATE FIFO", "create_special_file", () => new[] { directory, V40Create(V40.nfs_ftype4.NF4FIFO) }),
                ("SETATTR", "set_attributes", () => new[] { file, new V40.nfs_argop4 { argop = V40.nfs_opnum4.OP_SETATTR, opsetattr = new V40.SETATTR4args { stateid = CreateAnonymousStateId(), obj_attributes = V40Open(0UL, "x", 0U, 1U, "x", V40.createmode4.UNCHECKED4, truncate: true).openhow!.how!.createattrs } } }),
                ("OPEN create", "create_path", () => new[] { directory, new V40.nfs_argop4 { argop = V40.nfs_opnum4.OP_OPEN, opopen = V40Open(clientId, "owner", openSequence++, 3U, "created.txt", V40.createmode4.GUARDED4) } }),
                ("OPEN", "check_access", () => new[] { directory, new V40.nfs_argop4 { argop = V40.nfs_opnum4.OP_OPEN, opopen = V40Open(clientId, "owner", openSequence++, 1U, "file.txt") } }),
                ("PUTFH", "get_path_info", () => new[] { file, new V40.nfs_argop4 { argop = V40.nfs_opnum4.OP_ACCESS, opaccess = new V40.ACCESS4args { access = 1U } } }),
            };
            foreach ((string name, string hostCall, Func<V40.nfs_argop4[]> operations) in calls)
            {
                fixture.FileSystem.Fail = call => call == hostCall ? new NfsTryAgainLaterException() : null;
                V40.nfsstat4 later = LastStatus(await fixture.CallV40Async(cancellationToken, operations()).ConfigureAwait(false));
                Expect(later == V40.nfsstat4.NFS4ERR_DELAY, name + ": expected DELAY, got " + later + ".");
                fixture.FileSystem.Fail = call => call == hostCall ? new NfsNotPermittedException() : null;
                V40.nfsstat4 refused = LastStatus(await fixture.CallV40Async(cancellationToken, operations()).ConfigureAwait(false));
                Expect(refused == V40.nfsstat4.NFS4ERR_PERM, name + ": expected PERM, got " + refused + ".");
            }

            // The open owner's sequence went on through the refusals, so the client's next OPEN is accepted.
            fixture.FileSystem.Fail = static _ => null;
            V40.COMPOUND4res open = await fixture.CallV40Async(
                cancellationToken,
                directory,
                new V40.nfs_argop4 { argop = V40.nfs_opnum4.OP_OPEN, opopen = V40Open(clientId, "owner", openSequence, 1U, "file.txt") }).ConfigureAwait(false);
            Expect(LastStatus(open) == V40.nfsstat4.NFS4_OK, "OPEN after the refusals: " + LastStatus(open) + ".");
        }

        private static V40.nfs_argop4 V40Create(V40.nfs_ftype4 type)
        {
            return new V40.nfs_argop4
            {
                argop = V40.nfs_opnum4.OP_CREATE,
                opcreate = new V40.CREATE4args
                {
                    objtype = new V40.createtype4 { type = type },
                    objname = CreatePathComponent("made"),
                    createattrs = CreateEmptyAttributes(),
                },
            };
        }

        private static async Task V41HostStatusAsync(CancellationToken cancellationToken)
        {
            await using HostHooksFixture fixture = await HostHooksFixture.CreateAsync(cancellationToken).ConfigureAwait(false);
            await using Nfs41WireTestServer server = Nfs41WireTestServer.Start(fixture.Server);
            await using Nfs41WireTestClient client = await Nfs41WireTestClient.ConnectAsync(server.Port, cancellationToken).ConfigureAwait(false);
            await client.EstablishAsync("hooks-status", cancellationToken).ConfigureAwait(false);
            byte[] owner = new byte[] { 1 };
            V41.nfs_argop4 root = Nfs41WireOps.PutRootFh();
            V41.nfs_argop4 lookup = Nfs41WireOps.Lookup("file.txt");
            V41.stateid4 anonymous = Nfs41WireOps.Anonymous();
            List<(string Name, string HostCall, V41.nfs_argop4[] Operations)> calls = new List<(string, string, V41.nfs_argop4[])>
            {
                ("ACCESS", "check_access", new[] { root, lookup, Nfs41WireOps.Access(0x3FU) }),
                ("LOOKUP", "lookup_path", new[] { root, lookup }),
                ("READ", "read_file", new[] { root, lookup, Nfs41WireOps.Read(anonymous, 0UL, 4U) }),
                ("WRITE", "write_file", new[] { root, lookup, Nfs41WireOps.Write(anonymous, 0UL, new byte[4], V41.stable_how4.FILE_SYNC4) }),
                ("COMMIT", "commit_file", new[] { root, lookup, Nfs41WireOps.Commit(0UL, 0U) }),
                ("READDIR", "read_directory", new[] { root, Nfs41WireOps.ReadDirectory(0UL, new byte[8], 8192U) }),
                ("READLINK", "read_symbolic_link", new[] { root, Nfs41WireOps.Lookup("link"), Nfs41WireOps.Simple(V41.nfs_opnum4.OP_READLINK) }),
                ("REMOVE", "delete_path", new[] { root, Nfs41WireOps.Remove("other.txt") }),
                ("RENAME", "rename_path", new[] { root, Nfs41WireOps.Simple(V41.nfs_opnum4.OP_SAVEFH), Nfs41WireOps.Rename("file.txt", "renamed.txt") }),
                ("LINK", "create_hard_link", new[] { root, lookup, Nfs41WireOps.Simple(V41.nfs_opnum4.OP_SAVEFH), root, Nfs41WireOps.Link("linked.txt") }),
                ("CREATE", "create_path", new[] { root, Nfs41WireOps.CreateDirectory("made") }),
                ("SYMLINK", "create_symbolic_link", new[] { root, Nfs41WireOps.CreateSymbolicLink("made", "target") }),
                ("SETATTR", "set_attributes", new[] { root, lookup, Nfs41WireOps.SetAttr(anonymous, Nfs41WireOps.ModeAttribute(0x1A4U)) }),
                ("OPEN create", "create_path", new[] { root, Nfs41WireOps.Open("created.txt", 3U, 0U, owner, create: true, V41.createmode4.GUARDED4, null) }),
                ("OPEN", "check_access", new[] { root, Nfs41WireOps.Open("file.txt", 1U, 0U, owner, create: false, V41.createmode4.UNCHECKED4, null) }),
            };
            foreach ((string name, string hostCall, V41.nfs_argop4[] operations) in calls)
            {
                fixture.FileSystem.Fail = call => call == hostCall ? new NfsTryAgainLaterException() : null;
                Nfs41WireAssert.Final(await client.SendInSessionAsync(cancellationToken, operations).ConfigureAwait(false), V41.nfsstat4.NFS4ERR_DELAY, name + " try again later");
                fixture.FileSystem.Fail = call => call == hostCall ? new NfsNotPermittedException() : null;
                Nfs41WireAssert.Final(await client.SendInSessionAsync(cancellationToken, operations).ConfigureAwait(false), V41.nfsstat4.NFS4ERR_PERM, name + " not permitted");
            }
        }

        private static async Task OrdinaryRefusalStaysAccesAsync(CancellationToken cancellationToken)
        {
            await using HostHooksFixture fixture = await HostHooksFixture.CreateAsync(cancellationToken).ConfigureAwait(false);
            await using Nfs41WireTestServer server = Nfs41WireTestServer.Start(fixture.Server);
            await using Nfs41WireTestClient client = await Nfs41WireTestClient.ConnectAsync(server.Port, cancellationToken).ConfigureAwait(false);
            await client.EstablishAsync("hooks-plain", cancellationToken).ConfigureAwait(false);
            foreach ((Exception failure, int expected) in new (Exception, int)[] { (new UnauthorizedAccessException(), 13), (new IOException("disk"), 5) })
            {
                fixture.FileSystem.Fail = name => name == "read_file" ? failure : null;
                HostHooksV3Call read = CreateV3Calls(fixture).Single(static call => call.Name == "READ");
                nfsstat3 v3 = await V3StatusAsync(fixture, read, cancellationToken).ConfigureAwait(false);
                Expect((int)v3 == expected, "NFSv3 READ: expected " + expected + ", got " + v3 + ".");
                V40.nfsstat4 v40 = LastStatus(await fixture.CallV40Async(
                    cancellationToken,
                    PutV40(fixture.File),
                    new V40.nfs_argop4 { argop = V40.nfs_opnum4.OP_READ, opread = new V40.READ4args { stateid = CreateAnonymousStateId(), offset = new V40.offset4 { Value = 0UL }, count = new V40.count4 { Value = 4U } } }).ConfigureAwait(false));
                Expect((int)v40 == expected, "NFSv4.0 READ: expected " + expected + ", got " + v40 + ".");
                V41.COMPOUND4res v41 = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutRootFh(), Nfs41WireOps.Lookup("file.txt"), Nfs41WireOps.Read(Nfs41WireOps.Anonymous(), 0UL, 4U)).ConfigureAwait(false);
                Nfs41WireAssert.Final(v41, (V41.nfsstat4)expected, "NFSv4.1 READ");
            }
        }

        private static async Task MountAsksHostAsync(CancellationToken cancellationToken)
        {
            await using HostHooksFixture fixture = await HostHooksFixture.CreateAsync(cancellationToken).ConfigureAwait(false);
            HookedLocalFileSystem host = fixture.FileSystem;
            OpenNFS.Protocol.V3.Mount.MountV3Service mount = new OpenNFS.Protocol.V3.Mount.MountV3Service(fixture.Server);
            async Task<mountstat3> MountAsync()
            {
                XdrWriter writer = new XdrWriter();
                new dirpath { Value = "/" }.WriteTo(writer);
                RpcMessageEnvelope reply = await mount.DispatchAsync(
                    RpcMessageFactory.CreateCall(HostHooksFixture.NextXid(), 100005U, 3U, 1U, HardeningDecodeHarness.CreateAuthSys(), procedurePayload: writer.ToArray()),
                    cancellationToken).ConfigureAwait(false);
                return mountres3.ReadFrom(new XdrReader(reply.ProcedurePayload)).fhs_status!.Value;
            }

            Expect(await MountAsync().ConfigureAwait(false) == mountstat3.MNT3_OK, "The mount must succeed when the host grants rights.");
            OpenNFS.Server.Requests.NfsCheckAccessRequest check = host.AccessChecks.Single();
            Expect(NfsCallerContext.Current is null, "No caller outside a call.");
            Expect(check.Reason == NfsAccessCheckReason.Mount && check.SourcePath == fixture.Root && check.Caller?.ProtocolVersion == 3, "The host must be asked about the root, with the caller.");
            host.RightsOf = static _ => NfsAccessRights.Lookup;
            Expect(await MountAsync().ConfigureAwait(false) == mountstat3.MNT3_OK, "One right is enough.");
            host.RightsOf = static _ => NfsAccessRights.None;
            Expect(await MountAsync().ConfigureAwait(false) == mountstat3.MNT3ERR_ACCES, "No right means ACCES.");
            foreach ((Exception failure, mountstat3 expected) in new (Exception, mountstat3)[]
            {
                (new NfsNotPermittedException(), mountstat3.MNT3ERR_PERM),
                (new UnauthorizedAccessException(), mountstat3.MNT3ERR_ACCES),
                (new DirectoryNotFoundException(), mountstat3.MNT3ERR_NOENT),
                (new IOException(), mountstat3.MNT3ERR_SERVERFAULT),
            })
            {
                host.Fail = _ => failure;
                mountstat3 status = await MountAsync().ConfigureAwait(false);
                Expect(status == expected, failure.GetType().Name + " gave " + status + ".");
            }
        }

        private static async Task AccessAsksHostAsync(CancellationToken cancellationToken)
        {
            await using HostHooksFixture fixture = await HostHooksFixture.CreateAsync(cancellationToken).ConfigureAwait(false);
            await using Nfs41WireTestServer server = Nfs41WireTestServer.Start(fixture.Server);
            await using Nfs41WireTestClient client = await Nfs41WireTestClient.ConnectAsync(server.Port, cancellationToken).ConfigureAwait(false);
            await client.EstablishAsync("hooks-access", cancellationToken).ConfigureAwait(false);
            fixture.FileSystem.Granted = NfsAccessRights.Read | NfsAccessRights.Delete;

            RpcMessageEnvelope reply = await fixture.CallV3Async(HostHooksFixture.NextXid(), 4U, ObjectAnd(fixture.File, static writer => writer.WriteUInt32(0x3FU)), cancellationToken).ConfigureAwait(false);
            uint? v3 = ACCESS3res.ReadFrom(new XdrReader(reply.ProcedurePayload)).resok?.access?.Value;
            Expect(v3 == 1U, "NFSv3: a file has no DELETE right, so only READ remains; got " + v3 + ".");

            V40.COMPOUND4res v40 = await fixture.CallV40Async(
                cancellationToken,
                PutV40(fixture.File),
                new V40.nfs_argop4 { argop = V40.nfs_opnum4.OP_ACCESS, opaccess = new V40.ACCESS4args { access = 0x3FU } }).ConfigureAwait(false);
            V40.ACCESS4resok? v40Result = v40.resarray?[1].opaccess?.resok4;
            Expect(v40Result?.access == 1U && (v40Result.supported & 0x0CU) == 0x0CU, "NFSv4.0: got access " + v40Result?.access + ", supported " + v40Result?.supported + ".");

            V41.COMPOUND4res v41 = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutRootFh(), Nfs41WireOps.Access(0x1FU)).ConfigureAwait(false);
            V41.ACCESS4resok? v41Result = v41.resarray?[2].opaccess?.resok4;
            Expect(v41Result?.access == 0x11U && v41Result.supported == 0x1FU, "NFSv4.1: got access " + v41Result?.access + ", supported " + v41Result?.supported + ".");
            Expect(fixture.FileSystem.AccessChecks.Count == 3, "One check per ACCESS, saw " + fixture.FileSystem.AccessChecks.Count + ".");
            Expect(fixture.FileSystem.AccessChecks.All(static check => check.Reason == NfsAccessCheckReason.Access), "The reason must be ACCESS.");
            Expect(fixture.FileSystem.AccessChecks[2].Caller?.ProtocolVersion == 4 && fixture.FileSystem.AccessChecks[2].Caller?.MinorVersion == 1, "The check must name the caller.");
        }

        private static async Task V40OpenAsksHostAsync(CancellationToken cancellationToken)
        {
            await using HostHooksFixture fixture = await HostHooksFixture.CreateAsync(cancellationToken).ConfigureAwait(false);
            ulong clientId = await ConnectV40Async(fixture, "hooks-open", cancellationToken).ConfigureAwait(false);
            fixture.FileSystem.Granted = NfsAccessRights.Read;
            async Task<V40.nfsstat4> OpenAsync(string owner, uint access, string name, V40.createmode4? create = null, bool truncate = false)
            {
                return LastStatus(await fixture.CallV40Async(
                    cancellationToken,
                    PutV40(fixture.Directory),
                    new V40.nfs_argop4 { argop = V40.nfs_opnum4.OP_OPEN, opopen = V40Open(clientId, owner, 1U, access, name, create, truncate) }).ConfigureAwait(false));
            }

            Expect(await OpenAsync("a", 1U, "file.txt").ConfigureAwait(false) == V40.nfsstat4.NFS4_OK, "OPEN for reading must succeed.");
            Expect(await OpenAsync("b", 2U, "file.txt").ConfigureAwait(false) == V40.nfsstat4.NFS4ERR_ACCESS, "OPEN for writing must be refused.");
            Expect(await OpenAsync("c", 3U, "file.txt").ConfigureAwait(false) == V40.nfsstat4.NFS4ERR_ACCESS, "OPEN for both must be refused.");
            Expect(await OpenAsync("d", 2U, "other.txt", V40.createmode4.UNCHECKED4, truncate: true).ConfigureAwait(false) == V40.nfsstat4.NFS4ERR_ACCESS, "OPEN that truncates must be refused.");
            Expect(new FileInfo(Path.Combine(fixture.Root, "other.txt")).Length == 5L, "A refused OPEN must not truncate the file.");
            Expect(fixture.FileSystem.AccessChecks.Select(static check => check.RequestedRights).SequenceEqual(new[] { NfsAccessRights.Read, NfsAccessRights.Modify, NfsAccessRights.Read | NfsAccessRights.Modify, NfsAccessRights.Modify }), "Unexpected rights asked for.");
            Expect(fixture.FileSystem.AccessChecks.All(static check => check.Reason == NfsAccessCheckReason.Open && check.Caller is not null), "The checks must say OPEN and name the caller.");
            fixture.FileSystem.Granted = NfsAccessRights.None;
            Expect(await OpenAsync("e", 3U, "fresh.txt", V40.createmode4.UNCHECKED4).ConfigureAwait(false) == V40.nfsstat4.NFS4_OK, "A file the OPEN creates is not checked.");
        }

        private static async Task V41OpenAsksHostAsync(CancellationToken cancellationToken)
        {
            await using HostHooksFixture fixture = await HostHooksFixture.CreateAsync(cancellationToken).ConfigureAwait(false);
            await using Nfs41WireTestServer server = Nfs41WireTestServer.Start(fixture.Server);
            await using Nfs41WireTestClient client = await Nfs41WireTestClient.ConnectAsync(server.Port, cancellationToken).ConfigureAwait(false);
            await client.EstablishAsync("hooks-open", cancellationToken).ConfigureAwait(false);
            fixture.FileSystem.Granted = NfsAccessRights.Read;
            async Task OpenAsync(V41.nfsstat4 expected, string label, string name, uint access, bool create, V41.createmode4 mode = V41.createmode4.UNCHECKED4, byte[]? verifier = null, bool truncate = false)
            {
                V41.nfs_argop4 open = Nfs41WireOps.Open(name, access, 0U, new byte[] { 7 }, create, mode, verifier);
                if (truncate)
                {
                    open.opopen!.openhow!.how!.createattrs = Nfs41WireOps.SizeAttribute(0UL);
                }

                Nfs41WireAssert.Final(await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutRootFh(), open).ConfigureAwait(false), expected, label);
            }

            await OpenAsync(V41.nfsstat4.NFS4_OK, "OPEN for reading", "file.txt", 1U, create: false).ConfigureAwait(false);
            await OpenAsync(V41.nfsstat4.NFS4ERR_ACCESS, "OPEN for writing", "file.txt", 2U, create: false).ConfigureAwait(false);
            await OpenAsync(V41.nfsstat4.NFS4ERR_ACCESS, "OPEN that truncates", "other.txt", 2U, create: true, truncate: true).ConfigureAwait(false);
            Expect(new FileInfo(Path.Combine(fixture.Root, "other.txt")).Length == 5L, "A refused OPEN must not truncate the file.");
            fixture.FileSystem.Granted = NfsAccessRights.None;
            await OpenAsync(V41.nfsstat4.NFS4_OK, "OPEN that creates", "fresh.txt", 3U, create: true).ConfigureAwait(false);
            byte[] verifier = new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 };
            await OpenAsync(V41.nfsstat4.NFS4_OK, "exclusive create", "exclusive.txt", 3U, create: true, V41.createmode4.EXCLUSIVE4, verifier).ConfigureAwait(false);
            await OpenAsync(V41.nfsstat4.NFS4_OK, "repeated exclusive create", "exclusive.txt", 3U, create: true, V41.createmode4.EXCLUSIVE4, verifier).ConfigureAwait(false);
        }

        private static async Task V3AttributesCarryOwnerAsync(CancellationToken cancellationToken)
        {
            await using HostHooksFixture fixture = await HostHooksFixture.CreateAsync(cancellationToken).ConfigureAwait(false);
            async Task<(uint? Uid, uint? Gid)> ReadAsync()
            {
                RpcMessageEnvelope reply = await fixture.CallV3Async(HostHooksFixture.NextXid(), 1U, ObjectAnd(fixture.File), cancellationToken).ConfigureAwait(false);
                fattr3? attributes = GETATTR3res.ReadFrom(new XdrReader(reply.ProcedurePayload)).resok?.obj_attributes;
                return (attributes?.uid?.Value?.Value, attributes?.gid?.Value?.Value);
            }

            (uint? uid, uint? gid) = await ReadAsync().ConfigureAwait(false);
            Expect(uid == 0U && gid == 0U, "Without an owner uid and gid are 0, got " + uid + "/" + gid + ".");
            fixture.FileSystem.Uid = 1234U;
            fixture.FileSystem.Gid = uint.MaxValue - 1U;
            (uid, gid) = await ReadAsync().ConfigureAwait(false);
            Expect(uid == 1234U && gid == uint.MaxValue - 1U, "Expected the host's owner, got " + uid + "/" + gid + ".");
        }

        private static async Task SpaceFromHostAsync(CancellationToken cancellationToken)
        {
            await using HostHooksFixture fixture = await HostHooksFixture.CreateAsync(cancellationToken).ConfigureAwait(false);
            RpcMessageEnvelope reply = await fixture.CallV3Async(HostHooksFixture.NextXid(), 18U, ObjectAnd(fixture.Directory), cancellationToken).ConfigureAwait(false);
            FSSTAT3resok v3 = FSSTAT3res.ReadFrom(new XdrReader(reply.ProcedurePayload)).resok!;
            ulong[] v3Values = new[] { v3.tbytes!.Value!.Value, v3.fbytes!.Value!.Value, v3.abytes!.Value!.Value, v3.tfiles!.Value!.Value, v3.ffiles!.Value!.Value, v3.afiles!.Value!.Value };
            Expect(v3Values.SequenceEqual(new[] { 100UL << 30, 60UL << 30, 50UL << 30, 1000UL, 600UL, 500UL }) && v3.invarsec!.Value == 7U, "FSSTAT: " + string.Join(" ", v3Values) + ".");

            // files_avail 21, files_free 22, files_total 23, space_avail 42, space_free 43, space_total 44.
            uint[] words = new[] { (1U << 21) | (1U << 22) | (1U << 23), (1U << 10) | (1U << 11) | (1U << 12) };
            ulong[] expected = new[] { 500UL, 600UL, 1000UL, 50UL << 30, 60UL << 30, 100UL << 30 };
            V40.COMPOUND4res v40 = await fixture.CallV40Async(
                cancellationToken,
                PutV40(fixture.Directory),
                new V40.nfs_argop4 { argop = V40.nfs_opnum4.OP_GETATTR, opgetattr = new V40.GETATTR4args { attr_request = new V40.bitmap4 { Value = words } } }).ConfigureAwait(false);
            ExpectSpace(v40.resarray?[1].opgetattr?.resok4?.obj_attributes?.attr_vals?.Value, expected, "NFSv4.0");

            await using Nfs41WireTestServer server = Nfs41WireTestServer.Start(fixture.Server);
            await using Nfs41WireTestClient client = await Nfs41WireTestClient.ConnectAsync(server.Port, cancellationToken).ConfigureAwait(false);
            await client.EstablishAsync("hooks-space", cancellationToken).ConfigureAwait(false);
            V41.COMPOUND4res v41 = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutRootFh(), Nfs41WireOps.GetAttr(words)).ConfigureAwait(false);
            ExpectSpace(v41.resarray?[2].opgetattr?.resok4?.obj_attributes?.attr_vals?.Value, expected, "NFSv4.1");
        }

        private static void ExpectSpace(byte[]? values, ulong[] expected, string label)
        {
            Expect(values?.Length == expected.Length * sizeof(ulong), label + ": expected six values.");
            XdrReader reader = new XdrReader(values!);
            ulong[] actual = expected.Select(_ => reader.ReadUInt64()).ToArray();
            Expect(actual.SequenceEqual(expected), label + ": got " + string.Join(" ", actual) + ".");
        }

        private static async Task SpecialFileNamesCallerAsync(CancellationToken cancellationToken)
        {
            await using HostHooksFixture fixture = await HostHooksFixture.CreateAsync(cancellationToken).ConfigureAwait(false);
            V40.nfsstat4 status = LastStatus(await fixture.CallV40Async(cancellationToken, PutV40(fixture.Directory), V40Create(V40.nfs_ftype4.NF4FIFO)).ConfigureAwait(false));
            // The host is asked on every platform; the local file system behind it has no named pipes on Windows.
            V40.nfsstat4 expected = OperatingSystem.IsWindows() ? V40.nfsstat4.NFS4ERR_BADTYPE : V40.nfsstat4.NFS4_OK;
            Expect(status == expected, "CREATE of a named pipe: " + status + ".");
            Expect(fixture.FileSystem.SpecialFileRequest?.Caller?.ProtocolVersion == 4, "The request must name the caller.");
        }

        private static async Task V40LeaseFromOptionsAsync(CancellationToken cancellationToken)
        {
            Expect(new OpenNfsServerApplicationOptions().Nfs40LeaseTimeSeconds == 300, "The default lease must stay 300 seconds.");
            foreach (int seconds in new[] { 9, 3601 })
            {
                try
                {
                    _ = new OpenNfsServerApplicationOptions { Nfs40LeaseTimeSeconds = seconds };
                    Expect(false, "A lease of " + seconds + " seconds must be refused.");
                }
                catch (ArgumentOutOfRangeException)
                {
                }
            }

            await using HostHooksFixture fixture = await HostHooksFixture.CreateAsync(cancellationToken).ConfigureAwait(false);
            OpenNfsServerApplicationOptions options = new OpenNfsServerApplicationOptions
            {
                ListenerAddress = "127.0.0.1",
                EnableNfsV3 = false,
                EnableNfs40 = true,
                EnableNfs41 = false,
                Nfs40Port = NfsSeamSupport.ReservePort(),
                Nfs40LeaseTimeSeconds = 45,
            };
            await using OpenNfsServerApplication application = new OpenNfsServerApplication(fixture.Server, options);
            await application.StartAsync(cancellationToken).ConfigureAwait(false);
            await using OpenNFS.Client.OpenNfsClient client = NfsSeamSupport.CreateClient(options.Nfs40Port, 0, 0U, 0U);
            await client.ConnectAsync(cancellationToken).ConfigureAwait(false);
            XdrWriter writer = new XdrWriter();
            new V40.GETATTR4args { attr_request = OpenNFS.Protocol.V40.Compound.Nfs40AttributeEncoder.CreateBitmap((int)V40.Nfs40Constants.FATTR4_LEASE_TIME) }.WriteTo(writer);
            V40.COMPOUND4res result = await NfsSeamSupport.ExecuteRawAsync(
                client,
                new[]
                {
                    new OpenNFS.Client.Compound.OpenNfsCompoundOperation((uint)V40.nfs_opnum4.OP_PUTROOTFH, Array.Empty<byte>()),
                    new OpenNFS.Client.Compound.OpenNfsCompoundOperation((uint)V40.nfs_opnum4.OP_GETATTR, writer.ToArray()),
                },
                cancellationToken).ConfigureAwait(false);
            byte[]? values = result.resarray?[1].opgetattr?.resok4?.obj_attributes?.attr_vals?.Value;
            Expect(values is not null && new XdrReader(values).ReadUInt32() == 45U, "The lease_time attribute must be 45 seconds.");
        }
    }
}
