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

using NUnit.Framework;
using Vocaluxe.Base;
using Vocaluxe.Lib.Sound.Record;
using VocaluxeLib.Xml;

namespace Tests.Vocaluxe
{
    public class CRecordingAssignmentTest
    {
        [Test]
        public void SameNameMicsKeepAssignmentsWhenRenamedAndReordered()
        {
            var first = _Mic(0, "USB Microphone", "first");
            var second = _Mic(1, "USB Microphone", "second");
            var assignments = new[] { new SMicConfig(first, 1), new SMicConfig(second, 1) };
            var xml = new CXmlSerializer(true).Serialize(new CConfig.SConfigRecord { MicConfig = assignments });
            var restored = new CXmlDeserializer().DeserializeString<CConfig.SConfigRecord>(xml);
            var nextSession = new[] { _Mic(0, "USB Microphone", "second"), _Mic(1, "Renamed", "first") };

            CRecord.ApplyAssignments(nextSession, restored.MicConfig);

            Assert.That(nextSession[0].PlayerChannel, Is.EqualTo(new[] { 2 }));
            Assert.That(nextSession[1].PlayerChannel, Is.EqualTo(new[] { 1 }));
        }

        [Test]
        public void MissingEndpointIsNotReplacedAndSurvivesSavingOtherAssignments()
        {
            var original = _Mic(0, "USB Microphone", "unplugged");
            var replacement = _Mic(0, "USB Microphone", "different");
            var devices = new[] { replacement };
            var assignments = new[] { new SMicConfig(original, 1), default };

            CRecord.ApplyAssignments(devices, assignments);
            Assert.That(replacement.PlayerChannel[0], Is.Zero);

            replacement.PlayerChannel[0] = 2;
            CRecord.SaveAssignments(devices, assignments);
            CRecord.ApplyAssignments(new[] { original, replacement }, assignments);

            Assert.That(original.PlayerChannel[0], Is.EqualTo(1));
            Assert.That(replacement.PlayerChannel[0], Is.EqualTo(2));
        }

        [Test]
        public void InvalidSavedChannelDoesNotPreventRestoringOtherPlayers()
        {
            var device = _Mic(0, "Mic", "first");
            var assignments = new[] { new SMicConfig(device, 2), new SMicConfig(device, 1) };
            CRecord.ApplyAssignments(new[] { device }, assignments);
            Assert.That(device.PlayerChannel[0], Is.EqualTo(2));
        }

        private static CRecordDevice _Mic(int index, string name, string endpoint) => new(index, name, endpoint, 1, endpoint);
    }
}
