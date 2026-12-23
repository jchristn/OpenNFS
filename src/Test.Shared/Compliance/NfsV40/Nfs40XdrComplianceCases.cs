namespace Test.Shared.Compliance
{
    using System;
    using System.Collections.Generic;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V40.Generated;
    using OpenNFS.Rpc.Xdr;
    using Touchstone.Core;

    /// <summary>
    /// XDR round trips (RFC 7531) for every NFSv4.0 operation's argument and result arms, the COMPOUND and NULL
    /// procedures, and the callback program: each value encodes, decodes back consuming every byte, and re-encodes to
    /// the same bytes, and a truncated encoding is rejected.
    /// </summary>
    internal static class Nfs40XdrComplianceCases
    {
        internal static IReadOnlyList<TestCaseDescriptor> Create()
        {
            List<TestCaseDescriptor> cases = new List<TestCaseDescriptor>();
            foreach (nfs_opnum4 operation in Operations())
            {
                string name = operation.ToString().Substring(3);
                nfs_opnum4 captured = operation;
                cases.Add(ComplianceCases.Xdr(
                    ComplianceProtocol.NfsV40,
                    "Xdr." + name,
                    "RFC 7531: " + name + " arguments and every result arm round-trip through XDR",
                    new[] { name },
                    cancellationToken => RoundTripOperationAsync(captured, cancellationToken)));
            }

            cases.Add(ComplianceCases.Xdr(ComplianceProtocol.NfsV40, "Xdr.COMPOUND", "RFC 7531: COMPOUND4args with every operation and COMPOUND4res with every result round-trip through XDR", new[] { "COMPOUND" }, RoundTripCompoundAsync));
            cases.Add(ComplianceCases.Xdr(ComplianceProtocol.NfsV40, "Xdr.NULL", "RFC 7531: NULL and CB_NULL take and return void (an empty body)", new[] { "NULL", "CB_NULL" }, RoundTripNullAsync));
            cases.Add(ComplianceCases.Xdr(ComplianceProtocol.NfsV40, "Xdr.CB_COMPOUND", "RFC 7531: CB_COMPOUND4args with CB_GETATTR, CB_RECALL and CB_ILLEGAL and CB_COMPOUND4res with their results round-trip through XDR", new[] { "CB_COMPOUND", "CB_GETATTR", "CB_RECALL", "CB_ILLEGAL" }, RoundTripCallbackAsync));
            return cases;
        }

        internal static IEnumerable<nfs_opnum4> Operations()
        {
            for (uint number = (uint)nfs_opnum4.OP_ACCESS; number <= (uint)nfs_opnum4.OP_RELEASE_LOCKOWNER; number++)
            {
                yield return (nfs_opnum4)number;
            }

            yield return nfs_opnum4.OP_ILLEGAL;
        }

        internal static void RoundTrip<T>(T value, Action<T, XdrWriter> write, Func<XdrReader, T> read, string what)
        {
            XdrWriter writer = new XdrWriter();
            write(value, writer);
            byte[] encoded = writer.ToArray();
            Nfs40Check.That(encoded.Length % 4 == 0, what + ": XDR encodings are multiples of four bytes.");
            XdrReader reader = new XdrReader(encoded);
            T decoded = read(reader);
            reader.EnsureFullyConsumed();
            XdrWriter again = new XdrWriter();
            write(decoded, again);
            Nfs40Check.That(again.ToArray().AsSpan().SequenceEqual(encoded), what + ": decoding and re-encoding gives the same bytes.");
            if (encoded.Length > 4)
            {
                bool rejected = false;
                try
                {
                    _ = read(new XdrReader(encoded.AsMemory(0, encoded.Length - 4)));
                }
                catch (XdrDataException)
                {
                    rejected = true;
                }

                Nfs40Check.That(rejected, what + ": a truncated encoding is rejected.");
            }
        }

        private static Task RoundTripOperationAsync(nfs_opnum4 operation, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            nfs_argop4 argument = Nfs40XdrSamples.Argument(operation);
            Nfs40Check.That(argument.argop == operation, "The sample argument is for " + operation + ".");
            RoundTrip(argument, (value, writer) => value.WriteTo(writer), nfs_argop4.ReadFrom, operation + " arguments");
            List<nfs_resop4> results = Nfs40XdrSamples.Results(operation);
            for (int index = 0; index < results.Count; index++)
            {
                nfs_resop4 result = results[index];
                RoundTrip(result, (value, writer) => value.WriteTo(writer), nfs_resop4.ReadFrom, operation + " result arm " + Nfs40Ops.StatusOf(result));
            }

            return Task.CompletedTask;
        }

        private static Task RoundTripCompoundAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            List<nfs_argop4> arguments = new List<nfs_argop4>();
            List<nfs_resop4> results = new List<nfs_resop4>();
            foreach (nfs_opnum4 operation in Operations())
            {
                arguments.Add(Nfs40XdrSamples.Argument(operation));
                results.Add(Nfs40XdrSamples.Results(operation)[0]);
            }

            COMPOUND4args compound = new COMPOUND4args { tag = new utf8str_cs { Value = new utf8string { Value = Encoding.UTF8.GetBytes("xdr") } }, minorversion = 0U, argarray = arguments.ToArray() };
            RoundTrip(compound, (value, writer) => value.WriteTo(writer), COMPOUND4args.ReadFrom, "COMPOUND4args");
            COMPOUND4res reply = new COMPOUND4res { status = nfsstat4.NFS4ERR_OP_ILLEGAL, tag = compound.tag, resarray = results.ToArray() };
            RoundTrip(reply, (value, writer) => value.WriteTo(writer), COMPOUND4res.ReadFrom, "COMPOUND4res");
            COMPOUND4res mismatch = new COMPOUND4res { status = nfsstat4.NFS4ERR_MINOR_VERS_MISMATCH, tag = compound.tag, resarray = Array.Empty<nfs_resop4>() };
            RoundTrip(mismatch, (value, writer) => value.WriteTo(writer), COMPOUND4res.ReadFrom, "COMPOUND4res with no results");
            return Task.CompletedTask;
        }

        private static Task RoundTripNullAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            XdrReader reader = new XdrReader(Array.Empty<byte>());
            reader.EnsureFullyConsumed();
            Nfs40Check.That(new XdrWriter().ToArray().Length == 0, "void encodes to no bytes.");
            return Task.CompletedTask;
        }

        private static Task RoundTripCallbackAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            nfs_cb_argop4 getattr = new nfs_cb_argop4 { argop = (uint)nfs_cb_opnum4.OP_CB_GETATTR, opcbgetattr = new CB_GETATTR4args { fh = new nfs_fh4 { Value = new byte[] { 1, 2, 3, 4 } }, attr_request = Nfs40Ops.Bitmap(3, 4) } };
            nfs_cb_argop4 recall = new nfs_cb_argop4 { argop = (uint)nfs_cb_opnum4.OP_CB_RECALL, opcbrecall = new CB_RECALL4args { stateid = Nfs40XdrSamples.State, truncate = true, fh = new nfs_fh4 { Value = new byte[] { 5, 6, 7, 8 } } } };
            nfs_cb_argop4 illegal = new nfs_cb_argop4 { argop = (uint)nfs_cb_opnum4.OP_CB_ILLEGAL };
            nfs_cb_argop4[] arguments = new nfs_cb_argop4[] { getattr, recall, illegal };
            for (int index = 0; index < arguments.Length; index++)
            {
                RoundTrip(arguments[index], (value, writer) => value.WriteTo(writer), nfs_cb_argop4.ReadFrom, "nfs_cb_argop4 " + arguments[index].argop);
            }

            nfs_cb_resop4[] results = new nfs_cb_resop4[]
            {
                new nfs_cb_resop4 { resop = (uint)nfs_cb_opnum4.OP_CB_GETATTR, opcbgetattr = new CB_GETATTR4res { status = nfsstat4.NFS4_OK, resok4 = new CB_GETATTR4resok { obj_attributes = Nfs40XdrSamples.Attributes } } },
                new nfs_cb_resop4 { resop = (uint)nfs_cb_opnum4.OP_CB_GETATTR, opcbgetattr = new CB_GETATTR4res { status = nfsstat4.NFS4ERR_BADHANDLE } },
                new nfs_cb_resop4 { resop = (uint)nfs_cb_opnum4.OP_CB_RECALL, opcbrecall = new CB_RECALL4res { status = nfsstat4.NFS4_OK } },
                new nfs_cb_resop4 { resop = (uint)nfs_cb_opnum4.OP_CB_ILLEGAL, opcbillegal = new CB_ILLEGAL4res { status = nfsstat4.NFS4ERR_OP_ILLEGAL } },
            };
            for (int index = 0; index < results.Length; index++)
            {
                RoundTrip(results[index], (value, writer) => value.WriteTo(writer), nfs_cb_resop4.ReadFrom, "nfs_cb_resop4 " + results[index].resop);
            }

            CB_COMPOUND4args compound = new CB_COMPOUND4args { tag = new utf8str_cs { Value = new utf8string { Value = Encoding.UTF8.GetBytes("cb") } }, minorversion = 0U, callback_ident = 7U, argarray = arguments };
            RoundTrip(compound, (value, writer) => value.WriteTo(writer), CB_COMPOUND4args.ReadFrom, "CB_COMPOUND4args");
            CB_COMPOUND4res reply = new CB_COMPOUND4res { status = nfsstat4.NFS4ERR_OP_ILLEGAL, tag = compound.tag, resarray = results };
            RoundTrip(reply, (value, writer) => value.WriteTo(writer), CB_COMPOUND4res.ReadFrom, "CB_COMPOUND4res");
            return Task.CompletedTask;
        }
    }
}
