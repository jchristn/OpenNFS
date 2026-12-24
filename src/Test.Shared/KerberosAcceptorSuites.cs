namespace Test.Shared
{
    using System;
    using System.Collections.Generic;
    using System.Threading;
    using System.Threading.Tasks;
    using Test.Shared.Infrastructure;
    using Test.Shared.Kerberos;
    using Touchstone.Core;

    /// <summary>
    /// The managed Kerberos V5 RPCSEC_GSS acceptor (OpenNfsManagedKerberosMechanism): cryptography vectors, RFC 4121 token
    /// rules, the multi-realm keytab acceptor and options, and one Docker case in which Linux kernel clients of two MIT KDC
    /// realms mount one server. The wire behavior and its errors are in Compliance-RPCSEC-GSS (Kerberos* cases).
    /// </summary>
    internal static class KerberosAcceptorSuites
    {
        private const string SuiteId = "KerberosAcceptorSuites";

        internal static TestSuiteDescriptor Create()
        {
            return new TestSuiteDescriptor(
                suiteId: SuiteId,
                displayName: "Managed Kerberos V5 acceptor for RPCSEC_GSS (RFC 4120, RFC 4121, RFC 3962, RFC 8009)",
                cases: new List<TestCaseDescriptor>
                {
                    Case("CryptographyMatchesRfcVectors", "RFC 3961 n-fold, RFC 3962 and RFC 8009 string-to-key and encryption vectors; every AES type round-trips and refuses another key usage", KerberosAcceptorUnitCases.CryptographyMatchesRfcVectorsAsync),
                    Case("PerMessageTokensFollowRfc4121", "RFC 4121 Sections 4.2.2 to 4.2.6: MIC and Wrap token layout, direction and AcceptorSubkey flags, checksum lengths, RRC rotation and the encrypted header copy", KerberosAcceptorUnitCases.PerMessageTokensFollowRfc4121Async),
                    Case("KeytabAcceptorChoosesKeysPerRealm", "OpenNfsKerberosKeytabAcceptor reads one keytab per realm and returns only the ticket realm's keys for the ticket's service principal", KerberosAcceptorUnitCases.KeytabAcceptorChoosesKeysPerRealmAsync),
                    Case("OptionsReplayCacheAndPrincipalSplit", "Option defaults and ranges, the in-memory replay cache, the RFC 2744 major status values, the MIT minor codes, and the principal and realm split for NfsCallerContext", KerberosAcceptorUnitCases.OptionsReplayCacheAndPrincipalSplitAsync),
                    new TestCaseDescriptor(
                        suiteId: SuiteId,
                        caseId: "LinuxKernelClientsOfTwoRealmsMountOneServer",
                        displayName: "Docker: Linux kernel clients with rpc.gssd from two MIT KDC realms mount one OpenNFS server holding a keytab per realm, NFSv3, 4.0 and 4.1 with sec=krb5, krb5i and krb5p, and move data both ways",
                        tags: new List<string> { TestCategories.Interop, TestCategories.Privileged, TestCategories.Automated },
                        skipReason: KerberosMultiRealmKernelCases.SkipReason,
                        executeAsync: KerberosMultiRealmKernelCases.KernelClientsOfTwoRealmsMountOneServerAsync),
                });
        }

        private static TestCaseDescriptor Case(string caseId, string displayName, Func<CancellationToken, Task> execute)
        {
            return new TestCaseDescriptor(
                suiteId: SuiteId,
                caseId: caseId,
                displayName: displayName,
                tags: new List<string> { TestCategories.Unit, TestCategories.Automated },
                executeAsync: execute);
        }
    }
}
