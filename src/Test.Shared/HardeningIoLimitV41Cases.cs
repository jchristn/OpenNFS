namespace Test.Shared
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V41.Generated;
    using Test.Shared.Infrastructure;
    using Touchstone.Core;

    /// <summary>
    /// NFSv4.1 READ, WRITE and READDIR held to maxread, maxwrite, maxcount and the session's ca_maxrequestsize
    /// (RFC 8881 Sections 18.22.3, 18.23.3, 18.32.3, 2.10.6.4 and 18.36.3).
    /// </summary>
    internal static class HardeningIoLimitV41Cases
    {
        // Nfs41WireTestServer advertises maxread and maxwrite of 64 KiB and accepts ca_maxrequestsize up to 1 MiB.
        private const int WireMaximumIoSize = 64 * 1024;
        private const int WireMaximumRequestSize = 1024 * 1024;
        private const int BigFileLength = 200 * 1024;

        internal static IReadOnlyList<TestCaseDescriptor> CreateCases()
        {
            return new TestCaseDescriptor[]
            {
                HardeningIoLimitSuites.Case(
                    "V41ReadAboveMaxreadIsShortRead",
                    "RFC 8881 18.22.3: a READ count of 0xFFFFFFFF returns at most maxread bytes with eof false, and the next READ is served",
                    ReadAboveMaxreadAsync),
                HardeningIoLimitSuites.Case(
                    "V41WriteAboveMaxwriteWritesPrefix",
                    "RFC 8881 18.32.3: a WRITE larger than maxwrite but within ca_maxrequestsize writes maxwrite bytes and reports that count",
                    WriteAboveMaxwriteAsync),
                HardeningIoLimitSuites.Case(
                    "V41RequestAboveMaxRequestSizeIsReqTooBig",
                    "RFC 8881 2.10.6.4 and 18.46.3: a COMPOUND larger than the session's ca_maxrequestsize gets NFS4ERR_REQ_TOO_BIG on SEQUENCE, the slot stays usable, and the next request on it is served",
                    RequestTooBigAsync),
                HardeningIoLimitSuites.Case(
                    "V41ReadDirMaxcountBelowEmptyReplyIsTooSmall",
                    "RFC 8881 18.23.3: a READDIR maxcount that cannot hold even an empty READDIR4resok is NFS4ERR_TOOSMALL, also for an empty directory",
                    ReadDirectoryTooSmallAsync),
            };
        }

        private static async Task ReadAboveMaxreadAsync(CancellationToken cancellationToken)
        {
            await using Nfs41WireTestServer server = Nfs41WireTestServer.Start();
            await File.WriteAllBytesAsync(server.ExportPath("big.bin"), new byte[BigFileLength], cancellationToken).ConfigureAwait(false);
            await using Nfs41WireTestClient client = await ConnectAsync(server, "hardening-io-v41-read", cancellationToken).ConfigureAwait(false);

            COMPOUND4res oversized = await client.SendInSessionAsync(
                cancellationToken,
                Nfs41WireOps.PutRootFh(),
                Nfs41WireOps.Lookup("big.bin"),
                Nfs41WireOps.Read(Nfs41WireOps.Anonymous(), 0UL, uint.MaxValue)).ConfigureAwait(false);
            Nfs41WireAssert.Final(oversized, nfsstat4.NFS4_OK, "READ with count 0xFFFFFFFF");
            READ4resok? resok = oversized.resarray![3].opread?.resok4;
            Nfs41WireAssert.True(
                resok?.data?.Length == WireMaximumIoSize && !resok.eof,
                "READ with count 0xFFFFFFFF must return exactly maxread (" + WireMaximumIoSize + ") bytes and eof false; got " + (resok?.data?.Length ?? -1) + ".");

            COMPOUND4res tail = await client.SendInSessionAsync(
                cancellationToken,
                Nfs41WireOps.PutRootFh(),
                Nfs41WireOps.Lookup("big.bin"),
                Nfs41WireOps.Read(Nfs41WireOps.Anonymous(), 3UL * WireMaximumIoSize, (uint)WireMaximumIoSize)).ConfigureAwait(false);
            Nfs41WireAssert.Final(tail, nfsstat4.NFS4_OK, "READ after the oversized READ");
            READ4resok? tailResok = tail.resarray![3].opread?.resok4;
            Nfs41WireAssert.True(
                tailResok?.data?.Length == BigFileLength - (3 * WireMaximumIoSize) && tailResok.eof,
                "The READ after the oversized one must be served and reach eof.");
        }

        private static async Task WriteAboveMaxwriteAsync(CancellationToken cancellationToken)
        {
            await using Nfs41WireTestServer server = Nfs41WireTestServer.Start();
            await File.WriteAllBytesAsync(server.ExportPath("w.bin"), Array.Empty<byte>(), cancellationToken).ConfigureAwait(false);
            await using Nfs41WireTestClient client = await ConnectAsync(server, "hardening-io-v41-write", cancellationToken).ConfigureAwait(false);

            byte[] data = new byte[BigFileLength];
            new Random(41).NextBytes(data);
            COMPOUND4res write = await client.SendInSessionAsync(
                cancellationToken,
                Nfs41WireOps.PutRootFh(),
                Nfs41WireOps.Lookup("w.bin"),
                Nfs41WireOps.Write(Nfs41WireOps.Anonymous(), 0UL, data, stable_how4.FILE_SYNC4)).ConfigureAwait(false);
            Nfs41WireAssert.Final(write, nfsstat4.NFS4_OK, "WRITE above maxwrite");
            uint? count = write.resarray![3].opwrite?.resok4?.count?.Value;
            Nfs41WireAssert.True(count == WireMaximumIoSize, "WRITE of " + data.Length + " bytes must report count " + WireMaximumIoSize + "; got " + count + ".");
            byte[] onDisk = await File.ReadAllBytesAsync(server.ExportPath("w.bin"), cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.True(
                onDisk.Length == WireMaximumIoSize && onDisk.AsSpan().SequenceEqual(data.AsSpan(0, WireMaximumIoSize)),
                "The file must hold exactly the first maxwrite bytes; it holds " + onDisk.Length + ".");
        }

        private static async Task RequestTooBigAsync(CancellationToken cancellationToken)
        {
            await using Nfs41WireTestServer server = Nfs41WireTestServer.Start();
            await File.WriteAllBytesAsync(server.ExportPath("w.bin"), Array.Empty<byte>(), cancellationToken).ConfigureAwait(false);
            await using Nfs41WireTestClient client = await ConnectAsync(server, "hardening-io-v41-reqtoobig", cancellationToken).ConfigureAwait(false);

            uint before = client.CurrentSlotSequence(0);
            COMPOUND4res tooBig = await client.SendInSessionAsync(
                cancellationToken,
                Nfs41WireOps.PutRootFh(),
                Nfs41WireOps.Lookup("w.bin"),
                Nfs41WireOps.Write(Nfs41WireOps.Anonymous(), 0UL, new byte[WireMaximumRequestSize + 1], stable_how4.UNSTABLE4)).ConfigureAwait(false);
            Nfs41WireAssert.Compound(tooBig, nfsstat4.NFS4ERR_REQ_TOO_BIG, "COMPOUND above ca_maxrequestsize");
            Nfs41WireAssert.Status(tooBig, 0, nfsstat4.NFS4ERR_REQ_TOO_BIG, "SEQUENCE of a COMPOUND above ca_maxrequestsize");
            Nfs41WireAssert.ResultCount(tooBig, 1, "COMPOUND above ca_maxrequestsize");
            long length = new FileInfo(server.ExportPath("w.bin")).Length;
            Nfs41WireAssert.True(length == 0, "A COMPOUND refused with NFS4ERR_REQ_TOO_BIG must not write anything; the file holds " + length + " bytes.");

            // RFC 8881 18.46.3: a failed SEQUENCE leaves the slot untouched, so the next request reuses the sequence id.
            client.SetSlotSequence(0, before);
            COMPOUND4res next = await client.SendInSessionAsync(
                cancellationToken,
                Nfs41WireOps.PutRootFh(),
                Nfs41WireOps.Lookup("w.bin"),
                Nfs41WireOps.Write(Nfs41WireOps.Anonymous(), 0UL, new byte[] { 1, 2, 3 }, stable_how4.FILE_SYNC4)).ConfigureAwait(false);
            Nfs41WireAssert.Final(next, nfsstat4.NFS4_OK, "WRITE on the same slot after NFS4ERR_REQ_TOO_BIG");
        }

        private static async Task ReadDirectoryTooSmallAsync(CancellationToken cancellationToken)
        {
            await using Nfs41WireTestServer server = Nfs41WireTestServer.Start();
            Directory.CreateDirectory(server.ExportPath("empty"));
            await using Nfs41WireTestClient client = await ConnectAsync(server, "hardening-io-v41-readdir", cancellationToken).ConfigureAwait(false);

            COMPOUND4res tiny = await client.SendInSessionAsync(
                cancellationToken,
                Nfs41WireOps.PutRootFh(),
                Nfs41WireOps.Lookup("empty"),
                Nfs41WireOps.ReadDirectory(0UL, new byte[8], 8U, 0U, 0U, 0U)).ConfigureAwait(false);
            Nfs41WireAssert.Final(tiny, nfsstat4.NFS4ERR_TOOSMALL, "READDIR of an empty directory with maxcount 8");

            COMPOUND4res normal = await client.SendInSessionAsync(
                cancellationToken,
                Nfs41WireOps.PutRootFh(),
                Nfs41WireOps.Lookup("empty"),
                Nfs41WireOps.ReadDirectory(0UL, new byte[8], 4096U, 0U, 0U, 0U)).ConfigureAwait(false);
            Nfs41WireAssert.Final(normal, nfsstat4.NFS4_OK, "READDIR of an empty directory with maxcount 4096");
            Nfs41WireAssert.True(normal.resarray![3].opreaddir?.resok4?.reply?.eof == true, "An empty directory listing must report eof.");
        }

        private static async Task<Nfs41WireTestClient> ConnectAsync(Nfs41WireTestServer server, string owner, CancellationToken cancellationToken)
        {
            Nfs41WireTestClient client = await Nfs41WireTestClient.ConnectAsync(server.Port, cancellationToken).ConfigureAwait(false);
            try
            {
                await client.EstablishAsync(owner, cancellationToken).ConfigureAwait(false);
                return client;
            }
            catch
            {
                await client.DisposeAsync().ConfigureAwait(false);
                throw;
            }
        }
    }
}
