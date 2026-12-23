# Decode hardening

This note covers how OpenNFS treats malformed and hostile procedure arguments, the part of a call after the RPC call
header. The RPC header itself (rpcvers, credential and verifier lengths, record marking) is covered elsewhere.

## Replies to arguments that cannot be decoded

| Program | Argument that is not a valid XDR encoding | Reference |
| --- | --- | --- |
| NFSv3, MOUNT v3, NLM v4, NSM, portmapper v2, rpcbind v3/v4 | `GARBAGE_ARGS` | RFC 5531 Section 9 |
| NULL procedure of any program, called with argument bytes | `GARBAGE_ARGS` | RFC 1813 Section 3.3.0, RFC 1833 |
| NFSv4.x COMPOUND whose header (tag, minorversion, numops) does not decode | `GARBAGE_ARGS` | RFC 5531 Section 9 |
| NFSv4.x COMPOUND with bytes after the last declared operation | `GARBAGE_ARGS` | RFC 8881 Section 15.1.1.1 (pre-parse) |
| NFSv4.x operation that does not decode | the results so far, then that operation with `NFS4ERR_BADXDR` | RFC 7530 Sections 13.1.1.1 and 15.2.4, RFC 8881 Section 15.1.1.1 |
| NFSv4.x operation number outside the minor version, including `OP_ILLEGAL` (10044) itself | `OP_ILLEGAL` with `NFS4ERR_OP_ILLEGAL`, and decoding stops | RFC 7530 Section 15.2.4, RFC 8881 Section 15.1.3.4 |
| NFSv4.x PUTFH of a handle longer than `NFS4_FHSIZE` (128) | `NFS4ERR_BADHANDLE` | RFC 8881 Section 15.1.2.1 |
| NFSv4.x component name that is not UTF-8 | `NFS4ERR_INVAL` | RFC 7530 Section 12.7, RFC 8881 Section 14.5 |
| NFSv4.0 component name with a NUL, or only whitespace | `NFS4ERR_BADNAME` | RFC 7530 Section 12.7 |
| RPCSEC_GSS credential that does not decode, or has an unknown version, gss_proc, or service | `AUTH_BADCRED` | RFC 2203 Section 5.3.3.3 |
| RPCSEC_GSS integrity or privacy body that does not decode, verify, or unwrap, or whose sequence number is not the credential's | `GARBAGE_ARGS` | RFC 2203 Section 5.3.3.4 |
| RPCSEC_GSS_INIT arguments that are not one token | `GARBAGE_ARGS` | RFC 2203 Section 5.2.2 |

An NFSv3 file handle longer than `NFS3_FHSIZE` (64) is not a valid encoding of `nfs_fh3` (an `opaque<64>`), so it is
`GARBAGE_ARGS`, as on the Linux server. An empty NFSv3 handle is `NFS3ERR_BADHANDLE`; any other handle within 64 bytes
that the server never issued is `NFS3ERR_STALE`.

## Arguments that decode but name nothing

A decoded argument must still never reach a host API that throws on it. These are statuses, never `SYSTEM_ERR`:

| Argument | Reply | Reference |
| --- | --- | --- |
| An NFSv4.0 or NFSv4.1 handle of a length or prefix the provider never writes (`IsMalformed`) | `NFS4ERR_BADHANDLE` | RFC 7530 Section 4.2.3, RFC 8881 Section 15.1.2.1 |
| A handle whose MAC does not verify, or an intrinsic handle with an empty or relative export path, an empty source path, or half a stable identity | `NFS3ERR_STALE` / `NFS4ERR_STALE` | RFC 1813 Section 2.6, RFC 8881 Section 15.1.2.7 |
| NFSv4.0 READDIR asking for attributes an entry cannot encode | the encoder's status, such as `NFS4ERR_ATTRNOTSUPP` | RFC 7530 Section 16.24.4 |
| NFSv3 call on a `LocalNfsFileSystem` export that meets a host permission or I/O error the handler does not map | `NFS3ERR_ACCES`, `NFS3ERR_STALE`, or `NFS3ERR_IO` | RFC 1813 Section 2.6 |

This layer only makes sure a malformed handle is refused instead of throwing. Whether a well-formed handle may be used
at all is decided afterwards: intrinsic and durable handles carry an HMAC under the server secret, and every resolved
handle must lie inside a configured export. See [filehandles.md](filehandles.md).

## Strict XDR decoding

The generated codecs for NFSv3, NFSv4.0, NFSv4.1, and NFSv4.2 reject an enum value that is not a declared member
(RFC 4506 Section 4.3) and a union discriminant that selects no arm when the union has no default (RFC 4506 Section
4.15). The status and operation-number enums (`nfsstat3`, `nfsstat4`, `nfs_opnum4`, `nfs_cb_opnum4`, `mountstat3`,
`nlm4_stats`, `res`, `layouttype4`) stay open so a value added later still decodes. The setting is `strictDecoding`
and `openEnums` per project in `src/OpenNFS.XdrGen/xdrgen.json`.

## Limits

| Limit | Value | Where |
| --- | --- | --- |
| Operations decoded per NFSv4.0 or NFSv4.2 COMPOUND | 1024; the next is `NFS4ERR_RESOURCE` | `Nfs40CompoundDecoder.MaximumOperations`, `Nfs42CompoundDecoder.MaximumOperations` |
| Operations per NFSv4.1 or NFSv4.2 COMPOUND on a session | the session's `ca_maxoperations` (64 by default); more is `NFS4ERR_TOO_MANY_OPS` from SEQUENCE | RFC 8881 Section 18.46.3 |
| Bytes returned by one NFSv3 READ | 1 MiB (`rtmax`) | `Nfs3FsInfoProcedureHandler.DefaultTransferMaximum` |
| Bytes returned by one NFSv4.0 READ | 1 MiB (`FATTR4_MAXREAD`) | `Nfs40CompoundReadIoOperations.MaximumReadCount` |
| Bytes returned by one NFSv4.2 READ_PLUS | 1 MiB | `Nfs42CompoundExecutor` |
| Read buffer in `LocalNfsFileSystem` | the bytes the file can supply, never the requested count | `LocalNfsFileSystem.ReadFileAsync` |

No decoder sizes an allocation from a wire count before the bytes behind it are present: XDR array counts are checked
against the remaining payload, and the COMPOUND decoders read one operation at a time.

## Fuzzing

`HardeningDecodeSuites` parses the vendored `.x` files in `specs/xdr` with OpenNFS.XdrGen, generates a valid argument for
every procedure, mutates it (truncation, trailing bytes, bit flips, hostile words, inserted and deleted words), and
checks each reply in process. The grammar decides whether the mutated bytes are still a valid encoding; the reply must
be `GARBAGE_ARGS` exactly when they are not, never `SYSTEM_ERR`, and never an exception or a call that takes more than
15 seconds. NFSv4.1 and NFSv4.2 run on a live session. The `*OnLocalFileSystem` targets run against a
`LocalNfsFileSystem` export in a scratch directory, so host file-system exceptions are exercised too.
`FuzzGssCredentials` mutates RPCSEC_GSS credentials and integrity and privacy bodies against a test mechanism.

```
OPENNFS_FUZZ_ITERATIONS=100000 OPENNFS_FUZZ_SEED=20261222 OPENNFS_FUZZ_VERBOSE=1 \
  dotnet run --project src/Test.Automated -c Release --no-build --framework net10.0 -- --suite HardeningDecodeSuites
```

Every failure names the target, the seed, and the iteration, so it can be replayed.
