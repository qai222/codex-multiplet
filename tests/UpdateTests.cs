using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using CodexMultiplet;

internal static class UpdateTests
{
    public static void Run()
    {
        using var zip = new MemoryStream();
        using (var archive = new ZipArchive(zip, ZipArchiveMode.Create, leaveOpen: true))
            foreach (string name in new[] { "CodexMultiplet.exe", "CodexMultiplet.dll", "VirtualDesktopAccessor.dll", "de/localized.dll" })
                archive.CreateEntry(name);

        byte[] bytes = zip.ToArray();
        var digest = "sha256:" + Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
        string ReleaseJson(string tag, bool draft = false, bool prerelease = false) =>
            JsonSerializer.Serialize(new
            {
                tag_name = tag, draft, prerelease,
                assets = new[] { new { name = "CodexMultiplet-win-x64.zip", digest } }
            });
        ReleaseUpdate? Check(string tag, bool draft = false, bool prerelease = false) =>
            ReleaseUpdate.Parse("example/multiplet", new Version(1, 9, 0, 0), ReleaseJson(tag, draft, prerelease));

        if (Check("v1.9.0") != null || Check("v1.8.9") != null || Check("v2.0.0-beta") != null ||
            Check("v2.0.0", draft: true) != null || Check("v2.0.0", prerelease: true) != null)
            throw new Exception("Non-upgrade offered.");

        var release = Check("v1.10.0") ?? throw new Exception("Missing stable update.");
        if (CheckResponse(HttpStatusCode.OK, ReleaseJson("v1.11.0"))?.Tag != "v1.11.0" ||
            CheckResponse(HttpStatusCode.OK, ReleaseJson("v1.9.0")) != null ||
            CheckResponse(HttpStatusCode.NotFound) != null)
            throw new Exception("An update check should reflect the current latest release.");
        try
        {
            CheckResponse(HttpStatusCode.ServiceUnavailable);
            throw new Exception("An unavailable release server should raise an error.");
        }
        catch (HttpRequestException error) when (error.StatusCode == HttpStatusCode.ServiceUnavailable) { }

        var parent = Directory.CreateTempSubdirectory();
        try
        {
            try
            {
                release.Extract([0], parent.FullName);
                throw new Exception("Unexpected checksum accepted.");
            }
            catch (InvalidDataException) { }

            string exe = release.Extract(bytes, parent.FullName);
            if (release.Extract(bytes, parent.FullName) != exe)
                throw new Exception("An identical verified installation should be reusable.");
            File.WriteAllText(exe, "existing");
            try
            {
                release.Extract(bytes, parent.FullName);
                throw new Exception("Existing installation overwritten.");
            }
            catch (IOException) { }
            if (File.ReadAllText(exe) != "existing" || parent.GetDirectories().Length != 1)
                throw new Exception("Destination modified or staging directory leaked.");
        }
        finally { parent.Delete(recursive: true); }
    }

    private static ReleaseUpdate? CheckResponse(HttpStatusCode status, string json = "")
    {
        using var client = new HttpClient(new ReleaseResponse(status, json));
        return ReleaseUpdate.CheckAsync(client, "example/multiplet", new Version(1, 9, 0, 0)).GetAwaiter().GetResult();
    }

    private sealed class ReleaseResponse(HttpStatusCode status, string json) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(json) });
    }
}
