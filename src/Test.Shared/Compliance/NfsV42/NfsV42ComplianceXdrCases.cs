namespace Test.Shared.Compliance
{
    using System;
    using System.Collections.Generic;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V42.Generated;
    using OpenNFS.Rpc.Xdr;
    using Touchstone.Core;

    /// <summary>
    /// NFSv4.2 XDR round-trip cases (RFC 7863): for every operation 3..71 and ILLEGAL the argument union and the result
    /// union (NFS4_OK arm and an error arm), for every callback operation the same, and the COMPOUND and CB_COMPOUND
    /// envelopes. Each case also round-trips the concrete requests the server cases send.
    /// </summary>
    internal static class NfsV42ComplianceXdrCases
    {
        private const ComplianceProtocol Protocol = ComplianceProtocol.NfsV42;
        private const uint IllegalNumber = 10044U;

        /// <summary>Adds the cases.</summary>
        /// <param name="cases">Destination.</param>
        internal static void AddTo(List<TestCaseDescriptor> cases)
        {
            for (uint value = 3U; value <= 71U; value++)
            {
                uint number = value;
                string name = ((nfs_opnum4)number).ToString().Substring(3);
                cases.Add(ComplianceCases.Xdr(Protocol, "Xdr." + name, name + ": " + name + "4args and " + name + "4res (NFS4_OK and error arms) round-trip through nfs_argop4 and nfs_resop4 (RFC 7863)", new[] { name }, token => OperationAsync(number, name)));
            }

            cases.Add(ComplianceCases.Xdr(Protocol, "Xdr.ILLEGAL", "ILLEGAL: the void argument and ILLEGAL4res round-trip with operation number 10044 (RFC 7863, RFC 8881 18.52)", new[] { "ILLEGAL" }, IllegalAsync));
            for (uint value = 3U; value <= 15U; value++)
            {
                uint number = value;
                string name = ((nfs_cb_opnum4)number).ToString().Substring(3);
                cases.Add(ComplianceCases.Xdr(Protocol, "Xdr." + name, name + ": arguments and results (NFS4_OK and error arms) round-trip through nfs_cb_argop4 and nfs_cb_resop4 (RFC 7863)", new[] { name }, token => CallbackAsync(number, name)));
            }

            cases.Add(ComplianceCases.Xdr(Protocol, "Xdr.CB_ILLEGAL", "CB_ILLEGAL: the void argument and CB_ILLEGAL4res round-trip with operation number 10044 (RFC 7863, RFC 8881 20.12)", new[] { "CB_ILLEGAL" }, CallbackIllegalAsync));
            cases.Add(ComplianceCases.Xdr(Protocol, "Xdr.COMPOUND", "COMPOUND4args and COMPOUND4res round-trip with a tag, minor version 2 and several operations; NULL has void arguments and results (RFC 7863, RFC 8881 16.1, 16.2)", new[] { "COMPOUND", "NULL" }, CompoundAsync));
            cases.Add(ComplianceCases.Xdr(Protocol, "Xdr.CB_COMPOUND", "CB_COMPOUND4args and CB_COMPOUND4res round-trip with CB_SEQUENCE and CB_OFFLOAD; CB_NULL has void arguments and results (RFC 7863, RFC 8881 20.1, 20.2)", new[] { "CB_COMPOUND", "CB_NULL" }, CallbackCompoundAsync));
        }

        private static byte[] Word(params uint[] words)
        {
            XdrWriter writer = new XdrWriter();
            for (int index = 0; index < words.Length; index++)
            {
                writer.WriteUInt32(words[index]);
            }

            return writer.ToArray();
        }

        private static Task OperationAsync(uint number, string name)
        {
            byte[]? sample = ConcreteArguments().TryGetValue((nfs_opnum4)number, out byte[]? concrete) ? concrete : null;
            byte[] arguments = Nfs42ComplianceXdrRoundTrip.Populated(Word(number), nfs_argop4.ReadFrom, (value, writer) => value.WriteTo(writer), name + " arguments");
            Nfs42ComplianceAssert.Equal((nfs_opnum4)number, Decode(arguments).argop ?? nfs_opnum4.OP_ILLEGAL, name + ": the argument union carries the operation number.");
            if (sample is not null)
            {
                Nfs42ComplianceXdrRoundTrip.Check(sample, nfs_argop4.ReadFrom, (value, writer) => value.WriteTo(writer), name + " request sent by the server cases");
            }

            Nfs42ComplianceXdrRoundTrip.Populated(Word(number, 0U), nfs_resop4.ReadFrom, (value, writer) => value.WriteTo(writer), name + " NFS4_OK result");
            Nfs42ComplianceXdrRoundTrip.Populated(Word(number, (uint)nfsstat4.NFS4ERR_NOTSUPP), nfs_resop4.ReadFrom, (value, writer) => value.WriteTo(writer), name + " error result");
            return Task.CompletedTask;
        }

        private static nfs_argop4 Decode(byte[] bytes)
        {
            return nfs_argop4.ReadFrom(new XdrReader(bytes));
        }

        private static Task IllegalAsync(CancellationToken cancellationToken)
        {
            nfs_argop4 arguments = Nfs42ComplianceXdrRoundTrip.Check(Word(IllegalNumber), nfs_argop4.ReadFrom, (value, writer) => value.WriteTo(writer), "ILLEGAL arguments");
            Nfs42ComplianceAssert.Equal(nfs_opnum4.OP_ILLEGAL, arguments.argop ?? nfs_opnum4.OP_ACCESS, "OP_ILLEGAL is 10044 (RFC 7863).");
            nfs_resop4 result = Nfs42ComplianceXdrRoundTrip.Check(Word(IllegalNumber, (uint)nfsstat4.NFS4ERR_OP_ILLEGAL), nfs_resop4.ReadFrom, (value, writer) => value.WriteTo(writer), "ILLEGAL4res");
            Nfs42ComplianceAssert.Equal(nfsstat4.NFS4ERR_OP_ILLEGAL, result.opillegal?.status ?? nfsstat4.NFS4_OK, "ILLEGAL4res carries the status.");
            return Task.CompletedTask;
        }

        private static Task CallbackAsync(uint number, string name)
        {
            byte[] arguments = Nfs42ComplianceXdrRoundTrip.Populated(Word(number), nfs_cb_argop4.ReadFrom, (value, writer) => value.WriteTo(writer), name + " arguments");
            Nfs42ComplianceAssert.Equal((nfs_cb_opnum4)number, nfs_cb_argop4.ReadFrom(new XdrReader(arguments)).argop ?? nfs_cb_opnum4.OP_CB_ILLEGAL, name + ": the argument union carries the operation number.");
            Nfs42ComplianceXdrRoundTrip.Populated(Word(number, 0U), nfs_cb_resop4.ReadFrom, (value, writer) => value.WriteTo(writer), name + " NFS4_OK result");
            Nfs42ComplianceXdrRoundTrip.Populated(Word(number, (uint)nfsstat4.NFS4ERR_DELAY), nfs_cb_resop4.ReadFrom, (value, writer) => value.WriteTo(writer), name + " error result");
            return Task.CompletedTask;
        }

        private static Task CallbackIllegalAsync(CancellationToken cancellationToken)
        {
            nfs_cb_argop4 arguments = Nfs42ComplianceXdrRoundTrip.Check(Word(IllegalNumber), nfs_cb_argop4.ReadFrom, (value, writer) => value.WriteTo(writer), "CB_ILLEGAL arguments");
            Nfs42ComplianceAssert.Equal(nfs_cb_opnum4.OP_CB_ILLEGAL, arguments.argop ?? nfs_cb_opnum4.OP_CB_GETATTR, "OP_CB_ILLEGAL is 10044 (RFC 7863).");
            nfs_cb_resop4 result = Nfs42ComplianceXdrRoundTrip.Check(Word(IllegalNumber, (uint)nfsstat4.NFS4ERR_OP_ILLEGAL), nfs_cb_resop4.ReadFrom, (value, writer) => value.WriteTo(writer), "CB_ILLEGAL4res");
            Nfs42ComplianceAssert.Equal(nfsstat4.NFS4ERR_OP_ILLEGAL, result.opcbillegal?.status ?? nfsstat4.NFS4_OK, "CB_ILLEGAL4res carries the status.");
            return Task.CompletedTask;
        }

        private static Task CompoundAsync(CancellationToken cancellationToken)
        {
            byte[] sessionId = new byte[16];
            sessionId[3] = 9;
            List<byte[]> operations = new List<byte[]>
            {
                Nfs42ComplianceXdr.Encode(Nfs42ComplianceOps.Sequence(sessionId, 1U, 7U, 3U, true)),
                Nfs42ComplianceXdr.Encode(Nfs42ComplianceOps.PutFh(new byte[] { 1, 2, 3, 4, 5 })),
                Nfs42ComplianceXdr.Encode(Nfs42ComplianceOps.ReadPlus(4096UL, 512U)),
            };
            byte[] arguments = Nfs42ComplianceWireClient.EncodeCompound("xdr-compound", 2U, operations);
            COMPOUND4args decoded = Nfs42ComplianceXdrRoundTrip.Check(arguments, COMPOUND4args.ReadFrom, (value, writer) => value.WriteTo(writer), "COMPOUND4args");
            Nfs42ComplianceAssert.Equal(2U, decoded.minorversion, "minorversion.");
            Nfs42ComplianceAssert.Equal(3, decoded.argarray?.Length ?? 0, "argarray length.");
            Nfs42ComplianceXdrRoundTrip.Populated(Array.Empty<byte>(), COMPOUND4args.ReadFrom, (value, writer) => value.WriteTo(writer), "COMPOUND4args");

            COMPOUND4res result = new COMPOUND4res
            {
                status = nfsstat4.NFS4ERR_NOTSUPP,
                tag = new utf8str_cs { Value = new utf8string { Value = Encoding.UTF8.GetBytes("xdr-compound") } },
                resarray = new[]
                {
                    new nfs_resop4 { resop = nfs_opnum4.OP_PUTROOTFH, opputrootfh = new PUTROOTFH4res { status = nfsstat4.NFS4_OK } },
                    new nfs_resop4 { resop = nfs_opnum4.OP_OPEN, opopen = new OPEN4res { status = nfsstat4.NFS4ERR_NOTSUPP } },
                },
            };
            Nfs42ComplianceXdrRoundTrip.Check(Nfs42ComplianceCodec.Encode(result), COMPOUND4res.ReadFrom, (value, writer) => value.WriteTo(writer), "COMPOUND4res");
            Nfs42ComplianceXdrRoundTrip.Populated(Array.Empty<byte>(), COMPOUND4res.ReadFrom, (value, writer) => value.WriteTo(writer), "COMPOUND4res");
            return Task.CompletedTask;
        }

        private static Task CallbackCompoundAsync(CancellationToken cancellationToken)
        {
            byte[] sequence = Nfs42ComplianceXdrRoundTrip.Populated(Word((uint)nfs_cb_opnum4.OP_CB_SEQUENCE), nfs_cb_argop4.ReadFrom, (value, writer) => value.WriteTo(writer), "CB_SEQUENCE arguments");
            byte[] offload = Nfs42ComplianceXdrRoundTrip.Populated(Word((uint)nfs_cb_opnum4.OP_CB_OFFLOAD), nfs_cb_argop4.ReadFrom, (value, writer) => value.WriteTo(writer), "CB_OFFLOAD arguments");
            XdrWriter writer = new XdrWriter();
            writer.WriteVariableOpaque(Encoding.UTF8.GetBytes("xdr-cb"));
            writer.WriteUInt32(2U);
            writer.WriteUInt32(0x40000000U);
            writer.WriteUInt32(2U);
            writer.WriteFixedOpaque(sequence);
            writer.WriteFixedOpaque(offload);
            CB_COMPOUND4args decoded = Nfs42ComplianceXdrRoundTrip.Check(writer.ToArray(), CB_COMPOUND4args.ReadFrom, (value, output) => value.WriteTo(output), "CB_COMPOUND4args");
            Nfs42ComplianceAssert.Equal(0x40000000U, decoded.callback_ident, "callback_ident.");
            Nfs42ComplianceAssert.Equal(2, decoded.argarray?.Length ?? 0, "argarray length.");
            Nfs42ComplianceXdrRoundTrip.Populated(Array.Empty<byte>(), CB_COMPOUND4args.ReadFrom, (value, output) => value.WriteTo(output), "CB_COMPOUND4args");
            Nfs42ComplianceXdrRoundTrip.Populated(Array.Empty<byte>(), CB_COMPOUND4res.ReadFrom, (value, output) => value.WriteTo(output), "CB_COMPOUND4res");
            return Task.CompletedTask;
        }

        private static Dictionary<nfs_opnum4, byte[]> ConcreteArguments()
        {
            Dictionary<nfs_opnum4, byte[]> samples = new Dictionary<nfs_opnum4, byte[]>();
            byte[] sessionId = new byte[16];
            sessionId[0] = 0x42;
            nfs_argop4[] typed = new nfs_argop4[]
            {
                Nfs42ComplianceOps.ExchangeId(Encoding.UTF8.GetBytes("xdr-owner"), new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 }, Nfs42ComplianceOps.UseNonPnfs),
                Nfs42ComplianceOps.CreateSession(0x1122334455667788UL, 1U),
                Nfs42ComplianceOps.Sequence(sessionId, 2U, 9U, 3U, true),
                Nfs42ComplianceOps.DestroySession(sessionId),
                Nfs42ComplianceOps.DestroyClientId(0x1122334455667788UL),
                Nfs42ComplianceOps.BindConnection(sessionId, channel_dir_from_client4.CDFC4_FORE_OR_BOTH),
                Nfs42ComplianceOps.PutRootFh(),
                Nfs42ComplianceOps.SaveFh(),
                Nfs42ComplianceOps.PutFh(new byte[] { 9, 8, 7, 6, 5, 4, 3, 2, 1 }),
                Nfs42ComplianceOps.Lookup("xdr-name"),
                Nfs42ComplianceOps.Allocate(4096UL, 8192UL),
                Nfs42ComplianceOps.Deallocate(1UL, 2UL),
                Nfs42ComplianceOps.Seek(77UL, data_content4.NFS4_CONTENT_HOLE),
                Nfs42ComplianceOps.ReadPlus(3UL, 1000U),
                Nfs42ComplianceOps.Copy(1UL, 2UL, 3UL, true, false, new[] { Nfs42ComplianceOps.NameLocation("source.example") }),
                Nfs42ComplianceOps.Clone(5UL, 6UL, 0UL),
                Nfs42ComplianceOps.IoAdvise(0UL, 4096UL, 0x12U),
            };
            for (int index = 0; index < typed.Length; index++)
            {
                samples[typed[index].argop!.Value] = Nfs42ComplianceXdr.Encode(typed[index]);
            }

            Nfs42ComplianceProbeContext context = new Nfs42ComplianceProbeContext(new byte[] { 1, 1 }, new byte[] { 2, 2, 2 }, new byte[] { 3 }, 0xA1A2A3A4A5A6A7A8UL);
            List<Nfs42ComplianceProbe> probes = new List<Nfs42ComplianceProbe>();
            probes.AddRange(Nfs42ComplianceProbes.CreateRequired());
            probes.AddRange(Nfs42ComplianceProbes.CreateImplemented());
            probes.AddRange(Nfs42ComplianceProbes.CreateDeclined());
            for (int index = 0; index < probes.Count; index++)
            {
                IReadOnlyList<byte[]> operations = probes[index].Build(context);
                samples[probes[index].Operation] = operations[operations.Count - 1];
            }

            return samples;
        }
    }
}
