using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using Moq;
using NINA.Astrometry;
using NINA.Core.Enum;
using NINA.Core.Model;
using NINA.Equipment.Equipment.MyCamera;
using NINA.Equipment.Equipment.MyDome;
using NINA.Equipment.Equipment.MyFilterWheel;
using NINA.Equipment.Equipment.MyTelescope;
using NINA.Equipment.Equipment.MyWeatherData;
using NINA.Equipment.Interfaces;
using NINA.Equipment.Interfaces.Mediator;
using NINA.Equipment.Model;
using NINA.Image.Interfaces;
using NINA.Joko.Plugin.TenMicron.Equipment;
using NINA.Joko.Plugin.TenMicron.Interfaces;
using NINA.Joko.Plugin.TenMicron.Model;
using NINA.Joko.Plugin.TenMicron.ModelManagement;
using NINA.Joko.Plugin.TenMicron.Tests.TestHelpers;
using NINA.PlateSolving;
using NINA.PlateSolving.Interfaces;
using NUnit.Framework;

namespace NINA.Joko.Plugin.TenMicron.Tests.ModelManagement {

    // This fixture covers the failure-mode
    // entrypoint (PreFlightChecks) plus the lifecycle invariants for state snapshot/restore
    // (refraction, dome follower, dual-axis tracking, exception cleanup). Those drive
    // Build() into DoBuild and either let it short-circuit via a pre-cancelled stopToken, or
    // trigger an early throw from DoBuild's first mediator calls. The exposure mode tests run
    // the full alignment loop against mocks.
    [TestFixture]
    public class ModelBuilderTests {

        private static ModelBuilder BuildSut(
            Mock<ITelescopeMediator> telescope = null,
            Mock<ICameraMediator> camera = null) {
            telescope ??= new Mock<ITelescopeMediator>();
            camera ??= new Mock<ICameraMediator>();

            return new ModelBuilder(
                profileService: MockProfileBuilder.Build().Object,
                mountModelMediator: new Mock<IMountModelMediator>().Object,
                mount: new Mock<IMount>().Object,
                telescopeMediator: telescope.Object,
                domeMediator: new Mock<IDomeMediator>().Object,
                cameraMediator: camera.Object,
                domeSynchronization: new Mock<IDomeSynchronization>().Object,
                plateSolverFactory: new Mock<IPlateSolverFactory>().Object,
                imagingMediator: new Mock<IImagingMediator>().Object,
                filterWheelMediator: new Mock<IFilterWheelMediator>().Object,
                weatherDataMediator: new Mock<IWeatherDataMediator>().Object,
                mountMediator: new Mock<IMountMediator>().Object,
                options: MockOptionsBuilder.Build().Object);
        }

        [Test]
        public async Task Build_TelescopeNotConnected_ThrowsPreflightCheck() {
            var telescope = new Mock<ITelescopeMediator>();
            telescope.Setup(t => t.GetInfo()).Returns(new TelescopeInfo { Connected = false });
            var sut = BuildSut(telescope: telescope);

            Func<Task> act = () => sut.Build(new List<ModelPoint>(), new ModelBuilderOptions());

            await act.Should().ThrowAsync<Exception>().WithMessage("No telescope connected");
        }

        [Test]
        public async Task Build_CameraNotConnected_ThrowsPreflightCheck() {
            var telescope = new Mock<ITelescopeMediator>();
            telescope.Setup(t => t.GetInfo()).Returns(new TelescopeInfo { Connected = true });
            var camera = new Mock<ICameraMediator>();
            camera.Setup(c => c.GetInfo()).Returns(new CameraInfo { Connected = false });
            var sut = BuildSut(telescope: telescope, camera: camera);

            Func<Task> act = () => sut.Build(new List<ModelPoint>(), new ModelBuilderOptions());

            await act.Should().ThrowAsync<Exception>().WithMessage("No camera connected");
        }

        // Pre-cancel stopToken so DoBuild's first stopOrCancelCt.ThrowIfCancellationRequested()
        // is caught and turned into a clean exit; lets us verify the finally-block restoration
        // without driving the full alignment loop.
        private static (CancellationToken ct, CancellationToken stopToken) PreCancelledStopToken() {
            var stopCts = new CancellationTokenSource();
            stopCts.Cancel();
            return (CancellationToken.None, stopCts.Token);
        }

        [Test]
        public async Task Build_RefractionDisabled_RestoredOnCompletion() {
            var env = new MockModelBuilderEnvironment();
            env.EnableRefractionTracking();
            var (ct, stopToken) = PreCancelledStopToken();
            var sut = env.Build();

            await sut.Build(new List<ModelPoint>(), new ModelBuilderOptions { DisableRefractionCorrection = true }, ct, stopToken);

            env.Mount.Verify(m => m.SetRefractionCorrection(false), Times.Once);
            env.Mount.Verify(m => m.SetRefractionCorrection(true), Times.Once);
        }

        [Test]
        public async Task Build_RefractionDisabled_RestoredOnException() {
            var env = new MockModelBuilderEnvironment();
            env.EnableRefractionTracking();
            // Trip DoBuild early: StartNewAlignmentSpec returning false throws ModelBuildException
            // before ProcessPoints. Exception propagates to Build's finally.
            env.MountModelMediator.Setup(m => m.StartNewAlignmentSpec()).Returns(false);
            var sut = env.Build();

            Func<Task> act = () => sut.Build(new List<ModelPoint>(), new ModelBuilderOptions { DisableRefractionCorrection = true });

            await act.Should().ThrowAsync<Exception>().WithMessage("Failed to start new alignment spec");
            env.Mount.Verify(m => m.SetRefractionCorrection(false), Times.Once);
            env.Mount.Verify(m => m.SetRefractionCorrection(true), Times.Once);
        }

        [Test]
        public async Task Build_DomeFollowerDisabled_RestoredOnCompletion() {
            // UseDome=true (set below via Dome.GetInfo) activates PreStep3 inside DoBuild, which
            // calls AstroUtil.GetLocalSiderealTimeNow → NOVAS native lib. CI runners without a
            // local NINA install can't satisfy that, so gate this test on the NINA assets.
            NinaAssetGate.RequireNina();

            var env = new MockModelBuilderEnvironment();
            // Connected dome with settable azimuth -> state.UseDome = true.
            env.Dome.Setup(d => d.GetInfo()).Returns(new DomeInfo { Connected = true, CanSetAzimuth = true });
            env.Dome.SetupGet(d => d.IsFollowingScope).Returns(true);
            env.Dome.Setup(d => d.DisableFollowing(It.IsAny<CancellationToken>())).ReturnsAsync(true);
            env.Dome.Setup(d => d.EnableFollowing(It.IsAny<CancellationToken>())).ReturnsAsync(true);
            var (ct, stopToken) = PreCancelledStopToken();
            var sut = env.Build();

            await sut.Build(new List<ModelPoint>(), new ModelBuilderOptions(), ct, stopToken);

            env.Dome.Verify(d => d.DisableFollowing(It.IsAny<CancellationToken>()), Times.Once);
            env.Dome.Verify(d => d.EnableFollowing(It.IsAny<CancellationToken>()), Times.Once);
        }

        [Test]
        public async Task Build_DATDisabled_RestoredOnCompletion() {
            var env = new MockModelBuilderEnvironment();
            env.Mount.Setup(m => m.GetDualAxisTrackingEnabled()).Returns(new Response<bool>(true, ""));
            env.Mount.Setup(m => m.SetDualAxisTracking(false)).Returns(new Response<bool>(true, ""));
            env.Mount.Setup(m => m.SetDualAxisTracking(true)).Returns(new Response<bool>(true, ""));
            var (ct, stopToken) = PreCancelledStopToken();
            var sut = env.Build();

            await sut.Build(new List<ModelPoint>(), new ModelBuilderOptions { DisableDATAlignment = true }, ct, stopToken);

            env.Mount.Verify(m => m.SetDualAxisTracking(false), Times.Once);
            env.Mount.Verify(m => m.SetDualAxisTracking(true), Times.Once);
        }

        [Test]
        public async Task Build_DownstreamThrows_CleanupRuns() {
            // PreFlightChecks must pass (Camera.Connected = true from default), then we trip
            // DoBuild's first MountModel call via DeleteAlignment throwing — simulating a
            // downstream mediator failure after the snapshot/disable phase. Refraction was
            // disabled up-front, and the test asserts the finally restores it regardless of
            // which downstream call faulted.
            var env = new MockModelBuilderEnvironment();
            env.EnableRefractionTracking();
            var downstreamFailure = new InvalidOperationException("alignment delete failed");
            env.MountModelMediator.Setup(m => m.DeleteAlignment()).Throws(downstreamFailure);
            var sut = env.Build();

            Func<Task> act = () => sut.Build(new List<ModelPoint>(), new ModelBuilderOptions { DisableRefractionCorrection = true });

            // The exception should propagate, but refraction must still be re-enabled by the finally.
            (await act.Should().ThrowAsync<InvalidOperationException>()).WithMessage("alignment delete failed");
            env.Mount.Verify(m => m.SetRefractionCorrection(false), Times.Once);
            env.Mount.Verify(m => m.SetRefractionCorrection(true), Times.Once);
        }

        private static readonly AstrometricTime MountRA = new AstrometricTime(5, 30, 15, 20);
        private static readonly CoordinateAngle MountDec = new CoordinateAngle(true, 40, 10, 5, 0);
        private static readonly AstrometricTime MountLst = new AstrometricTime(6, 0, 0, 0);

        private static List<ModelPoint> GeneratedPoints(MockModelBuilderEnvironment env, int count) {
            return Enumerable.Range(0, count)
                .Select(i => new ModelPoint(env.Telescope.Object) { Altitude = 45, Azimuth = 10 + i * 10, ModelPointState = ModelPointStateEnum.Generated })
                .ToList();
        }

        // Drives the full alignment loop: slews succeed, the mount reports a fixed position, and
        // every added star shows up in the finished model.
        private static MockModelBuilderEnvironment FullBuildEnvironment(bool rejectFirstStar = false) {
            // Slewing to a point converts Alt/Az to RA/Dec
            NinaAssetGate.RequireNinaDatabase();

            var env = new MockModelBuilderEnvironment();
            env.Telescope.Setup(t => t.SlewToCoordinatesAsync(It.IsAny<Coordinates>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);
            env.Mount.Setup(m => m.GetSideOfPier()).Returns(new Response<PierSide>(PierSide.pierEast, ""));
            env.Mount.Setup(m => m.GetRightAscension()).Returns(new Response<AstrometricTime>(MountRA, ""));
            env.Mount.Setup(m => m.GetDeclination()).Returns(new Response<CoordinateAngle>(MountDec, ""));
            env.Mount.Setup(m => m.GetLocalSiderealTime()).Returns(new Response<AstrometricTime>(MountLst, ""));
            env.Mount.Setup(m => m.GetUTCTime()).Returns(new Response<DateTime>(new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc), ""));

            int starCount = 0;
            bool rejectNext = rejectFirstStar;
            env.MountModelMediator.Setup(m => m.StartNewAlignmentSpec()).Callback(() => starCount = 0).Returns(true);
            env.MountModelMediator.Setup(m => m.AddAlignmentStar(
                It.IsAny<AstrometricTime>(), It.IsAny<CoordinateAngle>(), It.IsAny<PierSide>(),
                It.IsAny<AstrometricTime>(), It.IsAny<CoordinateAngle>(), It.IsAny<AstrometricTime>())).Returns(() => {
                    if (rejectNext) {
                        rejectNext = false;
                        return -1;
                    }
                    return Interlocked.Increment(ref starCount);
                });
            env.MountModelMediator.Setup(m => m.GetLoadedAlignmentModel(It.IsAny<CancellationToken>())).ReturnsAsync(() => {
                var model = new LoadedAlignmentModel {
                    AlignmentStarCount = starCount,
                    OriginalAlignmentStars = Enumerable.Range(0, starCount).Select(_ => new AlignmentStarInfo(MountRA, MountDec, 10m)).ToImmutableList()
                };
                model.SynchronizePoints();
                return model;
            });
            return env;
        }

        private static void VerifyStarsAdded(MockModelBuilderEnvironment env, Times times) {
            env.MountModelMediator.Verify(m => m.AddAlignmentStar(
                MountRA, MountDec, PierSide.pierEast, It.IsAny<AstrometricTime>(), It.IsAny<CoordinateAngle>(), MountLst), times);
        }

        private static void VerifyCaptures(MockModelBuilderEnvironment env, Times times) {
            env.Imaging.Verify(i => i.CaptureImage(It.IsAny<CaptureSequence>(), It.IsAny<CancellationToken>(), It.IsAny<IProgress<ApplicationStatus>>(), It.IsAny<string>()), times);
        }

        private static readonly Coordinates SolvedCoordinates = new Coordinates(Angle.ByHours(5.5), Angle.ByDegree(40), Epoch.JNOW);

        private static void SetupCaptureAndSolve(MockModelBuilderEnvironment env) {
            var exposure = new Mock<IExposureData>();
            env.Imaging.Setup(i => i.CaptureImage(It.IsAny<CaptureSequence>(), It.IsAny<CancellationToken>(), It.IsAny<IProgress<ApplicationStatus>>(), It.IsAny<string>())).ReturnsAsync(exposure.Object);
            var solver = new Mock<IImageSolver>();
            solver.Setup(s => s.Solve(It.IsAny<IImageData>(), It.IsAny<PlateSolveParameter>(), It.IsAny<IProgress<ApplicationStatus>>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new PlateSolveResult { Success = true, Coordinates = SolvedCoordinates });
            env.PlateSolverFactory.Setup(f => f.GetImageSolver(It.IsAny<IPlateSolver>(), It.IsAny<IPlateSolver>())).Returns(solver.Object);
        }

        [Test]
        [CancelAfter(60000)]
        public async Task Build_MockMountInstant_FabricatesSolvesWithoutCamera() {
            var env = FullBuildEnvironment();
            env.ConnectMockMount(MockExposureModeEnum.Instant);
            env.Camera.Setup(c => c.GetInfo()).Returns(new CameraInfo { Connected = false });
            var points = GeneratedPoints(env, 3);

            var model = await env.Build().Build(points, new ModelBuilderOptions { PlateSolveSubframePercentage = 0.5 });

            model.AlignmentStarCount.Should().Be(3);
            points.Should().OnlyContain(p => p.ModelPointState == ModelPointStateEnum.AddedToModel);
            points.Should().OnlyContain(p => p.PlateSolvedCoordinates.Epoch == Epoch.JNOW);
            points.Select(p => p.PlateSolvedCoordinates.RA).Should().OnlyHaveUniqueItems();
            VerifyStarsAdded(env, Times.Exactly(3));
            env.Camera.VerifyNoOtherCalls();
            env.Imaging.VerifyNoOtherCalls();
            env.PlateSolverFactory.VerifyNoOtherCalls();
        }

        [TestCase(true, MockExposureModeEnum.Actual)]
        [TestCase(false, MockExposureModeEnum.Instant)]
        [CancelAfter(60000)]
        public async Task Build_ActualExposuresOrRealMount_CapturesAndSolves(bool isMock, MockExposureModeEnum exposureMode) {
            var env = FullBuildEnvironment();
            env.ConnectMockMount(exposureMode);
            env.MountMediator.Setup(m => m.GetInfo()).Returns(new MountInfo { Connected = true, IsMock = isMock });
            SetupCaptureAndSolve(env);
            var points = GeneratedPoints(env, 3);

            await env.Build().Build(points, new ModelBuilderOptions());

            VerifyCaptures(env, Times.Exactly(3));
            VerifyStarsAdded(env, Times.Exactly(3));
            points.Should().OnlyContain(p => Math.Abs(p.PlateSolvedCoordinates.RA - SolvedCoordinates.RA) < 1e-6 && Math.Abs(p.PlateSolvedCoordinates.Dec - SolvedCoordinates.Dec) < 1e-6);
        }

        [TestCase(true)]
        [TestCase(false)]
        public async Task Build_MockMountNotConnected_StillRequiresCamera(bool hasInfo) {
            var env = new MockModelBuilderEnvironment();
            env.ConnectMockMount(MockExposureModeEnum.Instant);
            env.MountMediator.Setup(m => m.GetInfo()).Returns(hasInfo ? new MountInfo { Connected = false, IsMock = true } : null);
            env.Camera.Setup(c => c.GetInfo()).Returns(new CameraInfo { Connected = false });

            Func<Task> act = () => env.Build().Build(new List<ModelPoint>(), new ModelBuilderOptions());

            await act.Should().ThrowAsync<Exception>().WithMessage("No camera connected");
        }

        [Test]
        [CancelAfter(60000)]
        public async Task Build_MockMountInstant_FailuresReleaseProcessingSlot() {
            // With a single processing slot, a failure that kept it would hang the build
            var env = FullBuildEnvironment(rejectFirstStar: true);
            env.ConnectMockMount(MockExposureModeEnum.Instant);
            int reads = 0;
            env.Mount.Setup(m => m.GetDeclination()).Returns(() => ++reads == 2 ? throw new Exception("read failed") : new Response<CoordinateAngle>(MountDec, ""));
            var points = GeneratedPoints(env, 5);

            await env.Build().Build(points, new ModelBuilderOptions { MaxConcurrency = 1 }).WaitAsync(TimeSpan.FromSeconds(30));

            points.Count(p => p.ModelPointState == ModelPointStateEnum.Failed).Should().Be(2);
            points.Count(p => p.ModelPointState == ModelPointStateEnum.AddedToModel).Should().Be(3);
        }

        [Test]
        [CancelAfter(60000)]
        public async Task Build_MockMountInstant_CancelledMidBuild_EndsWithoutAddingRemainingPoints() {
            var env = FullBuildEnvironment();
            env.ConnectMockMount(MockExposureModeEnum.Instant);
            using var cts = new CancellationTokenSource();
            int slews = 0;
            env.Telescope.Setup(t => t.SlewToCoordinatesAsync(It.IsAny<Coordinates>(), It.IsAny<CancellationToken>())).ReturnsAsync(() => {
                if (++slews == 3) {
                    cts.Cancel();
                }
                return true;
            });
            var points = GeneratedPoints(env, 10);

            Func<Task> act = () => env.Build().Build(points, new ModelBuilderOptions(), cts.Token).WaitAsync(TimeSpan.FromSeconds(30));

            await act.Should().ThrowAsync<OperationCanceledException>();
            slews.Should().Be(3);
            points.Count(p => p.ModelPointState == ModelPointStateEnum.AddedToModel).Should().BeLessThanOrEqualTo(2);
            points.OrderBy(p => p.Azimuth).Skip(2).Should().NotContain(p => p.ModelPointState == ModelPointStateEnum.AddedToModel);
        }

        [TestCase(true, 40)]
        [TestCase(false, 40)]
        [TestCase(true, 89)]
        [TestCase(true, 90)]
        [TestCase(false, 90)]
        public void FabricateSolve_ReturnsNearbyJNowCoordinates(bool positive, int decDegrees) {
            var ra = new AstrometricTime(0, 0, 0, 0);
            var dec = new CoordinateAngle(positive, decDegrees, 0, 0, 0);
            var random = new Random(1234);

            for (int i = 0; i < 200; ++i) {
                var solved = ModelBuilder.FabricateSolve(ra, dec, random);

                solved.Epoch.Should().Be(Epoch.JNOW);
                solved.RA.Should().BeInRange(0.0, 24.0);
                solved.Dec.Should().BeInRange(-90.0, 90.0);
                var separation = SeparationArcsec(ra.ToAngle(), dec.ToAngle(), Angle.ByHours(solved.RA), Angle.ByDegree(solved.Dec));
                separation.Should().BeLessThan(300.0);
                (solved.RA != ra.ToAngle().Hours || solved.Dec != dec.ToAngle().Degree).Should().BeTrue();
            }
        }

        [Test]
        public void FabricateSolve_OffsetsHaveThirtyArcsecondSigmaOnEachAxis() {
            var random = new Random(1234);
            var solves = Enumerable.Range(0, 5000).Select(_ => ModelBuilder.FabricateSolve(MountRA, MountDec, random)).ToList();
            var cosDec = Math.Cos(MountDec.ToAngle().Radians);

            var raOffsets = solves.Select(s => (s.RA - MountRA.ToAngle().Hours) * 15.0 * 3600.0 * cosDec);
            var decOffsets = solves.Select(s => (s.Dec - MountDec.ToAngle().Degree) * 3600.0);

            Math.Sqrt(raOffsets.Average(o => o * o)).Should().BeApproximately(30.0, 1.5);
            Math.Sqrt(decOffsets.Average(o => o * o)).Should().BeApproximately(30.0, 1.5);
        }

        // Haversine, which stays accurate at these tiny separations
        private static double SeparationArcsec(Angle ra1, Angle dec1, Angle ra2, Angle dec2) {
            var a = Math.Pow(Math.Sin((dec2.Radians - dec1.Radians) / 2), 2)
                + Math.Cos(dec1.Radians) * Math.Cos(dec2.Radians) * Math.Pow(Math.Sin((ra2.Radians - ra1.Radians) / 2), 2);
            return Angle.ByRadians(2 * Math.Asin(Math.Sqrt(a))).Degree * 3600.0;
        }
    }
}
