# Transport limits and hostile input

Every OpenNFS TCP listener (MOUNT, NFSv3, NLM, NSM, NFSv4.0, NFSv4.1, NFSv4.2 and the single NFS port) reads ONC RPC
records (RFC 5531 Section 11) through the same connection loop, and that loop enforces the limits below. They are bounded
by default; a host changes them with `OpenNfsServerBuilder.WithTransportLimits` and `WithMaximumConnections`.

```csharp
OpenNfsServerApplication application = new OpenNfsServerBuilder()
    .UseLocalFileSystem()
    .AddExport("/data", "/srv/data")
    .WithMaximumConnections(512)
    .WithTransportLimits(new RpcServerLimits
    {
        MaximumRecordLength = 4 * 1024 * 1024,
        RecordTimeout = TimeSpan.FromMinutes(1),
        IdleTimeout = TimeSpan.FromMinutes(10),
        WriteTimeout = TimeSpan.FromSeconds(30),
    })
    .BuildApplication(options);
```

| Setting | Default | Range | What happens at the limit |
| --- | --- | --- | --- |
| `OpenNfsServerSettings.MaximumConnections` | 256 | 1 to 65535 | Counted across all listeners of the server. A connection accepted at the limit is closed at once, before anything is read (close reason `connection_limit`). |
| `RpcServerLimits.MaximumRecordLength` | 1 MiB + 64 KiB (1114112) | 4096 to 256 MiB | A fragment header that would take the record past the limit closes the connection before any of its data is buffered (`record_too_large`). The NFSv4.1 and NFSv4.2 listeners, and the single port when either is enabled, raise it to `Nfs41MaximumIoSize` + 64 KiB when that is larger. |
| `RpcServerLimits.RecordTimeout` | 2 minutes | 1 s to 24 h | Time from the first byte of a record to its last fragment. A peer that trickles a record (or never sets the last-fragment bit) is closed (`record_timeout`), even if every read stays inside the idle timeout. |
| `RpcServerLimits.IdleTimeout` | 6 minutes | 1 s to 24 h | Silence between records. The NFSv4.1 and NFSv4.2 listeners use at least four leases (and at least 5 minutes), so clients renewing leases keep their connections (RFC 8881 2.10.11). Close reason `idle_timeout`. |
| `RpcServerLimits.WriteTimeout` | 1 minute | 1 s to 24 h | Writing one reply. A peer that stops reading is closed (`send_failed`). |
| Requests in progress per connection | 1 | fixed | The loop reads a record, answers it, then reads the next; pipelined requests wait in TCP buffers and flow control, never in server memory. |

Record data is buffered only as it arrives, in chunks of at most 64 KiB with at most doubling growth, so the memory a
connection holds is bounded by `MaximumRecordLength` and by what the peer actually sent, never by a declared fragment
length. Clients and other users of `RpcTcpTransport` get the same protection from `RpcTransportOptions.MaximumRecordLength`
(default 16 MiB + 64 KiB) and the optional `RpcTransportOptions.RecordTimeout`.

## Behind a load balancer (PROXY protocol)

A layer 4 load balancer hides the client's address. When it sends the PROXY protocol (`send-proxy` or `send-proxy-v2` in
haproxy), name it and every TCP listener, rpcbind included, reads the header:

```csharp
.UseProxyProtocol(new RpcProxyProtocolOptions { TrustedNetworks = new[] { IPNetwork.Parse("10.0.0.5/32") } })
```

- `NfsCallerContext.RemoteEndPoint` is then the client and `LocalEndPoint` the address the client connected to. Mount
  authorization, NLM lock owners, NSM records and logs use them.
- Trust only the load balancers. A trusted peer chooses the address it is seen under.
- A trusted peer must send the header within `HeaderTimeout` (5 seconds, at most 1 minute); without a valid one the connection
  is closed (`proxy_header`). `AllowMissingHeader` serves a trusted peer that sends none, for example a health check.
- A header that names no TCP address (`UNKNOWN`, `LOCAL`) leaves the load balancer's own address.
- RPC-with-TLS starts after the header and works through the load balancer.
- UDP has no such header. Clients that send `SM_NOTIFY` over UDP through a load balancer are not recognized by their address.

## Replies to malformed call headers

| Input | Reply | Reference |
| --- | --- | --- |
| `rpcvers` other than 2 | `MSG_DENIED` `RPC_MISMATCH`, low 2, high 2 | RFC 5531 Section 9 |
| Unknown program | `PROG_UNAVAIL` | RFC 5531 Section 9 |
| Unsupported program version | `PROG_MISMATCH` with the supported range | RFC 5531 Section 9 |
| Unknown procedure | `PROC_UNAVAIL` | RFC 5531 Section 9 |
| Credential body over 400 bytes, or longer than the rest of the record | `AUTH_ERROR` `AUTH_BADCRED` | RFC 5531 Sections 8.2 and 9 |
| AUTH_SYS body that does not decode (machine name over 255 bytes, more than 16 gids, cut short, trailing bytes) | `AUTH_ERROR` `AUTH_BADCRED` | RFC 5531 Appendix A |
| Verifier body over 400 bytes, or longer than the rest of the record | `AUTH_ERROR` `AUTH_BADVERF` | RFC 5531 Sections 8.2 and 9 |
| `AUTH_TLS` on a procedure other than NULL, or a probe inside TLS | `AUTH_ERROR` `AUTH_BADCRED` | RFC 9289 Section 4.1 |
| Fewer than 24 header bytes, or an unknown message type | the connection is closed | nothing to answer |

The connection stays open after each of these replies.

## Accept loops

A failed accept (for example `EMFILE` when the process is out of descriptors, or a connection reset before the accept
completed) no longer ends the listener: the loop waits 100 ms and keeps accepting.

## Fuzzing

`HardeningRpcSuites` holds seeded fuzz cases for the call-header decoder and record marking, in process and over TCP
against every listener. Each case derives its stream from `OPENNFS_FUZZ_SEED` (default 20261222) and its name, and runs
`OPENNFS_FUZZ_ITERATIONS` iterations per target (default 300; the in-process cases run 20 times that). A long run:

```
OPENNFS_FUZZ_ITERATIONS=100000 dotnet run --project src/Test.Automated -c Release --framework net10.0 -- --suite HardeningRpcSuites
```

A failure names the seed, the iteration, and the first bytes of the input.
