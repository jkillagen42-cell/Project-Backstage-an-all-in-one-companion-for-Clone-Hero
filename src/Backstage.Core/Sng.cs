using System.Buffers.Binary;
using System.Text;

namespace Backstage.Core;

public sealed record SngValidation(bool IsValid, string? Error);

/// <summary>One file stored in a .sng archive. Offset is an absolute offset from the start of the .sng file.</summary>
public sealed record SngEntry(string Name, ulong Length, ulong Offset);

/// <summary>A parsed .sng layout with the per-file mask needed to read entry bytes. Never writes to the .sng.</summary>
public sealed class SngArchive
{
    public byte[] Mask { get; init; } = new byte[16];
    public long DataStart { get; init; }
    public SngFile File { get; init; } = new();

    public SngEntry? Find(string name) =>
        File.Entries.FirstOrDefault(e => string.Equals(e.Name, name, StringComparison.Ordinal));
}

public sealed class SngFile
{
    public string FileName { get; init; } = "";
    public string FullPath { get; init; } = "";
    public long SizeBytes { get; init; }
    public uint Version { get; init; }
    public Dictionary<string, string> Metadata { get; init; } = new(StringComparer.Ordinal);
    public IReadOnlyList<SngEntry> Entries { get; init; } = Array.Empty<SngEntry>();

    public string? Name => Get("name");
    public string? Artist => Get("artist");
    public string? Album => Get("album");
    public string? Genre => Get("genre");
    public string? Year => Get("year");
    public string? Charter => Get("charter");

    public string? Get(string key) => Metadata.TryGetValue(key, out var v) && !string.IsNullOrWhiteSpace(v) ? v.Trim() : null;

    public long? SongLengthMs => long.TryParse(Get("song_length"), out var ms) ? ms : null;
}

public class SngFormatException : Exception
{
    public SngFormatException(string message) : base(message) { }
}

/// <summary>
/// Validates the .sng container and reads its metadata without unpacking the masked song data.
/// Version 1 has a 26-byte header, then length-prefixed metadata, file-index, and file-data sections.
/// </summary>
public static class SngReader
{
    public const string Magic = "SNGPKG";
    public const uint SupportedVersion = 1;
    public const int MaxMetadataEntries = 5000;
    public const int MaxEntryLength = 256 * 1024;
    public const int MaxIndexedFiles = 100_000;
    public const int MaxSectionLength = 64 * 1024 * 1024;
    public const int MaxNameLength = 240;

    private static readonly byte[] MagicBytes = Encoding.ASCII.GetBytes(Magic);

    public static SngValidation ValidateFile(string path)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            return Validate(fs);
        }
        catch (SngFormatException ex)
        {
            return new SngValidation(false, ex.Message);
        }
        catch (Exception ex)
        {
            return new SngValidation(false, "Could not read file: " + ex.Message);
        }
    }

    public static SngValidation Validate(Stream stream)
    {
        try
        {
            Read(stream, Path.GetFileName("x"));
            return new SngValidation(true, null);
        }
        catch (SngFormatException ex)
        {
            return new SngValidation(false, ex.Message);
        }
        catch (EndOfStreamException)
        {
            return new SngValidation(false, "File is truncated.");
        }
        catch (Exception ex)
        {
            return new SngValidation(false, "Could not validate file: " + ex.Message);
        }
    }

    public static SngFile ReadFile(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        var archive = ReadArchive(fs, Path.GetFileName(path));
        var file = archive.File;
        return new SngFile
        {
            FileName = file.FileName,
            FullPath = Path.GetFullPath(path),
            SizeBytes = fs.Length,
            Version = file.Version,
            Metadata = file.Metadata,
            Entries = file.Entries,
        };
    }

    /// <summary>Reads metadata and the file index, keeping the mask so callers can extract selected entries read-only.</summary>
    public static SngArchive ReadArchiveFile(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        var archive = ReadArchive(fs, Path.GetFileName(path));
        return new SngArchive
        {
            Mask = archive.Mask,
            DataStart = archive.DataStart,
            File = new SngFile
            {
                FileName = archive.File.FileName,
                FullPath = Path.GetFullPath(path),
                SizeBytes = fs.Length,
                Version = archive.File.Version,
                Metadata = archive.File.Metadata,
                Entries = archive.File.Entries,
            },
        };
    }

    public static SngFile Read(Stream stream, string fileName) => ReadArchive(stream, fileName).File;

    private static SngArchive ReadArchive(Stream stream, string fileName)
    {
        if (!stream.CanRead || !stream.CanSeek) throw new SngFormatException("The .sng stream must be readable and seekable.");
        if (stream.Length < 34) throw new SngFormatException("File is too small to be a .sng file.");
        long fileLength = stream.Length;

        Span<byte> header = stackalloc byte[34];
        ReadExact(stream, header);

        if (!header[..6].SequenceEqual(MagicBytes)) throw new SngFormatException("Not a .sng file (missing SNGPKG header).");
        uint version = BinaryPrimitives.ReadUInt32LittleEndian(header[6..10]);
        if (version != SupportedVersion) throw new SngFormatException($"Unsupported .sng version {version}.");
        // header[10..26] is the XOR mask; metadata is stored unmasked.
        ulong metaLength = BinaryPrimitives.ReadUInt64LittleEndian(header[26..34]);
        if (metaLength < 8 || metaLength > MaxSectionLength) throw new SngFormatException("Metadata length is invalid.");
        if (metaLength > (ulong)(fileLength - 34)) throw new SngFormatException("Metadata length is larger than the file.");

        var metaBytes = new byte[checked((int)metaLength)];
        ReadExact(stream, metaBytes);

        int offset = 0;
        ulong count = ReadUInt64(metaBytes, ref offset);
        if (count > MaxMetadataEntries) throw new SngFormatException("Metadata entry count is invalid.");

        var meta = new Dictionary<string, string>(StringComparer.Ordinal);
        for (ulong i = 0; i < count; i++)
        {
            int keyLen = ReadInt32(metaBytes, ref offset);
            if (keyLen < 0 || keyLen > MaxEntryLength || offset + keyLen > metaBytes.Length) throw new SngFormatException("Metadata key length is invalid.");
            var key = Encoding.UTF8.GetString(metaBytes, offset, keyLen);
            offset += keyLen;
            int valLen = ReadInt32(metaBytes, ref offset);
            if (valLen < 0 || valLen > MaxEntryLength || offset + valLen > metaBytes.Length) throw new SngFormatException("Metadata value length is invalid.");
            var val = Encoding.UTF8.GetString(metaBytes, offset, valLen);
            offset += valLen;
            meta[key.Trim()] = val.Trim();
        }

        if (offset != metaBytes.Length) throw new SngFormatException("Metadata extends past or does not fill its block.");
        if (!meta.TryGetValue("name", out var name) || string.IsNullOrWhiteSpace(name))
            throw new SngFormatException("The .sng file has no song name.");

        Span<byte> sectionLengthBytes = stackalloc byte[8];
        ReadExact(stream, sectionLengthBytes);
        ulong fileIndexLength = BinaryPrimitives.ReadUInt64LittleEndian(sectionLengthBytes);
        if (fileIndexLength < 8 || fileIndexLength > MaxSectionLength)
            throw new SngFormatException("File index length is invalid.");
        if (fileIndexLength > (ulong)(fileLength - stream.Position))
            throw new SngFormatException("File index length is larger than the file.");

        var indexBytes = new byte[checked((int)fileIndexLength)];
        ReadExact(stream, indexBytes);
        int indexOffset = 0;
        ulong fileCount = ReadUInt64(indexBytes, ref indexOffset);
        if (fileCount > MaxIndexedFiles) throw new SngFormatException("File index entry count is invalid.");

        var fileEntries = new SngEntry[checked((int)fileCount)];
        var seenNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < fileEntries.Length; i++)
        {
            if (indexOffset >= indexBytes.Length) throw new SngFormatException("File index is truncated.");
            int nameLength = indexBytes[indexOffset++];
            if (nameLength == 0 || indexOffset + nameLength + 16 > indexBytes.Length)
                throw new SngFormatException("File index filename or entry length is invalid.");
            var entryName = Encoding.UTF8.GetString(indexBytes, indexOffset, nameLength);
            indexOffset += nameLength;
            if (!seenNames.Add(entryName))
                throw new SngFormatException("The .sng file index lists the same name more than once.");
            fileEntries[i] = new SngEntry(entryName, ReadUInt64(indexBytes, ref indexOffset), ReadUInt64(indexBytes, ref indexOffset));
        }
        if (indexOffset != indexBytes.Length) throw new SngFormatException("File index does not match its declared length.");

        ReadExact(stream, sectionLengthBytes);
        ulong fileDataLength = BinaryPrimitives.ReadUInt64LittleEndian(sectionLengthBytes);
        // Real .sng v1 files (checked against files.enchor.us, 2026-12-21) store each index
        // entry's offset as an absolute offset from the start of the file. The first entry starts
        // at the first byte of the file data section, which is the current stream position.
        long dataStart = stream.Position;
        long availableData = fileLength - dataStart;
        if (availableData < 0 || fileDataLength != (ulong)availableData)
            throw new SngFormatException("File data length does not match the file size.");
        var dataStartOffset = (ulong)dataStart;
        foreach (var entry in fileEntries)
        {
            if (entry.Offset < dataStartOffset)
                throw new SngFormatException("A file index entry points outside the file data section.");
            var relative = entry.Offset - dataStartOffset;
            if (relative > fileDataLength || entry.Length > fileDataLength - relative)
                throw new SngFormatException("A file index entry points outside the file data section.");
        }

        var mask = header[10..26].ToArray();
        return new SngArchive
        {
            Mask = mask,
            DataStart = dataStart,
            File = new SngFile
            {
                FileName = fileName,
                Version = version,
                Metadata = meta,
                Entries = fileEntries,
            },
        };
    }

    /// <summary>
    /// Copies one indexed entry out of a .sng file, unmasking it with the documented key:
    /// key[i] = mask[i % 16] XOR (i AND 0xFF); byte[i] = masked[i] XOR key[i].
    /// The source .sng file is opened read-only and never modified.
    /// </summary>
    public static void CopyEntry(SngArchive archive, string sngPath, SngEntry entry, Stream destination,
        CancellationToken cancellationToken = default, long maxBytes = 1024L * 1024 * 1024)
    {
        ArgumentNullException.ThrowIfNull(archive);
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(destination);
        var verified = archive.File.Entries.FirstOrDefault(e =>
            string.Equals(e.Name, entry.Name, StringComparison.Ordinal) && e.Offset == entry.Offset && e.Length == entry.Length)
            ?? throw new SngFormatException("The requested file is not in this .sng index.");
        if (verified.Length > (ulong)Math.Max(0, maxBytes))
            throw new SngFormatException("The .sng entry is larger than the allowed limit.");
        if (archive.Mask.Length != 16) throw new SngFormatException("The .sng mask is invalid.");

        using var fs = new FileStream(sngPath, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (verified.Offset > (ulong)fs.Length || verified.Length > (ulong)fs.Length - verified.Offset)
            throw new SngFormatException("The .sng entry points outside the file.");
        fs.Seek((long)verified.Offset, SeekOrigin.Begin);

        var buffer = new byte[64 * 1024];
        long remaining = (long)verified.Length;
        long position = 0;
        while (remaining > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int want = (int)Math.Min(buffer.Length, remaining);
            int read = fs.Read(buffer, 0, want);
            if (read <= 0) throw new SngFormatException("The .sng file data is truncated.");
            for (int i = 0; i < read; i++)
            {
                long index = position + i;
                byte key = (byte)(archive.Mask[(int)(index % 16)] ^ (byte)(index & 0xFF));
                buffer[i] ^= key;
            }
            destination.Write(buffer, 0, read);
            position += read;
            remaining -= read;
        }
        destination.Flush();
    }

    /// <summary>Reads one small indexed entry (chart or metadata) into memory.</summary>
    public static byte[] ReadEntryBytes(SngArchive archive, string sngPath, string entryName, int maxBytes = 16 * 1024 * 1024,
        CancellationToken cancellationToken = default)
    {
        var entry = archive.Find(entryName) ?? throw new SngFormatException("The .sng file has no entry named '" + entryName + "'.");
        if (entry.Length > (ulong)Math.Max(0, maxBytes)) throw new SngFormatException("The .sng entry is larger than the allowed limit.");
        using var ms = new MemoryStream(checked((int)entry.Length));
        CopyEntry(archive, sngPath, entry, ms, cancellationToken, maxBytes);
        return ms.ToArray();
    }

    /// <summary>Copies one indexed entry to a new file without touching the source .sng.</summary>
    public static void ExtractEntryToFile(SngArchive archive, string sngPath, SngEntry entry, string destinationPath,
        CancellationToken cancellationToken = default, long maxBytes = 1024L * 1024 * 1024)
    {
        using var output = new FileStream(destinationPath, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        CopyEntry(archive, sngPath, entry, output, cancellationToken, maxBytes);
        output.Flush(flushToDisk: true);
    }

    private static void ReadExact(Stream s, Span<byte> buffer)
    {
        int readTotal = 0;
        while (readTotal < buffer.Length)
        {
            int n = s.Read(buffer[readTotal..]);
            if (n <= 0) throw new EndOfStreamException();
            readTotal += n;
        }
    }

    private static void ReadExact(Stream s, byte[] buffer)
    {
        int readTotal = 0;
        while (readTotal < buffer.Length)
        {
            int n = s.Read(buffer, readTotal, buffer.Length - readTotal);
            if (n <= 0) throw new EndOfStreamException();
            readTotal += n;
        }
    }

    private static ulong ReadUInt64(byte[] data, ref int offset)
    {
        if (offset + 8 > data.Length) throw new SngFormatException("Section is truncated.");
        ulong value = BinaryPrimitives.ReadUInt64LittleEndian(data.AsSpan(offset, 8));
        offset += 8;
        return value;
    }

    private static int ReadInt32(byte[] data, ref int offset)
    {
        if (offset + 4 > data.Length) throw new SngFormatException("Metadata is truncated.");
        int v = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(offset, 4));
        offset += 4;
        return v;
    }
}

/// <summary>Builds small synthetic .sng files for tests and validation checks (metadata only).</summary>
public static class SngBuilder
{
    public static byte[] Build(IDictionary<string, string> metadata, uint version = 1, byte[]? mask = null)
    {
        using var ms = new MemoryStream();
        ms.Write(Encoding.ASCII.GetBytes(SngReader.Magic));
        Span<byte> tmp = stackalloc byte[8];
        BinaryPrimitives.WriteUInt32LittleEndian(tmp, version);
        ms.Write(tmp[..4]);
        ms.Write(mask ?? new byte[16]);

        using var meta = new MemoryStream();
        var countBytes = new byte[8];
        BinaryPrimitives.WriteUInt64LittleEndian(countBytes, (ulong)metadata.Count);
        meta.Write(countBytes);
        foreach (var kv in metadata)
        {
            var k = Encoding.UTF8.GetBytes(kv.Key);
            var v = Encoding.UTF8.GetBytes(kv.Value);
            var len = new byte[4];
            BinaryPrimitives.WriteInt32LittleEndian(len, k.Length);
            meta.Write(len); meta.Write(k);
            BinaryPrimitives.WriteInt32LittleEndian(len, v.Length);
            meta.Write(len); meta.Write(v);
        }
        var metaBytes = meta.ToArray();
        BinaryPrimitives.WriteUInt64LittleEndian(tmp, (ulong)metaBytes.Length);
        ms.Write(tmp);
        ms.Write(metaBytes);
        // A valid empty file-index section (length includes the uint64 file count), followed by
        // an empty file-data section. This is synthetic metadata-only test data, not a playable song.
        BinaryPrimitives.WriteUInt64LittleEndian(tmp, 8);
        ms.Write(tmp);
        BinaryPrimitives.WriteUInt64LittleEndian(tmp, 0);
        ms.Write(tmp);
        BinaryPrimitives.WriteUInt64LittleEndian(tmp, 0);
        ms.Write(tmp);
        return ms.ToArray();
    }

    public static void WriteFile(string path, IDictionary<string, string> metadata)
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        File.WriteAllBytes(path, Build(metadata));
    }

    /// <summary>Builds a synthetic .sng file with real masked file entries for tests (not for real songs).</summary>
    public static byte[] BuildWithFiles(IDictionary<string, string> metadata, IReadOnlyList<(string Name, byte[] Data)> files,
        uint version = 1, byte[]? mask = null)
    {
        var realMask = mask ?? new byte[16];
        if (realMask.Length != 16) throw new ArgumentException("Mask must be 16 bytes.", nameof(mask));

        using var meta = new MemoryStream();
        var tmp = new byte[8];
        BinaryPrimitives.WriteUInt64LittleEndian(tmp, (ulong)metadata.Count);
        meta.Write(tmp);
        foreach (var kv in metadata)
        {
            var k = Encoding.UTF8.GetBytes(kv.Key);
            var v = Encoding.UTF8.GetBytes(kv.Value);
            var len = new byte[4];
            BinaryPrimitives.WriteInt32LittleEndian(len, k.Length);
            meta.Write(len); meta.Write(k);
            BinaryPrimitives.WriteInt32LittleEndian(len, v.Length);
            meta.Write(len); meta.Write(v);
        }
        var metaBytes = meta.ToArray();

        long dataStart = 34 + metaBytes.Length + 24 + files.Sum(f => 1 + Encoding.UTF8.GetByteCount(f.Name) + 16);
        using var index = new MemoryStream();
        BinaryPrimitives.WriteUInt64LittleEndian(tmp, (ulong)files.Count);
        index.Write(tmp);
        long offset = dataStart;
        foreach (var file in files)
        {
            var nameBytes = Encoding.UTF8.GetBytes(file.Name);
            if (nameBytes.Length == 0 || nameBytes.Length > 255) throw new ArgumentException("Invalid entry name length.");
            index.WriteByte((byte)nameBytes.Length);
            index.Write(nameBytes);
            BinaryPrimitives.WriteUInt64LittleEndian(tmp, (ulong)file.Data.Length);
            index.Write(tmp);
            BinaryPrimitives.WriteUInt64LittleEndian(tmp, (ulong)offset);
            index.Write(tmp);
            offset += file.Data.Length;
        }
        var indexBytes = index.ToArray();

        using var data = new MemoryStream();
        foreach (var file in files)
        {
            var copy = (byte[])file.Data.Clone();
            for (int i = 0; i < copy.Length; i++)
            {
                byte key = (byte)(realMask[i % 16] ^ (byte)(i & 0xFF));
                copy[i] ^= key;
            }
            data.Write(copy);
        }
        var dataBytes = data.ToArray();

        using var ms = new MemoryStream();
        ms.Write(Encoding.ASCII.GetBytes(SngReader.Magic));
        BinaryPrimitives.WriteUInt32LittleEndian(tmp, version);
        ms.Write(tmp[..4]);
        ms.Write(realMask);
        BinaryPrimitives.WriteUInt64LittleEndian(tmp, (ulong)metaBytes.Length);
        ms.Write(tmp);
        ms.Write(metaBytes);
        BinaryPrimitives.WriteUInt64LittleEndian(tmp, (ulong)indexBytes.Length);
        ms.Write(tmp);
        ms.Write(indexBytes);
        BinaryPrimitives.WriteUInt64LittleEndian(tmp, (ulong)dataBytes.Length);
        ms.Write(tmp);
        ms.Write(dataBytes);
        return ms.ToArray();
    }
}
