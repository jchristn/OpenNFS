namespace OpenNFS.Protocol.V40.Compound
{
    using System;
    using OpenNFS.Protocol.V40.Generated;

    /// <summary>
    /// A cached COMPOUND reply of <see cref="Nfs40DuplicateRequestCache"/>.
    /// </summary>
    internal sealed class Nfs40DuplicateRequestEntry
    {
        internal Nfs40DuplicateRequestEntry(COMPOUND4res response, DateTimeOffset recordedUtc)
        {
            ArgumentNullException.ThrowIfNull(response);
            Response = response;
            RecordedUtc = recordedUtc;
        }

        internal DateTimeOffset RecordedUtc { get; }

        internal COMPOUND4res Response { get; }
    }
}
