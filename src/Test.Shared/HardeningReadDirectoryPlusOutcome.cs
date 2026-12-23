namespace Test.Shared
{
    using System;
    using OpenNFS.Protocol.V3.Generated;

    /// <summary>
    /// A decoded NFSv3 READDIRPLUS3 reply and the encoded length of its procedure result.
    /// </summary>
    internal sealed class HardeningReadDirectoryPlusOutcome
    {
        internal HardeningReadDirectoryPlusOutcome(READDIRPLUS3res result, int payloadLength)
        {
            ArgumentNullException.ThrowIfNull(result);
            Result = result;
            PayloadLength = payloadLength;
        }

        internal READDIRPLUS3res Result { get; }

        internal int PayloadLength { get; }
    }
}
