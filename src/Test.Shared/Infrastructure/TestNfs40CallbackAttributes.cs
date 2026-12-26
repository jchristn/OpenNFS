namespace Test.Shared.Infrastructure
{
    /// <summary>
    /// The change and size <see cref="TestNfs40CallbackListener"/> answers CB_GETATTR with.
    /// </summary>
    internal sealed class TestNfs40CallbackAttributes
    {
        internal TestNfs40CallbackAttributes(ulong change, ulong size)
        {
            Change = change;
            Size = size;
        }

        internal ulong Change { get; }

        internal ulong Size { get; }
    }
}
