#region "copyright"

/*
    Copyright © 2021 - 2021 George Hilios <ghilios+NINA@googlemail.com>

    This Source Code Form is subject to the terms of the Mozilla Public
    License, v. 2.0. If a copy of the MPL was not distributed with this
    file, You can obtain one at http://mozilla.org/MPL/2.0/.
*/

#endregion "copyright"

using NINA.Equipment.Interfaces;
using NINA.Equipment.Interfaces.ViewModel;
using NINA.Equipment.Utility;
using NINA.Joko.Plugin.TenMicron.Interfaces;
using NINA.Profile.Interfaces;
using System;
using System.Collections.Generic;
using System.ComponentModel.Composition;

namespace NINA.Joko.Plugin.TenMicron.Equipment.Mock {

    /// <summary>
    /// Adds the mock 10u mount to NINA's telescope chooser when it is enabled in the plugin options
    /// </summary>
    [Export(typeof(IEquipmentProvider))]
    public class MockMountProvider : IEquipmentProvider<ITelescope> {
        private readonly ITenMicronOptions options;
        private readonly Func<ITelescope> innerFactory;
        private readonly MockMountState state = new MockMountState();

        [ImportingConstructor]
        public MockMountProvider(IProfileService profileService)
            : this(
                  TenMicronPlugin.GetOrCreateOptions(profileService),
                  () => CreateSimulatorTelescope(profileService)) {
        }

        internal MockMountProvider(ITenMicronOptions options, Func<ITelescope> innerFactory) {
            this.options = options;
            this.innerFactory = innerFactory;
        }

        // NINA's ASCOM telescope class is internal, and its public listing omits drivers that aren't installed. Constructing it
        // directly means a missing simulator is reported when connecting
        internal static ITelescope CreateSimulatorTelescope(IProfileService profileService) {
            var telescopeType = typeof(ASCOMInteraction).Assembly.GetType("NINA.Equipment.Equipment.MyTelescope.AscomTelescope", throwOnError: true);
            return (ITelescope)Activator.CreateInstance(telescopeType, MockTelescope.SimulatorProgId, MockTelescope.MockMountName, profileService);
        }

        public string Name => "10 Micron Tools";

        public IList<ITelescope> GetEquipment() {
            var equipment = new List<ITelescope>();
            if (options.MockMountEnabled) {
                equipment.Add(new MockTelescope(innerFactory(), options, state));
            }
            return equipment;
        }
    }
}
