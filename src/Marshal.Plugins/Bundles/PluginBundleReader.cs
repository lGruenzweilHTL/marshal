using System.Text;
using Marshal.Core.Configuration;
using Marshal.Core.Configuration.Editing;

namespace Marshal.Plugins.Bundles;

/// <summary>
/// Turns the raw files of a plugin into a <see cref="PluginBundle"/>: only a bounded amount of UTF-8 text a person can
/// review, and no literal credentials.
/// </summary>
public static class PluginBundleReader
{
    public const int MaxFiles = 64;
    public const int MaxFileBytes = 256 * 1024;
    public const int MaxTotalBytes = 1024 * 1024;

    private static readonly UTF8Encoding _utf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>Reads a plugin folder without following links.</summary>
    public static PluginBundle ReadDirectory(string directory, bool isBundled, IConfigSecretScanner scanner)
    {
        string folder = Path.GetFileName(Path.TrimEndingDirectorySeparator(directory));
        var root = new DirectoryInfo(directory);
        var files = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        List<PluginProblem> problems = [];
        if (root.LinkTarget is not null)
        {
            problems.Add(Problem(folder, "is a symbolic link; a plugin must be a real folder."));
        }
        else
        {
            try
            {
                Collect(root, "", files, problems);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                problems.Add(Problem(folder, $"cannot be read: {exception.Message}"));
            }
        }

        return Create(folder, isBundled, files, problems, scanner);
    }

    /// <summary>Checks files that are already in memory.</summary>
    public static PluginBundle Create(string folder, bool isBundled, IReadOnlyDictionary<string, byte[]> files, IReadOnlyList<PluginProblem> readProblems, IConfigSecretScanner scanner)
    {
        List<PluginProblem> problems = [.. readProblems];
        var texts = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach ((string path, byte[] bytes) in files.OrderBy(file => file.Key, StringComparer.Ordinal))
        {
            if (Decode(bytes) is not { } text)
            {
                problems.Add(Problem(path, "is not UTF-8 text; a plugin may only contain text files."));
                continue;
            }

            texts[path] = text;
            problems.AddRange(CheckText(path, text, scanner));
        }

        return new PluginBundle(folder, isBundled, readProblems.Count == 0 ? PluginFingerprint.Of(files) : null, texts, problems);
    }

    // Returns false once a limit is reached, so a huge folder is not read to the end.
    private static bool Collect(DirectoryInfo directory, string prefix, Dictionary<string, byte[]> files, List<PluginProblem> problems)
    {
        foreach (FileSystemInfo entry in directory.EnumerateFileSystemInfos().OrderBy(entry => entry.Name, StringComparer.Ordinal))
        {
            string path = prefix + entry.Name;
            if (entry.LinkTarget is not null)
            {
                problems.Add(Problem(path, "is a symbolic link; links are not allowed."));
                continue;
            }

            if (entry is DirectoryInfo child)
            {
                if (!Collect(child, $"{path}/", files, problems))
                    return false;
                continue;
            }

            if (files.Count == MaxFiles)
            {
                problems.Add(Problem(path, $"is one file too many; a plugin may have at most {MaxFiles} files."));
                return false;
            }

            if (ReadBounded(entry.FullName) is not { } bytes)
            {
                problems.Add(Problem(path, $"is larger than {MaxFileBytes / 1024} KB."));
                continue;
            }

            if (files.Values.Sum(content => content.Length) + bytes.Length > MaxTotalBytes)
            {
                problems.Add(Problem(path, $"makes the plugin larger than {MaxTotalBytes / 1024 / 1024} MB in total."));
                return false;
            }

            files[path] = bytes;
        }

        return true;
    }

    // The size is checked while reading, not before: the file may grow in between.
    private static byte[]? ReadBounded(string path)
    {
        using FileStream stream = File.OpenRead(path);
        byte[] buffer = new byte[MaxFileBytes + 1];
        int length = stream.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);
        return length > MaxFileBytes ? null : buffer[..length];
    }

    private static string? Decode(byte[] bytes)
    {
        try
        {
            string text = _utf8.GetString(bytes).TrimStart('﻿');
            return text.Contains('\0', StringComparison.Ordinal) ? null : text;
        }
        catch (DecoderFallbackException)
        {
            return null;
        }
    }

    private static IEnumerable<PluginProblem> CheckText(string path, string text, IConfigSecretScanner scanner)
    {
        int direction = text.AsSpan().IndexOfAny(_directionControls);
        if (direction >= 0)
            yield return Problem(path, "contains a character that changes the text direction, so it reads differently than it runs.", text.AsSpan(0, direction).Count('\n') + 1);

        int hidden = HiddenControl(text);
        if (hidden >= 0)
            yield return Problem(path, "contains a control character or an unusual line break, which can hide code from a reader.", text.AsSpan(0, hidden).Count('\n') + 1);

        bool isYaml = path.EndsWith(".yaml", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".yml", StringComparison.OrdinalIgnoreCase);
        if (isYaml && scanner.Scan(path, text) is { IsSuccess: true } scan && scan.Value.Count > 0)
        {
            foreach (ConfigSecretFinding finding in scan.Value)
                yield return From(path, ConfigErrors.FromFinding(finding, text));
            yield break;
        }

        foreach (ConfigSecretFinding finding in scanner.ScanText(path, text))
            yield return From(path, ConfigErrors.FromTextFinding(finding, 0));
    }

    // JavaScript ends a comment at a lone CR, U+2028 and U+2029, but a browser shows no line break there: what follows
    // would look like part of the comment.
    private static int HiddenControl(string text)
    {
        for (int i = 0; i < text.Length; i++)
        {
            char character = text[i];
            bool allowed = character is '\n' or '\t' || (character == '\r' && i + 1 < text.Length && text[i + 1] == '\n');
            if (!allowed && (char.IsControl(character) || character is '\u2028' or '\u2029'))
                return i;
        }

        return -1;
    }

    // Bidirectional overrides and isolates can show a reviewer other code than the interpreter sees.
    private static readonly System.Buffers.SearchValues<char> _directionControls =
        System.Buffers.SearchValues.Create("‪‫‬‭‮⁦⁧⁨⁩");

    private static PluginProblem From(string file, ConfigValidationError error) => new(file, error.Path, error.Line, error.Column, error.Message);

    private static PluginProblem Problem(string file, string message, int? line = null) => new(file, null, line, null, message);
}
