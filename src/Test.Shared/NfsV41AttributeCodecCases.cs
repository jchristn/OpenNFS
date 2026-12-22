namespace Test.Shared
{
    using System;
    using System.Collections.Generic;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V41.Generated;
    using OpenNFS.Rpc.Xdr;
    using OpenNFS.Server;
    using OpenNFS.Server.Internal.V41;
    using Test.Shared.Infrastructure;
    using Touchstone.Core;

    /// <summary>
    /// Unit cases for the NFSv4.1 attribute codec (RFC 8881 Sections 5, 18.7, 18.15, 18.30, 18.31).
    /// </summary>
    internal static class NfsV41AttributeCodecCases
    {
        private const string SuiteId = NfsV41ServerSuites.SuiteId;
        private const string ExportSource = "/codec-export";
        private const string FileSource = "/codec-export/file.txt";

        internal static IReadOnlyList<TestCaseDescriptor> CreateCases()
        {
            return new TestCaseDescriptor[]
            {
                Create(
                    "AttributeCodecGetattrOmitsUnsupportedAttributes",
                    "RFC 8881 18.7.3: GETATTR omits unsupported attributes from the reply mask instead of failing",
                    GetattrOmitsUnsupportedAsync),
                Create(
                    "AttributeCodecGetattrWriteOnlyIsInval",
                    "RFC 8881 18.7.3: GETATTR requesting time_modify_set returns NFS4ERR_INVAL",
                    GetattrWriteOnlyIsInvalAsync),
                Create(
                    "AttributeCodecRequiredAttributesSupported",
                    "RFC 8881 5.6: every REQUIRED attribute, including suppattr_exclcreat, is in supported_attrs",
                    RequiredAttributesSupportedAsync),
                Create(
                    "AttributeCodecSuppattrExclcreatExcludesTimeSets",
                    "RFC 8881 5.8.1.14: suppattr_exclcreat is the settable set minus time_access_set and time_modify_set",
                    SuppattrExclcreatAsync),
                Create(
                    "AttributeCodecDirectoryEntryReportsRdattrError",
                    "RFC 8881 5.8.1.12: a READDIR entry whose attributes cannot be read carries only rdattr_error when requested",
                    DirectoryEntryRdattrErrorAsync),
                Create(
                    "AttributeCodecDecoderSetattrValues",
                    "RFC 8881 18.30: SETATTR decodes size, mode and time_modify_set (client time)",
                    DecoderValuesAsync),
                Create(
                    "AttributeCodecDecoderTruncatedPayloadIsBadXdr",
                    "RFC 8881 18.30.3: a truncated fattr4 payload returns NFS4ERR_BADXDR",
                    DecoderBadXdrAsync),
                Create(
                    "AttributeCodecDecoderReadOnlyAttributeIsInval",
                    "RFC 8881 18.30.3: setting a read-only supported attribute (type) returns NFS4ERR_INVAL",
                    DecoderReadOnlyInvalAsync),
                Create(
                    "AttributeCodecDecoderUnsupportedAttributeIsAttrNotSupp",
                    "RFC 8881 18.30.3: setting an unsupported attribute (owner without an id mapper) returns NFS4ERR_ATTRNOTSUPP",
                    DecoderUnsupportedAsync),
                Create(
                    "AttributeCodecDecoderBadNanosecondsIsInval",
                    "RFC 8881 18.30.3: an nfstime4 with nseconds of 1e9 or more returns NFS4ERR_INVAL",
                    DecoderBadNanosecondsAsync),
                Create(
                    "AttributeCodecDecoderExclusiveCreateRestrictsAttributes",
                    "RFC 8881 18.16.3: EXCLUSIVE4_1 cva_attrs outside suppattr_exclcreat return NFS4ERR_INVAL",
                    DecoderExclusiveRestrictedAsync),
                Create(
                    "AttributeCodecDecoderEmptyMaskSucceeds",
                    "An empty createattrs mask decodes to an empty update",
                    DecoderEmptyMaskAsync),
                Create(
                    "AttributeCodecVerifySameAndNotSame",
                    "RFC 8881 18.31/18.15: VERIFY and NVERIFY return NFS4_OK, NFS4ERR_NOT_SAME and NFS4ERR_SAME as appropriate",
                    VerifySameAndNotSameAsync),
                Create(
                    "AttributeCodecVerifyRdattrErrorIsInval",
                    "RFC 8881 18.31.3: VERIFY with rdattr_error in the mask returns NFS4ERR_INVAL",
                    VerifyRdattrErrorInvalAsync),
                Create(
                    "AttributeCodecVerifyUnsupportedIsAttrNotSupp",
                    "RFC 8881 18.31.3: VERIFY of an unsupported attribute returns NFS4ERR_ATTRNOTSUPP",
                    VerifyUnsupportedAsync),
            };
        }

        private static TestCaseDescriptor Create(string caseId, string displayName, Func<CancellationToken, Task> body)
        {
            return new TestCaseDescriptor(
                suiteId: SuiteId,
                caseId: caseId,
                displayName: displayName,
                tags: new List<string> { TestCategories.Unit, TestCategories.Automated },
                executeAsync: body);
        }

        private static async Task GetattrOmitsUnsupportedAsync(CancellationToken cancellationToken)
        {
            Nfs41HostGateway host = CreateHost(withMutation: false, withIdMapper: false);
            bitmap4 request = Nfs41AttributeEncoder.CreateBitmap(new[]
            {
                (int)Nfs41Constants.FATTR4_SIZE,
                (int)Nfs41Constants.FATTR4_OWNER,
                (int)Nfs41Constants.FATTR4_FS_LAYOUT_TYPES,
            });
            Nfs41AttributeEncodeResult result = await Nfs41AttributeEncoder.EncodeAsync(host, CreateFileHandle(), request, CreateOptions(), cancellationToken).ConfigureAwait(false);
            Expect(result.Status == nfsstat4.NFS4_OK && result.Attributes is not null, "GETATTR with unsupported attributes must succeed.");
            List<int> returned = Nfs41AttributeEncoder.GetRequestedAttributeIds(result.Attributes!.attrmask);
            Expect(returned.Count == 1 && returned[0] == (int)Nfs41Constants.FATTR4_SIZE, "Only size must be returned, got " + string.Join(",", returned));
            XdrReader reader = new XdrReader(result.Attributes.attr_vals!.Value!);
            Expect(fattr4_size.ReadFrom(reader).Value == 11UL, "The encoded size must be 11.");
            reader.EnsureFullyConsumed();
        }

        private static async Task GetattrWriteOnlyIsInvalAsync(CancellationToken cancellationToken)
        {
            Nfs41HostGateway host = CreateHost(withMutation: true, withIdMapper: false);
            bitmap4 request = Nfs41AttributeEncoder.CreateBitmap(new[] { (int)Nfs41Constants.FATTR4_SIZE, (int)Nfs41Constants.FATTR4_TIME_MODIFY_SET });
            Nfs41AttributeEncodeResult result = await Nfs41AttributeEncoder.EncodeAsync(host, CreateFileHandle(), request, CreateOptions(), cancellationToken).ConfigureAwait(false);
            Expect(result.Status == nfsstat4.NFS4ERR_INVAL && result.Attributes is null, "Expected NFS4ERR_INVAL, got " + result.Status);
        }

        private static async Task RequiredAttributesSupportedAsync(CancellationToken cancellationToken)
        {
            Nfs41HostGateway host = CreateHost(withMutation: false, withIdMapper: false);
            int[] required = new[] { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 19, 75 };
            Nfs41AttributeEncodeResult result = await Nfs41AttributeEncoder.EncodeAsync(
                host,
                CreateFileHandle(),
                Nfs41AttributeEncoder.CreateBitmap(new[] { (int)Nfs41Constants.FATTR4_SUPPORTED_ATTRS }),
                CreateOptions(),
                cancellationToken).ConfigureAwait(false);
            XdrReader reader = new XdrReader(result.Attributes!.attr_vals!.Value!);
            HashSet<int> supported = new HashSet<int>(Nfs41AttributeEncoder.GetRequestedAttributeIds(fattr4_supported_attrs.ReadFrom(reader).Value));
            for (int index = 0; index < required.Length; index++)
            {
                Expect(supported.Contains(required[index]), "REQUIRED attribute " + required[index] + " is missing from supported_attrs.");
            }

            Expect(!supported.Contains((int)Nfs41Constants.FATTR4_FS_LAYOUT_TYPES), "fs_layout_types must not be advertised without pNFS.");

            Nfs41AttributeEncodeResult all = await Nfs41AttributeEncoder.EncodeAsync(
                host,
                CreateFileHandle(),
                Nfs41AttributeEncoder.CreateBitmap(supported),
                CreateOptions(),
                cancellationToken).ConfigureAwait(false);
            Expect(all.Status == nfsstat4.NFS4_OK, "Encoding every supported attribute must succeed.");
            Expect(Nfs41AttributeEncoder.GetRequestedAttributeIds(all.Attributes!.attrmask).Count == supported.Count, "Every supported attribute must be returned.");
        }

        private static async Task SuppattrExclcreatAsync(CancellationToken cancellationToken)
        {
            Nfs41HostGateway host = CreateHost(withMutation: true, withIdMapper: true);
            Nfs41AttributeEncodeResult result = await Nfs41AttributeEncoder.EncodeAsync(
                host,
                CreateFileHandle(),
                Nfs41AttributeEncoder.CreateBitmap(new[] { (int)Nfs41Constants.FATTR4_SUPPATTR_EXCLCREAT }),
                CreateOptions(),
                cancellationToken).ConfigureAwait(false);
            XdrReader reader = new XdrReader(result.Attributes!.attr_vals!.Value!);
            List<int> ids = Nfs41AttributeEncoder.GetRequestedAttributeIds(fattr4_suppattr_exclcreat.ReadFrom(reader).Value);
            Expect(ids.Contains((int)Nfs41Constants.FATTR4_MODE) && ids.Contains((int)Nfs41Constants.FATTR4_SIZE), "mode and size must be exclusive-create settable.");
            Expect(ids.Contains((int)Nfs41Constants.FATTR4_OWNER) && ids.Contains((int)Nfs41Constants.FATTR4_OWNER_GROUP), "owner and owner_group must be exclusive-create settable with an id mapper.");
            Expect(!ids.Contains((int)Nfs41Constants.FATTR4_TIME_ACCESS_SET) && !ids.Contains((int)Nfs41Constants.FATTR4_TIME_MODIFY_SET), "time_*_set must be excluded.");
            Expect(!ids.Contains((int)Nfs41Constants.FATTR4_TYPE), "Read-only attributes must not be listed.");
        }

        private static async Task DirectoryEntryRdattrErrorAsync(CancellationToken cancellationToken)
        {
            Nfs41HostGateway host = new Nfs41HostGateway(new OpenNfsServerBuilder()
                .UseFileSystem(CreateFileSystem())
                .UseIdMapper(new ThrowingNfsIdMapper())
                .AddExport("/export", ExportSource)
                .Build());
            bitmap4 request = Nfs41AttributeEncoder.CreateBitmap(new[] { (int)Nfs41Constants.FATTR4_RDATTR_ERROR, (int)Nfs41Constants.FATTR4_OWNER });
            Nfs41AttributeEncodeResult result = await Nfs41AttributeEncoder.EncodeDirectoryEntryAsync(host, CreateFileHandle(), request, CreateOptions(), cancellationToken).ConfigureAwait(false);
            Expect(result.Status == nfsstat4.NFS4_OK && result.Attributes is not null, "The entry must still be returned.");
            List<int> ids = Nfs41AttributeEncoder.GetRequestedAttributeIds(result.Attributes!.attrmask);
            Expect(ids.Count == 1 && ids[0] == (int)Nfs41Constants.FATTR4_RDATTR_ERROR, "Only rdattr_error must be returned.");
            XdrReader reader = new XdrReader(result.Attributes.attr_vals!.Value!);
            Expect(fattr4_rdattr_error.ReadFrom(reader).Value == nfsstat4.NFS4ERR_IO, "rdattr_error must carry NFS4ERR_IO.");

            Nfs41AttributeEncodeResult withoutRdattr = await Nfs41AttributeEncoder.EncodeDirectoryEntryAsync(
                host,
                CreateFileHandle(),
                Nfs41AttributeEncoder.CreateBitmap(new[] { (int)Nfs41Constants.FATTR4_OWNER }),
                CreateOptions(),
                cancellationToken).ConfigureAwait(false);
            Expect(withoutRdattr.Status == nfsstat4.NFS4ERR_IO && withoutRdattr.Attributes is null, "Without rdattr_error the failure must be returned as the status.");
        }

        private static Task DecoderValuesAsync(CancellationToken cancellationToken)
        {
            XdrWriter writer = new XdrWriter();
            new fattr4_size { Value = 4096UL }.WriteTo(writer);
            new fattr4_mode { Value = new mode4 { Value = 0x1EDU } }.WriteTo(writer);
            new fattr4_time_modify_set
            {
                Value = new settime4 { set_it = time_how4.SET_TO_CLIENT_TIME4, time = new nfstime4 { seconds = 1_000_000L, nseconds = 500U } },
            }.WriteTo(writer);
            fattr4 attributes = CreateFattr(writer, (int)Nfs41Constants.FATTR4_SIZE, (int)Nfs41Constants.FATTR4_MODE, (int)Nfs41Constants.FATTR4_TIME_MODIFY_SET);

            bool decoded = Nfs41AttributeDecoder.TryDecodeSettable(attributes, CreateCapabilities(withMutation: true, withIdMapper: false), null, out Nfs41SetAttributeUpdate? update, out nfsstat4 status);
            Expect(decoded && status == nfsstat4.NFS4_OK && update is not null, "Expected a successful decode, got " + status);
            Expect(update!.Size == 4096UL && update.Mode == 0x1EDU, "Size and mode must decode.");
            Expect(update.ModificationTimeUtc == DateTimeOffset.FromUnixTimeSeconds(1_000_000L).AddTicks(5), "The client time must decode.");
            Expect(update.HasAttributeMutation && !update.HasIdentityUpdate && !update.HasAclUpdate, "Only attribute mutation must be flagged.");
            Expect(update.AttributeIds.Count == 3 && update.AttributeIds[0] == 4 && update.AttributeIds[2] == 54, "Attribute ids must be ascending.");
            return Task.CompletedTask;
        }

        private static Task DecoderBadXdrAsync(CancellationToken cancellationToken)
        {
            fattr4 attributes = new fattr4
            {
                attrmask = Nfs41AttributeEncoder.CreateBitmap(new[] { (int)Nfs41Constants.FATTR4_SIZE }),
                attr_vals = new attrlist4 { Value = new byte[] { 0, 0, 0, 1 } },
            };
            ExpectDecodeFailure(attributes, CreateCapabilities(withMutation: true, withIdMapper: false), null, nfsstat4.NFS4ERR_BADXDR);

            XdrWriter writer = new XdrWriter();
            new fattr4_size { Value = 1UL }.WriteTo(writer);
            writer.WriteUInt32(7U);
            ExpectDecodeFailure(CreateFattr(writer, (int)Nfs41Constants.FATTR4_SIZE), CreateCapabilities(withMutation: true, withIdMapper: false), null, nfsstat4.NFS4ERR_BADXDR);
            return Task.CompletedTask;
        }

        private static Task DecoderReadOnlyInvalAsync(CancellationToken cancellationToken)
        {
            XdrWriter writer = new XdrWriter();
            new fattr4_type { Value = nfs_ftype4.NF4REG }.WriteTo(writer);
            ExpectDecodeFailure(CreateFattr(writer, (int)Nfs41Constants.FATTR4_TYPE), CreateCapabilities(withMutation: true, withIdMapper: false), null, nfsstat4.NFS4ERR_INVAL);
            return Task.CompletedTask;
        }

        private static Task DecoderUnsupportedAsync(CancellationToken cancellationToken)
        {
            XdrWriter writer = new XdrWriter();
            new fattr4_owner { Value = new utf8str_mixed { Value = new utf8string { Value = new byte[] { 0x61 } } } }.WriteTo(writer);
            ExpectDecodeFailure(CreateFattr(writer, (int)Nfs41Constants.FATTR4_OWNER), CreateCapabilities(withMutation: true, withIdMapper: false), null, nfsstat4.NFS4ERR_ATTRNOTSUPP);
            return Task.CompletedTask;
        }

        private static Task DecoderBadNanosecondsAsync(CancellationToken cancellationToken)
        {
            XdrWriter writer = new XdrWriter();
            new fattr4_time_access_set
            {
                Value = new settime4 { set_it = time_how4.SET_TO_CLIENT_TIME4, time = new nfstime4 { seconds = 1L, nseconds = 1_000_000_000U } },
            }.WriteTo(writer);
            ExpectDecodeFailure(CreateFattr(writer, (int)Nfs41Constants.FATTR4_TIME_ACCESS_SET), CreateCapabilities(withMutation: true, withIdMapper: false), null, nfsstat4.NFS4ERR_INVAL);
            return Task.CompletedTask;
        }

        private static Task DecoderExclusiveRestrictedAsync(CancellationToken cancellationToken)
        {
            NfsServerCapabilities capabilities = CreateCapabilities(withMutation: true, withIdMapper: false);
            XdrWriter writer = new XdrWriter();
            new fattr4_time_modify_set { Value = new settime4 { set_it = time_how4.SET_TO_SERVER_TIME4 } }.WriteTo(writer);
            ExpectDecodeFailure(
                CreateFattr(writer, (int)Nfs41Constants.FATTR4_TIME_MODIFY_SET),
                capabilities,
                Nfs41AttributeEncoder.GetExclusiveCreateAttributeIds(capabilities),
                nfsstat4.NFS4ERR_INVAL);

            XdrWriter modeWriter = new XdrWriter();
            new fattr4_mode { Value = new mode4 { Value = 0x180U } }.WriteTo(modeWriter);
            bool decoded = Nfs41AttributeDecoder.TryDecodeSettable(
                CreateFattr(modeWriter, (int)Nfs41Constants.FATTR4_MODE),
                capabilities,
                Nfs41AttributeEncoder.GetExclusiveCreateAttributeIds(capabilities),
                out Nfs41SetAttributeUpdate? update,
                out nfsstat4 status);
            Expect(decoded && status == nfsstat4.NFS4_OK && update!.Mode == 0x180U, "mode must be accepted in EXCLUSIVE4_1 cva_attrs.");
            return Task.CompletedTask;
        }

        private static Task DecoderEmptyMaskAsync(CancellationToken cancellationToken)
        {
            fattr4 attributes = new fattr4
            {
                attrmask = new bitmap4 { Value = Array.Empty<uint>() },
                attr_vals = new attrlist4 { Value = Array.Empty<byte>() },
            };
            bool decoded = Nfs41AttributeDecoder.TryDecodeSettable(attributes, CreateCapabilities(withMutation: false, withIdMapper: false), null, out Nfs41SetAttributeUpdate? update, out nfsstat4 status);
            Expect(decoded && status == nfsstat4.NFS4_OK && update is not null && update.IsEmpty, "An empty mask must decode to an empty update.");
            return Task.CompletedTask;
        }

        private static async Task VerifySameAndNotSameAsync(CancellationToken cancellationToken)
        {
            Nfs41HostGateway host = CreateHost(withMutation: false, withIdMapper: false);
            Nfs41ResolvedHandle handle = CreateFileHandle();

            XdrWriter ordered = new XdrWriter();
            new fattr4_type { Value = nfs_ftype4.NF4REG }.WriteTo(ordered);
            new fattr4_size { Value = 11UL }.WriteTo(ordered);
            fattr4 matching = CreateFattr(ordered, (int)Nfs41Constants.FATTR4_TYPE, (int)Nfs41Constants.FATTR4_SIZE);

            XdrWriter different = new XdrWriter();
            new fattr4_size { Value = 12UL }.WriteTo(different);
            fattr4 mismatching = CreateFattr(different, (int)Nfs41Constants.FATTR4_SIZE);

            ExpectStatus(await Nfs41AttributeVerifier.VerifyAsync(host, handle, matching, CreateOptions(), true, cancellationToken).ConfigureAwait(false), nfsstat4.NFS4_OK, "VERIFY match");
            ExpectStatus(await Nfs41AttributeVerifier.VerifyAsync(host, handle, mismatching, CreateOptions(), true, cancellationToken).ConfigureAwait(false), nfsstat4.NFS4ERR_NOT_SAME, "VERIFY mismatch");
            ExpectStatus(await Nfs41AttributeVerifier.VerifyAsync(host, handle, matching, CreateOptions(), false, cancellationToken).ConfigureAwait(false), nfsstat4.NFS4ERR_SAME, "NVERIFY match");
            ExpectStatus(await Nfs41AttributeVerifier.VerifyAsync(host, handle, mismatching, CreateOptions(), false, cancellationToken).ConfigureAwait(false), nfsstat4.NFS4_OK, "NVERIFY mismatch");

            // supported_attrs sent with a trailing zero bitmap word must still compare equal.
            int[] supported = Nfs41AttributeEncoder.GetSupportedAttributeIds(host.Capabilities);
            bitmap4 canonical = Nfs41AttributeEncoder.CreateBitmap(supported);
            uint[] padded = new uint[canonical.Value!.Length + 1];
            Array.Copy(canonical.Value, padded, canonical.Value.Length);
            XdrWriter paddedWriter = new XdrWriter();
            new fattr4_supported_attrs { Value = new bitmap4 { Value = padded } }.WriteTo(paddedWriter);
            ExpectStatus(
                await Nfs41AttributeVerifier.VerifyAsync(host, handle, CreateFattr(paddedWriter, (int)Nfs41Constants.FATTR4_SUPPORTED_ATTRS), CreateOptions(), true, cancellationToken).ConfigureAwait(false),
                nfsstat4.NFS4_OK,
                "VERIFY supported_attrs with padding");

            XdrWriter truncated = new XdrWriter();
            truncated.WriteUInt32(0U);
            ExpectStatus(
                await Nfs41AttributeVerifier.VerifyAsync(host, handle, CreateFattr(truncated, (int)Nfs41Constants.FATTR4_SIZE), CreateOptions(), true, cancellationToken).ConfigureAwait(false),
                nfsstat4.NFS4ERR_BADXDR,
                "VERIFY truncated");
        }

        private static async Task VerifyRdattrErrorInvalAsync(CancellationToken cancellationToken)
        {
            Nfs41HostGateway host = CreateHost(withMutation: true, withIdMapper: false);
            XdrWriter writer = new XdrWriter();
            new fattr4_rdattr_error { Value = nfsstat4.NFS4_OK }.WriteTo(writer);
            ExpectStatus(
                await Nfs41AttributeVerifier.VerifyAsync(host, CreateFileHandle(), CreateFattr(writer, (int)Nfs41Constants.FATTR4_RDATTR_ERROR), CreateOptions(), true, cancellationToken).ConfigureAwait(false),
                nfsstat4.NFS4ERR_INVAL,
                "VERIFY rdattr_error");

            XdrWriter writeOnly = new XdrWriter();
            new fattr4_time_access_set { Value = new settime4 { set_it = time_how4.SET_TO_SERVER_TIME4 } }.WriteTo(writeOnly);
            ExpectStatus(
                await Nfs41AttributeVerifier.VerifyAsync(host, CreateFileHandle(), CreateFattr(writeOnly, (int)Nfs41Constants.FATTR4_TIME_ACCESS_SET), CreateOptions(), false, cancellationToken).ConfigureAwait(false),
                nfsstat4.NFS4ERR_INVAL,
                "NVERIFY time_access_set");
        }

        private static async Task VerifyUnsupportedAsync(CancellationToken cancellationToken)
        {
            Nfs41HostGateway host = CreateHost(withMutation: false, withIdMapper: false);
            XdrWriter writer = new XdrWriter();
            new fattr4_owner { Value = new utf8str_mixed { Value = new utf8string { Value = new byte[] { 0x61 } } } }.WriteTo(writer);
            ExpectStatus(
                await Nfs41AttributeVerifier.VerifyAsync(host, CreateFileHandle(), CreateFattr(writer, (int)Nfs41Constants.FATTR4_OWNER), CreateOptions(), true, cancellationToken).ConfigureAwait(false),
                nfsstat4.NFS4ERR_ATTRNOTSUPP,
                "VERIFY owner without id mapper");
        }

        private static void ExpectDecodeFailure(fattr4 attributes, NfsServerCapabilities capabilities, IReadOnlyCollection<int>? allowed, nfsstat4 expected)
        {
            bool decoded = Nfs41AttributeDecoder.TryDecodeSettable(attributes, capabilities, allowed, out Nfs41SetAttributeUpdate? update, out nfsstat4 status);
            Expect(!decoded && update is null && status == expected, "Expected " + expected + ", got " + status);
        }

        private static void ExpectStatus(nfsstat4 actual, nfsstat4 expected, string context)
        {
            Expect(actual == expected, context + ": expected " + expected + ", got " + actual);
        }

        private static void Expect(bool condition, string message)
        {
            if (!condition)
            {
                throw new InvalidOperationException(message);
            }
        }

        private static fattr4 CreateFattr(XdrWriter writer, params int[] attributeIds)
        {
            return new fattr4
            {
                attrmask = Nfs41AttributeEncoder.CreateBitmap(attributeIds),
                attr_vals = new attrlist4 { Value = writer.ToArray() },
            };
        }

        private static Nfs41AttributeOptions CreateOptions()
        {
            return new Nfs41AttributeOptions(90U, 1048576U, 1048576U);
        }

        private static Nfs41ResolvedHandle CreateFileHandle()
        {
            return new Nfs41ResolvedHandle(
                new OpenNfsExportDefinition("/export", ExportSource),
                new NfsFileHandle(new byte[] { 1, 2, 3, 4 }),
                new NfsFileHandleTarget("/export", FileSource),
                new NfsPathInfo(
                    FileSource,
                    NfsPathKind.File,
                    11UL,
                    DateTimeOffset.FromUnixTimeSeconds(100L),
                    DateTimeOffset.FromUnixTimeSeconds(200L),
                    DateTimeOffset.FromUnixTimeSeconds(300L),
                    0x1A4U));
        }

        private static DictionaryNfsFileSystem CreateFileSystem()
        {
            return new DictionaryNfsFileSystem(new Dictionary<string, NfsPathKind>
            {
                [ExportSource] = NfsPathKind.Directory,
                [FileSource] = NfsPathKind.File,
            });
        }

        private static Nfs41HostGateway CreateHost(bool withMutation, bool withIdMapper)
        {
            OpenNfsServerBuilder builder = new OpenNfsServerBuilder().AddExport("/export", ExportSource);
            if (withMutation)
            {
                CapabilityAwareDictionaryNfsFileSystem fileSystem = new CapabilityAwareDictionaryNfsFileSystem(new Dictionary<string, NfsPathKind>
                {
                    [ExportSource] = NfsPathKind.Directory,
                    [FileSource] = NfsPathKind.File,
                });
                builder.UseFileSystem(fileSystem).UseAttributeMutation(new DictionaryNfsAttributeMutation(fileSystem));
            }
            else
            {
                builder.UseFileSystem(CreateFileSystem());
            }

            if (withIdMapper)
            {
                builder.UseIdMapper(new TestNfsIdMapper());
            }

            return new Nfs41HostGateway(builder.Build());
        }

        private static NfsServerCapabilities CreateCapabilities(bool withMutation, bool withIdMapper)
        {
            return CreateHost(withMutation, withIdMapper).Capabilities;
        }
    }
}
