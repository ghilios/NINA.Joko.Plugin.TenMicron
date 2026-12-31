#region "copyright"

/*
    Copyright © 2021 - 2021 George Hilios <ghilios+NINA@googlemail.com>

    This Source Code Form is subject to the terms of the Mozilla Public
    License, v. 2.0. If a copy of the MPL was not distributed with this
    file, You can obtain one at http://mozilla.org/MPL/2.0/.
*/

#endregion "copyright"

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using CommunityToolkit.Mvvm.Input;
using FluentAssertions;
using Moq;
using NINA.Astrometry.Interfaces;
using NINA.Core.Model;
using NINA.Equipment.Interfaces.Mediator;
using NINA.Joko.Plugin.TenMicron.Interfaces;
using NINA.Joko.Plugin.TenMicron.Model;
using NINA.Joko.Plugin.TenMicron.Tests.TestHelpers;
using NINA.Joko.Plugin.TenMicron.ViewModels;
using NINA.Profile.Interfaces;
using NINA.WPF.Base.Interfaces.Mediator;
using NINA.WPF.Base.Interfaces.ViewModel;
using NUnit.Framework;

namespace NINA.Joko.Plugin.TenMicron.Tests.ViewModels {

    [TestFixture]
    [Apartment(ApartmentState.STA)]
    public class MountModelBuilderVMTests {
        private Mock<IModelBuilder> modelBuilder;
        private MountModelBuilderVM sut;
        private SynchronizationContext previousContext;

        [SetUp]
        public void SetUp() {
            // Registers the pack:// URI scheme that the view model's icon resources are loaded through
            _ = Application.Current;
            previousContext = SynchronizationContext.Current;
            SynchronizationContext.SetSynchronizationContext(null);

            var generator = new Mock<IModelPointGenerator>();
            generator.SetupGet(g => g.MaxPoints).Returns(100);
            modelBuilder = new Mock<IModelBuilder>();
            var profile = MockProfileBuilder.Build();
            Mock.Get(profile.Object.ActiveProfile).SetupGet(p => p.DomeSettings).Returns(new Mock<IDomeSettings>().Object);

            sut = new MountModelBuilderVM(
                profile.Object,
                new Mock<IMountModelBuilderMediator>().Object,
                MockOptionsBuilder.Build().Object,
                new Mock<ITelescopeMediator>().Object,
                new Mock<IDomeMediator>().Object,
                new Mock<IFramingAssistantVM>().Object,
                new Mock<IApplicationStatusMediator>().Object,
                new Mock<IMountMediator>().Object,
                generator.Object,
                modelBuilder.Object,
                new Mock<INighttimeCalculator>().Object);
        }

        [TearDown]
        public void TearDown() {
            sut.Dispose();
            SynchronizationContext.SetSynchronizationContext(previousContext);
        }

        private static List<ModelPoint> Points(int count, ModelPointStateEnum state) {
            var telescope = new Mock<ITelescopeMediator>().Object;
            return Enumerable.Range(0, count).Select(_ => new ModelPoint(telescope) { ModelPointState = state }).ToList();
        }

        private void VerifyBuilds(Times times) {
            modelBuilder.Verify(b => b.Build(It.IsAny<IList<ModelPoint>>(), It.IsAny<ModelBuilderOptions>(), It.IsAny<CancellationToken>(), It.IsAny<CancellationToken>(), It.IsAny<IProgress<ApplicationStatus>>(), It.IsAny<IProgress<ApplicationStatus>>()), times);
        }

        // The entry point used by both sequence items
        [Test]
        public async Task BuildModel_MorePointsThanMountSupports_IsRefused() {
            var result = await sut.BuildModel(Points(101, ModelPointStateEnum.Generated), new ModelBuilderOptions(), CancellationToken.None);

            result.Should().BeFalse();
            VerifyBuilds(Times.Never());
            sut.BuildInProgress.Should().BeFalse();
        }

        // The Model Builder's Build button, with points left over from a mount with a higher limit
        [Test]
        public async Task BuildCommand_MorePointsThanMountSupports_IsRefused() {
            sut.ModelPoints = System.Collections.Immutable.ImmutableList.ToImmutableList(Points(101, ModelPointStateEnum.Generated));

            await ((IAsyncRelayCommand)sut.BuildCommand).ExecuteAsync(null);

            VerifyBuilds(Times.Never());
        }

        [Test]
        public async Task BuildModel_AtMountLimit_IgnoringExcludedPoints_Builds() {
            var points = Points(100, ModelPointStateEnum.Generated);
            points.AddRange(Points(20, ModelPointStateEnum.BelowHorizon));
            points.AddRange(Points(20, ModelPointStateEnum.OutsideAltitudeBounds));

            await sut.BuildModel(points, new ModelBuilderOptions(), CancellationToken.None);

            VerifyBuilds(Times.Once());
        }
    }
}
