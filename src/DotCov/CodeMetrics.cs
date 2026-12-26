using System.Collections.Frozen;
using System.Globalization;
using System.Xml;
using System.Text.RegularExpressions;

namespace DotCov;

/// <summary>What kind of member a <see cref="CodeMetricsMember"/> was read from.</summary>
[Fprog.FunctionalCore]
public enum CodeMetricsMemberKind
{
    /// <summary>An ordinary method, constructor, or operator.</summary>
    Method,

    /// <summary>A property/event accessor (<c>get</c>/<c>set</c>/<c>init</c>/<c>add</c>/<c>remove</c>).</summary>
    Accessor,

    /// <summary>A property aggregate (its complexity is the sum over its accessors).</summary>
    Property,

    /// <summary>A field (initializer complexity; no coverage counterpart of its own).</summary>
    Field,

    /// <summary>An event aggregate.</summary>
    Event,
}

/// <summary>
/// One member's cyclomatic complexity from a Microsoft.CodeAnalysis.Metrics report
/// (<c>dotnet msbuild /t:Metrics</c> with the <c>Microsoft.CodeAnalysis.Metrics</c> package).
/// </summary>
/// <param name="TypeName">
/// Full type identity: the enclosing <c>&lt;Namespace Name&gt;</c> plus the <c>&lt;NamedType Name&gt;</c>
/// chain (nested types are dotted), with generic parameter lists stripped —
/// e.g. <c>MyApp.Stack</c> for <c>&lt;NamedType Name="Stack&lt;T&gt;"&gt;</c> under <c>MyApp</c>.
/// </param>
/// <param name="MemberName">
/// Normalized member name in coverage spelling: <c>Add</c>, <c>.ctor</c>, <c>get_Value</c>,
/// <c>op_Equality</c>, <c>Item</c> for indexers — derived from the display-string
/// <c>Name</c> attribute so it can match Cobertura method names directly.
/// </param>
/// <param name="Kind">Member kind — accessors and methods are gate-matchable; aggregates are fallbacks.</param>
/// <param name="Arity">Parameter count from a method or indexer display, including the value
/// parameter for indexer setters; otherwise <c>null</c>.</param>
/// <param name="CyclomaticComplexity">Roslyn's cyclomatic complexity for the member; 0 when the metrics
/// file gives none or an invalid value. Below 1 is no measurement and never scores.</param>
/// <param name="DisplayName">The raw <c>Name</c> attribute, kept verbatim for unmatched-member listings
/// (Visual Basic displays included).</param>
[Fprog.FunctionalCore]
public readonly record struct CodeMetricsMember(
    string TypeName,
    string MemberName,
    CodeMetricsMemberKind Kind,
    int? Arity,
    int CyclomaticComplexity,
    string DisplayName)
{
    /// <summary>
    /// Executable lines reported by Roslyn. Zero identifies a declaration without a
    /// measurable body; null means the metric is absent or invalid, not zero.
    /// </summary>
    public int? ExecutableLines { get; init; }

    /// <summary>Source path reported by the metrics producer, when available.</summary>
    public string? File { get; init; }

    /// <summary>IL type identity with generic arity retained; null for callers using the legacy type name.</summary>
    public string? TypeIdentity { get; init; }
}

/// <summary>
/// Streaming reader for the Microsoft.CodeAnalysis.Metrics XML shape
/// (<c>CodeMetricsReport/Targets/Target/Assembly/Namespaces/Namespace/Types/NamedType/Members</c>,
/// with <c>Method</c>/<c>Field</c>/<c>Property</c>/<c>Event</c> members, properties carrying an
/// <c>Accessors</c> element of accessor <c>Method</c>s, and per-node
/// <c>&lt;Metric Name="CyclomaticComplexity" Value="N"/&gt;</c>). Shape verified against the
/// writer in dotnet/roslyn <c>src/RoslynAnalyzers/Tools/Metrics/MetricsOutputWriter.cs</c> and
/// real generated reports: member <c>Name</c> attributes are Roslyn
/// <c>SymbolDisplayFormat.MinimallyQualifiedFormat</c> strings such as
/// <c>Task&lt;string&gt; Type.LoadAsync(string fileName, int lineCount)</c>,
/// <c>Type.Type(int seed)</c> for constructors, and <c>string Type.Prop.get</c> for accessors.
/// Named-type nesting is limited to 256 levels to bound identity expansion.
/// Same XmlReader streaming + hardening ethos as <see cref="CoberturaParser"/>.
/// </summary>
public static partial class CodeMetricsReader
{
    private const long DefaultMaxChars = 50_000_000;
    private const int MaxTypeDepth = 256;
    private const string GlobalNamespaceDisplay = "<global namespace>";

    public static IReadOnlyList<CodeMetricsMember> Parse(Stream stream, long maxChars = DefaultMaxChars)
    {
        // Same hardening rationale as CoberturaParser.CreateReader: DTD skipped without
        // processing, entities can never resolve, bounded document size.
        using var reader = XmlReader.Create(stream, new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Ignore,
            MaxCharactersFromEntities = 1024,
            XmlResolver = null,
            IgnoreWhitespace = true,
            MaxCharactersInDocument = maxChars
        });
        return ParseCore(reader);
    }

    /// <summary>
    /// <see cref="Parse"/> from a file path. A malformed document rethrows as
    /// <see cref="XmlException"/> with the path prefixed, so the CLI can name the file.
    /// </summary>
    public static IReadOnlyList<CodeMetricsMember> ParseFile(string path, long maxChars = DefaultMaxChars)
    {
        try
        {
            using var stream = File.OpenRead(path);
            return Parse(stream, maxChars);
        }
        catch (XmlException ex)
        {
            throw new XmlException($"{path}: {ex.Message}", ex, ex.LineNumber, ex.LinePosition);
        }
        catch (InvalidDataException ex)
        {
            throw new InvalidDataException($"{path}: {ex.Message}", ex);
        }
    }

    private sealed class PendingMember(string display, string element, string? file)
    {
        public readonly string Display = display;
        public readonly string Element = element;
        public readonly string? File = file;
        public int? Complexity;
        public int? ExecutableLines;
        public int? LegacyExecutableLines;
        public bool HasExecutableLines;
    }

    /// <summary>The document position ParseCore threads through its element handlers.</summary>
    private sealed class ParserState
    {
        public readonly List<CodeMetricsMember> Members = [];
        public string Namespace = "";
        public readonly List<string> TypeChain = [];        // raw named-type displays, including generic parameters
        public TypeContext? CachedType;
        public readonly Stack<PendingMember> MemberStack = new();   // Property → its Accessor methods nest
    }

    private static IReadOnlyList<CodeMetricsMember> ParseCore(XmlReader reader)
    {
        var state = new ParserState();

        while (reader.Read())
        {
            if (reader.NodeType is XmlNodeType.Element) OnElementStart(reader, state);
            else if (reader.NodeType is XmlNodeType.EndElement) OnElementEnd(reader, state);
        }

        return state.Members;
    }

    private static void OnElementStart(XmlReader reader, ParserState state)
    {
        switch (reader.LocalName)
        {
            case "Namespace":
                // Empty elements raise no EndElement, so only a real subtree sets the active namespace.
                if (!reader.IsEmptyElement)
                {
                    // The writer names namespaces with ToDisplayString(), which spells the global
                    // namespace "<global namespace>"; IL names its types with no prefix at all.
                    var ns = reader.GetAttribute("Name") ?? "";
                    state.Namespace = ns is GlobalNamespaceDisplay ? "" : ns;
                    state.CachedType = null;
                }
                break;

            case "NamedType":
                // Empty elements raise no EndElement, so only a real subtree pushes.
                if (!reader.IsEmptyElement)
                {
                    if (state.TypeChain.Count >= MaxTypeDepth)
                        throw new XmlException($"Metrics named-type nesting exceeds {MaxTypeDepth} levels.");
                    state.TypeChain.Add(reader.GetAttribute("Name") ?? "");
                    state.CachedType = null;
                }
                break;

            case "Metric":
                RecordMetric(reader, state);
                break;

            default:
                if (IsMemberElement(reader.LocalName)) OpenMember(reader, state);
                break;
        }
    }

    private static void OnElementEnd(XmlReader reader, ParserState state)
    {
        switch (reader.LocalName)
        {
            case "Namespace":
                state.Namespace = "";
                state.CachedType = null;
                break;

            case "NamedType":
                // Every EndElement pairs with a non-empty start element, which pushed.
                state.TypeChain.RemoveAt(state.TypeChain.Count - 1);
                state.CachedType = null;
                break;

            default:
                if (IsMemberElement(reader.LocalName)) CloseMember(state);
                break;
        }
    }

    private static bool IsMemberElement(string localName) =>
        localName is "Method" or "Field" or "Property" or "Event";

    private static void OpenMember(XmlReader reader, ParserState state)
    {
        // A member outside a NamedType is not ours; an empty member element carries no
        // Metrics — nothing to record.
        if (state.TypeChain.Count > 0 && !reader.IsEmptyElement)
        {
            var display = reader.GetAttribute("Name") ?? "";
            var context = $"Metrics member display '{display[..Math.Min(display.Length, 200)]}'";
            MethodSignatures.ValidateLength(display, context);
            // Check the parameter syntax here, where the member and file are still known.
            try
            {
                MethodSignatures.Metrics(display);
            }
            catch (InvalidDataException ex)
            {
                throw new InvalidDataException($"{context}: {ex.Message}", ex);
            }
            state.MemberStack.Push(new PendingMember(display, reader.LocalName, reader.GetAttribute("File")));
        }
    }

    private static void CloseMember(ParserState state)
    {
        if (state.MemberStack.Count is 0) return;
        var pending = state.MemberStack.Pop();
        // A member without a usable CyclomaticComplexity metric is still a member: it stays in
        // the table as 0, which never scores, so an executable one counts as unmatched.
        state.Members.Add(Materialize(pending,
            state.CachedType ??= DescribeType(state.Namespace, state.TypeChain), pending.Complexity ?? 0));
    }

    private static void RecordMetric(XmlReader reader, ParserState state)
    {
        // Assign to the innermost OPEN member: a Property's own Metrics arrive before its
        // <Accessors>, so accessor metrics can never leak upward.
        if (state.MemberStack.Count is 0) return;
        var pending = state.MemberStack.Peek();
        var name = reader.GetAttribute("Name");
        if (name is "ExecutableLines") pending.HasExecutableLines = true;
        if (!int.TryParse(reader.GetAttribute("Value"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value))
            return;
        switch (name)
        {
            case "CyclomaticComplexity":
                pending.Complexity = value;
                break;
            case "ExecutableLines":
                pending.ExecutableLines = value >= 0 ? value : null;
                break;
            case "LinesOfCode":
                pending.LegacyExecutableLines = value >= 0 ? value : null;
                break;
        }
    }

    private sealed record TypeContext(string Name, string Identity, string ShortName);

    // Share the enclosing identity strings across every member in a type scope. Computing
    // the joins per member amplifies deeply nested input into repeated work and allocations.
    private static TypeContext DescribeType(string ns, List<string> typeChain)
    {
        var typeName = string.Join(".", typeChain.Select(static name => TypeSegment(name)));
        var typeIdentity = string.Join(".", typeChain.Select(static name => TypeSegment(name, retainArity: true)));
        if (ns.Length > 0)
        {
            typeName = $"{ns}.{typeName}";
            typeIdentity = $"{ns}.{typeIdentity}";
        }

        return new TypeContext(typeName, typeIdentity, SimpleName(TypeSegment(typeChain[^1])));
    }

    private static CodeMetricsMember Materialize(PendingMember pending, TypeContext type, int complexity)
    {
        var (memberName, arity, kind) = ParseDisplay(MethodSignatures.VisualBasicDisplay(pending.Display), pending.Element, type.ShortName);

        return new CodeMetricsMember(type.Name, memberName, kind, arity, complexity, pending.Display)
        {
            ExecutableLines = pending.HasExecutableLines ? pending.ExecutableLines : pending.LegacyExecutableLines,
            File = pending.File,
            TypeIdentity = type.Identity
        };
    }

    private static string SimpleName(string dottedType)
    {
        var idx = dottedType.LastIndexOf('.');
        return idx < 0 ? dottedType : dottedType[(idx + 1)..];
    }

    /// <summary>
    /// The IL type a NamedType's members compile onto: generic parameter lists stripped, and a
    /// trailing C# 14 extension block (<c>Ext.extension(string)</c>) dropped — its members are
    /// emitted as static methods of the enclosing static class.
    /// </summary>
    [GeneratedRegex("<([^<>]*)>", RegexOptions.CultureInvariant)]
    private static partial Regex TypeParameterLists();

    private static string TypeSegment(string name, bool retainArity = false)
    {
        var dot = BalancedText.LastIndexOfTopLevel(name, '.');
        if (dot >= 0 && StripGenericsPerSegment(name[(dot + 1)..]).StartsWith("extension(", StringComparison.Ordinal))
            name = name[..dot];
        return retainArity
            ? TypeParameterLists().Replace(name, static match =>
                $"`{BalancedText.CountTopLevelItems(match.Groups[1].Value)}")
            : StripGenericsPerSegment(name);
    }

    /// <summary>
    /// Strip generic parameter lists per dot-segment: <c>Outer&lt;T&gt;.Inner&lt;U&gt;</c> →
    /// <c>Outer.Inner</c>. Depth-tracked so dots inside angle brackets never split segments.
    /// </summary>
    private static string StripGenericsPerSegment(string name)
    {
        Span<char> buffer = name.Length <= 256 ? stackalloc char[name.Length] : new char[name.Length];
        var length = 0;
        var depth = 0;
        foreach (var c in name)
        {
            if (c is '<') { depth++; continue; }
            if (c is '>') { if (depth > 0) depth--; continue; }
            if (depth is 0) buffer[length++] = c;
        }
        return new string(buffer[..length]);
    }

    // ── Display-string identity ──────────────────────────────────────────────
    //
    // The Name attribute is a Roslyn MinimallyQualifiedFormat display string. The TYPE identity
    // deliberately comes from the enclosing Namespace/NamedType elements, never from the display
    // string — parsing a return type that may itself contain dots, spaces, and generics out of
    // the display is exactly the fragile arm this sidesteps. Only the MEMBER name is extracted.

    private static (string MemberName, int? Arity, CodeMetricsMemberKind Kind) ParseDisplay(
        string display, string element, string enclosingSimpleName)
    {
        var (head, arity) = SplitParameterList(display);

        return element switch
        {
            "Field" => (LastDotSegment(head), null, CodeMetricsMemberKind.Field),
            "Event" => (LastDotSegment(head), null, CodeMetricsMemberKind.Event),
            "Property" => (PropertyName(head), arity, CodeMetricsMemberKind.Property),
            _ => ParseMethodDisplay(head, arity, enclosingSimpleName),
        };
    }

    private static string PropertyName(string head)
    {
        var name = LastDotSegment(head);
        // Indexers display as `Type.this[int index]`; coverage spells them Item.
        return name.StartsWith("this[", StringComparison.Ordinal) ? "Item" : name;
    }

    private static (string MemberName, int? Arity, CodeMetricsMemberKind Kind) ParseMethodDisplay(
        string head, int? arity, string enclosingSimpleName)
    {
        var segment = LastDotSegment(head);
        if (TryAccessorName(head, segment, arity, out var accessor, out var accessorArity))
            return (accessor, accessorArity, CodeMetricsMemberKind.Accessor);

        if (TryOperatorName(head, arity, out var op))
            return (op, arity, CodeMetricsMemberKind.Method);

        // Top-level statements: Roslyn names the synthesized entry point `<Main>$` and
        // MinimallyQualifiedFormat displays it as `<top-level-statements-entry-point>` (no type,
        // no parameter list) — both normalized to `Main`, the same identity MethodIdentity gives
        // the coverage side, so the two match. (StripGenericsPerSegment below would otherwise
        // reduce them to `$` and an empty name.)
        if (segment is "<Main>$" or "<top-level-statements-entry-point>")
            return ("Main", arity, CodeMetricsMemberKind.Method);

        segment = StripGenericsPerSegment(segment);

        // Destructor: `Type.~Type()` compiles to Finalize. Only a destructor name starts with
        // `~` — `operator ~` was claimed by TryOperatorName above.
        if (segment.StartsWith('~'))
            return ("Finalize", arity, CodeMetricsMemberKind.Method);

        // Constructor: no return type (the head IS the dotted name — no top-level space) and
        // the member name equals its type's simple name: `Calculator.Calculator(int seed)`.
        if (arity is not null && BalancedText.LastIndexOfTopLevel(head, ' ') < 0 && segment == enclosingSimpleName)
            return (".ctor", arity, CodeMetricsMemberKind.Method);

        return (segment, arity, CodeMetricsMemberKind.Method);
    }

    /// <summary>
    /// Accessor displays are paren-less and end in <c>.get</c> / <c>.set</c> / <c>.init</c> /
    /// <c>.add</c> / <c>.remove</c> — normalized to the coverage spelling (<c>get_Value</c>).
    /// </summary>
    private static bool TryAccessorName(string head, string segment, int? arity,
        out string name, out int? accessorArity)
    {
        name = "";
        accessorArity = null;
        if (arity is not null || !AccessorPrefixes.TryGetValue(segment, out var prefix))
            return false;

        var separatorIndex = head.Length - segment.Length - 1;
        if (separatorIndex < 0 || head[separatorIndex] != '.')
            return false;

        var owner = LastDotSegment(head[..separatorIndex]);
        if (owner.StartsWith("this[", StringComparison.Ordinal))
        {
            if (owner.EndsWith(']'))
                accessorArity = BalancedText.CountTopLevelItems(owner.AsSpan(5, owner.Length - 6)) +
                    (prefix == "set_" ? 1 : 0);
            owner = "Item";
        }
        name = prefix + owner;
        return true;
    }

    /// <summary>Accessor display suffix → coverage-name prefix (mechanical mapping, so a table).</summary>
    private static readonly FrozenDictionary<string, string> AccessorPrefixes =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["get"] = "get_",
            ["set"] = "set_",
            ["init"] = "set_",   // init-only setters compile to set_ accessors
            ["add"] = "add_",
            ["remove"] = "remove_",
        }.ToFrozenDictionary(StringComparer.Ordinal);

    /// <summary>
    /// Conversion / user-defined operators: <c>Type.implicit operator int(...)</c>,
    /// <c>bool Type.operator ==(Type a, Type b)</c> → CLS <c>op_*</c> names.
    /// </summary>
    private static bool TryOperatorName(string head, int? arity, out string name)
    {
        name = "";
        if (FindTopLevel(head, ".implicit operator") >= 0) { name = "op_Implicit"; return true; }
        if (FindTopLevel(head, ".explicit operator checked ") >= 0) { name = "op_CheckedExplicit"; return true; }
        if (FindTopLevel(head, ".explicit operator") >= 0) { name = "op_Explicit"; return true; }

        var opIdx = FindTopLevel(head, ".operator ");
        if (opIdx < 0) return false;
        name = OperatorMethodName(head[(opIdx + ".operator ".Length)..].Trim(), arity);
        return true;
    }

    /// <summary>
    /// Split off the parameter list: head before its <c>(</c>, arity from counting top-level
    /// commas inside it. Depth-tracked (see <see cref="BalancedText"/>) so
    /// <c>Dictionary&lt;string, int&gt;</c>, <c>int[,]</c>, and default-value literals such as
    /// <c>string sep = ", "</c> never change the arity. No parameter list → arity null.
    /// <para>
    /// The list directly follows the member name, so it is the last top-level <c>(</c> after the
    /// last top-level <c>.</c>. An earlier <c>(</c> belongs to a type — a tuple
    /// (<c>(int, int) Type.M()</c>, <c>Type.implicit operator (int, int)(Type t)</c>) or a C# 14
    /// extension block (<c>bool extension(string).IsBig.get</c>) — so
    /// <c>(int, int) Type.Pair.get</c> has no parameter list at all.
    /// </para>
    /// <para>
    /// Operator displays are located by their <c>.operator </c> marker instead: tokens like
    /// <c>operator &lt;</c> or <c>operator &gt;&gt;</c> carry unbalanced angle brackets that
    /// would derail depth tracking, and no operator token contains a parenthesis, so the
    /// parameter list is simply the first <c>(</c> after the marker.
    /// </para>
    /// </summary>
    private static (string Head, int? Arity) SplitParameterList(string display)
    {
        var open = ParameterListOpen(display);
        if (open < 0) return (display, null);

        var close = display.LastIndexOf(')');
        var parameters = close > open ? display[(open + 1)..close] : display[(open + 1)..];
        return (display[..open], BalancedText.CountTopLevelItems(parameters));
    }

    internal static int ParameterListOpen(string display)
    {
        var opIdx = FindTopLevel(display, ".operator ");
        return opIdx >= 0 ? display.IndexOf('(', opIdx) : MemberParameterListOpen(display);
    }

    private static int MemberParameterListOpen(string display)
    {
        var nameStart = BalancedText.LastIndexOfTopLevel(display, '.') + 1;
        var open = BalancedText.LastIndexOfTopLevel(display.AsSpan(nameStart), '(');
        return open < 0 ? -1 : nameStart + open;
    }

    private static int FindTopLevel(string head, string marker)
    {
        // Angle/bracket depth zero only — a marker inside generic arguments is not a member name.
        var depth = 0;
        for (var i = 0; i <= head.Length - marker.Length; i++)
        {
            var c = head[i];
            if (c is '<' or '[') depth++;
            else if (c is '>' or ']') depth--;
            else if (depth is 0 && head.AsSpan(i).StartsWith(marker, StringComparison.Ordinal)) return i;
        }
        return -1;
    }

    private static string LastDotSegment(string head)
    {
        var start = BalancedText.LastIndexOfTopLevel(head, ' ') + 1;   // skip the return type, if any
        var lastDot = BalancedText.LastIndexOfTopLevel(head.AsSpan(start), '.');
        return lastDot < 0 ? head[start..] : head[(start + lastDot + 1)..];
    }

    /// <summary>
    /// C# operator token → CLS <c>op_*</c> method name: a mechanical mapping, so a table, not a
    /// switch. Unary/binary <c>+</c> and <c>-</c> share a token and are disambiguated by arity
    /// first, as are C# 14's parameterless instance <c>++</c>/<c>--</c> (compound assignments:
    /// <c>op_IncrementAssignment</c>). A <c>checked</c> operator compiles to the same name with
    /// <c>Checked</c> inserted (<c>op_CheckedAddition</c>). Unknown tokens keep a raw spelling so
    /// they land in the unmatched list with their display name rather than silently colliding.
    /// </summary>
    private static string OperatorMethodName(string token, int? arity)
    {
        var isChecked = token.StartsWith("checked ", StringComparison.Ordinal);
        var core = isChecked ? token["checked ".Length..] : token;
        var name = (arity, core) switch
        {
            (1, "+") => "op_UnaryPlus",
            (1, "-") => "op_UnaryNegation",
            (0, "++") => "op_IncrementAssignment",
            (0, "--") => "op_DecrementAssignment",
            _ => OperatorNames.GetValueOrDefault(core),
        };
        if (name is null) return $"operator {token}";
        return isChecked ? "op_Checked" + name["op_".Length..] : name;
    }

    private static readonly FrozenDictionary<string, string> OperatorNames =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["+"] = "op_Addition",
            ["-"] = "op_Subtraction",
            ["*"] = "op_Multiply",
            ["/"] = "op_Division",
            ["%"] = "op_Modulus",
            ["!"] = "op_LogicalNot",
            ["~"] = "op_OnesComplement",
            ["++"] = "op_Increment",
            ["--"] = "op_Decrement",
            ["true"] = "op_True",
            ["false"] = "op_False",
            ["&"] = "op_BitwiseAnd",
            ["|"] = "op_BitwiseOr",
            ["^"] = "op_ExclusiveOr",
            ["<<"] = "op_LeftShift",
            [">>"] = "op_RightShift",
            [">>>"] = "op_UnsignedRightShift",
            ["=="] = "op_Equality",
            ["!="] = "op_Inequality",
            ["<"] = "op_LessThan",
            [">"] = "op_GreaterThan",
            ["<="] = "op_LessThanOrEqual",
            [">="] = "op_GreaterThanOrEqual",
            // C# 14 user-defined compound assignment (instance, void-returning).
            ["+="] = "op_AdditionAssignment",
            ["-="] = "op_SubtractionAssignment",
            ["*="] = "op_MultiplicationAssignment",
            ["/="] = "op_DivisionAssignment",
            ["%="] = "op_ModulusAssignment",
            ["&="] = "op_BitwiseAndAssignment",
            ["|="] = "op_BitwiseOrAssignment",
            ["^="] = "op_ExclusiveOrAssignment",
            ["<<="] = "op_LeftShiftAssignment",
            [">>="] = "op_RightShiftAssignment",
            [">>>="] = "op_UnsignedRightShiftAssignment",
        }.ToFrozenDictionary(StringComparer.Ordinal);
}
