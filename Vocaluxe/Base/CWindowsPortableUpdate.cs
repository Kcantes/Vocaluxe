#region license
// This file is part of Vocaluxe.
//
// Vocaluxe is free software: you can redistribute it and/or modify
// it under the terms of the GNU General Public License as published by
// the Free Software Foundation, either version 3 of the License, or
// (at your option) any later version.
//
// Vocaluxe is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of
// MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE. See the
// GNU General Public License for more details.
//
// You should have received a copy of the GNU General Public License
// along with Vocaluxe. If not, see <http://www.gnu.org/licenses/>.
#endregion

#if WIN && !INSTALLER
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using VocaluxeLib.Log;

namespace Vocaluxe.Base
{
    static class CWindowsPortableUpdate
    {
        private const string _Repository = "Kcantes/Vocaluxe";
        private const string _RestartVariable = "VOCALUXE_UPDATE_RESTART";
        private const string _HelperFile = "Vocaluxe.Update.ps1";

        internal sealed record SFile(string Path, string Hash);
        internal sealed record SInstallation(int Schema, string Channel, string Tag, long Build, int Attempt, string Architecture, SFile[] Files);
        internal sealed record SAsset(string Name, string Browser_Download_Url, string Digest);
        internal sealed record SRelease(string Tag_Name, bool Draft, bool Prerelease, string Body, SAsset[] Assets);
        internal sealed record SUpdate(string Tag, long Build, int Attempt, string Url, string Hash);

        private static readonly JsonSerializerOptions _JsonOptions = new() { PropertyNameCaseInsensitive = true };
        private static readonly Regex _NightlyBuild = new(@"<!-- vocaluxe-build: ([0-9]+)\.([0-9]+) -->", RegexOptions.CultureInvariant);

        public static bool RestoreArguments(ref string[] args)
        {
            var restart = Environment.GetEnvironmentVariable(_RestartVariable);
            if (string.IsNullOrEmpty(restart))
            {
                return false;
            }

            Environment.SetEnvironmentVariable(_RestartVariable, null);
            try
            {
                args = JsonSerializer.Deserialize<string[]>(Convert.FromBase64String(restart)) ?? args;
            }
            catch (Exception e) when (e is FormatException or JsonException)
            {
                CLog.Warning(e, "Could not restore command-line arguments after updating.");
            }

            return true;
        }

        public static bool TryStart(string root, string mutex, string[] args)
        {
            var marker = Path.Combine(root, "Vocaluxe.Update.json");
            if (!File.Exists(marker) || File.Exists(Path.Combine(root, "Vocaluxe.NoAutoUpdate")))
            {
                return false;
            }

            DirectoryInfo scratch = null;
            try
            {
                var installed = JsonSerializer.Deserialize<SInstallation>(File.ReadAllText(marker), _JsonOptions);
                var arch = RuntimeInformation.ProcessArchitecture switch
                {
                    Architecture.X64 => "x64",
                    Architecture.X86 => "x86",
                    _ => null
                };
                if (installed == null || installed.Schema != 1 || arch == null || installed.Architecture != arch ||
                    installed.Channel is not ("nightly" or "stable"))
                {
                    CLog.Warning("Portable update metadata does not match this installation.");
                    return false;
                }

                var api = installed.Channel == "nightly" ? "tags/Nightly" : "latest";
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
                using var http = new HttpClient();
                http.DefaultRequestHeaders.UserAgent.ParseAdd("Vocaluxe-Portable-Updater/1");
                var endpoint = new Uri($"https://api.github.com/repos/{_Repository}/releases/{api}");
                var response = http.GetStringAsync(endpoint, timeout.Token).GetAwaiter().GetResult();
                var release = JsonSerializer.Deserialize<SRelease>(response, _JsonOptions);
                var update = SelectUpdate(installed, release);
                if (update == null)
                {
                    return false;
                }

                var helper = Path.Combine(root, _HelperFile);
                var helperHash = installed.Files?.SingleOrDefault(file => file?.Path == _HelperFile)?.Hash;
                var script = File.ReadAllBytes(helper);
                if (!string.Equals(Convert.ToHexString(SHA256.HashData(script)), helperHash, StringComparison.OrdinalIgnoreCase))
                {
                    CLog.Warning("The portable update helper has been modified; automatic update was skipped.");
                    return false;
                }

                scratch = Directory.CreateTempSubdirectory("VocaluxeUpdate");
                var copiedHelper = Path.Combine(scratch.FullName, _HelperFile);
                File.WriteAllBytes(copiedHelper, script);
                var request = Path.Combine(scratch.FullName, "Request.json");
                File.WriteAllText(request, JsonSerializer.Serialize(new
                {
                    Root = root,
                    Mutex = mutex,
                    ProcessId = Environment.ProcessId,
                    WorkingDirectory = Environment.CurrentDirectory,
                    Restart = Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(args)),
                    update.Tag,
                    update.Build,
                    update.Attempt,
                    update.Url,
                    update.Hash
                }));

                var shell = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "WindowsPowerShell", "v1.0", "powershell.exe");
                var start = new ProcessStartInfo(shell) { UseShellExecute = false, WorkingDirectory = root };
                foreach (var argument in new[] { "-NoLogo", "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File", copiedHelper, "-Request", request })
                {
                    start.ArgumentList.Add(argument);
                }

                using var process = Process.Start(start);
                if (process == null)
                {
                    throw new InvalidOperationException("The portable updater did not start.");
                }

                CLog.Information("Installing portable update {ReleaseTag}.", CLog.Params(update.Tag));
                scratch = null; // The updater owns these files now.
                return true;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or HttpRequestException or OperationCanceledException
                                           or JsonException or Win32Exception or InvalidOperationException)
            {
                CLog.Warning(e, "Could not start portable update. Continuing with the current version.");
                return false;
            }
            finally
            {
                if (scratch != null)
                {
                    try
                    {
                        scratch.Delete(true);
                    }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                    {
                        CLog.Warning(e, "Could not remove update request files.");
                    }
                }
            }
        }

        internal static SUpdate SelectUpdate(SInstallation installed, SRelease release)
        {
            if (release == null || release.Draft || release.Tag_Name == null || release.Assets == null ||
                installed.Architecture is not ("x86" or "x64"))
            {
                return null;
            }

            long build = 0;
            var attempt = 0;
            var tag = release.Tag_Name;
            if (installed.Channel == "nightly")
            {
                var match = _NightlyBuild.Match(release.Body ?? "");
                if (tag != "Nightly" || !release.Prerelease || !match.Success ||
                    !long.TryParse(match.Groups[1].Value, out build) || !int.TryParse(match.Groups[2].Value, out attempt) ||
                    build < installed.Build || (build == installed.Build && attempt <= installed.Attempt))
                {
                    return null;
                }
            }
            else if (installed.Channel != "stable" || release.Prerelease ||
                     !_TryReadStableVersion(tag, out var available) || !_TryReadStableVersion(installed.Tag, out var current) || available <= current)
            {
                return null;
            }

            var assetName = $"Vocaluxe_{tag}_Windows_{installed.Architecture}_non-official-by-Kcantes.zip";
            var url = $"https://github.com/{_Repository}/releases/download/{tag}/{assetName}";
            var asset = release.Assets.FirstOrDefault(asset => asset?.Name == assetName && asset.Browser_Download_Url == url);
            return asset?.Digest != null && Regex.IsMatch(asset.Digest, @"\Asha256:[0-9a-fA-F]{64}\z")
                ? new SUpdate(tag, build, attempt, url, asset.Digest[7..]) : null;
        }

        private static bool _TryReadStableVersion(string tag, out Version version)
        {
            version = null;
            return tag != null && Regex.IsMatch(tag, @"\Av?[0-9]+\.[0-9]+\.[0-9]+(?:\.[0-9]+)?\z") &&
                   Version.TryParse(tag.TrimStart('v'), out version);
        }
    }
}
#endif
