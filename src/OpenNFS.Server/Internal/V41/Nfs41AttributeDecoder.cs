namespace OpenNFS.Server.Internal.V41
{
    using System;
    using System.Collections.Generic;
    using System.Text;
    using OpenNFS.Protocol.V41.Generated;
    using OpenNFS.Rpc.Xdr;

    /// <summary>
    /// Decodes client-supplied NFSv4.1 fattr4 values: settable attributes for SETATTR, CREATE, and OPEN, and
    /// normalized values for VERIFY and NVERIFY.
    /// </summary>
    internal static class Nfs41AttributeDecoder
    {
        private const uint MaximumNanoseconds = 999_999_999U;
        private const uint ModeMask = 0xFFFU;

        private static readonly UTF8Encoding _StrictUtf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

        internal static bool TryDecodeSettable(
            fattr4? attributes,
            NfsServerCapabilities capabilities,
            IReadOnlyCollection<int>? allowedAttributeIds,
            out Nfs41SetAttributeUpdate? update,
            out nfsstat4 status,
            uint minorVersion = 1U)
        {
            ArgumentNullException.ThrowIfNull(capabilities);
            update = null;

            if (attributes?.attrmask is null || attributes.attr_vals?.Value is null)
            {
                status = nfsstat4.NFS4ERR_BADXDR;
                return false;
            }

            List<int> attributeIds = Nfs41AttributeEncoder.GetRequestedAttributeIds(attributes.attrmask);
            HashSet<int> supported = new HashSet<int>(Nfs41AttributeEncoder.GetSupportedAttributeIds(capabilities, minorVersion));
            HashSet<int> settable = new HashSet<int>(Nfs41AttributeEncoder.GetSettableAttributeIds(capabilities));
            HashSet<int>? allowed = allowedAttributeIds is null ? null : new HashSet<int>(allowedAttributeIds);

            // Classify every attribute before decoding values: an attribute that cannot be set means the
            // operation fails as a whole (RFC 8881 18.30.3), so no value needs to be read.
            for (int index = 0; index < attributeIds.Count; index++)
            {
                int attributeId = attributeIds[index];
                if (!settable.Contains(attributeId))
                {
                    status = supported.Contains(attributeId)
                        ? nfsstat4.NFS4ERR_INVAL
                        : nfsstat4.NFS4ERR_ATTRNOTSUPP;
                    return false;
                }

                if (allowed is not null && !allowed.Contains(attributeId))
                {
                    status = nfsstat4.NFS4ERR_INVAL;
                    return false;
                }
            }

            ulong? size = null;
            uint? mode = null;
            DateTimeOffset? accessTimeUtc = null;
            DateTimeOffset? modificationTimeUtc = null;
            string? owner = null;
            string? ownerGroup = null;
            IReadOnlyList<NfsAclEntry>? aclEntries = null;

            try
            {
                XdrReader reader = new XdrReader(attributes.attr_vals.Value);
                for (int index = 0; index < attributeIds.Count; index++)
                {
                    switch (attributeIds[index])
                    {
                        case (int)Nfs41Constants.FATTR4_SIZE:
                            size = fattr4_size.ReadFrom(reader).Value;
                            break;

                        case (int)Nfs41Constants.FATTR4_MODE:
                            mode = (fattr4_mode.ReadFrom(reader).Value?.Value ?? 0U) & ModeMask;
                            break;

                        case (int)Nfs41Constants.FATTR4_TIME_ACCESS_SET:
                            if (!TryReadSetTime(fattr4_time_access_set.ReadFrom(reader).Value, out DateTimeOffset accessTime))
                            {
                                status = nfsstat4.NFS4ERR_INVAL;
                                return false;
                            }

                            accessTimeUtc = accessTime;
                            break;

                        case (int)Nfs41Constants.FATTR4_TIME_MODIFY_SET:
                            if (!TryReadSetTime(fattr4_time_modify_set.ReadFrom(reader).Value, out DateTimeOffset modifyTime))
                            {
                                status = nfsstat4.NFS4ERR_INVAL;
                                return false;
                            }

                            modificationTimeUtc = modifyTime;
                            break;

                        case (int)Nfs41Constants.FATTR4_ACL:
                            aclEntries = Nfs41AclCodec.ReadAclEntries(fattr4_acl.ReadFrom(reader));
                            break;

                        case (int)Nfs41Constants.FATTR4_OWNER:
                            owner = TryReadIdentity(fattr4_owner.ReadFrom(reader).Value?.Value?.Value);
                            if (owner is null)
                            {
                                status = nfsstat4.NFS4ERR_BADOWNER;
                                return false;
                            }

                            break;

                        case (int)Nfs41Constants.FATTR4_OWNER_GROUP:
                            ownerGroup = TryReadIdentity(fattr4_owner_group.ReadFrom(reader).Value?.Value?.Value);
                            if (ownerGroup is null)
                            {
                                status = nfsstat4.NFS4ERR_BADOWNER;
                                return false;
                            }

                            break;

                        default:
                            status = nfsstat4.NFS4ERR_ATTRNOTSUPP;
                            return false;
                    }
                }

                reader.EnsureFullyConsumed();
            }
            catch (DecoderFallbackException)
            {
                status = nfsstat4.NFS4ERR_INVAL;
                return false;
            }
            catch (ArgumentException)
            {
                status = nfsstat4.NFS4ERR_INVAL;
                return false;
            }
            catch (InvalidOperationException)
            {
                status = nfsstat4.NFS4ERR_BADXDR;
                return false;
            }
            catch (XdrDataException)
            {
                status = nfsstat4.NFS4ERR_BADXDR;
                return false;
            }

            update = new Nfs41SetAttributeUpdate(
                size,
                mode,
                accessTimeUtc,
                modificationTimeUtc,
                owner,
                ownerGroup,
                aclEntries,
                attributeIds.AsReadOnly());
            status = nfsstat4.NFS4_OK;
            return true;
        }

        /// <summary>
        /// Reads one client-supplied attribute value and writes it back in canonical form, so values that
        /// differ only in encoding (for example trailing zero bitmap words) compare equal.
        /// </summary>
        internal static void ReencodeValue(XdrReader reader, int attributeId, XdrWriter writer)
        {
            ArgumentNullException.ThrowIfNull(reader);
            ArgumentNullException.ThrowIfNull(writer);

            switch (attributeId)
            {
                case (int)Nfs41Constants.FATTR4_SUPPORTED_ATTRS:
                    new fattr4_supported_attrs { Value = Canonical(fattr4_supported_attrs.ReadFrom(reader).Value) }.WriteTo(writer);
                    break;
                case (int)Nfs41Constants.FATTR4_SUPPATTR_EXCLCREAT:
                    new fattr4_suppattr_exclcreat { Value = Canonical(fattr4_suppattr_exclcreat.ReadFrom(reader).Value) }.WriteTo(writer);
                    break;
                case (int)Nfs41Constants.FATTR4_TYPE:
                    fattr4_type.ReadFrom(reader).WriteTo(writer);
                    break;
                case (int)Nfs41Constants.FATTR4_FH_EXPIRE_TYPE:
                    fattr4_fh_expire_type.ReadFrom(reader).WriteTo(writer);
                    break;
                case (int)Nfs41Constants.FATTR4_CHANGE:
                    fattr4_change.ReadFrom(reader).WriteTo(writer);
                    break;
                case (int)Nfs41Constants.FATTR4_SIZE:
                    fattr4_size.ReadFrom(reader).WriteTo(writer);
                    break;
                case (int)Nfs41Constants.FATTR4_LINK_SUPPORT:
                    fattr4_link_support.ReadFrom(reader).WriteTo(writer);
                    break;
                case (int)Nfs41Constants.FATTR4_SYMLINK_SUPPORT:
                    fattr4_symlink_support.ReadFrom(reader).WriteTo(writer);
                    break;
                case (int)Nfs41Constants.FATTR4_NAMED_ATTR:
                    fattr4_named_attr.ReadFrom(reader).WriteTo(writer);
                    break;
                case (int)Nfs41Constants.FATTR4_FSID:
                    fattr4_fsid.ReadFrom(reader).WriteTo(writer);
                    break;
                case (int)Nfs41Constants.FATTR4_UNIQUE_HANDLES:
                    fattr4_unique_handles.ReadFrom(reader).WriteTo(writer);
                    break;
                case (int)Nfs41Constants.FATTR4_LEASE_TIME:
                    fattr4_lease_time.ReadFrom(reader).WriteTo(writer);
                    break;
                case (int)Nfs41Constants.FATTR4_ACL:
                    fattr4_acl.ReadFrom(reader).WriteTo(writer);
                    break;
                case (int)Nfs41Constants.FATTR4_ACLSUPPORT:
                    fattr4_aclsupport.ReadFrom(reader).WriteTo(writer);
                    break;
                case (int)Nfs41Constants.FATTR4_CASE_INSENSITIVE:
                    fattr4_case_insensitive.ReadFrom(reader).WriteTo(writer);
                    break;
                case (int)Nfs41Constants.FATTR4_CASE_PRESERVING:
                    fattr4_case_preserving.ReadFrom(reader).WriteTo(writer);
                    break;
                case (int)Nfs41Constants.FATTR4_CHOWN_RESTRICTED:
                    fattr4_chown_restricted.ReadFrom(reader).WriteTo(writer);
                    break;
                case (int)Nfs41Constants.FATTR4_FILEHANDLE:
                    fattr4_filehandle.ReadFrom(reader).WriteTo(writer);
                    break;
                case (int)Nfs41Constants.FATTR4_FILEID:
                    fattr4_fileid.ReadFrom(reader).WriteTo(writer);
                    break;
                case (int)Nfs41Constants.FATTR4_FILES_AVAIL:
                    fattr4_files_avail.ReadFrom(reader).WriteTo(writer);
                    break;
                case (int)Nfs41Constants.FATTR4_FILES_FREE:
                    fattr4_files_free.ReadFrom(reader).WriteTo(writer);
                    break;
                case (int)Nfs41Constants.FATTR4_FILES_TOTAL:
                    fattr4_files_total.ReadFrom(reader).WriteTo(writer);
                    break;
                case (int)Nfs41Constants.FATTR4_HOMOGENEOUS:
                    fattr4_homogeneous.ReadFrom(reader).WriteTo(writer);
                    break;
                case (int)Nfs41Constants.FATTR4_MAXFILESIZE:
                    fattr4_maxfilesize.ReadFrom(reader).WriteTo(writer);
                    break;
                case (int)Nfs41Constants.FATTR4_MAXLINK:
                    fattr4_maxlink.ReadFrom(reader).WriteTo(writer);
                    break;
                case (int)Nfs41Constants.FATTR4_MAXNAME:
                    fattr4_maxname.ReadFrom(reader).WriteTo(writer);
                    break;
                case (int)Nfs41Constants.FATTR4_MAXREAD:
                    fattr4_maxread.ReadFrom(reader).WriteTo(writer);
                    break;
                case (int)Nfs41Constants.FATTR4_MAXWRITE:
                    fattr4_maxwrite.ReadFrom(reader).WriteTo(writer);
                    break;
                case (int)Nfs41Constants.FATTR4_MODE:
                    fattr4_mode.ReadFrom(reader).WriteTo(writer);
                    break;
                case (int)Nfs41Constants.FATTR4_NO_TRUNC:
                    fattr4_no_trunc.ReadFrom(reader).WriteTo(writer);
                    break;
                case (int)Nfs41Constants.FATTR4_NUMLINKS:
                    fattr4_numlinks.ReadFrom(reader).WriteTo(writer);
                    break;
                case (int)Nfs41Constants.FATTR4_OWNER:
                    fattr4_owner.ReadFrom(reader).WriteTo(writer);
                    break;
                case (int)Nfs41Constants.FATTR4_OWNER_GROUP:
                    fattr4_owner_group.ReadFrom(reader).WriteTo(writer);
                    break;
                case (int)Nfs41Constants.FATTR4_RAWDEV:
                    fattr4_rawdev.ReadFrom(reader).WriteTo(writer);
                    break;
                case (int)Nfs41Constants.FATTR4_SPACE_AVAIL:
                    fattr4_space_avail.ReadFrom(reader).WriteTo(writer);
                    break;
                case (int)Nfs41Constants.FATTR4_SPACE_FREE:
                    fattr4_space_free.ReadFrom(reader).WriteTo(writer);
                    break;
                case (int)Nfs41Constants.FATTR4_SPACE_TOTAL:
                    fattr4_space_total.ReadFrom(reader).WriteTo(writer);
                    break;
                case (int)Nfs41Constants.FATTR4_SPACE_USED:
                    fattr4_space_used.ReadFrom(reader).WriteTo(writer);
                    break;
                case (int)Nfs41Constants.FATTR4_TIME_ACCESS:
                    fattr4_time_access.ReadFrom(reader).WriteTo(writer);
                    break;
                case (int)Nfs41Constants.FATTR4_TIME_DELTA:
                    fattr4_time_delta.ReadFrom(reader).WriteTo(writer);
                    break;
                case (int)Nfs41Constants.FATTR4_TIME_METADATA:
                    fattr4_time_metadata.ReadFrom(reader).WriteTo(writer);
                    break;
                case (int)Nfs41Constants.FATTR4_TIME_MODIFY:
                    fattr4_time_modify.ReadFrom(reader).WriteTo(writer);
                    break;
                case (int)Nfs41Constants.FATTR4_MOUNTED_ON_FILEID:
                    fattr4_mounted_on_fileid.ReadFrom(reader).WriteTo(writer);
                    break;
                case Nfs41AttributeEncoder.CloneBlockSizeAttributeId:
                case Nfs41AttributeEncoder.ChangeAttributeTypeAttributeId:
                    writer.WriteUInt32(reader.ReadUInt32());
                    break;
                case Nfs41AttributeEncoder.SpaceFreedAttributeId:
                    writer.WriteUInt64(reader.ReadUInt64());
                    break;
                default:
                    throw new InvalidOperationException("Attempted to decode unsupported NFSv4.1 attribute id " + attributeId + ".");
            }
        }

        private static bitmap4 Canonical(bitmap4? value)
        {
            return Nfs41AttributeEncoder.CreateBitmap(Nfs41AttributeEncoder.GetRequestedAttributeIds(value));
        }

        private static bool TryReadSetTime(settime4? value, out DateTimeOffset result)
        {
            result = default;
            if (value?.set_it is null)
            {
                throw new InvalidOperationException("The settime4 value or discriminant was missing.");
            }

            switch (value.set_it.Value)
            {
                case time_how4.SET_TO_SERVER_TIME4:
                    result = DateTimeOffset.UtcNow;
                    return true;

                case time_how4.SET_TO_CLIENT_TIME4:
                    nfstime4 time = value.time ?? throw new InvalidOperationException("The settime4 client time was missing.");
                    if (time.nseconds > MaximumNanoseconds)
                    {
                        return false;
                    }

                    result = DateTimeOffset.FromUnixTimeSeconds(time.seconds).AddTicks(time.nseconds / 100U);
                    return true;

                default:
                    throw new InvalidOperationException("The settime4 discriminant is not defined.");
            }
        }

        private static string? TryReadIdentity(byte[]? value)
        {
            if (value is null || value.Length == 0)
            {
                return null;
            }

            try
            {
                string decoded = _StrictUtf8.GetString(value);
                return string.IsNullOrWhiteSpace(decoded) ? null : decoded;
            }
            catch (DecoderFallbackException)
            {
                return null;
            }
        }
    }
}
