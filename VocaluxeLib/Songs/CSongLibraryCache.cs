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
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Threading;
using VocaluxeLib.Log;

namespace VocaluxeLib.Songs
{
    public sealed class CSongLibraryCache
    {
        private const string _Format = "Vocaluxe song library 1";
        private readonly string _Path;
        private readonly string _Build;
        private readonly string _Culture = CultureInfo.CurrentCulture.Name;
        private readonly Dictionary<string, byte[]> _Previous = new(StringComparer.Ordinal);
        private readonly ConcurrentDictionary<string, byte[]> _Current = new(StringComparer.Ordinal);
        private int _Hits;

        public int Hits => _Hits;

        public CSongLibraryCache(string path, Guid applicationBuild)
        {
            _Path = path;
            _Build = $"{applicationBuild:N}/{typeof(CSong).Module.ModuleVersionId:N}";
            try
            {
                using var reader = new BinaryReader(File.OpenRead(_Path));
                if (reader.ReadString() != _Format || reader.ReadString() != _Build || reader.ReadString() != _Culture)
                {
                    return;
                }

                while (reader.BaseStream.Position < reader.BaseStream.Length)
                {
                    var fileName = reader.ReadString();
                    var length = reader.ReadInt32();
                    if (length <= SHA256.HashSizeInBytes || length > reader.BaseStream.Length - reader.BaseStream.Position)
                    {
                        throw new InvalidDataException("Invalid cached song length.");
                    }

                    var payload = GC.AllocateUninitializedArray<byte>(length);
                    reader.BaseStream.ReadExactly(payload);
                    if (!_Previous.TryAdd(fileName, payload))
                    {
                        throw new InvalidDataException("Duplicate entry in song cache.");
                    }
                }
            }
            catch (FileNotFoundException)
            {
                // No cache has been created yet.
            }
            catch (Exception e) when (_IsCacheError(e))
            {
                _Previous.Clear();
                CLog.Warning(e, "Could not read song cache; song files will be parsed.");
            }
        }

        public CSong LoadSong(string path)
        {
            var file = new FileInfo(path);
            if (!file.Exists)
            {
                return null;
            }

            (long Length, long Modified, long DirectoryModified) stamp;
            try
            {
                stamp = (file.Length, file.LastWriteTimeUtc.Ticks, Directory.GetLastWriteTimeUtc(file.DirectoryName).Ticks);
            }
            catch (Exception e) when (_IsCacheError(e))
            {
                CLog.Warning(e, "Could not check cache metadata for {SongFilePath}; the song file will be parsed.", CLog.Params(path));
                return _ParseSong(path, null);
            }

            if (_Previous.TryGetValue(path, out var entry))
            {
                try
                {
                    using var reader = new BinaryReader(new MemoryStream(entry, SHA256.HashSizeInBytes, entry.Length - SHA256.HashSizeInBytes, false));
                    if (reader.ReadInt64() == stamp.Length && reader.ReadInt64() == stamp.Modified && reader.ReadInt64() == stamp.DirectoryModified)
                    {
                        _ValidateChecksum(entry);
                        if (_MediaMatches(reader, file.DirectoryName))
                        {
                            var cached = CSong.ReadCachedData(path, reader);
                            _Current[path] = entry;
                            Interlocked.Increment(ref _Hits);
                            return cached;
                        }
                    }
                }
                catch (Exception e) when (_IsCacheError(e))
                {
                    CLog.Warning(e, "Could not restore cached song {SongFilePath}; the song file will be parsed.", CLog.Params(path));
                }
            }

            var mediaFiles = new Dictionary<string, bool>(StringComparer.Ordinal);
            var song = _ParseSong(path, mediaFiles);
            if (song == null)
            {
                return null;
            }

            try
            {
                using var stream = new MemoryStream();
                stream.Position = SHA256.HashSizeInBytes;
                using var writer = new BinaryWriter(stream);
                writer.Write(stamp.Length);
                writer.Write(stamp.Modified);
                writer.Write(stamp.DirectoryModified);
                writer.Write(mediaFiles.Count);
                foreach (var pair in mediaFiles)
                {
                    writer.Write(pair.Key);
                    writer.Write(pair.Value);
                }

                song.WriteCachedData(writer);
                var payload = stream.ToArray();
                SHA256.HashData(payload.AsSpan(SHA256.HashSizeInBytes), payload.AsSpan(0, SHA256.HashSizeInBytes));
                _Current[path] = payload;
            }
            catch (Exception e) when (_IsCacheError(e))
            {
                CLog.Warning(e, "Could not cache song {SongFilePath}.", CLog.Params(path));
            }

            return song;
        }

        private static CSong _ParseSong(string path, Dictionary<string, bool> mediaFiles)
        {
            var song = CSong.LoadSong(path, mediaFiles);
            return song != null && song.LoadNotes() ? song : null;
        }

        public void Save()
        {
            if (_Hits == _Current.Count && _Hits == _Previous.Count)
            {
                return;
            }

            var tempPath = _Path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var writer = new BinaryWriter(File.Open(tempPath, FileMode.CreateNew, FileAccess.Write)))
                {
                    writer.Write(_Format);
                    writer.Write(_Build);
                    writer.Write(_Culture);
                    foreach (var pair in _Current)
                    {
                        writer.Write(pair.Key);
                        writer.Write(pair.Value.Length);
                        writer.Write(pair.Value);
                    }
                }

                File.Move(tempPath, _Path, true);
            }
            catch (Exception e) when (_IsCacheError(e))
            {
                CLog.Warning(e, "Could not save song cache.");
                try
                {
                    File.Delete(tempPath);
                }
                catch (Exception cleanupError) when (_IsCacheError(cleanupError))
                {
                    CLog.Warning(cleanupError, "Could not remove the temporary song cache.");
                }
            }
        }

        private static bool _MediaMatches(BinaryReader reader, string folder)
        {
            for (var i = reader.ReadInt32(); i > 0; i--)
            {
                if (File.Exists(Path.Combine(folder, reader.ReadString())) != reader.ReadBoolean())
                {
                    return false;
                }
            }

            return true;
        }

        private static void _ValidateChecksum(byte[] entry)
        {
            Span<byte> checksum = stackalloc byte[SHA256.HashSizeInBytes];
            SHA256.HashData(entry.AsSpan(SHA256.HashSizeInBytes), checksum);
            if (!checksum.SequenceEqual(entry.AsSpan(0, SHA256.HashSizeInBytes)))
            {
                throw new InvalidDataException("Invalid cached song checksum.");
            }
        }

        private static bool _IsCacheError(Exception error)
        {
            return error is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException or FormatException or NotSupportedException;
        }
    }
}
