namespace OpenNFS.Server.Internal.V41
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V41.Generated;
    using OpenNFS.Rpc.Xdr;
    using OpenNFS.Server.Responses;

    /// <summary>
    /// Encodes NFSv4.1 file attributes (RFC 8881 Section 5) for GETATTR, READDIR, and VERIFY/NVERIFY.
    /// </summary>
    internal static class Nfs41AttributeEncoder
    {
        private const string OpaqueFileSystemIdSeed = "opennfs-opaque-identity";

        /// <summary>RFC 7862 Section 12.2.1: clone_blksize, the CLONE alignment (NFSv4.2 only).</summary>
        internal const int CloneBlockSizeAttributeId = 77;

        /// <summary>RFC 7862 Section 12.2.2: space_freed, the space a REMOVE of the object would free (NFSv4.2 only).</summary>
        internal const int SpaceFreedAttributeId = 78;

        /// <summary>RFC 7862 Section 12.2.3: change_attr_type, how the change attribute behaves (NFSv4.2 only).</summary>
        internal const int ChangeAttributeTypeAttributeId = 79;

        /// <summary>RFC 7862 Section 12.2.3: NFS4_CHANGE_TYPE_IS_UNDEFINED, no promise beyond RFC 8881 Section 5.8.1.4.</summary>
        internal const uint ChangeTypeIsUndefined = 4U;

        private const uint MaximumLinkCount = 1024U;
        private const uint MaximumNameLength = 255U;

        private static readonly int[] _BaseSupportedAttributeIds = new[]
        {
            (int)Nfs41Constants.FATTR4_SUPPORTED_ATTRS,
            (int)Nfs41Constants.FATTR4_TYPE,
            (int)Nfs41Constants.FATTR4_FH_EXPIRE_TYPE,
            (int)Nfs41Constants.FATTR4_CHANGE,
            (int)Nfs41Constants.FATTR4_SIZE,
            (int)Nfs41Constants.FATTR4_LINK_SUPPORT,
            (int)Nfs41Constants.FATTR4_SYMLINK_SUPPORT,
            (int)Nfs41Constants.FATTR4_NAMED_ATTR,
            (int)Nfs41Constants.FATTR4_FSID,
            (int)Nfs41Constants.FATTR4_UNIQUE_HANDLES,
            (int)Nfs41Constants.FATTR4_LEASE_TIME,
            (int)Nfs41Constants.FATTR4_RDATTR_ERROR,
            (int)Nfs41Constants.FATTR4_ACLSUPPORT,
            (int)Nfs41Constants.FATTR4_CASE_INSENSITIVE,
            (int)Nfs41Constants.FATTR4_CASE_PRESERVING,
            (int)Nfs41Constants.FATTR4_CHOWN_RESTRICTED,
            (int)Nfs41Constants.FATTR4_FILEHANDLE,
            (int)Nfs41Constants.FATTR4_FILEID,
            (int)Nfs41Constants.FATTR4_FILES_AVAIL,
            (int)Nfs41Constants.FATTR4_FILES_FREE,
            (int)Nfs41Constants.FATTR4_FILES_TOTAL,
            (int)Nfs41Constants.FATTR4_HOMOGENEOUS,
            (int)Nfs41Constants.FATTR4_MAXFILESIZE,
            (int)Nfs41Constants.FATTR4_MAXLINK,
            (int)Nfs41Constants.FATTR4_MAXNAME,
            (int)Nfs41Constants.FATTR4_MAXREAD,
            (int)Nfs41Constants.FATTR4_MAXWRITE,
            (int)Nfs41Constants.FATTR4_MODE,
            (int)Nfs41Constants.FATTR4_NO_TRUNC,
            (int)Nfs41Constants.FATTR4_NUMLINKS,
            (int)Nfs41Constants.FATTR4_RAWDEV,
            (int)Nfs41Constants.FATTR4_SPACE_AVAIL,
            (int)Nfs41Constants.FATTR4_SPACE_FREE,
            (int)Nfs41Constants.FATTR4_SPACE_TOTAL,
            (int)Nfs41Constants.FATTR4_SPACE_USED,
            (int)Nfs41Constants.FATTR4_TIME_ACCESS,
            (int)Nfs41Constants.FATTR4_TIME_DELTA,
            (int)Nfs41Constants.FATTR4_TIME_METADATA,
            (int)Nfs41Constants.FATTR4_TIME_MODIFY,
            (int)Nfs41Constants.FATTR4_MOUNTED_ON_FILEID,
            (int)Nfs41Constants.FATTR4_SUPPATTR_EXCLCREAT,
        };

        private static readonly nfstime4 _DefaultTimeDelta = new nfstime4
        {
            seconds = 0L,
            nseconds = 1U,
        };

        internal static int[] GetSupportedAttributeIds(NfsServerCapabilities capabilities)
        {
            return GetSupportedAttributeIds(capabilities, 1U);
        }

        /// <summary>
        /// The attributes supported_attrs reports for a COMPOUND of the given minor version. Minor version 2 adds the RFC 7862
        /// Section 12.2 attributes the server can answer truthfully: space_freed and change_attr_type always, clone_blksize only
        /// when the host implements CLONE. sec_label (Labeled NFS, RFC 7862 Section 9) is not offered.
        /// </summary>
        internal static int[] GetSupportedAttributeIds(NfsServerCapabilities capabilities, uint minorVersion)
        {
            ArgumentNullException.ThrowIfNull(capabilities);

            SortedSet<int> ids = new SortedSet<int>(_BaseSupportedAttributeIds);
            if (minorVersion >= 2U)
            {
                ids.Add(SpaceFreedAttributeId);
                ids.Add(ChangeAttributeTypeAttributeId);
                if (capabilities.CopyClone is not null)
                {
                    ids.Add(CloneBlockSizeAttributeId);
                }
            }

            if (capabilities.Acls is not null)
            {
                ids.Add((int)Nfs41Constants.FATTR4_ACL);
            }

            if (capabilities.IdMapper is not null)
            {
                ids.Add((int)Nfs41Constants.FATTR4_OWNER);
                ids.Add((int)Nfs41Constants.FATTR4_OWNER_GROUP);
            }

            if (capabilities.AttributeMutation is not null)
            {
                ids.Add((int)Nfs41Constants.FATTR4_TIME_ACCESS_SET);
                ids.Add((int)Nfs41Constants.FATTR4_TIME_MODIFY_SET);
            }

            int[] result = new int[ids.Count];
            ids.CopyTo(result);
            return result;
        }

        internal static int[] GetSettableAttributeIds(NfsServerCapabilities capabilities)
        {
            ArgumentNullException.ThrowIfNull(capabilities);

            SortedSet<int> ids = new SortedSet<int>();
            if (capabilities.AttributeMutation is not null)
            {
                ids.Add((int)Nfs41Constants.FATTR4_SIZE);
                ids.Add((int)Nfs41Constants.FATTR4_MODE);
                ids.Add((int)Nfs41Constants.FATTR4_TIME_ACCESS_SET);
                ids.Add((int)Nfs41Constants.FATTR4_TIME_MODIFY_SET);
            }

            if (capabilities.Acls is not null)
            {
                ids.Add((int)Nfs41Constants.FATTR4_ACL);
            }

            if (capabilities.IdMapper is not null)
            {
                ids.Add((int)Nfs41Constants.FATTR4_OWNER);
                ids.Add((int)Nfs41Constants.FATTR4_OWNER_GROUP);
            }

            int[] result = new int[ids.Count];
            ids.CopyTo(result);
            return result;
        }

        /// <summary>
        /// The attributes a client may set in EXCLUSIVE4_1 cva_attrs (RFC 8881 5.8.1.14): the settable set
        /// minus time_access_set and time_modify_set, which the server may use to hold the create verifier.
        /// </summary>
        internal static int[] GetExclusiveCreateAttributeIds(NfsServerCapabilities capabilities)
        {
            return GetExclusiveCreateAttributeIds(capabilities, 1U);
        }

        /// <summary>
        /// The EXCLUSIVE4_1 create attributes for a COMPOUND of the given minor version; minor version 2 adds no settable
        /// attribute, so the set is the same.
        /// </summary>
        internal static int[] GetExclusiveCreateAttributeIds(NfsServerCapabilities capabilities, uint minorVersion)
        {
            _ = minorVersion;
            int[] settable = GetSettableAttributeIds(capabilities);
            List<int> result = new List<int>(settable.Length);
            for (int index = 0; index < settable.Length; index++)
            {
                if (!IsWriteOnlyAttribute(settable[index]))
                {
                    result.Add(settable[index]);
                }
            }

            return result.ToArray();
        }

        internal static bitmap4 CreateBitmap(IEnumerable<int> attributeIds)
        {
            ArgumentNullException.ThrowIfNull(attributeIds);

            int highestAttributeId = -1;
            foreach (int attributeId in attributeIds)
            {
                if (attributeId < 0)
                {
                    throw new ArgumentOutOfRangeException(nameof(attributeIds), attributeId, "NFSv4 attribute identifiers must be non-negative.");
                }

                highestAttributeId = Math.Max(highestAttributeId, attributeId);
            }

            if (highestAttributeId < 0)
            {
                return new bitmap4 { Value = Array.Empty<uint>() };
            }

            uint[] words = new uint[(highestAttributeId / 32) + 1];
            foreach (int attributeId in attributeIds)
            {
                words[attributeId / 32] |= 1U << (attributeId % 32);
            }

            return new bitmap4 { Value = words };
        }

        internal static List<int> GetRequestedAttributeIds(bitmap4? bitmap)
        {
            List<int> attributeIds = new List<int>();
            uint[] words = bitmap?.Value ?? Array.Empty<uint>();

            for (int wordIndex = 0; wordIndex < words.Length; wordIndex++)
            {
                uint word = words[wordIndex];
                for (int bitIndex = 0; bitIndex < 32; bitIndex++)
                {
                    if ((word & (1U << bitIndex)) != 0)
                    {
                        attributeIds.Add((wordIndex * 32) + bitIndex);
                    }
                }
            }

            return attributeIds;
        }

        internal static bool IsWriteOnlyAttribute(int attributeId)
        {
            return attributeId == (int)Nfs41Constants.FATTR4_TIME_ACCESS_SET
                || attributeId == (int)Nfs41Constants.FATTR4_TIME_MODIFY_SET;
        }

        internal static async Task<Nfs41AttributeEncodeResult> EncodeAsync(
            Nfs41HostGateway host,
            Nfs41ResolvedHandle handle,
            bitmap4? requested,
            Nfs41AttributeOptions options,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(host);
            ArgumentNullException.ThrowIfNull(handle);
            ArgumentNullException.ThrowIfNull(options);
            cancellationToken.ThrowIfCancellationRequested();

            List<int> requestedIds = GetRequestedAttributeIds(requested);
            for (int index = 0; index < requestedIds.Count; index++)
            {
                // RFC 8881 18.7.3: requesting a write-only attribute in GETATTR is NFS4ERR_INVAL.
                if (IsWriteOnlyAttribute(requestedIds[index]))
                {
                    return new Nfs41AttributeEncodeResult(null, nfsstat4.NFS4ERR_INVAL);
                }
            }

            int[] supportedIds = GetSupportedAttributeIds(host.Capabilities, options.MinorVersion);
            HashSet<int> supportedSet = new HashSet<int>(supportedIds);
            List<int> encodedIds = new List<int>(requestedIds.Count);
            for (int index = 0; index < requestedIds.Count; index++)
            {
                // RFC 8881 18.7.3: unsupported attributes are omitted from the reply mask, not an error.
                if (supportedSet.Contains(requestedIds[index]))
                {
                    encodedIds.Add(requestedIds[index]);
                }
            }

            Nfs41AttributeSources sources = await LoadSourcesAsync(host, handle, encodedIds, cancellationToken).ConfigureAwait(false);

            XdrWriter writer = new XdrWriter();
            for (int index = 0; index < encodedIds.Count; index++)
            {
                WriteAttributeValue(writer, encodedIds[index], handle, host.Capabilities, options, sources);
            }

            return new Nfs41AttributeEncodeResult(
                new fattr4
                {
                    attrmask = CreateBitmap(encodedIds),
                    attr_vals = new attrlist4 { Value = writer.ToArray() },
                },
                nfsstat4.NFS4_OK);
        }

        internal static async Task<Nfs41AttributeEncodeResult> EncodeDirectoryEntryAsync(
            Nfs41HostGateway host,
            Nfs41ResolvedHandle handle,
            bitmap4? requested,
            Nfs41AttributeOptions options,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(host);
            ArgumentNullException.ThrowIfNull(handle);
            ArgumentNullException.ThrowIfNull(options);

            nfsstat4 failure;
            try
            {
                return await EncodeAsync(host, handle, requested, options, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (UnauthorizedAccessException)
            {
                failure = nfsstat4.NFS4ERR_ACCESS;
            }
            catch (FileNotFoundException)
            {
                failure = nfsstat4.NFS4ERR_NOENT;
            }
            catch (DirectoryNotFoundException)
            {
                failure = nfsstat4.NFS4ERR_NOENT;
            }
            catch (IOException)
            {
                failure = nfsstat4.NFS4ERR_IO;
            }
            catch (NotSupportedException)
            {
                failure = nfsstat4.NFS4ERR_SERVERFAULT;
            }
            catch (InvalidOperationException)
            {
                failure = nfsstat4.NFS4ERR_SERVERFAULT;
            }

            List<int> requestedIds = GetRequestedAttributeIds(requested);
            if (!requestedIds.Contains((int)Nfs41Constants.FATTR4_RDATTR_ERROR))
            {
                return new Nfs41AttributeEncodeResult(null, failure);
            }

            // RFC 8881 5.8.1.12: with rdattr_error requested, the entry carries only the error.
            XdrWriter writer = new XdrWriter();
            new fattr4_rdattr_error { Value = failure }.WriteTo(writer);
            return new Nfs41AttributeEncodeResult(
                new fattr4
                {
                    attrmask = CreateBitmap(new[] { (int)Nfs41Constants.FATTR4_RDATTR_ERROR }),
                    attr_vals = new attrlist4 { Value = writer.ToArray() },
                },
                nfsstat4.NFS4_OK);
        }

        internal static async Task<Nfs41AttributeSources> LoadSourcesAsync(
            Nfs41HostGateway host,
            Nfs41ResolvedHandle handle,
            IReadOnlyList<int> attributeIds,
            CancellationToken cancellationToken)
        {
            bool needsIdentity = false;
            bool needsAcl = false;
            bool needsSpace = false;
            for (int index = 0; index < attributeIds.Count; index++)
            {
                int attributeId = attributeIds[index];
                if (attributeId == (int)Nfs41Constants.FATTR4_OWNER || attributeId == (int)Nfs41Constants.FATTR4_OWNER_GROUP)
                {
                    needsIdentity = true;
                }
                else if (attributeId == (int)Nfs41Constants.FATTR4_ACL || attributeId == (int)Nfs41Constants.FATTR4_ACLSUPPORT)
                {
                    needsAcl = true;
                }
                else if (IsSpaceAttribute(attributeId))
                {
                    needsSpace = true;
                }
            }

            NfsGetIdentityResponse? identity = null;
            if (needsIdentity && host.Capabilities.IdMapper is not null)
            {
                identity = await host.GetIdentityAsync(handle.Target.SourcePath, handle.PathInfo.Kind, cancellationToken).ConfigureAwait(false);
            }

            NfsGetAclResponse? acl = null;
            if (needsAcl && host.Capabilities.Acls is not null)
            {
                acl = await host.GetAclAsync(handle.Target.SourcePath, handle.PathInfo.Kind, cancellationToken).ConfigureAwait(false);
            }

            NfsGetSpaceResponse? hostSpace = needsSpace
                ? await NfsHostExtensionCalls.GetSpaceAsync(host.Settings, handle.Target, cancellationToken).ConfigureAwait(false)
                : null;
            if (hostSpace is not null)
            {
                return new Nfs41AttributeSources(identity, acl, new Nfs41SpaceInfo(hostSpace));
            }

            // Opaque source identifiers are not paths, so there is no local volume to measure.
            Nfs41SpaceInfo space = needsSpace && !handle.OpaqueIdentity ? Nfs41SpaceInfo.ForPath(handle.Target.SourcePath) : new Nfs41SpaceInfo(0UL, 0UL);
            return new Nfs41AttributeSources(identity, acl, space);
        }

        internal static void WriteAttributeValue(
            XdrWriter writer,
            int attributeId,
            Nfs41ResolvedHandle handle,
            NfsServerCapabilities capabilities,
            Nfs41AttributeOptions options,
            Nfs41AttributeSources sources)
        {
            NfsPathInfo pathInfo = handle.PathInfo;
            switch (attributeId)
            {
                case (int)Nfs41Constants.FATTR4_SUPPORTED_ATTRS:
                    new fattr4_supported_attrs { Value = CreateBitmap(GetSupportedAttributeIds(capabilities, options.MinorVersion)) }.WriteTo(writer);
                    break;
                case (int)Nfs41Constants.FATTR4_TYPE:
                    new fattr4_type { Value = MapPathKind(pathInfo) }.WriteTo(writer);
                    break;
                case (int)Nfs41Constants.FATTR4_FH_EXPIRE_TYPE:
                    // RFC 8881 5.8.1.3 and 4.2.3: FH4_PERSISTENT only when the handle provider keeps handles for the
                    // object's lifetime; otherwise FH4_VOLATILE_ANY.
                    new fattr4_fh_expire_type { Value = options.PersistentHandles ? (uint)Nfs41Constants.FH4_PERSISTENT : (uint)Nfs41Constants.FH4_VOLATILE_ANY }.WriteTo(writer);
                    break;
                case (int)Nfs41Constants.FATTR4_CHANGE:
                    new fattr4_change { Value = new changeid4 { Value = CreateChangeId(pathInfo) } }.WriteTo(writer);
                    break;
                case (int)Nfs41Constants.FATTR4_SIZE:
                    new fattr4_size { Value = pathInfo.Length }.WriteTo(writer);
                    break;
                case (int)Nfs41Constants.FATTR4_LINK_SUPPORT:
                    new fattr4_link_support { Value = true }.WriteTo(writer);
                    break;
                case (int)Nfs41Constants.FATTR4_SYMLINK_SUPPORT:
                    new fattr4_symlink_support { Value = true }.WriteTo(writer);
                    break;
                case (int)Nfs41Constants.FATTR4_NAMED_ATTR:
                    new fattr4_named_attr { Value = false }.WriteTo(writer);
                    break;
                case (int)Nfs41Constants.FATTR4_FSID:
                    new fattr4_fsid { Value = CreateFileSystemId(handle) }.WriteTo(writer);
                    break;
                case (int)Nfs41Constants.FATTR4_UNIQUE_HANDLES:
                    new fattr4_unique_handles { Value = true }.WriteTo(writer);
                    break;
                case (int)Nfs41Constants.FATTR4_LEASE_TIME:
                    new fattr4_lease_time { Value = new nfs_lease4 { Value = options.LeaseTimeSeconds } }.WriteTo(writer);
                    break;
                case (int)Nfs41Constants.FATTR4_RDATTR_ERROR:
                    new fattr4_rdattr_error { Value = nfsstat4.NFS4_OK }.WriteTo(writer);
                    break;
                case (int)Nfs41Constants.FATTR4_ACL:
                    Nfs41AclCodec.WriteAcl(writer, sources.Acl?.Entries ?? Array.Empty<NfsAclEntry>());
                    break;
                case (int)Nfs41Constants.FATTR4_ACLSUPPORT:
                    Nfs41AclCodec.WriteAclSupport(writer, sources.Acl?.SupportedAcls ?? NfsAclSupport.None);
                    break;
                case (int)Nfs41Constants.FATTR4_CASE_INSENSITIVE:
                    new fattr4_case_insensitive { Value = !OperatingSystem.IsLinux() }.WriteTo(writer);
                    break;
                case (int)Nfs41Constants.FATTR4_CASE_PRESERVING:
                    new fattr4_case_preserving { Value = true }.WriteTo(writer);
                    break;
                case (int)Nfs41Constants.FATTR4_CHOWN_RESTRICTED:
                    new fattr4_chown_restricted { Value = false }.WriteTo(writer);
                    break;
                case (int)Nfs41Constants.FATTR4_FILEHANDLE:
                    new fattr4_filehandle { Value = new nfs_fh4 { Value = handle.FileHandle.ToArray() } }.WriteTo(writer);
                    break;
                case (int)Nfs41Constants.FATTR4_FILEID:
                    new fattr4_fileid { Value = CreateFileId(handle) }.WriteTo(writer);
                    break;
                case (int)Nfs41Constants.FATTR4_FILES_AVAIL:
                    new fattr4_files_avail { Value = sources.Space.AvailableFileSlots }.WriteTo(writer);
                    break;
                case (int)Nfs41Constants.FATTR4_FILES_FREE:
                    new fattr4_files_free { Value = sources.Space.FreeFileSlots }.WriteTo(writer);
                    break;
                case (int)Nfs41Constants.FATTR4_FILES_TOTAL:
                    new fattr4_files_total { Value = sources.Space.TotalFileSlots }.WriteTo(writer);
                    break;
                case (int)Nfs41Constants.FATTR4_HOMOGENEOUS:
                    new fattr4_homogeneous { Value = true }.WriteTo(writer);
                    break;
                case (int)Nfs41Constants.FATTR4_MAXFILESIZE:
                    new fattr4_maxfilesize { Value = ulong.MaxValue }.WriteTo(writer);
                    break;
                case (int)Nfs41Constants.FATTR4_MAXLINK:
                    new fattr4_maxlink { Value = MaximumLinkCount }.WriteTo(writer);
                    break;
                case (int)Nfs41Constants.FATTR4_MAXNAME:
                    new fattr4_maxname { Value = MaximumNameLength }.WriteTo(writer);
                    break;
                case (int)Nfs41Constants.FATTR4_MAXREAD:
                    new fattr4_maxread { Value = options.MaximumReadSize }.WriteTo(writer);
                    break;
                case (int)Nfs41Constants.FATTR4_MAXWRITE:
                    new fattr4_maxwrite { Value = options.MaximumWriteSize }.WriteTo(writer);
                    break;
                case (int)Nfs41Constants.FATTR4_MODE:
                    new fattr4_mode { Value = new mode4 { Value = pathInfo.Mode ?? CreateDefaultMode(pathInfo.Kind) } }.WriteTo(writer);
                    break;
                case (int)Nfs41Constants.FATTR4_NO_TRUNC:
                    new fattr4_no_trunc { Value = true }.WriteTo(writer);
                    break;
                case (int)Nfs41Constants.FATTR4_NUMLINKS:
                    new fattr4_numlinks { Value = pathInfo.LinkCount ?? (pathInfo.Kind == NfsPathKind.Directory ? 2U : 1U) }.WriteTo(writer);
                    break;
                case (int)Nfs41Constants.FATTR4_OWNER:
                    new fattr4_owner { Value = CreateMixedUtf8String(sources.Identity?.Owner, "owner") }.WriteTo(writer);
                    break;
                case (int)Nfs41Constants.FATTR4_OWNER_GROUP:
                    new fattr4_owner_group { Value = CreateMixedUtf8String(sources.Identity?.OwnerGroup, "owner_group") }.WriteTo(writer);
                    break;
                case (int)Nfs41Constants.FATTR4_RAWDEV:
                    new fattr4_rawdev { Value = new specdata4 { specdata1 = 0U, specdata2 = 0U } }.WriteTo(writer);
                    break;
                case (int)Nfs41Constants.FATTR4_SPACE_AVAIL:
                    new fattr4_space_avail { Value = sources.Space.AvailableBytes }.WriteTo(writer);
                    break;
                case (int)Nfs41Constants.FATTR4_SPACE_FREE:
                    new fattr4_space_free { Value = sources.Space.FreeBytes }.WriteTo(writer);
                    break;
                case (int)Nfs41Constants.FATTR4_SPACE_TOTAL:
                    new fattr4_space_total { Value = sources.Space.TotalBytes }.WriteTo(writer);
                    break;
                case (int)Nfs41Constants.FATTR4_SPACE_USED:
                    new fattr4_space_used { Value = pathInfo.Length }.WriteTo(writer);
                    break;
                case (int)Nfs41Constants.FATTR4_TIME_ACCESS:
                    new fattr4_time_access { Value = CreateNfsTime(pathInfo.AccessTimeUtc) }.WriteTo(writer);
                    break;
                case (int)Nfs41Constants.FATTR4_TIME_DELTA:
                    new fattr4_time_delta { Value = _DefaultTimeDelta }.WriteTo(writer);
                    break;
                case (int)Nfs41Constants.FATTR4_TIME_METADATA:
                    new fattr4_time_metadata { Value = CreateNfsTime(pathInfo.ChangeTimeUtc ?? pathInfo.ModificationTimeUtc) }.WriteTo(writer);
                    break;
                case (int)Nfs41Constants.FATTR4_TIME_MODIFY:
                    new fattr4_time_modify { Value = CreateNfsTime(pathInfo.ModificationTimeUtc) }.WriteTo(writer);
                    break;
                case (int)Nfs41Constants.FATTR4_MOUNTED_ON_FILEID:
                    new fattr4_mounted_on_fileid { Value = CreateFileId(handle) }.WriteTo(writer);
                    break;
                case (int)Nfs41Constants.FATTR4_SUPPATTR_EXCLCREAT:
                    new fattr4_suppattr_exclcreat { Value = CreateBitmap(GetExclusiveCreateAttributeIds(capabilities, options.MinorVersion)) }.WriteTo(writer);
                    break;
                case CloneBlockSizeAttributeId:
                    // RFC 7862 Section 12.2.1: the host clones any byte range, so there is no alignment beyond one byte.
                    writer.WriteUInt32(1U);
                    break;
                case SpaceFreedAttributeId:
                    // RFC 7862 Section 12.2.2: removing the object frees the space space_used reports for it.
                    writer.WriteUInt64(pathInfo.Length);
                    break;
                case ChangeAttributeTypeAttributeId:
                    // RFC 7862 Section 12.2.3: the change attribute is derived from ctime and size, which is neither a counter
                    // nor strictly increasing, so the only truthful value is NFS4_CHANGE_TYPE_IS_UNDEFINED.
                    writer.WriteUInt32(ChangeTypeIsUndefined);
                    break;
                default:
                    throw new InvalidOperationException("Attempted to encode unsupported NFSv4.1 attribute id " + attributeId + ".");
            }
        }

        internal static ulong CreateFileId(Nfs41ResolvedHandle handle)
        {
            // The host's own number when it reports one (NfsPathInfo.FileId), so the fileid stays the same across renames.
            if (handle.PathInfo?.FileId is ulong hostFileId)
            {
                return hostFileId;
            }

            string stableKey = handle.Target.StableIdentity is null
                ? handle.Target.SourcePath
                : handle.Target.StableIdentity.Scheme + ":" + handle.Target.StableIdentity.Value;
            return CreateStableHash64(stableKey);
        }

        internal static ulong CreateChangeId(NfsPathInfo pathInfo)
        {
            ArgumentNullException.ThrowIfNull(pathInfo);
            DateTimeOffset changeTimeUtc = pathInfo.ChangeTimeUtc ?? pathInfo.ModificationTimeUtc ?? pathInfo.AccessTimeUtc ?? DateTimeOffset.UnixEpoch;
            return unchecked((ulong)changeTimeUtc.UtcTicks) ^ pathInfo.Length;
        }

        internal static nfstime4 CreateNfsTime(DateTimeOffset? value)
        {
            DateTimeOffset utcValue = (value ?? DateTimeOffset.UnixEpoch).ToUniversalTime();
            long ticksIntoSecond = ((utcValue.UtcTicks % TimeSpan.TicksPerSecond) + TimeSpan.TicksPerSecond) % TimeSpan.TicksPerSecond;
            return new nfstime4
            {
                seconds = utcValue.ToUnixTimeSeconds(),
                nseconds = (uint)(ticksIntoSecond * 100L),
            };
        }

        private static bool IsSpaceAttribute(int attributeId)
        {
            return attributeId == (int)Nfs41Constants.FATTR4_FILES_AVAIL
                || attributeId == (int)Nfs41Constants.FATTR4_FILES_FREE
                || attributeId == (int)Nfs41Constants.FATTR4_FILES_TOTAL
                || attributeId == (int)Nfs41Constants.FATTR4_SPACE_AVAIL
                || attributeId == (int)Nfs41Constants.FATTR4_SPACE_FREE
                || attributeId == (int)Nfs41Constants.FATTR4_SPACE_TOTAL;
        }

        private static fsid4 CreateFileSystemId(Nfs41ResolvedHandle handle)
        {
            // Every object of a host with opaque identifiers shares one file system ID.
            string pathRoot = handle.OpaqueIdentity
                ? OpaqueFileSystemIdSeed
                : Path.GetPathRoot(handle.Target.SourcePath) ?? handle.Target.SourcePath;
            return new fsid4
            {
                major = CreateStableHash64(pathRoot),
                minor = 0UL,
            };
        }

        private static ulong CreateStableHash64(string value)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(value);
            ulong hash = 14695981039346656037UL;
            for (int index = 0; index < bytes.Length; index++)
            {
                hash ^= bytes[index];
                hash *= 1099511628211UL;
            }

            return hash;
        }

        private static uint CreateDefaultMode(NfsPathKind pathKind)
        {
            return pathKind switch
            {
                NfsPathKind.Directory => 0x1EDU,
                NfsPathKind.SymbolicLink => 0x1FFU,
                _ => 0x1A4U,
            };
        }

        private static nfs_ftype4 MapPathKind(NfsPathInfo pathInfo)
        {
            if (pathInfo.Kind == NfsPathKind.Other && pathInfo.SpecialFileKind.HasValue)
            {
                // RFC 8881 5.8.1.2: the type attribute of a named pipe, a socket or a device.
                return pathInfo.SpecialFileKind.Value switch
                {
                    NfsSpecialFileKind.Fifo => nfs_ftype4.NF4FIFO,
                    NfsSpecialFileKind.Socket => nfs_ftype4.NF4SOCK,
                    NfsSpecialFileKind.CharacterDevice => nfs_ftype4.NF4CHR,
                    _ => nfs_ftype4.NF4BLK,
                };
            }

            return pathInfo.Kind switch
            {
                NfsPathKind.Directory => nfs_ftype4.NF4DIR,
                NfsPathKind.File => nfs_ftype4.NF4REG,
                NfsPathKind.SymbolicLink => nfs_ftype4.NF4LNK,
                _ => nfs_ftype4.NF4NAMEDATTR,
            };
        }

        private static utf8str_mixed CreateMixedUtf8String(string? value, string fieldName)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                throw new InvalidOperationException("Attempted to encode the NFSv4.1 " + fieldName + " attribute without a mapped identity string.");
            }

            return new utf8str_mixed
            {
                Value = new utf8string { Value = Encoding.UTF8.GetBytes(value) },
            };
        }
    }
}
