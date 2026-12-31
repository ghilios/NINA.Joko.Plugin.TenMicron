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
using NINA.Astrometry;
using NINA.Core.Enum;
using NINA.Equipment.Interfaces;
using NINA.Joko.Plugin.TenMicron.Equipment.Mock;
using NINA.Joko.Plugin.TenMicron.Interfaces;
using NINA.Joko.Plugin.TenMicron.Model;
using NINA.Joko.Plugin.TenMicron.Tests.TestHelpers;
using NUnit.Framework;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Threading;
using System.Threading.Tasks;

namespace NINA.Joko.Plugin.TenMicron.Tests.Equipment.Mock {

    [TestFixture]
    public class MockTelescopeTests {
        private Mock<ITelescope> inner;
        private Mock<ITenMicronOptions> options;
        private MockTelescope telescope;
        private Coordinates target;

        [SetUp]
        public void SetUp() {
            inner = new Mock<ITelescope>();
            inner.Setup(x => x.Connect(It.IsAny<CancellationToken>())).ReturnsAsync(true);
            inner.Setup(x => x.Sync(It.IsAny<Coordinates>())).Returns(true);
            inner.Setup(x => x.SlewToCoordinates(It.IsAny<Coordinates>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);
            inner.SetupProperty(x => x.TrackingEnabled, false);
            inner.SetupGet(x => x.Connected).Returns(true);
            options = MockOptionsBuilder.Build();
            telescope = new MockTelescope(inner.Object, options.Object);
            target = new Coordinates(Angle.ByHours(5), Angle.ByDegree(20), Epoch.JNOW);
        }

        [Test]
        public void Identity_is_that_of_the_mock() {
            inner.SetupGet(x => x.Id).Returns("ASCOM.Simulator.Telescope");

            telescope.Id.Should().Be("TenMicron.MockMount");
            telescope.Name.Should().Be("10u Mock Mount");
            telescope.DisplayName.Should().Be("10u Mock Mount");
        }

        [Test]
        public async Task Connect_connects_inner_and_enables_tracking() {
            var result = await telescope.Connect(CancellationToken.None);

            result.Should().BeTrue();
            inner.Verify(x => x.Connect(It.IsAny<CancellationToken>()), Times.Once);
            inner.Object.TrackingEnabled.Should().BeTrue();
        }

        [Test]
        public async Task Connect_returns_false_when_inner_fails_to_connect() {
            inner.Setup(x => x.Connect(It.IsAny<CancellationToken>())).ReturnsAsync(false);

            (await telescope.Connect(CancellationToken.None)).Should().BeFalse();
        }

        [Test]
        public async Task Connect_returns_false_when_inner_connect_throws() {
            inner.Setup(x => x.Connect(It.IsAny<CancellationToken>())).ThrowsAsync(new InvalidOperationException("no driver"));

            (await telescope.Connect(CancellationToken.None)).Should().BeFalse();
        }

        [Test]
        public async Task Raw_commands_are_answered_by_the_emulator() {
            await telescope.Connect(CancellationToken.None);

            telescope.SendCommandString(":GVP#", true).Should().Be("10micron AZ2500DDS#");
            telescope.SendCommandBool(":GREF#", true).Should().BeTrue();
            telescope.SendCommandBlind(":AL#", true);

            inner.Object.TrackingEnabled.Should().BeFalse();
            inner.Verify(x => x.SendCommandString(It.IsAny<string>(), It.IsAny<bool>()), Times.Never);
            inner.Verify(x => x.SendCommandBool(It.IsAny<string>(), It.IsAny<bool>()), Times.Never);
            inner.Verify(x => x.SendCommandBlind(It.IsAny<string>(), It.IsAny<bool>()), Times.Never);
        }

        [Test]
        public async Task Settings_are_read_when_connecting() {
            options.SetupGet(x => x.MockModelName).Returns("GM2000HPS");
            options.SetupGet(x => x.MockFirmwareVersion).Returns("2.16.1");

            await telescope.Connect(CancellationToken.None);

            telescope.SendCommandString(":GVP#", true).Should().Be("10micron GM2000HPS#");
            telescope.SendCommandString(":GVN#", true).Should().Be("2.16.1#");
        }

        [Test]
        public void Raw_commands_before_connecting_are_rejected_without_reaching_inner() {
            Action act = () => telescope.SendCommandString(":GVP#", true);

            act.Should().Throw<InvalidOperationException>();
            inner.Verify(x => x.SendCommandString(It.IsAny<string>(), It.IsAny<bool>()), Times.Never);
        }

        [Test]
        public async Task Instant_slew_syncs_inner_to_the_target() {
            await telescope.Connect(CancellationToken.None);
            inner.Object.TrackingEnabled = false;

            var result = await telescope.SlewToCoordinates(target, CancellationToken.None);

            result.Should().BeTrue();
            inner.Object.TrackingEnabled.Should().BeTrue();
            inner.Verify(x => x.Sync(target), Times.Once);
            inner.Verify(x => x.SlewToCoordinates(It.IsAny<Coordinates>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Test]
        public async Task Simulator_slew_is_forwarded_to_inner() {
            options.SetupGet(x => x.MockSlewMode).Returns(MockSlewModeEnum.Simulator);
            await telescope.Connect(CancellationToken.None);

            var result = await telescope.SlewToCoordinates(target, CancellationToken.None);

            result.Should().BeTrue();
            inner.Verify(x => x.SlewToCoordinates(target, It.IsAny<CancellationToken>()), Times.Once);
            inner.Verify(x => x.Sync(It.IsAny<Coordinates>()), Times.Never);
        }

        [Test]
        public async Task Instant_slew_falls_back_to_a_simulator_slew_when_sync_is_refused() {
            inner.Setup(x => x.Sync(It.IsAny<Coordinates>())).Returns(false);
            await telescope.Connect(CancellationToken.None);

            (await telescope.SlewToCoordinates(target, CancellationToken.None)).Should().BeTrue();
            inner.Verify(x => x.SlewToCoordinates(target, It.IsAny<CancellationToken>()), Times.Once);
        }

        [Test]
        public async Task Instant_slew_falls_back_to_a_simulator_slew_when_sync_throws() {
            inner.Setup(x => x.Sync(It.IsAny<Coordinates>())).Throws(new InvalidOperationException("sync failed"));
            await telescope.Connect(CancellationToken.None);

            (await telescope.SlewToCoordinates(target, CancellationToken.None)).Should().BeTrue();
            inner.Verify(x => x.SlewToCoordinates(target, It.IsAny<CancellationToken>()), Times.Once);
        }

        [Test]
        public async Task Instant_slew_reports_failure_when_the_fallback_slew_also_fails() {
            inner.Setup(x => x.Sync(It.IsAny<Coordinates>())).Returns(false);
            inner.Setup(x => x.SlewToCoordinates(It.IsAny<Coordinates>(), It.IsAny<CancellationToken>())).ReturnsAsync(false);
            await telescope.Connect(CancellationToken.None);

            (await telescope.SlewToCoordinates(target, CancellationToken.None)).Should().BeFalse();
        }

        [Test]
        public async Task Instant_slew_is_refused_while_parked() {
            inner.SetupGet(x => x.AtPark).Returns(true);
            await telescope.Connect(CancellationToken.None);

            (await telescope.SlewToCoordinates(target, CancellationToken.None)).Should().BeFalse();
            inner.Verify(x => x.Sync(It.IsAny<Coordinates>()), Times.Never);
        }

        [Test]
        public async Task Instant_slew_waits_for_tracking_to_be_reported_before_syncing() {
            var reads = 0;
            var reportedTracking = false;
            var successfulSyncs = 0;
            inner.SetupGet(x => x.TrackingEnabled).Returns(() => reportedTracking = ++reads > 3);
            inner.Setup(x => x.Sync(It.IsAny<Coordinates>())).Returns(() => {
                if (reportedTracking) {
                    successfulSyncs++;
                }
                return reportedTracking;
            });
            await telescope.Connect(CancellationToken.None);

            var result = await telescope.SlewToCoordinates(target, CancellationToken.None);

            result.Should().BeTrue();
            successfulSyncs.Should().Be(1);
            inner.Verify(x => x.Sync(target), Times.Once);
        }

        [Test]
        public async Task Instant_slew_retries_a_refused_sync_once() {
            inner.SetupSequence(x => x.Sync(It.IsAny<Coordinates>())).Returns(false).Returns(true);
            await telescope.Connect(CancellationToken.None);

            (await telescope.SlewToCoordinates(target, CancellationToken.None)).Should().BeTrue();
            inner.Verify(x => x.Sync(target), Times.Exactly(2));
        }

        [Test]
        public async Task Instant_slew_cancelled_while_waiting_for_tracking_does_not_sync() {
            inner.SetupGet(x => x.TrackingEnabled).Returns(false);
            await telescope.Connect(CancellationToken.None);
            using var cts = new CancellationTokenSource();
            cts.Cancel();

            (await telescope.SlewToCoordinates(target, cts.Token)).Should().BeFalse();
            inner.Verify(x => x.Sync(It.IsAny<Coordinates>()), Times.Never);
        }

        [Test]
        public async Task Connect_with_an_unreadable_firmware_version_disconnects_inner_and_returns_false() {
            options.SetupGet(x => x.MockFirmwareVersion).Returns("not a version");

            (await telescope.Connect(CancellationToken.None)).Should().BeFalse();
            inner.Verify(x => x.Disconnect(), Times.Once);
        }

        [Test]
        public async Task Raw_commands_are_rejected_while_inner_is_disconnected() {
            await telescope.Connect(CancellationToken.None);
            inner.SetupGet(x => x.Connected).Returns(false);

            Action asString = () => telescope.SendCommandString(":GVP#", true);
            Action asBool = () => telescope.SendCommandBool(":GREF#", true);
            Action blind = () => telescope.SendCommandBlind(":AL#", true);

            asString.Should().Throw<InvalidOperationException>();
            asBool.Should().Throw<InvalidOperationException>();
            blind.Should().Throw<InvalidOperationException>();
        }

        [Test]
        public async Task Alignment_and_saved_models_survive_a_reconnect() {
            await telescope.Connect(CancellationToken.None);
            BuildAlignment(telescope);
            telescope.SendCommandString(":modelsv0saved#", true);

            telescope.Disconnect();
            await telescope.Connect(CancellationToken.None);

            telescope.SendCommandString(":getalst#", true).Should().Be("3#");
            telescope.SendCommandString(":modelcnt#", true).Should().Be("1#");
        }

        [TestCase("model")]
        [TestCase("firmware")]
        [TestCase("points")]
        public async Task Changed_identity_settings_start_from_a_fresh_state_on_reconnect(string setting) {
            await telescope.Connect(CancellationToken.None);
            BuildAlignment(telescope);
            telescope.Disconnect();

            if (setting == "model") {
                options.SetupGet(x => x.MockModelName).Returns("GM2000HPS");
            } else if (setting == "firmware") {
                options.SetupGet(x => x.MockFirmwareVersion).Returns("3.2.1");
            } else {
                options.SetupGet(x => x.MockMaxModelPoints).Returns(500);
            }
            await telescope.Connect(CancellationToken.None);

            telescope.SendCommandString(":getalst#", true).Should().Be("0#");
        }

        internal static void BuildAlignment(MockTelescope mock) {
            mock.SendCommandString(":newalig#", true);
            for (var i = 1; i <= 3; i++) {
                mock.SendCommandString($":newalpt0{i}:00:00.00,+20:00:00,E,0{i}:00:01.00,+20:00:05,05:00:00.00#", true);
            }
            mock.SendCommandString(":endalig#", true).Should().Be("V#");
        }

        [Test]
        public void Property_changes_of_inner_are_relayed() {
            var raised = new List<(object Sender, string Name)>();
            PropertyChangedEventHandler handler = (s, e) => raised.Add((s, e.PropertyName));

            telescope.PropertyChanged += handler;
            inner.Raise(x => x.PropertyChanged += null, new PropertyChangedEventArgs("Slewing"));
            telescope.PropertyChanged -= handler;
            inner.Raise(x => x.PropertyChanged += null, new PropertyChangedEventArgs("AtPark"));

            raised.Should().Equal((telescope, "Slewing"));
        }

        [Test]
        public void Every_other_member_is_forwarded_to_inner() {
            var overridden = new HashSet<string> { "Id", "Name", "DisplayName", "Connect", "SlewToCoordinates", "SendCommandString", "SendCommandBool", "SendCommandBlind" };
            var interfaces = new List<Type> { typeof(ITelescope) };
            interfaces.AddRange(typeof(ITelescope).GetInterfaces());

            var checkedMembers = 0;
            foreach (var type in interfaces) {
                foreach (var method in type.GetMethods()) {
                    var name = method.IsSpecialName ? method.Name.Substring(method.Name.IndexOf('_') + 1) : method.Name;
                    if (overridden.Contains(name) || name == "PropertyChanged") {
                        continue;
                    }

                    var parameters = method.GetParameters();
                    var arguments = new object[parameters.Length];
                    for (var i = 0; i < parameters.Length; i++) {
                        arguments[i] = SampleValue(parameters[i].ParameterType);
                    }

                    inner.Invocations.Clear();
                    method.Invoke(telescope, arguments);

                    inner.Invocations.Should().ContainSingle(method.Name)
                        .Which.Method.Name.Should().Be(method.Name);
                    inner.Invocations[0].Arguments.Should().Equal(arguments, method.Name);
                    checkedMembers++;
                }
            }

            checkedMembers.Should().BeGreaterThanOrEqualTo(80);
        }

        private static object SampleValue(Type type) {
            if (type == typeof(string)) {
                return "sample";
            }
            if (type == typeof(bool)) {
                return true;
            }
            if (type == typeof(int)) {
                return 7;
            }
            if (type == typeof(double)) {
                return 1.5d;
            }
            if (type == typeof(Coordinates)) {
                return new Coordinates(Angle.ByHours(1), Angle.ByDegree(2), Epoch.JNOW);
            }
            if (type.IsEnum) {
                return Enum.GetValues(type).GetValue(Enum.GetValues(type).Length - 1);
            }
            if (type == typeof(CancellationToken)) {
                return new CancellationTokenSource().Token;
            }
            return type.IsValueType ? Activator.CreateInstance(type) : null;
        }
    }

    [TestFixture]
    public class MockMountSimulatorAdapterTests {
        private Mock<ITelescope> inner;
        private MockMountSimulatorAdapter adapter;

        [SetUp]
        public void SetUp() {
            NinaAssetGate.RequireNina();
            inner = new Mock<ITelescope>();
            adapter = new MockMountSimulatorAdapter(inner.Object);
        }

        [Test]
        public void J2000_coordinates_are_reported_as_JNow() {
            var j2000 = new Coordinates(Angle.ByHours(5), Angle.ByDegree(20), Epoch.J2000);
            var jnow = j2000.Transform(Epoch.JNOW);
            inner.SetupGet(x => x.EquatorialSystem).Returns(Epoch.J2000);
            inner.SetupGet(x => x.Coordinates).Returns(j2000);

            adapter.RightAscensionHours.Should().BeApproximately(jnow.RA, 1e-5);
            adapter.DeclinationDegrees.Should().BeApproximately(jnow.Dec, 1e-4);
            adapter.RightAscensionHours.Should().NotBeApproximately(5.0, 1e-3);
        }

        [Test]
        public void JNow_coordinates_are_passed_through() {
            inner.SetupGet(x => x.EquatorialSystem).Returns(Epoch.JNOW);
            inner.SetupGet(x => x.Coordinates).Returns(new Coordinates(Angle.ByHours(5), Angle.ByDegree(20), Epoch.JNOW));

            adapter.RightAscensionHours.Should().BeApproximately(5.0, 1e-9);
            adapter.DeclinationDegrees.Should().BeApproximately(20.0, 1e-9);
        }

        [Test]
        public void Simulator_state_is_forwarded() {
            var utc = new DateTime(2026, 12, 30, 1, 2, 3, DateTimeKind.Utc);
            inner.SetupGet(x => x.SiderealTime).Returns(3.5);
            inner.SetupGet(x => x.UTCDate).Returns(utc);
            inner.SetupGet(x => x.Slewing).Returns(true);
            inner.SetupGet(x => x.AtPark).Returns(true);
            inner.SetupGet(x => x.SideOfPier).Returns(PierSide.pierEast);
            inner.SetupProperty(x => x.TrackingEnabled, false);

            adapter.Tracking = true;

            adapter.Tracking.Should().BeTrue();
            inner.Object.TrackingEnabled.Should().BeTrue();
            adapter.SiderealTimeHours.Should().Be(3.5);
            adapter.UtcNow.Should().Be(utc);
            adapter.Slewing.Should().BeTrue();
            adapter.AtPark.Should().BeTrue();
            adapter.SideOfPier.Should().Be(PierSide.pierEast);
        }

        [TestCase(5.0, PierSide.pierEast)] // west of the meridian
        [TestCase(1.0, PierSide.pierWest)] // east of the meridian
        public void Unknown_side_of_pier_is_derived_from_the_hour_angle(double lstMinusOffset, PierSide expected) {
            inner.SetupGet(x => x.SideOfPier).Returns(PierSide.pierUnknown);
            inner.SetupGet(x => x.EquatorialSystem).Returns(Epoch.JNOW);
            inner.SetupGet(x => x.Coordinates).Returns(new Coordinates(Angle.ByHours(3), Angle.ByDegree(20), Epoch.JNOW));
            inner.SetupGet(x => x.SiderealTime).Returns(lstMinusOffset);

            adapter.SideOfPier.Should().Be(expected);
        }
    }
}
