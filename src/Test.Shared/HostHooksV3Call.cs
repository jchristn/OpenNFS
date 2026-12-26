namespace Test.Shared
{
    using System;
    using OpenNFS.Rpc.Xdr;

    /// <summary>
    /// One NFSv3 call, the host callback that carries it out, and how its result is decoded.
    /// </summary>
    internal sealed class HostHooksV3Call
    {
        internal HostHooksV3Call(string name, uint procedure, string hostCall, byte[] payload, Action<XdrReader> decode)
        {
            Name = name;
            Procedure = procedure;
            HostCall = hostCall;
            Payload = payload;
            Decode = decode;
        }

        internal string Name { get; }

        internal uint Procedure { get; }

        internal string HostCall { get; }

        internal byte[] Payload { get; }

        internal Action<XdrReader> Decode { get; }
    }
}
