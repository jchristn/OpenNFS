namespace Test.Shared
{
    using System;
    using OpenNFS.Protocol.V3.Generated;

    /// <summary>
    /// A decoded NFSv3 READDIR3 reply and the encoded length of its procedure result.
    /// </summary>
    internal sealed class HardeningReadDirectoryOutcome
    {
        internal HardeningReadDirectoryOutcome(READDIR3res result, int payloadLength)
        {
            ArgumentNullException.ThrowIfNull(result);
            Result = result;
            PayloadLength = payloadLength;
        }

        internal READDIR3res Result { get; }

        internal int PayloadLength { get; }
    }
}
