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
using NUnit.Framework;
using static Vocaluxe.Base.CWindowsPortableUpdate;

namespace Tests.Vocaluxe
{
    public class CWindowsPortableUpdateTest
    {
        private static readonly string _Hash = new('a', 64);

        [Test]
        public void SelectsMatchingNightlyZipWhenBuildOrAttemptIncreases()
        {
            var installed = new SInstallation(1, "nightly", "Nightly", 38, 1, "x64", null);
            var release = new SRelease("Nightly", false, true, "<!-- vocaluxe-build: 38.2 -->",
                new[] { _Asset("Nightly", "x86"), _Asset("Nightly", "x64") });

            var update = SelectUpdate(installed, release);

            Assert.That(update, Is.EqualTo(new SUpdate("Nightly", 38, 2, _Asset("Nightly", "x64").Browser_Download_Url, _Hash)));
            Assert.That(SelectUpdate(installed with { Attempt = 2 }, release), Is.Null);
            Assert.That(SelectUpdate(installed with { Build = 39 }, release), Is.Null);
        }

        [Test]
        public void StableDoesNotSwitchChannelsOrDowngrade()
        {
            var stable = new SInstallation(1, "stable", "v1.4.0", 5, 1, "x86", null);
            var release = new SRelease("v1.5.0", false, false, "", new[] { _Asset("v1.5.0", "x86") });
            var nightly = new SRelease("Nightly", false, true, "<!-- vocaluxe-build: 40.1 -->", new[] { _Asset("Nightly", "x86") });

            Assert.That(SelectUpdate(stable, release)?.Tag, Is.EqualTo("v1.5.0"));
            Assert.That(SelectUpdate(stable, release with { Prerelease = true }), Is.Null);
            Assert.That(SelectUpdate(stable with { Tag = "v1.5.0" }, release), Is.Null);
            Assert.That(SelectUpdate(stable, nightly), Is.Null);
            Assert.That(SelectUpdate(stable with { Channel = "nightly" }, release), Is.Null);
        }

        [Test]
        public void RequiresDigestAndExpectedGitHubAssetUrl()
        {
            var installed = new SInstallation(1, "nightly", "Nightly", 38, 1, "x64", null);
            var asset = _Asset("Nightly", "x64");
            var release = new SRelease("Nightly", false, true, "<!-- vocaluxe-build: 39.1 -->", new[]
            {
                asset with { Digest = null },
                asset with { Browser_Download_Url = "https://example.com/test.zip" },
                _Asset("Nightly", "x86")
            });

            Assert.That(SelectUpdate(installed, release), Is.Null);
        }

        private static SAsset _Asset(string tag, string arch)
        {
            var name = $"Vocaluxe_{tag}_Windows_{arch}_non-official-by-Kcantes.zip";
            return new SAsset(name, $"https://github.com/Kcantes/Vocaluxe/releases/download/{tag}/{name}", "sha256:" + _Hash);
        }
    }
}
#endif
