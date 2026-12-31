#region "copyright"

/*
    Copyright © 2021 - 2021 George Hilios <ghilios+NINA@googlemail.com>

    This Source Code Form is subject to the terms of the Mozilla Public
    License, v. 2.0. If a copy of the MPL was not distributed with this
    file, You can obtain one at http://mozilla.org/MPL/2.0/.
*/

#endregion "copyright"

using FluentAssertions;
using Moq;
using NINA.Core.Enum;
using NINA.Joko.Plugin.TenMicron.Equipment;
using NINA.Joko.Plugin.TenMicron.Equipment.Mock;
using NINA.Joko.Plugin.TenMicron.Exceptions;
using NINA.Joko.Plugin.TenMicron.Interfaces;
using NINA.Joko.Plugin.TenMicron.Model;
using NUnit.Framework;
using System;
using System.Linq;
using System.Threading.Tasks;

namespace NINA.Joko.Plugin.TenMicron.Tests.Equipment.Mock {

    [TestFixture]
    public class TenMicronCommandEmulatorTests {

        private class EmulatorCommander : IMountCommander {
            private readonly TenMicronCommandEmulator emulator;

            public EmulatorCommander(TenMicronCommandEmulator emulator) {
                this.emulator = emulator;
            }

            public string SendCommandString(string command, bool raw) => emulator.HandleString(command);

            public bool SendCommandBool(string command, bool raw) => emulator.HandleBool(command);

            public void SendCommandBlind(string command, bool raw) => emulator.HandleBlind(command);
        }

        private Mock<IMockMountSimulator> simulator;
        private EmulatorCommander commander;
        private Mount mount;

        [SetUp]
        public void SetUp() {
            simulator = new Mock<IMockMountSimulator>();
            simulator.SetupAllProperties();
            simulator.SetupGet(s => s.RightAscensionHours).Returns(12.5);
            simulator.SetupGet(s => s.DeclinationDegrees).Returns(-0.5);
            simulator.SetupGet(s => s.SiderealTimeHours).Returns(23.0 + 59.0 / 60.0 + 59.999 / 3600.0);
            simulator.SetupGet(s => s.SideOfPier).Returns(PierSide.pierEast);
            simulator.SetupGet(s => s.UtcNow).Returns(new DateTime(2026, 12, 30, 1, 2, 3, 450, DateTimeKind.Utc));
            var emulator = new TenMicronCommandEmulator(simulator.Object, "AZ2500DDS", new Version(3, 2, 0), 1000);
            commander = new EmulatorCommander(emulator);
            mount = new Mount(commander);
        }

        private int AddPoint(int raSecondsOffset = 0, int decArcsecOffset = 30) {
            return mount.AddAlignmentPointToSpec(
                new AstrometricTime(10, 20, 30, 0),
                new CoordinateAngle(true, 45, 10, 0, 0),
                PierSide.pierWest,
                new AstrometricTime(10, 20, 30 + raSecondsOffset, 0),
                new CoordinateAngle(true, 45, 10, decArcsecOffset, 0),
                new AstrometricTime(12, 0, 0, 0));
        }

        private void BuildAlignment(int points) {
            mount.StartNewAlignmentSpec().Value.Should().BeTrue();
            for (int i = 0; i < points; ++i) {
                AddPoint(decArcsecOffset: 10 + i % 20);
            }
            mount.FinishAlignmentSpec().Value.Should().BeTrue();
        }

        [Test]
        public void GetProductFirmware_ReportsConfiguredModelAndVersion() {
            var firmware = mount.GetProductFirmware().Value;

            firmware.ProductName.Should().Be("10micron AZ2500DDS");
            firmware.Version.Should().Be(new Version(3, 2, 0));
        }

        [Test]
        public void Position_ReflectsSimulator() {
            var ra = mount.GetRightAscension().Value;
            (ra.Hours, ra.Minutes, ra.Seconds, ra.HundredthSeconds).Should().Be((12, 30, 0, 0));

            var dec = mount.GetDeclination().Value;
            (dec.Positive, dec.Degrees, dec.Minutes, dec.Seconds).Should().Be((false, 0, 30, 0));

            // Rounds up past 24h, which must wrap rather than report 23:59:60
            var lst = mount.GetLocalSiderealTime().Value;
            (lst.Hours, lst.Minutes, lst.Seconds, lst.HundredthSeconds).Should().Be((0, 0, 0, 0));

            mount.GetSideOfPier().Value.Should().Be(PierSide.pierEast);
            mount.GetUTCTime().Value.Should().Be(new DateTime(2026, 12, 30, 1, 2, 3, 450, DateTimeKind.Utc));
        }

        [TestCase(false, false, false, MountStatusEnum.Stopped)]
        [TestCase(false, false, true, MountStatusEnum.Tracking)]
        [TestCase(false, true, true, MountStatusEnum.Slewing)]
        [TestCase(true, false, false, MountStatusEnum.Parked)]
        public void GetStatus_ReflectsSimulatorState(bool parked, bool slewing, bool tracking, MountStatusEnum expected) {
            simulator.SetupGet(s => s.AtPark).Returns(parked);
            simulator.SetupGet(s => s.Slewing).Returns(slewing);
            simulator.Object.Tracking = tracking;

            mount.GetStatus().Value.Should().Be(expected);
        }

        [Test]
        public void Identity_Parses() {
            var ip = mount.GetIPAddress().Value;
            ip.IP.Should().NotBeNullOrEmpty();
            ip.Subnet.Should().Be("255.255.255.0");
            mount.GetMACAddress().Value.Should().MatchRegex("^([0-9A-F]{2}:){5}[0-9A-F]{2}$");
            mount.GetId().Value.Should().NotBeNullOrEmpty();
        }

        [Test]
        public void Settings_RoundTrip() {
            mount.SetMeridianSlewLimit(7).Value.Should().BeTrue();
            mount.GetMeridianSlewLimitDegrees().Value.Should().Be(7);

            mount.SetSlewSettleTime(2.5m).Value.Should().BeTrue();
            mount.GetSlewSettleTimeSeconds().Value.Should().Be(2.5m);

            mount.SetUnattendedFlip(true);
            mount.GetUnattendedFlipEnabled().Value.Should().BeTrue();
            mount.SetUnattendedFlip(false);
            mount.GetUnattendedFlipEnabled().Value.Should().BeFalse();

            mount.SetRefractionCorrection(true).Value.Should().BeTrue();
            mount.GetRefractionCorrectionEnabled().Value.Should().BeTrue();
            mount.SetRefractionCorrectionEnabled(false).Value.Should().BeTrue();
            mount.GetRefractionCorrectionEnabled().Value.Should().BeFalse();

            mount.SetPressure(987.6).Value.Should().BeTrue();
            mount.GetPressure().Value.Should().Be(987.6m);

            mount.SetTemperature(-12.3).Value.Should().BeTrue();
            mount.GetTemperature().Value.Should().Be(-12.3m);

            mount.SetDualAxisTracking(true).Value.Should().BeTrue();
            mount.GetDualAxisTrackingEnabled().Value.Should().BeTrue();
            mount.SetDualAxisTracking(false).Value.Should().BeTrue();
            mount.GetDualAxisTrackingEnabled().Value.Should().BeFalse();
        }

        [Test]
        public void TrackingRate_IsRemembered() {
            var sidereal = mount.GetTrackingRateArcsecsPerSec().Value;
            sidereal.Should().BeApproximately(15.04m, 0.01m);

            mount.SetLunarTrackingRate();
            mount.GetTrackingRateArcsecsPerSec().Value.Should().BeLessThan(sidereal);
            mount.SetSolarTrackingRate();
            mount.GetTrackingRateArcsecsPerSec().Value.Should().Be(15m);
            mount.SetSiderealTrackingRate();
            mount.GetTrackingRateArcsecsPerSec().Value.Should().Be(sidereal);
        }

        [Test]
        public void StartAndStopTracking_SetSimulatorTracking() {
            mount.StartTracking();
            simulator.Object.Tracking.Should().BeTrue();

            mount.StopTracking();
            simulator.Object.Tracking.Should().BeFalse();
        }

        [Test]
        public void PrecisionCommandsAndShutdown_AreAccepted() {
            mount.SetMaximumPrecision(mount.GetProductFirmware());
            mount.SetMaximumPrecision(new ProductFirmware("10micron AZ2500DDS", DateTime.UtcNow, new Version(2, 0, 0)));

            mount.Shutdown().Value.Should().BeTrue();
        }

        [Test]
        public void ThousandPointAlignment_CanBeBuiltAndReadBack() {
            mount.StartNewAlignmentSpec().Value.Should().BeTrue();
            var count = 0;
            for (int i = 0; i < 1000; ++i) {
                count = AddPoint();
            }

            count.Should().Be(1000);
            mount.FinishAlignmentSpec().Value.Should().BeTrue();
            mount.GetAlignmentStarCount().Value.Should().Be(1000);

            var star = mount.GetAlignmentStarInfo(1000).Value;
            // Hour angle = sidereal time - RA
            (star.LocalHour.Hours, star.LocalHour.Minutes, star.LocalHour.Seconds).Should().Be((1, 39, 30));
            (star.Declination.Degrees, star.Declination.Minutes, star.Declination.Seconds).Should().Be((45, 10, 30));

            var info = mount.GetAlignmentModelInfo().Value;
            info.RMSError.Should().Be(30.0m);
            info.ModelTerms.Should().BeGreaterThan(0);
        }

        [Test]
        public void PointBeyondMaximum_IsRejected() {
            mount.StartNewAlignmentSpec();
            for (int i = 0; i < 1000; ++i) {
                AddPoint();
            }

            Action act = () => AddPoint();

            act.Should().Throw<Exception>().WithMessage("Failed to add alignment point*");
        }

        [Test]
        public void FinishAlignmentSpec_WithTwoPoints_Fails() {
            mount.StartNewAlignmentSpec();
            AddPoint();
            AddPoint();

            mount.FinishAlignmentSpec().Value.Should().BeFalse();
            mount.GetAlignmentStarCount().Value.Should().Be(0);
        }

        [Test]
        public void AddPoint_WithoutOpenSpec_Throws() {
            Action act = () => AddPoint();
            act.Should().Throw<Exception>().WithMessage("Failed to add alignment point*");

            BuildAlignment(3);
            act.Should().Throw<Exception>().WithMessage("Failed to add alignment point*");
        }

        [TestCase(0, 45)]
        [TestCase(4, 0)]
        [TestCase(2, 20)]
        public void StarError_IsMountToSolvedSeparation(int raSecondsOffset, int decArcsecOffset) {
            mount.StartNewAlignmentSpec();
            for (int i = 0; i < 3; ++i) {
                AddPoint(raSecondsOffset, decArcsecOffset);
            }
            mount.FinishAlignmentSpec();

            // Small-angle separation; RA seconds of time are 15 arcseconds each, foreshortened by cos(dec)
            var raArcsec = raSecondsOffset * 15.0 * Math.Cos((45.0 + 10.0 / 60.0) * Math.PI / 180.0);
            var expected = Math.Sqrt(raArcsec * raArcsec + (double)decArcsecOffset * decArcsecOffset);
            ((double)mount.GetAlignmentStarInfo(1).Value.ErrorArcseconds).Should().BeApproximately(expected, 0.2);
        }

        [Test]
        public void DeleteStarAndAlignment_ReduceCount() {
            BuildAlignment(5);

            mount.DeleteAlignmentStar(1).Value.Should().BeTrue();
            mount.GetAlignmentStarCount().Value.Should().Be(4);
            mount.DeleteAlignmentStar(5).Value.Should().BeFalse();

            mount.DeleteAlignment();
            mount.GetAlignmentStarCount().Value.Should().Be(0);
        }

        [Test]
        public void NamedModels_SaveLoadAndDelete() {
            mount.SaveModel("empty").Value.Should().BeFalse();
            BuildAlignment(5);

            mount.SaveModel("first").Value.Should().BeTrue();
            mount.SaveModel("second").Value.Should().BeTrue();
            mount.GetModelCount().Value.Should().Be(2);
            Enumerable.Range(1, 2).Select(i => mount.GetModelName(i).Value).Should().Equal("first", "second");
            Action invalidIndex = () => mount.GetModelName(3);
            invalidIndex.Should().Throw<Exception>().WithMessage("*not a valid model index");

            // A saved model is a copy, unaffected by later changes to the active alignment
            mount.DeleteAlignmentStar(1);
            mount.DeleteAlignment();
            mount.LoadModel("first").Value.Should().BeTrue();
            mount.GetAlignmentStarCount().Value.Should().Be(5);
            mount.DeleteAlignmentStar(1);
            mount.LoadModel("first").Value.Should().BeTrue();
            mount.GetAlignmentStarCount().Value.Should().Be(5);

            mount.DeleteModel("first").Value.Should().BeTrue();
            mount.DeleteModel("first").Value.Should().BeFalse();
            mount.LoadModel("first").Value.Should().BeFalse();
            mount.GetModelCount().Value.Should().Be(1);
            mount.GetModelName(1).Value.Should().Be("second");
        }

        [Test]
        public void UnknownCommand_Throws() {
            Action asString = () => commander.SendCommandString(":bogus#", true);
            Action asBool = () => commander.SendCommandBool(":bogus#", true);
            Action asBlind = () => commander.SendCommandBlind(":bogus#", true);

            asString.Should().Throw<CommandFailedException>();
            asBool.Should().Throw<CommandFailedException>();
            asBlind.Should().Throw<CommandFailedException>();
        }

        [Test]
        public void ConcurrentPointAdds_AreNotLost() {
            mount.StartNewAlignmentSpec();

            var tasks = Enumerable.Range(0, 8).Select(_ => Task.Run(() => {
                for (int i = 0; i < 100; ++i) {
                    AddPoint();
                }
            })).ToArray();
            Task.WaitAll(tasks);

            mount.FinishAlignmentSpec().Value.Should().BeTrue();
            mount.GetAlignmentStarCount().Value.Should().Be(800);
        }
    }
}
