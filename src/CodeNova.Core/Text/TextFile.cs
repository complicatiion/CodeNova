namespace CodeNova.Core.Text;

/// <summary>Result of reading a text file.</summary>
public sealed record LoadedText(string Text, EncodingOption Encoding, LineEnding LineEnding, bool MixedLineEndings, long Length, bool LooksBinary, DateTime LastWriteUtc);

/// <summary>Reads and writes text files with explicit encoding, BOM and an atomic replace on save.</summary>
public static class TextFile
{
    /// <summary>Hard limit: .NET strings hold at most ~1 billion characters, and the editor keeps the whole text in memory.</summary>
    public const long MaxBytes = 768L * 1024 * 1024;

    public static byte[] ReadAllBytesShared(string path)
    {
        // Share read/write: log files that another process keeps open can still be viewed.
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16, FileOptions.SequentialScan);
        if (fs.Length > MaxBytes) throw new IOException($"The file is larger than {MaxBytes / 1024 / 1024} MB.");
        var buffer = new byte[fs.Length];
        fs.ReadExactly(buffer);
        return buffer;
    }

    /// <summary>Loads a file; <paramref name="forced"/> re-interprets the bytes with that encoding ("Reopen with encoding").</summary>
    public static LoadedText Load(string path, EncodingOption? forced = null, LineEnding fallbackEol = LineEnding.CrLf)
    {
        var info = new FileInfo(path);
        var bytes = ReadAllBytesShared(path);
        var detected = TextEncodings.Detect(bytes, out var bomLength);
        var encoding = detected;
        if (forced is not null)
        {
            encoding = forced;
            var preamble = forced.Bom ? forced.Preamble : (forced with { Bom = true }).Preamble;
            bomLength = preamble.Length > 0 && bytes.AsSpan().StartsWith(preamble) ? preamble.Length : 0;
            // Keep the BOM flag of what is actually in the file for Unicode encodings.
            if (forced.IsUnicode) encoding = forced with { Bom = bomLength > 0 };
        }

        var text = encoding.GetEncoding().GetString(bytes, bomLength, bytes.Length - bomLength);
        var eol = LineEndings.Detect(text, fallbackEol, out var mixed);
        return new LoadedText(text, encoding, eol, mixed, bytes.LongLength, TextEncodings.LooksBinary(bytes, encoding), info.LastWriteTimeUtc);
    }

    public static byte[] Encode(string text, EncodingOption encoding)
    {
        var preamble = encoding.Preamble;
        var enc = encoding.GetEncoding();
        var result = new byte[preamble.Length + enc.GetByteCount(text)];
        preamble.CopyTo(result, 0);
        enc.GetBytes(text, 0, text.Length, result, preamble.Length);
        return result;
    }

    /// <summary>
    /// Writes to a temporary file next to the target and swaps it in, so a crash or a full disk never leaves a
    /// half-written file. Falls back to writing in place where the swap is not possible (some network shares).
    /// </summary>
    public static DateTime Save(string path, string text, EncodingOption encoding)
    {
        var bytes = Encode(text, encoding);
        var full = Path.GetFullPath(path);
        var dir = Path.GetDirectoryName(full)!;
        Directory.CreateDirectory(dir);

        if (!File.Exists(full))
        {
            File.WriteAllBytes(full, bytes);
            return File.GetLastWriteTimeUtc(full);
        }

        if ((File.GetAttributes(full) & FileAttributes.ReadOnly) != 0)
            throw new UnauthorizedAccessException($"\"{Path.GetFileName(full)}\" is read-only.");

        var temp = Path.Combine(dir, "." + Path.GetFileName(full) + "." + Guid.NewGuid().ToString("N")[..8] + ".cntmp");
        try
        {
            File.WriteAllBytes(temp, bytes);
            File.Replace(temp, full, null, ignoreMetadataErrors: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            TryDelete(temp);
            File.WriteAllBytes(full, bytes);
        }

        return File.GetLastWriteTimeUtc(full);
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }
}
