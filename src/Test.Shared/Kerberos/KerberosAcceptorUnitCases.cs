namespace Test.Shared.Kerberos
{
    using System;
    using System.Buffers.Binary;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Security.Cryptography;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Rpc.Security.Kerberos;
    using OpenNFS.Rpc.Security.RpcSecGss;
    using OpenNFS.Server.Internal;
    using Test.Shared.Compliance;

    /// <summary>
    /// Known-answer and rule checks for the managed Kerberos code: RFC 3961 n-fold, RFC 3962 and RFC 8009 string-to-key
    /// and encryption vectors, the RFC 4121 MIC and Wrap token rules, keytab handling, the multi-realm keytab acceptor,
    /// option ranges, the replay cache and the principal split that feeds NfsCallerContext.
    /// </summary>
    internal static class KerberosAcceptorUnitCases
    {
        private const string AthenaSalt = "ATHENA.MIT.EDUraeburn";

        internal static Task CryptographyMatchesRfcVectorsAsync(CancellationToken cancellationToken)
        {
            Expect("be072631276b1955", KerberosCryptography.NFold(Encoding.ASCII.GetBytes("012345"), 8), "RFC 3961 A.1 64-fold(\"012345\")");
            Expect("78a07b6caf85fa", KerberosCryptography.NFold(Encoding.ASCII.GetBytes("password"), 7), "RFC 3961 A.1 56-fold(\"password\")");
            Expect("6b65726265726f737b9b5b2b93132b93", KerberosCryptography.NFold(Encoding.ASCII.GetBytes("kerberos"), 16), "RFC 3961 A.1 128-fold(\"kerberos\")");
            Expect("42263c6e89f4fc28b8df68ee09799f15", KerberosCryptography.StringToKey(KerberosEncryptionType.Aes128CtsHmacSha196, "password", AthenaSalt, 1), "RFC 3962 B aes128, 1 iteration");
            Expect("fe697b52bc0d3ce14432ba036a92e65bbb52280990a2fa27883998d72af30161", KerberosCryptography.StringToKey(KerberosEncryptionType.Aes256CtsHmacSha196, "password", AthenaSalt, 1), "RFC 3962 B aes256, 1 iteration");
            Expect("55a6ac740ad17b4846941051e1e8b0a7548d93b0ab30a8bc3ff16280382b8c2a", KerberosCryptography.StringToKey(KerberosEncryptionType.Aes256CtsHmacSha196, "password", AthenaSalt, 1200), "RFC 3962 B aes256, 1200 iterations");
            byte[] salt = Concat(Convert.FromHexString("10df9dd783e5bc8acea1730e74355f61"), Encoding.ASCII.GetBytes(AthenaSalt));
            Expect("089bca48b105ea6ea77ca5d2f39dc5e7", KerberosCryptography.StringToKey(KerberosEncryptionType.Aes128CtsHmacSha256128, "password", salt, null), "RFC 8009 A aes128-sha256 string-to-key");
            Expect("45bd806dbf6a833a9cffc1c94589a222367a79bc21c413718906e9f578a78467", KerberosCryptography.StringToKey(KerberosEncryptionType.Aes256CtsHmacSha384192, "password", salt, null), "RFC 8009 A aes256-sha384 string-to-key");
            byte[] key = Convert.FromHexString("3705d96080c17728a0e800eab6e0d23c");
            byte[] cipher = KerberosCryptography.Encrypt(KerberosEncryptionType.Aes128CtsHmacSha256128, key, 2, ReadOnlySpan<byte>.Empty, Convert.FromHexString("7e5895eaf2672435bad817f545a37148"));
            Expect("ef85fb890bb8472f4dab20394dca781dad877eda39d50c870c0d5a0a8e48c718", cipher, "RFC 8009 A aes128-sha256 encryption of the empty plaintext");
            Require(KerberosCryptography.TryDecrypt(KerberosEncryptionType.Aes128CtsHmacSha256128, key, 2, cipher, out byte[]? plain) && plain!.Length == 0, "The RFC 8009 vector must decrypt to the empty plaintext.");
            foreach (KerberosEncryptionType type in KerberosTestRealm.AesTypes)
            {
                byte[] random = KerberosCryptography.GenerateRandomKey(type);
                for (int length = 0; length < 40; length++)
                {
                    byte[] plaintext = RandomNumberGenerator.GetBytes(length);
                    byte[] encrypted = KerberosCryptography.Encrypt(type, random, 24, plaintext);
                    Require(KerberosCryptography.TryDecrypt(type, random, 24, encrypted, out byte[]? decrypted) && decrypted!.AsSpan().SequenceEqual(plaintext), type + " length " + length + " must round-trip.");
                    Require(!KerberosCryptography.TryDecrypt(type, random, 22, encrypted, out byte[]? _), type + " must refuse another key usage.");
                }
            }

            return Task.CompletedTask;
        }

        internal static Task PerMessageTokensFollowRfc4121Async(CancellationToken cancellationToken)
        {
            foreach (KerberosEncryptionType type in KerberosTestRealm.AesTypes)
            {
                byte[] key = KerberosCryptography.GenerateRandomKey(type);
                byte[] message = Encoding.ASCII.GetBytes("RPCSEC_GSS header through the credential");

                // Section 4.2.6.1: TOK_ID 04 04, flags, five FF filler octets, SND_SEQ, checksum.
                byte[] mic = KerberosPerMessageToken.GetMic(type, key, sentByAcceptor: true, acceptorSubkey: false, 0x0102030405060708UL, message);
                Require(mic[0] == 0x04 && mic[1] == 0x04 && mic[2] == KerberosPerMessageToken.FlagSentByAcceptor && mic.AsSpan(3, 5).ToArray().All(octet => octet == 0xFF), type + ": MIC header " + Convert.ToHexString(mic.AsSpan(0, 8)));
                Require(BinaryPrimitives.ReadUInt64BigEndian(mic.AsSpan(8)) == 0x0102030405060708UL, type + ": SND_SEQ must be big-endian in octets 8 to 15.");
                Require(mic.Length == 16 + (type == KerberosEncryptionType.Aes256CtsHmacSha384192 ? 24 : type == KerberosEncryptionType.Aes128CtsHmacSha256128 ? 16 : 12), type + ": checksum length " + (mic.Length - 16));
                Require(KerberosPerMessageToken.VerifyMic(type, key, fromAcceptor: true, acceptorSubkey: false, message, mic), type + ": the acceptor MIC must verify.");
                Require(!KerberosPerMessageToken.VerifyMic(type, key, fromAcceptor: false, acceptorSubkey: false, message, mic), type + ": an acceptor MIC must not verify as an initiator MIC (Section 4.2.2).");
                Require(!KerberosPerMessageToken.VerifyMic(type, key, fromAcceptor: true, acceptorSubkey: true, message, mic), type + ": a MIC without AcceptorSubkey must not verify for an acceptor-subkey context.");
                Require(!KerberosPerMessageToken.VerifyMic(type, key, fromAcceptor: true, acceptorSubkey: false, Encoding.ASCII.GetBytes("other"), mic), type + ": a MIC must not verify for another message.");

                // Section 4.2.6.2: TOK_ID 05 04, Sealed, filler FF, EC, RRC; any RRC is accepted (Section 4.2.5).
                byte[] plaintext = RandomNumberGenerator.GetBytes(1000);
                byte[] wrap = KerberosPerMessageToken.Wrap(type, key, sentByAcceptor: false, acceptorSubkey: false, 9, plaintext);
                Require(wrap[0] == 0x05 && wrap[1] == 0x04 && wrap[2] == KerberosPerMessageToken.FlagSealed && wrap[3] == 0xFF && BinaryPrimitives.ReadUInt16BigEndian(wrap.AsSpan(4)) == 0 && BinaryPrimitives.ReadUInt16BigEndian(wrap.AsSpan(6)) == 0, type + ": Wrap header " + Convert.ToHexString(wrap.AsSpan(0, 8)));
                foreach (int rotation in new[] { 0, 1, 16, 28, 1000, 65535 })
                {
                    byte[] rotated = rotation == 0 ? wrap : RpcSecGssKerberosComplianceCases.Rotate(wrap, rotation);
                    Require(KerberosPerMessageToken.TryUnwrap(type, key, fromAcceptor: false, acceptorSubkey: false, rotated, out byte[]? unwrapped, out bool confidential) && confidential && unwrapped!.AsSpan().SequenceEqual(plaintext), type + ": a Wrap token rotated by RRC " + rotation + " must unwrap.");
                }

                Require(!KerberosPerMessageToken.TryUnwrap(type, key, fromAcceptor: true, acceptorSubkey: false, wrap, out byte[]? _, out bool _), type + ": an initiator Wrap token must not unwrap as an acceptor token.");
                byte[] damaged = (byte[])wrap.Clone();
                damaged[damaged.Length - 3] ^= 0x01;
                Require(!KerberosPerMessageToken.TryUnwrap(type, key, fromAcceptor: false, acceptorSubkey: false, damaged, out byte[]? _, out bool _), type + ": a damaged Wrap token must not unwrap.");
                byte[] headerChanged = (byte[])wrap.Clone();
                headerChanged[15] ^= 0x01;
                Require(!KerberosPerMessageToken.TryUnwrap(type, key, fromAcceptor: false, acceptorSubkey: false, headerChanged, out byte[]? _, out bool _), type + ": a Wrap token whose SND_SEQ differs from the encrypted header copy must not unwrap (Section 4.2.4).");
            }

            return Task.CompletedTask;
        }

        internal static async Task KeytabAcceptorChoosesKeysPerRealmAsync(CancellationToken cancellationToken)
        {
            KerberosTestRealm alpha = new KerberosTestRealm("ALPHA.TEST");
            KerberosTestRealm beta = new KerberosTestRealm("BETA.TEST");
            string directory = Path.Combine(Path.GetTempPath(), "OpenNFS.KerberosKeytabs", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            try
            {
                string alphaPath = Path.Combine(directory, "alpha.keytab");
                string betaPath = Path.Combine(directory, "beta.keytab");
                File.WriteAllBytes(alphaPath, KerberosKeytab.Write(alpha.CreateKeytab()));
                File.WriteAllBytes(betaPath, KerberosKeytab.Write(beta.CreateKeytab()));
                OpenNfsKerberosKeytabAcceptor acceptor = OpenNfsKerberosKeytabAcceptor.FromFiles(new[] { "FILE:" + alphaPath, betaPath });
                Require(acceptor.Entries.Count == 8, "Two keytabs of four keys must give eight entries; got " + acceptor.Entries.Count + ".");
                KerberosPrincipalName service = KerberosTestRealm.ServicePrincipal;
                IReadOnlyList<KerberosKey> alphaKeys = await acceptor.GetServiceKeysAsync(new OpenNfsKerberosKeyRequest("alpha.test", new KerberosPrincipalName(2, new[] { "NFS", KerberosTestRealm.ServiceHost.ToUpperInvariant() }), KerberosEncryptionType.Aes256CtsHmacSha196, 2, null, null), cancellationToken).ConfigureAwait(false);
                Require(alphaKeys.Count == 4 && alphaKeys.Any(key => key.KeyValue.SequenceEqual(alpha.GetServiceKey(KerberosEncryptionType.Aes256CtsHmacSha196).KeyValue)) && !alphaKeys.Any(key => key.KeyValue.SequenceEqual(beta.GetServiceKey(KerberosEncryptionType.Aes256CtsHmacSha196).KeyValue)), "The ALPHA.TEST request (matched case-insensitively) must return ALPHA.TEST's keys only.");
                IReadOnlyList<KerberosKey> none = await acceptor.GetServiceKeysAsync(new OpenNfsKerberosKeyRequest("GAMMA.TEST", service, KerberosEncryptionType.Aes256CtsHmacSha196, 2, null, null), cancellationToken).ConfigureAwait(false);
                Require(none.Count == 0, "A realm with no keytab must get no keys.");
                IReadOnlyList<KerberosKey> otherService = await acceptor.GetServiceKeysAsync(new OpenNfsKerberosKeyRequest("BETA.TEST", new KerberosPrincipalName(2, new[] { "cifs", KerberosTestRealm.ServiceHost }), KerberosEncryptionType.Aes256CtsHmacSha196, 2, null, null), cancellationToken).ConfigureAwait(false);
                Require(otherService.Count == 0, "Another service principal of the realm must get no keys.");
                Require(await acceptor.AuthorizePrincipalAsync(new OpenNfsKerberosPrincipalContext("ALPHA.TEST", new KerberosPrincipalName(1, new[] { "alice" }), "ALPHA.TEST", service, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddHours(1), 0, null, null), cancellationToken).ConfigureAwait(false), "Without an authorizer every principal is accepted.");
                Require(ThrowsOf<InvalidDataException>(() => OpenNfsKerberosKeytabAcceptor.FromFiles(new[] { CreateFile(directory, "bad.keytab", new byte[] { 0x01, 0x02, 0x03 }) })), "A file that is not a keytab must be refused with InvalidDataException.");
            }
            finally
            {
                Directory.Delete(directory, recursive: true);
            }
        }

        internal static async Task OptionsReplayCacheAndPrincipalSplitAsync(CancellationToken cancellationToken)
        {
            OpenNfsKerberosKeytabAcceptor acceptor = new OpenNfsKerberosKeytabAcceptor(Array.Empty<KerberosKeytabEntry>());
            OpenNfsManagedKerberosMechanismOptions options = new OpenNfsManagedKerberosMechanismOptions(acceptor);
            Require(options.MaximumClockSkew == TimeSpan.FromMinutes(5) && options.IdleContextLifetime == TimeSpan.FromHours(1) && options.MaximumContexts == 16384 && options.EncryptionTypes.Count == 4 && options.ReplayCache is OpenNfsKerberosInMemoryReplayCache, "Option defaults.");
            Require(ThrowsOf<ArgumentOutOfRangeException>(() => options.MaximumClockSkew = TimeSpan.FromSeconds(-1)) && ThrowsOf<ArgumentOutOfRangeException>(() => options.MaximumClockSkew = TimeSpan.FromHours(2)), "MaximumClockSkew range.");
            Require(ThrowsOf<ArgumentOutOfRangeException>(() => options.IdleContextLifetime = TimeSpan.Zero) && ThrowsOf<ArgumentOutOfRangeException>(() => options.MaximumContexts = 0), "IdleContextLifetime and MaximumContexts ranges.");
            Require(ThrowsOf<ArgumentException>(() => options.EncryptionTypes = new[] { KerberosEncryptionType.Rc4Hmac }) && ThrowsOf<ArgumentNullException>(() => options.Acceptor = null!), "EncryptionTypes must name an implemented type; Acceptor cannot be null.");

            OpenNfsKerberosInMemoryReplayCache cache = new OpenNfsKerberosInMemoryReplayCache();
            Require(await cache.TryAddAsync("a", DateTimeOffset.UtcNow.AddMinutes(1), cancellationToken).ConfigureAwait(false), "A new authenticator is fresh.");
            Require(!await cache.TryAddAsync("a", DateTimeOffset.UtcNow.AddMinutes(1), cancellationToken).ConfigureAwait(false), "The same authenticator again is a replay.");
            Require(await cache.TryAddAsync("b", DateTimeOffset.UtcNow.AddSeconds(-1), cancellationToken).ConfigureAwait(false) && await cache.TryAddAsync("b", DateTimeOffset.UtcNow.AddMinutes(1), cancellationToken).ConfigureAwait(false), "An expired entry no longer counts as a replay.");

            Require(OpenNfsManagedKerberosMechanism.GetMinorStatus(37) == 0x96C73A25U, "KRB_AP_ERR_SKEW must map to the MIT krb5 code 0x96C73A25 (-1765328347).");
            Require((uint)RpcSecGssMajorStatus.DefectiveToken == 0x00090000U && (uint)RpcSecGssMajorStatus.DefectiveCredential == 0x000A0000U && (uint)RpcSecGssMajorStatus.NoCredentials == 0x00070000U && (uint)RpcSecGssMajorStatus.BadSignature == 0x00060000U, "Major status values must be the RFC 2744 Section 3.9.1 C bindings.");

            NfsCallerContextFactory.SplitPrincipal("alice@ALPHA.TEST", null, out string name, out string? realm);
            Require(name == "alice" && realm == "ALPHA.TEST", "alice@ALPHA.TEST splits into alice and ALPHA.TEST.");
            NfsCallerContextFactory.SplitPrincipal("nfs/host.example.test@BETA.TEST", null, out name, out realm);
            Require(name == "nfs/host.example.test" && realm == "BETA.TEST", "A service principal splits at the last @.");
            NfsCallerContextFactory.SplitPrincipal("odd\\@name@GAMMA.TEST", null, out name, out realm);
            Require(name == "odd\\@name" && realm == "GAMMA.TEST", "An escaped @ (RFC 1964 Section 2.1.1) is part of the name.");
            NfsCallerContextFactory.SplitPrincipal("noRealm", null, out name, out realm);
            Require(name == "noRealm" && realm is null, "A principal without @ has no realm.");
            NfsCallerContextFactory.SplitPrincipal("carol@BETA.TEST", "REPORTED.TEST", out name, out realm);
            Require(name == "carol" && realm == "REPORTED.TEST", "A realm the mechanism reports wins.");
        }

        private static string CreateFile(string directory, string name, byte[] content)
        {
            string path = Path.Combine(directory, name);
            File.WriteAllBytes(path, content);
            return path;
        }

        private static bool ThrowsOf<TException>(Action action)
            where TException : Exception
        {
            try
            {
                action();
                return false;
            }
            catch (TException)
            {
                return true;
            }
        }

        private static void Expect(string expectedHex, byte[] actual, string label)
        {
            Require(string.Equals(expectedHex, Convert.ToHexString(actual).ToLowerInvariant(), StringComparison.Ordinal), label + " must match the RFC vector; got " + Convert.ToHexString(actual).ToLowerInvariant() + ".");
        }

        private static byte[] Concat(byte[] first, byte[] second)
        {
            byte[] result = new byte[first.Length + second.Length];
            first.CopyTo(result, 0);
            second.CopyTo(result, first.Length);
            return result;
        }

        private static void Require(bool condition, string message)
        {
            if (!condition)
            {
                throw new InvalidOperationException(message);
            }
        }
    }
}
