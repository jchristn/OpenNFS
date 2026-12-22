namespace Test.Shared
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V41.Generated;
    using OpenNFS.Rpc.Xdr;
    using Test.Shared.Infrastructure;
    using V42 = OpenNFS.Protocol.V42.Generated;

    /// <summary>
    /// The NFSv4.2 listener is NFSv4.1 plus the NFSv4.2 operations (RFC 7862 Sections 1.2, 13 and 15): every operation REQUIRED
    /// in NFSv4.1 works in a minor version 2 COMPOUND on the dedicated NFSv4.2 port and on the single NFS port, the NFSv4.2
    /// operations validate stateids like READ and WRITE, the session limits of RFC 8881 Section 2.10.6.4 apply, minor versions
    /// 1 and 2 share client IDs and state (RFC 8881 Section 2.4), and supported_attrs is truthful per minor version.
    /// </summary>
    internal static class HardeningV42ListenerCases
    {
        private const uint AccessBoth = 3U;
        private const uint DenyNone = 0U;
        private const int SupportedAttributesId = 0;
        private const int SizeAttributeId = 4;
        private const int CloneBlockSizeId = 77;
        private const int SpaceFreedId = 78;
        private const int ChangeAttributeTypeId = 79;
        private const uint UndeclaredOperation = 72U;
        private static readonly byte[] _Payload = Encoding.ASCII.GetBytes("hello nfsv4.2 over the v4.1 executor");

        internal static Task RequiredOperationsOnDedicatedPortAsync(CancellationToken cancellationToken)
        {
            return RequiredOperationsAsync(HardeningV42Target.DedicatedPorts, cancellationToken);
        }

        internal static Task RequiredOperationsOnSinglePortAsync(CancellationToken cancellationToken)
        {
            return RequiredOperationsAsync(HardeningV42Target.SinglePort, cancellationToken);
        }

        internal static Task Nfs42OperationsOnDedicatedPortAsync(CancellationToken cancellationToken)
        {
            return Nfs42OperationsAsync(HardeningV42Target.DedicatedPorts, cancellationToken);
        }

        internal static Task Nfs42OperationsOnSinglePortAsync(CancellationToken cancellationToken)
        {
            return Nfs42OperationsAsync(HardeningV42Target.SinglePort, cancellationToken);
        }

        internal static Task SharedClientIdOnDedicatedPortsAsync(CancellationToken cancellationToken)
        {
            return SharedClientIdAsync(HardeningV42Target.DedicatedPorts, cancellationToken);
        }

        internal static Task SharedClientIdOnSinglePortAsync(CancellationToken cancellationToken)
        {
            return SharedClientIdAsync(HardeningV42Target.SinglePort, cancellationToken);
        }

        internal static Task SessionLimitsOnDedicatedPortAsync(CancellationToken cancellationToken)
        {
            return SessionLimitsAsync(HardeningV42Target.DedicatedPorts, cancellationToken);
        }

        internal static Task SessionLimitsOnSinglePortAsync(CancellationToken cancellationToken)
        {
            return SessionLimitsAsync(HardeningV42Target.SinglePort, cancellationToken);
        }

        /// <summary>
        /// RFC 8881 Section 16.2.3: each listener answers a minor version it does not serve with NFS4ERR_MINOR_VERS_MISMATCH and
        /// no results; the dedicated NFSv4.2 port serves only minor version 2 and the NFSv4.1 port only minor version 1.
        /// </summary>
        internal static async Task MinorVersionMismatchPerListenerAsync(CancellationToken cancellationToken)
        {
            await using HardeningV42Server server = await HardeningV42Server.StartAsync(HardeningV42Target.DedicatedPorts, true, false, cancellationToken).ConfigureAwait(false);
            await ExpectMismatchAsync(server.Nfs42Port, 1U, "minor version 1 on the NFSv4.2 port", cancellationToken).ConfigureAwait(false);
            await ExpectMismatchAsync(server.Nfs42Port, 3U, "minor version 3 on the NFSv4.2 port", cancellationToken).ConfigureAwait(false);
            await ExpectMismatchAsync(server.Nfs41Port, 2U, "minor version 2 on the NFSv4.1 port", cancellationToken).ConfigureAwait(false);

            await using HardeningV42Server single = await HardeningV42Server.StartAsync(HardeningV42Target.SinglePort, false, false, cancellationToken).ConfigureAwait(false);
            await ExpectMismatchAsync(single.Nfs42Port, 1U, "minor version 1 on a single port that serves only NFSv4.2", cancellationToken).ConfigureAwait(false);
        }

        /// <summary>
        /// RFC 7862 Section 12.2 and RFC 8881 Section 5.8.1.1: supported_attrs of minor version 2 adds space_freed and
        /// change_attr_type, and clone_blksize only when the host implements CLONE; minor version 1 reports none of them, and
        /// GETATTR omits what the minor version does not support. The values match the server's behaviour.
        /// </summary>
        internal static async Task SupportedAttributesPerMinorVersionAsync(CancellationToken cancellationToken)
        {
            await using HardeningV42Server server = await HardeningV42Server.StartAsync(HardeningV42Target.DedicatedPorts, true, true, cancellationToken).ConfigureAwait(false);
            File.WriteAllBytes(server.HostPath("attrs.txt"), _Payload);
            uint[] newAttributes = Bitmap(CloneBlockSizeId, SpaceFreedId, ChangeAttributeTypeId);

            await using (Nfs41WireTestClient v42 = await ConnectAsync(server.Nfs42Port, 2U, "attrs-42", cancellationToken).ConfigureAwait(false))
            {
                HashSet<int> supported = await ReadSupportedAsync(v42, cancellationToken).ConfigureAwait(false);
                Nfs41WireAssert.True(supported.Contains(SpaceFreedId) && supported.Contains(ChangeAttributeTypeId) && supported.Contains(CloneBlockSizeId), "Minor version 2 supported_attrs must hold space_freed, change_attr_type and clone_blksize, got " + Describe(supported) + ".");

                COMPOUND4res values = await v42.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutRootFh(), Nfs41WireOps.Lookup("attrs.txt"), Nfs41WireOps.GetAttr(newAttributes)).ConfigureAwait(false);
                Nfs41WireAssert.Final(values, nfsstat4.NFS4_OK, "GETATTR of the NFSv4.2 attributes");
                fattr4 attributes = values.resarray![3].opgetattr!.resok4!.obj_attributes!;
                Nfs41WireAssert.True(SameBits(attributes.attrmask!.Value!, newAttributes), "GETATTR must return all three NFSv4.2 attributes.");
                XdrReader reader = new XdrReader(attributes.attr_vals!.Value!);
                uint cloneBlockSize = reader.ReadUInt32();
                ulong spaceFreed = reader.ReadUInt64();
                uint changeType = reader.ReadUInt32();
                reader.EnsureFullyConsumed();
                Nfs41WireAssert.True(cloneBlockSize == 1U, "clone_blksize must be 1 (any byte range clones), got " + cloneBlockSize + ".");
                Nfs41WireAssert.True(spaceFreed == (ulong)_Payload.Length, "space_freed must be the file's space_used " + _Payload.Length + ", got " + spaceFreed + ".");
                Nfs41WireAssert.True(changeType == 4U, "change_attr_type must be NFS4_CHANGE_TYPE_IS_UNDEFINED (4), got " + changeType + ".");

                // RFC 8881 18.20.3: VERIFY of a supported attribute compares it; SETATTR of a read-only attribute is NFS4ERR_INVAL.
                XdrWriter verifyValues = new XdrWriter();
                verifyValues.WriteUInt32(4U);
                COMPOUND4res verified = await v42.SendInSessionAsync(
                    cancellationToken,
                    Nfs41WireOps.PutRootFh(),
                    Nfs41WireOps.Lookup("attrs.txt"),
                    new nfs_argop4 { argop = nfs_opnum4.OP_VERIFY, opverify = new VERIFY4args { obj_attributes = new fattr4 { attrmask = new bitmap4 { Value = Bitmap(ChangeAttributeTypeId) }, attr_vals = new attrlist4 { Value = verifyValues.ToArray() } } } }).ConfigureAwait(false);
                Nfs41WireAssert.Final(verified, nfsstat4.NFS4_OK, "VERIFY change_attr_type 4 on minor version 2");
                COMPOUND4res set = await v42.SendInSessionAsync(
                    cancellationToken,
                    Nfs41WireOps.PutRootFh(),
                    Nfs41WireOps.Lookup("attrs.txt"),
                    Nfs41WireOps.SetAttr(Nfs41WireOps.Anonymous(), new fattr4 { attrmask = new bitmap4 { Value = Bitmap(ChangeAttributeTypeId) }, attr_vals = new attrlist4 { Value = verifyValues.ToArray() } })).ConfigureAwait(false);
                Nfs41WireAssert.Final(set, nfsstat4.NFS4ERR_INVAL, "SETATTR of the read-only change_attr_type on minor version 2");
            }

            await using (Nfs41WireTestClient v41 = await ConnectAsync(server.Nfs41Port, 1U, "attrs-41", cancellationToken).ConfigureAwait(false))
            {
                HashSet<int> supported = await ReadSupportedAsync(v41, cancellationToken).ConfigureAwait(false);
                Nfs41WireAssert.True(!supported.Contains(CloneBlockSizeId) && !supported.Contains(SpaceFreedId) && !supported.Contains(ChangeAttributeTypeId), "Minor version 1 supported_attrs must not hold NFSv4.2 attributes, got " + Describe(supported) + ".");
                COMPOUND4res values = await v41.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutRootFh(), Nfs41WireOps.Lookup("attrs.txt"), Nfs41WireOps.GetAttr(newAttributes)).ConfigureAwait(false);
                Nfs41WireAssert.Final(values, nfsstat4.NFS4_OK, "GETATTR of NFSv4.2 attributes on minor version 1");
                fattr4 attributes = values.resarray![3].opgetattr!.resok4!.obj_attributes!;
                Nfs41WireAssert.True(Nfs41AttributeIds(attributes.attrmask!.Value!).Count == 0 && attributes.attr_vals!.Value!.Length == 0, "Minor version 1 GETATTR must omit the NFSv4.2 attributes.");
            }

            await using HardeningV42Server plain = await HardeningV42Server.StartAsync(HardeningV42Target.SinglePort, false, false, cancellationToken).ConfigureAwait(false);
            await using (Nfs41WireTestClient v42 = await ConnectAsync(plain.Nfs42Port, 2U, "attrs-plain", cancellationToken).ConfigureAwait(false))
            {
                HashSet<int> supported = await ReadSupportedAsync(v42, cancellationToken).ConfigureAwait(false);
                Nfs41WireAssert.True(!supported.Contains(CloneBlockSizeId) && supported.Contains(ChangeAttributeTypeId), "Without a CLONE host clone_blksize must not be supported, got " + Describe(supported) + ".");
            }
        }

        /// <summary>
        /// RFC 8881 Section 15.1.3.4 and RFC 7862 Section 15: an operation number outside minor version 2 is OP_ILLEGAL with
        /// NFS4ERR_OP_ILLEGAL; operations an NFSv4.1 server MUST NOT implement and OPTIONAL operations this server does not
        /// implement are NFS4ERR_NOTSUPP.
        /// </summary>
        internal static async Task OperationsOutsideTheMinorVersionAsync(CancellationToken cancellationToken)
        {
            await using HardeningV42Server server = await HardeningV42Server.StartAsync(HardeningV42Target.DedicatedPorts, false, true, cancellationToken).ConfigureAwait(false);
            await using Nfs41WireTestClient client = await ConnectAsync(server.Nfs42Port, 2U, "outside", cancellationToken).ConfigureAwait(false);

            XdrWriter undeclared = new XdrWriter();
            undeclared.WriteUInt32(UndeclaredOperation);
            V42.COMPOUND4res illegal = await new HardeningV42Compound().Add(client.NextSequence(0, false)).Add(Nfs41WireOps.PutRootFh()).AddRaw(undeclared.ToArray()).SendAsync(client, cancellationToken).ConfigureAwait(false);
            HardeningV42Compound.ExpectFinal(illegal, V42.nfsstat4.NFS4ERR_OP_ILLEGAL, "operation 72 (outside minor version 2)");
            Nfs41WireAssert.True(illegal.resarray![2].resop == V42.nfs_opnum4.OP_ILLEGAL, "operation 72 must be answered as OP_ILLEGAL, got " + illegal.resarray[2].resop + ".");

            COMPOUND4res mustNot = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutRootFh(), new nfs_argop4 { argop = nfs_opnum4.OP_RENEW, oprenew = new RENEW4args { clientid = new clientid4 { Value = client.ClientId } } }).ConfigureAwait(false);
            Nfs41WireAssert.Final(mustNot, nfsstat4.NFS4ERR_NOTSUPP, "RENEW (MUST NOT implement in minor versions 1 and 2)");

            V42.COMPOUND4res layout = await new HardeningV42Compound()
                .Add(client.NextSequence(0, false))
                .Add(Nfs41WireOps.PutRootFh())
                .Add(new V42.nfs_argop4 { argop = V42.nfs_opnum4.OP_LAYOUTSTATS, oplayoutstats = new V42.LAYOUTSTATS4args { lsa_offset = new V42.offset4(), lsa_length = new V42.length4(), lsa_stateid = Anonymous42(), lsa_read = new V42.io_info4 { ii_count = 0UL, ii_bytes = 0UL }, lsa_write = new V42.io_info4 { ii_count = 0UL, ii_bytes = 0UL }, lsa_deviceid = new V42.deviceid4 { Value = new byte[16] }, lsa_layoutupdate = new V42.layoutupdate4 { lou_type = V42.layouttype4.LAYOUT4_NFSV4_1_FILES, lou_body = Array.Empty<byte>() } } })
                .SendAsync(client, cancellationToken).ConfigureAwait(false);
            HardeningV42Compound.ExpectFinal(layout, V42.nfsstat4.NFS4ERR_NOTSUPP, "LAYOUTSTATS (pNFS, not offered)");
        }

        /// <summary>
        /// The public OpenNfsTcpNfs42ServerHost (signature unchanged) serves the NFSv4.1 REQUIRED operations in minor version 2.
        /// </summary>
        internal static async Task PublicHostServesRequiredOperationsAsync(CancellationToken cancellationToken)
        {
            string root = Path.Combine(Path.GetTempPath(), "OpenNFS.HardeningV42", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try
            {
                OpenNFS.Server.OpenNfsServer server = new OpenNFS.Server.OpenNfsServerBuilder().UseLocalFileSystem().AddExport("/", root).Build();
                await using OpenNFS.Server.Internal.V42.OpenNfsTcpNfs42ServerHost host = OpenNFS.Server.Internal.V42.OpenNfsTcpNfs42ServerHost.Start(
                    server,
                    NfsV41SuiteSupport.CreateProcessorWithScope("hardening-v42-public"),
                    "127.0.0.1",
                    0);
                await using Nfs41WireTestClient client = await ConnectAsync(host.NfsPort, 2U, "public-host", cancellationToken).ConfigureAwait(false);
                HardeningV42OpenFile file = await OpenAsync(client, "public.txt", true, cancellationToken).ConfigureAwait(false);
                await WriteReadCloseAsync(client, file, cancellationToken).ConfigureAwait(false);
                Nfs41WireAssert.True(File.ReadAllBytes(Path.Combine(root, "public.txt")).AsSpan().SequenceEqual(_Payload), "The written bytes must be on disk.");
            }
            finally
            {
                Directory.Delete(root, recursive: true);
            }
        }

        private static async Task RequiredOperationsAsync(HardeningV42Target target, CancellationToken cancellationToken)
        {
            await using HardeningV42Server server = await HardeningV42Server.StartAsync(target, true, true, cancellationToken).ConfigureAwait(false);
            await using Nfs41WireTestClient client = await ConnectAsync(server.Nfs42Port, 2U, "required-" + target, cancellationToken).ConfigureAwait(false);

            // The Linux mount sequence after RECLAIM_COMPLETE: SECINFO_NO_NAME, then the root's handle and attributes.
            COMPOUND4res security = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutRootFh(), Nfs41WireOps.SecInfoNoName(secinfo_style4.SECINFO_STYLE4_CURRENT_FH)).ConfigureAwait(false);
            Nfs41WireAssert.Final(security, nfsstat4.NFS4_OK, "SECINFO_NO_NAME");
            COMPOUND4res root = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutRootFh(), Nfs41WireOps.GetFh(), Nfs41WireOps.GetAttr(Bitmap(SupportedAttributesId)), Nfs41WireOps.Access(0x3FU)).ConfigureAwait(false);
            Nfs41WireAssert.Final(root, nfsstat4.NFS4_OK, "PUTROOTFH GETFH GETATTR ACCESS");

            HardeningV42OpenFile file = await OpenAsync(client, "data.txt", true, cancellationToken).ConfigureAwait(false);
            COMPOUND4res written = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(file.Handle), Nfs41WireOps.Write(file.StateId, 0UL, _Payload, stable_how4.UNSTABLE4), Nfs41WireOps.Commit(0UL, 0U), Nfs41WireOps.GetAttr(Bitmap(SizeAttributeId))).ConfigureAwait(false);
            Nfs41WireAssert.Final(written, nfsstat4.NFS4_OK, "WRITE COMMIT GETATTR");
            XdrReader size = new XdrReader(written.resarray![4].opgetattr!.resok4!.obj_attributes!.attr_vals!.Value!);
            Nfs41WireAssert.True(size.ReadUInt64() == (ulong)_Payload.Length, "GETATTR size after WRITE must be the written length.");

            COMPOUND4res read = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(file.Handle), Nfs41WireOps.Read(file.StateId, 0UL, 4096U)).ConfigureAwait(false);
            Nfs41WireAssert.Final(read, nfsstat4.NFS4_OK, "READ");
            Nfs41WireAssert.True(read.resarray![2].opread!.resok4!.data!.AsSpan().SequenceEqual(_Payload) && read.resarray[2].opread!.resok4!.eof, "READ must return the written bytes with eof.");

            // RFC 8881 Sections 18.10, 18.11, 18.12: byte-range locking.
            byte[] lockOwner = Encoding.ASCII.GetBytes("lock-owner-a");
            COMPOUND4res locked = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(file.Handle), Nfs41WireOps.LockNewOwner(nfs_lock_type4.WRITE_LT, 0UL, 8UL, file.StateId, lockOwner)).ConfigureAwait(false);
            Nfs41WireAssert.Final(locked, nfsstat4.NFS4_OK, "LOCK");
            stateid4 lockStateId = locked.resarray![2].oplock!.resok4!.lock_stateid!;
            COMPOUND4res tested = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(file.Handle), Nfs41WireOps.LockTest(nfs_lock_type4.WRITE_LT, 4UL, 2UL, client.ClientId, Encoding.ASCII.GetBytes("lock-owner-b"))).ConfigureAwait(false);
            Nfs41WireAssert.Final(tested, nfsstat4.NFS4ERR_DENIED, "LOCKT by another owner over the lock");
            COMPOUND4res unlocked = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(file.Handle), Nfs41WireOps.Unlock(nfs_lock_type4.WRITE_LT, 0UL, 8UL, lockStateId)).ConfigureAwait(false);
            Nfs41WireAssert.Final(unlocked, nfsstat4.NFS4_OK, "LOCKU");
            lockStateId = unlocked.resarray![2].oplocku!.lock_stateid!;

            // RFC 8881 Sections 18.48 and 18.38: TEST_STATEID and FREE_STATEID of the lock stateid, which holds no locks now.
            COMPOUND4res freed = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.TestStateIds(lockStateId), Nfs41WireOps.FreeStateId(lockStateId)).ConfigureAwait(false);
            Nfs41WireAssert.Compound(freed, nfsstat4.NFS4_OK, "TEST_STATEID FREE_STATEID");

            // Namespace operations: CREATE, LOOKUPP, SAVEFH/RESTOREFH, RENAME, LINK, READDIR, REMOVE, SETATTR, VERIFY.
            COMPOUND4res created = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutRootFh(), Nfs41WireOps.CreateDirectory("sub"), Nfs41WireOps.Simple(nfs_opnum4.OP_LOOKUPP), Nfs41WireOps.GetFh()).ConfigureAwait(false);
            Nfs41WireAssert.Final(created, nfsstat4.NFS4_OK, "CREATE LOOKUPP GETFH");
            COMPOUND4res renamed = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutRootFh(), Nfs41WireOps.Simple(nfs_opnum4.OP_SAVEFH), Nfs41WireOps.Rename("sub", "sub2"), Nfs41WireOps.Simple(nfs_opnum4.OP_RESTOREFH), Nfs41WireOps.Lookup("data.txt"), Nfs41WireOps.Simple(nfs_opnum4.OP_SAVEFH), Nfs41WireOps.PutRootFh(), Nfs41WireOps.Link("data-link.txt")).ConfigureAwait(false);
            Nfs41WireAssert.Final(renamed, nfsstat4.NFS4_OK, "SAVEFH RENAME RESTOREFH LOOKUP SAVEFH PUTROOTFH LINK");
            COMPOUND4res listed = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutRootFh(), Nfs41WireOps.ReadDirectory(0UL, new byte[8], 8192U, Bitmap(SizeAttributeId))).ConfigureAwait(false);
            Nfs41WireAssert.Final(listed, nfsstat4.NFS4_OK, "READDIR");
            List<string> names = EntryNames(listed.resarray![2].opreaddir!.resok4!.reply!.entries);
            Nfs41WireAssert.True(names.Contains("data.txt") && names.Contains("sub2") && names.Contains("data-link.txt"), "READDIR must list data.txt, sub2 and data-link.txt, got " + string.Join(",", names) + ".");
            COMPOUND4res truncated = await client.SendInSessionAsync(
                cancellationToken,
                Nfs41WireOps.PutFh(file.Handle),
                Nfs41WireOps.SetAttr(file.StateId, Nfs41WireOps.SizeAttribute(5UL)),
                new nfs_argop4 { argop = nfs_opnum4.OP_VERIFY, opverify = new VERIFY4args { obj_attributes = Nfs41WireOps.SizeAttribute(5UL) } }).ConfigureAwait(false);
            Nfs41WireAssert.Final(truncated, nfsstat4.NFS4_OK, "SETATTR size then VERIFY size");

            COMPOUND4res closed = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(file.Handle), Nfs41WireOps.Close(file.StateId)).ConfigureAwait(false);
            Nfs41WireAssert.Final(closed, nfsstat4.NFS4_OK, "CLOSE");
            COMPOUND4res removed = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutRootFh(), Nfs41WireOps.Remove("data-link.txt"), Nfs41WireOps.Remove("sub2")).ConfigureAwait(false);
            Nfs41WireAssert.Final(removed, nfsstat4.NFS4_OK, "REMOVE");

            Nfs41WireAssert.True(new FileInfo(server.HostPath("data.txt")).Length == 5L, "SETATTR size 5 must truncate the file on disk.");
        }

        private static async Task Nfs42OperationsAsync(HardeningV42Target target, CancellationToken cancellationToken)
        {
            await using HardeningV42Server server = await HardeningV42Server.StartAsync(target, true, true, cancellationToken).ConfigureAwait(false);
            await using Nfs41WireTestClient client = await ConnectAsync(server.Nfs42Port, 2U, "ops42-" + target, cancellationToken).ConfigureAwait(false);
            HardeningV42OpenFile source = await OpenAsync(client, "source.txt", true, cancellationToken).ConfigureAwait(false);
            COMPOUND4res written = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(source.Handle), Nfs41WireOps.Write(source.StateId, 0UL, _Payload, stable_how4.FILE_SYNC4)).ConfigureAwait(false);
            Nfs41WireAssert.Final(written, nfsstat4.NFS4_OK, "WRITE source");

            // RFC 7862 Sections 15.1, 15.11, 15.10, 15.4: ALLOCATE, SEEK, READ_PLUS, DEALLOCATE with the open stateid.
            V42.COMPOUND4res sparse = await new HardeningV42Compound()
                .Add(client.NextSequence(0, false))
                .Add(Nfs41WireOps.PutFh(source.Handle))
                .Add(new V42.nfs_argop4 { argop = V42.nfs_opnum4.OP_ALLOCATE, opallocate = new V42.ALLOCATE4args { aa_stateid = source.StateIdV42, aa_offset = new V42.offset4 { Value = 0UL }, aa_length = new V42.length4 { Value = 64UL } } })
                .Add(Seek(source.StateIdV42, 0UL))
                .Add(ReadPlus(source.StateIdV42, 0UL, 5U))
                .Add(new V42.nfs_argop4 { argop = V42.nfs_opnum4.OP_DEALLOCATE, opdeallocate = new V42.DEALLOCATE4args { da_stateid = source.StateIdV42, da_offset = new V42.offset4 { Value = 60UL }, da_length = new V42.length4 { Value = 4UL } } })
                .Add(new V42.nfs_argop4 { argop = V42.nfs_opnum4.OP_IO_ADVISE, opio_advise = new V42.IO_ADVISE4args { iaa_stateid = source.StateIdV42, iaa_offset = new V42.offset4 { Value = 0UL }, iaa_count = new V42.length4 { Value = 0UL }, iaa_hints = new V42.bitmap4 { Value = Array.Empty<uint>() } } })
                .SendAsync(client, cancellationToken).ConfigureAwait(false);
            HardeningV42Compound.ExpectFinal(sparse, V42.nfsstat4.NFS4_OK, "ALLOCATE SEEK READ_PLUS DEALLOCATE IO_ADVISE");
            V42.read_plus_content[] contents = sparse.resarray![4].opread_plus!.rp_resok4!.rpr_contents!;
            Nfs41WireAssert.True(contents.Length == 1 && contents[0].rpc_data!.d_data!.AsSpan().SequenceEqual(_Payload.AsSpan(0, 5)), "READ_PLUS must return the first five written bytes.");
            Nfs41WireAssert.True(new FileInfo(server.HostPath("source.txt")).Length == 64L, "ALLOCATE of 0..64 must extend the file to 64 bytes.");

            // RFC 8881 8.2.3 as RFC 7862 Section 15 applies it: a stateid the server never issued is NFS4ERR_BAD_STATEID.
            V42.stateid4 forged = new V42.stateid4 { seqid = 1U, other = new byte[] { 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9 } };
            V42.COMPOUND4res badSeek = await new HardeningV42Compound().Add(client.NextSequence(0, false)).Add(Nfs41WireOps.PutFh(source.Handle)).Add(Seek(forged, 0UL)).SendAsync(client, cancellationToken).ConfigureAwait(false);
            HardeningV42Compound.ExpectFinal(badSeek, V42.nfsstat4.NFS4ERR_BAD_STATEID, "SEEK with a forged stateid");
            V42.COMPOUND4res noHandle = await new HardeningV42Compound().Add(client.NextSequence(0, false)).Add(ReadPlus(source.StateIdV42, 0UL, 5U)).SendAsync(client, cancellationToken).ConfigureAwait(false);
            HardeningV42Compound.ExpectFinal(noHandle, V42.nfsstat4.NFS4ERR_NOFILEHANDLE, "READ_PLUS without a current filehandle");
            V42.COMPOUND4res onDirectory = await new HardeningV42Compound().Add(client.NextSequence(0, false)).Add(Nfs41WireOps.PutRootFh()).Add(ReadPlus(Anonymous42(), 0UL, 5U)).SendAsync(client, cancellationToken).ConfigureAwait(false);
            HardeningV42Compound.ExpectFinal(onDirectory, V42.nfsstat4.NFS4ERR_ISDIR, "READ_PLUS of a directory");

            // RFC 7862 Sections 15.2 and 15.13: COPY and CLONE from the saved to the current filehandle.
            HardeningV42OpenFile copy = await OpenAsync(client, "copy.txt", true, cancellationToken).ConfigureAwait(false);
            V42.COMPOUND4res copied = await new HardeningV42Compound()
                .Add(client.NextSequence(0, false))
                .Add(Nfs41WireOps.PutFh(source.Handle))
                .Add(Nfs41WireOps.Simple(nfs_opnum4.OP_SAVEFH))
                .Add(Nfs41WireOps.PutFh(copy.Handle))
                .Add(new V42.nfs_argop4 { argop = V42.nfs_opnum4.OP_COPY, opcopy = new V42.COPY4args { ca_src_stateid = source.StateIdV42, ca_dst_stateid = copy.StateIdV42, ca_src_offset = new V42.offset4 { Value = 0UL }, ca_dst_offset = new V42.offset4 { Value = 0UL }, ca_count = new V42.length4 { Value = (ulong)_Payload.Length }, ca_consecutive = true, ca_synchronous = true, ca_source_server = Array.Empty<V42.netloc4>() } })
                .SendAsync(client, cancellationToken).ConfigureAwait(false);
            HardeningV42Compound.ExpectFinal(copied, V42.nfsstat4.NFS4_OK, "COPY");
            V42.COPY4resok copyResult = copied.resarray![4].opcopy!.cr_resok4!;
            Nfs41WireAssert.True(copyResult.cr_response!.wr_count!.Value == (ulong)_Payload.Length && copyResult.cr_requirements!.cr_synchronous && copyResult.cr_requirements.cr_consecutive, "COPY must report every byte copied, synchronously and consecutively (RFC 7862 15.2.3).");
            Nfs41WireAssert.True(File.ReadAllBytes(server.HostPath("copy.txt")).AsSpan().SequenceEqual(_Payload), "COPY must put the source bytes in the destination.");

            HardeningV42OpenFile clone = await OpenAsync(client, "clone.txt", true, cancellationToken).ConfigureAwait(false);
            V42.COMPOUND4res cloned = await new HardeningV42Compound()
                .Add(client.NextSequence(0, false))
                .Add(Nfs41WireOps.PutFh(source.Handle))
                .Add(Nfs41WireOps.Simple(nfs_opnum4.OP_SAVEFH))
                .Add(Nfs41WireOps.PutFh(clone.Handle))
                .Add(new V42.nfs_argop4 { argop = V42.nfs_opnum4.OP_CLONE, opclone = new V42.CLONE4args { cl_src_stateid = source.StateIdV42, cl_dst_stateid = clone.StateIdV42, cl_src_offset = new V42.offset4 { Value = 0UL }, cl_dst_offset = new V42.offset4 { Value = 0UL }, cl_count = new V42.length4 { Value = 5UL } } })
                .SendAsync(client, cancellationToken).ConfigureAwait(false);
            HardeningV42Compound.ExpectFinal(cloned, V42.nfsstat4.NFS4_OK, "CLONE");
            Nfs41WireAssert.True(File.ReadAllBytes(server.HostPath("clone.txt")).AsSpan().SequenceEqual(_Payload.AsSpan(0, 5)), "CLONE must put the first five source bytes in the destination.");

            // RFC 7862 15.2.3: a destination stateid opened for read only cannot be written: NFS4ERR_OPENMODE.
            HardeningV42OpenFile readOnly = await OpenWithAccessAsync(client, "copy.txt", 1U, cancellationToken).ConfigureAwait(false);
            V42.COMPOUND4res wrongMode = await new HardeningV42Compound()
                .Add(client.NextSequence(0, false))
                .Add(Nfs41WireOps.PutFh(source.Handle))
                .Add(Nfs41WireOps.Simple(nfs_opnum4.OP_SAVEFH))
                .Add(Nfs41WireOps.PutFh(readOnly.Handle))
                .Add(new V42.nfs_argop4 { argop = V42.nfs_opnum4.OP_CLONE, opclone = new V42.CLONE4args { cl_src_stateid = source.StateIdV42, cl_dst_stateid = readOnly.StateIdV42, cl_src_offset = new V42.offset4 { Value = 0UL }, cl_dst_offset = new V42.offset4 { Value = 0UL }, cl_count = new V42.length4 { Value = 5UL } } })
                .SendAsync(client, cancellationToken).ConfigureAwait(false);
            HardeningV42Compound.ExpectFinal(wrongMode, V42.nfsstat4.NFS4ERR_OPENMODE, "CLONE into a read-only open");

            // OPTIONAL NFSv4.2 operations this server does not implement (RFC 7862 Sections 15.3, 15.8, 15.9, 15.12).
            V42.COMPOUND4res writeSame = await new HardeningV42Compound().Add(client.NextSequence(0, false)).Add(Nfs41WireOps.PutFh(source.Handle)).Add(new V42.nfs_argop4 { argop = V42.nfs_opnum4.OP_WRITE_SAME, opwrite_same = new V42.WRITE_SAME4args { wsa_stateid = source.StateIdV42, wsa_stable = V42.stable_how4.FILE_SYNC4, wsa_adb = new V42.app_data_block4 { adb_offset = new V42.offset4(), adb_block_size = new V42.length4 { Value = 4UL }, adb_block_count = new V42.length4 { Value = 1UL }, adb_reloff_blocknum = new V42.length4(), adb_block_num = new V42.count4(), adb_reloff_pattern = new V42.length4(), adb_pattern = new byte[4] } } }).SendAsync(client, cancellationToken).ConfigureAwait(false);
            HardeningV42Compound.ExpectFinal(writeSame, V42.nfsstat4.NFS4ERR_NOTSUPP, "WRITE_SAME");
            V42.COMPOUND4res offload = await new HardeningV42Compound().Add(client.NextSequence(0, false)).Add(Nfs41WireOps.PutFh(source.Handle)).Add(new V42.nfs_argop4 { argop = V42.nfs_opnum4.OP_OFFLOAD_STATUS, opoffload_status = new V42.OFFLOAD_STATUS4args { osa_stateid = source.StateIdV42 } }).SendAsync(client, cancellationToken).ConfigureAwait(false);
            HardeningV42Compound.ExpectFinal(offload, V42.nfsstat4.NFS4ERR_NOTSUPP, "OFFLOAD_STATUS");

            COMPOUND4res closed = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(source.Handle), Nfs41WireOps.Close(source.StateId), Nfs41WireOps.PutFh(copy.Handle), Nfs41WireOps.Close(copy.StateId), Nfs41WireOps.PutFh(clone.Handle), Nfs41WireOps.Close(clone.StateId), Nfs41WireOps.PutFh(readOnly.Handle), Nfs41WireOps.Close(readOnly.StateId)).ConfigureAwait(false);
            Nfs41WireAssert.Final(closed, nfsstat4.NFS4_OK, "CLOSE all");
            Nfs41WireAssert.True(server.CopyClone!.CopyCount == 1 && server.CopyClone.CloneCount == 1, "Only the permitted COPY and CLONE may reach the host, saw " + server.CopyClone.CopyCount + " and " + server.CopyClone.CloneCount + ".");
        }

        private static async Task SharedClientIdAsync(HardeningV42Target target, CancellationToken cancellationToken)
        {
            await using HardeningV42Server server = await HardeningV42Server.StartAsync(target, true, true, cancellationToken).ConfigureAwait(false);
            File.WriteAllBytes(server.HostPath("shared.txt"), _Payload);
            byte[] owner = Encoding.ASCII.GetBytes("shared-owner-" + target);
            byte[] verifier = new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 };

            await using Nfs41WireTestClient v41 = await Nfs41WireTestClient.ConnectAsync(server.Nfs41Port, cancellationToken).ConfigureAwait(false);
            await v41.ExchangeIdAsync(owner, verifier, 0U, cancellationToken).ConfigureAwait(false);
            await v41.CreateSessionAsync(cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.Compound(await v41.SendInSessionAsync(cancellationToken, Nfs41WireOps.ReclaimComplete(false)).ConfigureAwait(false), nfsstat4.NFS4_OK, "RECLAIM_COMPLETE on minor version 1");
            HardeningV42OpenFile opened = await OpenAsync(v41, "shared.txt", false, cancellationToken).ConfigureAwait(false);

            // RFC 8881 Section 2.4 (kept by RFC 7862): the same client owner and verifier from the same principal is the same
            // client, whatever the minor version, so EXCHANGE_ID in minor version 2 returns the same client ID.
            await using Nfs41WireTestClient v42 = await Nfs41WireTestClient.ConnectAsync(server.Nfs42Port, cancellationToken).ConfigureAwait(false);
            v42.MinorVersion = 2U;
            EXCHANGE_ID4resok exchanged = await v42.ExchangeIdAsync(owner, verifier, 0U, cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.True(exchanged.eir_clientid!.Value == v41.ClientId, "Minor version 2 EXCHANGE_ID must return the minor version 1 client ID " + v41.ClientId + ", got " + exchanged.eir_clientid.Value + ".");
            Nfs41WireAssert.True((exchanged.eir_flags & 0x80000000U) != 0U, "The client must be reported confirmed (EXCHGID4_FLAG_CONFIRMED_R).");
            await v42.CreateSessionAsync(cancellationToken).ConfigureAwait(false);

            // The open stateid from the minor version 1 session reads in a minor version 2 COMPOUND, through READ and READ_PLUS.
            COMPOUND4res read = await v42.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(opened.Handle), Nfs41WireOps.Read(opened.StateId, 0UL, 4096U)).ConfigureAwait(false);
            Nfs41WireAssert.Final(read, nfsstat4.NFS4_OK, "READ in minor version 2 with the minor version 1 open stateid");
            V42.COMPOUND4res readPlus = await new HardeningV42Compound().Add(v42.NextSequence(0, false)).Add(Nfs41WireOps.PutFh(opened.Handle)).Add(ReadPlus(opened.StateIdV42, 0UL, 64U)).SendAsync(v42, cancellationToken).ConfigureAwait(false);
            HardeningV42Compound.ExpectFinal(readPlus, V42.nfsstat4.NFS4_OK, "READ_PLUS in minor version 2 with the minor version 1 open stateid");

            // The minor version 2 session closes the open the minor version 1 session made: one client, one state.
            COMPOUND4res closed = await v42.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(opened.Handle), Nfs41WireOps.Close(opened.StateId)).ConfigureAwait(false);
            Nfs41WireAssert.Final(closed, nfsstat4.NFS4_OK, "CLOSE in minor version 2 of the minor version 1 open");
            COMPOUND4res stale = await v41.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(opened.Handle), Nfs41WireOps.Read(opened.StateId, 0UL, 16U)).ConfigureAwait(false);
            Nfs41WireAssert.Final(stale, nfsstat4.NFS4ERR_BAD_STATEID, "READ in minor version 1 after the close in minor version 2");
        }

        private static async Task SessionLimitsAsync(HardeningV42Target target, CancellationToken cancellationToken)
        {
            await using HardeningV42Server server = await HardeningV42Server.StartAsync(target, false, true, cancellationToken).ConfigureAwait(false);
            File.WriteAllBytes(server.HostPath("big.txt"), new byte[8192]);
            await using Nfs41WireTestClient client = await Nfs41WireTestClient.ConnectAsync(server.Nfs42Port, cancellationToken).ConfigureAwait(false);
            client.MinorVersion = 2U;
            await client.ExchangeIdAsync(Encoding.ASCII.GetBytes("limits-" + target), new byte[8], 0U, cancellationToken).ConfigureAwait(false);

            // Fore channel: 4096-byte requests and replies, 1024-byte cached replies, 4 operations.
            COMPOUND4res session = await client.SendAsync(new[] { CreateSession(client.ClientId, client.CreateSessionSequence, 4096U, 4096U, 1024U, 4U) }, cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.Final(session, nfsstat4.NFS4_OK, "CREATE_SESSION with small limits");
            byte[] sessionId = session.resarray![0].opcreate_session!.csr_resok4!.csr_sessionid!.Value!;
            uint sequence = 1U;
            Nfs41WireAssert.Compound(await client.SendAsync(new[] { Nfs41WireOps.Sequence(sessionId, 0U, sequence, false), Nfs41WireOps.ReclaimComplete(false) }, cancellationToken).ConfigureAwait(false), nfsstat4.NFS4_OK, "RECLAIM_COMPLETE");
            COMPOUND4res looked = await client.SendAsync(new[] { Nfs41WireOps.Sequence(sessionId, 0U, ++sequence, false), Nfs41WireOps.PutRootFh(), Nfs41WireOps.Lookup("big.txt"), Nfs41WireOps.GetFh() }, cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.Final(looked, nfsstat4.NFS4_OK, "LOOKUP big.txt");
            byte[] handle = looked.resarray![3].opgetfh!.resok4!.@object!.Value!;

            // RFC 8881 2.10.6.4 and 18.46.3: a request larger than ca_maxrequestsize is NFS4ERR_REQ_TOO_BIG on SEQUENCE, and the
            // slot is not used, so the next request reuses the sequence ID.
            COMPOUND4res tooBigRequest = await client.SendAsync(new[] { Nfs41WireOps.Sequence(sessionId, 0U, sequence + 1U, false), Nfs41WireOps.PutFh(handle), Nfs41WireOps.Write(Nfs41WireOps.Anonymous(), 0UL, new byte[6000], stable_how4.FILE_SYNC4) }, cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.Final(tooBigRequest, nfsstat4.NFS4ERR_REQ_TOO_BIG, "a 6000-byte WRITE on a 4096-byte session");
            Nfs41WireAssert.ResultCount(tooBigRequest, 1, "REQ_TOO_BIG is reported by SEQUENCE alone");

            // RFC 8881 18.46.3: more operations than ca_maxoperations is NFS4ERR_TOO_MANY_OPS.
            COMPOUND4res tooMany = await client.SendAsync(new[] { Nfs41WireOps.Sequence(sessionId, 0U, sequence + 1U, false), Nfs41WireOps.PutFh(handle), Nfs41WireOps.GetFh(), Nfs41WireOps.PutFh(handle), Nfs41WireOps.GetFh() }, cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.Final(tooMany, nfsstat4.NFS4ERR_TOO_MANY_OPS, "five operations on a four-operation session");

            // One 3000-byte READ_PLUS fits in a 4096-byte reply.
            V42.COMPOUND4res fits = await new HardeningV42Compound()
                .Add(Nfs41WireOps.Sequence(sessionId, 0U, ++sequence, false))
                .Add(Nfs41WireOps.PutFh(handle))
                .Add(ReadPlus(Anonymous42(), 0UL, 3000U))
                .SendAsync(client, cancellationToken).ConfigureAwait(false);
            HardeningV42Compound.ExpectFinal(fits, V42.nfsstat4.NFS4_OK, "one 3000-byte READ_PLUS on a 4096-byte session");

            // RFC 8881 2.10.6.4: the operation whose result would pass ca_maxresponsesize is NFS4ERR_REP_TOO_BIG.
            V42.COMPOUND4res passes = await new HardeningV42Compound()
                .Add(Nfs41WireOps.Sequence(sessionId, 0U, ++sequence, false))
                .Add(Nfs41WireOps.PutFh(handle))
                .Add(ReadPlus(Anonymous42(), 0UL, 3000U))
                .Add(ReadPlus(Anonymous42(), 0UL, 3000U))
                .SendAsync(client, cancellationToken).ConfigureAwait(false);
            HardeningV42Compound.ExpectFinal(passes, V42.nfsstat4.NFS4ERR_REP_TOO_BIG, "a second 3000-byte READ_PLUS past ca_maxresponsesize");
            Nfs41WireAssert.True(passes.resarray!.Length == 4 && passes.resarray[3].resop == V42.nfs_opnum4.OP_READ_PLUS, "REP_TOO_BIG must be on the READ_PLUS that would pass the limit.");
            COMPOUND4res readsPass = await client.SendAsync(new[] { Nfs41WireOps.Sequence(sessionId, 0U, ++sequence, false), Nfs41WireOps.PutFh(handle), Nfs41WireOps.Read(Nfs41WireOps.Anonymous(), 0UL, 3000U), Nfs41WireOps.Read(Nfs41WireOps.Anonymous(), 0UL, 3000U) }, cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.Final(readsPass, nfsstat4.NFS4ERR_REP_TOO_BIG, "a second 3000-byte READ past ca_maxresponsesize");

            // RFC 8881 2.10.6.4: with sa_cachethis, a reply over ca_maxresponsesize_cached is NFS4ERR_REP_TOO_BIG_TO_CACHE.
            V42.COMPOUND4res tooBigToCache = await new HardeningV42Compound()
                .Add(Nfs41WireOps.Sequence(sessionId, 0U, ++sequence, true))
                .Add(Nfs41WireOps.PutFh(handle))
                .Add(ReadPlus(Anonymous42(), 0UL, 2000U))
                .SendAsync(client, cancellationToken).ConfigureAwait(false);
            HardeningV42Compound.ExpectFinal(tooBigToCache, V42.nfsstat4.NFS4ERR_REP_TOO_BIG_TO_CACHE, "a cached 2000-byte READ_PLUS on a 1024-byte reply cache");

            // RFC 8881 2.10.6.1.3: the retry of that request gets the cached NFS4ERR_REP_TOO_BIG_TO_CACHE reply again.
            V42.COMPOUND4res replay = await new HardeningV42Compound()
                .Add(Nfs41WireOps.Sequence(sessionId, 0U, sequence, true))
                .Add(Nfs41WireOps.PutFh(handle))
                .Add(ReadPlus(Anonymous42(), 0UL, 2000U))
                .SendAsync(client, cancellationToken).ConfigureAwait(false);
            HardeningV42Compound.ExpectFinal(replay, V42.nfsstat4.NFS4ERR_REP_TOO_BIG_TO_CACHE, "the replay of the cached reply");
        }

        private static async Task ExpectMismatchAsync(int port, uint minorVersion, string label, CancellationToken cancellationToken)
        {
            await using Nfs41WireTestClient client = await Nfs41WireTestClient.ConnectAsync(port, cancellationToken).ConfigureAwait(false);
            COMPOUND4res result = await client.SendAsync(new[] { Nfs41WireOps.ExchangeId(Encoding.ASCII.GetBytes("mismatch"), new byte[8], 0U) }, minorVersion, cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.Compound(result, nfsstat4.NFS4ERR_MINOR_VERS_MISMATCH, label);
            Nfs41WireAssert.ResultCount(result, 0, label);
        }

        private static async Task<Nfs41WireTestClient> ConnectAsync(int port, uint minorVersion, string owner, CancellationToken cancellationToken)
        {
            Nfs41WireTestClient client = await Nfs41WireTestClient.ConnectAsync(port, cancellationToken).ConfigureAwait(false);
            try
            {
                client.MinorVersion = minorVersion;
                await client.EstablishAsync(owner, cancellationToken).ConfigureAwait(false);
                return client;
            }
            catch
            {
                await client.DisposeAsync().ConfigureAwait(false);
                throw;
            }
        }

        private static Task<HardeningV42OpenFile> OpenAsync(Nfs41WireTestClient client, string name, bool create, CancellationToken cancellationToken)
        {
            return OpenCoreAsync(client, name, AccessBoth, create, cancellationToken);
        }

        private static Task<HardeningV42OpenFile> OpenWithAccessAsync(Nfs41WireTestClient client, string name, uint access, CancellationToken cancellationToken)
        {
            return OpenCoreAsync(client, name, access, false, cancellationToken);
        }

        private static async Task<HardeningV42OpenFile> OpenCoreAsync(Nfs41WireTestClient client, string name, uint access, bool create, CancellationToken cancellationToken)
        {
            byte[] owner = Encoding.ASCII.GetBytes("open-owner-" + name + "-" + access);
            COMPOUND4res opened = await client.SendInSessionAsync(
                cancellationToken,
                Nfs41WireOps.PutRootFh(),
                Nfs41WireOps.Open(name, access, DenyNone, owner, create, createmode4.UNCHECKED4, null),
                Nfs41WireOps.GetFh()).ConfigureAwait(false);
            Nfs41WireAssert.Final(opened, nfsstat4.NFS4_OK, "OPEN " + name);
            return new HardeningV42OpenFile(opened.resarray![3].opgetfh!.resok4!.@object!.Value!, opened.resarray[2].opopen!.resok4!.stateid!);
        }

        private static async Task WriteReadCloseAsync(Nfs41WireTestClient client, HardeningV42OpenFile file, CancellationToken cancellationToken)
        {
            COMPOUND4res written = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(file.Handle), Nfs41WireOps.Write(file.StateId, 0UL, _Payload, stable_how4.FILE_SYNC4), Nfs41WireOps.Read(file.StateId, 0UL, 4096U), Nfs41WireOps.GetAttr(Bitmap(SizeAttributeId)), Nfs41WireOps.Close(file.StateId)).ConfigureAwait(false);
            Nfs41WireAssert.Final(written, nfsstat4.NFS4_OK, "WRITE READ GETATTR CLOSE");
            Nfs41WireAssert.True(written.resarray![3].opread!.resok4!.data!.AsSpan().SequenceEqual(_Payload), "READ must return the written bytes.");
        }

        private static async Task<HashSet<int>> ReadSupportedAsync(Nfs41WireTestClient client, CancellationToken cancellationToken)
        {
            COMPOUND4res result = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutRootFh(), Nfs41WireOps.GetAttr(Bitmap(SupportedAttributesId))).ConfigureAwait(false);
            Nfs41WireAssert.Final(result, nfsstat4.NFS4_OK, "GETATTR supported_attrs");
            XdrReader reader = new XdrReader(result.resarray![2].opgetattr!.resok4!.obj_attributes!.attr_vals!.Value!);
            uint count = reader.ReadUInt32();
            uint[] words = new uint[count];
            for (int index = 0; index < words.Length; index++)
            {
                words[index] = reader.ReadUInt32();
            }

            return new HashSet<int>(Nfs41AttributeIds(words));
        }

        private static List<int> Nfs41AttributeIds(uint[] words)
        {
            List<int> ids = new List<int>();
            for (int word = 0; word < words.Length; word++)
            {
                for (int bit = 0; bit < 32; bit++)
                {
                    if ((words[word] & (1U << bit)) != 0U)
                    {
                        ids.Add((word * 32) + bit);
                    }
                }
            }

            return ids;
        }

        private static bool SameBits(uint[] actual, uint[] expected)
        {
            return new HashSet<int>(Nfs41AttributeIds(actual)).SetEquals(Nfs41AttributeIds(expected));
        }

        private static uint[] Bitmap(params int[] attributeIds)
        {
            int highest = 0;
            for (int index = 0; index < attributeIds.Length; index++)
            {
                highest = Math.Max(highest, attributeIds[index]);
            }

            uint[] words = new uint[(highest / 32) + 1];
            for (int index = 0; index < attributeIds.Length; index++)
            {
                words[attributeIds[index] / 32] |= 1U << (attributeIds[index] % 32);
            }

            return words;
        }

        private static string Describe(HashSet<int> ids)
        {
            List<int> sorted = new List<int>(ids);
            sorted.Sort();
            return string.Join(",", sorted);
        }

        private static List<string> EntryNames(entry4? entry)
        {
            List<string> names = new List<string>();
            while (entry is not null)
            {
                names.Add(Encoding.UTF8.GetString(entry.name!.Value!.Value!.Value!));
                entry = entry.nextentry;
            }

            return names;
        }

        private static V42.stateid4 Anonymous42()
        {
            return new V42.stateid4 { seqid = 0U, other = new byte[12] };
        }

        private static V42.nfs_argop4 Seek(V42.stateid4 stateId, ulong offset)
        {
            return new V42.nfs_argop4 { argop = V42.nfs_opnum4.OP_SEEK, opseek = new V42.SEEK4args { sa_stateid = stateId, sa_offset = new V42.offset4 { Value = offset }, sa_what = V42.data_content4.NFS4_CONTENT_DATA } };
        }

        private static V42.nfs_argop4 ReadPlus(V42.stateid4 stateId, ulong offset, uint count)
        {
            return new V42.nfs_argop4 { argop = V42.nfs_opnum4.OP_READ_PLUS, opread_plus = new V42.READ_PLUS4args { rpa_stateid = stateId, rpa_offset = new V42.offset4 { Value = offset }, rpa_count = new V42.count4 { Value = count } } };
        }

        private static nfs_argop4 CreateSession(ulong clientId, uint sequence, uint maximumRequest, uint maximumResponse, uint maximumCached, uint maximumOperations)
        {
            nfs_argop4 operation = Nfs41WireOps.CreateSession(clientId, sequence, 0U, 1U, maximumRequest);
            channel_attrs4 fore = operation.opcreate_session!.csa_fore_chan_attrs!;
            fore.ca_maxresponsesize = new count4 { Value = maximumResponse };
            fore.ca_maxresponsesize_cached = new count4 { Value = maximumCached };
            fore.ca_maxoperations = new count4 { Value = maximumOperations };
            return operation;
        }
    }
}
