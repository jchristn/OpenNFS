namespace OpenNFS.Server.Internal.V41
{
    using System.Collections.Generic;

    /// <summary>
    /// A decoded COMPOUND4args. Decoding stops at the first operation that fails to decode; that operation is
    /// the last entry and carries its failure status (RFC 8881 Sections 15.2 and 16.2.3).
    /// </summary>
    internal sealed class Nfs41DecodedCompound
    {
        internal Nfs41DecodedCompound(byte[] tag, uint minorVersion, uint declaredOperationCount, IReadOnlyList<Nfs41DecodedOperation> operations)
        {
            Tag = tag;
            MinorVersion = minorVersion;
            DeclaredOperationCount = declaredOperationCount;
            Operations = operations;
        }

        internal byte[] Tag { get; }

        internal uint MinorVersion { get; }

        internal uint DeclaredOperationCount { get; }

        internal IReadOnlyList<Nfs41DecodedOperation> Operations { get; }
    }
}
