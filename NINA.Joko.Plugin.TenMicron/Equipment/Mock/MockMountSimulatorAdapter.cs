#region "copyright"

/*
    Copyright © 2021 - 2021 George Hilios <ghilios+NINA@googlemail.com>

    This Source Code Form is subject to the terms of the Mozilla Public
    License, v. 2.0. If a copy of the MPL was not distributed with this
    file, You can obtain one at http://mozilla.org/MPL/2.0/.
*/

#endregion "copyright"

using NINA.Astrometry;
using NINA.Core.Enum;
using NINA.Core.Utility;
using NINA.Equipment.Interfaces;
using System;

namespace NINA.Joko.Plugin.TenMicron.Equipment.Mock {

    /// <summary>
    /// Presents a NINA telescope as the simulator the 10u command emulator reads from. The emulator calls this while holding its lock,
    /// so these must remain plain reads and writes of the telescope that never call back into the emulator.
    /// </summary>
    public class MockMountSimulatorAdapter : IMockMountSimulator {
        private readonly ITelescope inner;

        public MockMountSimulatorAdapter(ITelescope inner) {
            this.inner = inner;
        }

        public double RightAscensionHours => JNowCoordinates.RA;

        public double DeclinationDegrees => JNowCoordinates.Dec;

        public double SiderealTimeHours => inner.SiderealTime;

        public PierSide SideOfPier {
            get {
                var sideOfPier = inner.SideOfPier;
                if (sideOfPier != PierSide.pierUnknown) {
                    return sideOfPier;
                }
                return MeridianFlip.ExpectedPierSide(JNowCoordinates, Angle.ByHours(inner.SiderealTime));
            }
        }

        public DateTime UtcNow => inner.UTCDate;

        public bool Tracking {
            get => inner.TrackingEnabled;
            set => inner.TrackingEnabled = value;
        }

        public bool Slewing => inner.Slewing;

        public bool AtPark => inner.AtPark;

        // The coordinates carry the simulator's epoch, so this only converts when it isn't already JNow
        private Coordinates JNowCoordinates => inner.Coordinates.Transform(Epoch.JNOW);
    }
}
