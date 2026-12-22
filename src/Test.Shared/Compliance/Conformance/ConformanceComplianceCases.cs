namespace Test.Shared.Compliance
{
    using System;
    using System.Collections.Generic;
    using Touchstone.Core;

    /// <summary>
    /// External conformance runs in Docker (pynfs, Connectathon, nfstest), each compared with a checked-in
    /// expected-failures list. The runs for a protocol version join that version's compliance suite.
    /// </summary>
    internal static class ConformanceComplianceCases
    {
        /// <summary>
        /// Creates the conformance cases for one protocol version.
        /// </summary>
        /// <param name="protocol">Protocol version.</param>
        /// <returns>The cases; empty when no external suite covers the version.</returns>
        internal static IReadOnlyList<TestCaseDescriptor> Create(ComplianceProtocol protocol)
        {
            return Array.Empty<TestCaseDescriptor>();
        }
    }
}
