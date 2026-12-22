namespace OpenNFS.Server
{
    using System;
    using System.Collections.Generic;

    /// <summary>
    /// UNIX-style <c>AUTH_SYS</c> credentials carried by a protocol request (RFC 5531 Appendix A, <c>authsys_parms</c>).
    /// The values are asserted by the client and are not authenticated by the server.
    /// </summary>
    /// <remarks>Instances are immutable and safe to share across threads.</remarks>
    public sealed class NfsAuthSysCredential
    {
        private readonly uint[] _AuxiliaryGids;

        /// <summary>
        /// Initializes a new instance of the <see cref="NfsAuthSysCredential"/> class.
        /// </summary>
        /// <param name="stamp">Arbitrary client-chosen stamp value.</param>
        /// <param name="machineName">Client machine name. Null is treated as an empty string. RFC 5531 limits it to 255 bytes.</param>
        /// <param name="uid">Effective user ID of the caller.</param>
        /// <param name="gid">Effective group ID of the caller.</param>
        /// <param name="auxiliaryGids">
        /// Supplementary group IDs of the caller, or <c>null</c> for none. RFC 5531 limits the list to 16 entries;
        /// longer lists are kept as supplied.
        /// </param>
        public NfsAuthSysCredential(uint stamp, string? machineName, uint uid, uint gid, IReadOnlyList<uint>? auxiliaryGids)
        {
            Stamp = stamp;
            MachineName = machineName ?? string.Empty;
            Uid = uid;
            Gid = gid;
            if (auxiliaryGids is null || auxiliaryGids.Count == 0)
            {
                _AuxiliaryGids = Array.Empty<uint>();
            }
            else
            {
                _AuxiliaryGids = new uint[auxiliaryGids.Count];
                for (int index = 0; index < auxiliaryGids.Count; index++)
                {
                    _AuxiliaryGids[index] = auxiliaryGids[index];
                }
            }
        }

        /// <summary>
        /// Gets the arbitrary client-chosen stamp value.
        /// </summary>
        public uint Stamp { get; }

        /// <summary>
        /// Gets the client machine name. Never null; empty when the client sent none.
        /// </summary>
        public string MachineName { get; }

        /// <summary>
        /// Gets the effective user ID of the caller.
        /// </summary>
        public uint Uid { get; }

        /// <summary>
        /// Gets the effective group ID of the caller.
        /// </summary>
        public uint Gid { get; }

        /// <summary>
        /// Gets the supplementary group IDs of the caller. Never null.
        /// </summary>
        public IReadOnlyList<uint> AuxiliaryGids
        {
            get
            {
                return _AuxiliaryGids;
            }
        }
    }
}
