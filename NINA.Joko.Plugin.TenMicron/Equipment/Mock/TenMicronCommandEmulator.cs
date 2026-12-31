#region "copyright"

/*
    Copyright © 2021 - 2021 George Hilios <ghilios+NINA@googlemail.com>

    This Source Code Form is subject to the terms of the Mozilla Public
    License, v. 2.0. If a copy of the MPL was not distributed with this
    file, You can obtain one at http://mozilla.org/MPL/2.0/.
*/

#endregion "copyright"

using NINA.Core.Enum;
using NINA.Core.Utility;
using NINA.Joko.Plugin.TenMicron.Exceptions;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace NINA.Joko.Plugin.TenMicron.Equipment.Mock {

    /// <summary>
    /// In-memory stand-in for the 10Micron text command protocol. Takes the raw commands sent by <see cref="Mount"/> and replies in
    /// the format a mount in ultra precision mode uses. Pointing model fit results are invented.
    /// </summary>
    public class TenMicronCommandEmulator {
        private const string Valid = "V#";
        private const string Invalid = "E#";
        private const string Success = "1#";
        private const string Failure = "0#";

        // :GT# reports a frequency in Hz, which is 4x the tracking rate in arcseconds per second
        private const string SiderealRate = "60.164#";

        private const string LunarRate = "57.900#";
        private const string SolarRate = "60.000#";

        private static readonly Regex NewAlignmentPointRegex = new Regex(
            @"^:newalpt(?<mountRa>[\d:.]+),(?<mountDec>[+-][\d:]+),[EW],(?<solvedRa>[\d:.]+),(?<solvedDec>[+-][\d:]+),(?<lst>[\d:.]+)#$");

        private class AlignmentStar {
            public double HourAngleHours { get; set; }
            public double DeclinationDegrees { get; set; }
            public double ErrorArcsec { get; set; }
        }

        private readonly object stateLock = new object();
        private IMockMountSimulator simulator;
        private readonly string modelName;
        private readonly Version firmwareVersion;
        private readonly int maxModelPoints;

        private List<AlignmentStar> alignmentSpec;
        private List<AlignmentStar> alignment = new List<AlignmentStar>();
        private readonly List<(string Name, List<AlignmentStar> Stars)> savedModels = new List<(string, List<AlignmentStar>)>();

        private string trackingRate = SiderealRate;
        private int meridianSlewLimitDegrees = 5;
        private decimal slewSettleTimeSeconds = 0m;
        private decimal pressure = 1013.0m;
        private decimal temperature = 10.0m;
        private bool unattendedFlip = false;
        private bool refractionCorrection = true;
        private bool dualAxisTracking = true;

        public TenMicronCommandEmulator(IMockMountSimulator simulator, string modelName, Version firmwareVersion, int maxModelPoints) {
            this.simulator = simulator;
            this.modelName = modelName;
            this.firmwareVersion = firmwareVersion;
            this.maxModelPoints = maxModelPoints;
        }

        /// <summary>Replaces the simulator that positions and status are read from, keeping everything else</summary>
        public void AttachSimulator(IMockMountSimulator newSimulator) {
            lock (stateLock) {
                simulator = newSimulator;
            }
        }

        public string HandleString(string command) {
            lock (stateLock) {
                switch (command) {
                    case ":GVP#": return $"10micron {modelName}#";
                    case ":GVN#": return $"{firmwareVersion}#";
                    case ":GVD#": return "Jan 01 2026#";
                    case ":GVT#": return "12:00:00#";
                    case ":GETID#": return "0000000001#";
                    case ":GIP#": return "192.168.000.100,255.255.255.000,192.168.000.001,D#";
                    case ":GMAC#": return "02:00:00:00:00:01#";
                    case ":GR#": return FormatTime(simulator.RightAscensionHours);
                    case ":GD#": return FormatAngle(simulator.DeclinationDegrees);
                    case ":GS#": return FormatTime(simulator.SiderealTimeHours);
                    case ":pS#": return simulator.SideOfPier == PierSide.pierEast ? "East#" : "West#";
                    case ":GUDT#": return simulator.UtcNow.ToString("yyyy-MM-dd,HH:mm:ss.ff", CultureInfo.InvariantCulture) + "#";
                    case ":Gstat#": return $"{(int)GetStatus()}#";
                    case ":GT#": return trackingRate;
                    case ":Glms#": return Invariant($"{meridianSlewLimitDegrees}#");
                    case ":Gstm#": return Invariant($"{slewSettleTimeSeconds}#");
                    case ":GRPRS#": return Invariant($"{pressure:0.0}#");
                    case ":GRTMP#": return Invariant($"{temperature:+0.0;-0.0}#");
                    case ":newalig#":
                        alignmentSpec = new List<AlignmentStar>();
                        return Valid;

                    case ":endalig#": return FinishAlignmentSpec();
                    case ":getalst#": return Invariant($"{alignment.Count}#");
                    case ":getain#": return GetAlignmentModelInfo();
                    case ":delalig#":
                        alignment = new List<AlignmentStar>();
                        return "#";

                    case ":modelcnt#": return Invariant($"{savedModels.Count}#");
                }

                if (command.StartsWith(":newalpt", StringComparison.Ordinal)) {
                    var match = NewAlignmentPointRegex.Match(command);
                    if (match.Success) {
                        return AddAlignmentPoint(match);
                    }
                } else if (TryGetIndex(command, ":getali", out var starIndex)) {
                    return GetAlignmentStarInfo(starIndex);
                } else if (TryGetIndex(command, ":delalst", out var deleteIndex)) {
                    if (deleteIndex < 1 || deleteIndex > alignment.Count) {
                        return Failure;
                    }
                    alignment.RemoveAt(deleteIndex - 1);
                    return Success;
                } else if (TryGetIndex(command, ":modelnam", out var modelIndex)) {
                    return modelIndex >= 1 && modelIndex <= savedModels.Count ? $"{savedModels[modelIndex - 1].Name}#" : "#";
                } else if (TryGetArgument(command, ":modelsv0", out var saveName)) {
                    return SaveModel(saveName);
                } else if (TryGetArgument(command, ":modelld0", out var loadName)) {
                    var index = FindModel(loadName);
                    if (index < 0) {
                        return Failure;
                    }
                    alignment = new List<AlignmentStar>(savedModels[index].Stars);
                    return Success;
                } else if (TryGetArgument(command, ":modeldel0", out var deleteName)) {
                    var index = FindModel(deleteName);
                    if (index < 0) {
                        return Failure;
                    }
                    savedModels.RemoveAt(index);
                    return Success;
                }

                throw Unrecognized(command);
            }
        }

        public bool HandleBool(string command) {
            lock (stateLock) {
                switch (command) {
                    case ":Guaf#": return unattendedFlip;
                    case ":GREF#": return refractionCorrection;
                    case ":Gdat#": return dualAxisTracking;
                    case ":SREF0#":
                    case ":SREF1#":
                        refractionCorrection = command == ":SREF1#";
                        return true;

                    case ":Sdat0#":
                    case ":Sdat1#":
                        dualAxisTracking = command == ":Sdat1#";
                        return true;

                    case ":shutdown#":
                        Logger.Info("Mock mount received a shutdown command. Ignoring");
                        return true;
                }

                if (TryGetArgument(command, ":Slms", out var limit) && int.TryParse(limit, NumberStyles.Integer, CultureInfo.InvariantCulture, out var degrees)) {
                    meridianSlewLimitDegrees = degrees;
                    return true;
                }
                if (TryGetDecimal(command, ":Sstm", out var seconds)) {
                    slewSettleTimeSeconds = seconds;
                    return true;
                }
                if (TryGetDecimal(command, ":SRPRS", out var newPressure)) {
                    pressure = newPressure;
                    return true;
                }
                if (TryGetDecimal(command, ":SRTMP", out var newTemperature)) {
                    temperature = newTemperature;
                    return true;
                }

                throw Unrecognized(command);
            }
        }

        public void HandleBlind(string command) {
            lock (stateLock) {
                switch (command) {
                    case ":U2#":
                    case ":EMUAP#:U#":
                        break;

                    case ":AP#":
                        simulator.Tracking = true;
                        break;

                    case ":AL#":
                        simulator.Tracking = false;
                        break;

                    case ":TQ#":
                        trackingRate = SiderealRate;
                        break;

                    case ":TL#":
                        trackingRate = LunarRate;
                        break;

                    case ":TSOLAR#":
                        trackingRate = SolarRate;
                        break;

                    case ":Suaf0#":
                    case ":Suaf1#":
                        unattendedFlip = command == ":Suaf1#";
                        break;

                    default:
                        throw Unrecognized(command);
                }
            }
        }

        private static CommandFailedException Unrecognized(string command) {
            Logger.Error($"Mock mount received an unrecognized command: {command}");
            return new CommandFailedException(command);
        }

        private MountStatusEnum GetStatus() {
            if (simulator.AtPark) {
                return MountStatusEnum.Parked;
            }
            if (simulator.Slewing) {
                return MountStatusEnum.Slewing;
            }
            return simulator.Tracking ? MountStatusEnum.Tracking : MountStatusEnum.Stopped;
        }

        private string AddAlignmentPoint(Match match) {
            if (alignmentSpec == null || alignmentSpec.Count >= maxModelPoints) {
                return Invalid;
            }

            var mountRa = ParseSexagesimal(match.Groups["mountRa"].Value);
            var mountDec = ParseSexagesimal(match.Groups["mountDec"].Value);
            var solvedRa = ParseSexagesimal(match.Groups["solvedRa"].Value);
            var solvedDec = ParseSexagesimal(match.Groups["solvedDec"].Value);
            var siderealTime = ParseSexagesimal(match.Groups["lst"].Value);
            alignmentSpec.Add(new AlignmentStar() {
                HourAngleHours = siderealTime - solvedRa,
                DeclinationDegrees = solvedDec,
                ErrorArcsec = SeparationArcsec(mountRa, mountDec, solvedRa, solvedDec)
            });
            return Invariant($"{alignmentSpec.Count}#");
        }

        private string FinishAlignmentSpec() {
            if (alignmentSpec == null || alignmentSpec.Count < 3) {
                return Invalid;
            }

            alignment = alignmentSpec;
            alignmentSpec = null;
            return Valid;
        }

        private string GetAlignmentStarInfo(int index) {
            if (index < 1 || index > alignment.Count) {
                return Invalid;
            }

            var star = alignment[index - 1];
            var hourAngle = FormatTime(star.HourAngleHours).TrimEnd('#');
            var declination = FormatAngle(star.DeclinationDegrees).TrimEnd('#');
            return Invariant($"{hourAngle},{declination},{star.ErrorArcsec:0.0}#");
        }

        private string GetAlignmentModelInfo() {
            if (alignment.Count == 0) {
                return Invalid;
            }

            var rms = Math.Sqrt(alignment.Average(s => s.ErrorArcsec * s.ErrorArcsec));
            var modelTerms = Math.Min(alignment.Count, 22);
            // RA axis azimuth, RA axis altitude, polar error, position angle, orthogonality error, azimuth turns, altitude turns, terms, RMS
            return Invariant($"000.0250,+45.0000,00.0300,045.00,+00.0100,+00.10,-00.20,{modelTerms},{rms:0.0}#");
        }

        private string SaveModel(string name) {
            if (alignment.Count == 0) {
                return Failure;
            }

            var copy = (name, new List<AlignmentStar>(alignment));
            var index = FindModel(name);
            if (index < 0) {
                savedModels.Add(copy);
            } else {
                savedModels[index] = copy;
            }
            return Success;
        }

        private int FindModel(string name) => savedModels.FindIndex(m => m.Name == name);

        /// <summary>Extracts the text between the prefix and the terminating #</summary>
        private static bool TryGetArgument(string command, string prefix, out string argument) {
            if (command.Length > prefix.Length + 1 && command.StartsWith(prefix, StringComparison.Ordinal) && command.EndsWith("#", StringComparison.Ordinal)) {
                argument = command.Substring(prefix.Length, command.Length - prefix.Length - 1);
                return true;
            }
            argument = null;
            return false;
        }

        private static bool TryGetIndex(string command, string prefix, out int index) {
            index = 0;
            return TryGetArgument(command, prefix, out var argument) && int.TryParse(argument, NumberStyles.None, CultureInfo.InvariantCulture, out index);
        }

        private static bool TryGetDecimal(string command, string prefix, out decimal value) {
            value = 0m;
            return TryGetArgument(command, prefix, out var argument)
                && decimal.TryParse(argument, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value);
        }

        /// <summary>Parses [+-]AA:BB:CC[.C] into a signed decimal value in the units of AA</summary>
        private static double ParseSexagesimal(string value) {
            var sign = value.StartsWith("-", StringComparison.Ordinal) ? -1.0 : 1.0;
            var parts = value.TrimStart('+', '-').Split(':').Select(p => double.Parse(p, CultureInfo.InvariantCulture)).ToArray();
            return sign * parts.Select((part, i) => part / Math.Pow(60.0, i)).Sum();
        }

        private static double SeparationArcsec(double raHours1, double decDegrees1, double raHours2, double decDegrees2) {
            const double degreesToRadians = Math.PI / 180.0;
            var dec1 = decDegrees1 * degreesToRadians;
            var dec2 = decDegrees2 * degreesToRadians;
            var sinHalfDec = Math.Sin((dec2 - dec1) / 2.0);
            var sinHalfRa = Math.Sin((raHours2 - raHours1) * 15.0 * degreesToRadians / 2.0);
            var haversine = sinHalfDec * sinHalfDec + Math.Cos(dec1) * Math.Cos(dec2) * sinHalfRa * sinHalfRa;
            return 2.0 * Math.Asin(Math.Min(1.0, Math.Sqrt(haversine))) / degreesToRadians * 3600.0;
        }

        /// <summary>HH:MM:SS.SS#, wrapped into [0, 24) hours</summary>
        private static string FormatTime(double hours) {
            const long hundredthsPerDay = 24 * 360000;
            var total = (long)Math.Round(hours * 360000.0) % hundredthsPerDay;
            if (total < 0) {
                total += hundredthsPerDay;
            }
            return Invariant($"{total / 360000:00}:{total / 6000 % 60:00}:{total / 100 % 60:00}.{total % 100:00}#");
        }

        /// <summary>+DD*MM:SS.S#</summary>
        private static string FormatAngle(double degrees) {
            var total = (long)Math.Round(Math.Abs(degrees) * 36000.0);
            var sign = degrees < 0 && total != 0 ? '-' : '+';
            return Invariant($"{sign}{total / 36000:00}*{total / 600 % 60:00}:{total / 10 % 60:00}.{total % 10}#");
        }

        private static string Invariant(FormattableString value) => FormattableString.Invariant(value);
    }
}
