namespace Test.Shared
{
    /// <summary>
    /// The decode-hardening COMPOUND oracle's verdict on one request: what kind of failure, at which operation index, and the
    /// operation number the failing result must carry.
    /// </summary>
    internal sealed class HardeningDecodeCompoundExpectation
    {
        internal HardeningDecodeCompoundExpectation(HardeningDecodeCompoundFailureKind kind, int failureIndex, uint failureOpcode, uint declaredCount)
        {
            Kind = kind;
            FailureIndex = failureIndex;
            FailureOpcode = failureOpcode;
            DeclaredCount = declaredCount;
        }

        internal HardeningDecodeCompoundFailureKind Kind { get; }

        internal int FailureIndex { get; }

        internal uint FailureOpcode { get; }

        internal uint DeclaredCount { get; }

        public override string ToString()
        {
            return Kind + " at " + FailureIndex + " op " + FailureOpcode + " of " + DeclaredCount;
        }
    }
}
