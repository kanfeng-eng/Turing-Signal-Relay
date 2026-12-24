using System.IO.Compression;
using System.Text;
using TuringSignalRelay.Evaluation;

internal static class PackageChecks
{
    public static async Task RunAsync()
    {
        const string manifest = "{\"schema\":\"tsr-submission-v1\",\"name\":\"接力先锋\",\"version\":\"1.2.0\",\"entry\":\"ai.cpp\",\"description\":\"测试版本\"}";
        byte[] source = Encoding.UTF8.GetBytes("// 中文注释\nint main(){return 0;}");
        var good = Zip(("manifest.json", Encoding.UTF8.GetBytes(manifest)), ("ai.cpp", source));
        var parsed = await SubmissionPackage.ReadAsync(new MemoryStream(good), CancellationToken.None);
        if (parsed.Manifest.Name != "接力先锋" || parsed.Manifest.Version != "1.2.0" || !parsed.Source.SequenceEqual(source))
            throw new Exception("Package metadata/source round trip failed.");
        int rejected = 0;
        async Task Reject(byte[] zip)
        {
            try { await SubmissionPackage.ReadAsync(new MemoryStream(zip), CancellationToken.None); }
            catch (ArgumentException) { rejected++; return; }
            throw new Exception("Unsafe or invalid submission package was accepted.");
        }
        byte[] With(string text, byte[]? code = null) => Zip(("manifest.json", Encoding.UTF8.GetBytes(text)), ("ai.cpp", code ?? source));
        await Reject(Zip(("manifest.json", Encoding.UTF8.GetBytes(manifest)), ("../ai.cpp", source)));
        await Reject(Zip(("manifest.json", Encoding.UTF8.GetBytes(manifest)), ("ai.cpp", source), ("ai.cpp", source)));
        await Reject(Zip(("manifest.json", Encoding.UTF8.GetBytes(manifest)), ("ai.cpp", source), ("run.exe", source)));
        var atLimit = Encoding.UTF8.GetBytes("//" + new string('a', SubmissionPackage.MaximumSourceBytes - 2));
        var largest = await SubmissionPackage.ReadAsync(new MemoryStream(With(manifest, atLimit)), CancellationToken.None);
        if (!largest.Source.SequenceEqual(atLimit)) throw new Exception("512 KiB source failed round trip.");
        await Reject(With(manifest, [.. atLimit, (byte)'a']));
        await Reject(With(manifest, []));
        await Reject(With(manifest, [255, 254, 253]));
        await Reject(With(manifest, [65, 0, 66]));
        await Reject(With(manifest.Replace("1.2.0", "v 1")));
        await Reject(With(manifest.Replace("tsr-submission-v1", "tsr-submission-v9")));
        await Reject(With(manifest.Replace("\"entry\":\"ai.cpp\"", "\"entry\":\"/tmp/run\"")));
        await Reject(With(manifest.Replace("\"version\":\"1.2.0\",", "")));
        await Reject(With(manifest.Replace("\"version\":\"1.2.0\",", "\"version\":\"1.2.0\",\"version\":\"2.0\",")));
        await Reject(With(manifest.Replace("\"description\":", "\"teamId\":\"victim\",\"description\":")));
        await Reject(With("{"));
        await Reject(With(new string(' ', 8193)));
        await Reject(Encoding.UTF8.GetBytes("not a zip"));
        await Reject(new byte[SubmissionPackage.MaximumArchiveBytes + 1]);
        using var symlink = new MemoryStream();
        using (var archive = new ZipArchive(symlink, ZipArchiveMode.Create, true))
        {
            var entry = archive.CreateEntry("manifest.json");
            using (var stream = entry.Open()) stream.Write(Encoding.UTF8.GetBytes(manifest));
            entry = archive.CreateEntry("ai.cpp"); entry.ExternalAttributes = unchecked((int)0xa1ff0000);
            using (var stream = entry.Open()) stream.Write(source);
        }
        await Reject(symlink.ToArray());
        Console.WriteLine("SUBMISSION_PACKAGE_CHECKS_PASSED valid=2 rejected=" + rejected);
    }

    private static byte[] Zip(params (string Name, byte[] Bytes)[] files)
    {
        using var output = new MemoryStream();
        using (var archive = new ZipArchive(output, ZipArchiveMode.Create, true))
            foreach (var file in files)
            {
                var entry = archive.CreateEntry(file.Name);
                using var stream = entry.Open(); stream.Write(file.Bytes);
            }
        return output.ToArray();
    }
}
