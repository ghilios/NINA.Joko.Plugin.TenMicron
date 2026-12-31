#region "copyright"

/*
    Copyright © 2021 - 2021 George Hilios <ghilios+NINA@googlemail.com>

    This Source Code Form is subject to the terms of the Mozilla Public
    License, v. 2.0. If a copy of the MPL was not distributed with this
    file, You can obtain one at http://mozilla.org/MPL/2.0/.
*/

#endregion "copyright"

using NINA.Core.Enum;
using System;

namespace NINA.Joko.Plugin.TenMicron.Equipment.Mock {

    /// <summary>
    /// The view of the underlying telescope simulator that the mock 10u mount needs
    /// </summary>
    public interface IMockMountSimulator {

        /// <summary>JNow</summary>
        double RightAscensionHours { get; }

        /// <summary>JNow</summary>
        double DeclinationDegrees { get; }

        double SiderealTimeHours { get; }
        PierSide SideOfPier { get; }
        DateTime UtcNow { get; }
        bool Tracking { get; set; }
        bool Slewing { get; }
        bool AtPark { get; }
    }
}
