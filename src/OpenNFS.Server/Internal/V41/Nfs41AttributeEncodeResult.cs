namespace OpenNFS.Server.Internal.V41
{
    using OpenNFS.Protocol.V41.Generated;

    /// <summary>
    /// The outcome of encoding a set of NFSv4.1 attributes: the attributes, or the error status.
    /// </summary>
    internal sealed class Nfs41AttributeEncodeResult
    {
        internal Nfs41AttributeEncodeResult(fattr4? attributes, nfsstat4 status)
        {
            Attributes = attributes;
            Status = status;
        }

        internal fattr4? Attributes { get; }

        internal nfsstat4 Status { get; }
    }
}
