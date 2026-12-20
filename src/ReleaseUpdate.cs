using System.IO.Compression;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;

namespace CodexMultiplet;

internal sealed record ReleaseUpdate(string Repository, string Tag, string Digest)
{
    private const string Archive = "CodexMultiplet-win-x64.zip";
    private static readonly HttpClient Client = new()
    {
        DefaultRequestHeaders = { { "User-Agent", "CodexMultiplet" } },
        MaxResponseContentBufferSize = 128 * 1024 * 1024
    };

    public static async Task<ReleaseUpdate?> CheckAsync()
    {
        var assembly = typeof(ReleaseUpdate).Assembly;
        string? repo = assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(a => a.Key == "UpdateRepository")?.Value;
        if (string.IsNullOrEmpty(repo)) return null;

        return await CheckAsync(Client, repo, assembly.GetName().Version!);
    }

    internal static async Task<ReleaseUpdate?> CheckAsync(HttpClient client, string repository, Version current)
    {
        try
        {
            string json = await client.GetStringAsync($"https://api.github.com/repos/{repository}/releases/latest");
            return Parse(repository, current, json);
        }
        catch (HttpRequestException error) when (error.StatusCode == HttpStatusCode.NotFound)
        {
            // GitHub returns 404 when there is no latest release.
            return null;
        }
    }

    internal static ReleaseUpdate? Parse(string repository, Version current, string json)
    {
        using var document = JsonDocument.Parse(json);
        var release = document.RootElement;
        if (release.GetProperty("draft").GetBoolean() || release.GetProperty("prerelease").GetBoolean())
            return null;
        string? tag = release.GetProperty("tag_name").GetString();
        if (tag is not ['v', ..] || !Version.TryParse(tag.AsSpan(1), out var version) ||
            version.Build < 0 || tag != $"v{version.ToString(3)}" || version <= current)
            return null;

        foreach (var asset in release.GetProperty("assets").EnumerateArray())
            if (asset.GetProperty("name").GetString() == Archive &&
                asset.TryGetProperty("digest", out var digest) && digest.GetString() is { } hash)
                return new ReleaseUpdate(repository, tag, hash);
        return null;
    }

    public async Task<string> InstallAsync()
    {
        var bytes = await Client.GetByteArrayAsync($"https://github.com/{Repository}/releases/download/{Tag}/{Archive}");
        return await Task.Run(() => Extract(bytes, new DirectoryInfo(AppContext.BaseDirectory).Parent!.FullName));
    }

    // A previous install may have succeeded even when Windows blocked its launch.
    private static bool SameContents(string expected, string existing)
    {
        if ((File.GetAttributes(existing) & FileAttributes.ReparsePoint) != 0) return false;
        var entries = Directory.GetFileSystemEntries(expected);
        if (entries.Length != Directory.GetFileSystemEntries(existing).Length) return false;
        foreach (string entry in entries)
        {
            string other = Path.Combine(existing, Path.GetFileName(entry));
            if (!Path.Exists(other) || (File.GetAttributes(other) & FileAttributes.ReparsePoint) != 0)
                return false;
            if (Directory.Exists(entry))
            {
                if (!Directory.Exists(other) || !SameContents(entry, other)) return false;
                continue;
            }
            using var a = File.OpenRead(entry);
            using var b = File.OpenRead(other);
            if (!SHA256.HashData(a).SequenceEqual(SHA256.HashData(b))) return false;
        }
        return true;
    }

    internal string Extract(byte[] bytes, string parent)
    {
        if (!string.Equals(Digest, "sha256:" + Convert.ToHexString(SHA256.HashData(bytes)), StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("The release checksum does not match GitHub.");

        // A fresh sibling directory keeps the running copy intact for rollback.
        string stage = Path.Combine(parent, $".multiplet-{Guid.NewGuid():N}");
        string destination = Path.Combine(parent, $"CodexMultiplet-{Tag}");
        const string exe = "CodexMultiplet.exe";
        Directory.CreateDirectory(stage);
        try
        {
            using var zip = new ZipArchive(new MemoryStream(bytes));
            if (zip.GetEntry(exe) == null || zip.GetEntry("CodexMultiplet.dll") == null ||
                zip.GetEntry("VirtualDesktopAccessor.dll") == null || zip.Entries.Sum(e => e.Length) > 512L * 1024 * 1024)
                throw new InvalidDataException("Unexpected Multiplet release contents.");
            zip.ExtractToDirectory(stage);
            if (!Directory.Exists(destination))
                Directory.Move(stage, destination);
            else if (!SameContents(stage, destination))
                throw new IOException($"The existing folder differs from this release. Move it aside to retry: {destination}");
            return Path.Combine(destination, exe);
        }
        finally
        {
            if (Directory.Exists(stage)) Directory.Delete(stage, recursive: true);
        }
    }
}
