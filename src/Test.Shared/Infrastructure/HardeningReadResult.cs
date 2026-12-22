namespace Test.Shared.Infrastructure
{
    using OpenNFS.Rpc.RpcMessages;

    /// <summary>
    /// The result of <see cref="HardeningRawSocket.ReadReplyAsync"/>.
    /// </summary>
    internal sealed class HardeningReadResult
    {
        internal HardeningReadResult(RpcMessageEnvelope? reply, HardeningReadOutcome outcome)
        {
            Reply = reply;
            Outcome = outcome;
        }

        internal RpcMessageEnvelope? Reply { get; }

        internal HardeningReadOutcome Outcome { get; }
    }
}
