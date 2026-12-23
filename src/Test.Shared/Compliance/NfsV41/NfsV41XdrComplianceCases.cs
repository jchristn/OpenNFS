namespace Test.Shared.Compliance
{
    using System;
    using System.Collections.Generic;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V41.Generated;
    using OpenNFS.Rpc.Xdr;
    using Touchstone.Core;

    /// <summary>
    /// XDR round trips (RFC 5662) of every NFSv4.1 argument and result type: samples written from the parsed
    /// <c>specs/xdr/nfs4/nfs4_1.x</c> by <see cref="NfsV41XdrSampleWriter"/> are decoded with the generated codecs,
    /// encoded again and compared byte for byte, for eight variants that rotate every nested union arm.
    /// </summary>
    internal static class NfsV41XdrComplianceCases
    {
        private const string SpecificationPath = "specs/xdr/nfs4/nfs4_1.x";

        /// <summary>
        /// Creates the cases.
        /// </summary>
        /// <returns>The cases.</returns>
        internal static IReadOnlyList<TestCaseDescriptor> Create()
        {
            List<TestCaseDescriptor> cases = new List<TestCaseDescriptor>();
            IReadOnlyList<ComplianceEntry> entries = NfsV41ComplianceCatalog.Create();
            for (int index = 0; index < entries.Count; index++)
            {
                ComplianceEntry entry = entries[index];
                string name = entry.Name;
                switch (entry.Kind)
                {
                    case ComplianceEntryKind.Operation:
                        cases.Add(ComplianceCases.Xdr(
                            ComplianceProtocol.NfsV41,
                            "Xdr.Op." + name,
                            "RFC 5662: " + name + "4args and " + name + "4res (every arm, eight variants) decode and re-encode to the same bytes",
                            new[] { name },
                            _ => RoundTripOperation("nfs_argop4", "nfs_resop4", "OP_" + name, false)));
                        break;
                    case ComplianceEntryKind.CallbackOperation:
                        cases.Add(ComplianceCases.Xdr(
                            ComplianceProtocol.NfsV41,
                            "Xdr.Cb." + name,
                            "RFC 5662: " + name + " arguments and results (eight variants) decode and re-encode to the same bytes",
                            new[] { name },
                            _ => RoundTripOperation("nfs_cb_argop4", "nfs_cb_resop4", "OP_" + name, true)));
                        break;
                }
            }

            cases.Add(ComplianceCases.Xdr(
                ComplianceProtocol.NfsV41,
                "Xdr.Proc.COMPOUND",
                "RFC 5662: COMPOUND4args and COMPOUND4res (eight variants) decode and re-encode to the same bytes",
                new[] { "COMPOUND" },
                _ => RoundTripCompound(false)));
            cases.Add(ComplianceCases.Xdr(
                ComplianceProtocol.NfsV41,
                "Xdr.Proc.CB_COMPOUND",
                "RFC 5662: CB_COMPOUND4args and CB_COMPOUND4res (eight variants) decode and re-encode to the same bytes",
                new[] { "CB_COMPOUND" },
                _ => RoundTripCompound(true)));
            cases.Add(ComplianceCases.Xdr(
                ComplianceProtocol.NfsV41,
                "Xdr.Proc.NULL",
                "RFC 5662: NFSPROC4_NULL and CB_NULL take and return void, procedure 0 of programs 100003 and the callback program",
                new[] { "NULL", "CB_NULL" },
                _ => CheckNullProcedures()));
            return cases;
        }

        private static Task RoundTripOperation(string argumentUnion, string resultUnion, string label, bool callback)
        {
            NfsV41XdrSampleWriter writer = NfsV41XdrSampleWriter.Load(SpecificationPath);
            for (int variant = 0; variant < NfsV41XdrSampleWriter.VariantCount; variant++)
            {
                byte[] arguments = writer.WriteUnionArm(argumentUnion, label, variant);
                byte[] results = writer.WriteUnionArm(resultUnion, label, variant);
                if (callback)
                {
                    Check(label + " arguments", variant, arguments, reader => Encode(nfs_cb_argop4.ReadFrom(reader).WriteTo));
                    Check(label + " results", variant, results, reader => Encode(nfs_cb_resop4.ReadFrom(reader).WriteTo));
                }
                else
                {
                    Check(label + " arguments", variant, arguments, reader => Encode(nfs_argop4.ReadFrom(reader).WriteTo));
                    Check(label + " results", variant, results, reader => Encode(nfs_resop4.ReadFrom(reader).WriteTo));
                }
            }

            return Task.CompletedTask;
        }

        private static Task RoundTripCompound(bool callback)
        {
            NfsV41XdrSampleWriter writer = NfsV41XdrSampleWriter.Load(SpecificationPath);
            for (int variant = 0; variant < NfsV41XdrSampleWriter.VariantCount; variant++)
            {
                if (callback)
                {
                    Check("CB_COMPOUND4args", variant, writer.Write("CB_COMPOUND4args", variant), reader => Encode(CB_COMPOUND4args.ReadFrom(reader).WriteTo));
                    Check("CB_COMPOUND4res", variant, writer.Write("CB_COMPOUND4res", variant), reader => Encode(CB_COMPOUND4res.ReadFrom(reader).WriteTo));
                }
                else
                {
                    Check("COMPOUND4args", variant, writer.Write("COMPOUND4args", variant), reader => Encode(COMPOUND4args.ReadFrom(reader).WriteTo));
                    Check("COMPOUND4res", variant, writer.Write("COMPOUND4res", variant), reader => Encode(COMPOUND4res.ReadFrom(reader).WriteTo));
                }
            }

            return Task.CompletedTask;
        }

        private static Task CheckNullProcedures()
        {
            if ((uint)NFS4_PROGRAM_Program.Program != 100003U
                || (uint)NFS4_PROGRAM_Program.Version_NFS_V4 != 4U
                || (uint)NFS4_PROGRAM_Program.Procedure_NFS_V4_NFSPROC4_NULL != 0U
                || (uint)NFS4_PROGRAM_Program.Procedure_NFS_V4_NFSPROC4_COMPOUND != 1U
                || (uint)NFS4_CALLBACK_Program.Procedure_NFS_CB_CB_NULL != 0U
                || (uint)NFS4_CALLBACK_Program.Procedure_NFS_CB_CB_COMPOUND != 1U)
            {
                throw new InvalidOperationException("The generated program constants do not match RFC 5662 (program 100003 version 4, NULL 0, COMPOUND 1, CB_NULL 0, CB_COMPOUND 1).");
            }

            return Task.CompletedTask;
        }

        private static byte[] Encode(Action<XdrWriter> write)
        {
            XdrWriter writer = new XdrWriter();
            write(writer);
            return writer.ToArray();
        }

        private static void Check(string label, int variant, byte[] sample, Func<XdrReader, byte[]> roundTrip)
        {
            XdrReader reader = new XdrReader(sample);
            byte[] encoded;
            try
            {
                encoded = roundTrip(reader);
                reader.EnsureFullyConsumed();
            }
            catch (Exception exception) when (exception is XdrDataException || exception is ArgumentException || exception is InvalidOperationException)
            {
                throw new InvalidOperationException(label + " variant " + variant + ": the generated codec rejected a sample written from the specification: " + exception.Message, exception);
            }

            if (!sample.AsSpan().SequenceEqual(encoded))
            {
                throw new InvalidOperationException(
                    label + " variant " + variant + ": re-encoding changed the bytes (" + sample.Length + " bytes in, " + encoded.Length + " out): "
                    + Convert.ToHexString(sample) + " vs " + Convert.ToHexString(encoded) + ".");
            }
        }
    }
}
