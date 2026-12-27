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
using System.Collections.Generic;
using System.Collections.ObjectModel;
using Vocaluxe.Lib.Sound.Record;
using Vocaluxe.Lib.Sound.Record.PortAudio;
using VocaluxeLib;
#if WIN
using Vocaluxe.Lib.Sound.Record.NAudio;
#endif

namespace Vocaluxe.Base
{
    static class CRecord
    {
        private static IRecord _Record;

        public static bool Init()
        {
            if (_Record != null)
            {
                return false;
            }

            switch (CConfig.Config.Sound.RecordLib)
            {
#if WIN
                case ERecordLib.NAudio:
                    _Record = new CNAudioRecord();
                    break;
#endif

                // case ERecordLib.PortAudio:
                default:
                    _Record = new CPortAudioRecord();
                    break;
            }

            if (!_Record.Init())
            {
                return false;
            }

            GetDevices();
            return true;
        }

        public static void Close()
        {
            if (_Record != null)
            {
                _Record.Close();
                _Record = null;
            }
        }

        public static bool Start()
        {
            return _Record.Start();
        }

        public static bool Stop()
        {
            return _Record.Stop();
        }

        public static void AnalyzeBuffer(int player)
        {
            _Record.AnalyzeBuffer(player);
        }

        public static int GetToneAbs(int player)
        {
            return _Record.GetToneAbs(player);
        }

        public static int GetTone(int player)
        {
            return _Record.GetTone(player);
        }

        public static void SetTone(int player, int tone)
        {
            _Record.SetTone(player, tone);
        }

        public static bool ToneValid(int player)
        {
            return _Record.ToneValid(player);
        }

        public static float GetMaxVolume(int player)
        {
            return _Record.GetMaxVolume(player);
        }

        public static float GetVolumeThreshold(int player)
        {
            return _Record.GetVolumeThreshold(player);
        }

        public static void SetVolumeThreshold(int player, float threshold)
        {
            _Record.SetVolumeThreshold(player, threshold);
        }

        public static int NumHalfTones(int player)
        {
            return _Record.NumHalfTones();
        }

        public static float[] ToneWeigth(int player)
        {
            return _Record.ToneWeigth(player);
        }

        public static ReadOnlyCollection<CRecordDevice> GetDevices()
        {
            var devices = _Record.RecordDevices();
            if (devices != null)
            {
                ApplyAssignments(devices, CConfig.Config.Record.MicConfig);
            }

            return devices;
        }

        internal static CRecordDevice FindAssignedDevice(IReadOnlyList<CRecordDevice> devices, SMicConfig assignment)
        {
            if (assignment.Channel <= 0)
            {
                return null;
            }

            foreach (var device in devices)
            {
                var matches = device.EndpointId != null
                    ? string.Equals(device.EndpointId, assignment.DeviceDriver, StringComparison.OrdinalIgnoreCase)
                    : device.Name == assignment.DeviceName && device.Driver == assignment.DeviceDriver;
                if (matches)
                {
                    return assignment.Channel <= device.Channels ? device : null;
                }
            }

            return null;
        }

        internal static void ApplyAssignments(IReadOnlyList<CRecordDevice> devices, IReadOnlyList<SMicConfig> assignments)
        {
            var assignedDevices = new CRecordDevice[assignments.Count];
            for (var p = 0; p < assignments.Count; p++)
            {
                assignedDevices[p] = FindAssignedDevice(devices, assignments[p]);
            }

            foreach (var device in devices)
            {
                for (var ch = 0; ch < device.Channels; ch++)
                {
                    var player = 0;
                    for (var p = 0; p < assignments.Count; p++)
                    {
                        if (assignedDevices[p] == device && assignments[p].Channel == ch + 1)
                        {
                            player = p + 1;
                            break;
                        }
                    }

                    device.PlayerChannel[ch] = player;
                }
            }
        }

        internal static void SaveAssignments(IReadOnlyList<CRecordDevice> devices, SMicConfig[] assignments)
        {
            for (var p = 0; p < assignments.Length; p++)
            {
                // Do not discard a saved assignment just because its microphone is unplugged.
                if (FindAssignedDevice(devices, assignments[p]) != null)
                {
                    assignments[p] = default;
                }
            }

            foreach (var device in devices)
            {
                for (var ch = 0; ch < device.Channels; ch++)
                {
                    var player = device.PlayerChannel[ch];
                    if (player > 0)
                    {
                        assignments[player - 1] = new SMicConfig(device, ch + 1);
                    }
                }
            }
        }
    }
}