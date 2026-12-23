namespace Test.Shared
{
    using System;
    using OpenNFS.XdrGen.Model;

    /// <summary>
    /// One ONC RPC procedure read from a vendored <c>.x</c> program definition: its name, number, and argument and result types.
    /// </summary>
    internal sealed class HardeningDecodeProcedure
    {
        internal HardeningDecodeProcedure(string name, uint number, XdrTypeSpecifier argumentType, XdrTypeSpecifier resultType)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(name);
            ArgumentNullException.ThrowIfNull(argumentType);
            ArgumentNullException.ThrowIfNull(resultType);
            Name = name;
            Number = number;
            ArgumentType = argumentType;
            ResultType = resultType;
        }

        internal string Name { get; }

        internal uint Number { get; }

        internal XdrTypeSpecifier ArgumentType { get; }

        internal XdrTypeSpecifier ResultType { get; }

        internal bool TakesVoid => ArgumentType is XdrBuiltinTypeSpecifier builtin && builtin.Name == "void";
    }
}
