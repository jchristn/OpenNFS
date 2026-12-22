namespace Test.Shared.Compliance
{
    using System;
    using OpenNFS.Protocol.V3.Generated;

    /// <summary>
    /// Short constructors for the generated RFC 1813 XDR types used by the NFSv3-family compliance cases.
    /// </summary>
    internal static class V3Xdr
    {
        /// <summary>Wraps a uint32.</summary>
        /// <param name="value">Value.</param>
        /// <returns>The wrapper.</returns>
        internal static uint32 U32(uint value)
        {
            return new uint32 { Value = value };
        }

        /// <summary>Wraps a uint64.</summary>
        /// <param name="value">Value.</param>
        /// <returns>The wrapper.</returns>
        internal static uint64 U64(ulong value)
        {
            return new uint64 { Value = value };
        }

        /// <summary>Wraps a count3.</summary>
        /// <param name="value">Value.</param>
        /// <returns>The wrapper.</returns>
        internal static count3 Count(uint value)
        {
            return new count3 { Value = U32(value) };
        }

        /// <summary>Wraps an offset3.</summary>
        /// <param name="value">Value.</param>
        /// <returns>The wrapper.</returns>
        internal static offset3 Offset(ulong value)
        {
            return new offset3 { Value = U64(value) };
        }

        /// <summary>Wraps a cookie3.</summary>
        /// <param name="value">Value.</param>
        /// <returns>The wrapper.</returns>
        internal static cookie3 Cookie(ulong value)
        {
            return new cookie3 { Value = U64(value) };
        }

        /// <summary>Wraps a size3.</summary>
        /// <param name="value">Value.</param>
        /// <returns>The wrapper.</returns>
        internal static size3 Size(ulong value)
        {
            return new size3 { Value = U64(value) };
        }

        /// <summary>Wraps a filehandle.</summary>
        /// <param name="handle">Handle bytes.</param>
        /// <returns>The wrapper.</returns>
        internal static nfs_fh3 Fh(byte[] handle)
        {
            return new nfs_fh3 { data = handle };
        }

        /// <summary>Builds diropargs3.</summary>
        /// <param name="directory">Directory handle.</param>
        /// <param name="name">Entry name.</param>
        /// <returns>The arguments.</returns>
        internal static diropargs3 Dir(byte[] directory, string name)
        {
            return new diropargs3 { dir = Fh(directory), name = new filename3 { Value = name } };
        }

        /// <summary>Builds an nfstime3.</summary>
        /// <param name="seconds">Seconds.</param>
        /// <param name="nanoseconds">Nanoseconds.</param>
        /// <returns>The time.</returns>
        internal static nfstime3 Time(uint seconds, uint nanoseconds)
        {
            return new nfstime3 { seconds = U32(seconds), nseconds = U32(nanoseconds) };
        }

        /// <summary>Builds an 8-byte verifier of the given byte.</summary>
        /// <param name="fill">Fill byte.</param>
        /// <returns>The bytes.</returns>
        internal static byte[] Verifier(byte fill)
        {
            byte[] value = new byte[8];
            Array.Fill(value, fill);
            return value;
        }

        /// <summary>Builds a sattr3 that sets nothing, or only the mode.</summary>
        /// <param name="mode">Mode to set, or null.</param>
        /// <returns>The attributes.</returns>
        internal static sattr3 Sattr(uint? mode = null)
        {
            return new sattr3
            {
                mode = new set_mode3 { set_it = mode.HasValue, mode = mode.HasValue ? new mode3 { Value = U32(mode.Value) } : null },
                uid = new set_uid3 { set_it = false },
                gid = new set_gid3 { set_it = false },
                size = new set_size3 { set_it = false },
                atime = new set_atime { set_it = time_how.DONT_CHANGE },
                mtime = new set_mtime { set_it = time_how.DONT_CHANGE },
            };
        }

        /// <summary>Builds a sattr3 that sets only the size.</summary>
        /// <param name="size">Size.</param>
        /// <returns>The attributes.</returns>
        internal static sattr3 SattrSize(ulong size)
        {
            sattr3 value = Sattr();
            value.size = new set_size3 { set_it = true, size = Size(size) };
            return value;
        }

        /// <summary>Builds sample fattr3 attributes with every field set.</summary>
        /// <param name="type">File type.</param>
        /// <returns>The attributes.</returns>
        internal static fattr3 SampleAttributes(ftype3 type)
        {
            return new fattr3
            {
                type = type,
                mode = new mode3 { Value = U32(0x1A4) },
                nlink = U32(1),
                uid = new uid3 { Value = U32(1000) },
                gid = new gid3 { Value = U32(1000) },
                size = Size(4096),
                used = Size(8192),
                rdev = new specdata3 { specdata1 = U32(0), specdata2 = U32(0) },
                fsid = U64(0x1122334455667788UL),
                fileid = new fileid3 { Value = U64(42) },
                atime = Time(1700000000, 1),
                mtime = Time(1700000001, 2),
                ctime = Time(1700000002, 3),
            };
        }

        /// <summary>Builds post-operation attributes that follow.</summary>
        /// <returns>The attributes.</returns>
        internal static post_op_attr SamplePostOp()
        {
            return new post_op_attr { attributes_follow = true, attributes = SampleAttributes(ftype3.NF3REG) };
        }

        /// <summary>Builds post-operation attributes that do not follow.</summary>
        /// <returns>The attributes.</returns>
        internal static post_op_attr NoPostOp()
        {
            return new post_op_attr { attributes_follow = false };
        }

        /// <summary>Builds weak cache consistency data with both halves present.</summary>
        /// <returns>The data.</returns>
        internal static wcc_data SampleWcc()
        {
            return new wcc_data
            {
                before = new pre_op_attr
                {
                    attributes_follow = true,
                    attributes = new wcc_attr { size = Size(10), mtime = Time(1, 2), ctime = Time(3, 4) },
                },
                after = SamplePostOp(),
            };
        }

        /// <summary>Builds a post-operation filehandle that follows.</summary>
        /// <returns>The handle.</returns>
        internal static post_op_fh3 SamplePostOpFh()
        {
            return new post_op_fh3 { handle_follows = true, handle = Fh(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 }) };
        }
    }
}
