namespace ProxyWhy.Core;

public sealed record IniEntry(string Key, string Value, int Line);

public sealed class IniSection
{
    public required string Name { get; init; }
    public string? Subsection { get; init; }
    public List<IniEntry> Entries { get; } = [];

    public string? Get(string key)
    {
        string? value = null;
        foreach (var entry in Entries)
        {
            if (entry.Key.Equals(key, StringComparison.OrdinalIgnoreCase))
                value = entry.Value;
        }

        return value;
    }

    public int? LineOf(string key)
    {
        int? line = null;
        foreach (var entry in Entries)
        {
            if (entry.Key.Equals(key, StringComparison.OrdinalIgnoreCase))
                line = entry.Line;
        }

        return line;
    }
}

public sealed class IniDocument
{
    public List<IniSection> Sections { get; } = [];

    public IEnumerable<IniSection> Find(string name) =>
        Sections.Where(section => section.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
}

public static class IniParser
{
    public static IniDocument Parse(string? text)
    {
        var document = new IniDocument();
        IniSection? section = null;
        var lines = (text ?? "").Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            var line = StripComment(lines[i]).Trim();
            if (line.Length == 0)
                continue;

            if (line.StartsWith('[') && line.EndsWith(']'))
            {
                section = ParseHeader(line);
                document.Sections.Add(section);
                continue;
            }

            var eq = line.IndexOf('=');
            if (eq <= 0)
                continue;

            section ??= new IniSection { Name = "" };
            if (!document.Sections.Contains(section))
                document.Sections.Add(section);

            var key = line[..eq].Trim();
            var value = Unquote(line[(eq + 1)..].Trim());
            section.Entries.Add(new IniEntry(key, value, i + 1));
        }

        return document;
    }

    private static IniSection ParseHeader(string line)
    {
        var body = line[1..^1].Trim();
        var quote = body.IndexOf('"');
        if (quote < 0)
            return new IniSection { Name = body };

        var name = body[..quote].Trim();
        var sub = body[(quote + 1)..];
        if (sub.EndsWith('"'))
            sub = sub[..^1];
        return new IniSection { Name = name, Subsection = sub.Replace("\\\"", "\"", StringComparison.Ordinal) };
    }

    private static string StripComment(string line)
    {
        var trimmed = line.TrimStart();
        if (trimmed.StartsWith('#') || trimmed.StartsWith(';'))
            return "";
        return line;
    }

    public static string Unquote(string value)
    {
        if (value.Length >= 2 && value.StartsWith('"') && value.EndsWith('"'))
            return value[1..^1];
        return value;
    }
}

public sealed record NpmSetting(string Key, string Value, string FilePath, int Line);

public static class NpmrcParser
{
    public static IReadOnlyList<NpmSetting> Parse(string? text, string filePath)
    {
        var list = new List<NpmSetting>();
        var lines = (text ?? "").Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i].Trim();
            if (line.Length == 0 || line.StartsWith('#') || line.StartsWith(';'))
                continue;
            var eq = line.IndexOf('=');
            if (eq <= 0)
                continue;
            var key = line[..eq].Trim();
            var value = IniParser.Unquote(line[(eq + 1)..].Trim());
            list.Add(new NpmSetting(key, value, filePath, i + 1));
        }

        return list;
    }

    public static NpmSetting? Last(IEnumerable<NpmSetting> settings, string key) =>
        settings.LastOrDefault(setting => setting.Key.Equals(key, StringComparison.OrdinalIgnoreCase));
}

public sealed record GitProxyEntry(string Key, string Value, string? FilePath, string? Scope, int? Line);

public static class GitConfigParser
{
    public static IReadOnlyList<GitProxyEntry> ParseFile(string? text, string filePath, string scope)
    {
        var document = IniParser.Parse(text);
        var list = new List<GitProxyEntry>();
        foreach (var section in document.Sections)
        {
            if (!section.Name.Equals("http", StringComparison.OrdinalIgnoreCase) &&
                !section.Name.Equals("https", StringComparison.OrdinalIgnoreCase))
                continue;

            foreach (var entry in section.Entries)
            {
                if (!entry.Key.Equals("proxy", StringComparison.OrdinalIgnoreCase))
                    continue;

                var key = section.Subsection == null
                    ? $"{section.Name.ToLowerInvariant()}.proxy"
                    : $"{section.Name.ToLowerInvariant()}.{section.Subsection}.proxy";
                list.Add(new GitProxyEntry(key, entry.Value, filePath, scope, entry.Line));
            }
        }

        return list;
    }

    /// <summary>
    /// Parses `git config --show-origin --show-scope --get-regexp` output.
    /// Fields are tab-separated. The last field is "key value".
    /// </summary>
    public static IReadOnlyList<GitProxyEntry> ParseGitOutput(string? output)
    {
        var list = new List<GitProxyEntry>();
        if (string.IsNullOrWhiteSpace(output))
            return list;

        foreach (var raw in output.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
        {
            var line = raw.TrimEnd();
            if (line.Length == 0)
                continue;

            var fields = line.Split('\t');
            string? scope = null;
            string origin;
            string keyAndValue;
            if (fields.Length >= 3)
            {
                scope = fields[0].Trim();
                origin = fields[1].Trim();
                keyAndValue = fields[2];
            }
            else if (fields.Length == 2)
            {
                origin = fields[0].Trim();
                keyAndValue = fields[1];
            }
            else
            {
                continue;
            }

            var space = keyAndValue.IndexOf(' ');
            var key = space < 0 ? keyAndValue.Trim() : keyAndValue[..space].Trim();
            var value = space < 0 ? "" : keyAndValue[(space + 1)..].Trim();
            if (!IsProxyKey(key))
                continue;

            list.Add(new GitProxyEntry(key, value, OriginToPath(origin), scope, null));
        }

        return list;
    }

    public static bool IsProxyKey(string key)
    {
        if (key.Equals("http.proxy", StringComparison.OrdinalIgnoreCase) ||
            key.Equals("https.proxy", StringComparison.OrdinalIgnoreCase))
            return true;

        return key.StartsWith("http.", StringComparison.OrdinalIgnoreCase) &&
               key.EndsWith(".proxy", StringComparison.OrdinalIgnoreCase) &&
               key.Length > "http..proxy".Length;
    }

    public static int? FindLine(string? text, string key)
    {
        foreach (var entry in ParseFile(text, "", ""))
        {
            if (entry.Key.Equals(key, StringComparison.OrdinalIgnoreCase))
                return entry.Line;
        }

        return null;
    }

    private static string? OriginToPath(string origin)
    {
        const string prefix = "file:";
        if (!origin.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            return origin;

        var path = origin[prefix.Length..].Trim();
        if (path.Length >= 2 && path.StartsWith('"') && path.EndsWith('"'))
            path = path[1..^1];
        return path.Replace('/', Path.DirectorySeparatorChar);
    }
}

public sealed record PipSetting(string Key, string Value, string FilePath, int Line, string Section);

public static class PipIniParser
{
    public static IReadOnlyList<PipSetting> Parse(string? text, string filePath)
    {
        var document = IniParser.Parse(text);
        var list = new List<PipSetting>();
        foreach (var section in document.Sections)
        {
            foreach (var entry in section.Entries)
            {
                if (!entry.Key.Equals("proxy", StringComparison.OrdinalIgnoreCase))
                    continue;
                list.Add(new PipSetting(entry.Key, entry.Value, filePath, entry.Line, section.Name));
            }
        }

        return list;
    }
}

public sealed record CurlRcSettings(string? Proxy, int? ProxyLine, string? NoProxy, int? NoProxyLine, string FilePath);

public static class CurlRcParser
{
    public static CurlRcSettings Parse(string? text, string filePath)
    {
        string? proxy = null;
        int? proxyLine = null;
        string? noProxy = null;
        int? noProxyLine = null;
        var lines = (text ?? "").Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i].Trim();
            if (line.Length == 0 || line.StartsWith('#'))
                continue;

            if (TryValue(line, "proxy", out var proxyValue) || TryFlag(line, "--proxy", out proxyValue))
            {
                proxy = proxyValue;
                proxyLine = i + 1;
                continue;
            }

            if (TryValue(line, "noproxy", out var bypass) || TryFlag(line, "--noproxy", out bypass))
            {
                noProxy = bypass;
                noProxyLine = i + 1;
            }
        }

        return new CurlRcSettings(proxy, proxyLine, noProxy, noProxyLine, filePath);
    }

    private static bool TryValue(string line, string key, out string value)
    {
        value = "";
        if (!line.StartsWith(key, StringComparison.OrdinalIgnoreCase))
            return false;
        var rest = line[key.Length..].TrimStart();
        if (!rest.StartsWith('=') && rest.Length == line[key.Length..].Length && !line[key.Length..].StartsWith(' '))
            return false;
        if (rest.StartsWith('='))
            rest = rest[1..].Trim();
        value = IniParser.Unquote(rest);
        return true;
    }

    private static bool TryFlag(string line, string flag, out string value)
    {
        value = "";
        if (!line.StartsWith(flag, StringComparison.OrdinalIgnoreCase))
            return false;
        var rest = line[flag.Length..].TrimStart();
        if (rest.StartsWith('='))
            rest = rest[1..].Trim();
        if (rest.Length == 0)
            return false;
        value = IniParser.Unquote(rest);
        return true;
    }
}

public sealed class FirefoxPrefs
{
    public Dictionary<string, string> Values { get; } = new(StringComparer.OrdinalIgnoreCase);

    public string? Get(string key) => Values.TryGetValue(key, out var value) ? value : null;

    public int? GetInt(string key) =>
        int.TryParse(Get(key), out var value) ? value : null;

    public bool GetBool(string key) =>
        string.Equals(Get(key), "true", StringComparison.OrdinalIgnoreCase);
}

public static class FirefoxPrefsParser
{
    public static FirefoxPrefs Parse(string? text)
    {
        var prefs = new FirefoxPrefs();
        if (string.IsNullOrEmpty(text))
            return prefs;

        var index = 0;
        while (index < text.Length)
        {
            var start = text.IndexOf("user_pref(", index, StringComparison.Ordinal);
            if (start < 0)
                break;
            var open = text.IndexOf('(', start);
            var close = text.IndexOf(");", open, StringComparison.Ordinal);
            if (open < 0 || close < 0)
                break;

            var body = text[(open + 1)..close];
            var comma = body.IndexOf(',');
            if (comma > 0)
            {
                var key = UnquotePref(body[..comma].Trim());
                var value = UnquotePref(body[(comma + 1)..].Trim());
                if (key.Length > 0)
                    prefs.Values[key] = value;
            }

            index = close + 2;
        }

        return prefs;
    }

    public static FirefoxPrefs Overlay(FirefoxPrefs basePrefs, FirefoxPrefs overlay)
    {
        var merged = new FirefoxPrefs();
        foreach (var pair in basePrefs.Values)
            merged.Values[pair.Key] = pair.Value;
        foreach (var pair in overlay.Values)
            merged.Values[pair.Key] = pair.Value;
        return merged;
    }

    private static string UnquotePref(string value)
    {
        if (value.Length >= 2 && value.StartsWith('"') && value.EndsWith('"'))
            return value[1..^1].Replace("\\\"", "\"", StringComparison.Ordinal);
        return value;
    }
}

public static class FirefoxProfileLocator
{
    public static string? FindDefaultProfileDirectory(string? profilesIniText, string profilesIniPath)
    {
        if (string.IsNullOrWhiteSpace(profilesIniText))
            return null;

        var document = IniParser.Parse(profilesIniText);
        string? relative = null;
        var isRelative = true;

        var install = document.Sections.FirstOrDefault(section =>
            section.Name.StartsWith("Install", StringComparison.OrdinalIgnoreCase) &&
            !string.IsNullOrWhiteSpace(section.Get("Default")));
        if (install != null)
        {
            relative = install.Get("Default");
        }
        else
        {
            var profile = document.Sections.FirstOrDefault(section =>
                section.Name.StartsWith("Profile", StringComparison.OrdinalIgnoreCase) &&
                section.Get("Default") == "1");
            profile ??= document.Sections.FirstOrDefault(section =>
                section.Name.StartsWith("Profile", StringComparison.OrdinalIgnoreCase));
            if (profile == null)
                return null;
            relative = profile.Get("Path");
            isRelative = profile.Get("IsRelative") != "0";
        }

        if (string.IsNullOrWhiteSpace(relative))
            return null;

        if (!isRelative)
            return relative;

        var directory = Path.GetDirectoryName(profilesIniPath);
        if (string.IsNullOrEmpty(directory))
            return null;
        return Path.Combine(directory, relative.Replace('/', Path.DirectorySeparatorChar));
    }
}
