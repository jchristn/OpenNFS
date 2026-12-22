namespace Test.Shared.Infrastructure
{
    using System;
    using System.Collections.Generic;
    using OpenNFS.Protocol.V3.Generated;
    using OpenNFS.Rpc.Xdr;

    /// <summary>
    /// MOUNT v3 and NFSv3 arguments (RFC 1813) the RPCSEC_GSS tests send, encoded by hand, and their results decoded.
    /// </summary>
    internal static class HardeningGssNfs3Payloads
    {
        internal const uint MountProcMnt = 1U;
        internal const uint NfsProcGetAttr = 1U;
        internal const uint NfsProcLookup = 3U;
        internal const uint NfsProcRead = 6U;
        internal const uint NfsProcWrite = 7U;
        internal const uint NfsProcCreate = 8U;

        internal static byte[] Mount(string path)
        {
            XdrWriter writer = new XdrWriter();
            writer.WriteString(path);
            return writer.ToArray();
        }

        internal static byte[] ReadMount(byte[] results, out IReadOnlyList<int> flavors)
        {
            mountres3 reply = mountres3.ReadFrom(new XdrReader(results));
            if (reply.fhs_status != mountstat3.MNT3_OK || reply.mountinfo?.fhandle?.Value is null)
            {
                throw new InvalidOperationException("MNT failed with " + reply.fhs_status + ".");
            }

            flavors = reply.mountinfo.auth_flavors ?? Array.Empty<int>();
            return reply.mountinfo.fhandle.Value;
        }

        internal static byte[] GetAttr(byte[] handle)
        {
            XdrWriter writer = new XdrWriter();
            writer.WriteVariableOpaque(handle);
            return writer.ToArray();
        }

        internal static byte[] Lookup(byte[] directory, string name)
        {
            XdrWriter writer = new XdrWriter();
            writer.WriteVariableOpaque(directory);
            writer.WriteString(name);
            return writer.ToArray();
        }

        internal static byte[] ReadLookup(byte[] results)
        {
            LOOKUP3res reply = LOOKUP3res.ReadFrom(new XdrReader(results));
            if (reply.status != nfsstat3.NFS3_OK || reply.resok?.@object?.data is null)
            {
                throw new InvalidOperationException("LOOKUP failed with " + reply.status + ".");
            }

            return reply.resok.@object.data;
        }

        internal static byte[] Create(byte[] directory, string name)
        {
            XdrWriter writer = new XdrWriter();
            writer.WriteVariableOpaque(directory);
            writer.WriteString(name);
            writer.WriteUInt32(0U);
            for (int field = 0; field < 6; field++)
            {
                writer.WriteUInt32(0U);
            }

            return writer.ToArray();
        }

        internal static byte[] ReadCreate(byte[] results)
        {
            CREATE3res reply = CREATE3res.ReadFrom(new XdrReader(results));
            if (reply.status != nfsstat3.NFS3_OK || reply.resok?.obj?.handle?.data is null)
            {
                throw new InvalidOperationException("CREATE failed with " + reply.status + " or returned no handle.");
            }

            return reply.resok.obj.handle.data;
        }

        internal static byte[] Write(byte[] handle, ulong offset, byte[] data)
        {
            XdrWriter writer = new XdrWriter();
            writer.WriteVariableOpaque(handle);
            writer.WriteUInt64(offset);
            writer.WriteUInt32((uint)data.Length);
            writer.WriteUInt32(2U);
            writer.WriteVariableOpaque(data);
            return writer.ToArray();
        }

        internal static void ReadWrite(byte[] results, int expectedCount)
        {
            WRITE3res reply = WRITE3res.ReadFrom(new XdrReader(results));
            if (reply.status != nfsstat3.NFS3_OK || reply.resok?.count?.Value?.Value != (uint)expectedCount)
            {
                throw new InvalidOperationException("WRITE failed with " + reply.status + ".");
            }
        }

        internal static byte[] Read(byte[] handle, ulong offset, uint count)
        {
            XdrWriter writer = new XdrWriter();
            writer.WriteVariableOpaque(handle);
            writer.WriteUInt64(offset);
            writer.WriteUInt32(count);
            return writer.ToArray();
        }

        internal static byte[] ReadRead(byte[] results)
        {
            READ3res reply = READ3res.ReadFrom(new XdrReader(results));
            if (reply.status != nfsstat3.NFS3_OK || reply.resok?.data is null)
            {
                throw new InvalidOperationException("READ failed with " + reply.status + ".");
            }

            return reply.resok.data;
        }

        internal static nfsstat3? ReadStatus(byte[] results)
        {
            return results.Length < 4 ? null : (nfsstat3)HardeningGssTestClient.ReadUInt32(results);
        }
    }
}
