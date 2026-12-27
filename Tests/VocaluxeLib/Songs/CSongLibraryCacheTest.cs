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
// MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
// GNU General Public License for more details.
//
// You should have received a copy of the GNU General Public License
// along with Vocaluxe. If not, see <http://www.gnu.org/licenses/>.
#endregion

using System;
using System.IO;
using NUnit.Framework;
using Vocaluxe.Base;
using VocaluxeLib;
using VocaluxeLib.Draw;
using VocaluxeLib.Songs;

namespace Tests.VocaluxeLib.Songs
{
    [NonParallelizable]
    public class CSongLibraryCacheTest
    {
        private readonly Guid _Build = Guid.NewGuid();
        private string _Folder;
        private string _Chart;
        private string _CacheFile;
        private IConfig _Config;
        private ISettings _Settings;
        private IGame _Game;
        private IDataBase _Database;
        private CTestDatabase _TestDatabase;

        [SetUp]
        public void SetUp()
        {
            _Folder = Directory.CreateTempSubdirectory("VocaluxeSongCacheTest").FullName;
            var charts = Directory.CreateDirectory(Path.Combine(_Folder, "charts")).FullName;
            _Chart = Path.Combine(charts, "song.txt");
            _CacheFile = Path.Combine(_Folder, "library.cache");
            File.WriteAllBytes(Path.Combine(charts, "audio.mp3"), Array.Empty<byte>());
            File.WriteAllText(_Chart, """
                #TITLE:My song
                #ARTIST:Artist
                #BPM:100
                #AUDIO:audio.mp3
                #VIDEO:../video.mp4
                #GENRE:Rock, Pop
                #PREVIEWSTART:4.5
                #COMMENT:Test chart
                #P1:First
                #P2:Second
                P 1
                : 0 2 5 First
                - 4
                * 6 2 7 note
                P 2
                R 0 3 0 Second
                : 6 1 5 part
                E
                """);

            _Config = CBase.Config;
            _Settings = CBase.Settings;
            _Game = CBase.Game;
            _Database = CBase.DataBase;
            CBase.Config = new CBconfig();
            CBase.Settings = new CBsettings();
            CBase.Game = new CBGame();
            CBase.DataBase = _TestDatabase = new CTestDatabase();
        }

        [TearDown]
        public void TearDown()
        {
            CBase.Config = _Config;
            CBase.Settings = _Settings;
            CBase.Game = _Game;
            CBase.DataBase = _Database;
            Directory.Delete(_Folder, true);
        }

        [Test]
        public void RestoresPlayableChartAndReadsCurrentPlayCount()
        {
            var cold = _Open();
            var original = cold.LoadSong(_Chart);
            Assert.That(original, Is.Not.Null);
            cold.Save();

            _TestDatabase.NumPlayed = 5;
            var warm = _Open();
            var restored = warm.LoadSong(_Chart);
            Assert.That(warm.Hits, Is.EqualTo(1));
            Assert.That(restored.NotesLoaded && restored.IsDuet && restored.IsRap, Is.True);
            Assert.That(restored.Notes.VoiceNames[1], Is.EqualTo("Second"));
            Assert.That(restored.Notes.GetVoice(0).Lines[1].FirstNote.Type, Is.EqualTo(ENoteType.Golden));
            Assert.That(restored.NumPlayed, Is.EqualTo(5));
            Assert.That(restored.AvailableGameModes, Is.EqualTo(original.AvailableGameModes));

            var parsedOutput = Path.Combine(_Folder, "parsed.txt");
            var cachedOutput = Path.Combine(_Folder, "cached.txt");
            Assert.That(original.Save(parsedOutput) && restored.Save(cachedOutput), Is.True);
            Assert.That(File.ReadAllText(cachedOutput), Is.EqualTo(File.ReadAllText(parsedOutput)));
        }

        [Test]
        public void ReparsesWhenChartOrReferencedMediaChanges()
        {
            var cold = _Open();
            Assert.That(cold.LoadSong(_Chart).Video, Is.Empty);
            cold.Save();

            var video = Path.Combine(_Folder, "video.mp4");
            File.WriteAllBytes(video, Array.Empty<byte>());
            var mediaChanged = _Open();
            Assert.That(mediaChanged.LoadSong(_Chart).Video, Is.EqualTo("../video.mp4"));
            Assert.That(mediaChanged.Hits, Is.Zero);
            mediaChanged.Save();

            var oldWriteTime = File.GetLastWriteTimeUtc(_Chart);
            File.WriteAllText(_Chart, File.ReadAllText(_Chart).Replace("My song", "New mix", StringComparison.Ordinal));
            File.SetLastWriteTimeUtc(_Chart, oldWriteTime.AddMinutes(1));
            var chartChanged = _Open();
            Assert.That(chartChanged.LoadSong(_Chart).Title, Is.EqualTo("New mix"));
            Assert.That(chartChanged.Hits, Is.Zero);
        }

        [Test]
        public void ReparsesDamagedEntryAndDoesNotRestoreDeletedChart()
        {
            var cold = _Open();
            Assert.That(cold.LoadSong(_Chart), Is.Not.Null);
            cold.Save();

            var bytes = File.ReadAllBytes(_CacheFile);
            bytes[^1] ^= 1;
            File.WriteAllBytes(_CacheFile, bytes);
            var damaged = _Open();
            Assert.That(damaged.LoadSong(_Chart).Title, Is.EqualTo("My song"));
            Assert.That(damaged.Hits, Is.Zero);
            damaged.Save();

            File.Delete(_Chart);
            var deleted = _Open();
            Assert.That(deleted.LoadSong(_Chart), Is.Null);
        }

        private CSongLibraryCache _Open() => new(_CacheFile, _Build);

        [TestCase("0")]
        [TestCase("-20")]
        [TestCase("9999999999999999999999999999999999999999")]
        public void RejectsChartsWithUnusableTempo(string bpm)
        {
            File.WriteAllText(_Chart, File.ReadAllText(_Chart).Replace("#BPM:100", "#BPM:" + bpm, StringComparison.Ordinal));
            Assert.That(_Open().LoadSong(_Chart), Is.Null);
        }

        [Test]
        public void IgnoresOverflowingOptionalTimingsWithoutLosingValidPreview()
        {
            const string overflow = "9999999999999999999999999999999999999999";
            var chart = File.ReadAllText(_Chart).Replace("#PREVIEWSTART:4.5",
                $"#PREVIEWSTART:4.5\n#PREVIEW:{overflow}\n#START:{overflow}\n#VIDEOGAP:{overflow}\n#END:{overflow}\n#GAP:{overflow}",
                StringComparison.Ordinal);
            File.WriteAllText(_Chart, chart);

            var song = _Open().LoadSong(_Chart);
            Assert.That(song, Is.Not.Null);
            Assert.That(song.Preview.StartTime, Is.EqualTo(4.5f));
            Assert.That(new[] { song.Start, song.End, song.Gap, song.VideoGap }, Is.All.Zero);
        }

        [Test]
        public void RejectsChartWithoutNotesEvenWhenCalculationIsDisabled()
        {
            File.WriteAllText(_Chart, """
                #TITLE:No notes
                #ARTIST:Artist
                #BPM:100
                #AUDIO:audio.mp3
                #CALCMEDLEY:OFF
                #ENDSHORT:1000
                E
                """);
            Assert.That(_Open().LoadSong(_Chart), Is.Null);
        }

        private sealed class CTestDatabase : IDataBase
        {
            public int NumPlayed;

            public bool GetCover(string fileName, ref CTextureRef texture, int coverSize) => false;

            public bool GetDataBaseSongInfos(string artist, string title, out int numPlayed, out DateTime dateAdded, out int highscoreId)
            {
                numPlayed = NumPlayed;
                dateAdded = DateTime.Today;
                highscoreId = 0;
                return true;
            }
        }
    }
}
