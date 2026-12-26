namespace OpenNFS.Server
{
    using System;

    /// <summary>
    /// Rights on a file system object. The values are the bits of the ACCESS operation (RFC 1813 Section 3.3.4, RFC 7530 Section
    /// 16.1, RFC 8881 Section 18.1).
    /// </summary>
    [Flags]
    public enum NfsAccessRights
    {
        /// <summary>No right.</summary>
        None = 0,

        /// <summary>Read the data of a file, or list a directory.</summary>
        Read = 0x01,

        /// <summary>Look up a name in a directory. Has no meaning for other objects.</summary>
        Lookup = 0x02,

        /// <summary>Rewrite existing file data, or change existing directory entries.</summary>
        Modify = 0x04,

        /// <summary>Write new data to a file, or add directory entries.</summary>
        Extend = 0x08,

        /// <summary>Delete an entry of a directory.</summary>
        Delete = 0x10,

        /// <summary>Execute a file. Has no meaning for a directory.</summary>
        Execute = 0x20,
    }
}
