# RPC-with-TLS (RFC 9289)

OpenNFS.Server and OpenNFS.Client implement RPC-with-TLS as described in [RFC 9289](https://www.rfc-editor.org/rfc/rfc9289): a client sends a NULL call with the `AUTH_TLS` credential flavor (the probe), the server answers with an `AUTH_NONE` verifier holding the string `STARTTLS`, and both sides then run a TLS 1.3 handshake on the same TCP connection. All later RPCs on that connection travel inside the TLS session. TLS is off by default; nothing changes on the wire until a host calls `UseTls`.

## What the server does

| Behavior | Reference |
| --- | --- |
| Answers the `AUTH_TLS` NULL probe with `MSG_ACCEPTED`, `SUCCESS`, and the `STARTTLS` verifier, then waits for a TLS ClientHello on the same connection. | RFC 9289 Section 4.1 |
| Without TLS configured, answers the probe like an ordinary NULL call (empty `AUTH_NONE` verifier, as Linux knfsd does), so the client knows TLS is not offered and the connection stays usable in cleartext. | RFC 9289 Section 4.1 |
| Rejects `AUTH_TLS` on any procedure other than NULL, a probe with a non-empty credential body, and a probe inside an established TLS session with `MSG_DENIED` / `AUTH_ERROR` / `AUTH_BADCRED`. | RFC 9289 Section 4.1 |
| Negotiates TLS 1.3 only, with ALPN `sunrpc`, no renegotiation, and no 0-RTT data. A client that offers only TLS 1.2, or does not offer ALPN `sunrpc`, fails the handshake. | RFC 9289 Sections 5 and 8.2 |
| Always requests a client certificate. In `Optional` mode a client without one is accepted; in `Required` mode it is refused. | RFC 9289 Sections 5.2.1 and 5.2.2 |
| Drops the connection without a reply when anything other than a TLS ClientHello follows the `STARTTLS` reply. | RFC 9289 Section 5.1.1 |
| On a listener that requires TLS, answers every cleartext call except the probe with `MSG_DENIED` / `AUTH_ERROR` / `AUTH_TOOWEAK`. | RFC 5531 Section 9 (`AUTH_TOOWEAK`: the credential is too weak for this server) |
| Reports every security decision (established, handshake failed, not offered, cleartext refused, first cleartext call on a connection) to the host's audit callback with the peer address. | RFC 9289 Section 6.1 |

## Server setup

### Certificates

The server needs an X.509 certificate with its private key. RFC 9289 Section 5.2 asks for a `subjectAltName` with the DNS name (or IP address) clients use to reach the server. The extended key usage `id-kp-rpcTLSServer` (1.3.6.1.5.5.7.3.34) is optional; Linux clients accept the usual `serverAuth`.

A private CA for testing:

```sh
# CA
openssl req -x509 -newkey rsa:3072 -nodes -days 365 -subj "/CN=Example RPC-with-TLS CA" \
  -keyout ca.key -out ca.pem \
  -addext "basicConstraints=critical,CA:TRUE" -addext "keyUsage=critical,keyCertSign,cRLSign"

# Server certificate for nfs.example.test
openssl req -newkey rsa:3072 -nodes -subj "/CN=nfs.example.test" -keyout server.key -out server.csr
openssl x509 -req -in server.csr -CA ca.pem -CAkey ca.key -CAcreateserial -days 180 -out server.pem \
  -extfile <(printf "subjectAltName=DNS:nfs.example.test\nextendedKeyUsage=serverAuth,1.3.6.1.5.5.7.3.34\n")

# Client certificate for mutual TLS
openssl req -newkey rsa:3072 -nodes -subj "/CN=client1.example.test" -keyout client.key -out client.csr
openssl x509 -req -in client.csr -CA ca.pem -CAkey ca.key -CAcreateserial -days 180 -out client.pem \
  -extfile <(printf "subjectAltName=DNS:client1.example.test\nextendedKeyUsage=clientAuth,1.3.6.1.5.5.7.3.33\n")
```

### Enabling TLS

```csharp
using System.Security.Cryptography.X509Certificates;
using OpenNFS.Rpc.Transport.Tls;
using OpenNFS.Server;

RpcTlsServerOptions tls = RpcTlsServerOptions.FromPemFiles("server.pem", "server.key");
tls.ClientCertificateMode = RpcTlsClientCertificateMode.Optional; // or Required for mutual TLS only

// Trust client certificates issued by the private CA (instead of the system store).
X509ChainPolicy trust = new X509ChainPolicy
{
    TrustMode = X509ChainTrustMode.CustomRootTrust,
    RevocationMode = X509RevocationMode.NoCheck,
};
trust.CustomTrustStore.Add(X509Certificate2.CreateFromPem(File.ReadAllText("ca.pem")));
tls.ClientCertificateChainPolicy = trust;

// Optional: the host decides about each presented client certificate.
tls.ClientCertificateValidator = context =>
    context.PolicyErrors == System.Net.Security.SslPolicyErrors.None
    && context.Certificate.GetNameInfo(X509NameType.DnsName, false).EndsWith(".example.test", StringComparison.Ordinal);

// RFC 9289 Section 6.1: keep an audit trail of security mode decisions.
tls.AuditCallback = record => logger.LogInformation("{Outcome} {Listener} {Peer} {Security}", record.Outcome, record.Listener, record.RemoteEndpoint, record.Security);

OpenNfsServerApplication application = new OpenNfsServerBuilder()
    .UseLocalFileSystem()
    .AddExport("/data", "/srv/data")
    .UseTls(tls, requireTlsOn: OpenNfsListeners.AllNfs) // MOUNT, NLM, and NSM stay cleartext-capable
    .BuildApplication(new OpenNfsServerApplicationOptions { EnableNfs41 = true, EnableNfs42 = true });
```

`UseTls` makes every listener (NFSv3, MOUNT, NLM, NSM, NFSv4.0, 4.1, 4.2, and the single NFS port) answer the probe and upgrade. `requireTlsOn` names the listeners that refuse cleartext calls; the default, `OpenNfsListeners.None`, keeps TLS optional everywhere. Whether a client also protects its MOUNT, NLM, and NSM traffic depends on the client; requiring TLS on those listeners refuses every client that sends them in cleartext, so check your clients before adding `Mount`, `Nlm`, or `Nsm`, or use NFSv4, which needs none of them.

| Setting | Default | Notes |
| --- | --- | --- |
| `RpcTlsServerOptions.ServerCertificate` | (required) | Must carry a private key. `FromPemFiles` accepts a combined PEM or separate certificate and key files. |
| `ServerCertificateChain` | null | Intermediate certificates sent with the server certificate. |
| `ClientCertificateMode` | `Optional` | `Required` refuses clients without a certificate. |
| `ClientCertificateChainPolicy` | null (system trust) | Chain policy used to validate client certificates. |
| `ClientCertificateValidator` | null | When set, its verdict decides for every presented client certificate (it sees the chain errors); exceptions it throws reject the client. When null, a presented certificate must validate without errors. |
| `HandshakeTimeout` | 30 s (1 s to 10 min) | Handshakes that take longer are dropped and audited as failed. |
| `AuditCallback` | null | Called for every security decision; must not block. |

### The security of the current call

Hosts see the outcome of the handshake on every request through the caller context:

```csharp
public Task<NfsReadFileResponse> ReadFileAsync(NfsReadFileRequest request)
{
    NfsCallerContext? caller = request.Caller;
    if (caller is not null && caller.Transport == NfsTransportKind.Tls && caller.ClientCertificate is X509Certificate2 certificate)
    {
        // Authorize by client certificate, for example map the certificate subject to a tenant.
    }
    ...
}
```

`NfsCallerContext.Transport` is `NfsTransportKind.Tls` and `ClientCertificate` is the certificate the client presented (null when it sent none) on the NFSv3, MOUNT, NLM, NFSv4.0, NFSv4.1 and NFSv4.2 paths and on the single NFS port. The connection loop records the full handshake outcome on the `RpcConnectionInfo` it attaches to every `RpcMessageEnvelope` (`envelope.Connection.Security`), and the caller context is built from it.

`RpcTransportSecurity` (namespace `OpenNFS.Rpc.Transport`) exposes `IsTlsProtected`, `Protocol` (`SslProtocols.Tls13`), `CipherSuite`, `ApplicationProtocol` (`sunrpc`), `ClientCertificate`, `ServerCertificate`, and `IsClientAuthenticated`. `RpcTransportSecurity.Current` returns the same value for the call in progress from any code that runs for it (it is an `AsyncLocal`); outside an RPC, and on cleartext connections, it is `RpcTransportSecurity.Cleartext`, never null.

## Client setup (OpenNFS.Client)

```csharp
using OpenNFS.Client;
using OpenNFS.Rpc.Transport.Tls;

RpcTlsClientOptions tls = new RpcTlsClientOptions("nfs.example.test")
{
    ClientCertificate = X509Certificate2.CreateFromPemFile("client.pem", "client.key"), // omit for server-only TLS
    ServerCertificateChainPolicy = trust,                                                // or null for the system store
};

await using OpenNfsClient client = new OpenNfsClientBuilder()
    .WithServer("nfs.example.test", 2049)
    .WithTls(tls)
    .Build();
```

Every new pooled TCP connection sends the probe for the program and version of its first call and upgrades before that call goes out. With TLS configured the client never falls back to UDP. `RequireTls` (default true) makes a server that does not offer TLS an error (`RpcTlsNegotiationException`); set it to false to continue in cleartext. NFSv4.1 sessions take the same options through `OpenNfsV41ClientSessionOptions.Tls`, and `OpenNfsV41ClientSession.TransportSecurity` reports the result. `RpcTlsClient.StartTlsAsync` runs the probe and handshake on any stream for custom transports.

## Linux kernel client (tlshd)

The Linux NFS client (kernel 6.5 or later) hands the TLS handshake to the user-space daemon `tlshd` from [ktls-utils](https://github.com/oracle/ktls-utils), which then installs kernel TLS (kTLS) on the socket. The kernel needs both:

- `CONFIG_NET_HANDSHAKE=y` (the handshake upcall), and
- `CONFIG_TLS=y` or `=m` (kernel TLS; tlshd fails without it).

Check with `zcat /proc/config.gz | grep -E 'CONFIG_TLS=|CONFIG_NET_HANDSHAKE='` or `grep -E 'CONFIG_TLS=|CONFIG_NET_HANDSHAKE=' /boot/config-$(uname -r)`.

`/etc/tlshd.conf` (ktls-utils 0.11 or later; older releases use the same keys under `[authenticate]`):

```ini
[debug]
loglevel=1
tls=1
nl=0

[authenticate.client]
x509.truststore=/etc/pki/nfs/ca.pem
x509.certificate=/etc/pki/nfs/client.pem
x509.private_key=/etc/pki/nfs/client.key
```

```sh
systemctl enable --now tlshd           # or: tlshd -s -c /etc/tlshd.conf &
mount -t nfs -o vers=4.2,xprtsec=tls  nfs.example.test:/ /mnt/nfs   # server authentication only
mount -t nfs -o vers=4.2,xprtsec=mtls nfs.example.test:/ /mnt/nfs   # also presents client.pem
```

tlshd checks the server certificate against `x509.truststore` and the host name given to `mount`, so the certificate needs a `subjectAltName` for that name. `xprtsec=mtls` fails unless `x509.certificate` and `x509.private_key` are set.

### Docker Desktop

The Docker Desktop kernel on macOS (checked on `7.0.14-linuxkit`) has `CONFIG_NET_HANDSHAKE=y` but `# CONFIG_TLS is not set`, and it ships no loadable modules, so `modprobe tls` cannot help. tlshd can receive the handshake upcall there but cannot install kTLS on the socket, so `mount -o xprtsec=tls` and `xprtsec=mtls` cannot work. `TransportInteropSuites/LinuxKernelClientMountsWithXprtsecTls` and `...Mtls` probe the Docker kernel and skip with that reason; they run on a Linux host whose kernel has both options (for example Fedora 39+, RHEL 9.4+, Ubuntu 24.04+). The OpenNFS.Client-based cases in `RpcTlsSuites` cover the protocol meanwhile.

## Platform note: macOS

The .NET TLS stack on macOS does not offer TLS 1.3 to `SslStream`, and RFC 9289 forbids earlier versions, so an OpenNFS server or client running on macOS cannot complete an RPC-with-TLS handshake (it fails with "The requested security protocol is not supported"). Linux (OpenSSL) works. Windows (SChannel, Windows 11 / Server 2022 or later) offers TLS 1.3 but has not been tested. The handshake cases in `RpcTlsSuites` skip on macOS with that reason; `scripts/interop/tls/run-tls-suites-in-linux.sh` runs them in a Linux .NET SDK container.

## Tests

- `RpcTlsSuites`: probe and `STARTTLS`, the client certificate in `NfsCallerContext` for NFSv3 and NFSv4.0 calls over mutual TLS, not-offered reply, `AUTH_BADCRED` cases, `AUTH_TOOWEAK` on required listeners, TLS 1.3 and ALPN enforcement, spurious data after `STARTTLS`, OpenNFS.Client mount and READDIR over TLS, `RpcTransportSecurity.Current` inside the file system, optional and required mutual TLS, the host validator, NFSv4.1 sessions over TLS, and TLS on the single NFS port.
- `TransportInteropSuites`: the Linux kernel client with tlshd (`xprtsec=tls`, `xprtsec=mtls`), skipped when the Docker kernel lacks kTLS.
