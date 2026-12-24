namespace Test.Shared.Kerberos
{
    using System;
    using System.Collections.Generic;
    using OpenNFS.Rpc.Security.Kerberos;

    /// <summary>
    /// Issues Kerberos service tickets the way a KDC does (RFC 4120 Section 3.3), so the managed acceptor can be driven
    /// without a KDC: a realm, an NFS service principal and one service key per AES encryption type.
    /// </summary>
    internal sealed class KerberosTestRealm
    {
        internal const string ServiceHost = "nfs.opennfs.test";

        internal const uint KeyVersion = 2;

        private const int TicketKeyUsage = 2;

        private readonly Dictionary<KerberosEncryptionType, KerberosKey> _Keys = new Dictionary<KerberosEncryptionType, KerberosKey>();

        internal KerberosTestRealm(string realm)
        {
            Realm = realm;
            foreach (KerberosEncryptionType type in AesTypes)
            {
                _Keys[type] = new KerberosKey(type, KerberosCryptography.GenerateRandomKey(type), KeyVersion);
            }
        }

        internal static KerberosEncryptionType[] AesTypes { get; } = new KerberosEncryptionType[]
        {
            KerberosEncryptionType.Aes256CtsHmacSha196,
            KerberosEncryptionType.Aes128CtsHmacSha196,
            KerberosEncryptionType.Aes256CtsHmacSha384192,
            KerberosEncryptionType.Aes128CtsHmacSha256128,
        };

        internal string Realm { get; }

        internal static KerberosPrincipalName ServicePrincipal => new KerberosPrincipalName(KerberosPrincipalName.NameServiceInstance, new string[] { "nfs", ServiceHost });

        internal KerberosKey GetServiceKey(KerberosEncryptionType type)
        {
            return _Keys[type];
        }

        internal List<KerberosKeytabEntry> CreateKeytab()
        {
            List<KerberosKeytabEntry> entries = new List<KerberosKeytabEntry>();
            foreach (KerberosKey key in _Keys.Values)
            {
                entries.Add(new KerberosKeytabEntry(Realm, ServicePrincipal, key, DateTimeOffset.UtcNow));
            }

            return entries;
        }

        /// <summary>
        /// Issues a ticket for the NFS service to <paramref name="clientName"/> of this realm.
        /// </summary>
        internal KerberosTestTicket Issue(
            string clientName,
            KerberosEncryptionType type = KerberosEncryptionType.Aes256CtsHmacSha196,
            KerberosKey? serviceKeyOverride = null,
            DateTimeOffset? startTime = null,
            DateTimeOffset? endTime = null,
            uint flags = 0,
            bool tamper = false,
            uint? keyVersionOverride = null)
        {
            DateTimeOffset now = DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.ToUnixTimeSeconds());
            KerberosKey serviceKey = serviceKeyOverride ?? _Keys[type];
            KerberosKey sessionKey = new KerberosKey(type, KerberosCryptography.GenerateRandomKey(type));
            KerberosPrincipalName client = new KerberosPrincipalName(KerberosPrincipalName.NamePrincipal, clientName.Split('/'));
            KerberosEncTicketPart part = new KerberosEncTicketPart
            {
                Flags = flags,
                SessionKey = sessionKey,
                ClientRealm = Realm,
                ClientName = client,
                AuthTime = now,
                StartTime = startTime,
                EndTime = endTime ?? now.AddHours(10),
            };
            byte[] cipher = KerberosCryptography.Encrypt(serviceKey.EncryptionType, serviceKey.KeyValue.ToArray(), TicketKeyUsage, KerberosMessageCodec.EncodeEncTicketPart(part));
            if (tamper)
            {
                cipher[cipher.Length / 2] ^= 0x5A;
            }

            KerberosTicket ticket = new KerberosTicket
            {
                Realm = Realm,
                ServerName = ServicePrincipal,
                EncryptedPart = new KerberosEncryptedData
                {
                    EncryptionType = (int)serviceKey.EncryptionType,
                    KeyVersionNumber = keyVersionOverride ?? serviceKey.KeyVersionNumber,
                    Cipher = cipher,
                },
            };
            return new KerberosTestTicket(ticket, sessionKey, Realm, client);
        }
    }
}
