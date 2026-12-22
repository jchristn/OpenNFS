namespace Test.Shared.Compliance
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Text;
    using OpenNFS.Rpc.Xdr;
    using OpenNFS.XdrGen.Model;
    using OpenNFS.XdrGen.Parsing;
    using Test.Shared.Infrastructure;

    /// <summary>
    /// Writes deterministic sample XDR encodings of any type of an XDR specification (for example
    /// <c>specs/xdr/nfs4/nfs4_1.x</c>), walking the parsed schema rather than the generated C# types. The compliance XDR
    /// cases decode the samples with the generated codecs, encode them again and compare the bytes, so every argument and
    /// result type is round-tripped against an independent encoder. A variant number rotates the arm chosen for each
    /// nested union, so running variants 0 to 7 reaches every arm of the unions inside an operation. Not thread safe.
    /// </summary>
    internal sealed class NfsV41XdrSampleWriter
    {
        private const int MaximumPointerDepth = 1;

        private readonly Dictionary<string, XdrTypeSpecifier> _Types = new Dictionary<string, XdrTypeSpecifier>(StringComparer.Ordinal);
        private readonly Dictionary<string, XdrTypedefDefinition> _Typedefs = new Dictionary<string, XdrTypedefDefinition>(StringComparer.Ordinal);
        private readonly Dictionary<string, long> _Constants = new Dictionary<string, long>(StringComparer.Ordinal);
        private int _Variant;
        private int _PointerDepth;
        private uint _Counter;

        private NfsV41XdrSampleWriter(XdrDocument document)
        {
            _Constants["TRUE"] = 1;
            _Constants["FALSE"] = 0;
            _Constants["RPCSEC_GSS"] = 6;
            _Constants["AUTH_NONE"] = 0;
            _Constants["AUTH_SYS"] = 1;
            for (int index = 0; index < document.Definitions.Count; index++)
            {
                switch (document.Definitions[index])
                {
                    case XdrConstDefinition constant:
                        _Constants[constant.Name] = ParseNumber(constant.ValueExpression);
                        break;
                    case XdrTypedefDefinition typedef:
                        _Typedefs[typedef.Declarator.Identifier] = typedef;
                        Register(typedef.TypeSpecifier);
                        break;
                    case XdrTypeDefinition type:
                        Register(type.TypeSpecifier);
                        break;
                }
            }
        }

        /// <summary>
        /// Loads and parses a specification file below the repository root.
        /// </summary>
        /// <param name="relativePath">Path below the repository root, for example <c>specs/xdr/nfs4/nfs4_1.x</c>.</param>
        /// <returns>The writer.</returns>
        internal static NfsV41XdrSampleWriter Load(string relativePath)
        {
            string path = Path.Combine(RepositoryPaths.GetRepositoryRoot(), relativePath.Replace('/', Path.DirectorySeparatorChar));
            XdrDocument document = new XdrParser().ParseDocument(path, File.ReadAllText(path));
            return new NfsV41XdrSampleWriter(document);
        }

        /// <summary>
        /// Gets the value of a constant or enum member.
        /// </summary>
        /// <param name="name">Name.</param>
        /// <returns>The value.</returns>
        /// <exception cref="KeyNotFoundException">The name is not defined.</exception>
        internal long Constant(string name)
        {
            return _Constants[name];
        }

        /// <summary>
        /// Writes a sample of one arm of a named union (for example <c>nfs_argop4</c> arm <c>OP_OPEN</c>).
        /// </summary>
        /// <param name="unionName">Union type name.</param>
        /// <param name="caseLabel">Case label of the arm.</param>
        /// <param name="variant">Variant number; rotates nested union arms.</param>
        /// <returns>The encoding.</returns>
        /// <exception cref="ArgumentException">The union or label is not defined.</exception>
        internal byte[] WriteUnionArm(string unionName, string caseLabel, int variant)
        {
            if (!_Types.TryGetValue(unionName, out XdrTypeSpecifier? specifier) || specifier is not XdrUnionTypeSpecifier union)
            {
                throw new ArgumentException("Union '" + unionName + "' is not defined.", nameof(unionName));
            }

            _Variant = variant;
            _PointerDepth = 0;
            _Counter = 1;
            for (int index = 0; index < union.Arms.Count; index++)
            {
                XdrUnionArm arm = union.Arms[index];
                for (int labelIndex = 0; labelIndex < arm.CaseLabels.Count; labelIndex++)
                {
                    if (string.Equals(arm.CaseLabels[labelIndex], caseLabel, StringComparison.Ordinal))
                    {
                        XdrWriter writer = new XdrWriter();
                        WriteDiscriminant(union.SwitchType, Resolve(caseLabel), writer);
                        WriteArm(arm, writer);
                        return writer.ToArray();
                    }
                }
            }

            throw new ArgumentException("Union '" + unionName + "' has no arm '" + caseLabel + "'.", nameof(caseLabel));
        }

        /// <summary>
        /// Gets the number of arms of the largest union reachable from a type, which bounds the useful variants.
        /// </summary>
        /// <returns>The number of variants worth running (at least 1, at most 8).</returns>
        internal static int VariantCount => 8;

        /// <summary>
        /// Writes a sample of a named type.
        /// </summary>
        /// <param name="typeName">Type name.</param>
        /// <param name="variant">Variant number.</param>
        /// <returns>The encoding.</returns>
        internal byte[] Write(string typeName, int variant)
        {
            _Variant = variant;
            _PointerDepth = 0;
            _Counter = 1;
            XdrWriter writer = new XdrWriter();
            WriteType(new XdrIdentifierTypeSpecifier(typeName), writer);
            return writer.ToArray();
        }

        private static long ParseNumber(string expression)
        {
            string text = expression.Trim();
            bool negative = text.StartsWith('-');
            if (negative)
            {
                text = text.Substring(1);
            }

            ulong value = text.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
                ? ulong.Parse(text.Substring(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture)
                : ulong.Parse(text, NumberStyles.Integer, CultureInfo.InvariantCulture);
            return negative ? -(long)value : unchecked((long)value);
        }

        private void Register(XdrTypeSpecifier specifier)
        {
            switch (specifier)
            {
                case XdrStructTypeSpecifier structure when structure.Name is not null:
                    _Types[structure.Name] = structure;
                    break;
                case XdrUnionTypeSpecifier union when union.Name is not null:
                    _Types[union.Name] = union;
                    break;
                case XdrEnumTypeSpecifier enumeration:
                    if (enumeration.Name is not null)
                    {
                        _Types[enumeration.Name] = enumeration;
                    }

                    for (int index = 0; index < enumeration.Members.Count; index++)
                    {
                        _Constants[enumeration.Members[index].Name] = ResolveExpression(enumeration.Members[index].ValueExpression);
                    }

                    break;
            }
        }

        private long ResolveExpression(string expression)
        {
            return _Constants.TryGetValue(expression.Trim(), out long value) ? value : ParseNumber(expression);
        }

        private long Resolve(string label)
        {
            return ResolveExpression(label);
        }

        private uint NextValue()
        {
            _Counter++;
            return _Counter;
        }

        private void WriteArm(XdrUnionArm arm, XdrWriter writer)
        {
            if (arm.Declaration is not null)
            {
                WriteDeclared(arm.Declaration.TypeSpecifier, arm.Declaration.Declarator, writer);
            }
        }

        private void WriteDiscriminant(XdrTypeSpecifier switchType, long value, XdrWriter writer)
        {
            writer.WriteUInt32(unchecked((uint)value));
        }

        private void WriteDeclared(XdrTypeSpecifier specifier, XdrDeclarator declarator, XdrWriter writer)
        {
            switch (declarator.Kind)
            {
                case XdrDeclaratorKind.Identifier:
                    WriteType(specifier, writer);
                    return;
                case XdrDeclaratorKind.Pointer:
                    if (_PointerDepth >= MaximumPointerDepth)
                    {
                        writer.WriteUInt32(0U);
                        return;
                    }

                    writer.WriteUInt32(1U);
                    _PointerDepth++;
                    WriteType(specifier, writer);
                    _PointerDepth--;
                    return;
                case XdrDeclaratorKind.FixedArray:
                    {
                        int count = (int)ResolveExpression(declarator.BoundExpression ?? "1");
                        if (IsByteType(specifier))
                        {
                            writer.WriteFixedOpaque(SampleBytes(count));
                            return;
                        }

                        for (int index = 0; index < count; index++)
                        {
                            WriteType(specifier, writer);
                        }

                        return;
                    }

                default:
                    {
                        long bound = declarator.BoundExpression is null ? long.MaxValue : ResolveExpression(declarator.BoundExpression);
                        if (IsByteType(specifier))
                        {
                            writer.WriteVariableOpaque(SampleBytes((int)Math.Min(bound, 4L)));
                            return;
                        }

                        int count = (int)Math.Min(bound, 1L);
                        writer.WriteUInt32((uint)count);
                        for (int index = 0; index < count; index++)
                        {
                            WriteType(specifier, writer);
                        }

                        return;
                    }
            }
        }

        private static bool IsByteType(XdrTypeSpecifier specifier)
        {
            return specifier is XdrBuiltinTypeSpecifier builtin
                && (string.Equals(builtin.Name, "opaque", StringComparison.Ordinal) || string.Equals(builtin.Name, "string", StringComparison.Ordinal));
        }

        private byte[] SampleBytes(int count)
        {
            byte[] bytes = new byte[count];
            for (int index = 0; index < count; index++)
            {
                bytes[index] = (byte)('a' + ((NextValue() + (uint)index) % 26U));
            }

            return bytes;
        }

        private void WriteType(XdrTypeSpecifier specifier, XdrWriter writer)
        {
            switch (specifier)
            {
                case XdrBuiltinTypeSpecifier builtin:
                    WriteBuiltin(builtin.Name, writer);
                    return;
                case XdrIdentifierTypeSpecifier identifier:
                    WriteNamed(identifier.Name, writer);
                    return;
                case XdrQualifiedTypeSpecifier qualified:
                    WriteNamed(qualified.Name, writer);
                    return;
                case XdrEnumTypeSpecifier enumeration:
                    WriteEnum(enumeration, writer);
                    return;
                case XdrStructTypeSpecifier structure:
                    for (int index = 0; index < structure.Fields.Count; index++)
                    {
                        WriteDeclared(structure.Fields[index].TypeSpecifier, structure.Fields[index].Declarator, writer);
                    }

                    return;
                case XdrUnionTypeSpecifier union:
                    WriteUnion(union, writer);
                    return;
                default:
                    throw new InvalidDataException("Unsupported XDR type specifier " + specifier + ".");
            }
        }

        private void WriteBuiltin(string name, XdrWriter writer)
        {
            switch (name)
            {
                case "void":
                    return;
                case "bool":
                    writer.WriteBoolean(true);
                    return;
                case "hyper":
                case "unsigned hyper":
                    writer.WriteUInt64(NextValue());
                    return;
                case "float":
                    writer.WriteSingle(1.5F);
                    return;
                case "double":
                    writer.WriteDouble(1.5D);
                    return;
                default:
                    writer.WriteUInt32(NextValue());
                    return;
            }
        }

        private void WriteNamed(string name, XdrWriter writer)
        {
            switch (name)
            {
                case "int32_t":
                case "uint32_t":
                    writer.WriteUInt32(NextValue());
                    return;
                case "int64_t":
                case "uint64_t":
                    writer.WriteUInt64(NextValue());
                    return;
                case "authsys_parms":
                    // RFC 5531 Appendix A: stamp, machinename<255>, uid, gid, gids<16>.
                    writer.WriteUInt32(NextValue());
                    writer.WriteVariableOpaque(Encoding.ASCII.GetBytes("host"));
                    writer.WriteUInt32(NextValue());
                    writer.WriteUInt32(NextValue());
                    writer.WriteUInt32(1U);
                    writer.WriteUInt32(NextValue());
                    return;
            }

            if (_Typedefs.TryGetValue(name, out XdrTypedefDefinition? typedef))
            {
                WriteDeclared(typedef.TypeSpecifier, typedef.Declarator, writer);
                return;
            }

            if (_Types.TryGetValue(name, out XdrTypeSpecifier? specifier))
            {
                WriteType(specifier, writer);
                return;
            }

            throw new InvalidDataException("XDR type '" + name + "' is not defined.");
        }

        private void WriteEnum(XdrEnumTypeSpecifier enumeration, XdrWriter writer)
        {
            XdrEnumMember member = enumeration.Members[_Variant % enumeration.Members.Count];
            writer.WriteUInt32(unchecked((uint)ResolveExpression(member.ValueExpression)));
        }

        private void WriteUnion(XdrUnionTypeSpecifier union, XdrWriter writer)
        {
            XdrUnionArm arm = union.Arms[_Variant % union.Arms.Count];
            long discriminant;
            if (!arm.IsDefault && arm.CaseLabels.Count > 0)
            {
                discriminant = Resolve(arm.CaseLabels[0]);
            }
            else
            {
                discriminant = DefaultDiscriminant(union);
            }

            WriteDiscriminant(union.SwitchType, discriminant, writer);
            WriteArm(arm, writer);
        }

        private long DefaultDiscriminant(XdrUnionTypeSpecifier union)
        {
            HashSet<long> labels = new HashSet<long>();
            for (int index = 0; index < union.Arms.Count; index++)
            {
                for (int labelIndex = 0; labelIndex < union.Arms[index].CaseLabels.Count; labelIndex++)
                {
                    labels.Add(Resolve(union.Arms[index].CaseLabels[labelIndex]));
                }
            }

            XdrEnumTypeSpecifier? enumeration = FindEnum(union.SwitchType);
            if (enumeration is not null)
            {
                for (int index = enumeration.Members.Count - 1; index >= 0; index--)
                {
                    long value = ResolveExpression(enumeration.Members[index].ValueExpression);
                    if (!labels.Contains(value))
                    {
                        return value;
                    }
                }
            }

            long candidate = 0;
            while (labels.Contains(candidate))
            {
                candidate++;
            }

            return candidate;
        }

        private XdrEnumTypeSpecifier? FindEnum(XdrTypeSpecifier specifier)
        {
            switch (specifier)
            {
                case XdrEnumTypeSpecifier enumeration:
                    return enumeration;
                case XdrIdentifierTypeSpecifier identifier:
                    if (_Types.TryGetValue(identifier.Name, out XdrTypeSpecifier? named))
                    {
                        return named as XdrEnumTypeSpecifier;
                    }

                    if (_Typedefs.TryGetValue(identifier.Name, out XdrTypedefDefinition? typedef))
                    {
                        return FindEnum(typedef.TypeSpecifier);
                    }

                    return null;
                default:
                    return null;
            }
        }
    }
}
