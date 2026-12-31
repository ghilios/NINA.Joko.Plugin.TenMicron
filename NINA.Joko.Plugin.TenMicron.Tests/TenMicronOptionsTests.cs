#region "copyright"

/*
    Copyright © 2021 - 2021 George Hilios <ghilios+NINA@googlemail.com>

    This Source Code Form is subject to the terms of the Mozilla Public
    License, v. 2.0. If a copy of the MPL was not distributed with this
    file, You can obtain one at http://mozilla.org/MPL/2.0/.
*/

#endregion "copyright"

using System;
using FluentAssertions;
using Moq;
using NINA.Joko.Plugin.TenMicron.Model;
using NINA.Profile.Interfaces;
using NUnit.Framework;

namespace NINA.Joko.Plugin.TenMicron.Tests {

    [TestFixture]
    public class TenMicronOptionsTests {

        private static TenMicronOptions CreateOptions() {
            var profileService = new Mock<IProfileService> { DefaultValue = DefaultValue.Mock };
            return new TenMicronOptions(profileService.Object);
        }

        [Test]
        public void MockSettings_EmptyProfile_HaveDefaults() {
            var options = CreateOptions();

            options.MockMountEnabled.Should().BeFalse();
            options.MockModelName.Should().Be("AZ2500DDS");
            options.MockFirmwareVersion.Should().Be("3.2.0");
            options.MockMaxModelPoints.Should().Be(1000);
            options.MockSlewMode.Should().Be(MockSlewModeEnum.Instant);
            options.MockExposureMode.Should().Be(MockExposureModeEnum.Instant);
        }

        [TestCase("")]
        [TestCase("abc")]
        [TestCase("3")]
        [TestCase(null)]
        public void MockFirmwareVersion_Unparseable_Throws(string version) {
            var options = CreateOptions();

            Action act = () => options.MockFirmwareVersion = version;

            act.Should().Throw<ArgumentException>();
            options.MockFirmwareVersion.Should().Be("3.2.0");
        }

        [Test]
        public void MockMaxModelPoints_BelowThree_Throws() {
            var options = CreateOptions();

            Action act = () => options.MockMaxModelPoints = 2;

            act.Should().Throw<ArgumentException>();
            options.MockMaxModelPoints.Should().Be(1000);
        }

        [Test]
        public void MockMaxModelPoints_Three_IsAccepted() {
            var options = CreateOptions();

            options.MockMaxModelPoints = 3;

            options.MockMaxModelPoints.Should().Be(3);
        }

        [TestCase(false, 1000, 100)]
        [TestCase(true, 1000, 1000)]
        [TestCase(true, 50, 100)]
        public void GoldenSpiralStarCount_UpperBound_FollowsMockSettings(bool mockEnabled, int mockMax, int expectedBound) {
            var options = CreateOptions();
            options.MockMountEnabled = mockEnabled;
            options.MockMaxModelPoints = mockMax;

            options.GoldenSpiralStarCount = expectedBound;
            Action act = () => options.GoldenSpiralStarCount = expectedBound + 1;

            act.Should().Throw<ArgumentException>().WithMessage($"*{expectedBound}*");
            options.GoldenSpiralStarCount.Should().Be(expectedBound);
        }

        [Test]
        public void ResetDefaults_LeavesMockSettingsAlone() {
            var options = CreateOptions();
            options.MockMountEnabled = true;
            options.MockModelName = "GM1000HPS";
            options.MockFirmwareVersion = "3.1.0";
            options.MockMaxModelPoints = 500;
            options.MockSlewMode = MockSlewModeEnum.Simulator;
            options.MockExposureMode = MockExposureModeEnum.Actual;

            options.ResetDefaults();

            options.MockMountEnabled.Should().BeTrue();
            options.MockModelName.Should().Be("GM1000HPS");
            options.MockFirmwareVersion.Should().Be("3.1.0");
            options.MockMaxModelPoints.Should().Be(500);
            options.MockSlewMode.Should().Be(MockSlewModeEnum.Simulator);
            options.MockExposureMode.Should().Be(MockExposureModeEnum.Actual);
        }
    }
}
