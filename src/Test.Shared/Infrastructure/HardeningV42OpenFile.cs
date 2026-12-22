namespace Test.Shared.Infrastructure
{
    using System;
    using OpenNFS.Protocol.V41.Generated;
    using V42 = OpenNFS.Protocol.V42.Generated;

    /// <summary>
    /// A file a wire test opened: its filehandle and open stateid.
    /// </summary>
    internal sealed class HardeningV42OpenFile
    {
        internal HardeningV42OpenFile(byte[] handle, stateid4 stateId)
        {
            ArgumentNullException.ThrowIfNull(handle);
            ArgumentNullException.ThrowIfNull(stateId);
            Handle = handle;
            StateId = stateId;
        }

        internal byte[] Handle { get; }

        internal stateid4 StateId { get; }

        internal V42.stateid4 StateIdV42 => new V42.stateid4 { seqid = StateId.seqid, other = StateId.other };
    }
}
