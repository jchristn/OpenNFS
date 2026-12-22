namespace OpenNFS.Server.Internal.V41
{
    using System;
    using System.Collections.Generic;
    using OpenNFS.Protocol.V41.Generated;
    using OpenNFS.Rpc.Xdr;

    /// <summary>
    /// Decodes COMPOUND4args one operation at a time, so an undefined operation number yields OP_ILLEGAL and
    /// malformed arguments yield NFS4ERR_BADXDR at the failing operation instead of rejecting the whole call.
    /// </summary>
    internal static class Nfs41CompoundDecoder
    {
        private const uint MaximumTagLength = 4096;

        /// <summary>
        /// Decodes the payload, or returns null when even the COMPOUND header cannot be decoded (GARBAGE_ARGS).
        /// </summary>
        internal static Nfs41DecodedCompound? Decode(ReadOnlyMemory<byte> payload, uint maximumOperations)
        {
            return Decode(payload, maximumOperations, null);
        }

        /// <summary>
        /// Decodes the payload of minor version 1, or of the extension's minor version (RFC 7862 Section 15: the NFSv4.1
        /// operations keep their numbers and arguments, the extension decodes the ones it adds). Returns null when even the
        /// COMPOUND header cannot be decoded (GARBAGE_ARGS). Any other minor version is returned without operations.
        /// </summary>
        internal static Nfs41DecodedCompound? Decode(ReadOnlyMemory<byte> payload, uint maximumOperations, INfs41MinorVersionExtension? extension)
        {
            int offset;
            byte[] tag;
            uint minorVersion;
            uint count;
            try
            {
                XdrReader header = new XdrReader(payload);
                tag = header.ReadVariableOpaque(MaximumTagLength);
                minorVersion = header.ReadUInt32();
                count = header.ReadUInt32();
                offset = header.Position;
            }
            catch (XdrDataException)
            {
                return null;
            }
            catch (ArgumentException)
            {
                return null;
            }

            List<Nfs41DecodedOperation> operations = new List<Nfs41DecodedOperation>();
            bool extended = extension is not null && minorVersion == extension.MinorVersion;
            if (minorVersion != 1U && !extended)
            {
                return new Nfs41DecodedCompound(tag, minorVersion, count, operations);
            }

            bool failed = false;
            for (uint index = 0; index < count; index++)
            {
                ReadOnlyMemory<byte> remaining = payload.Slice(offset);
                if (remaining.Length < 4)
                {
                    operations.Add(new Nfs41DecodedOperation(nfs_opnum4.OP_ILLEGAL, null, nfsstat4.NFS4ERR_BADXDR));
                    failed = true;
                    break;
                }

                uint opnum = new XdrReader(remaining).ReadUInt32();
                bool extensionOperation = extended && extension!.DefinesOperation(opnum);
                if (!IsDefinedOperation(opnum) && !extensionOperation)
                {
                    operations.Add(new Nfs41DecodedOperation(nfs_opnum4.OP_ILLEGAL, null, nfsstat4.NFS4ERR_OP_ILLEGAL));
                    failed = true;
                    break;
                }

                if (index == maximumOperations)
                {
                    // More operations than any session allows (SEQUENCE answers NFS4ERR_TOO_MANY_OPS first when the COMPOUND
                    // has one); without a session the operation past the decode limit is NFS4ERR_RESOURCE.
                    operations.Add(new Nfs41DecodedOperation((nfs_opnum4)opnum, null, nfsstat4.NFS4ERR_RESOURCE));
                    failed = true;
                    break;
                }

                if (extensionOperation)
                {
                    try
                    {
                        object extensionArguments = extension!.DecodeArguments(remaining, out int consumed);
                        operations.Add(new Nfs41DecodedOperation((nfs_opnum4)opnum, null, nfsstat4.NFS4_OK, extensionArguments));
                        offset += consumed;
                        continue;
                    }
                    catch (XdrDataException)
                    {
                        // RFC 8881 Section 15.1.1.1, which NFSv4.2 keeps: undecodable arguments are NFS4ERR_BADXDR.
                        operations.Add(new Nfs41DecodedOperation((nfs_opnum4)opnum, null, nfsstat4.NFS4ERR_BADXDR));
                        failed = true;
                        break;
                    }
                }

                XdrReader reader = new XdrReader(remaining);
                try
                {
                    nfs_argop4 arguments = nfs_argop4.ReadFrom(reader);
                    operations.Add(new Nfs41DecodedOperation((nfs_opnum4)opnum, arguments, nfsstat4.NFS4_OK));
                    offset += reader.Position;
                }
                catch (XdrDataException)
                {
                    // RFC 8881 Section 15.1.2.1: a handle longer than NFS4_FHSIZE could never have been issued, so PUTFH of one
                    // is NFS4ERR_BADHANDLE; any other undecodable operation is NFS4ERR_BADXDR (Section 15.1.1.1).
                    nfsstat4 status = IsOversizedFileHandle(opnum, remaining) ? nfsstat4.NFS4ERR_BADHANDLE : nfsstat4.NFS4ERR_BADXDR;
                    operations.Add(new Nfs41DecodedOperation((nfs_opnum4)opnum, null, status));
                    failed = true;
                    break;
                }
            }

            if (!failed && offset != payload.Length)
            {
                // Every declared operation decoded and bytes remain; this is known before any operation runs, so it is
                // answered at the RPC level (RFC 8881 Section 15.1.1.1).
                return null;
            }

            return new Nfs41DecodedCompound(tag, minorVersion, count, operations);
        }

        private static bool IsOversizedFileHandle(uint opnum, ReadOnlyMemory<byte> operation)
        {
            if (opnum != (uint)nfs_opnum4.OP_PUTFH || operation.Length < 8)
            {
                return false;
            }

            XdrReader reader = new XdrReader(operation.Slice(4));
            uint length = reader.ReadUInt32();
            return length > (uint)Nfs41Constants.NFS4_FHSIZE && length <= (uint)reader.RemainingLength;
        }

        internal static bool IsDefinedOperation(uint opnum)
        {
            // RFC 8881 Section 16.2.3: operation numbers 3 to 58 are defined for minor version 1; OP_ILLEGAL
            // itself (10044) is decoded as an operation and answered with NFS4ERR_OP_ILLEGAL.
            return opnum >= (uint)nfs_opnum4.OP_ACCESS && opnum <= (uint)nfs_opnum4.OP_RECLAIM_COMPLETE;
        }
    }
}
