namespace Test.Shared
{
    using OpenNFS.Protocol.V41.Generated;

    /// <summary>
    /// An NFSv4.1 open of the retained-open-file fixture's file: its handle and its open stateid.
    /// </summary>
    internal sealed class RetainedOpenFileV41Open
    {
        internal RetainedOpenFileV41Open(byte[] handle, stateid4 stateId)
        {
            Handle = handle;
            StateId = stateId;
        }

        internal byte[] Handle { get; }

        internal stateid4 StateId { get; }
    }
}
