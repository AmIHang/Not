using System.Globalization;
using System.Text.RegularExpressions;
using YamlDotNet.RepresentationModel;
using ScalarStyle = YamlDotNet.Core.ScalarStyle;
using MappingStyle = YamlDotNet.Core.Events.MappingStyle;
using SequenceStyle = YamlDotNet.Core.Events.SequenceStyle;

namespace Not.Designer;

/// <summary>
/// A YAML text changed in place: a change replaces, adds or removes only the text of the value or item it is about, in
/// the style it is written in (block lines, or flow { } and [ ] on one line), so everything else stays as it was,
/// comments included. A change finds its mapping by a path from the root (<see cref="At"/>), as the text is read
/// again after each step.
/// </summary>
public sealed partial class YamlText
{
    /// <summary>Finds a mapping from the root, e.g. a class of the model file by its cid.</summary>
    public delegate YamlMappingNode At(YamlMappingNode root);

    /// <summary>The text with the changes, in the line breaks it came with.</summary>
    public string Result => _crlf ? Text.Replace("\n", "\r\n", StringComparison.Ordinal) : Text;
    public YamlMappingNode Root { get; private set; } = null!;

    // The parser counts a line break as one character in its positions: the text is kept with \n only.
    private string Text { get; set; }
    private readonly bool _crlf;
    private const string _newLine = "\n";

    public YamlText(string text)
    {
        _crlf = text.Contains("\r\n", StringComparison.Ordinal);
        Text = text.ReplaceLineEndings("\n");
        Read();
    }

    private void Read()
    {
        var stream = new YamlStream();
        stream.Load(new StringReader(Text));
        Root = stream.Documents.FirstOrDefault()?.RootNode as YamlMappingNode ?? throw new InvalidOperationException("The YAML file holds no mapping.");
    }

    private void Splice(int start, int end, string with)
    {
        var before = Text;
        Text = Text[..start] + with + Text[end..];
        try
        {
            Read();
        }
        catch (YamlDotNet.Core.YamlException e)
        {
            // A change that would break the file is a bug of the change: the text stays as it was.
            var broken = Text;
            Text = before;
            Read();
            throw new InvalidOperationException($"The change would make the YAML invalid ({e.Message}):\n{broken}");
        }
    }

    // ── Values ────────────────────────────────────────────────────────────────

    // A letter, _ or ( first, then also digits, spaces and what expressions use (. / - = < > ( ) ! ? & | + * % '), not a
    // space last: no ':', '#', ',', '"' or brackets that would end a value or open one. "Active == false" stays plain.
    [GeneratedRegex(@"^[A-Za-z_(]([A-Za-z0-9_./\- =<>()!?&|+*%']*[A-Za-z0-9_./\-=<>()!?&|+*%'])?$")]
    private static partial Regex Plain();

    private static readonly HashSet<string> Reserved = new(StringComparer.OrdinalIgnoreCase) { "true", "false", "null", "yes", "no", "on", "off", "y", "n" };

    /// <summary>A value as YAML: plain where it reads as the same text (not as a number or a boolean), else in double quotes.</summary>
    public static string Scalar(object value) => value switch
    {
        bool b => b ? "true" : "false",
        int or long or decimal or double => Convert.ToString(value, CultureInfo.InvariantCulture)!,
        string s when Plain().IsMatch(s) && !Reserved.Contains(s) && !double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out _) => s,
        // Double quotes escape only what they must (", \ and control characters): "a > b" stays readable.
        _ => System.Text.Json.JsonSerializer.Serialize(value.ToString(), Quoted),
    };

    private static readonly System.Text.Json.JsonSerializerOptions Quoted = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>
    /// A text as the value of a key of a block mapping: several lines as they are, below the key (|-); one line as
    /// <see cref="Scalar"/>. Without the space around the text and at the ends of its lines.
    /// </summary>
    public static string Prose(string text)
    {
        var lines = text.Trim().ReplaceLineEndings("\n").Split('\n').Select(l => l.TrimEnd()).ToList();
        return lines.Count == 1 || lines.Any(l => l.Any(c => char.IsControl(c) && c != '\t')) ? Scalar(string.Join('\n', lines)) : $"{Literal}\n{string.Join('\n', lines)}";
    }

    private const string Literal = "|-";

    /// <summary>
    /// A key as YAML: plain where it is a name (on, yes, no stay plain: a key is read as text); else quoted, e.g. "" for
    /// the fallback of a text.
    /// </summary>
    public static string Key(string key) => Plain().IsMatch(key) ? key : System.Text.Json.JsonSerializer.Serialize(key, Quoted);

    /// <summary>A flow sequence of values, e.g. [Security, Contacts].</summary>
    public static string Flow(IEnumerable<string> items) => $"[{string.Join(", ", items.Select(Scalar))}]";

    /// <summary>A flow mapping of the values that are not null, e.g. { id: 1, name: Name }.</summary>
    public static string Flow(params (string Key, object? Value)[] pairs)
        => $"{{ {string.Join(", ", pairs.Where(p => p.Value != null).Select(p => $"{p.Key}: {Scalar(p.Value!)}"))} }}";

    // ── Reading ───────────────────────────────────────────────────────────────

    public static bool IsFlow(YamlNode node) => node is YamlScalarNode
        or YamlMappingNode { Style: MappingStyle.Flow } or YamlSequenceNode { Style: SequenceStyle.Flow };

    /// <summary>The value of a key, or null.</summary>
    public static YamlNode? Get(YamlMappingNode map, string key)
        => map.Children.FirstOrDefault(p => p.Key is YamlScalarNode { Value: var k } && k == key).Value;

    /// <summary>The text of a scalar value, or null.</summary>
    public static string? Value(YamlMappingNode map, string key) => (Get(map, key) as YamlScalarNode)?.Value;

    /// <summary>The items of a key's sequence (none if the key is missing).</summary>
    public static IReadOnlyList<YamlNode> Items(YamlMappingNode map, string key) => Get(map, key) is YamlSequenceNode seq ? [.. seq.Children] : [];

    private static YamlScalarNode? KeyOf(YamlMappingNode map, string key)
        => map.Children.Select(p => p.Key).OfType<YamlScalarNode>().FirstOrDefault(k => k.Value == key);

    /// <summary>
    /// Where a node's text ends. The parser's end of a flow collection is not always after its closing bracket (an
    /// empty [] ends before it), so the bracket is looked up, past nested ones and quoted text.
    /// </summary>
    private int EndOf(YamlNode node)
    {
        // A text in lines of its own (|, >) ends for the parser where the next key starts: its last line is the end.
        if (node is YamlScalarNode { Style: ScalarStyle.Literal or ScalarStyle.Folded })
            return (int)node.Start.Index + Text[(int)node.Start.Index..(int)node.End.Index].TrimEnd().Length;
        if (node is YamlScalarNode || !IsFlow(node))
            return (int)node.End.Index;
        var depth = 0;
        char? quote = null;
        for (var i = (int)node.Start.Index; i < Text.Length; i++)
        {
            var c = Text[i];
            if (quote != null)
            {
                if (c == '\\' && quote == '"') i++;
                else if (c == quote) quote = null;
            }
            else if (c is '"' or '\'') quote = c;
            else if (c is '[' or '{') depth++;
            else if (c is ']' or '}' && --depth == 0) return i + 1;
        }
        throw new InvalidOperationException("A flow node is not closed.");
    }

    /// <summary>The text a node was written as (one line for flow nodes).</summary>
    private string Of(YamlNode node) => Text[(int)node.Start.Index..EndOf(node)];

    /// <summary>Where the node's own text ends: a block node's ends with its last item or value.</summary>
    private int ContentEnd(YamlNode node) => IsFlow(node) ? EndOf(node) : node switch
    {
        YamlMappingNode map => ContentEnd(map.Children.Last().Value),
        YamlSequenceNode seq => ContentEnd(seq.Children.Last()),
        _ => EndOf(node),
    };

    private int LineStart(int index) => index == 0 ? 0 : Text.LastIndexOf('\n', index - 1) + 1;

    /// <summary>The start of the next line (after the line break), or the end of the text.</summary>
    private int NextLine(int index)
    {
        var end = Text.IndexOf('\n', index);
        return end < 0 ? Text.Length : end + 1;
    }

    private int Column(int index) => index - LineStart(index);

    private static string Spaces(int count) => new(' ', count);

    private int ColonAfter(YamlNode key) => Text.IndexOf(':', EndOf(key));

    /// <summary>Inserts whole lines at a line start; at the end of a text without a final line break, one goes first.</summary>
    private void InsertLines(int at, string lines)
        => Splice(at, at, (at == Text.Length && Text.Length > 0 && !Text.EndsWith('\n') ? _newLine : "") + lines);

    // ── Mappings ──────────────────────────────────────────────────────────────

    /// <summary>
    /// Sets a key to a value (YAML of a scalar or a flow node), or removes it (null). A new key goes before the first
    /// of <paramref name="before"/> that is there, else after the others.
    /// </summary>
    public void Set(At at, string key, string? value, params string[] before)
    {
        var map = at(Root);
        if (IsFlow(map))
        {
            var pairs = map.Children.Select(p => (Key: ((YamlScalarNode)p.Key).Value!, Value: Of(p.Value))).ToList();
            var index = pairs.FindIndex(p => p.Key == key);
            if (value == null && index >= 0)
                pairs.RemoveAt(index);
            else if (value != null && index >= 0)
                pairs[index] = (key, value);
            else if (value != null)
                pairs.Insert(before.Select(b => pairs.FindIndex(p => p.Key == b)).FirstOrDefault(i => i >= 0, pairs.Count), (key, value));
            if (value?.Contains('\n') == true)
                throw new InvalidOperationException($"'{key}' is in a mapping written as {{ }}: its value must be one line.");
            Splice((int)map.Start.Index, EndOf(map), pairs.Count == 0 ? "{}" : $"{{ {string.Join(", ", pairs.Select(p => $"{Key(p.Key)}: {p.Value}"))} }}");
            return;
        }
        var keyNode = KeyOf(map, key);
        if (keyNode != null)
        {
            var old = Get(map, key)!;
            if (value != null)
            {
                // A block value goes with the rest of its last line: a comment there was about it.
                var after = After(value, Column((int)keyNode.Start.Index));
                // Above lines of a text, a comment after the old value has no place.
                if (IsFlow(old) && !value.StartsWith(Literal + "\n", StringComparison.Ordinal))
                    Splice(ColonAfter(keyNode) + 1, EndOf(old), after.TrimEnd('\n'));
                else
                    Splice(ColonAfter(keyNode) + 1, NextLine(ContentEnd(old)), after);
            }
            else if (keyNode == map.Children[0].Key && Text[LineStart((int)keyNode.Start.Index)..(int)keyNode.Start.Index].Trim() != "")
                throw new InvalidOperationException($"'{key}' cannot be removed: its item starts with it.");
            else
                Splice(LineStart((int)keyNode.Start.Index), NextLine(ContentEnd(old)), "");
            return;
        }
        if (value == null)
            return;
        var column = Column((int)map.Children[0].Key.Start.Index);
        var line = $"{Spaces(column)}{Key(key)}:{After(value, column)}";
        var next = before.Select(b => KeyOf(map, b)).FirstOrDefault(k => k != null);
        if (next != null && next != map.Children[0].Key)
            InsertLines(LineStart((int)next.Start.Index), line);
        else
            InsertLines(NextLine(ContentEnd(map)), line);
    }

    /// <summary>
    /// The value of a key as YAML that <see cref="Set"/> takes for another key: a flow value on one line, or block lines
    /// (indented from 0) with their comments.
    /// </summary>
    public string Block(At at, string key)
    {
        var map = at(Root);
        var value = Get(map, key)!;
        if (IsFlow(value))
            return Of(value) is { Length: > 0 } text ? text : "{}";
        var start = NextLine(ColonAfter(KeyOf(map, key)!));
        var column = Column((int)value.Start.Index);
        var lines = Text[start..NextLine(ContentEnd(value))].TrimEnd('\n').Split('\n');
        return string.Concat(lines.Select(l => (l.Length > column && l[..column].Trim() == "" ? l[column..] : l.TrimStart()) + _newLine));
    }

    /// <summary>Replaces scalars (keys or values) of <see cref="Root"/> by others, all at once.</summary>
    public void ReplaceScalars(IEnumerable<(YamlScalarNode Node, string Yaml)> changes)
    {
        var result = new System.Text.StringBuilder();
        var at = 0;
        foreach (var (node, yaml) in changes.OrderBy(c => c.Node.Start.Index))
        {
            result.Append(Text, at, (int)node.Start.Index - at).Append(yaml);
            at = EndOf(node);
        }
        if (at > 0)
            Splice(0, Text.Length, result.Append(Text, at, Text.Length - at).ToString());
    }

    /// <summary>Sets a new key of a mapping before its first one; comments above that one stay above both.</summary>
    public void Prepend(At at, string key, string value)
    {
        var map = at(Root);
        if (IsFlow(map))
        {
            Set(at, key, value, [.. map.Children.Keys.OfType<YamlScalarNode>().Select(k => k.Value!)]);
            return;
        }
        var first = (int)map.Children[0].Key.Start.Index;
        InsertLines(LineStart(first), $"{Spaces(Column(first))}{Key(key)}:{After(value, Column(first))}");
    }

    /// <summary>
    /// A value after its key's colon: " value" for one line; block lines (indented from 0) below the key, two further in
    /// than it (at <paramref name="column"/>). Ends with a line break.
    /// </summary>
    private static string After(string value, int column)
        => !value.Contains('\n') ? $" {value}{_newLine}"
            : value.StartsWith(Literal + "\n", StringComparison.Ordinal) ? $" {Literal}{After(value[Literal.Length..].TrimStart('\n') + "\n", column)}"
            : _newLine + string.Concat(value.ReplaceLineEndings("\n").TrimEnd('\n').Split('\n').Select(l => (l == "" ? "" : Spaces(column + 2) + l) + _newLine));

    // ── Comments ──────────────────────────────────────────────────────────────

    /// <summary>Removes the comment lines (# ... alone on their line) that match.</summary>
    public void RemoveComments(Regex comment)
    {
        var lines = Text.Split('\n');
        var kept = lines.Where(l => !(l.TrimStart().StartsWith('#') && comment.IsMatch(l.Trim()))).ToArray();
        if (kept.Length != lines.Length)
        {
            Text = string.Join('\n', kept);
            Read();
        }
    }

    /// <summary>Puts a comment line above a key of a block mapping and one below its value, in the key's indentation.</summary>
    public void Wrap(At at, string key, string above, string below)
    {
        var map = at(Root);
        if (IsFlow(map))
            throw new InvalidOperationException($"'{key}' is in a mapping written as {{ }}: comments cannot go around it.");
        var keyNode = KeyOf(map, key) ?? throw new InvalidOperationException($"There is no '{key}' to put comments around.");
        var indent = Spaces(Column((int)keyNode.Start.Index));
        InsertLines(NextLine(ContentEnd(Get(map, key)!)), $"{indent}# {below}{_newLine}");
        keyNode = KeyOf(at(Root), key)!;
        InsertLines(LineStart((int)keyNode.Start.Index), $"{indent}# {above}{_newLine}");
    }

    /// <summary>
    /// Puts a comment line above an item of a block sequence (above its own comments) and one below it, in the item's
    /// indentation. Wrapping several items of one list goes from the last to the first: else an item's comment above
    /// would take the one below the item before it for its own.
    /// </summary>
    public void WrapItem(At at, string key, int index, string above, string below)
    {
        if (Get(at(Root), key) is not YamlSequenceNode seq || IsFlow(seq))
            throw new InvalidOperationException($"'{key}' is no list in block style: comments cannot go around its items.");
        var item = seq.Children[index];
        var dash = Text.LastIndexOf('-', (int)item.Start.Index);
        var indent = Spaces(dash - LineStart(dash));
        InsertLines(NextLine(ContentEnd(item)), $"{indent}# {below}{_newLine}");
        item = ((YamlSequenceNode)Get(at(Root), key)!).Children[index];
        InsertLines(ItemStart(item), $"{indent}# {above}{_newLine}");
    }

    // ── Sequences ─────────────────────────────────────────────────────────────

    /// <summary>A block item's first line: its dash, or the comment lines just above it in its indentation.</summary>
    private int ItemStart(YamlNode item)
    {
        var dash = Text.LastIndexOf('-', (int)item.Start.Index);
        var start = LineStart(dash);
        var indent = dash - start;
        while (start > 0)
        {
            var above = LineStart(start - 1);
            var line = Text[above..start].TrimEnd('\r', '\n');
            if (line.Length <= indent || line[..indent].Trim() != "" || !line[indent..].StartsWith('#'))
                break;
            start = above;
        }
        return start;
    }

    /// <summary>A block item's lines, from <see cref="ItemStart"/> to the end of its last line.</summary>
    private (int Start, int End) ItemLines(YamlNode item) => (ItemStart(item), NextLine(ContentEnd(item)));

    /// <summary>An item as block lines: "- " and its first line, its other lines indented below it.</summary>
    private string Lines(string item, int column)
        => string.Concat(item.ReplaceLineEndings("\n").Split('\n').Select((l, i) => (i == 0 ? Spaces(column) + "- " : l == "" ? "" : Spaces(column + 2)) + l + _newLine));

    /// <summary>
    /// Inserts an item at <paramref name="index"/> of a key's sequence (at its end for its count). The item is YAML of a
    /// scalar or a flow node, or block lines (the first after the dash, the others indented from 0). With
    /// <paramref name="block"/> an empty [] of a block mapping becomes a block sequence; a missing key is added, before
    /// the first of <paramref name="before"/>.
    /// </summary>
    public void Insert(At at, string key, int index, string item, bool block = false, params string[] before)
    {
        if (Get(at(Root), key) == null)
            Set(at, key, "[]", before);
        var map = at(Root);
        var keyNode = KeyOf(map, key)!;
        var seq = (YamlSequenceNode)Get(map, key)!;
        var items = seq.Children;
        if (IsFlow(seq))
        {
            block = item.Contains('\n') || (block && items.Count == 0 && !IsFlow(map));
            if (!block)
            {
                var texts = items.Select(Of).ToList();
                texts.Insert(Math.Min(index, texts.Count), item);
                Splice((int)seq.Start.Index, EndOf(seq), $"[{string.Join(", ", texts)}]");
                return;
            }
            if (items.Count > 0 || IsFlow(map))
                throw new InvalidOperationException($"'{key}' is written as [ ]: a block item cannot go into it.");
            // [] of a block mapping: a block sequence below the key.
            Splice(ColonAfter(keyNode) + 1, EndOf(seq), _newLine + Lines(item, Column((int)keyNode.Start.Index) + 2).TrimEnd('\r', '\n'));
            return;
        }
        var firstDash = Text.LastIndexOf('-', (int)items[0].Start.Index);
        var column = firstDash - LineStart(firstDash);
        InsertLines(index < items.Count ? ItemStart(items[index]) : NextLine(ContentEnd(items[^1])), Lines(item, column));
    }

    /// <summary>Removes an item of a key's sequence: a block item with its lines and the comments just above it.</summary>
    public void RemoveAt(At at, string key, int index)
    {
        var map = at(Root);
        var seq = (YamlSequenceNode)Get(map, key)!;
        if (IsFlow(seq))
        {
            var texts = seq.Children.Select(Of).ToList();
            texts.RemoveAt(index);
            Splice((int)seq.Start.Index, EndOf(seq), $"[{string.Join(", ", texts)}]");
            return;
        }
        var (start, end) = ItemLines(seq.Children[index]);
        if (seq.Children.Count == 1)
            // The last one: [] stays, so the key keeps its kind.
            Splice(ColonAfter(KeyOf(map, key)!) + 1, end, " []" + _newLine);
        else
            Splice(start, end, "");
    }

    /// <summary>Moves an item of a key's sequence to another place, with its comments.</summary>
    public void Move(At at, string key, int from, int to)
    {
        if (from == to)
            return;
        var seq = (YamlSequenceNode)Get(at(Root), key)!;
        if (IsFlow(seq))
        {
            var texts = seq.Children.Select(Of).ToList();
            var item = texts[from];
            texts.RemoveAt(from);
            texts.Insert(to, item);
            Splice((int)seq.Start.Index, EndOf(seq), $"[{string.Join(", ", texts)}]");
            return;
        }
        var (start, end) = ItemLines(seq.Children[from]);
        var lines = Text[start..end];
        if (!lines.EndsWith('\n'))
            lines += _newLine;
        Splice(start, end, "");
        var items = Items(at(Root), key);
        InsertLines(to < items.Count ? ItemStart(items[to]) : NextLine(ContentEnd(items[^1])), lines);
    }

    /// <summary>Replaces an item of a key's sequence written as a scalar or flow node (e.g. a property as { ... }).</summary>
    public void Replace(At at, string key, int index, string item)
    {
        var node = Items(at(Root), key)[index];
        if (!IsFlow(node))
            throw new InvalidOperationException($"Item {index} of '{key}' is written in block style; set its keys instead.");
        Splice((int)node.Start.Index, EndOf(node), item);
    }
}
