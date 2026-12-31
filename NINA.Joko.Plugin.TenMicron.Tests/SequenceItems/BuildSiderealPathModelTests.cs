#region "copyright"

/*
    Copyright © 2021 - 2021 George Hilios <ghilios+NINA@googlemail.com>

    This Source Code Form is subject to the terms of the Mozilla Public
    License, v. 2.0. If a copy of the MPL was not distributed with this
    file, You can obtain one at http://mozilla.org/MPL/2.0/.
*/

#endregion "copyright"

using System;
using System.Collections.Immutable;
using FluentAssertions;
using Moq;
using NINA.Astrometry;
using NINA.Astrometry.Interfaces;
using NINA.Astrometry.RiseAndSet;
using NINA.Equipment.Equipment.MyCamera;
using NINA.Equipment.Interfaces.Mediator;
using NINA.Joko.Plugin.TenMicron.Equipment;
using NINA.Joko.Plugin.TenMicron.Interfaces;
using NINA.Joko.Plugin.TenMicron.Model;
using NINA.Joko.Plugin.TenMicron.SequenceItems;
using NINA.Joko.Plugin.TenMicron.Tests.TestHelpers;
using NINA.Sequencer.Utility.DateTimeProvider;
using NUnit.Framework;

namespace NINA.Joko.Plugin.TenMicron.Tests.SequenceItems {

    [TestFixture]
    public class BuildSiderealPathModelTests {

        // MockOptionsBuilder defaults to instant exposures
        [TestCase(true, false)]
        [TestCase(false, true)]
        public void Validate_CameraNotConnected_OnlyAllowedForInstantMockExposures(bool isMock, bool expectIssue) {
            var mountMediator = new Mock<IMountMediator>();
            mountMediator.Setup(m => m.GetInfo()).Returns(new MountInfo { Connected = true, IsMock = isMock });
            var camera = new Mock<ICameraMediator>();
            camera.Setup(c => c.GetInfo()).Returns(new CameraInfo { Connected = false });
            var builder = new Mock<IMountModelBuilderMediator>();
            builder.Setup(b => b.GenerateSiderealPath(It.IsAny<InputCoordinates>(), It.IsAny<Angle>(), It.IsAny<IDateTimeProvider>(), It.IsAny<IDateTimeProvider>(), It.IsAny<int>(), It.IsAny<int>()))
                .Returns(ImmutableList.Create<ModelPoint>());
            // The start and end time providers read this during construction
            var riseAndSet = new CustomRiseAndSet(DateTime.Now, DateTime.Now);
            var nighttime = new Mock<INighttimeCalculator>();
            nighttime.Setup(n => n.Calculate(It.IsAny<DateTime?>())).Returns(new NighttimeData(DateTime.Now, DateTime.Now, AstroUtil.MoonPhase.Unknown, null, riseAndSet, riseAndSet, riseAndSet, riseAndSet, riseAndSet));
            var sut = new BuildSiderealPathModel(MockOptionsBuilder.Build().Object, mountMediator.Object, builder.Object, new Mock<IModelPointGenerator>().Object, nighttime.Object, camera.Object);

            sut.Validate();

            sut.Issues.Contains("Camera not connected").Should().Be(expectIssue);
        }
    }
}
