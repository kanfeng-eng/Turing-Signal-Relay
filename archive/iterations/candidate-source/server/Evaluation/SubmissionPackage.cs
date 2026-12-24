using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace TuringSignalRelay.Evaluation;

public sealed record SubmissionManifest(string Schema, string Name, string Version, string Entry, string Description);
public sealed record ParsedSubmissionPackage(SubmissionManifest Manifest, byte[] Source);

public static class SubmissionPackage
{
    public const int MaximumArchiveBytes = 544 * 1024;
    private const int MaximumManifestBytes = 8 * 1024;
    public const int MaximumSourceBytes = 512 * 1024;

    public static async Task<ParsedSubmissionPackage> ReadAsync(Stream input, CancellationToken cancellation)
    {
        byte[] bytes = await ReadBoundedAsync(input, MaximumArchiveBytes, cancellation);
        try
        {
            using var archive = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read);
            if (archive.Entries.Count != 2 || archive.Entries.Count(x => x.FullName == "manifest.json") != 1 || archive.Entries.Count(x => x.FullName == "ai.cpp") != 1)
                throw new ArgumentException("参赛包根目录必须且只能包含 manifest.json 和 ai.cpp，请使用下载的模板。");
            foreach (var entry in archive.Entries)
                if (((entry.ExternalAttributes >> 16) & 0xf000) == 0xa000)
                    throw new ArgumentException("参赛包不能包含符号链接。");
            byte[] manifestBytes = await ReadEntryAsync(archive.GetEntry("manifest.json")!, MaximumManifestBytes, cancellation);
            byte[] source = await ReadEntryAsync(archive.GetEntry("ai.cpp")!, MaximumSourceBytes, cancellation);
            ValidateSource(source);
            using var document = JsonDocument.Parse(manifestBytes);
            if (document.RootElement.ValueKind != JsonValueKind.Object) throw new ArgumentException("manifest.json 必须是 JSON 对象。");
            var fields = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var field in document.RootElement.EnumerateObject())
            {
                if (field.Name is not ("schema" or "name" or "version" or "entry" or "description")) throw new ArgumentException("manifest.json 包含不支持的字段：" + field.Name);
                if (field.Value.ValueKind != JsonValueKind.String || !fields.TryAdd(field.Name, field.Value.GetString()!))
                    throw new ArgumentException("manifest.json 字段必须是字符串且不能重复：" + field.Name);
            }
            string Field(string key) => fields.TryGetValue(key, out var value) ? value.Trim() : throw new ArgumentException("manifest.json 缺少字段：" + key);
            string schema = Field("schema"), name = Field("name"), version = Field("version"), entryName = Field("entry"), description = Field("description");
            if (schema != "tsr-submission-v1" || entryName != "ai.cpp") throw new ArgumentException("schema 必须为 tsr-submission-v1，entry 必须为 ai.cpp。");
            if (name.Length is < 1 or > 64 || name.Any(char.IsControl)) throw new ArgumentException("name 需要 1—64 个字符，不能包含控制字符。");
            if (!Regex.IsMatch(version, "^[A-Za-z0-9][A-Za-z0-9._+-]{0,31}$", RegexOptions.CultureInvariant)) throw new ArgumentException("version 需要 1—32 个字母、数字或 . _ + - 字符，并以字母或数字开头。");
            if (description.Length > 200) throw new ArgumentException("description 最多 200 字。");
            return new ParsedSubmissionPackage(new SubmissionManifest(schema, name, version, entryName, description), source);
        }
        catch (JsonException) { throw new ArgumentException("manifest.json 不是有效的 UTF-8 JSON，请检查引号和逗号。"); }
        catch (InvalidDataException) { throw new ArgumentException("ZIP 文件损坏或使用了不支持的压缩方式。"); }
    }

    private static void ValidateSource(byte[] source)
    {
        if (source.Length == 0 || source.Contains((byte)0)) throw new ArgumentException("ai.cpp 必须是非空 UTF-8 源码。");
        try { new UTF8Encoding(false, true).GetString(source); }
        catch (DecoderFallbackException) { throw new ArgumentException("ai.cpp 必须使用 UTF-8 编码。"); }
    }

    private static async Task<byte[]> ReadEntryAsync(ZipArchiveEntry entry, int limit, CancellationToken cancellation)
    {
        if (entry.Length > limit) throw new ArgumentException(entry.Name + " 解压后超过大小限制。");
        await using var stream = entry.Open();
        return await ReadBoundedAsync(stream, limit, cancellation);
    }

    private static async Task<byte[]> ReadBoundedAsync(Stream input, int limit, CancellationToken cancellation)
    {
        using var output = new MemoryStream();
        byte[] buffer = new byte[8192];
        int count;
        while ((count = await input.ReadAsync(buffer, cancellation)) != 0)
        {
            if (output.Length + count > limit) throw new ArgumentException("参赛包或其中的文件超过大小限制。");
            output.Write(buffer, 0, count);
        }
        return output.ToArray();
    }
}
