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
using Newtonsoft.Json;
using NINA.Astrometry.Interfaces;
using NINA.Equipment.Equipment.MyCamera;
using NINA.Equipment.Interfaces.Mediator;
using NINA.Joko.Plugin.TenMicron.Equipment;
using NINA.Joko.Plugin.TenMicron.Interfaces;
using NINA.Joko.Plugin.TenMicron.Model;
using NINA.Joko.Plugin.TenMicron.SequenceItems;
using NINA.Joko.Plugin.TenMicron.Tests.TestHelpers;
using NUnit.Framework;

namespace NINA.Joko.Plugin.TenMicron.Tests.SequenceItems {

    [TestFixture]
    public class BuildGoldenSpiralModelTests {
        private Mock<IModelPointGenerator> generator;
        private Mock<IMountModelBuilderMediator> builder;
        private Mock<IMountMediator> mountMediator;
        private Mock<ICameraMediator> camera;
        private BuildGoldenSpiralModel sut;

        [SetUp]
        public void SetUp() {
            mountMediator = new Mock<IMountMediator>();
            mountMediator.Setup(m => m.GetInfo()).Returns(new MountInfo { Connected = true });
            camera = new Mock<ICameraMediator>();
            camera.Setup(c => c.GetInfo()).Returns(new CameraInfo { Connected = true });
            generator = new Mock<IModelPointGenerator>();
            generator.SetupGet(g => g.MaxPoints).Returns(100);
            builder = new Mock<IMountModelBuilderMediator>();
            var points = ImmutableList.Create(
                new ModelPoint(new Mock<ITelescopeMediator>().Object) { ModelPointState = ModelPointStateEnum.Generated },
                new ModelPoint(new Mock<ITelescopeMediator>().Object) { ModelPointState = ModelPointStateEnum.Generated },
                new ModelPoint(new Mock<ITelescopeMediator>().Object) { ModelPointState = ModelPointStateEnum.Generated });
            // Like the real builder, generation fails above the mount's limit
            builder.Setup(b => b.GenerateGoldenSpiral(It.IsAny<int>())).Returns((int count) =>
                count <= generator.Object.MaxPoints ? points : throw new System.Exception("too many"));

            sut = new BuildGoldenSpiralModel(MockOptionsBuilder.Build().Object, mountMediator.Object, builder.Object, generator.Object, new Mock<INighttimeCalculator>().Object, camera.Object);
        }

        [Test]
        public void Validate_CountAboveMountLimit_ReportsIssue() {
            generator.SetupGet(g => g.MaxPoints).Returns(1000);
            sut.GoldenSpiralPointCount = 1000;
            generator.SetupGet(g => g.MaxPoints).Returns(100);

            sut.Validate().Should().BeFalse();

            sut.Issues.Should().ContainSingle().Which.Should().Contain("100 points");
        }

        [Test]
        public void Validate_CountWithinMountLimit_HasNoIssues() {
            generator.SetupGet(g => g.MaxPoints).Returns(1000);
            sut.GoldenSpiralPointCount = 1000;

            sut.Validate().Should().BeTrue();
        }

        // MockOptionsBuilder defaults to instant exposures
        [TestCase(true, true)]
        [TestCase(false, false)]
        public void Validate_CameraNotConnected_OnlyAllowedForInstantMockExposures(bool isMock, bool expected) {
            mountMediator.Setup(m => m.GetInfo()).Returns(new MountInfo { Connected = true, IsMock = isMock });
            camera.Setup(c => c.GetInfo()).Returns(new CameraInfo { Connected = false });
            sut.GoldenSpiralPointCount = 50;

            sut.Validate().Should().Be(expected);
        }

        private void Load(int pointCount) => JsonConvert.PopulateObject($"{{\"GoldenSpiralPointCount\":{pointCount}}}", sut);

        [TestCase(2)]
        [TestCase(101)]
        public void Setter_CountOutsideLimits_ThrowsAndKeepsOldValue(int pointCount) {
            sut.GoldenSpiralPointCount = 50;

            Action act = () => sut.GoldenSpiralPointCount = pointCount;

            act.Should().Throw<ArgumentException>();
            sut.GoldenSpiralPointCount.Should().Be(50);
        }

        [Test]
        public void Load_CountAboveMountLimit_LoadsClonesAndIsReportedByValidate() {
            Load(1000);

            var clone = (BuildGoldenSpiralModel)sut.Clone();

            clone.GoldenSpiralPointCount.Should().Be(1000);
            clone.Validate().Should().BeFalse();
            clone.Issues.Should().Contain(i => i.Contains("100 points"));
            JsonConvert.SerializeObject(sut).Should().Contain("\"GoldenSpiralPointCount\":1000");
        }

        [Test]
        public void Validate_LimitRaisedAfterFailedGeneration_RegeneratesPoints() {
            // A saved sequence can ask for 1000 points before the mount supporting them is connected
            Load(1000);
            sut.Validate().Should().BeFalse();

            generator.SetupGet(g => g.MaxPoints).Returns(1000);

            sut.Validate().Should().BeTrue();
            sut.ModelPointCount.Should().Be(3);
        }
    }
}
