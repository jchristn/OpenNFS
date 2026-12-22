namespace Test.Shared.Infrastructure
{
    using System;
    using System.Text;
    using OpenNFS.Protocol.V40.Generated;
    using OpenNFS.Rpc.Xdr;

    /// <summary>
    /// NFSv4.0 COMPOUND arguments (RFC 7530) the RPCSEC_GSS tests send and their results decoded.
    /// </summary>
    internal static class HardeningGssNfs40Payloads
    {
        internal const uint CompoundProcedure = 1U;

        /// <summary>
        /// PUTROOTFH (the export root), LOOKUP <paramref name="file"/>, READ with the anonymous stateid.
        /// </summary>
        internal static byte[] ReadFile(string file, uint count)
        {
            return Compound(
                new nfs_argop4 { argop = nfs_opnum4.OP_PUTROOTFH },
                new nfs_argop4 { argop = nfs_opnum4.OP_LOOKUP, oplookup = new LOOKUP4args { objname = Component(file) } },
                new nfs_argop4
                {
                    argop = nfs_opnum4.OP_READ,
                    opread = new READ4args { stateid = new stateid4 { seqid = 0U, other = new byte[12] }, offset = new offset4 { Value = 0UL }, count = new count4 { Value = count } },
                });
        }

        /// <summary>
        /// PUTROOTFH, SECINFO <paramref name="name"/>.
        /// </summary>
        internal static byte[] SecurityInfo(string name)
        {
            return Compound(
                new nfs_argop4 { argop = nfs_opnum4.OP_PUTROOTFH },
                new nfs_argop4 { argop = nfs_opnum4.OP_SECINFO, opsecinfo = new SECINFO4args { name = Component(name) } });
        }

        internal static COMPOUND4res ReadCompound(byte[] results)
        {
            XdrReader reader = new XdrReader(results);
            COMPOUND4res reply = COMPOUND4res.ReadFrom(reader);
            reader.EnsureFullyConsumed();
            return reply;
        }

        internal static byte[] ReadData(byte[] results)
        {
            COMPOUND4res reply = ReadCompound(results);
            nfs_resop4[] operations = reply.resarray ?? Array.Empty<nfs_resop4>();
            READ4res? read = operations.Length == 3 ? operations[2].opread : null;
            if (reply.status != nfsstat4.NFS4_OK || read?.resok4?.data is null)
            {
                throw new InvalidOperationException("The NFSv4.0 read COMPOUND failed with " + reply.status + ".");
            }

            return read.resok4.data;
        }

        internal static secinfo4[] ReadSecurityInfo(byte[] results)
        {
            COMPOUND4res reply = ReadCompound(results);
            nfs_resop4[] operations = reply.resarray ?? Array.Empty<nfs_resop4>();
            SECINFO4res? secinfo = operations.Length == 2 ? operations[1].opsecinfo : null;
            if (reply.status != nfsstat4.NFS4_OK || secinfo?.resok4?.Value is null)
            {
                throw new InvalidOperationException("The NFSv4.0 SECINFO COMPOUND failed with " + reply.status + ".");
            }

            return secinfo.resok4.Value;
        }

        internal static string Describe(secinfo4[] flavors)
        {
            StringBuilder text = new StringBuilder();
            foreach (secinfo4 flavor in flavors)
            {
                text.Append(flavor.flavor);
                if (flavor.flavor_info is not null)
                {
                    text.Append('(').Append(Convert.ToHexString(flavor.flavor_info.oid?.Value ?? Array.Empty<byte>()))
                        .Append(",qop=").Append(flavor.flavor_info.qop?.Value).Append(",svc=").Append(flavor.flavor_info.service).Append(')');
                }

                text.Append(' ');
            }

            return text.ToString().Trim();
        }

        private static byte[] Compound(params nfs_argop4[] operations)
        {
            XdrWriter writer = new XdrWriter();
            new COMPOUND4args
            {
                tag = new utf8str_cs { Value = new utf8string { Value = Encoding.UTF8.GetBytes("gss") } },
                minorversion = 0U,
                argarray = operations,
            }.WriteTo(writer);
            return writer.ToArray();
        }

        private static component4 Component(string name)
        {
            return new component4 { Value = new utf8str_cs { Value = new utf8string { Value = Encoding.UTF8.GetBytes(name) } } };
        }
    }
}
