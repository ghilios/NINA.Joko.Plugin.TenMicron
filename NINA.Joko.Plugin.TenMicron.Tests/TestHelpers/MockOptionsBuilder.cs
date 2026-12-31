using Moq;
using NINA.Joko.Plugin.TenMicron.Interfaces;
using NINA.Joko.Plugin.TenMicron.Model;

namespace NINA.Joko.Plugin.TenMicron.Tests.TestHelpers {

    public static class MockOptionsBuilder {

        public static Mock<ITenMicronOptions> Build(
            int minAltitude = 20,
            int maxAltitude = 85,
            double minAzimuth = 0.0,
            double maxAzimuth = 360.0,
            double decJitterSigmaDegrees = 0.0) {
            var opts = new Mock<ITenMicronOptions>();
            opts.SetupGet(x => x.MinPointAltitude).Returns(minAltitude);
            opts.SetupGet(x => x.MaxPointAltitude).Returns(maxAltitude);
            opts.SetupGet(x => x.MinPointAzimuth).Returns(minAzimuth);
            opts.SetupGet(x => x.MaxPointAzimuth).Returns(maxAzimuth);
            opts.SetupGet(x => x.DecJitterSigmaDegrees).Returns(decJitterSigmaDegrees);
            opts.SetupGet(x => x.MockMountEnabled).Returns(false);
            opts.SetupGet(x => x.MockModelName).Returns("AZ2500DDS");
            opts.SetupGet(x => x.MockFirmwareVersion).Returns("3.2.0");
            opts.SetupGet(x => x.MockMaxModelPoints).Returns(1000);
            opts.SetupGet(x => x.MockSlewMode).Returns(MockSlewModeEnum.Instant);
            opts.SetupGet(x => x.MockExposureMode).Returns(MockExposureModeEnum.Instant);
            return opts;
        }
    }
}
