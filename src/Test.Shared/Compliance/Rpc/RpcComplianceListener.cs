namespace Test.Shared.Compliance
{
    using System;
    using System.Collections.Generic;
    using Test.Shared.Infrastructure;

    /// <summary>
    /// One RPC listener of an <see cref="OpenNFS.Server.OpenNfsServerApplication"/> that the ONC RPC compliance cases
    /// probe: its port, program, version, and a procedure that takes arguments (to drive GARBAGE_ARGS).
    /// </summary>
    internal sealed class RpcComplianceListener
    {
        internal RpcComplianceListener(string name, uint program, uint version, uint argumentProcedure, Func<TransportTestServer, int> port)
        {
            Name = name;
            Program = program;
            Version = version;
            ArgumentProcedure = argumentProcedure;
            Port = port;
        }

        internal string Name { get; }

        internal uint Program { get; }

        internal uint Version { get; }

        /// <summary>Gets a procedure that decodes arguments (MNT, GETATTR, NLM4_TEST, SM_STAT, COMPOUND).</summary>
        internal uint ArgumentProcedure { get; }

        internal Func<TransportTestServer, int> Port { get; }

        /// <summary>Gets every listener a server started with NFSv3, NFSv4.0, NFSv4.1 and NFSv4.2 enabled serves.</summary>
        internal static IReadOnlyList<RpcComplianceListener> All { get; } = new RpcComplianceListener[]
        {
            new RpcComplianceListener("MOUNTv3", 100005, 3, 1, server => server.Application.MountPort),
            new RpcComplianceListener("NFSv3", 100003, 3, 1, server => server.Application.NfsPort),
            new RpcComplianceListener("NLMv4", 100021, 4, 1, server => server.Application.NlmPort),
            new RpcComplianceListener("NSMv1", 100024, 1, 1, server => server.Application.NsmPort),
            new RpcComplianceListener("NFSv4.0", 100003, 4, 1, server => server.Application.Nfs40Port),
            new RpcComplianceListener("NFSv4.1", 100003, 4, 1, server => server.Application.Nfs41Port),
            new RpcComplianceListener("NFSv4.2", 100003, 4, 1, server => server.Application.Nfs42Port),
        };
    }
}
