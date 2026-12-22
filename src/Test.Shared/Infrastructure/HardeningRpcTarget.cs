namespace Test.Shared.Infrastructure
{
    /// <summary>
    /// One listener of <see cref="HardeningRpcServer"/>: its port, program, a supported version, and the version range a
    /// PROG_MISMATCH reply must carry (0 when the listener does not report one).
    /// </summary>
    internal sealed class HardeningRpcTarget
    {
        internal HardeningRpcTarget(string name, int port, uint program, uint version, uint mismatchLow, uint mismatchHigh)
        {
            Name = name;
            Port = port;
            Program = program;
            Version = version;
            MismatchLow = mismatchLow;
            MismatchHigh = mismatchHigh;
        }

        internal string Name { get; }

        internal int Port { get; }

        internal uint Program { get; }

        internal uint Version { get; }

        internal uint MismatchLow { get; }

        internal uint MismatchHigh { get; }

        public override string ToString()
        {
            return Name + " (port " + Port + ", program " + Program + " version " + Version + ")";
        }
    }
}
