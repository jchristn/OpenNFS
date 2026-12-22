namespace Test.Shared.Compliance
{
    using System;
    using OpenNFS.Protocol.V41.Generated;
    using OpenNFS.Rpc.Xdr;

    /// <summary>
    /// Schema-generated sample arguments for any NFSv4.1 operation, decoded into the generated types, for the
    /// table-driven compliance cases that only need a well-formed operation of each number. Thread safe.
    /// </summary>
    internal static class NfsV41ComplianceSamples
    {
        private static readonly Lazy<NfsV41XdrSampleWriter> _Writer = new Lazy<NfsV41XdrSampleWriter>(() => NfsV41XdrSampleWriter.Load("specs/xdr/nfs4/nfs4_1.x"));
        private static readonly object _Gate = new object();

        /// <summary>
        /// Gets the encoded sample arguments (opcode and arguments) of an operation.
        /// </summary>
        /// <param name="name">Operation name without <c>OP_</c>.</param>
        /// <returns>The encoding.</returns>
        internal static byte[] EncodedArguments(string name)
        {
            lock (_Gate)
            {
                return _Writer.Value.WriteUnionArm("nfs_argop4", "OP_" + name, 0);
            }
        }

        /// <summary>
        /// Gets sample arguments of an operation.
        /// </summary>
        /// <param name="name">Operation name without <c>OP_</c>.</param>
        /// <returns>The decoded operation.</returns>
        internal static nfs_argop4 Arguments(string name)
        {
            XdrReader reader = new XdrReader(EncodedArguments(name));
            return nfs_argop4.ReadFrom(reader);
        }

        /// <summary>
        /// Gets sample arguments of a callback operation.
        /// </summary>
        /// <param name="name">Callback operation name without <c>OP_</c>.</param>
        /// <returns>The decoded operation.</returns>
        internal static nfs_cb_argop4 CallbackArguments(string name)
        {
            byte[] encoded;
            lock (_Gate)
            {
                encoded = _Writer.Value.WriteUnionArm("nfs_cb_argop4", "OP_" + name, 0);
            }

            return nfs_cb_argop4.ReadFrom(new XdrReader(encoded));
        }

        /// <summary>
        /// Gets the operation number of a catalog entry name.
        /// </summary>
        /// <param name="name">Operation name without <c>OP_</c>.</param>
        /// <returns>The number.</returns>
        internal static nfs_opnum4 Number(string name)
        {
            return Enum.Parse<nfs_opnum4>("OP_" + name);
        }
    }
}
