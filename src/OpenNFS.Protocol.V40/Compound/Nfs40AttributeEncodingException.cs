namespace OpenNFS.Protocol.V40.Compound
{
    using System.IO;
    using OpenNFS.Protocol.V40.Generated;

    /// <summary>
    /// Thrown when the attributes a READDIR entry asks for cannot be encoded; READDIR answers with <see cref="Status"/>
    /// (RFC 7530 Section 16.24.4: without rdattr_error, an attribute that cannot be returned fails the operation).
    /// </summary>
    internal sealed class Nfs40AttributeEncodingException : IOException
    {
        internal Nfs40AttributeEncodingException(nfsstat4 status)
            : base("Unable to encode requested READDIR attributes due to status " + status + ".")
        {
            Status = status;
        }

        internal nfsstat4 Status { get; }
    }
}
