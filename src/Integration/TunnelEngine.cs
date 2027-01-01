using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Principal;

namespace Host2VMRelay;

// An explicit user action installs the optional engine. Its pin applies to
// the executable, including an offline copy, not just its download archive.
internal static class TunnelEngine
{
    internal const string Version = "1.14.13";
    private static (string Arch, string Hash) Release => RuntimeInformation.OSArchitecture switch
    {
        Architecture.X64 => ("amd64", "A6CEF9C2AEA0D2BFA6497E21B84EF2405CEF0304183E668A5F598309E8B55978"),
        Architecture.X86 => ("386", "E75D77B747653FE4ADA716FE1D8CB24112758E8F096B3BEE3EAFE02B09A0C9C9"),
        Architecture.Arm64 => ("arm64", "63A7B89D378EBDE79A2D21B7B32BA4FE4A498F05E86700F3BD84B4DEF66D83DF"),
        _ => throw new PlatformNotSupportedException("不支持当前 Windows 架构。")
    };
    internal static string Folder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Host2VMRelay", "engine", Version, Release.Arch);
    internal static string PathName => Path.Combine(Folder, "sing-box.exe");
    internal static bool IsAdmin
    {
        get
        {
            using var identity = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
        }
    }
    internal static void Verify(Stream stream)
    {
        if (Convert.ToHexString(SHA256.HashData(stream)) != Release.Hash)
            throw new IOException("独立分流组件校验未通过，请重新下载。");
    }
    internal static async Task DownloadAsync(CancellationToken token)
    {
        string package = $"sing-box-{Version}-windows-{Release.Arch}";
        using var client = new HttpClient { Timeout = TimeSpan.FromMinutes(3), MaxResponseContentBufferSize = 48 * 1024 * 1024 };
        using var response = await client.GetAsync($"https://github.com/SagerNet/sing-box/releases/download/v{Version}/{package}.zip", token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        using var archive = new ZipArchive(await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false));
        var exe = archive.GetEntry(package + "/sing-box.exe");
        if (exe == null || exe.Length > 96 * 1024 * 1024) throw new IOException("独立组件压缩包不完整。");
        Directory.CreateDirectory(Folder);
        string temp = Path.Combine(Folder, Path.GetRandomFileName());
        try
        {
            using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
            using (var reader = exe.Open())
            {
                await reader.CopyToAsync(file, token).ConfigureAwait(false);
                file.Position = 0;
                Verify(file);
            }
            token.ThrowIfCancellationRequested();
            File.Move(temp, PathName, true);
        }
        finally { File.Delete(temp); }
    }
}
