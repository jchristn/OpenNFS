namespace OpenNFS.Protocol.V40.Callbacks
{
    using System;
    using OpenNFS.Protocol.V40.Compound;
    using OpenNFS.Protocol.V40.Generated;
    using OpenNFS.Rpc.Xdr;

    /// <summary>
    /// The attributes a CB_GETATTR returns (RFC 7530 Sections 10.4.3 and 18.1): the client's change and size of a file it
    /// holds a write delegation for.
    /// </summary>
    internal sealed class Nfs40CallbackAttributes
    {
        private Nfs40CallbackAttributes(ulong? change, ulong? size)
        {
            Change = change;
            Size = size;
        }

        internal ulong? Change { get; }

        internal ulong? Size { get; }

        /// <summary>
        /// Builds the attr_request of CB_GETATTR: change and size, the attributes RFC 7530 Section 10.4.3 names.
        /// </summary>
        internal static bitmap4 CreateRequest()
        {
            return Nfs40AttributeEncoder.CreateBitmap((int)Nfs40Constants.FATTR4_CHANGE, (int)Nfs40Constants.FATTR4_SIZE);
        }

        /// <summary>
        /// Reads the change and size from a CB_GETATTR result, which holds them in attribute-number order; null when the
        /// result holds attributes other than these two or does not decode.
        /// </summary>
        internal static Nfs40CallbackAttributes? TryRead(fattr4 attributes)
        {
            uint[] mask = attributes.attrmask?.Value ?? Array.Empty<uint>();
            byte[] values = attributes.attr_vals?.Value ?? Array.Empty<byte>();
            uint allowed = (1U << (int)Nfs40Constants.FATTR4_CHANGE) | (1U << (int)Nfs40Constants.FATTR4_SIZE);
            uint word0 = mask.Length > 0 ? mask[0] : 0U;
            for (int index = 1; index < mask.Length; index++)
            {
                if (mask[index] != 0U)
                {
                    return null;
                }
            }

            if ((word0 & ~allowed) != 0U)
            {
                return null;
            }

            try
            {
                XdrReader reader = new XdrReader(values);
                ulong? change = (word0 & (1U << (int)Nfs40Constants.FATTR4_CHANGE)) != 0U ? reader.ReadUInt64() : null;
                ulong? size = (word0 & (1U << (int)Nfs40Constants.FATTR4_SIZE)) != 0U ? reader.ReadUInt64() : null;
                return new Nfs40CallbackAttributes(change, size);
            }
            catch (XdrDataException)
            {
                return null;
            }
        }
    }
}
