namespace Test.Shared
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
    /// Spec-driven XDR grammar for the decode-hardening fuzz suites. It reads the vendored <c>.x</c> files under
    /// <c>specs/xdr</c>, generates random encodings that are valid for a named type, and independently decides whether a byte
    /// string is a valid encoding (RFC 4506), so the fuzz oracle does not depend on the generated decoders it checks.
    /// </summary>
    internal sealed class HardeningDecodeXdrGrammar
    {
        private const int MaximumGenerationDepth = 8;

        private static readonly UTF8Encoding StrictUtf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

        private readonly Dictionary<string, XdrTypeSpecifier> _NamedTypes = new Dictionary<string, XdrTypeSpecifier>(StringComparer.Ordinal);
        private readonly Dictionary<string, XdrDeclarator> _TypedefDeclarators = new Dictionary<string, XdrDeclarator>(StringComparer.Ordinal);
        private readonly Dictionary<string, string> _Constants = new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly List<XdrProgramDefinition> _Programs = new List<XdrProgramDefinition>();

        private HardeningDecodeXdrGrammar()
        {
        }

        /// <summary>
        /// Gets the hook that may replace the generated value of a named type; it returns true when it wrote the value.
        /// </summary>
        internal Func<string, Random, XdrWriter, bool>? Override { get; set; }

        /// <summary>
        /// Gets the hook that may choose the discriminant of a named union; it returns null to let the grammar choose.
        /// </summary>
        internal Func<string, Random, long?>? UnionChooser { get; set; }

        /// <summary>
        /// Gets the enums the server decodes as open (any value), matching the <c>openEnums</c> list of the project in
        /// <c>src/OpenNFS.XdrGen/xdrgen.json</c>; every other enum value must be a declared member (RFC 4506 Section 4.3).
        /// </summary>
        internal HashSet<string> OpenEnums { get; } = new HashSet<string>(StringComparer.Ordinal);

        internal static HardeningDecodeXdrGrammar Load(params string[] relativeSpecPaths)
        {
            HardeningDecodeXdrGrammar grammar = new HardeningDecodeXdrGrammar();
            string root = Path.Combine(RepositoryPaths.GetRepositoryRoot(), "specs", "xdr");
            XdrParser parser = new XdrParser();
            foreach (string relative in relativeSpecPaths)
            {
                string path = Path.Combine(root, relative);
                XdrDocument document = parser.ParseDocument(path, File.ReadAllText(path));
                grammar.AddDocument(document);
                grammar.AddOpenEnums(relative);
            }

            return grammar;
        }

        private void AddOpenEnums(string relativeSpecPath)
        {
            // Mirrors the openEnums lists in src/OpenNFS.XdrGen/xdrgen.json.
            string[] names;
            if (relativeSpecPath.StartsWith("nfs3/", StringComparison.Ordinal))
            {
                names = new string[] { "mountstat3", "nfsstat3", "nlm4_stats", "res" };
            }
            else if (relativeSpecPath == "nfs4/nfs4_0.x")
            {
                names = new string[] { "nfs_cb_opnum4", "nfs_opnum4", "nfsstat4" };
            }
            else if (relativeSpecPath.StartsWith("nfs4/", StringComparison.Ordinal))
            {
                names = new string[] { "layouttype4", "nfs_cb_opnum4", "nfs_opnum4", "nfsstat4" };
            }
            else
            {
                names = Array.Empty<string>();
            }

            foreach (string name in names)
            {
                OpenEnums.Add(name);
            }
        }

        internal IReadOnlyList<HardeningDecodeProcedure> GetProcedures(string programName, string versionName)
        {
            List<HardeningDecodeProcedure> procedures = new List<HardeningDecodeProcedure>();
            foreach (XdrProgramDefinition program in _Programs)
            {
                if (!string.Equals(program.Name, programName, StringComparison.Ordinal))
                {
                    continue;
                }

                foreach (XdrVersionDefinition version in program.Versions)
                {
                    if (!string.Equals(version.Name, versionName, StringComparison.Ordinal))
                    {
                        continue;
                    }

                    foreach (XdrProcedureDefinition procedure in version.Procedures)
                    {
                        procedures.Add(new HardeningDecodeProcedure(
                            procedure.Name,
                            checked((uint)ResolveValue(procedure.ValueExpression)),
                            procedure.ArgumentType,
                            procedure.ReturnType));
                    }
                }
            }

            if (procedures.Count == 0)
            {
                throw new InvalidOperationException("The XDR grammar has no procedures for " + programName + " version " + versionName + ".");
            }

            return procedures;
        }

        internal long ResolveValue(string expression)
        {
            return ResolveValue(expression, 0);
        }

        internal XdrTypeSpecifier GetNamedType(string typeName)
        {
            if (!_NamedTypes.TryGetValue(typeName, out XdrTypeSpecifier? specifier))
            {
                throw new InvalidOperationException("The XDR grammar does not define type '" + typeName + "'.");
            }

            return specifier;
        }

        internal IReadOnlyList<long> GetUnionCaseValues(string unionTypeName)
        {
            XdrUnionTypeSpecifier union = ResolveUnion(GetNamedType(unionTypeName));
            List<long> values = new List<long>();
            foreach (XdrUnionArm arm in union.Arms)
            {
                foreach (string label in arm.CaseLabels)
                {
                    values.Add(ResolveCaseLabel(union, label));
                }
            }

            return values;
        }

        internal byte[] Generate(XdrTypeSpecifier specifier, Random random)
        {
            XdrWriter writer = new XdrWriter();
            WriteDeclared(specifier, new XdrDeclarator("value", XdrDeclaratorKind.Identifier, null), random, writer, 0);
            return writer.ToArray();
        }

        internal byte[] Generate(string typeName, Random random)
        {
            return Generate(new XdrIdentifierTypeSpecifier(typeName), random);
        }

        internal void WriteUnionArm(string unionTypeName, long discriminant, Random random, XdrWriter writer)
        {
            XdrUnionTypeSpecifier union = ResolveUnion(GetNamedType(unionTypeName));
            WriteUnion(union, discriminant, random, writer, 1);
        }

        internal bool IsValid(XdrTypeSpecifier specifier, ReadOnlyMemory<byte> payload)
        {
            XdrReader reader = new XdrReader(payload);
            if (!TryConsume(specifier, reader))
            {
                return false;
            }

            return reader.RemainingLength == 0;
        }

        internal bool IsValid(string typeName, ReadOnlyMemory<byte> payload)
        {
            return IsValid(new XdrIdentifierTypeSpecifier(typeName), payload);
        }

        internal bool TryConsume(XdrTypeSpecifier specifier, XdrReader reader)
        {
            try
            {
                ConsumeDeclared(specifier, new XdrDeclarator("value", XdrDeclaratorKind.Identifier, null), reader, 0);
                return true;
            }
            catch (XdrDataException)
            {
                return false;
            }
        }

        internal bool TryConsume(string typeName, XdrReader reader)
        {
            return TryConsume(new XdrIdentifierTypeSpecifier(typeName), reader);
        }

        private static XdrDataException Invalid(string message, XdrReader reader)
        {
            return new XdrDataException(message, reader.Position);
        }

        private void AddDocument(XdrDocument document)
        {
            foreach (XdrDefinition definition in document.Definitions)
            {
                switch (definition)
                {
                    case XdrConstDefinition constant:
                        _Constants[constant.Name] = constant.ValueExpression;
                        break;
                    case XdrTypedefDefinition typedef:
                        _NamedTypes[typedef.Declarator.Identifier] = typedef.TypeSpecifier;
                        _TypedefDeclarators[typedef.Declarator.Identifier] = typedef.Declarator;
                        AddEnumMembers(typedef.TypeSpecifier);
                        break;
                    case XdrTypeDefinition type:
                        AddTypeDefinition(type.TypeSpecifier);
                        break;
                    case XdrProgramDefinition program:
                        _Programs.Add(program);
                        _Constants[program.Name] = program.ValueExpression;
                        foreach (XdrVersionDefinition version in program.Versions)
                        {
                            _Constants[version.Name] = version.ValueExpression;
                            foreach (XdrProcedureDefinition procedure in version.Procedures)
                            {
                                _Constants[procedure.Name] = procedure.ValueExpression;
                            }
                        }

                        break;
                }
            }
        }

        private void AddTypeDefinition(XdrTypeSpecifier specifier)
        {
            string? name = specifier switch
            {
                XdrEnumTypeSpecifier enumSpecifier => enumSpecifier.Name,
                XdrStructTypeSpecifier structSpecifier => structSpecifier.Name,
                XdrUnionTypeSpecifier unionSpecifier => unionSpecifier.Name,
                _ => null,
            };

            if (name is not null)
            {
                _NamedTypes[name] = specifier;
            }

            AddEnumMembers(specifier);
        }

        private void AddEnumMembers(XdrTypeSpecifier specifier)
        {
            if (specifier is XdrEnumTypeSpecifier enumSpecifier)
            {
                foreach (XdrEnumMember member in enumSpecifier.Members)
                {
                    _Constants[member.Name] = member.ValueExpression;
                }
            }
        }

        private long ResolveValue(string expression, int depth)
        {
            if (depth > 32)
            {
                throw new InvalidOperationException("The XDR constant '" + expression + "' is recursive.");
            }

            string trimmed = expression.Trim();
            bool negative = trimmed.StartsWith("-", StringComparison.Ordinal);
            string body = negative ? trimmed.Substring(1).Trim() : trimmed;
            long value;
            if (body.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            {
                value = long.Parse(body.Substring(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            }
            else if (body.Length > 0 && char.IsDigit(body[0]))
            {
                value = body.Length > 1 && body[0] == '0'
                    ? Convert.ToInt64(body, 8)
                    : long.Parse(body, NumberStyles.Integer, CultureInfo.InvariantCulture);
            }
            else if (_Constants.TryGetValue(body, out string? constant))
            {
                value = ResolveValue(constant, depth + 1);
            }
            else
            {
                value = body switch
                {
                    "AUTH_NONE" => 0,
                    "AUTH_SYS" => 1,
                    "AUTH_SHORT" => 2,
                    "AUTH_DH" => 3,
                    "RPCSEC_GSS" => 6,
                    "TRUE" => 1,
                    "FALSE" => 0,
                    _ => throw new InvalidOperationException("The XDR grammar cannot resolve the constant '" + body + "'."),
                };
            }

            return negative ? -value : value;
        }

        private XdrTypeSpecifier Resolve(XdrTypeSpecifier specifier, out XdrDeclarator? typedefDeclarator)
        {
            typedefDeclarator = null;
            string? name = specifier switch
            {
                XdrIdentifierTypeSpecifier identifier => identifier.Name,
                XdrQualifiedTypeSpecifier qualified => qualified.Name,
                _ => null,
            };

            if (name is null)
            {
                return specifier;
            }

            switch (name)
            {
                case "int32_t":
                case "long":
                    return new XdrBuiltinTypeSpecifier("int");
                case "uint32_t":
                    return new XdrBuiltinTypeSpecifier("unsigned int");
                case "int64_t":
                    return new XdrBuiltinTypeSpecifier("hyper");
                case "uint64_t":
                    return new XdrBuiltinTypeSpecifier("unsigned hyper");
            }

            XdrTypeSpecifier resolved = GetNamedType(name);
            if (_TypedefDeclarators.TryGetValue(name, out XdrDeclarator? declarator))
            {
                typedefDeclarator = declarator;
            }

            return resolved;
        }

        private XdrTypeSpecifier ResolveDeep(XdrTypeSpecifier specifier)
        {
            XdrTypeSpecifier current = specifier;
            for (int depth = 0; depth < 32; depth++)
            {
                XdrTypeSpecifier next = Resolve(current, out _);
                if (ReferenceEquals(next, current) || !(next is XdrIdentifierTypeSpecifier || next is XdrQualifiedTypeSpecifier))
                {
                    return next;
                }

                current = next;
            }

            return current;
        }

        private XdrUnionTypeSpecifier ResolveUnion(XdrTypeSpecifier specifier)
        {
            XdrTypeSpecifier resolved = ResolveDeep(specifier);
            if (resolved is XdrUnionTypeSpecifier union)
            {
                return union;
            }

            throw new InvalidOperationException("The XDR type is not a union.");
        }

        private long ResolveCaseLabel(XdrUnionTypeSpecifier union, string label)
        {
            return ResolveValue(label);
        }

        private bool IsBoolSwitch(XdrUnionTypeSpecifier union)
        {
            XdrTypeSpecifier switchType = ResolveDeep(union.SwitchType);
            return switchType is XdrBuiltinTypeSpecifier builtin && builtin.Name == "bool";
        }

        private bool IsUnsignedSwitch(XdrUnionTypeSpecifier union)
        {
            XdrTypeSpecifier switchType = ResolveDeep(union.SwitchType);
            return switchType is XdrBuiltinTypeSpecifier builtin && builtin.Name.StartsWith("unsigned", StringComparison.Ordinal);
        }

        private uint? ResolveBound(XdrDeclarator declarator)
        {
            if (declarator.BoundExpression is null || declarator.BoundExpression.Trim().Length == 0)
            {
                return null;
            }

            return checked((uint)ResolveValue(declarator.BoundExpression));
        }

        private int GenerateCount(Random random, uint? bound, int depth, int typicalMaximum)
        {
            int ceiling = depth >= MaximumGenerationDepth ? 0 : typicalMaximum;
            if (bound.HasValue)
            {
                ceiling = (int)Math.Min((uint)ceiling, bound.Value);
                if (random.Next(16) == 0 && bound.Value <= 1024U)
                {
                    return (int)bound.Value;
                }
            }

            return random.Next(ceiling + 1);
        }

        private void WriteDeclared(XdrTypeSpecifier specifier, XdrDeclarator declarator, Random random, XdrWriter writer, int depth)
        {
            if (declarator.Kind == XdrDeclaratorKind.Identifier
                && specifier is XdrIdentifierTypeSpecifier named
                && Override is not null
                && Override(named.Name, random, writer))
            {
                return;
            }

            XdrTypeSpecifier resolved = Resolve(specifier, out XdrDeclarator? typedefDeclarator);
            if (typedefDeclarator is not null && typedefDeclarator.Kind != XdrDeclaratorKind.Identifier)
            {
                // A typedef such as opaque nfs_fh3<64>: its declarator applies before the use site's (which is an identifier).
                if (declarator.Kind == XdrDeclaratorKind.Identifier)
                {
                    WriteDeclared(resolved, typedefDeclarator, random, writer, depth);
                    return;
                }

                // An array of a typedef'd array: write the elements through the typedef.
                WriteArray(new XdrIdentifierTypeSpecifier(((XdrIdentifierTypeSpecifier)specifier).Name), declarator, random, writer, depth);
                return;
            }

            if (resolved is XdrIdentifierTypeSpecifier || resolved is XdrQualifiedTypeSpecifier)
            {
                // A typedef of another named type (typedef uint64 cookie3): follow the chain with the use site's declarator.
                WriteDeclared(resolved, declarator, random, writer, depth);
                return;
            }

            if (declarator.Kind == XdrDeclaratorKind.Identifier)
            {
                WriteValue(resolved, random, writer, depth);
                return;
            }

            WriteArray(resolved, declarator, random, writer, depth);
        }

        private void WriteArray(XdrTypeSpecifier elementType, XdrDeclarator declarator, Random random, XdrWriter writer, int depth)
        {
            XdrTypeSpecifier resolved = Resolve(elementType, out XdrDeclarator? typedefDeclarator);
            bool elementIsTypedefArray = typedefDeclarator is not null && typedefDeclarator.Kind != XdrDeclaratorKind.Identifier;
            string builtinName = !elementIsTypedefArray && resolved is XdrBuiltinTypeSpecifier builtin ? builtin.Name : string.Empty;
            uint? bound = ResolveBound(declarator);
            switch (declarator.Kind)
            {
                case XdrDeclaratorKind.Pointer:
                    if (depth >= MaximumGenerationDepth || random.Next(3) == 0)
                    {
                        writer.WriteBoolean(false);
                    }
                    else
                    {
                        writer.WriteBoolean(true);
                        WriteDeclared(elementType, new XdrDeclarator("value", XdrDeclaratorKind.Identifier, null), random, writer, depth + 1);
                    }

                    return;

                case XdrDeclaratorKind.FixedArray:
                    if (builtinName == "opaque")
                    {
                        byte[] fixedBytes = new byte[(int)bound!.Value];
                        random.NextBytes(fixedBytes);
                        writer.WriteFixedOpaque(fixedBytes);
                        return;
                    }

                    for (uint index = 0; index < bound!.Value; index++)
                    {
                        WriteDeclared(elementType, new XdrDeclarator("value", XdrDeclaratorKind.Identifier, null), random, writer, depth + 1);
                    }

                    return;

                case XdrDeclaratorKind.VariableArray:
                    if (builtinName == "opaque")
                    {
                        byte[] variableBytes = new byte[GenerateCount(random, bound, depth, 24)];
                        random.NextBytes(variableBytes);
                        writer.WriteVariableOpaque(variableBytes);
                        return;
                    }

                    if (builtinName == "string")
                    {
                        int length = GenerateCount(random, bound, depth, 12);
                        StringBuilder builder = new StringBuilder();
                        for (int index = 0; index < length; index++)
                        {
                            builder.Append((char)('a' + random.Next(26)));
                        }

                        writer.WriteString(builder.ToString());
                        return;
                    }

                    int count = GenerateCount(random, bound, depth, 3);
                    writer.WriteUInt32((uint)count);
                    for (int index = 0; index < count; index++)
                    {
                        WriteDeclared(elementType, new XdrDeclarator("value", XdrDeclaratorKind.Identifier, null), random, writer, depth + 1);
                    }

                    return;
            }
        }

        private void WriteValue(XdrTypeSpecifier resolved, Random random, XdrWriter writer, int depth)
        {
            switch (resolved)
            {
                case XdrBuiltinTypeSpecifier builtin:
                    WriteBuiltin(builtin.Name, random, writer);
                    return;
                case XdrEnumTypeSpecifier enumSpecifier:
                    XdrEnumMember member = enumSpecifier.Members[random.Next(enumSpecifier.Members.Count)];
                    writer.WriteInt32(unchecked((int)ResolveValue(member.ValueExpression)));
                    return;
                case XdrStructTypeSpecifier structSpecifier:
                    foreach (XdrFieldDeclaration field in structSpecifier.Fields)
                    {
                        WriteDeclared(field.TypeSpecifier, field.Declarator, random, writer, depth + 1);
                    }

                    return;
                case XdrUnionTypeSpecifier union:
                    long? chosen = union.Name is not null && UnionChooser is not null ? UnionChooser(union.Name, random) : null;
                    WriteUnion(union, chosen ?? ChooseDiscriminant(union, random), random, writer, depth);
                    return;
                default:
                    throw new InvalidOperationException("The XDR grammar cannot generate " + resolved.GetType().Name + ".");
            }
        }

        private long ChooseDiscriminant(XdrUnionTypeSpecifier union, Random random)
        {
            List<long> labels = new List<long>();
            bool hasDefault = false;
            foreach (XdrUnionArm arm in union.Arms)
            {
                hasDefault |= arm.IsDefault;
                foreach (string label in arm.CaseLabels)
                {
                    labels.Add(ResolveCaseLabel(union, label));
                }
            }

            if (labels.Count == 0 || (hasDefault && random.Next(4) == 0))
            {
                XdrTypeSpecifier switchType = ResolveDeep(union.SwitchType);
                if (switchType is XdrEnumTypeSpecifier enumSpecifier)
                {
                    return ResolveValue(enumSpecifier.Members[random.Next(enumSpecifier.Members.Count)].ValueExpression);
                }

                if (IsBoolSwitch(union))
                {
                    return random.Next(2);
                }

                return random.Next(1, 100000);
            }

            return labels[random.Next(labels.Count)];
        }

        private void WriteUnion(XdrUnionTypeSpecifier union, long discriminant, Random random, XdrWriter writer, int depth)
        {
            if (IsBoolSwitch(union))
            {
                writer.WriteBoolean(discriminant != 0);
            }
            else if (IsUnsignedSwitch(union))
            {
                writer.WriteUInt32(unchecked((uint)discriminant));
            }
            else
            {
                writer.WriteInt32(unchecked((int)discriminant));
            }

            XdrUnionArm? arm = FindArm(union, discriminant);
            if (arm?.Declaration is not null)
            {
                WriteDeclared(arm.Declaration.TypeSpecifier, arm.Declaration.Declarator, random, writer, depth + 1);
            }
        }

        private XdrUnionArm? FindArm(XdrUnionTypeSpecifier union, long discriminant)
        {
            XdrUnionArm? defaultArm = null;
            foreach (XdrUnionArm arm in union.Arms)
            {
                if (arm.IsDefault)
                {
                    defaultArm = arm;
                }

                foreach (string label in arm.CaseLabels)
                {
                    if (ResolveCaseLabel(union, label) == discriminant)
                    {
                        return arm;
                    }
                }
            }

            return defaultArm;
        }

        private static void WriteBuiltin(string name, Random random, XdrWriter writer)
        {
            switch (name)
            {
                case "int":
                    writer.WriteInt32(random.Next(4) == 0 ? random.Next(int.MinValue, int.MaxValue) : random.Next(0, 8));
                    return;
                case "unsigned":
                case "unsigned int":
                case "unsigned long":
                case "long":
                    writer.WriteUInt32(random.Next(4) == 0 ? unchecked((uint)random.Next(int.MinValue, int.MaxValue)) : (uint)random.Next(0, 8));
                    return;
                case "hyper":
                    writer.WriteInt64(random.Next(4) == 0 ? random.NextInt64(long.MinValue, long.MaxValue) : random.Next(0, 4096));
                    return;
                case "unsigned hyper":
                    writer.WriteUInt64(random.Next(4) == 0 ? unchecked((ulong)random.NextInt64(long.MinValue, long.MaxValue)) : (ulong)random.Next(0, 4096));
                    return;
                case "bool":
                    writer.WriteBoolean(random.Next(2) == 1);
                    return;
                case "float":
                    writer.WriteSingle((float)random.NextDouble());
                    return;
                case "double":
                    writer.WriteDouble(random.NextDouble());
                    return;
                case "void":
                    return;
                case "string":
                    writer.WriteString("s" + random.Next(100).ToString(CultureInfo.InvariantCulture));
                    return;
                default:
                    throw new InvalidOperationException("The XDR grammar cannot generate the builtin '" + name + "'.");
            }
        }

        private void ConsumeDeclared(XdrTypeSpecifier specifier, XdrDeclarator declarator, XdrReader reader, int depth)
        {
            if (depth > 64)
            {
                throw Invalid("The encoding nests deeper than the validator allows.", reader);
            }

            XdrTypeSpecifier resolved = Resolve(specifier, out XdrDeclarator? typedefDeclarator);
            if (typedefDeclarator is not null && typedefDeclarator.Kind != XdrDeclaratorKind.Identifier)
            {
                if (declarator.Kind == XdrDeclaratorKind.Identifier)
                {
                    ConsumeDeclared(resolved, typedefDeclarator, reader, depth);
                    return;
                }

                ConsumeArray(specifier, declarator, reader, depth);
                return;
            }

            if (resolved is XdrIdentifierTypeSpecifier || resolved is XdrQualifiedTypeSpecifier)
            {
                ConsumeDeclared(resolved, declarator, reader, depth + 1);
                return;
            }

            if (declarator.Kind == XdrDeclaratorKind.Identifier)
            {
                ConsumeValue(resolved, reader, depth);
                return;
            }

            ConsumeArray(resolved, declarator, reader, depth);
        }

        private void ConsumeArray(XdrTypeSpecifier elementType, XdrDeclarator declarator, XdrReader reader, int depth)
        {
            XdrTypeSpecifier resolved = Resolve(elementType, out XdrDeclarator? typedefDeclarator);
            bool elementIsTypedefArray = typedefDeclarator is not null && typedefDeclarator.Kind != XdrDeclaratorKind.Identifier;
            string builtinName = !elementIsTypedefArray && resolved is XdrBuiltinTypeSpecifier builtin ? builtin.Name : string.Empty;
            uint? bound = ResolveBound(declarator);
            XdrDeclarator element = new XdrDeclarator("value", XdrDeclaratorKind.Identifier, null);
            switch (declarator.Kind)
            {
                case XdrDeclaratorKind.Pointer:
                    if (reader.ReadBoolean())
                    {
                        ConsumeDeclared(elementType, element, reader, depth + 1);
                    }

                    return;

                case XdrDeclaratorKind.FixedArray:
                    if (builtinName == "opaque")
                    {
                        reader.ReadFixedOpaque((int)bound!.Value);
                        return;
                    }

                    for (uint index = 0; index < bound!.Value; index++)
                    {
                        ConsumeDeclared(elementType, element, reader, depth + 1);
                    }

                    return;

                case XdrDeclaratorKind.VariableArray:
                    if (builtinName == "opaque")
                    {
                        reader.ReadVariableOpaque(bound);
                        return;
                    }

                    if (builtinName == "string")
                    {
                        int position = reader.Position;
                        byte[] encoded = reader.ReadVariableOpaque(bound);
                        try
                        {
                            StrictUtf8.GetString(encoded);
                        }
                        catch (DecoderFallbackException exception)
                        {
                            throw new XdrDataException("The string is not valid UTF-8.", position, exception);
                        }

                        return;
                    }

                    uint count = reader.ReadUInt32();
                    if (bound.HasValue && count > bound.Value)
                    {
                        throw Invalid("The array count exceeds its bound.", reader);
                    }

                    if (count > (uint)(reader.RemainingLength / 4))
                    {
                        throw Invalid("The array count exceeds the remaining data.", reader);
                    }

                    for (uint index = 0; index < count; index++)
                    {
                        ConsumeDeclared(elementType, element, reader, depth + 1);
                    }

                    return;
            }
        }

        private void ConsumeValue(XdrTypeSpecifier resolved, XdrReader reader, int depth)
        {
            switch (resolved)
            {
                case XdrBuiltinTypeSpecifier builtin:
                    ConsumeBuiltin(builtin.Name, reader);
                    return;
                case XdrEnumTypeSpecifier enumSpecifier:
                    int value = reader.ReadInt32();
                    if (!IsOpenEnum(enumSpecifier) && !IsEnumMember(enumSpecifier, value))
                    {
                        throw Invalid("The enum value " + value + " is not declared.", reader);
                    }

                    return;
                case XdrStructTypeSpecifier structSpecifier:
                    foreach (XdrFieldDeclaration field in structSpecifier.Fields)
                    {
                        ConsumeDeclared(field.TypeSpecifier, field.Declarator, reader, depth + 1);
                    }

                    return;
                case XdrUnionTypeSpecifier union:
                    long discriminant;
                    if (IsBoolSwitch(union))
                    {
                        discriminant = reader.ReadBoolean() ? 1 : 0;
                    }
                    else if (IsUnsignedSwitch(union))
                    {
                        discriminant = reader.ReadUInt32();
                    }
                    else
                    {
                        XdrTypeSpecifier switchType = ResolveDeep(union.SwitchType);
                        discriminant = reader.ReadInt32();
                        if (switchType is XdrEnumTypeSpecifier switchEnum && !IsOpenEnum(switchEnum) && !IsEnumMember(switchEnum, discriminant))
                        {
                            throw Invalid("The union discriminant " + discriminant + " is not a member of its enum.", reader);
                        }
                    }

                    XdrUnionArm? arm = FindArm(union, discriminant);
                    if (arm is null)
                    {
                        throw Invalid("The union discriminant " + discriminant + " selects no arm.", reader);
                    }

                    if (arm.Declaration is not null)
                    {
                        ConsumeDeclared(arm.Declaration.TypeSpecifier, arm.Declaration.Declarator, reader, depth + 1);
                    }

                    return;
                default:
                    throw new InvalidOperationException("The XDR grammar cannot validate " + resolved.GetType().Name + ".");
            }
        }

        private bool IsEnumMember(XdrEnumTypeSpecifier enumSpecifier, long value)
        {
            foreach (XdrEnumMember member in enumSpecifier.Members)
            {
                if (unchecked((int)ResolveValue(member.ValueExpression)) == value)
                {
                    return true;
                }
            }

            return false;
        }

        private bool IsOpenEnum(XdrEnumTypeSpecifier specifier)
        {
            foreach (string name in OpenEnums)
            {
                if (_NamedTypes.TryGetValue(name, out XdrTypeSpecifier? named) && ReferenceEquals(named, specifier))
                {
                    return true;
                }
            }

            return false;
        }

        private static void ConsumeBuiltin(string name, XdrReader reader)
        {
            switch (name)
            {
                case "int":
                case "unsigned":
                case "unsigned int":
                case "unsigned long":
                case "long":
                case "float":
                    reader.ReadUInt32();
                    return;
                case "hyper":
                case "unsigned hyper":
                case "double":
                    reader.ReadUInt64();
                    return;
                case "bool":
                    reader.ReadBoolean();
                    return;
                case "void":
                    return;
                case "string":
                    // A bare string result type (RPCBPROC_GETADDR returns string): string<> with no bound.
                    int position = reader.Position;
                    byte[] encoded = reader.ReadVariableOpaque(null);
                    try
                    {
                        StrictUtf8.GetString(encoded);
                    }
                    catch (DecoderFallbackException exception)
                    {
                        throw new XdrDataException("The string is not valid UTF-8.", position, exception);
                    }

                    return;
                default:
                    throw new InvalidOperationException("The XDR grammar cannot validate the builtin '" + name + "'.");
            }
        }
    }
}
