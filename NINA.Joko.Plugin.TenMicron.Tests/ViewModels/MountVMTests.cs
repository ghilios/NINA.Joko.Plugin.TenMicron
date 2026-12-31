#region "copyright"

/*
    Copyright © 2021 - 2021 George Hilios <ghilios+NINA@googlemail.com>

    This Source Code Form is subject to the terms of the Mozilla Public
    License, v. 2.0. If a copy of the MPL was not distributed with this
    file, You can obtain one at http://mozilla.org/MPL/2.0/.
*/

#endregion "copyright"

using System.Threading;
using System.Windows;
using FluentAssertions;
using Moq;
using NINA.Equipment.Equipment;
using NINA.Equipment.Equipment.MyTelescope;
using NINA.Equipment.Interfaces.Mediator;
using NINA.Joko.Plugin.TenMicron.Equipment;
using NINA.Joko.Plugin.TenMicron.Interfaces;
using NINA.Joko.Plugin.TenMicron.Model;
using NINA.Joko.Plugin.TenMicron.Tests.TestHelpers;
using NINA.Joko.Plugin.TenMicron.Utility;
using NINA.Joko.Plugin.TenMicron.ViewModels;
using NINA.Profile.Interfaces;
using NINA.WPF.Base.Interfaces.Mediator;
using NUnit.Framework;

namespace NINA.Joko.Plugin.TenMicron.Tests.ViewModels {

    [TestFixture]
    [Apartment(ApartmentState.STA)]
    public class MountVMTests {
        private ManualResetEventSlim releasePolling;
        private Mock<ITenMicronOptions> options;
        private Mock<IMount> mount;
        private MountVM sut;
        private SynchronizationContext previousContext;

        [SetUp]
        public void SetUp() {
            // Registers the pack:// URI scheme that the view model's icon resources are loaded through
            _ = Application.Current;

            // With no WPF application, the view model expects there to be no synchronization context either
            previousContext = SynchronizationContext.Current;
            SynchronizationContext.SetSynchronizationContext(null);

            releasePolling = new ManualResetEventSlim();
            options = MockOptionsBuilder.Build();
            options.SetupProperty(o => o.DriverID, null);
            options.SetupProperty(o => o.IPAddress, null);
            options.SetupProperty(o => o.MACAddress, null);

            mount = new Mock<IMount>();
            mount.Setup(m => m.GetProductFirmware()).Returns(new Response<ProductFirmware>(new ProductFirmware("10micron AZ2500DDS", default, new System.Version(3, 2, 0)), ""));
            mount.Setup(m => m.GetId()).Returns(new Response<string>("id", ""));
            mount.Setup(m => m.GetIPAddress()).Returns(new Response<MountIP>(new MountIP("10.0.0.2", "255.255.255.0", "10.0.0.1", false), ""));
            mount.Setup(m => m.GetMACAddress()).Returns(new Response<string>("00:11:22:33:44:55", ""));
            // Holds the background poll so it cannot change MountInfo while the test is asserting
            mount.Setup(m => m.GetUnattendedFlipEnabled()).Returns(() => {
                releasePolling.Wait();
                return null;
            });

            var profile = new Mock<IProfileService> { DefaultValue = DefaultValue.Mock };
            profile.SetupGet(p => p.ActiveProfile.TelescopeSettings.Id).Returns("SelectedDeviceId");
            var telescope = new Mock<ITelescopeMediator>();
            telescope.Setup(t => t.GetInfo()).Returns(new TelescopeInfo { Connected = false });

            sut = new MountVM(profile.Object, telescope.Object, new Mock<IApplicationStatusMediator>().Object, mount.Object, new Mock<IMountMediator>().Object, options.Object);
        }

        [TearDown]
        public void TearDown() {
            sut.Dispose();
            releasePolling.Set();
            SynchronizationContext.SetSynchronizationContext(previousContext);
        }

        [Test]
        public void UpdateDeviceInfo_MockMount_RaisesLimitAndLeavesSavedSettingsAlone() {
            sut.UpdateDeviceInfo(new TelescopeInfo { Connected = true, DeviceId = MountUtility.MockMountDeviceId });

            var info = sut.GetDeviceInfo();
            info.Connected.Should().BeTrue();
            info.IsMock.Should().BeTrue();
            info.MaxModelPoints.Should().Be(1000);
            options.Object.DriverID.Should().BeNull();
            options.Object.IPAddress.Should().BeNull();
            options.Object.MACAddress.Should().BeNull();
            mount.Verify(m => m.GetIPAddress(), Times.Never);
            mount.Verify(m => m.GetMACAddress(), Times.Never);
        }

        [Test]
        public void UpdateDeviceInfo_RealMount_KeepsLimitAndSavesSettings() {
            sut.UpdateDeviceInfo(new TelescopeInfo { Connected = true, DeviceId = "ASCOM.Other.Telescope" });

            var info = sut.GetDeviceInfo();
            info.Connected.Should().BeTrue();
            info.IsMock.Should().BeFalse();
            info.MaxModelPoints.Should().Be(100);
            options.Object.DriverID.Should().Be("SelectedDeviceId");
            options.Object.IPAddress.Should().Be("10.0.0.2");
            options.Object.MACAddress.Should().Be("00:11:22:33:44:55");
        }

        [Test]
        public void UpdateDeviceInfo_MockDisconnects_RestoresDefaults() {
            sut.UpdateDeviceInfo(new TelescopeInfo { Connected = true, DeviceId = MountUtility.MockMountDeviceId });

            sut.UpdateDeviceInfo(new TelescopeInfo { Connected = false });

            var info = sut.GetDeviceInfo();
            info.IsMock.Should().BeFalse();
            info.MaxModelPoints.Should().Be(100);
        }

        [Test]
        public void DefaultMountInfo_HasStandardLimit() {
            new MountInfo().MaxModelPoints.Should().Be(100);
            DeviceInfo.CreateDefaultInstance<MountInfo>().MaxModelPoints.Should().Be(100);
        }
    }
}
