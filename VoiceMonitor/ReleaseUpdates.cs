using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json.Serialization;

namespace VoiceMonitor;

internal sealed record ReleaseUpdate(Version Version, Uri Download, long Size, string Digest, string? Notes);

internal static class ReleaseUpdates
{
    private const string Repository = "D1insider/VoiceMonitor";
    private const string AssetName = "VoiceMonitor.exe";
    private const long MaximumAssetSize = 200 * 1024 * 1024;
    private static readonly HttpClient Client = new() { Timeout = TimeSpan.FromSeconds(20) };

    static ReleaseUpdates() => Client.DefaultRequestHeaders.UserAgent.ParseAdd("VoiceMonitor/" + CurrentVersion);

    public static Version CurrentVersion => typeof(ReleaseUpdates).Assembly.GetName().Version!;

    public static async Task<ReleaseUpdate?> CheckAsync(CancellationToken cancellation)
    {
        var release = await Client.GetFromJsonAsync<GitHubRelease>(
            $"https://api.github.com/repos/{Repository}/releases/latest", cancellation).ConfigureAwait(false);
        if (release is null || release.Draft || release.Prerelease || release.Tag is not string tag)
            return null;

        string versionText = tag.StartsWith('v') ? tag[1..] : tag;
        if (!Version.TryParse(versionText, out var version) || version.Build < 0)
            return null;

        version = new Version(version.Major, version.Minor, version.Build, Math.Max(0, version.Revision));
        if (version <= CurrentVersion)
            return null;

        var asset = release.Assets?.FirstOrDefault(candidate => candidate.Name == AssetName && candidate.State == "uploaded");
        if (asset is not { Size: > 0 and <= MaximumAssetSize, Digest: { Length: 71 } digest }
            || !digest.StartsWith("sha256:", StringComparison.Ordinal)
            || !digest[7..].All(Uri.IsHexDigit))
            throw new InvalidDataException("The update asset is missing or has no valid SHA-256 digest.");

        var download = new Uri($"https://github.com/{Repository}/releases/download/{Uri.EscapeDataString(tag)}/{AssetName}");
        return new ReleaseUpdate(version, download, asset.Size, digest[7..], release.Body);
    }

    public static string NotesForLanguage(string? body, string language)
    {
        if (string.IsNullOrWhiteSpace(body))
            return "";

        // Published release descriptions use separate Markdown sections for the app's two languages.
        string heading = language == "ru" ? "Русский" : "English";
        var lines = new List<string>();
        bool inSection = false;
        using var reader = new StringReader(body);
        while (reader.ReadLine() is { } line)
        {
            line = line.Trim();
            if (line.StartsWith("## ", StringComparison.Ordinal))
            {
                if (inSection)
                    break;
                inSection = line[3..].Equals(heading, StringComparison.OrdinalIgnoreCase);
            }
            else if (inSection)
            {
                lines.Add(line.StartsWith("- ", StringComparison.Ordinal) ? "• " + line[2..] : line);
            }
        }

        return string.Join(Environment.NewLine, lines).Trim();
    }

    public static async Task DownloadAsync(ReleaseUpdate update, string destination, CancellationToken cancellation)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        deadline.CancelAfter(TimeSpan.FromMinutes(6));
        using var response = await Client.GetAsync(update.Download, HttpCompletionOption.ResponseHeadersRead, deadline.Token)
            .ConfigureAwait(false);
        response.EnsureSuccessStatusCode();

        long total = 0;
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        await using var source = await response.Content.ReadAsStreamAsync(deadline.Token).ConfigureAwait(false);
        await using (var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, useAsync: true))
        {
            byte[] buffer = new byte[65536];
            int read;
            while ((read = await source.ReadAsync(buffer, deadline.Token).ConfigureAwait(false)) != 0)
            {
                total += read;
                if (total > update.Size)
                    throw new InvalidDataException("The update exceeds the advertised file size.");

                hash.AppendData(buffer, 0, read);
                await output.WriteAsync(buffer.AsMemory(0, read), deadline.Token).ConfigureAwait(false);
            }
        }

        if (total != update.Size || !string.Equals(Convert.ToHexString(hash.GetHashAndReset()), update.Digest,
                StringComparison.OrdinalIgnoreCase) || ReadFileVersion(destination) != update.Version)
            throw new InvalidDataException("The update does not match the advertised release.");
    }

    internal static Version ReadFileVersion(string path)
    {
        var version = FileVersionInfo.GetVersionInfo(path);
        return new Version(version.FileMajorPart, version.FileMinorPart, version.FileBuildPart, version.FilePrivatePart);
    }

    private sealed record GitHubRelease(
        [property: JsonPropertyName("tag_name")] string? Tag,
        [property: JsonPropertyName("draft")] bool Draft,
        [property: JsonPropertyName("prerelease")] bool Prerelease,
        [property: JsonPropertyName("assets")] GitHubAsset[]? Assets,
        [property: JsonPropertyName("body")] string? Body);

    private sealed record GitHubAsset(
        [property: JsonPropertyName("name")] string? Name,
        [property: JsonPropertyName("state")] string? State,
        [property: JsonPropertyName("size")] long Size,
        [property: JsonPropertyName("digest")] string? Digest);
}
