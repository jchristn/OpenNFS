namespace Test.Shared.Infrastructure
{
    using OpenNFS.Protocol.V40.Generated;

    /// <summary>
    /// One callback operation <see cref="TestNfs40CallbackListener"/> received.
    /// </summary>
    internal sealed class TestNfs40CallbackCall
    {
        internal TestNfs40CallbackCall(nfs_cb_opnum4 operation, string fileHandleKey, stateid4? stateId, uint callbackIdent, uint minorVersion)
        {
            Operation = operation;
            FileHandleKey = fileHandleKey;
            StateId = stateId;
            CallbackIdent = callbackIdent;
            MinorVersion = minorVersion;
        }

        internal nfs_cb_opnum4 Operation { get; }

        internal string FileHandleKey { get; }

        internal stateid4? StateId { get; }

        internal uint CallbackIdent { get; }

        internal uint MinorVersion { get; }
    }
}
