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

using System.Collections.Generic;
using System.IO;
using System.Text;

namespace VocaluxeLib.Songs
{
    public partial class CSong
    {
        internal void WriteCachedData(BinaryWriter writer)
        {
            writer.Write(Title);
            writer.Write(Artist);
            writer.Write(TitleSorting);
            writer.Write(ArtistSorting);
            writer.Write(Version);
            writer.Write(Length);
            writer.Write(Source);
            writer.Write(_Comment);
            writer.Write(Album);
            writer.Write(Year);
            writer.Write(Audio);
            writer.Write(Instrumental);
            writer.Write(Vocals);
            writer.Write(Cover);
            writer.Write(Video);
            _WriteStrings(writer, BackgroundFileNames);
            _WriteStrings(writer, UnknownTags);
            _WriteStrings(writer, Creators);
            _WriteStrings(writer, Editions);
            _WriteStrings(writer, Genres);
            _WriteStrings(writer, Tags);
            _WriteStrings(writer, Languages);

            writer.Write(Encoding.CodePage);
            writer.Write(ManualEncoding);
            writer.Write(Relative);
            writer.Write(IsRap);
            writer.Write((int)VideoAspect);
            writer.Write(Start);
            writer.Write(End);
            writer.Write(Bpm);
            writer.Write(Gap);
            writer.Write(VideoGap);

            writer.Write(_CalculateMedley);
            writer.Write((int)Medley.Source);
            writer.Write(Medley.StartBeat);
            writer.Write(Medley.EndBeat);
            writer.Write(Medley.FadeInTime);
            writer.Write(Medley.FadeOutTime);
            writer.Write((int)Preview.Source);
            writer.Write(Preview.StartTime);
            writer.Write((int)ShortEnd.Source);
            writer.Write(ShortEnd.EndBeat);

            Notes.WriteCachedData(writer);
        }

        internal static CSong ReadCachedData(string path, BinaryReader reader)
        {
            var song = new CSong
            {
                Title = reader.ReadString(),
                Artist = reader.ReadString(),
                TitleSorting = reader.ReadString(),
                ArtistSorting = reader.ReadString(),
                Version = reader.ReadString(),
                Length = reader.ReadString(),
                Source = reader.ReadString(),
                _Comment = reader.ReadString(),
                Album = reader.ReadString(),
                Year = reader.ReadString(),
                Audio = reader.ReadString(),
                Instrumental = reader.ReadString(),
                Vocals = reader.ReadString(),
                Cover = reader.ReadString(),
                Video = reader.ReadString()
            };
            _ReadStrings(reader, song.BackgroundFileNames);
            _ReadStrings(reader, song.UnknownTags);
            _ReadStrings(reader, song.Creators);
            _ReadStrings(reader, song.Editions);
            _ReadStrings(reader, song.Genres);
            _ReadStrings(reader, song.Tags);
            _ReadStrings(reader, song.Languages);

            var codePage = reader.ReadInt32();
            song.Encoding = CodePagesEncodingProvider.Instance.GetEncoding(codePage) ?? Encoding.GetEncoding(codePage);
            song.ManualEncoding = reader.ReadBoolean();
            song.Relative = reader.ReadBoolean();
            song.IsRap = reader.ReadBoolean();
            song.VideoAspect = (EAspect)reader.ReadInt32();
            song.Start = reader.ReadSingle();
            song.End = reader.ReadSingle();
            song.Bpm = reader.ReadSingle();
            song.Gap = reader.ReadSingle();
            song.VideoGap = reader.ReadSingle();

            song._CalculateMedley = reader.ReadBoolean();
            song.Medley.Source = (EDataSource)reader.ReadInt32();
            song.Medley.StartBeat = reader.ReadInt32();
            song.Medley.EndBeat = reader.ReadInt32();
            song.Medley.FadeInTime = reader.ReadSingle();
            song.Medley.FadeOutTime = reader.ReadSingle();
            song.Preview.Source = (EDataSource)reader.ReadInt32();
            song.Preview.StartTime = reader.ReadSingle();
            song.ShortEnd.Source = (EDataSource)reader.ReadInt32();
            song.ShortEnd.EndBeat = reader.ReadInt32();

            song.Notes.ReadCachedData(reader);
            if (reader.BaseStream.Position != reader.BaseStream.Length || !new CSongLoader(song).InitPaths(path))
            {
                throw new InvalidDataException("Invalid cached song.");
            }

            song.NotesLoaded = true;
            song.RefreshDatabaseInfo();
            return song;
        }

        private void RefreshDatabaseInfo()
        {
            CBase.DataBase.GetDataBaseSongInfos(Artist, Title, out NumPlayed, out DateAdded, out DataBaseSongId);
        }

        private static void _WriteStrings(BinaryWriter writer, List<string> values)
        {
            writer.Write(values.Count);
            foreach (var value in values)
            {
                writer.Write(value);
            }
        }

        private static void _ReadStrings(BinaryReader reader, List<string> values)
        {
            for (var i = reader.ReadInt32(); i > 0; i--)
            {
                values.Add(reader.ReadString());
            }
        }
    }
}
