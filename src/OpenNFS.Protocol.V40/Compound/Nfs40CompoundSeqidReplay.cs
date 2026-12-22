namespace OpenNFS.Protocol.V40.Compound
{
    using System;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V40.Generated;
    using OpenNFS.Protocol.V40.State;
    using OpenNFS.Rpc.Xdr;

    /// <summary>
    /// Seqid handling shared by OPEN, OPEN_CONFIRM, OPEN_DOWNGRADE, CLOSE, LOCK and LOCKU: a request that repeats the
    /// owner's last request with the same seqid gets the cached reply (RFC 7530 9.1.9), and every result the client
    /// advances its seqid after advances the owner's seqid on the server too (RFC 7530 9.1.7).
    /// </summary>
    internal sealed class Nfs40CompoundSeqidReplay
    {
        private readonly Nfs40StateManager _stateManager;

        internal Nfs40CompoundSeqidReplay(Nfs40StateManager stateManager)
        {
            ArgumentNullException.ThrowIfNull(stateManager);
            _stateManager = stateManager;
        }

        internal async Task<Nfs40CompoundOperationResult> ExecuteAsync(
            nfs_argop4 operation,
            Nfs40CompoundState state,
            Func<Task<Nfs40CompoundOperationResult>> execute,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(operation);
            ArgumentNullException.ThrowIfNull(state);
            ArgumentNullException.ThrowIfNull(execute);
            if (!UsesSequenceId(operation.argop))
            {
                return await execute().ConfigureAwait(false);
            }

            byte[]? request = TryEncode(operation);
            if (request is null)
            {
                return await execute().ConfigureAwait(false);
            }

            Nfs40SeqidOwnerReference? owner = _stateManager.FindSeqidOwner(operation);
            if (owner is not null && _stateManager.FindSeqidReplay(owner, request) is Nfs40SeqidReplayReply replay)
            {
                if (replay.CurrentHandle is not null)
                {
                    state.SetCurrentHandle(replay.CurrentHandle);
                }

                return replay.Result;
            }

            Nfs40CompoundOperationResult result = await execute().ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();

            // An OPEN by an open-owner the server did not know yet creates the owner during the operation.
            owner ??= _stateManager.FindSeqidOwner(operation);
            if (owner is not null)
            {
                Nfs40CompoundResolvedHandle? currentHandle = null;
                if (operation.argop == nfs_opnum4.OP_OPEN && result.Status == nfsstat4.NFS4_OK)
                {
                    state.TryGetCurrentHandle(out currentHandle);
                }

                _stateManager.RecordSeqidOutcome(owner, request, result.Status, new Nfs40SeqidReplayReply(result, currentHandle));
            }

            return result;
        }

        private static bool UsesSequenceId(nfs_opnum4? operationNumber)
        {
            switch (operationNumber)
            {
                case nfs_opnum4.OP_OPEN:
                case nfs_opnum4.OP_OPEN_CONFIRM:
                case nfs_opnum4.OP_OPEN_DOWNGRADE:
                case nfs_opnum4.OP_CLOSE:
                case nfs_opnum4.OP_LOCK:
                case nfs_opnum4.OP_LOCKU:
                    return true;
                default:
                    return false;
            }
        }

        private static byte[]? TryEncode(nfs_argop4 operation)
        {
            try
            {
                XdrWriter writer = new XdrWriter();
                operation.WriteTo(writer);
                return writer.ToArray();
            }
            catch (InvalidOperationException)
            {
                // An operation the decoder left incomplete has no reply to replay; it fails with NFS4ERR_BADXDR.
                return null;
            }
        }
    }
}
