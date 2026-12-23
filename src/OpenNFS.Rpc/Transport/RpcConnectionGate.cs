namespace OpenNFS.Rpc.Transport
{
    using System;
    using System.Threading;

    /// <summary>
    /// Counts the open connections of every listener of one server and refuses connections past the maximum. Thread safe.
    /// </summary>
    internal sealed class RpcConnectionGate
    {
        private readonly int _Maximum;
        private int _Open;

        internal RpcConnectionGate(int maximum)
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(maximum, 1);
            _Maximum = maximum;
        }

        internal int Maximum => _Maximum;

        internal int Open => Volatile.Read(ref _Open);

        internal bool TryEnter()
        {
            while (true)
            {
                int current = Volatile.Read(ref _Open);
                if (current >= _Maximum)
                {
                    return false;
                }

                if (Interlocked.CompareExchange(ref _Open, current + 1, current) == current)
                {
                    return true;
                }
            }
        }

        internal void Exit()
        {
            Interlocked.Decrement(ref _Open);
        }
    }
}
