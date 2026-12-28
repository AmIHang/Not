using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Not.Schema;

namespace Not.Designer;

/// <summary>The web client of an application: its <see cref="Icon"/> (a PNG file, from the project's folder; null: none).</summary>
public sealed record WebAppSummary(string? Icon);

/// <summary>The icon of the application in the project <see cref="Path"/>, as PNG files of 192 and 512 pixels.</summary>
public sealed record IconChange(string Path, byte[] Small, byte[] Large);

/// <summary>
/// The application's icon, in the files of its web client (ClientApp): the links in index.html, the manifest and the
/// images in public. Everything else in them stays as written.
/// </summary>
public static partial class WebApp
{
    private const string Manifest = "manifest", BrowserIcon = "(?:shortcut )?icon", AppleIcon = "apple-touch-icon";

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>The icons the template and <see cref="SetIcon"/> write; others are the user's own.</summary>
    [GeneratedRegex(@"^icon-(192|512)(-[0-9a-f]{8})?\.png$")]
    private static partial Regex WrittenIcon();

    /// <summary>What the project's web client has; null: the project has none next to its file (e.g. a module).</summary>
    public static WebAppSummary? Of(string projectFile)
    {
        if (Client(projectFile) is not { } client)
            return null;
        var html = File.ReadAllText(Index(client));
        return new(Linked(client, html, AppleIcon) is { } icon ? Relative(projectFile, icon) : null);
    }

    /// <summary>The file of the application's icon; null: none.</summary>
    public static string? IconFile(string projectFile)
        => Client(projectFile) is { } client ? Linked(client, File.ReadAllText(Index(client)), AppleIcon) : null;

    /// <summary>
    /// Gives the application another icon: in the browser's tab, on the sign-in page and on the home screen. The files get
    /// new names, as installed apps do not notice a new image under an old one. Gives what was done.
    /// </summary>
    public static IReadOnlyList<string> SetIcon(string projectFile, byte[] small, byte[] large)
    {
        RequirePng(small, 192);
        RequirePng(large, 512);
        var client = RequireClient(projectFile);
        var html = File.ReadAllText(Index(client));
        var manifest = Linked(client, html, Manifest);
        JsonNode? content;
        try
        {
            content = manifest == null ? null : JsonNode.Parse(File.ReadAllText(manifest)) as JsonObject
                ?? throw new ArgumentException($"'{manifest}' holds no manifest.");
        }
        catch (JsonException e)
        {
            throw new ArgumentException($"'{manifest}' does not read: {e.Message}");
        }

        var folder = Path.Combine(client, "public");
        var version = Convert.ToHexStringLower(SHA256.HashData([.. small, .. large]))[..8];
        var (smallFile, largeFile) = (Path.Combine(folder, $"icon-192-{version}.png"), Path.Combine(folder, $"icon-512-{version}.png"));
        html = Link(Link(html, BrowserIcon, IconTag("icon", smallFile)), AppleIcon, IconTag(AppleIcon, smallFile));

        // The images first and the old ones last, so whatever is named is there.
        Directory.CreateDirectory(folder);
        File.WriteAllBytes(smallFile, small);
        File.WriteAllBytes(largeFile, large);
        var log = new List<string> { $"+ {Relative(projectFile, smallFile)}", $"+ {Relative(projectFile, largeFile)}" };
        if (content != null)
        {
            content["icons"] = Icons(smallFile, largeFile);
            File.WriteAllText(manifest!, content.ToJsonString(Json) + "\n");
            log.Add($"~ {Relative(projectFile, manifest!)}");
        }
        File.WriteAllText(Index(client), html);
        log.Add($"~ {Relative(projectFile, Index(client))}");
        foreach (var old in Directory.GetFiles(folder, "icon-*.png")
                     .Where(f => WrittenIcon().IsMatch(Path.GetFileName(f)) && !Path.GetFileName(f).EndsWith($"-{version}.png", StringComparison.Ordinal)))
        {
            File.Delete(old);
            log.Add($"- {Relative(projectFile, old)}");
        }
        return log;
    }

    // ── The files ─────────────────────────────────────────────────────────────

    private static string? Client(string projectFile)
        => Directory.EnumerateDirectories(Path.GetDirectoryName(Path.GetFullPath(projectFile))!)
            .Select(d => Path.Combine(d, "ClientApp")).FirstOrDefault(c => File.Exists(Index(c)));

    private static string RequireClient(string projectFile)
        => Client(projectFile) ?? throw new ArgumentException("The project has no web client (a folder with ClientApp/index.html next to the project file).");

    private static string Index(string client) => Path.Combine(client, "index.html");

    private static string Relative(string projectFile, string file)
        => Path.GetRelativePath(Path.GetDirectoryName(Path.GetFullPath(projectFile))!, file).Replace('\\', '/');

    private static void RequirePng(byte[] image, int size)
    {
        // The signature, then the header chunk with the width and the height.
        if (image is not [0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A, ..] || image.Length < 24
            || BinaryPrimitives.ReadInt32BigEndian(image.AsSpan(16)) != size || BinaryPrimitives.ReadInt32BigEndian(image.AsSpan(20)) != size)
            throw new ArgumentException($"The icon is no PNG image of {size} × {size} pixels.");
    }

    // The large one twice: also for Android to crop to the shape of the device.
    private static JsonArray Icons(string small, string large) => new(Entry(small, 192, "any"), Entry(large, 512, "any"), Entry(large, 512, "maskable"));

    private static JsonObject Entry(string file, int size, string purpose)
        => new() { ["src"] = "/" + Path.GetFileName(file), ["sizes"] = $"{size}x{size}", ["type"] = "image/png", ["purpose"] = purpose };

    // ── index.html ────────────────────────────────────────────────────────────

    private static string Tag(string rel) => $"""<link\b[^>]*\srel\s*=\s*["']?{rel}["']?(?=[\s/>])[^>]*>""";

    private static string IconTag(string rel, string file)
        => $"""<link rel="{rel}"{(rel == "icon" ? " type=\"image/png\"" : "")} href="/{Path.GetFileName(file)}" />""";

    /// <summary>The file in public the page links with <paramref name="rel"/>; null: no link, or to something else.</summary>
    private static string? Linked(string client, string html, string rel)
    {
        var link = Regex.Match(html, Tag(rel), RegexOptions.IgnoreCase).Value;
        if (Regex.Match(link, """\shref\s*=\s*["']([^"'?#:]+)["']""", RegexOptions.IgnoreCase) is not { Success: true } href)
            return null;
        var folder = Path.GetFullPath(Path.Combine(client, "public")) + Path.DirectorySeparatorChar;
        var file = Path.GetFullPath(Path.Combine(folder, href.Groups[1].Value.TrimStart('/', '\\')));
        return file.StartsWith(folder, StringComparison.OrdinalIgnoreCase) && File.Exists(file) ? file : null;
    }

    /// <summary>The page with the link <paramref name="tag"/>: in place of the one there is, else at the end of the head.</summary>
    private static string Link(string html, string rel, string tag)
    {
        var link = new Regex(Tag(rel), RegexOptions.IgnoreCase);
        if (link.IsMatch(html))
            return link.Replace(html, _ => tag, 1);
        var end = Regex.Match(html, @"[ \t]*</head>", RegexOptions.IgnoreCase);
        if (!end.Success)
            throw new ArgumentException("The client's index.html has no </head> to add a link before.");
        return html.Insert(end.Index, $"    {tag}{(html.Contains("\r\n") ? "\r\n" : "\n")}");
    }
}
