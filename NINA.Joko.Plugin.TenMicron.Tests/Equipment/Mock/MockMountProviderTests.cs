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
using NINA.Equipment.Interfaces;
using NINA.Joko.Plugin.TenMicron.Equipment.Mock;
using NINA.Joko.Plugin.TenMicron.Tests.TestHelpers;
using NINA.Profile.Interfaces;
using NUnit.Framework;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace NINA.Joko.Plugin.TenMicron.Tests.Equipment.Mock {

    [TestFixture]
    public class MockMountProviderTests {

        [Test]
        public void Lists_nothing_when_the_mock_mount_is_disabled() {
            var options = MockOptionsBuilder.Build();
            var innerCreated = 0;
            var provider = new MockMountProvider(options.Object, () => {
                innerCreated++;
                return new Mock<ITelescope>().Object;
            });

            provider.GetEquipment().Should().BeEmpty();
            innerCreated.Should().Be(0);
        }

        [Test]
        public void Lists_one_mock_telescope_when_the_mock_mount_is_enabled() {
            var options = MockOptionsBuilder.Build();
            options.SetupGet(x => x.MockMountEnabled).Returns(true);
            var provider = new MockMountProvider(options.Object, () => new Mock<ITelescope>().Object);

            provider.GetEquipment().Should().ContainSingle().Which.Should().BeOfType<MockTelescope>();
        }

        [Test]
        public async Task Alignment_survives_a_rescan_and_reconnect() {
            var options = MockOptionsBuilder.Build();
            options.SetupGet(x => x.MockMountEnabled).Returns(true);
            var provider = new MockMountProvider(options.Object, () => {
                var inner = new Mock<ITelescope>();
                inner.Setup(x => x.Connect(It.IsAny<CancellationToken>())).ReturnsAsync(true);
                inner.SetupGet(x => x.Connected).Returns(true);
                return inner.Object;
            });
            var first = (MockTelescope)provider.GetEquipment().Single();
            await first.Connect(CancellationToken.None);
            MockTelescopeTests.BuildAlignment(first);
            first.Disconnect();

            var rescanned = (MockTelescope)provider.GetEquipment().Single();
            await rescanned.Connect(CancellationToken.None);

            rescanned.SendCommandString(":getalst#", true).Should().Be("3#");
        }

        [Test]
        public void Wraps_NINAs_ascom_telescope_for_the_simulator() {
            // Guards the reflective construction of NINA's internal class against NINA upgrades
            var telescope = MockMountProvider.CreateSimulatorTelescope(new Mock<IProfileService>().Object);

            telescope.GetType().Name.Should().Be("AscomTelescope");
            telescope.Id.Should().Be("ASCOM.Simulator.Telescope");
        }
    }
}
